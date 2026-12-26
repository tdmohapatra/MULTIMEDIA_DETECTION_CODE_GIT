Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$ErrorActionPreference = "Continue"
$repoRoot = Split-Path -Parent $PSScriptRoot
$apiDir = Join-Path $repoRoot "TDM_MULTIMEDIA DOTNET CORE\ImgToText"
$uiDir = Join-Path $repoRoot "TDM_MULTIMEDIA DOTNET CORE\ImgToText_UI"
$pyDir = Join-Path $repoRoot "python-ai"
$logDir = Join-Path $repoRoot "logs\launcher"
New-Item -ItemType Directory -Path $logDir -Force | Out-Null

$script:procs = @{
    API = $null
    UI  = $null
    PY  = $null
}

$script:logFiles = @{
    API = Join-Path $logDir "api.log"
    UI  = Join-Path $logDir "ui.log"
    PY  = Join-Path $logDir "python-ai.log"
}

# --- Main Window ---
$form = New-Object System.Windows.Forms.Form
$form.Text = "STAR MULTIMEDIA v2.0 - Local Control Center"
$form.Size = New-Object System.Drawing.Size(960, 680)
$form.StartPosition = "CenterScreen"
$form.BackColor = [System.Drawing.Color]::FromArgb(15, 23, 42)
$form.ForeColor = [System.Drawing.Color]::FromArgb(226, 232, 240)
$form.Font = New-Object System.Drawing.Font("Segoe UI", 9.5)

function New-Btn($text, $x, $y, $w, $h, $bg) {
    $b = New-Object System.Windows.Forms.Button
    $b.Text = $text
    $b.Location = New-Object System.Drawing.Point($x, $y)
    $b.Size = New-Object System.Drawing.Size($w, $h)
    $b.FlatStyle = "Flat"
    $b.BackColor = $bg
    $b.ForeColor = [System.Drawing.Color]::White
    $b.FlatAppearance.BorderSize = 0
    return $b
}

function New-Lbl($text, $x, $y, $w, $h) {
    $l = New-Object System.Windows.Forms.Label
    $l.Text = $text
    $l.Location = New-Object System.Drawing.Point($x, $y)
    $l.Size = New-Object System.Drawing.Size($w, $h)
    return $l
}

# Header & Quick Actions
$title = New-Lbl "STAR MULTIMEDIA v2.0 — Local Service & Environment Control" 16 12 560 26
$title.Font = New-Object System.Drawing.Font("Segoe UI", 12, [System.Drawing.FontStyle]::Bold)
$form.Controls.Add($title)

$btnStartAll = New-Btn "Start All" 590 10 105 32 ([System.Drawing.Color]::FromArgb(22, 163, 74))
$btnStopAll  = New-Btn "Stop All" 705 10 105 32 ([System.Drawing.Color]::FromArgb(220, 38, 38))
$btnOpenDash = New-Btn "Open UI" 820 10 110 32 ([System.Drawing.Color]::FromArgb(2, 132, 199))
$form.Controls.AddRange(@($btnStartAll, $btnStopAll, $btnOpenDash))

# Environment & Config Group
$envGroup = New-Object System.Windows.Forms.GroupBox
$envGroup.Text = "Environment & Runtime Controls"
$envGroup.Location = New-Object System.Drawing.Point(16, 50)
$envGroup.Size = New-Object System.Drawing.Size(914, 102)
$envGroup.ForeColor = [System.Drawing.Color]::FromArgb(148, 163, 184)
$form.Controls.Add($envGroup)

$envGroup.Controls.Add((New-Lbl "Inference Provider:" 14 26 125 22))
$cmbProvider = New-Object System.Windows.Forms.ComboBox
$cmbProvider.Location = New-Object System.Drawing.Point(140, 23)
$cmbProvider.Size = New-Object System.Drawing.Size(120, 24)
$cmbProvider.DropDownStyle = "DropDownList"
$cmbProvider.Items.AddRange(@("ort-cpu", "ort-dml-0", "ort-dml-1", "cpu", "opencl"))
$cmbProvider.SelectedIndex = 0
$envGroup.Controls.Add($cmbProvider)

$envGroup.Controls.Add((New-Lbl "ASPNETCORE_ENV:" 275 26 120 22))
$cmbEnv = New-Object System.Windows.Forms.ComboBox
$cmbEnv.Location = New-Object System.Drawing.Point(398, 23)
$cmbEnv.Size = New-Object System.Drawing.Size(120, 24)
$cmbEnv.DropDownStyle = "DropDownList"
$cmbEnv.Items.AddRange(@("Development", "Production"))
$cmbEnv.SelectedIndex = 0
$envGroup.Controls.Add($cmbEnv)

$chkDb = New-Object System.Windows.Forms.CheckBox
$chkDb.Text = "SQL Server (Database:Enabled)"
$chkDb.Location = New-Object System.Drawing.Point(535, 24)
$chkDb.Size = New-Object System.Drawing.Size(210, 24)
$envGroup.Controls.Add($chkDb)

$chkAuth = New-Object System.Windows.Forms.CheckBox
$chkAuth.Text = "Require JWT Auth"
$chkAuth.Location = New-Object System.Drawing.Point(755, 24)
$chkAuth.Size = New-Object System.Drawing.Size(145, 24)
$envGroup.Controls.Add($chkAuth)

$envGroup.Controls.Add((New-Lbl "API URL:" 14 62 60 22))
$txtApiUrl = New-Object System.Windows.Forms.TextBox
$txtApiUrl.Text = "http://localhost:5078"
$txtApiUrl.Location = New-Object System.Drawing.Point(76, 59)
$txtApiUrl.Size = New-Object System.Drawing.Size(165, 24)
$envGroup.Controls.Add($txtApiUrl)

$envGroup.Controls.Add((New-Lbl "UI URL:" 255 62 55 22))
$txtUiUrl = New-Object System.Windows.Forms.TextBox
$txtUiUrl.Text = "http://localhost:5080"
$txtUiUrl.Location = New-Object System.Drawing.Point(312, 59)
$txtUiUrl.Size = New-Object System.Drawing.Size(165, 24)
$envGroup.Controls.Add($txtUiUrl)

$chkPyEnabled = New-Object System.Windows.Forms.CheckBox
$chkPyEnabled.Text = "Enable Python AI Sidecar (Port 8000)"
$chkPyEnabled.Location = New-Object System.Drawing.Point(495, 60)
$chkPyEnabled.Size = New-Object System.Drawing.Size(260, 24)
$envGroup.Controls.Add($chkPyEnabled)

# Services Status & Controls
$svcGroup = New-Object System.Windows.Forms.GroupBox
$svcGroup.Text = "Services"
$svcGroup.Location = New-Object System.Drawing.Point(16, 160)
$svcGroup.Size = New-Object System.Drawing.Size(914, 118)
$svcGroup.ForeColor = [System.Drawing.Color]::FromArgb(148, 163, 184)
$form.Controls.Add($svcGroup)

$lblApiState = New-Lbl "API (.NET 10): Stopped" 14 26 360 22
$btnApiStart = New-Btn "Start API" 690 22 100 25 ([System.Drawing.Color]::FromArgb(37, 99, 235))
$btnApiStop  = New-Btn "Stop API" 800 22 100 25 ([System.Drawing.Color]::FromArgb(100, 116, 139))

$lblUiState = New-Lbl "UI (Razor): Stopped" 14 56 360 22
$btnUiStart = New-Btn "Start UI" 690 52 100 25 ([System.Drawing.Color]::FromArgb(37, 99, 235))
$btnUiStop  = New-Btn "Stop UI" 800 52 100 25 ([System.Drawing.Color]::FromArgb(100, 116, 139))

$lblPyState = New-Lbl "Python AI (FastAPI): Stopped" 14 86 360 22
$btnPyStart = New-Btn "Start Python" 690 82 100 25 ([System.Drawing.Color]::FromArgb(37, 99, 235))
$btnPyStop  = New-Btn "Stop Python" 800 82 100 25 ([System.Drawing.Color]::FromArgb(100, 116, 139))

$svcGroup.Controls.AddRange(@(
    $lblApiState, $btnApiStart, $btnApiStop,
    $lblUiState, $btnUiStart, $btnUiStop,
    $lblPyState, $btnPyStart, $btnPyStop
))

# Logs Viewer
$form.Controls.Add((New-Lbl "Live Service Logs:" 16 288 130 22))
$cmbLogSource = New-Object System.Windows.Forms.ComboBox
$cmbLogSource.Location = New-Object System.Drawing.Point(150, 285)
$cmbLogSource.Size = New-Object System.Drawing.Size(140, 24)
$cmbLogSource.DropDownStyle = "DropDownList"
$cmbLogSource.Items.AddRange(@("API", "UI", "PY"))
$cmbLogSource.SelectedIndex = 0
$form.Controls.Add($cmbLogSource)

$btnClearLog = New-Btn "Clear View" 830 284 100 25 ([System.Drawing.Color]::FromArgb(71, 85, 105))
$form.Controls.Add($btnClearLog)

$txtLogs = New-Object System.Windows.Forms.TextBox
$txtLogs.Multiline = $true
$txtLogs.ReadOnly = $true
$txtLogs.ScrollBars = "Both"
$txtLogs.WordWrap = $false
$txtLogs.Location = New-Object System.Drawing.Point(16, 316)
$txtLogs.Size = New-Object System.Drawing.Size(914, 310)
$txtLogs.BackColor = [System.Drawing.Color]::FromArgb(2, 6, 23)
$txtLogs.ForeColor = [System.Drawing.Color]::FromArgb(125, 211, 252)
$txtLogs.Font = New-Object System.Drawing.Font("Consolas", 9)
$form.Controls.Add($txtLogs)

# --- Process Helpers ---
function Start-ServiceProc($key, $filePath, $argsText, $workDir, $envMap) {
    $existing = $script:procs[$key]
    if ($existing -and -not $existing.HasExited) { return }

    $logPath = $script:logFiles[$key]
    "" | Set-Content -Path $logPath

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $filePath
    $psi.Arguments = $argsText
    $psi.WorkingDirectory = $workDir
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($kv in $envMap.GetEnumerator()) {
        $psi.EnvironmentVariables[$kv.Key] = [string]$kv.Value
    }

    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $p.EnableRaisingEvents = $true

    $outAction = {
        if ($EventArgs.Data) {
            Add-Content -Path $Event.MessageData -Value $EventArgs.Data -ErrorAction SilentlyContinue
        }
    }
    Register-ObjectEvent -InputObject $p -EventName OutputDataReceived -Action $outAction -MessageData $logPath | Out-Null
    Register-ObjectEvent -InputObject $p -EventName ErrorDataReceived -Action $outAction -MessageData $logPath | Out-Null

    [void]$p.Start()
    $p.BeginOutputReadLine()
    $p.BeginErrorReadLine()
    $script:procs[$key] = $p
}

function Stop-ServiceProc($key) {
    $p = $script:procs[$key]
    if ($p -and -not $p.HasExited) {
        try { taskkill /PID $p.Id /T /F | Out-Null } catch {}
    }
    $script:procs[$key] = $null
}

function Start-Api() {
    $envMap = @{
        "ASPNETCORE_ENVIRONMENT" = $cmbEnv.SelectedItem.ToString()
        "Inference__Provider"    = $cmbProvider.SelectedItem.ToString()
        "Database__Enabled"      = if ($chkDb.Checked) { "true" } else { "false" }
        "Security__RequireAuth"  = if ($chkAuth.Checked) { "true" } else { "false" }
        "PythonAi__Enabled"      = if ($chkPyEnabled.Checked) { "true" } else { "false" }
    }
    $dll = Join-Path $apiDir "bin\Release\net10.0\STAR_MUTIMEDIA.dll"
    $argsText = if (Test-Path $dll) {
        "`"$dll`" --urls $($txtApiUrl.Text.Trim())"
    } else {
        "run --project `"$apiDir\STAR_MUTIMEDIA.csproj`" -c Release --urls $($txtApiUrl.Text.Trim())"
    }
    Start-ServiceProc "API" "dotnet" $argsText $apiDir $envMap
}

function Start-Ui() {
    $envMap = @{
        "ASPNETCORE_ENVIRONMENT" = $cmbEnv.SelectedItem.ToString()
        "DetectionApi__BaseUrl"  = $txtApiUrl.Text.Trim()
    }
    $dll = Join-Path $uiDir "bin\Release\net10.0\ImgToText_UI.dll"
    $argsText = if (Test-Path $dll) {
        "`"$dll`" --urls $($txtUiUrl.Text.Trim())"
    } else {
        "run --project `"$uiDir\ImgToText_UI.csproj`" -c Release --urls $($txtUiUrl.Text.Trim())"
    }
    Start-ServiceProc "UI" "dotnet" $argsText $uiDir $envMap
}

function Start-Py() {
    $venvPy = Join-Path $pyDir ".venv\Scripts\python.exe"
    if (-not (Test-Path $venvPy)) {
        [System.Windows.Forms.MessageBox]::Show("python-ai\.venv not found. Create venv and install python-ai\requirements.txt first.", "Python AI")
        return
    }
    Start-ServiceProc "PY" $venvPy "-m uvicorn app.main:app --host 127.0.0.1 --port 8000" $pyDir @{}
}

# Wire Buttons
$btnApiStart.Add_Click({ Start-Api })
$btnApiStop.Add_Click({ Stop-ServiceProc "API" })
$btnUiStart.Add_Click({ Start-Ui })
$btnUiStop.Add_Click({ Stop-ServiceProc "UI" })
$btnPyStart.Add_Click({ Start-Py })
$btnPyStop.Add_Click({ Stop-ServiceProc "PY" })

$btnStartAll.Add_Click({
    Start-Api
    Start-Ui
    if ($chkPyEnabled.Checked) { Start-Py }
})
$btnStopAll.Add_Click({
    Stop-ServiceProc "API"
    Stop-ServiceProc "UI"
    Stop-ServiceProc "PY"
})
$btnOpenDash.Add_Click({
    Start-Process "$($txtUiUrl.Text.Trim().TrimEnd('/'))/Dashboard"
})
$btnClearLog.Add_Click({
    $k = $cmbLogSource.SelectedItem.ToString()
    "" | Set-Content -Path $script:logFiles[$k]
    $txtLogs.Clear()
})

# Refresh Timer (status + tail logs)
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 1000
$timer.Add_Tick({
    $apiRun = $script:procs["API"] -and -not $script:procs["API"].HasExited
    $uiRun  = $script:procs["UI"]  -and -not $script:procs["UI"].HasExited
    $pyRun  = $script:procs["PY"]  -and -not $script:procs["PY"].HasExited

    $lblApiState.Text = if ($apiRun) { "API (.NET 10): Running (PID $($script:procs['API'].Id))" } else { "API (.NET 10): Stopped" }
    $lblApiState.ForeColor = if ($apiRun) { [System.Drawing.Color]::LimeGreen } else { [System.Drawing.Color]::LightGray }

    $lblUiState.Text = if ($uiRun) { "UI (Razor): Running (PID $($script:procs['UI'].Id))" } else { "UI (Razor): Stopped" }
    $lblUiState.ForeColor = if ($uiRun) { [System.Drawing.Color]::LimeGreen } else { [System.Drawing.Color]::LightGray }

    $lblPyState.Text = if ($pyRun) { "Python AI (FastAPI): Running (PID $($script:procs['PY'].Id))" } else { "Python AI (FastAPI): Stopped" }
    $lblPyState.ForeColor = if ($pyRun) { [System.Drawing.Color]::LimeGreen } else { [System.Drawing.Color]::LightGray }

    $k = $cmbLogSource.SelectedItem.ToString()
    $lp = $script:logFiles[$k]
    if (Test-Path $lp) {
        $lines = Get-Content -Path $lp -Tail 120 -ErrorAction SilentlyContinue
        $joined = ($lines -join [Environment]::NewLine)
        if ($txtLogs.Text -ne $joined) {
            $txtLogs.Text = $joined
            $txtLogs.SelectionStart = $txtLogs.TextLength
            $txtLogs.ScrollToCaret()
        }
    }
})
$timer.Start()

$form.Add_FormClosing({
    $timer.Stop()
    Stop-ServiceProc "API"
    Stop-ServiceProc "UI"
    Stop-ServiceProc "PY"
})

[void]$form.ShowDialog()
