"""CLI & optional HTTP upload server for Project Reality Mapper AI Pipeline."""

import argparse
import json
from pathlib import Path
from collections import Counter
from typing import List, Optional, Tuple

import cv2
import numpy as np

from debug_viz import draw_frame, draw_top_view
from export_scene import export_scene_json
from project_3d import backproject_mask_to_unity, build_object_proposal, load_depth_meters, object_depth_mask
from scene_geometry import (DeskSurface, analyse_room, detect_desks, detect_walls, fit_room_to_objects,
                            room_bounds, rotate_pose_y, rotate_y,
                            SNAP_TOLERANCE, snap_yaw, wall_alignment_deg)
from segment_2d import Segmenter2D


DESK_TOP_RANGE = (0.45, 1.15)  # m above floor where a monitor's bottom (= desk top) can be
SCREEN_LABELS = {"tv", "laptop"}


def refine_label(label: str, pts: np.ndarray, floor_y: float, desks: List[DeskSurface]) -> Tuple[Optional[str], Optional[float]]:
    """Fixes COCO labels using 3D position. Returns (label or None to drop, support height y)."""
    if len(pts) < 12:
        return label, None
    bottom = float(np.percentile(pts[:, 1], 5)) - floor_y
    top = float(np.percentile(pts[:, 1], 95)) - floor_y
    cx, cz = float(np.median(pts[:, 0])), float(np.median(pts[:, 2]))
    desk = next((dk for dk in desks if dk.contains(cx, cz) and bottom > dk.top_y - floor_y - 0.2), None)
    at_desk_height = DESK_TOP_RANGE[0] <= bottom <= DESK_TOP_RANGE[1]
    support = desk.top_y if desk is not None else floor_y + bottom

    if label in ("dining table", "desk"):
        # Desk tops found geometrically are more reliable than a 2D table mask.
        return (None if any(dk.contains(cx, cz, 0.3) for dk in desks) else "desk"), None
    if label in SCREEN_LABELS:
        # A wall TV hangs higher and is wider; a screen standing at desk height is a monitor.
        # A wall TV hangs above head height of a desk; anything at desk height is a monitor
        # (its mask may be wide when it is very close to the phone).
        if (desk is not None or at_desk_height) and top - bottom > 0.2:
            return "monitor", support
        return label, None
    if label == "chair" and bottom > 0.95:
        # A desk often hides a chair up to its backrest, but nothing chair-like starts 95 cm up.
        return None, None
    return label, None


def mask_iou(a: np.ndarray, b: np.ndarray) -> float:
    inter = np.count_nonzero(a & b)
    return inter / max(1, np.count_nonzero(a | b))


def turn_chairs_to_desks(objects: List[dict]) -> List[dict]:
    """A chair near a desk faces it, and is pushed out if it overlaps the desk."""
    desks = [o for o in objects if o["label"] == "desk"]
    for ch in (o for o in objects if o["label"] == "chair"):
        c = np.array([ch["position"][0], ch["position"][2]])
        best, best_d = None, 1.5
        for dk in desks:
            yaw = np.radians(dk["yaw_deg"])
            ax, az = np.array([np.cos(yaw), -np.sin(yaw)]), np.array([np.sin(yaw), np.cos(yaw)])
            rel = c - np.array([dk["position"][0], dk["position"][2]])
            u, v = float(rel @ ax), float(rel @ az)               # chair in the desk's own frame
            gap = abs(v) - dk["size"][2] / 2
            if abs(u) < dk["size"][0] / 2 + 0.3 and gap < best_d:
                best, best_d = (dk, ax, az, u, v), gap
        if best is None:
            continue
        dk, ax, az, u, v = best
        side = 1.0 if v >= 0 else -1.0
        dist = max(abs(v), dk["size"][2] / 2 + 0.25)                # keep the seat out of the desk
        p = np.array([dk["position"][0], dk["position"][2]]) + u * ax + side * dist * az
        ch["position"][0], ch["position"][2] = round(float(p[0]), 3), round(float(p[1]), 3)
        facing = -side * az                                           # look at the desk
        ch["yaw_deg"] = round(float(np.degrees(np.arctan2(facing[0], facing[1]))), 1)
    return objects


def snap_to_walls(objects: List[dict], walls_found: bool) -> List[dict]:
    if walls_found:
        for o in objects:
            o["yaw_deg"] = round(snap_yaw(o["yaw_deg"], SNAP_TOLERANCE.get(o["label"], 20.0)), 1)
    return objects


def infer_desks_under_monitors(objects: List[dict], desks: List[DeskSurface], floor_y: float) -> List[dict]:
    """Classroom/office rule: monitors at desk height stand on a desk, even when the desk top is hidden."""
    monitors = [o for o in objects if o["label"] == "monitor"
                and not any(dk.contains(o["position"][0], o["position"][2], 0.2) for dk in desks)]
    groups: List[List[dict]] = []
    for mon in sorted(monitors, key=lambda o: o["position"][0]):
        for g in groups:  # monitors side by side on one long desk
            if any(np.hypot(mon["position"][0] - o["position"][0], mon["position"][2] - o["position"][2]) < 1.3
                   and abs(mon["position"][1] - o["position"][1]) < 0.25 for o in g):
                g.append(mon)
                break
        else:
            groups.append([mon])

    inferred = []
    for g in groups:
        yaw = float(np.median([o["yaw_deg"] for o in g]))
        ax = np.array([np.cos(np.radians(yaw)), -np.sin(np.radians(yaw))])  # along the screens
        fwd = np.array([np.sin(np.radians(yaw)), np.cos(np.radians(yaw))])  # away from the viewer
        centers = np.array([[o["position"][0], o["position"][2]] for o in g])
        along = centers @ ax
        width = max(1.2, float(along.max() - along.min()) + 0.7)
        depth = 0.65
        mid = centers.mean(axis=0) - fwd * (depth / 2 - 0.15)  # screens stand near the back edge
        # Screen bottom sits on a ~10 cm stand; school/office desks are 65-85 cm high.
        top = floor_y + float(np.clip(np.median([o["position"][1] for o in g]) - floor_y - 0.10, 0.65, 0.85))
        for o in g:  # stand the monitors on the desk top
            o["size"][1] = round(o["size"][1] + o["position"][1] - top, 3)
            o["position"][1] = round(top, 3)
        inferred.append({
            "label": "desk", "confidence": round(float(np.mean([o["confidence"] for o in g])) * 0.8, 3),
            "position": [round(float(mid[0]), 3), floor_y, round(float(mid[1]), 3)],
            "yaw_deg": round(yaw, 1), "size": [round(width, 3), round(top - floor_y, 3), depth],
            "source_frames": max(o["source_frames"] for o in g), "inferred": True,
        })
    return inferred


def process_scan_folder(scan_dir: str, output_json: str, model_name: str = "yolo11n-seg.pt",
                        debug_dir: Optional[str] = None) -> dict:
    scan_path = Path(scan_dir)
    meta_path = scan_path / "frames_meta.json"
    if not meta_path.exists():
        raise FileNotFoundError(f"Missing frames_meta.json in {scan_path}")

    with meta_path.open("r", encoding="utf-8") as f:
        meta = json.load(f)

    scan_id = meta.get("scan_id", scan_path.name)
    depth_unit = meta.get("depth_unit", "millimeters")
    segmenter = Segmenter2D(model_name=model_name)

    # Pass 1: depth -> room cloud, plus 2D detections per frame
    frames = []
    room_points: List[np.ndarray] = []
    for frame in meta.get("frames", []):
        idx = int(frame["frame_index"])
        bgr = cv2.imread(str(scan_path / Path(frame["rgb_file"]).name))
        if bgr is None:
            print(f"[Warn] Skipping missing RGB: {frame['rgb_file']}")
            continue
        h, w = bgr.shape[:2]
        depth_file = str(scan_path / Path(frame["depth_file"]).name)
        depth_m = load_depth_meters(depth_file, (h, w), depth_unit=depth_unit)
        depth_px = w / max(1, cv2.imread(depth_file, cv2.IMREAD_UNCHANGED).shape[1])
        intr, pose = frame["intrinsics"], frame["camera_pose_unity"]

        bg = backproject_mask_to_unity(np.ones((h, w), bool), depth_m, intr, pose, stride=max(2, int(depth_px)))
        if len(bg):
            room_points.append(bg)
        dets = segmenter.detect(bgr)
        print(f"[Frame {idx}] {len(dets)} detections: {', '.join(d.label for d in dets) or '-'}")
        frames.append((idx, bgr, depth_m, depth_px, intr, pose, dets))

    # Pass 2: turn the scene so the walls run along Unity's X/Z axes (matches the box-shaped room)
    align = wall_alignment_deg(room_points)
    if align:  # None: no clear walls, keep ARCore's axes
        room_points = [rotate_y(p, align) for p in room_points]
        frames = [(i, b, dm, dpx, intr, rotate_pose_y(pose, align), dets)
                  for i, b, dm, dpx, intr, pose, dets in frames]

    # Pass 3: room structure (floor, ceiling, desk tops) from all frames together
    room = analyse_room(room_points, [f[5]["position"][1] for f in frames])
    desks = detect_desks(room)
    cams = np.array([[f[5]["position"][0], f[5]["position"][2]] for f in frames]) if frames else np.empty((0, 2))
    walls = detect_walls(room, cams) if align is not None else {}
    bounds = room_bounds(room, walls=walls)
    print(f"[Room] wall alignment={align} deg, floor_y={room.floor_y}, ceiling_y={room.ceiling_y}, "
          f"desk tops={len(desks)}, walls={walls}")

    # Pass 4: 3D objects with corrected labels
    proposals = []
    debug = Path(debug_dir) if debug_dir else None
    if debug:
        debug.mkdir(parents=True, exist_ok=True)
    for idx, bgr, depth_m, depth_px, intr, pose, dets in frames:
        cam_xz = (float(pose["position"][0]), float(pose["position"][2]))
        notes = []
        screens = [d.mask for d in dets if d.label in SCREEN_LABELS]
        for det in dets:
            if det.label == "chair" and any(mask_iou(det.mask, m) > 0.3 for m in screens):
                # YOLO gave one dark rectangle two labels; the screen label is the right one.
                notes.append({"label": det.label, "confidence": det.confidence, "mask": det.mask,
                              "note": "-> dropped (same as a screen)"})
                continue
            mask = object_depth_mask(det.mask, depth_m, det.label, depth_px)
            pts = backproject_mask_to_unity(mask, depth_m, intr, pose, stride=2)
            label, support = refine_label(det.label, pts, room.floor_y, desks)
            note = "" if label == det.label else f"-> {label or 'dropped'}"
            if label is not None:
                prop = build_object_proposal(label, det.confidence, pts, idx, floor_y=room.floor_y,
                                             camera_xz=cam_xz, support_y=support)
                if prop is not None:
                    proposals.append(prop)
                else:
                    note = "(too few depth points)"
            notes.append({"label": det.label, "confidence": det.confidence, "mask": mask, "note": note})
        if debug:
            draw_frame(bgr, notes, debug / f"frame_{idx:04d}.jpg")

    desk_objects = [{
        "label": "desk", "confidence": 0.9,
        "position": [dk.center_x, room.floor_y, dk.center_z], "yaw_deg": dk.yaw_deg,
        "size": [dk.width, round(dk.top_y - room.floor_y, 3), dk.depth],
        "source_frames": len(frames),
    } for dk in desks]

    scene_data = export_scene_json(
        scan_id=scan_id, proposals=proposals, all_room_points=room_points,
        output_path=output_json, room_bounds=bounds, extra_objects=desk_objects,
        postprocess=lambda objs: fit_room_to_objects(bounds, turn_chairs_to_desks(snap_to_walls(
            objs + infer_desks_under_monitors(objs, desks, room.floor_y), align is not None)), walls),
        extra_fields={"alignment_yaw_deg": align or 0.0},
    )
    if debug:
        draw_top_view(scene_data, [np.array([f[5]["position"][0], f[5]["position"][2]]) for f in frames],
                      room.points, debug / "top_view.png")
    counts = Counter(o["label"] for o in scene_data["objects"])
    print(f"[Done] {dict(counts)} -> {output_json}")
    return scene_data


def run_upload_server(host: str, port: int, data_root: Path, model_name: str) -> None:
    """Phone link: app install page, scan upload and ZIP import (no cable needed)."""
    import uvicorn
    from upload_server import create_app, lan_ip

    url = f"http://{lan_ip()}:{port}"
    apk = data_root.parent / "Build" / "RealityMapperScanner.apk"
    app = create_app(data_root, apk, url, lambda src, out: process_scan_folder(src, out, model_name=model_name,
                                                                  debug_dir=str(data_root / "Processed" / Path(src).name)))
    print(f"[Server] PC: http://localhost:{port}   Phone: {url}")
    uvicorn.run(app, host=host, port=port)


def main() -> None:
    project_root = Path(__file__).resolve().parents[2]
    data_root = project_root / "Data"
    default_model = project_root / "AI_Pipeline" / "models" / "yolo11n-seg.pt"

    parser = argparse.ArgumentParser(description="Reality Mapper YOLO-seg + Open3D Pipeline")
    parser.add_argument("--scan", type=str, help="Path to scan folder containing frames_meta.json")
    parser.add_argument("--out", type=str, help="Output scene.json path")
    parser.add_argument(
        "--model",
        type=str,
        default=str(default_model) if default_model.exists() else "yolo11n-seg.pt",
        help="YOLO segmentation model",
    )
    parser.add_argument("--serve", action="store_true", help="Run lightweight FastAPI upload server")
    parser.add_argument("--port", type=int, default=8000, help="Server port")
    args = parser.parse_args()

    if args.serve:
        run_upload_server("0.0.0.0", args.port, data_root, args.model)
    elif args.scan:
        out = args.out or str(data_root / "Maps" / f"{Path(args.scan).name}_scene.json")
        process_scan_folder(args.scan, out, model_name=args.model,
                            debug_dir=str(data_root / "Processed" / Path(args.scan).name))
    else:
        parser.print_help()


if __name__ == "__main__":
    main()
