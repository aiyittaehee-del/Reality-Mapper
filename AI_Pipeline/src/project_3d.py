"""3D back-projection from 2D masks + 16-bit depth into Unity World coordinates."""

from dataclasses import dataclass
from typing import Dict, List, Optional, Tuple
import cv2
import numpy as np

try:
    import open3d as o3d
    HAS_OPEN3D = True
except ImportError:
    HAS_OPEN3D = False


@dataclass
class Object3DProposal:
    label: str
    confidence: float
    points_unity: np.ndarray  # shape (N, 3) in Unity world space
    position: List[float]     # [x, y, z] bottom-center
    yaw_deg: float
    size: List[float]         # [width, height, depth]
    frame_index: int
    camera_xz: Optional[Tuple[float, float]] = None
    support_y: Optional[float] = None


def quat_xyzw_to_matrix(q: List[float]) -> np.ndarray:
    """Converts [x, y, z, w] quaternion (Unity rotation) to a 3x3 rotation matrix."""
    x, y, z, w = q
    norm = np.sqrt(x * x + y * y + z * z + w * w)
    if norm > 1e-8:
        x, y, z, w = x / norm, y / norm, z / norm, w / norm

    return np.array(
        [
            [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
            [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
            [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
        ],
        dtype=np.float64,
    )


def load_depth_meters(depth_path: str, target_hw: Tuple[int, int], depth_unit: str = "millimeters") -> np.ndarray:
    """Loads 16-bit PNG depth and aligns it to RGB (H, W)."""
    depth_raw = cv2.imread(depth_path, cv2.IMREAD_UNCHANGED)
    if depth_raw is None:
        raise FileNotFoundError(f"Depth image not found: {depth_path}")

    if depth_raw.ndim == 3:
        depth_raw = depth_raw[:, :, 0]

    scale = 0.001 if depth_unit == "millimeters" else 1.0
    depth_m = depth_raw.astype(np.float32) * scale

    h, w = target_hw
    if depth_m.shape[:2] == (h, w):
        return depth_m

    # Depth and RGB share the horizontal field of view but may differ in aspect (16:9 vs 4:3):
    # scale by width, then centre vertically instead of stretching. Uncovered rows stay 0 (invalid).
    dh, dw = depth_m.shape[:2]
    scaled_h = h if abs(dw / dh - w / h) < 0.03 else max(1, round(dh * w / dw))
    depth_m = cv2.resize(depth_m, (w, scaled_h), interpolation=cv2.INTER_NEAREST)
    if scaled_h > h:
        top = (scaled_h - h) // 2
        depth_m = depth_m[top : top + h]
    elif scaled_h < h:
        top = (h - scaled_h) // 2
        depth_m = cv2.copyMakeBorder(depth_m, top, h - scaled_h - top, 0, 0, cv2.BORDER_CONSTANT, value=0)

    return depth_m


def backproject_mask_to_unity(
    mask: np.ndarray,
    depth_m: np.ndarray,
    intrinsics: Dict[str, float],
    camera_pose_unity: Dict[str, List[float]],
    min_depth: float = 0.25,
    max_depth: float = 8.0,
    stride: int = 2,
) -> np.ndarray:
    """Converts masked RGB+Depth pixels to Unity world coordinates."""
    if stride > 1:
        sub_mask = np.zeros_like(mask, dtype=bool)
        sub_mask[::stride, ::stride] = mask[::stride, ::stride]
        mask = sub_mask

    valid = mask & (depth_m > min_depth) & (depth_m < max_depth)
    ys, xs = np.nonzero(valid)
    if len(xs) < 15:
        return np.empty((0, 3), dtype=np.float64)

    d = depth_m[ys, xs].astype(np.float64)
    fx = float(intrinsics["fx"])
    fy = float(intrinsics["fy"])
    cx = float(intrinsics["cx"])
    cy = float(intrinsics["cy"])

    # 1. OpenCV Camera Local (+X right, +Y down, +Z forward)
    x_cv = (xs.astype(np.float64) - cx) * d / fx
    y_cv = (ys.astype(np.float64) - cy) * d / fy
    z_cv = d

    # 2. Unity Camera Local (+X right, +Y up, +Z forward -> flip Y)
    pts_cam = np.stack([x_cv, -y_cv, z_cv], axis=1)

    # 3. Unity World Coordinates
    rot = quat_xyzw_to_matrix(camera_pose_unity["rotation_xyzw"])
    trans = np.array(camera_pose_unity["position"], dtype=np.float64)
    pts_world = (pts_cam @ rot.T) + trans
    return pts_world


# Per-class priors: depth extent seen from the front (m), minimum size [w, h, d] (m), stands on floor.
CLASS_PRIORS: Dict[str, Tuple[float, Tuple[float, float, float], bool]] = {
    "chair": (0.9, (0.42, 0.80, 0.42), True),
    "desk": (1.2, (0.60, 0.70, 0.45), True),
    "dining table": (1.2, (0.60, 0.70, 0.45), True),
    "couch": (1.3, (1.20, 0.70, 0.70), True),
    "bed": (2.3, (0.90, 0.40, 1.80), True),
    "potted plant": (0.6, (0.25, 0.30, 0.25), True),
    "tv": (0.35, (0.40, 0.25, 0.05), False),
    "monitor": (0.35, (0.35, 0.30, 0.05), False),
    "laptop": (0.45, (0.28, 0.02, 0.20), False),
}
DEFAULT_PRIOR = (0.8, (0.15, 0.15, 0.15), False)

# Partially seen objects can look too tall (e.g. a person behind a chair): maximum height (m).
MAX_HEIGHT = {"chair": 1.15, "desk": 0.95, "dining table": 0.95, "monitor": 0.75}

MAX_WIDTH = {"monitor": 0.8}

# Flat things: maximum believable thickness (m).
THIN_CLASSES = {"tv": 0.15, "monitor": 0.25}

# Objects whose front we usually see: turn their local +Z away from the camera.
FACING_CLASSES = {"chair", "couch", "tv", "monitor", "laptop"}


def object_depth_mask(mask: np.ndarray, depth_m: np.ndarray, label: str, depth_px: float) -> np.ndarray:
    """Removes mask pixels that really belong to the wall behind (or things in front of) the object.

    The depth map is ~6x coarser than RGB, so mask edges pick up background depth. We erode the
    mask by one depth pixel and keep only depths within the class's plausible extent.
    """
    k = max(1, int(round(depth_px)))
    eroded = cv2.erode(mask.astype(np.uint8), np.ones((k, k), np.uint8)) > 0
    if np.count_nonzero(eroded) >= 40:
        mask = eroded

    d = depth_m[mask & (depth_m > 0.2)]
    if d.size < 20:
        return mask
    if label == "tv":
        # Flat on a wall and usually far away, where depth is noisy: centre on the median.
        mid = float(np.median(d))
        return mask & (np.abs(depth_m - mid) < max(0.3, 0.08 * mid))
    near = float(np.percentile(d, 15))
    extent = CLASS_PRIORS.get(label, DEFAULT_PRIOR)[0]
    return mask & (depth_m > near - 0.25) & (depth_m < near + extent)


def oriented_footprint(points: np.ndarray) -> Tuple[float, float, float, float, float]:
    """Minimum-area rectangle on the floor plane: (cx, cz, width, depth, yaw_deg).

    width is the longer side; yaw turns Unity local +X onto it (Unity yaw: +Z -> (sin, cos)).
    """
    xz = points[:, [0, 2]].astype(np.float32)
    (cx, cz), (a, b), ang = cv2.minAreaRect(xz)
    rad = np.radians(ang)
    axis_a = np.array([np.cos(rad), np.sin(rad)])  # direction of side `a` in (x, z)
    if b > a:
        a, b = b, a
        axis_a = np.array([-axis_a[1], axis_a[0]])
    # local +X = (cos(yaw), -sin(yaw)) in (x, z) for a Unity rotation about +Y
    yaw = float(np.degrees(np.arctan2(-axis_a[1], axis_a[0])))
    return float(cx), float(cz), float(a), float(b), yaw


def face_away_from_camera(yaw_deg: float, center_xz: Tuple[float, float], cam_xz: Tuple[float, float]) -> float:
    fwd = np.array([np.sin(np.radians(yaw_deg)), np.cos(np.radians(yaw_deg))])
    to_obj = np.array(center_xz) - np.array(cam_xz)
    if float(fwd @ to_obj) < 0:
        yaw_deg += 180.0
    return float((yaw_deg + 180.0) % 360.0 - 180.0)


def clean_points(points: np.ndarray) -> np.ndarray:
    """Removes statistical outliers via Open3D (or quantile clipping fallback)."""
    if len(points) < 20:
        return points

    if HAS_OPEN3D:
        pcd = o3d.geometry.PointCloud()
        pcd.points = o3d.utility.Vector3dVector(points)
        if len(points) > 200:
            pcd = pcd.voxel_down_sample(voxel_size=0.03)
        cl, _ = pcd.remove_statistical_outlier(nb_neighbors=16, std_ratio=1.6)
        cleaned = np.asarray(cl.points)
        if len(cleaned) >= 10:
            return cleaned

    lo = np.percentile(points, 5, axis=0)
    hi = np.percentile(points, 95, axis=0)
    keep = np.all((points >= lo) & (points <= hi), axis=1)
    return points[keep]


def build_object_proposal(
    label: str,
    confidence: float,
    points_unity: np.ndarray,
    frame_index: int,
    floor_y: float = 0.0,
    camera_xz: Optional[Tuple[float, float]] = None,
    support_y: Optional[float] = None,
) -> Optional[Object3DProposal]:
    """Bottom-center position, oriented size and yaw from cleaned 3D points.

    Floor-standing classes are dropped onto floor_y and grown to their minimum height, because
    a desk usually hides a chair's legs. support_y puts e.g. a monitor on a desk top.
    """
    cleaned = clean_points(points_unity)
    if len(cleaned) < 12:
        return None

    lo = np.percentile(cleaned, 5, axis=0)
    hi = np.percentile(cleaned, 95, axis=0)
    core = cleaned[np.all((cleaned >= lo) & (cleaned <= hi), axis=1)]
    if len(core) < 8:
        core = cleaned
    cx, cz, width, depth, yaw = oriented_footprint(core)

    _, (min_w, min_h, min_d), on_floor = CLASS_PRIORS.get(label, DEFAULT_PRIOR)
    bottom, top = float(lo[1]), float(hi[1])
    if on_floor or abs(bottom - floor_y) < 0.25:
        bottom = floor_y
    elif support_y is not None:
        bottom = support_y
    height = min(max(top - bottom, min_h), MAX_HEIGHT.get(label, 9.0))
    if label in THIN_CLASSES:
        if camera_xz is not None:
            # Depth noise spreads along the line of sight, which can make a flat screen look
            # deeper than wide. We saw its front, so it faces the camera: measure across the view.
            view = np.array([cx - camera_xz[0], cz - camera_xz[1]])
            view /= max(1e-6, float(np.linalg.norm(view)))
            across = np.array([view[1], -view[0]])
            span = core[:, [0, 2]] @ across
            width = float(np.percentile(span, 97) - np.percentile(span, 3))
            width = min(width, MAX_WIDTH.get(label, width))
            yaw = float(np.degrees(np.arctan2(view[0], view[1])))
        depth = min(depth, THIN_CLASSES[label])

    if label in FACING_CLASSES and camera_xz is not None:
        yaw = face_away_from_camera(yaw, (cx, cz), camera_xz)

    return Object3DProposal(
        label=label,
        confidence=round(float(confidence), 3),
        points_unity=cleaned,
        position=[round(cx, 3), round(bottom, 3), round(cz, 3)],
        yaw_deg=round(yaw, 1),
        size=[round(max(width, min_w), 3), round(height, 3), round(max(depth, min_d), 3)],
        frame_index=frame_index,
        camera_xz=camera_xz,
        support_y=support_y,
    )
