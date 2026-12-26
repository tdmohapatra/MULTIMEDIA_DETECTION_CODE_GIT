param(
    [string]$ApiUrl = "http://localhost:5078",
    [string]$ImagePath = "TDM_MULTIMEDIA DOTNET CORE\ImgToText\wwwroot\uploads\camera_capture_20251008_230615.png",
    [int]$DurationMinutes = 60,
    [int]$TargetIntervalMs = 250,
    [string]$OutputJson = "soak-report.json"
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $ImagePath)) { throw "Fixture image not found: $ImagePath" }

$bytes = [System.IO.File]::ReadAllBytes((Resolve-Path $ImagePath))
$b64 = "data:image/png;base64," + [Convert]::ToBase64String($bytes)
$sessionId = "soak-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$endpoint = "$($ApiUrl.TrimEnd('/'))/api/Detection/process-frame"

$endTime = (Get-Date).AddMinutes($DurationMinutes)
$latencies = New-Object System.Collections.Generic.List[double]
$rssSamples = New-Object System.Collections.Generic.List[double]
$errorDetails = New-Object System.Collections.Generic.List[string]
$errors = 0
$frame = 0

Write-Host "Running endurance soak for $DurationMinutes min against $endpoint (session=$sessionId)..." -ForegroundColor Cyan

while ((Get-Date) -lt $endTime) {
    $frame++
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $payload = @{
            sessionId = $sessionId
            frameNumber = $frame
            processingMode = "scene"
            imageData = $b64
            returnAnnotatedImage = $false
            sceneOptions = @{
                includeHuman = $true
                includeAnimal = $true
                includeObject = $true
                enableSsdModel = $true
                enableFaceCascade = $false
                objectConfidenceThreshold = 0.40
            }
        } | ConvertTo-Json -Depth 5

        $null = Invoke-RestMethod -Method Post -Uri $endpoint -ContentType "application/json" -Body $payload -TimeoutSec 15
        $sw.Stop()
        $latencies.Add($sw.Elapsed.TotalMilliseconds)
    } catch {
        $sw.Stop()
        $errors++
        $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
        if ($errorDetails.Count -lt 25) {
            $errorDetails.Add("frame=$frame status=$status msg=$($_.Exception.Message)")
        }
    }

    if ($frame % 20 -eq 0) {
        try {
            $health = Invoke-RestMethod -Method Get -Uri "$($ApiUrl.TrimEnd('/'))/api/system/health" -TimeoutSec 5
            if ($null -ne $health.memory.workingSetMb) {
                $rssSamples.Add([double]$health.memory.workingSetMb)
            }
        } catch {}
    }

    $sleep = $TargetIntervalMs - [int]$sw.Elapsed.TotalMilliseconds
    if ($sleep -gt 0) { Start-Sleep -Milliseconds $sleep }
}

$sorted = $latencies | Sort-Object
function Get-Pct($arr, $p) {
    if ($arr.Count -eq 0) { return 0 }
    $idx = [Math]::Min($arr.Count - 1, [int][Math]::Floor($arr.Count * $p))
    return [Math]::Round($arr[$idx], 2)
}

$rssStart = if ($rssSamples.Count -gt 0) { $rssSamples[0] } else { 0 }
$rssEnd = if ($rssSamples.Count -gt 0) { $rssSamples[$rssSamples.Count - 1] } else { 0 }
$avgMs = if ($latencies.Count -gt 0) { [Math]::Round(($latencies | Measure-Object -Average).Average, 2) } else { 0 }

$report = [ordered]@{
    sessionId = $sessionId
    durationMinutesRequested = $DurationMinutes
    framesAttempted = $frame
    framesSucceeded = $latencies.Count
    errors = $errors
    avgLatencyMs = $avgMs
    p50LatencyMs = Get-Pct $sorted 0.50
    p95LatencyMs = Get-Pct $sorted 0.95
    p99LatencyMs = Get-Pct $sorted 0.99
    rssStartMb = [Math]::Round($rssStart, 2)
    rssEndMb = [Math]::Round($rssEnd, 2)
    rssDeltaMb = [Math]::Round(($rssEnd - $rssStart), 2)
    errorDetails = $errorDetails
    timestampUtc = (Get-Date).ToUniversalTime().ToString("o")
}

$report | ConvertTo-Json -Depth 4 | Set-Content -Path $OutputJson
Write-Host "Soak report saved to $OutputJson" -ForegroundColor Green
$report | Format-Table -AutoSize
