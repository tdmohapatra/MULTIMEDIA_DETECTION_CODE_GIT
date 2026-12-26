# STAR MULTIMEDIA v2.0 — Troubleshooting Guide

| Symptom | Likely Cause | Fix |
|---|---|---|
| `/ready` returns `503` | Missing `yolov8n.onnx`, YuNet, FER+, `eng.traineddata`, or DB unreachable | Check `Uploads/models/` and `Uploads/tessdata/`, verify `ConnectionStrings:SqlServer`. |
| `Session provider: InMemory fallback` | Redis disabled or port `6379` unreachable at startup | Start Redis (`docker compose up -d redis`) or keep standalone InMemory mode. |
| `ort-dml-1` falls back to `ort-cpu` | Adapter index does not exist or DirectML driver error | Inspect logs for fallback reason; verify GPU drivers or use `ort-dml-0` / `ort-cpu`. |
| YOLO warns overriding `416`/`512` → `640` | Bundled `yolov8n.onnx` has static `[1,3,640,640]` input | Expected behavior for safety. Export dynamic-shape ONNX weights with `torch` + `ultralytics` if 416/512 is required. |
| `POST /api/v2/documents/pdf` returns `501` | No native PDF rasterizer bundled | Convert PDF pages to PNG/JPEG images and upload via `/api/v2/documents/batch`. |
| `POST /api/v2/lab/export-onnx` returns `501` | `torch`/`ultralytics` not installed in `python-ai/.venv` | Install `torch` + `ultralytics` or export offline and place `.onnx` under `Uploads/models/`. |
| `401` on `/api/v2/*` | `Security:RequireAuth=true` without valid Bearer JWT | Sign in via `/Settings` or `POST /api/v2/auth/login`. |
| `Xceed.Words.NET` banner in console | `DocX 5.0.0` non-commercial license notice | Expected unless replaced with commercial license or `DocumentFormat.OpenXml` (MIT). |
| Slow OCR on first call only | One-time `TesseractEngine` load | Subsequent calls reuse pooled native instances via `TesseractEnginePool`. |
| `System.Security.Cryptography.Pkcs` vulnerability warning | Transitive dependency `< 10.0.16` | Already pinned to `10.0.16` in `src/STAR.Infrastructure/STAR.Infrastructure.csproj`. |
