"""Generates synthetic RGB + 16-bit Depth scan data and verifies AI_Pipeline end-to-end."""

import json
import sys
from pathlib import Path

import cv2
import numpy as np
import requests

SRC_DIR = Path(__file__).resolve().parents[1] / "src"
sys.path.insert(0, str(SRC_DIR))

from project_3d import (  # noqa: E402
    backproject_mask_to_unity,
    build_object_proposal,
    load_depth_meters,
    quat_xyzw_to_matrix,
)
from export_scene import export_scene_json  # noqa: E402
from run_pipeline import process_scan_folder  # noqa: E402


def project_unity_box_to_mask_and_depth(
    center_xyz: np.ndarray,
    size_xyz: np.ndarray,
    cam_pos: np.ndarray,
    cam_rot_xyzw: list,
    intrinsics: dict,
    width: int,
    height: int,
    depth_buf_m: np.ndarray,
) -> np.ndarray:
    """Renders a 3D Unity world box densely into depth_buf_m and returns its boolean mask."""
    hx, hy, hz = size_xyz / 2.0
    xs = np.linspace(center_xyz[0] - hx, center_xyz[0] + hx, 45)
    ys = np.linspace(center_xyz[1], center_xyz[1] + size_xyz[1], 45)
    zs = np.linspace(center_xyz[2] - hz, center_xyz[2] + hz, 45)
    gx, gy, gz = np.meshgrid(xs, ys, zs, indexing="ij")
    pts_world = np.stack([gx.ravel(), gy.ravel(), gz.ravel()], axis=1)

    rot = quat_xyzw_to_matrix(cam_rot_xyzw)
    # world -> Unity cam local: R^T * (P - T)
    pts_cam = (pts_world - cam_pos) @ rot
    # Unity cam -> OpenCV cam: flip Y
    z_cv = pts_cam[:, 2]
    valid = z_cv > 0.3
    pts_cam = pts_cam[valid]
    z_cv = z_cv[valid]

    u = np.round(intrinsics["fx"] * (pts_cam[:, 0] / z_cv) + intrinsics["cx"]).astype(int)
    v = np.round(intrinsics["fy"] * (-pts_cam[:, 1] / z_cv) + intrinsics["cy"]).astype(int)

    in_bounds = (u >= 0) & (u < width) & (v >= 0) & (v < height)
    u, v, z_cv = u[in_bounds], v[in_bounds], z_cv[in_bounds]

    mask = np.zeros((height, width), dtype=bool)
    for px, py, pz in zip(u, v, z_cv):
        if pz < depth_buf_m[py, px]:
            depth_buf_m[py, px] = pz
            mask[py, px] = True

    # Dilate slightly so sparse projected grid forms a solid mask
    kernel = np.ones((5, 5), dtype=np.uint8)
    mask_u8 = cv2.dilate(mask.astype(np.uint8), kernel, iterations=1)
    # Fill dilated depth holes via median/nearest smoothing inside mask
    return mask_u8 > 0


def test_geometry_and_export_math() -> None:
    print("=== [Test 1] 3D Back-Projection & JSON Export Math Verification ===")
    w, h = 640, 480
    intrinsics = {"fx": 520.0, "fy": 520.0, "cx": 320.0, "cy": 240.0}
    cam_pos = np.array([0.0, 1.4, 0.0], dtype=np.float64)
    cam_rot = [0.0871557, 0.0, 0.0, 0.9961947]  # ~10 deg pitch down
    pose = {"position": cam_pos.tolist(), "rotation_xyzw": cam_rot}

    depth_buf_m = np.full((h, w), 5.0, dtype=np.float32)

    gt_objects = [
        ("bed", np.array([1.2, 0.0, 3.2]), np.array([1.5, 0.55, 1.9])),
        ("dining table", np.array([-1.3, 0.0, 3.3]), np.array([1.2, 0.65, 0.8])),
        ("chair", np.array([0.0, 0.0, 2.3]), np.array([0.55, 0.80, 0.55])),
    ]

    # Render each object independently to isolate exact visible-surface ground truth
    masks = []
    for label, center, size in gt_objects:
        obj_depth = np.full((h, w), 5.0, dtype=np.float32)
        m = project_unity_box_to_mask_and_depth(
            center, size, cam_pos, cam_rot, intrinsics, w, h, obj_depth
        )
        valid = m & (obj_depth < 4.9)
        if np.any(valid):
            median_d = float(np.median(obj_depth[valid]))
            obj_depth[m & (obj_depth >= 4.9)] = median_d
        depth_buf_m = np.minimum(depth_buf_m, obj_depth)
        masks.append((label, m, center, size))

    depth_mm = np.clip(depth_buf_m * 1000.0, 0, 65535).astype(np.uint16)
    tmp_depth = Path(__file__).resolve().parent / "_tmp_math_depth.png"
    cv2.imwrite(str(tmp_depth), depth_mm)

    loaded_m = load_depth_meters(str(tmp_depth), (h, w), depth_unit="millimeters")
    tmp_depth.unlink(missing_ok=True)

    proposals = []
    for label, m, gt_pos, gt_size in masks:
        pts = backproject_mask_to_unity(m, loaded_m, intrinsics, pose, stride=1)
        prop = build_object_proposal(label, 0.95, pts, frame_index=0)
        assert prop is not None, f"Failed to build proposal for {label}"
        err = float(np.linalg.norm(np.array(prop.position) - gt_pos))
        print(f"  - {label:13s}: est_pos={prop.position}, gt_pos={gt_pos.tolist()}, err={err:.3f}m, est_size={prop.size}")
        # Single-view depth sees only front/top faces, so half-depth (~0.45m) offset from box center is expected
        assert err < 0.55, f"Position error too large for {label}: {err:.3f}m"
        proposals.append(prop)

    tmp_json = Path(__file__).resolve().parent / "_tmp_math_scene.json"
    scene = export_scene_json("math_test", proposals, [], str(tmp_json))
    assert len(scene["objects"]) == 3
    tmp_json.unlink(missing_ok=True)
    print("  [PASS] 3D back-projection and Unity world coordinate math verified!\n")


def prepare_sample_scan(scan_dir: Path) -> None:
    print("=== [Step 2] Preparing Sample RGB + 16-bit Depth Scan ===")
    scan_dir.mkdir(parents=True, exist_ok=True)
    rgb_path = scan_dir / "rgb_0000.jpg"
    depth_path = scan_dir / "depth_0000.png"

    # Try fetching a lightweight public sample room photo for realistic YOLO-seg detection
    sample_urls = [
        "https://images.pexels.com/photos/1571460/pexels-photo-1571460.jpeg?auto=compress&cs=tinysrgb&w=640",
        "https://upload.wikimedia.org/wikipedia/commons/thumb/3/3a/Living_room_in_the_style_of_Louis_XV%2C_Museum_of_Decorative_Arts%2C_Paris.jpg/640px-Living_room_in_the_style_of_Louis_XV%2C_Museum_of_Decorative_Arts%2C_Paris.jpg",
    ]
    fetched = False
    is_blank_fallback = rgb_path.exists() and rgb_path.stat().st_size < 15000
    if (not rgb_path.exists()) or is_blank_fallback:
        for url in sample_urls:
            try:
                resp = requests.get(
                    url,
                    headers={"User-Agent": "ProjectRealityMapper/1.0"},
                    timeout=15,
                )
                resp.raise_for_status()
                rgb_path.write_bytes(resp.content)
                img = cv2.imread(str(rgb_path))
                if img is not None:
                    fetched = True
                    print(f"  Downloaded sample room RGB -> {rgb_path} ({img.shape[1]}x{img.shape[0]})")
                    break
            except Exception as exc:
                print(f"  [Info] Sample fetch failed ({exc}); trying next source...")
    else:
        fetched = True

    if not fetched:
        # Clean synthetic indoor scene fallback
        img = np.full((480, 640, 3), (230, 232, 235), dtype=np.uint8)
        cv2.rectangle(img, (0, 300), (640, 480), (190, 180, 165), -1)
        cv2.imwrite(str(rgb_path), img)
    else:
        img = cv2.imread(str(rgb_path))

    h, w = img.shape[:2]

    # Create plausible 16-bit depth map (closer at bottom floor ~1.8m, farther at top wall ~4.2m)
    y_grad = np.linspace(4200.0, 1800.0, h, dtype=np.float32)[:, None]
    depth_mm = np.repeat(y_grad, w, axis=1).astype(np.uint16)
    cv2.imwrite(str(depth_path), depth_mm)

    meta = {
        "scan_id": scan_dir.name,
        "device_model": "SM-S937N",
        "depth_unit": "millimeters",
        "frames": [
            {
                "frame_index": 0,
                "rgb_file": "rgb_0000.jpg",
                "depth_file": "depth_0000.png",
                "image_width": w,
                "image_height": h,
                "intrinsics": {
                    "fx": float(w) * 0.85,
                    "fy": float(w) * 0.85,
                    "cx": float(w) * 0.5,
                    "cy": float(h) * 0.5,
                },
                "camera_pose_unity": {
                    "position": [0.0, 1.4, 0.0],
                    "rotation_xyzw": [0.0871557, 0.0, 0.0, 0.9961947],
                },
            }
        ],
    }
    (scan_dir / "frames_meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    print(f"  Saved 16-bit Depth ({w}x{h}) & frames_meta.json -> {scan_dir}\n")


def test_full_pipeline(scan_dir: Path, out_json: Path, model_path: str) -> None:
    print("=== [Test 3] Full End-to-End YOLO11n-seg + Open3D Pipeline ===")
    scene = process_scan_folder(str(scan_dir), str(out_json), model_name=model_path)
    print("  Generated scene.json preview:")
    print(json.dumps(scene, indent=2, ensure_ascii=False))
    assert out_json.exists(), "scene.json was not created!"
    print(f"\n  [PASS] Full AI_Pipeline executed cleanly -> {out_json}")


if __name__ == "__main__":
    project_root = Path(__file__).resolve().parents[2]
    sample_dir = project_root / "Data" / "RawScans" / "sample_room_01"
    out_map = project_root / "Data" / "Maps" / "test_pipeline_scene.json"
    model_file = project_root / "AI_Pipeline" / "models" / "yolo11n-seg.pt"

    test_geometry_and_export_math()
    prepare_sample_scan(sample_dir)
    test_full_pipeline(sample_dir, out_map, str(model_file) if model_file.exists() else "yolo11n-seg.pt")
