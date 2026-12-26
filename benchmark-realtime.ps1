param(
    [string]$ApiBase = "http://localhost:5078",
    [string]$SessionId = "bench-session",
    [int]$Frames = 60,
    [int]$YoloInputSize = 640,
    [string]$Mode = "scene",
    [string]$InputImage = "TDM_MULTIMEDIA DOTNET CORE/ImgToText/wwwroot/uploads/camera_capture_20251008_230615.png"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $InputImage)) {
    throw "Input image not found: $InputImage"
}

$bytes = [IO.File]::ReadAllBytes($InputImage)
$b64 = [Convert]::ToBase64String($bytes)
$ext = [IO.Path]::GetExtension($InputImage).TrimStart('.').ToLowerInvariant()
if ($ext -eq 'jpg') { $ext = 'jpeg' }
$dataUrl = "data:image/$ext;base64,$b64"

Invoke-RestMethod -Method Post -Uri "$ApiBase/api/detection/initialize/$SessionId" | Out-Null

try {
    $results = [System.Collections.Generic.List[object]]::new()
    for ($i = 1; $i -le $Frames; $i++) {
        $payload = @{
            sessionId = $SessionId
            frameNumber = $i
            timestamp = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            processingMode = $Mode
            returnAnnotatedImage = $false
            imageData = $dataUrl
            sceneOptions = @{
                includeHuman = $true
                includeAnimal = $true
                includeObject = $true
                enableSsdModel = $true
                enableFaceCascade = $true
                processAllModels = $true
                objectConfidenceThreshold = 0.40
                yoloInputSize = $YoloInputSize
                yoloNmsThreshold = 0.45
            }
        } | ConvertTo-Json -Depth 8

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $resp = Invoke-RestMethod -Method Post -Uri "$ApiBase/api/detection/process-frame" -ContentType "application/json" -Body $payload
        $sw.Stop()
        $serverMs = if ($resp.stageTimings -and $null -ne $resp.stageTimings.totalMs) { [double]$resp.stageTimings.totalMs } else { 0.0 }
        $pipeline = if ($resp.sceneAnalysis -and $resp.sceneAnalysis.pipeline) { [string]$resp.sceneAnalysis.pipeline } else { "n/a" }
        $results.Add([pscustomobject]@{
            frame = $i
            clientMs = [Math]::Round($sw.Elapsed.TotalMilliseconds, 2)
            serverMs = [Math]::Round($serverMs, 2)
            pipeline = $pipeline
        })
    }

    $diag = Invoke-RestMethod -Uri "$ApiBase/api/detection/detector-diagnostics/$SessionId"
    $serverSorted = $results.serverMs | Sort-Object
    $p50 = $serverSorted[[int][Math]::Floor($serverSorted.Count * 0.50)]
    $p95 = $serverSorted[[int][Math]::Min($serverSorted.Count - 1, [Math]::Floor($serverSorted.Count * 0.95))]
    $p99 = $serverSorted[[int][Math]::Min($serverSorted.Count - 1, [Math]::Floor($serverSorted.Count * 0.99))]
    $avgClient = ($results | Measure-Object clientMs -Average).Average
    $avgServer = ($results | Measure-Object serverMs -Average).Average
    $fps = if ($avgServer -gt 0) { 1000.0 / $avgServer } else { 0 }

    Write-Host "Benchmark Summary (mode=$Mode, yoloInput=$YoloInputSize, provider=$($diag.inferenceProvider))"
    Write-Host "Frames: $Frames | Last pipeline: $($results[-1].pipeline)"
    Write-Host ("Avg client ms: {0:N2}" -f $avgClient)
    Write-Host ("Server ms -> Avg: {0:N2} | P50: {1:N2} | P95: {2:N2} | P99: {3:N2}" -f $avgServer, $p50, $p95, $p99)
    Write-Host ("Estimated FPS: {0:N2}" -f $fps)
    Write-Host "Target: 15-24 processed FPS on suitable hardware"
}
finally {
    Invoke-RestMethod -Method Post -Uri "$ApiBase/api/detection/cleanup/$SessionId" | Out-Null
}
