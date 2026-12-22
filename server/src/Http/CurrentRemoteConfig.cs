using HttpServerLite;
using Newtonsoft.Json;
using System.Security.Cryptography;
using System.Text;

namespace Campofinale.Http;

/// <summary>Query-based remote configuration used by the 1.7.2 client.</summary>
public static class CurrentRemoteConfig
{
    [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/v2/canary")]
    public static async Task GetConfig(HttpContext ctx)
    {
        string appId = ctx.Request.RetrieveQueryValue("appId");
        string name = ctx.Request.RetrieveQueryValue("configName");
        if (appId is not ("3" or "1003") || string.IsNullOrEmpty(name))
        {
            await Error(ctx, 400, "appId must be 3 or 1003 and configName is required.");
            return;
        }

        var config = Server.config
            ?? throw new InvalidOperationException("Server configuration is required.");
        var settings = config.dispatchServer;
        string root = new UriBuilder("http", settings.accessAddress,
            settings.accessPort).Uri.AbsoluteUri.TrimEnd('/');
        object? data = name switch
        {
            "network_config" => new
            {
                hgage = "https://web.hycdn.cn/endfield/protocol/cadpa-age.txt",
                hggov = "https://beian.miit.gov.cn/",
                u8root = root + "/u8",
                gameclose = false,
                netlogurl = "",
                launcherurl = root,
                cloudGameUrl = "https://endfield.hypergryph.com/cloud?hg_media=pop_up_mobile",
                lowScoreTipSubChannelBlacklist = "337,911,407,2,310"
            },
            "game_config" => new
            {
                mockLogin = config.serverOptions.clientMockLogin,
                selectSrv = false,
                enableHotUpdate = true,
                enableIFixHotKeyReload = false,
                disableAllNetLog = true
            },
            _ => null
        };
        if (data is null)
        {
            await Error(ctx, 404, "Unsupported remote configuration.");
            return;
        }

        // _ConfigAppID/_ConfigKey select different keys for CN and overseas.
        string configuredKey = settings.aesKey;
        string key = string.IsNullOrEmpty(configuredKey)
            ? appId == "3" ? DispatchCN.AES_KEY : Dispatch.AES_KEY
            : configuredKey;
        using var aes = Aes.Create();
        aes.Key = Convert.FromBase64String(key);
        aes.GenerateIV();
        byte[] plain = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(data));
        byte[] cipher = aes.EncryptCbc(plain, aes.IV, PaddingMode.PKCS7);
        byte[] envelope = new byte[aes.IV.Length + cipher.Length];
        aes.IV.CopyTo(envelope, 0);
        cipher.CopyTo(envelope, aes.IV.Length);
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        await ctx.Response.SendAsync(Convert.ToBase64String(envelope));
    }

    [StaticRoute(HttpServerLite.HttpMethod.GET, "/get_server_list")]
    public static async Task GetLocalServerList(HttpContext ctx)
    {
        var game = Server.config?.gameServer
            ?? throw new InvalidOperationException("Game server configuration is required.");
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.SendAsync(JsonConvert.SerializeObject(new
        {
            servers = new[] { new { name = "Campofinale", addr = game.accessAddress, port = game.accessPort } }
        }));
    }

    [StaticRoute(HttpServerLite.HttpMethod.POST, "/get_server_list")]
    public static Task PostLocalServerList(HttpContext ctx)
    {
        // Consume the request before sending a response so closing the connection
        // cannot reset a client that included a JSON body.
        _ = ctx.Request.DataAsBytes;
        return GetLocalServerList(ctx);
    }

    [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/game/get_latest_resources")]
    public static async Task GetLocalResourceVersion(HttpContext ctx)
    {
        // 1.7.2 官方资源版本与 CDN 路径（抓包得到的 get_latest_resources 原样）
        const string version = "12641590-7";
        const string root = "https://beyond.hycdn.cn/6LL0KJuqHBVz33WK/1.7/resource/Android";
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.SendAsync(JsonConvert.SerializeObject(new
        {
            resources = new[]
            {
                new { name = "main", version, path = $"{root}/main/{version}_uGNh7Oqquj3mkB56/files" },
                new { name = "initial", version, path = $"{root}/initial/{version}_0CgSA7b2yGavluh7/files" }
            },
            configs = "{\"kick_flag\":true}",
            res_version = $"initial_{version}_main_{version}",
            patch_index_path = "",
            domain = "https://beyond.hycdn.cn",
            resource_keys = new[]
            {
                new { key = "1d7d4", value = "RoPtpVVkqhExRe+/iHIFucoXD8Ux6d5MhLRuR8L61Q9b0cceDSEujLX/Dslw8jPfwk/yqVoEDQMgfdt+Ihvx2Q==" }
            }
        }));
    }

    private static async Task Error(HttpContext ctx, int status, string message)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.SendAsync(JsonConvert.SerializeObject(new { error = message }));
    }
}
