param(
    [string]$ApiUrl = "http://localhost:5078",
    [string]$ImagePath = "TDM_MULTIMEDIA DOTNET CORE\ImgToText\wwwroot\uploads\camera_capture_20251008_230615.png",
    [int]$Runs = 20,
    [int]$Concurrency = 4
)

$ErrorActionPreference = "Stop"
$base = $ApiUrl.TrimEnd('/')
$resolved = Resolve-Path $ImagePath
$bytes = [System.IO.File]::ReadAllBytes($resolved)
$b64 = "data:image/png;base64," + [Convert]::ToBase64String($bytes)

function Pct($arr, $p) {
    $s = $arr | Sort-Object
    if ($s.Count -eq 0) { return 0 }
    return [Math]::Round($s[[Math]::Min($s.Count - 1, [int][Math]::Floor($s.Count * $p))], 2)
}

Write-Host "1) Benchmarking YOLOv8 (via /api/v2/lab/benchmarks)..." -ForegroundColor Cyan
$bench = Invoke-RestMethod -Method Post -Uri "$base/api/v2/lab/benchmarks" -ContentType "application/json" -Body (@{
    provider = "ort-cpu"
    inputSize = 640
    runs = $Runs
} | ConvertTo-Json)
$bench | Format-List

Write-Host "2) Benchmarking standard API latency (/api/system/health, n=$Runs)..." -ForegroundColor Cyan
$apiMs = @()
for ($i = 0; $i -lt $Runs; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $null = Invoke-RestMethod -Uri "$base/api/system/health" -TimeoutSec 5
    $sw.Stop()
    $apiMs += $sw.Elapsed.TotalMilliseconds
}
Write-Host ("API_HEALTH avg={0:F2}ms p50={1:F2}ms p95={2:F2}ms p99={3:F2}ms" -f ($apiMs | Measure-Object -Average).Average, (Pct $apiMs 0.50), (Pct $apiMs 0.95), (Pct $apiMs 0.99))

Write-Host "3) Benchmarking OCR batch (/api/v2/documents/jobs, 5 sequential runs with pooled Tesseract)..." -ForegroundColor Cyan
$ocrMs = @()
for ($i = 0; $i -lt 5; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $null = & curl.exe -s -o NUL -w "%{http_code}" -F "file=@$($resolved.Path)" "$base/api/v2/documents/jobs"
    $sw.Stop()
    $ocrMs += $sw.Elapsed.TotalMilliseconds
}
Write-Host ("OCR_POOLED avg={0:F1}ms p50={1:F1}ms p95={2:F1}ms" -f ($ocrMs | Measure-Object -Average).Average, (Pct $ocrMs 0.50), (Pct $ocrMs 0.95))

Write-Host "4) Concurrent /api/v2/analytics/summary ($Concurrency jobs)..." -ForegroundColor Cyan
$jobs = 1..$Concurrency | ForEach-Object {
    Start-Job -ScriptBlock {
        param($u)
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $null = Invoke-RestMethod -Uri "$u/api/v2/analytics/summary" -TimeoutSec 10
        $sw.Stop()
        $sw.Elapsed.TotalMilliseconds
    } -ArgumentList $base
}
$concMs = $jobs | Wait-Job | Receive-Job
$jobs | Remove-Job
Write-Host ("CONCURRENT_API n={0} avg={1:F2}ms p95={2:F2}ms" -f $Concurrency, ($concMs | Measure-Object -Average).Average, (Pct $concMs 0.95))
