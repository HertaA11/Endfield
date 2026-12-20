# Shared by the local launch and stop scripts. Compatible with Windows PowerShell 5.1.
Add-Type -AssemblyName System.Net.Http

function Get-LocalContext {
    $root = Split-Path -Parent $PSScriptRoot
    $configPath = Join-Path $PSScriptRoot 'server_config.json'
    if (!(Test-Path -LiteralPath $configPath)) {
        [System.IO.File]::Copy((Join-Path $PSScriptRoot 'server_config.example.json'), $configPath)
    }
    $config = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($section in @($config.dispatchServer, $config.gameServer)) {
        foreach ($name in @('bindAddress', 'accessAddress')) {
            $address = [System.Net.IPAddress]::Parse($section.$name)
            if (![System.Net.IPAddress]::IsLoopback($address) -or $address.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) {
                throw 'The local launcher requires IPv4 loopback addresses.'
            }
        }
        foreach ($name in @('bindPort', 'accessPort')) {
            if ($section.$name -isnot [int] -and $section.$name -isnot [long]) { throw "Invalid $name." }
            if ($section.$name -lt 1 -or $section.$name -gt 65535) { throw "Invalid $name." }
        }
    }
    $mongo = [Uri]$config.mongoDatabase.uri
    if ($mongo.Scheme -ne 'mongodb' -or $mongo.Host -ne '127.0.0.1' -or $mongo.Port -lt 1 -or $mongo.Port -gt 65535 -or $mongo.UserInfo) {
        throw 'The local launcher requires mongodb://127.0.0.1:<port> without credentials.'
    }
    [pscustomobject]@{
        Root = $root
        Config = $config
        HealthUrl = 'http://{0}:{1}/serverStatus' -f $config.dispatchServer.bindAddress, $config.dispatchServer.bindPort
        MongoPort = $mongo.Port
        MongoExe = Join-Path $root 'tools\mongodb\mongod.exe'
        ServerDll = Join-Path $root 'server\src\bin\Release\net8.0\Campofinale.dll'
        DotnetExe = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    }
}

function Get-OwnedLocalProcess([string]$PidFile, [string]$Executable, [string]$Argument) {
    if (!(Test-Path -LiteralPath $PidFile)) { return $null }
    $savedProcessId = 0
    if (![int]::TryParse((Get-Content -LiteralPath $PidFile -Raw).Trim(), [ref]$savedProcessId) -or $savedProcessId -le 0) {
        return $null
    }
    $taskProcess = Get-CimInstance Win32_Process -Filter "ProcessId = $savedProcessId" -ErrorAction Stop
    if (!$taskProcess -or !$taskProcess.ExecutablePath -or $taskProcess.ExecutablePath -ine $Executable) { return $null }
    if ($Argument) {
        $escaped = [regex]::Escape($Argument)
        if (!$taskProcess.CommandLine -or $taskProcess.CommandLine -notmatch ('(?i)(?:^|\s)(?:"' + $escaped + '"|' + $escaped + ')(?=\s|$)')) {
            return $null
        }
    }
    return $taskProcess
}

function Get-LocalProcesses($Context) {
    [pscustomobject]@{
        Server = Get-OwnedLocalProcess (Join-Path $PSScriptRoot 'server.pid') $Context.DotnetExe $Context.ServerDll
        Mongo = Get-OwnedLocalProcess (Join-Path $PSScriptRoot 'mongodb.pid') $Context.MongoExe
    }
}

function Get-LocalHealth([string]$Url) {
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.UseProxy = $false
    $handler.AllowAutoRedirect = $false
    $client = New-Object System.Net.Http.HttpClient($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(2)
    try {
        $response = $client.GetAsync($Url).GetAwaiter().GetResult()
        try {
            if (!$response.IsSuccessStatusCode) { throw "Health endpoint returned HTTP $([int]$response.StatusCode)." }
            $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
        } finally { $response.Dispose() }
    } finally { $client.Dispose() }
}

function Test-LocalPort([string]$Address, [int]$Port) {
    $probe = New-Object System.Net.Sockets.TcpClient
    try {
        $pending = $probe.ConnectAsync($Address, $Port)
        if (!$pending.Wait(500)) { return $false }
        return $probe.Connected
    } catch { return $false } finally { $probe.Dispose() }
}
