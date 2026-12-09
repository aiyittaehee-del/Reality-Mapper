"""Room structure from the depth point cloud: floor, ceiling and desk tops (Open3D).

COCO-trained YOLO has no "desk" class, and it often misses tables seen at an angle,
so desks are found geometrically as horizontal surfaces at table height.
"""

from dataclasses import dataclass
from typing import List, Optional, Tuple

import cv2
import numpy as np

try:
    import open3d as o3d
    HAS_OPEN3D = True
except ImportError:
    HAS_OPEN3D = False

DESK_HEIGHT_RANGE = (0.55, 0.95)   # m above floor
MIN_DESK_SIDE = 0.35               # m
MIN_DESK_AREA = 0.20               # m^2


@dataclass
class RoomStructure:
    floor_y: float
    ceiling_y: Optional[float]
    points: np.ndarray        # down-sampled room cloud
    horizontal: np.ndarray    # bool per point: normal is (anti)parallel to gravity
    normals: Optional[np.ndarray] = None


@dataclass
class DeskSurface:
    center_x: float
    center_z: float
    top_y: float
    width: float              # longer side
    depth: float
    yaw_deg: float
    corners_xz: np.ndarray    # (4, 2)

    def contains(self, x: float, z: float, margin: float = 0.15) -> bool:
        poly = self.corners_xz.astype(np.float32)
        return cv2.pointPolygonTest(poly, (float(x), float(z)), True) >= -margin


def _dominant_level(heights: np.ndarray, bin_m: float = 0.03) -> Optional[float]:
    if heights.size < 30:
        return None
    lo, hi = float(heights.min()), float(heights.max())
    bins = max(1, int(np.ceil((hi - lo) / bin_m)))
    counts, edges = np.histogram(heights, bins=bins, range=(lo, lo + bins * bin_m))
    k = int(np.argmax(counts))
    sel = heights[(heights >= edges[k] - bin_m) & (heights <= edges[k + 1] + bin_m)]
    return float(np.median(sel))


def analyse_room(room_points: List[np.ndarray], camera_heights: List[float]) -> RoomStructure:
    pts = np.vstack([p for p in room_points if len(p)]) if room_points else np.empty((0, 3))
    cam_y = float(np.median(camera_heights)) if camera_heights else 1.3

    if len(pts) < 50:
        return RoomStructure(0.0, None, pts, np.zeros(len(pts), bool))

    if HAS_OPEN3D:
        pcd = o3d.geometry.PointCloud(o3d.utility.Vector3dVector(pts))
        pcd = pcd.voxel_down_sample(0.04)
        pcd.estimate_normals(o3d.geometry.KDTreeSearchParamHybrid(radius=0.12, max_nn=30))
        pts = np.asarray(pcd.points)
        horizontal = np.abs(np.asarray(pcd.normals)[:, 1]) > 0.92
    else:
        horizontal = np.ones(len(pts), bool)

    y = pts[:, 1]
    # The phone is held 1.1-1.6 m high, so the floor is at least ~0.95 m below it (desk tops are higher).
    low = y < cam_y - 0.95
    floor = _dominant_level(y[horizontal & low]) if np.count_nonzero(horizontal & low) >= 100 else None
    if floor is None and np.count_nonzero(low) >= 20:
        floor = float(np.percentile(y[low], 5))     # floor only glimpsed: use the lowest dense points
    if floor is None:
        floor = cam_y - 1.35                         # floor never seen: typical holding height
    up = y[horizontal & (y > cam_y + 0.5)]
    ceiling = float(np.percentile(up, 80)) if up.size >= 100 else None
    if ceiling is not None and not (2.0 <= ceiling - floor <= 5.0):
        ceiling = None
    return RoomStructure(round(floor, 3), None if ceiling is None else round(ceiling, 3), pts, horizontal,
                         np.asarray(pcd.normals) if HAS_OPEN3D else None)


def detect_desks(room: RoomStructure) -> List[DeskSurface]:
    if not HAS_OPEN3D or len(room.points) < 50:
        return []
    h = room.points[:, 1] - room.floor_y
    cand = room.points[room.horizontal & (h > DESK_HEIGHT_RANGE[0]) & (h < DESK_HEIGHT_RANGE[1])]
    if len(cand) < 15:
        return []

    pcd = o3d.geometry.PointCloud(o3d.utility.Vector3dVector(cand))
    labels = np.asarray(pcd.cluster_dbscan(eps=0.10, min_points=10))
    desks: List[DeskSurface] = []
    for lab in range(labels.max() + 1 if labels.size else 0):
        cl = cand[labels == lab]
        if len(cl) < 15:
            continue
        top = float(np.median(cl[:, 1]))
        cl = cl[np.abs(cl[:, 1] - top) < 0.05]   # one flat level, not a slope
        if len(cl) < 15:
            continue
        rect = cv2.minAreaRect(cl[:, [0, 2]].astype(np.float32))
        (cx, cz), (a, b), ang = rect
        if min(a, b) < MIN_DESK_SIDE or a * b < MIN_DESK_AREA:
            continue
        rad = np.radians(ang)
        axis = np.array([np.cos(rad), np.sin(rad)])
        if b > a:
            a, b = b, a
            axis = np.array([-axis[1], axis[0]])
        yaw = float(np.degrees(np.arctan2(-axis[1], axis[0])))
        desks.append(DeskSurface(
            center_x=round(float(cx), 3), center_z=round(float(cz), 3), top_y=round(top, 3),
            width=round(float(a), 3), depth=round(float(b), 3), yaw_deg=round(yaw, 1),
            corners_xz=cv2.boxPoints(rect),
        ))
    return desks


def wall_alignment_deg(room_points: List[np.ndarray]) -> Optional[float]:
    """Yaw (deg) that turns the dominant wall directions onto the Unity X/Z axes ("Manhattan world").

    Returns None when no clear wall direction is visible.
    """
    pts = np.vstack([p for p in room_points if len(p)]) if room_points else np.empty((0, 3))
    if not HAS_OPEN3D or len(pts) < 200:
        return None
    pcd = o3d.geometry.PointCloud(o3d.utility.Vector3dVector(pts)).voxel_down_sample(0.04)
    pcd.estimate_normals(o3d.geometry.KDTreeSearchParamHybrid(radius=0.2, max_nn=40))
    n = np.asarray(pcd.normals)
    vertical = np.abs(n[:, 1]) < 0.25
    if np.count_nonzero(vertical) < 200:
        return None
    az = np.degrees(np.arctan2(n[vertical, 0], n[vertical, 2])) % 90.0
    counts, _ = np.histogram(az, bins=90, range=(0, 90))          # 1-degree bins
    kernel = np.ones(11) / 11.0
    smooth = np.convolve(np.concatenate([counts[-5:], counts, counts[:5]]), kernel, "valid")
    peak = int(np.argmax(smooth))
    if smooth[peak] < 1.25 * smooth.mean():
        return None
    wall = peak + 0.5 if peak + 0.5 <= 45 else peak + 0.5 - 90   # in (-45, 45]
    return round(-wall, 1)


def rotate_y(points: np.ndarray, deg: float) -> np.ndarray:
    """Unity rotation about +Y (positive = clockwise seen from above): yaw' = yaw + deg."""
    if deg == 0 or len(points) == 0:
        return points
    a = np.radians(deg)
    c, s = np.cos(a), np.sin(a)
    out = points.copy()
    out[:, 0] = c * points[:, 0] + s * points[:, 2]
    out[:, 2] = -s * points[:, 0] + c * points[:, 2]
    return out


def rotate_pose_y(pose: dict, deg: float) -> dict:
    a = np.radians(deg) / 2
    qa = np.array([0.0, np.sin(a), 0.0, np.cos(a)])   # x, y, z, w
    q = np.array(pose["rotation_xyzw"], float)

    def mul(p, r):
        px, py, pz, pw = p
        rx, ry, rz, rw = r
        return np.array([pw * rx + px * rw + py * rz - pz * ry,
                         pw * ry - px * rz + py * rw + pz * rx,
                         pw * rz + px * ry - py * rx + pz * rw,
                         pw * rw - px * rx - py * ry - pz * rz])
    pos = rotate_y(np.array([pose["position"]], float), deg)[0]
    return {"position": pos.tolist(), "rotation_xyzw": mul(qa, q).tolist()}


# Screens and desks almost always stand parallel to a wall; chairs get turned around.
SNAP_TOLERANCE = {"tv": 45.0, "monitor": 45.0, "desk": 45.0, "bed": 45.0, "couch": 30.0}


def snap_yaw(yaw: float, tolerance: float = 20.0) -> float:
    """Furniture usually stands parallel to the walls: snap to 0/90/180/-90 when close."""
    nearest = round(yaw / 90.0) * 90.0
    out = nearest if abs(yaw - nearest) <= tolerance else yaw
    return float((out + 180.0) % 360.0 - 180.0)


def detect_walls(room: RoomStructure, cameras_xz: np.ndarray) -> dict:
    """Wall planes after wall alignment: {"x-": x, "x+": x, "z-": z, "z+": z}, only those seen.

    A wall is the farthest dense layer of vertical points facing along that axis, on the far
    side of where the phone stood (points beyond a doorway are usually sparse).
    """
    walls: dict = {}
    if room.normals is None or len(room.points) < 100 or len(cameras_xz) == 0:
        return walls
    h = room.points[:, 1] - room.floor_y
    top = (room.ceiling_y - room.floor_y) if room.ceiling_y is not None else 2.7
    upright = (h > 0.3) & (h < top - 0.3)
    for axis, cam_axis, name in ((0, 0, "x"), (2, 1, "z")):
        sel = upright & (np.abs(room.normals[:, axis]) > 0.85)
        coords = room.points[sel, axis]
        if coords.size < 50:
            continue
        edges = np.arange(np.floor(coords.min()), np.ceil(coords.max()) + 0.1, 0.1)
        if len(edges) < 3:
            continue
        counts, edges = np.histogram(coords, bins=edges)
        counts = np.convolve(counts, np.ones(3), "same")
        dense = np.nonzero(counts >= max(45, 0.15 * counts.max()))[0]
        centers = 0.5 * (edges[:-1] + edges[1:])
        plus = [centers[i] for i in dense if centers[i] > cameras_xz[:, cam_axis].max() + 0.5]
        minus = [centers[i] for i in dense if centers[i] < cameras_xz[:, cam_axis].min() - 0.5]
        if plus:
            walls[name + "+"] = round(float(max(plus)), 3)
        if minus:
            walls[name + "-"] = round(float(min(minus)), 3)
    return walls


def room_bounds(room: RoomStructure, default_height: float = 2.7, walls: Optional[dict] = None) -> dict:
    """Axis-aligned room box: detected walls where seen, else the extent of the scanned points."""
    pts = room.points
    walls = walls or {}
    height = round(room.ceiling_y - room.floor_y, 2) if room.ceiling_y is not None else default_height
    if len(pts) == 0:
        return {"width": 5.0, "height": height, "depth": 4.5, "center_x": 0.0, "center_z": 2.25,
                "floor_y": room.floor_y}
    h = pts[:, 1] - room.floor_y
    body = pts[(h > 0.05) & (h < height - 0.05)]
    if len(body) < 20:
        body = pts
    lo = np.percentile(body, 2, axis=0)
    hi = np.percentile(body, 98, axis=0)
    x0 = walls.get("x-", float(lo[0]) - 0.3)
    x1 = walls.get("x+", float(hi[0]) + 0.3)
    z0 = walls.get("z-", float(lo[2]) - 0.3)
    z1 = walls.get("z+", float(hi[2]) + 0.3)
    return box_bounds(x0, x1, z0, z1, height, room.floor_y)


def box_bounds(x0: float, x1: float, z0: float, z1: float, height: float, floor_y: float) -> dict:
    return {
        "width": max(3.0, round(x1 - x0, 2)),
        "height": height,
        "depth": max(3.0, round(z1 - z0, 2)),
        "center_x": round(0.5 * (x0 + x1), 3),
        "center_z": round(0.5 * (z0 + z1), 3),
        "floor_y": floor_y,
    }


def fit_room_to_objects(bounds: dict, objects: List[dict], walls: dict, margin: float = 0.1) -> List[dict]:
    """Hangs wall TVs on their wall, then grows the room box so no object pokes through it."""
    x0 = bounds["center_x"] - bounds["width"] / 2
    x1 = bounds["center_x"] + bounds["width"] / 2
    z0 = bounds["center_z"] - bounds["depth"] / 2
    z1 = bounds["center_z"] + bounds["depth"] / 2
    sides = {"x-": x0, "x+": x1, "z-": z0, "z+": z1}

    for o in objects:
        if o["label"] != "tv":
            continue
        # Its back faces the wall it hangs on (local +Z points away from the viewer).
        yaw = np.radians(o["yaw_deg"])
        back = np.array([np.sin(yaw), np.cos(yaw)])
        key = ("x" if abs(back[0]) > abs(back[1]) else "z") + ("+" if max(back, key=abs) > 0 else "-")
        axis = 0 if key[0] == "x" else 2
        sign = 1.0 if key[1] == "+" else -1.0
        wall = walls.get(key)
        if wall is not None and abs(wall - o["position"][axis]) < 1.0:
            o["position"][axis] = round(wall - sign * o["size"][2] / 2, 3)
        elif o["position"][1] - bounds["floor_y"] > 0.9:
            # A TV hanging this high is on a wall: trust it over sparse points seen through a doorway.
            sides[key] = o["position"][axis] + sign * o["size"][2] / 2

    for o in objects:
        r = 0.5 * float(np.hypot(o["size"][0], o["size"][2]))
        x, z = o["position"][0], o["position"][2]
        sides["x-"] = min(sides["x-"], x - r - margin)
        sides["x+"] = max(sides["x+"], x + r + margin)
        sides["z-"] = min(sides["z-"], z - r - margin)
        sides["z+"] = max(sides["z+"], z + r + margin)
    bounds.update(box_bounds(sides["x-"], sides["x+"], sides["z-"], sides["z+"], bounds["height"], bounds["floor_y"]))
    return objects
