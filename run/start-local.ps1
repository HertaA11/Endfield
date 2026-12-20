param(
    [switch]$NoBuild,
    [ValidateRange(1, 600)][int]$StartupTimeoutSeconds = 120,
    [string]$LogDirectory
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'local-common.ps1')
$context = Get-LocalContext
$caseRoot = $context.Root
$logRoot = if ($LogDirectory) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($LogDirectory) } else { Join-Path $caseRoot 'logs' }
function Wait-LocalServer([int]$ServerProcessId) {
    $startupTimer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($startupTimer.Elapsed.TotalSeconds -lt $StartupTimeoutSeconds) {
        if (!(Get-Process -Id $ServerProcessId -ErrorAction SilentlyContinue)) {
            throw "Local server exited during startup; inspect $logRoot."
        }
        try {
            $status = Get-LocalHealth $context.HealthUrl
            if ($status.status -eq 'Online' -and $status.gameVersion -eq '1.7.2') { return $status }
        } catch { }
        Start-Sleep -Milliseconds 250
    }
    throw "Server startup did not finish within $StartupTimeoutSeconds seconds; inspect $logRoot."
}
$owned = Get-LocalProcesses $context
if ($owned.Server) {
    if (!$owned.Mongo) { throw 'The recorded local MongoDB process is not running.' }
    Wait-LocalServer $owned.Server.ProcessId
    return
}
foreach ($section in @($context.Config.dispatchServer, $context.Config.gameServer)) {
    if (Test-LocalPort $section.bindAddress $section.bindPort) {
        throw "Port $($section.bindPort) is occupied by a process not started by this script."
    }
}
New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
if (!$NoBuild) {
    & $context.DotnetExe build (Join-Path $caseRoot 'server\src\Campofinale.csproj') -c Release -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Server build failed.' }
}
if (!(Test-Path -LiteralPath $context.ServerDll)) { throw 'Build the server first.' }
$startedServer = $null
$startedMongo = $null
try {
    if (!$owned.Mongo) {
        if (!(Test-Path -LiteralPath $context.MongoExe)) { throw 'tools/mongodb/mongod.exe is required.' }
        if (Test-LocalPort '127.0.0.1' $context.MongoPort) {
            throw "Port $($context.MongoPort) is occupied by a process not started by this script."
        }
        $dbPath = Join-Path $PSScriptRoot 'mongodb-data'
        New-Item -ItemType Directory -Path $dbPath -Force | Out-Null
        $mongoLog = Join-Path $logRoot 'mongodb.log'
        $startedMongo = Start-Process -FilePath $context.MongoExe -ArgumentList @('--dbpath',('"'+$dbPath+'"'),'--port', $context.MongoPort, '--bind_ip','127.0.0.1','--logpath',('"'+$mongoLog+'"'),'--logappend') -WindowStyle Hidden -PassThru
        $startedMongo.Id | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'mongodb.pid')
    }
    $mongoProcessId = if ($startedMongo) { $startedMongo.Id } else { $owned.Mongo.ProcessId }
    $mongoTimer = [System.Diagnostics.Stopwatch]::StartNew()
    while (!(Test-LocalPort '127.0.0.1' $context.MongoPort)) {
        if (!(Get-Process -Id $mongoProcessId -ErrorAction SilentlyContinue) -or $mongoTimer.Elapsed.TotalSeconds -ge $StartupTimeoutSeconds) {
            throw "MongoDB did not become ready; inspect $logRoot."
        }
        Start-Sleep -Milliseconds 250
    }
    Copy-Item -LiteralPath (Join-Path $caseRoot 'server\src\1bd049032c442d00.stardust') -Destination $PSScriptRoot
    $startedServer = Start-Process -FilePath $context.DotnetExe -ArgumentList ('"'+$context.ServerDll+'"') -WorkingDirectory $PSScriptRoot -RedirectStandardOutput (Join-Path $logRoot 'server.stdout.log') -RedirectStandardError (Join-Path $logRoot 'server.stderr.log') -WindowStyle Hidden -PassThru
    $startedServer.Id | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'server.pid')
    $serviceRecord = [ordered]@{ started_utc = [DateTimeOffset]::UtcNow.ToString('o'); log_directory = $logRoot; server_pid = $startedServer.Id; mongodb_pid = $mongoProcessId }
    $serviceRecord | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'local-service.json') -Encoding UTF8
    Wait-LocalServer $startedServer.Id
} catch {
    # Roll back only processes created by this invocation; retain existing services and data.
    foreach ($taskProcess in @($startedServer, $startedMongo)) {
        if ($taskProcess -and !$taskProcess.HasExited) { $taskProcess.Kill(); $taskProcess.WaitForExit() }
    }
    if ($startedServer) { Remove-Item -LiteralPath (Join-Path $PSScriptRoot 'server.pid') -ErrorAction SilentlyContinue }
    if ($startedMongo) { Remove-Item -LiteralPath (Join-Path $PSScriptRoot 'mongodb.pid') -ErrorAction SilentlyContinue }
    throw
}
