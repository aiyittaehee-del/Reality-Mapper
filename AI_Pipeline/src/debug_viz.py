"""Debug images for checking a scan: per-frame detections and a top-down floor plan."""

from pathlib import Path
from typing import Dict, List

import cv2
import numpy as np

COLORS = {
    "chair": (60, 140, 255), "desk": (40, 170, 90), "dining table": (40, 170, 90),
    "monitor": (220, 90, 40), "tv": (200, 60, 160), "laptop": (180, 180, 40),
    "couch": (90, 90, 220), "bed": (140, 100, 60), "potted plant": (60, 200, 60),
}


def draw_frame(bgr: np.ndarray, items: List[Dict], path: Path) -> None:
    """items: {"label", "confidence", "mask", "note"}; note says what 3D did with it."""
    out = bgr.copy()
    for it in items:
        color = COLORS.get(it["label"], (0, 200, 255))
        layer = out.copy()
        layer[it["mask"]] = color
        out = cv2.addWeighted(layer, 0.45, out, 0.55, 0)
        ys, xs = np.nonzero(it["mask"])
        if len(xs):
            text = f'{it["label"]} {it["confidence"]:.2f} {it.get("note", "")}'.strip()
            org = (int(xs.min()), max(14, int(ys.min()) - 4))
            cv2.putText(out, text, org, cv2.FONT_HERSHEY_SIMPLEX, 0.5, (0, 0, 0), 3, cv2.LINE_AA)
            cv2.putText(out, text, org, cv2.FONT_HERSHEY_SIMPLEX, 0.5, (255, 255, 255), 1, cv2.LINE_AA)
    cv2.imwrite(str(path), out)


def draw_top_view(scene: Dict, cameras_xz: List[np.ndarray], room_points: np.ndarray, path: Path,
                  px_per_m: int = 110) -> None:
    rb = scene["room_bounds"]
    w, d = rb["width"] + 1.0, rb["depth"] + 1.0
    W, H = int(w * px_per_m), int(d * px_per_m)
    img = np.full((H, W, 3), 250, np.uint8)

    def to_px(x: float, z: float):  # +Z (forward) points up in the image
        return (int((x - rb["center_x"] + w / 2) * px_per_m), int((rb["center_z"] + d / 2 - z) * px_per_m))

    for x, _, z in room_points[:: max(1, len(room_points) // 6000)]:
        cv2.circle(img, to_px(x, z), 1, (205, 205, 205), -1)
    x0, z0 = rb["center_x"] - rb["width"] / 2, rb["center_z"] - rb["depth"] / 2
    cv2.rectangle(img, to_px(x0, z0 + rb["depth"]), to_px(x0 + rb["width"], z0), (90, 90, 90), 2)

    for obj in scene["objects"]:
        x, _, z = obj["position"]
        sw, _, sd = obj["size"]
        yaw = np.radians(obj["yaw_deg"])
        ax = np.array([np.cos(yaw), -np.sin(yaw)])  # local +X on the floor
        az = np.array([np.sin(yaw), np.cos(yaw)])   # local +Z
        corners = [np.array([x, z]) + sx * sw / 2 * ax + sz * sd / 2 * az
                   for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        poly = np.array([to_px(*c) for c in corners], np.int32)
        color = COLORS.get(obj["label"], (0, 160, 255))
        cv2.polylines(img, [poly], True, color, 2)
        cv2.putText(img, f'{obj["label"]} h{obj["size"][1]:.2f}', to_px(x, z), cv2.FONT_HERSHEY_SIMPLEX,
                    0.42, color, 1, cv2.LINE_AA)
    for cam in cameras_xz:
        cv2.drawMarker(img, to_px(*cam), (0, 0, 0), cv2.MARKER_TRIANGLE_UP, 12, 2)
    cv2.imwrite(str(path), img)
