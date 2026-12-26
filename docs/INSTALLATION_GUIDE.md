# STAR MULTIMEDIA v2.0 — Installation Guide

## Prerequisites

- **OS:** Windows 10/11 or Windows Server (required for `STAR_MUTIMEDIA`, which uses Windows-native OpenCvSharp4 and Tesseract 5 DLLs)
- **.NET SDK:** `10.0.x` LTS (`global.json` pins `10.0.302` with `rollForward: latestFeature`)
- **Python (optional sidecar):** `3.11+`
- **Node.js (optional Playwright E2E):** `20+` / `22+`
- **SQL Server (optional persistence):** Microsoft SQL Server 2022 Developer/Express or LocalDB
- **Redis (optional distributed cache/session):** Redis 7 (via Docker Desktop/WSL2 or Linux host)

## 1. Restore & Build .NET 10 Solution

```powershell
dotnet restore "TDM_MULTIMEDIA DOTNET CORE/ImgToText.sln"
dotnet build "TDM_MULTIMEDIA DOTNET CORE/ImgToText.sln" -c Release --no-restore
```

## 2. Verify Model & Tessdata Assets

Place required assets under `TDM_MULTIMEDIA DOTNET CORE/ImgToText/Uploads/`:
- `models/yolov8n.onnx`
- `models/face_detection_yunet_2023mar.onnx`
- `models/emotion-ferplus-8.onnx`
- `tessdata/eng.traineddata`

## 3. Optional SQL Server Setup

Apply the idempotent EF Core 10 migration to a target database **only after confirming the database name**:

```powershell
dotnet tool restore
dotnet tool run dotnet-ef database update `
  --project "src/STAR.Infrastructure/STAR.Infrastructure.csproj" `
  --startup-project "src/STAR.Infrastructure/STAR.Infrastructure.csproj" `
  --connection "Server=localhost;Database=StarMultimediaDb;Trusted_Connection=True;TrustServerCertificate=True;"
```

Enable persistence in `appsettings.Development.json` or env vars:
- `Database__Enabled=true`
- `ConnectionStrings__SqlServer=...`

## 4. Optional Python AI Sidecar

```powershell
cd python-ai
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-dev.txt
.\.venv\Scripts\ruff.exe check app tests
.\.venv\Scripts\pytest.exe -v
.\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8000
```

## 5. Run API + UI

```powershell
.\scripts\start-all-windows.ps1 -Provider ort-cpu
```

Optional DirectML GPU (Windows):
- `-Provider ort-dml-0` (adapter 0, often iGPU)
- `-Provider ort-dml-1` (adapter 1, often discrete GPU)

Open `http://localhost:5080/Dashboard`.

## 6. Run Tests

```powershell
# .NET unit + integration (set STAR_TEST_SQLSERVER for real SQL Server 2022 tests)
dotnet test "tests/STAR.Tests/STAR.Tests.csproj" -c Release

# Playwright E2E (install browsers once)
cd tests/e2e
npm install
npx playwright install chromium
npx playwright test
```
