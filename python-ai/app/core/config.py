from __future__ import annotations

import os
from dataclasses import dataclass, field
from pathlib import Path


def _default_models_dir() -> Path:
    return Path(
        os.getenv(
            "STAR_AI_MODELS_DIR",
            str(
                Path(__file__).resolve().parents[3]
                / "TDM_MULTIMEDIA DOTNET CORE"
                / "ImgToText"
                / "Uploads"
                / "models"
            ),
        )
    )


@dataclass(frozen=True)
class Settings:
    service_name: str = "star-python-ai"
    version: str = "2.0.0"
    models_dir: Path = field(default_factory=_default_models_dir)
    internal_token: str = field(default_factory=lambda: os.getenv("STAR_AI_INTERNAL_TOKEN", ""))
    request_timeout_sec: float = field(
        default_factory=lambda: float(os.getenv("STAR_AI_REQUEST_TIMEOUT_SEC", "15.0"))
    )
    max_image_bytes: int = field(
        default_factory=lambda: int(os.getenv("STAR_AI_MAX_IMAGE_BYTES", str(10 * 1024 * 1024)))
    )
    preferred_provider: str = field(
        default_factory=lambda: os.getenv("STAR_AI_PROVIDER", "cpu").lower()
    )
    warmup_on_startup: bool = field(
        default_factory=lambda: os.getenv("STAR_AI_WARMUP", "true").lower() in ("1", "true", "yes")
    )


def get_settings() -> Settings:
    return Settings()
