from __future__ import annotations

import base64
import io
import threading
import time
from pathlib import Path

import numpy as np
import onnxruntime as ort
from PIL import Image

from app.schemas.models import BBox, DetectedEntity, DetectResponse

COCO_CLASSES = [
    "person", "bicycle", "car", "motorcycle", "airplane", "bus", "train", "truck", "boat", "traffic light",
    "fire hydrant", "stop sign", "parking meter", "bench", "bird", "cat", "dog", "horse", "sheep", "cow",
    "elephant", "bear", "zebra", "giraffe", "backpack", "umbrella", "handbag", "tie", "suitcase", "frisbee",
    "skis", "snowboard", "sports ball", "kite", "baseball bat", "baseball glove", "skateboard", "surfboard",
    "tennis racket", "bottle", "wine glass", "cup", "fork", "knife", "spoon", "bowl", "banana", "apple",
    "sandwich", "orange", "broccoli", "carrot", "hot dog", "pizza", "donut", "cake", "chair", "couch",
    "potted plant", "bed", "dining table", "toilet", "tv", "laptop", "mouse", "remote", "keyboard",
    "cell phone",
    "microwave", "oven", "toaster", "sink", "refrigerator", "book", "clock", "vase", "scissors", "teddy bear",
    "hair drier", "toothbrush",
]

ANIMAL_CLASSES = {"cat", "dog", "bird", "horse", "cow", "sheep", "elephant", "bear", "zebra", "giraffe"}


def _map_category(label: str) -> str:
    if label == "person":
        return "Human"
    return "Animal" if label in ANIMAL_CLASSES else "Object"


def _nms_numpy(boxes: np.ndarray, scores: np.ndarray, iou_thresh: float) -> list[int]:
    if len(boxes) == 0:
        return []
    x1, y1 = boxes[:, 0], boxes[:, 1]
    x2, y2 = boxes[:, 0] + boxes[:, 2], boxes[:, 1] + boxes[:, 3]
    areas = np.maximum(0.0, boxes[:, 2]) * np.maximum(0.0, boxes[:, 3])
    order = scores.argsort()[::-1]
    keep: list[int] = []
    while order.size > 0:
        i = int(order[0])
        keep.append(i)
        if order.size == 1:
            break
        xx1 = np.maximum(x1[i], x1[order[1:]])
        yy1 = np.maximum(y1[i], y1[order[1:]])
        xx2 = np.minimum(x2[i], x2[order[1:]])
        yy2 = np.minimum(y2[i], y2[order[1:]])
        inter = np.maximum(0.0, xx2 - xx1) * np.maximum(0.0, yy2 - yy1)
        union = areas[i] + areas[order[1:]] - inter
        iou = np.where(union > 0, inter / union, 0.0)
        order = order[1:][iou <= iou_thresh]
    return keep


class OnnxYoloWorker:
    """Thread-safe long-running ONNX Runtime YOLOv8 worker (reused across requests)."""

    def __init__(self, model_path: Path, preferred_provider: str = "cpu") -> None:
        self.model_path = model_path
        self._lock = threading.Lock()
        available = ort.get_available_providers()
        if preferred_provider == "cuda" and "CUDAExecutionProvider" in available:
            providers = ["CUDAExecutionProvider", "CPUExecutionProvider"]
            self.provider = "cuda"
        else:
            providers = ["CPUExecutionProvider"]
            self.provider = "cpu"

        opts = ort.SessionOptions()
        opts.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL
        opts.intra_op_num_threads = 6
        self._session = ort.InferenceSession(str(model_path), sess_options=opts, providers=providers)
        inp = self._session.get_inputs()[0]
        self._input_name = inp.name
        self.input_shape = list(inp.shape)
        self.fixed_input_size: int | None = (
            int(inp.shape[2])
            if len(inp.shape) == 4 and isinstance(inp.shape[2], int) and inp.shape[2] == inp.shape[3]
            else None
        )

    def warmup(self) -> None:
        size = self.fixed_input_size or 640
        dummy = np.zeros((1, 3, size, size), dtype=np.float32)
        with self._lock:
            self._session.run(None, {self._input_name: dummy})

    def detect_base64(
        self,
        image_base64: str,
        conf_threshold: float,
        nms_threshold: float,
        requested_input_size: int,
        max_image_bytes: int,
    ) -> DetectResponse:
        b64 = image_base64.split(",", 1)[1] if "," in image_base64 else image_base64
        raw = base64.b64decode(b64, validate=False)
        if len(raw) == 0 or len(raw) > max_image_bytes:
            raise ValueError(f"Invalid image byte length: {len(raw)}")

        image = Image.open(io.BytesIO(raw)).convert("RGB")
        effective = self.fixed_input_size or requested_input_size
        warning = (
            f"Model requires static {effective}x{effective} input; "
            f"overriding {requested_input_size}x{requested_input_size}."
            if effective != requested_input_size
            else None
        )

        orig_w, orig_h = image.size
        scale = min(effective / orig_w, effective / orig_h)
        new_w = max(1, round(orig_w * scale))
        new_h = max(1, round(orig_h * scale))
        pad_x = (effective - new_w) // 2
        pad_y = (effective - new_h) // 2

        canvas = Image.new("RGB", (effective, effective), (114, 114, 114))
        canvas.paste(image.resize((new_w, new_h), Image.Resampling.BILINEAR), (pad_x, pad_y))
        tensor = (np.asarray(canvas, dtype=np.float32) / 255.0).transpose(2, 0, 1)[None, ...]

        t0 = time.perf_counter()
        with self._lock:
            output = self._session.run(None, {self._input_name: tensor})[0]
        elapsed_ms = (time.perf_counter() - t0) * 1000.0

        arr = output[0]
        if arr.shape[0] == 84:
            arr = arr.T  # [N, 84]

        scores_mat = arr[:, 4:]
        cls_ids = np.argmax(scores_mat, axis=1)
        scores = scores_mat[np.arange(len(arr)), cls_ids]
        mask = scores >= conf_threshold
        arr, cls_ids, scores = arr[mask], cls_ids[mask], scores[mask]

        entities: list[DetectedEntity] = []
        if len(arr) > 0:
            inv = 1.0 / scale
            x1 = np.clip((arr[:, 0] - arr[:, 2] * 0.5 - pad_x) * inv, 0, orig_w)
            y1 = np.clip((arr[:, 1] - arr[:, 3] * 0.5 - pad_y) * inv, 0, orig_h)
            x2 = np.clip((arr[:, 0] + arr[:, 2] * 0.5 - pad_x) * inv, 0, orig_w)
            y2 = np.clip((arr[:, 1] + arr[:, 3] * 0.5 - pad_y) * inv, 0, orig_h)
            boxes = np.stack([x1, y1, np.maximum(0, x2 - x1), np.maximum(0, y2 - y1)], axis=1)
            for idx in _nms_numpy(boxes, scores, nms_threshold):
                cid = int(cls_ids[idx])
                if 0 <= cid < len(COCO_CLASSES):
                    label = COCO_CLASSES[cid]
                    b = boxes[idx]
                    entities.append(
                        DetectedEntity(
                            category=_map_category(label),
                            label=label,
                            confidence=round(float(scores[idx]), 4),
                            bbox=BBox(
                                x=round(float(b[0]), 2),
                                y=round(float(b[1]), 2),
                                width=round(float(b[2]), 2),
                                height=round(float(b[3]), 2),
                            ),
                        )
                    )

        return DetectResponse(
            provider=self.provider,
            effective_input_size=effective,
            inference_ms=round(elapsed_ms, 2),
            warning=warning,
            entities=entities,
        )
