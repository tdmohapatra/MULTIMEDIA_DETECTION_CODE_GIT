from __future__ import annotations

from pydantic import BaseModel, Field


class BBox(BaseModel):
    x: float
    y: float
    width: float
    height: float


class DetectedEntity(BaseModel):
    category: str
    label: str
    confidence: float
    bbox: BBox
    source: str = "python-ort-yolo"


class DetectRequest(BaseModel):
    image_base64: str = Field(..., min_length=8)
    confidence_threshold: float = Field(default=0.40, ge=0.05, le=0.95)
    nms_threshold: float = Field(default=0.45, ge=0.20, le=0.80)
    requested_input_size: int = Field(default=640, ge=320, le=960)


class DetectResponse(BaseModel):
    provider: str
    effective_input_size: int
    inference_ms: float
    warning: str | None = None
    entities: list[DetectedEntity]


class BenchmarkRequest(BaseModel):
    image_base64: str = Field(..., min_length=8)
    runs: int = Field(default=10, ge=1, le=200)
    warmup: int = Field(default=2, ge=0, le=20)
    confidence_threshold: float = Field(default=0.40, ge=0.05, le=0.95)


class BenchmarkResponse(BaseModel):
    provider: str
    effective_input_size: int
    runs: int
    avg_ms: float
    p50_ms: float
    p95_ms: float
    p99_ms: float
    fps: float


class ExportOnnxRequest(BaseModel):
    weights_name: str = Field(default="yolov8n.pt")
    imgsz: int = Field(default=416, ge=320, le=1280)
    dynamic: bool = False


class ModelInfo(BaseModel):
    model_key: str
    filename: str
    exists: bool
    loaded: bool
    provider: str | None = None
    input_shape: list[int | str] | None = None
