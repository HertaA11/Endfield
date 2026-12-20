$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'local-common.ps1')
$caseRoot = Split-Path -Parent $PSScriptRoot
$targets = @(
    @{ PidFile='server.pid'; Executable=(Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source; Argument=(Join-Path $caseRoot 'server\src\bin\Release\net8.0\Campofinale.dll') },
    @{ PidFile='mongodb.pid'; Executable=(Join-Path $caseRoot 'tools\mongodb\mongod.exe'); Argument=$null }
)
foreach ($target in $targets) {
    $pidFile = Join-Path $PSScriptRoot $target.PidFile
    $taskProcess = Get-OwnedLocalProcess $pidFile $target.Executable $target.Argument
    if ($taskProcess) {
        Stop-Process -Id $taskProcess.ProcessId -ErrorAction Stop
        Wait-Process -Id $taskProcess.ProcessId -Timeout 15 -ErrorAction SilentlyContinue
        if (Get-Process -Id $taskProcess.ProcessId -ErrorAction SilentlyContinue) { throw "Process $($taskProcess.ProcessId) did not stop." }
        Write-Output ("Stopped local test process " + $taskProcess.ProcessId)
    }
    if (Test-Path -LiteralPath $pidFile) { Remove-Item -LiteralPath $pidFile }
}
