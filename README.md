# Endfield(终末地国服) 1.7.2 · Campofinale 

**English** · [简体中文](README.zh-CN.md)

Run the Campofinale server on a Windows PC for local testing. This checkout includes the C# server, Protobuf definitions, game data tables, a portable MongoDB runtime and verification tools. The game client and client patches are separate.

## 1.7.2 Android client compatibility

- Dispatch serves the 1.7.2 remote config endpoints (`canary`, `network_config`, `game_config`, `gameupdate-remote-config`, `download-remote-config`, `u8-remote-config`, `agreement_version`) and the launcher `get_latest_game_info` / `get_latest_resources` responses.
- `server_config.json` uses `useEncryption=true` with the official CN dispatch key and `clientMockLogin=true`; local mock login accepts any numeric UID from loopback.
- Hot-update resources remain on the official CDN; the Android 1.7.2 client is redirected to the local dispatch server by a repacked APK.

The r18 snapshot supports character creation, initial story progression, team management and selected activity and gacha features. Story events, persistent trigger counts and the shop catalog are incomplete.

## Start the server

Use **Windows x64**, PowerShell 5.1 or later, Git and the [x64 .NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The first build needs access to NuGet. The server-only steps below use the bundled MongoDB and do not require Python.

Open PowerShell in a writable folder. Run the remaining commands from the repository root after cloning.

```powershell
git clone https://github.com/MeChen618/Endfield.git
cd Endfield
dotnet --list-sdks
dotnet build .\server\src\Campofinale.csproj -c Release
.\run\start-local.ps1 -NoBuild
```

The launcher creates `run/server_config.json` from the [template](run/server_config.example.json), starts MongoDB and waits for the server to finish loading. On later starts, use `.\run\start-local.ps1` to build and start in one step. Use `-NoBuild` only when the Release output is up to date.

### Check that it is ready

```powershell
Invoke-RestMethod http://127.0.0.1:10001/serverStatus | Select-Object status, gameVersion
```

Expect `Online` and `1.7.2`. If the response says `Starting`, let the resource tables finish loading and check again.

| Local service | Default address |
| --- | --- |
| Dispatch and health check | `127.0.0.1:10001` |
| Game TCP | `127.0.0.1:30080` |
| MongoDB | `127.0.0.1:37017` |

### Stop and update

```powershell
.\run\stop-local.ps1
```

After both processes stop, back up **`run/mongodb-data/`** and **`run/server_config.json`**. To update, run `git pull --ff-only` followed by `.\run\start-local.ps1`. The stop script checks the recorded processes before stopping them.

## Local settings

Edit `run/server_config.json` while the server is stopped. The launcher checks that the service addresses use IPv4 loopback. The supplied profile uses local test identities and unencrypted game traffic. Keep the ports private and use test data only.

- The server generates a private dispatch key the first time `dispatchServer.aesKey` is empty. The local checks read this same value. A client expecting a different fixed key may be incompatible. Keep the generated config out of Git.
- The story test profile uses UID `172000001`. The separate UID `91721720000001000` is reserved for regression checks. Other local profiles use free testing by default.
- Two optional web handlers can forward query parameters to `zonai.skport.com` and `cdn1.teamstardust.org`. Keep sensitive data out of those requests. On Windows the server also checks for an existing MongoDB system service and may start it.

## Optional checks

**Check team logic offline** with the .NET SDK. This test runs without MongoDB or a running game server.

```powershell
dotnet build .\tools\TransportVerification\TransportVerification.csproj -c Release -o .\artifacts\verification
dotnet .\artifacts\verification\TransportVerification.dll . --teams
```

**Check a running local server** with Python 3.12 or later. The simulated client creates or reuses a local test account.

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r .\tools\requirements.txt
.\run\launch-local.ps1 -Action Verify -PythonExe .\.venv\Scripts\python.exe
```

Use `-Action Start` in place of `-Action Verify` to start the services and run both checks. The double-click shortcuts `Start-Local.cmd` and `Stop-Local.cmd` use the same launcher. The start shortcut requires the Python packages to be available to `python` on PATH.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Build fails before compiling | Check that `dotnet --list-sdks` includes an SDK supporting .NET 8 and that NuGet is reachable. |
| A port is occupied | Stop the previous local instance. Check for other services using the three ports before restarting. |
| Startup times out | Inspect `logs/server.stderr.log`, `logs/server.stdout.log` and `logs/mongodb.log`. For the combined launcher, see `logs/local-*/launch.json` and the logs beside it. |
| Resources are missing | Keep `exports/server-resources/TableCfg/` and `exports/server-resources/Json/` in place. Start with the supplied scripts so the working directory is `run/`. |

## Source and dependencies

The server lives in [server/src](server/src), with protocol definitions in [server/Campofinale.Protocol](server/Campofinale.Protocol). [PROVENANCE.json](PROVENANCE.json) records the upstream r18 snapshot. Its original build hashes describe that snapshot.

The project uses the precompiled `StardustUtils.dll` supplied with the snapshot. Its source was unavailable. The [MongoDB directory](tools/mongodb) contains the Windows 8.0.17 executable, its license and third-party notices. Original credits and notices are retained.
