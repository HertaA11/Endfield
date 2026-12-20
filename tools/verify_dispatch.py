"""Verify 1.7.2 remote configuration over loopback with an independent AES decoder."""
import argparse
import base64
from datetime import datetime, timezone
from ipaddress import ip_address
import json
from pathlib import Path
import sys
import urllib.error
import urllib.parse
import urllib.request

sys.path.insert(0, str(Path(__file__).parent / "python"))
from cryptography.hazmat.primitives import padding
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes


class NoRedirects(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def loopback_http(settings):
    port = settings["bindPort"]
    if type(port) is not int or not 1 <= port <= 65535:
        raise ValueError("Dispatch bind port must be a TCP port number")
    # Reject redirects as well as proxies so all HTTP requests stay on loopback.
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirects())
    return f"http://127.0.0.1:{port}", opener


def parse_local_game_endpoint(response):
    servers = response.get("servers") if isinstance(response, dict) else None
    if not isinstance(servers, list) or len(servers) != 1:
        raise ValueError("Game server list must contain exactly one server")
    server = servers[0]
    if not isinstance(server, dict) or server.get("name") != "Campofinale":
        raise ValueError("Game server list must advertise Campofinale")
    address, port = server.get("addr"), server.get("port")
    if not isinstance(address, str) or not ip_address(address).is_loopback:
        raise ValueError("Game server address must be a loopback IP literal")
    if type(port) is not int or not 1 <= port <= 65535:
        raise ValueError("Game server port must be a TCP port number")
    return address, port


def run(root, output_path=None):
    report = {"probe": "current remote config and SDK routing", "real_game_client": False,
              "timestamp_utc": datetime.now(timezone.utc).isoformat(), "checks": {}}

    def require(condition, name):
        report["checks"][name] = bool(condition)
        if not condition:
            raise ValueError(name)

    def get(path):
        try:
            with http.open(base + path, timeout=10) as response:
                return response.status, response.read()
        except urllib.error.HTTPError as error:
            return error.code, error.read()

    def route(app, name, platform="default"):
        # FRemoteConfigRequest.MakeRequestUrl, RVA 0x531AD20.
        query = {"appId": str(app), "env": "prod", "subEnv": "default", "channel": "default",
                 "platform": platform, "configName": name, "appVersion": "1.7.2", "deviceId": "local probe"}
        return "/api/remote_config/v2/canary?" + urllib.parse.urlencode(query)

    def decrypt(raw, key):
        blob = base64.b64decode(raw, validate=True)
        require(len(blob) >= 32 and len(blob) % 16 == 0, "IV-prefixed AES envelope has valid length")
        decoder = Cipher(algorithms.AES(base64.b64decode(key)), modes.CBC(blob[:16])).decryptor()
        padded = decoder.update(blob[16:]) + decoder.finalize()
        unpad = padding.PKCS7(128).unpadder()
        return json.loads(unpad.update(padded) + unpad.finalize())

    try:
        config = json.loads((root / "run/server_config.json").read_text(encoding="utf-8-sig"))
        settings = config["dispatchServer"]
        base, http = loopback_http(settings)
        key = settings.get("aesKey")
        require(bool(key), "local dispatch key has been initialized")
        for app in (3, 1003):
            status, raw = get(route(app, "network_config"))
            require(status == 200, f"app {app} network_config HTTP 200")
            network = decrypt(raw, key)
            expected = f"http://{settings['accessAddress']}:{settings['accessPort']}/u8"
            require(network["u8root"] == expected, f"app {app} U8 routes to configured local dispatch")
            require(network["netlogurl"] == "", f"app {app} network logs have no external collector")
            status, second = get(route(app, "network_config"))
            require(status == 200 and second != raw and decrypt(second, key) == network,
                    f"app {app} randomized IV preserves decoded config")
            for platform in ("Windows", "Android"):
                status, raw = get(route(app, "game_config", platform))
                require(status == 200, f"app {app} {platform} game_config HTTP 200")
                game = decrypt(raw, key)
                require(game["enableHotUpdate"] is False and game["mockLogin"] is config.get("serverOptions", {}).get("clientMockLogin", False)
                        and game["selectSrv"] is False and game["disableAllNetLog"] is True,
                        f"app {app} {platform} local SDK flow selected")

        for path, expected in [
            ("/api/remote_config/v2/canary", 400),
            ("/api/remote_config/v2/canary?appId=3", 400),
            (route(0, "network_config"), 400),
            (route(3, "unknown_config"), 404),
        ]:
            status, raw = get(path)
            require(status == expected and bool(json.loads(raw)["error"]), f"invalid request returns {expected}: {path}")

        status, raw = get("/api/remote_config/3/prod-engine/default/default/engine_config")
        engine = json.loads(raw)
        require(status == 200 and "Windows" in json.loads(engine["Configs"]), "engine boot configuration remains available")
        status, raw = get("/get_server_list")
        require(status == 200, "client game server list HTTP 200")
        game_settings = config["gameServer"]
        require(parse_local_game_endpoint(json.loads(raw)) == (game_settings["accessAddress"], game_settings["accessPort"]),
                "client game server list advertises the configured loopback game endpoint")
        request = urllib.request.Request(base + "/get_server_list", data=b"{}",
                                         headers={"Content-Type": "application/json"}, method="POST")
        with http.open(request, timeout=10) as response:
            require(response.status == 200 and json.load(response) == json.loads(raw),
                    "real client POST server list matches the GET response")
        status, raw = get("/static/bar.jpg")
        require(status == 200 and raw == (root / "run/Data/Static/bar.jpg").read_bytes(),
                "existing static image returns its file bytes")
        status, _ = get("/resource/hotfix/files/__missing_dispatch_probe__.txt")
        require(status == 404, "missing static resource returns HTTP 404")
        status, raw = get("/api/game/get_latest_resources?platform=Windows&version=1.7.2")
        resources = json.loads(raw)
        require(status == 200 and isinstance(resources, dict), "resource version endpoint returns an object")
        channels = {entry["name"]: entry for entry in resources["resources"]}
        require(len(resources["resources"]) == 2 and set(channels) == {"main", "initial"},
                "resource response lists each installed channel once")
        builds = {str(entry["version"]) for entry in json.loads((root / "exports/vfs/vfs-summary.json").read_text(encoding="utf-8"))}
        require(len(builds) == 1 and all(entry["version"] in builds for entry in channels.values()),
                "both channels use the validated local VFS build")
        require(resources["res_version"] == f"initial_{channels['initial']['version']}_main_{channels['main']['version']}",
                "combined resource version describes the advertised channels")
        require(resources["domain"] == resources["patch_index_path"] == ""
                and all(entry["path"] == "" for entry in channels.values()),
                "installed resource response has no download destinations")
        require(isinstance(resources["resource_keys"], list) and isinstance(json.loads(resources["configs"]), dict),
                "resource bundle settings match the current client schema")
        for app_code in ("dd7b852d5f1dd9da", "c7d97aca2dbcc333", "a65356244d22261b"):
            status, raw = get("/app/v1/config?" + urllib.parse.urlencode({"appCode": app_code}))
            account_config = json.loads(raw)
            require(status == 200 and account_config["status"] == 0
                    and "antiAddiction" in account_config["data"]
                    and "hypergryph.com" in account_config["data"]["agreementUrl"]["account"],
                    f"CN SDK appCode {app_code} receives CN account config")
        report["status"] = "pass"
    except Exception as error:
        report["status"] = "failed"
        report["error"] = str(error)
    output = output_path if output_path is not None else root / "triage/dispatch-integration.json"
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return report["status"] == "pass"


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("root", type=Path)
    parser.add_argument("--output", type=Path, help="Write this run's report to a separate path")
    args = parser.parse_args()
    raise SystemExit(not run(args.root.resolve(), args.output))
