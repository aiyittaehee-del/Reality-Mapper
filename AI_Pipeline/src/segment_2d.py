"""2D instance segmentation using Ultralytics YOLO-seg."""

from dataclasses import dataclass
from typing import List, Optional, Set, Tuple
import numpy as np

TARGET_CLASSES: Set[str] = {
    "chair",
    "dining table",
    "bed",
    "couch",
    "tv",
    "potted plant",
    "laptop",  # monitors are often called laptop or tv; re-labelled from 3D geometry later
}


@dataclass
class Detection2D:
    label: str
    confidence: float
    mask: np.ndarray  # bool array of shape (H, W)
    bbox_xyxy: Tuple[float, float, float, float]


class Segmenter2D:
    """Runs lightweight YOLO-seg inference and filters to indoor furniture classes."""

    def __init__(
        self,
        model_name: str = "yolo11n-seg.pt",
        conf_threshold: float = 0.35,
        target_classes: Optional[Set[str]] = None,
    ) -> None:
        from ultralytics import YOLO

        self.model = YOLO(model_name)
        self.conf_threshold = conf_threshold
        self.target_classes = target_classes or TARGET_CLASSES

    def detect(self, bgr_image: np.ndarray) -> List[Detection2D]:
        h, w = bgr_image.shape[:2]
        results = self.model.predict(
            source=bgr_image,
            conf=self.conf_threshold,
            verbose=False,
        )

        detections: List[Detection2D] = []
        if not results:
            return detections

        res = results[0]
        if res.boxes is None or res.masks is None:
            return detections

        masks_data = res.masks.data.cpu().numpy()
        boxes = res.boxes

        import cv2

        for idx in range(len(boxes)):
            cls_id = int(boxes.cls[idx].item())
            label = str(res.names[cls_id])
            if label not in self.target_classes:
                continue

            conf = float(boxes.conf[idx].item())
            xyxy = tuple(float(v) for v in boxes.xyxy[idx].cpu().numpy().tolist())

            raw_mask = masks_data[idx]
            if raw_mask.shape != (h, w):
                raw_mask = cv2.resize(raw_mask, (w, h), interpolation=cv2.INTER_NEAREST)

            bool_mask = raw_mask > 0.5
            if int(np.count_nonzero(bool_mask)) < 30:
                continue

            detections.append(
                Detection2D(
                    label=label,
                    confidence=conf,
                    mask=bool_mask,
                    bbox_xyxy=xyxy,
                )
            )

        return detections
