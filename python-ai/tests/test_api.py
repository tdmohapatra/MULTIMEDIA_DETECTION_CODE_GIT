from __future__ import annotations

import base64
from pathlib import Path

from fastapi.testclient import TestClient

from app.main import create_app


def _fixture_b64() -> str:
    img = (
        Path(__file__).resolve().parents[2]
        / "TDM_MULTIMEDIA DOTNET CORE"
        / "ImgToText"
        / "wwwroot"
        / "uploads"
        / "camera_capture_20251008_230615.png"
    )
    return base64.b64encode(img.read_bytes()).decode("ascii")


def test_health_and_ready() -> None:
    with TestClient(create_app()) as client:
        h = client.get("/health")
        assert h.status_code == 200
        assert h.json()["status"] == "Healthy"

        r = client.get("/ready")
        assert r.status_code == 200
        assert r.json()["status"] == "Ready"


def test_internal_token_enforced_when_configured(monkeypatch) -> None:
    monkeypatch.setenv("STAR_AI_INTERNAL_TOKEN", "test-secret-token")
    with TestClient(create_app()) as client:
        assert client.get("/v1/models").status_code == 401
        ok = client.get("/v1/models", headers={"X-Internal-Token": "test-secret-token"})
        assert ok.status_code == 200
        assert len(ok.json()) == 3


def test_detect_and_benchmark_return_real_detections() -> None:
    b64 = _fixture_b64()
    with TestClient(create_app()) as client:
        res = client.post(
            "/v1/vision/detect",
            json={"image_base64": b64, "confidence_threshold": 0.40, "requested_input_size": 416},
        )
        assert res.status_code == 200
        body = res.json()
        assert body["effective_input_size"] == 640
        assert body["warning"] is not None
        assert any(e["label"] == "person" for e in body["entities"])

        bench = client.post("/v1/lab/benchmark", json={"image_base64": b64, "runs": 3, "warmup": 1})
        assert bench.status_code == 200
        assert bench.json()["fps"] > 0

        exp = client.post("/v1/lab/export-onnx", json={"weights": "yolov8n.pt", "input_size": 416})
        assert exp.status_code == 501
