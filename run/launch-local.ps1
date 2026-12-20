param(
    [ValidateSet('Start', 'Verify', 'Status', 'Stop')][string]$Action = 'Start',
    [switch]$NoBuild,
    [string]$PythonExe = 'python',
    [ValidateRange(1, 600)][int]$StartupTimeoutSeconds = 120
)
$ErrorActionPreference = 'Stop'
$caseRoot = Split-Path -Parent $PSScriptRoot
$runId = [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$logRoot = Join-Path $caseRoot ('logs\local-' + $runId)
New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $caseRoot 'triage') -Force | Out-Null
$report = [ordered]@{
    action = $Action
    run_id = $runId
    started_utc = [DateTimeOffset]::UtcNow.ToString('o')
    completed_utc = $null
    status = 'running'
    real_game_client = $false
    log_directory = $logRoot
    services = $null
    checks = [ordered]@{}
    stages = @()
}
$exitCode = 1
$mutex = $null
$locked = $false

function Invoke-LocalStage([string]$Name, [string]$Label, [scriptblock]$Work) {
    Write-Host "[$Label]"
    $stage = [ordered]@{ name = $Name; status = 'running'; elapsed_seconds = 0 }
    $report.stages += $stage
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        & $Work
        $stage.status = 'pass'
    } catch {
        $stage.status = 'failed'
        $stage['error'] = $_.Exception.Message
        throw
    } finally { $stage.elapsed_seconds = [Math]::Round($timer.Elapsed.TotalSeconds, 3) }
}

function Get-LocalSnapshot($Context) {
    $owned = Get-LocalProcesses $Context
    $snapshot = [ordered]@{
        server_pid = $(if ($owned.Server) { [int]$owned.Server.ProcessId } else { $null })
        mongodb_pid = $(if ($owned.Mongo) { [int]$owned.Mongo.ProcessId } else { $null })
        health_url = $Context.HealthUrl
        game_endpoint = '{0}:{1}' -f $Context.Config.gameServer.accessAddress, $Context.Config.gameServer.accessPort
        server_log_directory = $null
    }
    $serviceFile = Join-Path $PSScriptRoot 'local-service.json'
    if (Test-Path -LiteralPath $serviceFile) {
        $service = Get-Content -LiteralPath $serviceFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($owned.Server -and $service.server_pid -eq $owned.Server.ProcessId) { $snapshot.server_log_directory = $service.log_directory }
    }
    return $snapshot
}

function Invoke-LocalPython([string[]]$Arguments, [string]$Stdout, [string]$Stderr) {
    # Windows PowerShell turns native stderr into ErrorRecords. Keep the traceback in
    # the log and use the process exit code instead of aborting on its first line.
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & $pythonPath @Arguments 1> $Stdout 2> $Stderr
        return $LASTEXITCODE
    } finally { $ErrorActionPreference = $savedPreference }
}

function Invoke-LocalProbe([string]$Name, [string]$Label, [string]$Script) {
    $destination = Join-Path $logRoot ($Name + '-integration.json')
    $probeExitCode = Invoke-LocalPython @((Join-Path $caseRoot ('tools\' + $Script)), $caseRoot, '--output', $destination) (Join-Path $logRoot ($Name + '.stdout.log')) (Join-Path $logRoot ($Name + '.stderr.log'))
    if (!(Test-Path -LiteralPath $destination)) { throw "$Name produced no report; inspect $logRoot." }
    $result = Get-Content -LiteralPath $destination -Raw -Encoding UTF8 | ConvertFrom-Json
    $checks = @($result.checks.PSObject.Properties)
    $report.checks[$Name] = [ordered]@{ status = $result.status; count = $checks.Count; report = $destination }
    if ($probeExitCode -ne 0 -or $result.status -ne 'pass' -or $checks.Count -eq 0 -or @($checks | Where-Object { $_.Value -ne $true }).Count -gt 0) {
        throw "$Name failed: $($result.error); inspect $destination."
    }
    Write-Host ("{0}通过 {1} 项检查" -f $Label, $checks.Count)
}

Write-Host '终末地 1.7.2 本地服务端'
if ($Action -eq 'Start') { Write-Host '此入口启动本地服务端，并使用模拟客户端联调。' }

try {
    . (Join-Path $PSScriptRoot 'local-common.ps1')
    $hash = [System.Security.Cryptography.SHA256]::Create()
    try { $lockId = [BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($caseRoot.ToLowerInvariant()))).Replace('-', '') } finally { $hash.Dispose() }
    $mutex = New-Object System.Threading.Mutex($false, ('Local\EndfieldLocal-' + $lockId))
    try { $locked = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another local launcher is active. Wait for it to finish.' }
    if ($Action -eq 'Stop') {
        Invoke-LocalStage 'stop' '停止本地服务' { & (Join-Path $PSScriptRoot 'stop-local.ps1') }
        $report.status = 'stopped'
    } else {
        $context = Invoke-LocalStage 'configuration' '读取本地配置' { Get-LocalContext }
        if ($Action -in @('Start', 'Verify')) {
            Invoke-LocalStage 'preflight' '检查运行环境' {
                $script:pythonPath = (Get-Command $PythonExe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
                $pythonCheck = "import sys; from pathlib import Path; sys.path.insert(0,str(Path(sys.argv[1])/'tools'/'python')); import cryptography, google.protobuf; assert sys.version_info >= (3,12), 'Python 3.12+ required'; print(sys.version)"
                $pythonExitCode = Invoke-LocalPython @('-c', $pythonCheck, $caseRoot) (Join-Path $logRoot 'python.log') (Join-Path $logRoot 'python.stderr.log')
                if ($pythonExitCode -ne 0) { throw "Python dependency check failed; inspect $logRoot." }
                foreach ($required in @('exports\protocol\Endfield.current.pb', 'exports\protocol\command-ids.json', 'exports\vfs\vfs-summary.json', 'run\Data\Static\bar.jpg')) {
                    if (!(Test-Path -LiteralPath (Join-Path $caseRoot $required))) { throw "Required input missing: $required" }
                }
            }
        }
        if ($Action -eq 'Start') {
            Invoke-LocalStage 'start' '启动或复用本地服务' {
                & (Join-Path $PSScriptRoot 'start-local.ps1') -NoBuild:$NoBuild -StartupTimeoutSeconds $StartupTimeoutSeconds -LogDirectory $logRoot | Out-File -LiteralPath (Join-Path $logRoot 'startup.log') -Encoding UTF8
            }
        }
        Invoke-LocalStage 'health' '检查服务是否就绪' {
            $report.services = Get-LocalSnapshot $context
            if (!$report.services.server_pid -or !$report.services.mongodb_pid) { throw 'The local server and MongoDB must both be running with matching recorded paths.' }
            $health = Get-LocalHealth $context.HealthUrl
            $report.services['health'] = $health
            if ($health.status -ne 'Online' -or $health.gameVersion -ne '1.7.2') { throw 'Local service is not ready for version 1.7.2.' }
        }
        if ($Action -in @('Start', 'Verify')) {
            Invoke-LocalStage 'dispatch' '调度接口检查' { Invoke-LocalProbe 'dispatch' '调度接口' 'verify_dispatch.py' }
            Invoke-LocalStage 'live' '模拟客户端联调' { Invoke-LocalProbe 'live' '模拟客户端联调' 'verify_live.py' }
        }
        $report.status = 'pass'
    }
    $exitCode = 0
} catch {
    $report.status = 'failed'
    $report['error'] = $_.Exception.Message
    Write-Host ("操作失败。" + $_.Exception.Message) -ForegroundColor Red
} finally {
    $report.completed_utc = [DateTimeOffset]::UtcNow.ToString('o')
    $json = $report | ConvertTo-Json -Depth 12
    $json | Set-Content -LiteralPath (Join-Path $logRoot 'launch.json') -Encoding UTF8
    # A losing concurrent invocation keeps its own report without replacing the active run's summary.
    if ($locked) { $json | Set-Content -LiteralPath (Join-Path $caseRoot 'triage\local-launch.json') -Encoding UTF8 }
    if ($locked) { $mutex.ReleaseMutex() }
    if ($mutex) { $mutex.Dispose() }
}
if ($exitCode -eq 0) {
    switch ($Action) {
        'Start' { Write-Host '本地服务端已在后台运行。真实客户端登录和进场仍未验证。' }
        'Verify' { Write-Host '模拟客户端联调已完成。真实客户端登录和进场仍未验证。' }
        'Status' { Write-Host '本地服务端已就绪。' }
        'Stop' { Write-Host '本地服务已停止。' }
    }
}
Write-Host ("本轮报告 {0}" -f (Join-Path $logRoot 'launch.json'))
exit $exitCode
