from __future__ import annotations

import importlib.util
from typing import Any

import numpy as np
from fastapi import APIRouter, Depends, HTTPException, Request, status

from app.core.config import get_settings
from app.core.security import verify_internal_token
from app.inference.onnx_yolo import OnnxYoloWorker
from app.schemas.models import (
    BenchmarkRequest,
    BenchmarkResponse,
    DetectRequest,
    DetectResponse,
    ExportOnnxRequest,
    ModelInfo,
)

router = APIRouter()


def _get_worker(request: Request) -> OnnxYoloWorker | None:
    return getattr(request.app.state, "yolo_worker", None)


@router.get("/health")
def health() -> dict[str, Any]:
    s = get_settings()
    return {"status": "Healthy", "service": s.service_name, "version": s.version}


@router.get("/ready")
def ready(request: Request) -> dict[str, Any]:
    worker = _get_worker(request)
    if worker is None:
        raise HTTPException(
            status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
            detail="YOLOv8 ONNX worker is not loaded.",
        )
    return {
        "status": "Ready",
        "provider": worker.provider,
        "input_shape": worker.input_shape,
        "ultralytics_available": importlib.util.find_spec("ultralytics") is not None,
    }


@router.get("/v1/models", dependencies=[Depends(verify_internal_token)], response_model=list[ModelInfo])
def list_models(request: Request) -> list[ModelInfo]:
    s = get_settings()
    worker = _get_worker(request)
    specs = [
        ("yolov8n", "yolov8n.onnx"),
        ("yunet-face", "face_detection_yunet_2023mar.onnx"),
        ("emotion-ferplus", "emotion-ferplus-8.onnx"),
    ]
    out: list[ModelInfo] = []
    for key, fname in specs:
        p = s.models_dir / fname
        loaded = worker is not None and key == "yolov8n"
        out.append(
            ModelInfo(
                model_key=key,
                filename=fname,
                exists=p.exists(),
                loaded=loaded,
                provider=worker.provider if loaded and worker else None,
                input_shape=worker.input_shape if loaded and worker else None,
            )
        )
    return out


@router.post(
    "/v1/vision/detect",
    dependencies=[Depends(verify_internal_token)],
    response_model=DetectResponse,
)
def detect(req: DetectRequest, request: Request) -> DetectResponse:
    worker = _get_worker(request)
    if worker is None:
        raise HTTPException(status_code=503, detail="YOLOv8 ONNX worker unavailable.")
    try:
        return worker.detect_base64(
            image_base64=req.image_base64,
            conf_threshold=req.confidence_threshold,
            nms_threshold=req.nms_threshold,
            requested_input_size=req.requested_input_size,
            max_image_bytes=get_settings().max_image_bytes,
        )
    except ValueError as exc:
        raise HTTPException(status_code=400, detail=str(exc)) from exc


@router.post(
    "/v1/lab/benchmark",
    dependencies=[Depends(verify_internal_token)],
    response_model=BenchmarkResponse,
)
def benchmark(req: BenchmarkRequest, request: Request) -> BenchmarkResponse:
    worker = _get_worker(request)
    if worker is None:
        raise HTTPException(status_code=503, detail="YOLOv8 ONNX worker unavailable.")
    max_bytes = get_settings().max_image_bytes
    for _ in range(req.warmup):
        worker.detect_base64(req.image_base64, req.confidence_threshold, 0.45, 640, max_bytes)
    timings = [
        worker.detect_base64(req.image_base64, req.confidence_threshold, 0.45, 640, max_bytes).inference_ms
        for _ in range(req.runs)
    ]
    arr = np.asarray(timings, dtype=np.float64)
    avg = float(arr.mean())
    return BenchmarkResponse(
        provider=worker.provider,
        effective_input_size=worker.fixed_input_size or 640,
        runs=req.runs,
        avg_ms=round(avg, 2),
        p50_ms=round(float(np.percentile(arr, 50)), 2),
        p95_ms=round(float(np.percentile(arr, 95)), 2),
        p99_ms=round(float(np.percentile(arr, 99)), 2),
        fps=round(1000.0 / avg, 2) if avg > 0 else 0.0,
    )


@router.post("/v1/lab/export-onnx", dependencies=[Depends(verify_internal_token)])
def export_onnx(req: ExportOnnxRequest) -> dict[str, Any]:
    if importlib.util.find_spec("ultralytics") is None:
        raise HTTPException(
            status_code=status.HTTP_501_NOT_IMPLEMENTED,
            detail=(
                "Ultralytics is not installed in this Python environment. "
                "Install torch + ultralytics to export ONNX weights."
            ),
        )
    raise HTTPException(
        status_code=status.HTTP_501_NOT_IMPLEMENTED,
        detail="Automated weight download/export requires explicit local weights path and offline approval.",
    )
