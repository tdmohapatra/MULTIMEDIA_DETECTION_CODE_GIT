param(
    [ValidateSet("ort-cpu", "ort-dml-0", "ort-dml-1", "cpu", "opencl")]
    [string]$Provider = "ort-cpu",
    [switch]$IncludePythonAi,
    [string]$ApiUrl = "http://localhost:5078",
    [string]$UiUrl = "http://localhost:5080"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$apiDir = Join-Path $repoRoot "TDM_MULTIMEDIA DOTNET CORE\ImgToText"
$uiDir = Join-Path $repoRoot "TDM_MULTIMEDIA DOTNET CORE\ImgToText_UI"
$pyDir = Join-Path $repoRoot "python-ai"

Write-Host "Starting STAR MULTIMEDIA v2.0 (Provider=$Provider)..." -ForegroundColor Cyan

$apiArgs = "run --project `"$apiDir\STAR_MUTIMEDIA.csproj`" -c Release --urls $ApiUrl"
Start-Process -FilePath "dotnet" -ArgumentList $apiArgs -WorkingDirectory $apiDir -Environment @{
    ASPNETCORE_ENVIRONMENT = "Development"
    "Inference__Provider" = $Provider
}

Start-Sleep -Seconds 2

$uiArgs = "run --project `"$uiDir\ImgToText_UI.csproj`" -c Release --urls $UiUrl"
Start-Process -FilePath "dotnet" -ArgumentList $uiArgs -WorkingDirectory $uiDir -Environment @{
    ASPNETCORE_ENVIRONMENT = "Development"
    "DetectionApi__BaseUrl" = $ApiUrl
}

if ($IncludePythonAi) {
    $venvPy = Join-Path $pyDir ".venv\Scripts\python.exe"
    if (Test-Path $venvPy) {
        Start-Process -FilePath $venvPy -ArgumentList "-m uvicorn app.main:app --host 127.0.0.1 --port 8000" -WorkingDirectory $pyDir
        Write-Host "Python AI sidecar starting at http://127.0.0.1:8000" -ForegroundColor Green
    } else {
        Write-Warning "python-ai\.venv not found. Create venv and install python-ai\requirements.txt first."
    }
}

Write-Host "API: $ApiUrl | UI: $UiUrl/Dashboard" -ForegroundColor Green
