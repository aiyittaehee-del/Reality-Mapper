"""Merges multi-frame proposals and exports Unity-ready scene.json."""

import json
from pathlib import Path
from typing import Callable, Dict, List, Optional

import numpy as np

from project_3d import Object3DProposal, build_object_proposal

# Same-label detections closer than this (m, on the floor plane) are one object.
MERGE_DISTANCE = {"chair": 0.45, "monitor": 0.40, "laptop": 0.40, "tv": 1.8, "desk": 0.8}  # wall TVs are far away, where depth varies by >1 m
DEFAULT_MERGE_DISTANCE = 0.85
# One physical screen is often detected as tv in one frame and laptop/monitor in another.
MERGE_GROUP = {"tv": "screen", "monitor": "screen", "laptop": "screen"}


def same_group(a: str, b: str) -> bool:
    return a == b or (MERGE_GROUP.get(a) is not None and MERGE_GROUP.get(a) == MERGE_GROUP.get(b))


def merge_proposals(
    proposals: List[Object3DProposal],
    merge_distance_xz: Optional[float] = None,
    floor_y: float = 0.0,
) -> List[Dict]:
    """Merges same-label detections from different frames and rebuilds each from all its points."""
    clusters: List[List[Object3DProposal]] = []
    ordered = sorted(proposals, key=lambda p: -p.confidence)

    for prop in ordered:
        limit = merge_distance_xz or MERGE_DISTANCE.get(prop.label, DEFAULT_MERGE_DISTANCE)
        best, best_dist = None, limit
        for cluster in clusters:
            if not same_group(cluster[0].label, prop.label):
                continue
            cx = np.mean([c.position[0] for c in cluster])
            cz = np.mean([c.position[2] for c in cluster])
            dist = float(np.hypot(prop.position[0] - cx, prop.position[2] - cz))
            if dist <= best_dist:
                best, best_dist = cluster, dist
        if best is not None:
            best.append(prop)
        else:
            clusters.append([prop])

    merged_objects: List[Dict] = []
    for cluster in clusters:
        # Most-voted label wins (monitor beats tv/laptop when geometry said "on a desk").
        votes: Dict[str, float] = {}
        for p in cluster:
            votes[p.label] = votes.get(p.label, 0.0) + p.confidence + (0.5 if p.label == "monitor" else 0.0)
        winner = max(votes, key=votes.get)
        head = next(p for p in cluster if p.label == winner)
        merged = build_object_proposal(
            label=head.label,
            confidence=max(p.confidence for p in cluster),
            points_unity=np.vstack([p.points_unity for p in cluster]),
            frame_index=head.frame_index,
            floor_y=floor_y,
            camera_xz=head.camera_xz,
            support_y=head.support_y,
        )
        if merged is None:
            continue
        merged_objects.append(to_json_object(merged, len({p.frame_index for p in cluster})))
    return merged_objects


def merge_overlapping_desks(objects: List[Dict]) -> List[Dict]:
    """Desks found twice (plane + inferred from monitors) collapse into the larger one."""
    desks = sorted([o for o in objects if o["label"] == "desk"], key=lambda o: -o["size"][0] * o["size"][2])
    kept: List[Dict] = []
    for dk in desks:
        if all(np.hypot(dk["position"][0] - k["position"][0], dk["position"][2] - k["position"][2])
               > 0.5 * (k["size"][2] + dk["size"][2]) for k in kept):
            kept.append(dk)
    return [o for o in objects if o["label"] != "desk"] + kept


def to_json_object(p: Object3DProposal, source_frames: int) -> Dict:
    return {
        "label": p.label,
        "confidence": p.confidence,
        "position": p.position,
        "yaw_deg": p.yaw_deg,
        "size": p.size,
        "source_frames": source_frames,
    }


def estimate_room_bounds(
    all_room_points: List[np.ndarray],
    merged_objects: List[Dict],
    default_height: float = 2.7,
) -> Dict[str, float]:
    """Fallback bounds when the scene has no usable room point cloud."""
    pts_list = [p for p in all_room_points if len(p) > 0]
    if pts_list:
        pts = np.vstack(pts_list)
        lo, hi = np.percentile(pts, 2, axis=0), np.percentile(pts, 98, axis=0)
        min_x, max_x, min_z, max_z = float(lo[0]), float(hi[0]), float(lo[2]), float(hi[2])
        floor_y = float(round(lo[1], 3))
    elif merged_objects:
        xs = [o["position"][0] for o in merged_objects]
        zs = [o["position"][2] for o in merged_objects]
        min_x, max_x, min_z, max_z = min(xs) - 1.2, max(xs) + 1.2, min(zs) - 1.2, max(zs) + 1.2
        floor_y = 0.0
    else:
        return {"width": 5.0, "height": default_height, "depth": 4.5,
                "center_x": 0.0, "center_z": 2.25, "floor_y": 0.0}
    return {
        "width": max(3.0, round(max_x - min_x + 0.6, 2)),
        "height": default_height,
        "depth": max(3.0, round(max_z - min_z + 0.6, 2)),
        "center_x": round(0.5 * (min_x + max_x), 3),
        "center_z": round(0.5 * (min_z + max_z), 3),
        "floor_y": floor_y,
    }


def export_scene_json(
    scan_id: str,
    proposals: List[Object3DProposal],
    all_room_points: List[np.ndarray],
    output_path: str,
    room_bounds: Optional[Dict] = None,
    extra_objects: Optional[List[Dict]] = None,
    postprocess: Optional[Callable[[List[Dict]], List[Dict]]] = None,
    extra_fields: Optional[Dict] = None,
) -> Dict:
    if room_bounds is None:
        room_bounds = estimate_room_bounds(all_room_points, [])
    objects = (extra_objects or []) + merge_proposals(proposals, floor_y=room_bounds["floor_y"])
    if postprocess is not None:
        objects = merge_overlapping_desks(postprocess(objects))
    if not all_room_points and room_bounds is None:
        room_bounds = estimate_room_bounds([], objects)
    for idx, obj in enumerate(objects, start=1):
        obj["id"] = f"obj_{idx:03d}"

    scene_data = {
        "schema_version": "1.1",
        "scan_id": scan_id,
        "room_bounds": room_bounds,
        **(extra_fields or {}),
        "objects": [{"id": o.pop("id"), **o} for o in objects],
    }
    out_file = Path(output_path)
    out_file.parent.mkdir(parents=True, exist_ok=True)
    with out_file.open("w", encoding="utf-8") as f:
        json.dump(scene_data, f, indent=2, ensure_ascii=False)
    return scene_data
