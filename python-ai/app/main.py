from __future__ import annotations

import logging
import time
import uuid
from collections.abc import AsyncIterator
from contextlib import asynccontextmanager

from fastapi import FastAPI, Request
from fastapi.responses import JSONResponse

from app.api.routes import router
from app.core.config import get_settings
from app.inference.onnx_yolo import OnnxYoloWorker

logging.basicConfig(
    level=logging.INFO,
    format='{"ts":"%(asctime)s","level":"%(levelname)s","logger":"%(name)s","msg":"%(message)s"}',
)
logger = logging.getLogger("star-python-ai")


@asynccontextmanager
async def lifespan(app: FastAPI) -> AsyncIterator[None]:
    settings = get_settings()
    model_path = settings.models_dir / "yolov8n.onnx"
    app.state.yolo_worker = None
    if model_path.exists():
        try:
            worker = OnnxYoloWorker(model_path, preferred_provider=settings.preferred_provider)
            if settings.warmup_on_startup:
                worker.warmup()
            app.state.yolo_worker = worker
            logger.info("Loaded YOLOv8 ONNX worker provider=%s shape=%s", worker.provider, worker.input_shape)
        except Exception as exc:
            logger.error("Failed to initialize YOLOv8 ONNX worker: %s", exc)
    else:
        logger.warning("Model file not found at %s; starting degraded.", model_path)
    yield
    app.state.yolo_worker = None


def create_app() -> FastAPI:
    s = get_settings()
    app = FastAPI(title="STAR MULTIMEDIA v2 Python AI Service", version=s.version, lifespan=lifespan)

    @app.middleware("http")
    async def add_correlation_and_timing(request: Request, call_next):
        corr_id = request.headers.get("X-Correlation-Id") or uuid.uuid4().hex
        start = time.perf_counter()
        response = await call_next(request)
        response.headers["X-Correlation-Id"] = corr_id
        response.headers["X-Elapsed-Ms"] = f"{(time.perf_counter() - start) * 1000:.2f}"
        return response

    @app.exception_handler(Exception)
    async def unhandled_exception_handler(_: Request, exc: Exception) -> JSONResponse:
        logger.exception("Unhandled error in python-ai: %s", exc)
        return JSONResponse(status_code=500, content={"detail": "Internal AI service error."})

    app.include_router(router)
    return app


app = create_app()
