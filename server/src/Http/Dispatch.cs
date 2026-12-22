using Campofinale.Game;
using Campofinale.Resource;
using Campofinale.Resource.Table;
using HttpServerLite;
using Newtonsoft.Json;
using StardustUtils;
using System.Security.Cryptography;
using System.Text;

namespace Campofinale.Http
{
    public class Dispatch
    {
        public static string AES_KEY = System.Environment.GetEnvironmentVariable("CF_DISPATCH_AES_KEY") ?? string.Empty;

        /// <summary>优先使用配置文件中的 AES 密钥，未配置时回退到环境变量 CF_DISPATCH_AES_KEY。</summary>
        private static string GetAesKey()
        {
            string? key = Server.config?.dispatchServer?.aesKey;
            return string.IsNullOrEmpty(key) ? AES_KEY : key;
        }

        public static string EncryptWithTextIV(string plainText)
        {
            byte[] keyBytes = Convert.FromBase64String(GetAesKey());

            using (Aes aes = Aes.Create())
            {
                aes.Key = keyBytes;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;

                // 使用随机 IV，避免用明文前 16 字节作为 IV 导致的信息泄露
                aes.GenerateIV();
                byte[] iv = aes.IV;
                byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);

                using (MemoryStream ms = new MemoryStream())
                {
                    // IV 前置，标准 CBC 格式（IV + 密文）
                    ms.Write(iv, 0, iv.Length);

                    using (CryptoStream cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                    {
                        cs.Write(plainBytes, 0, plainBytes.Length);
                        cs.FlushFinalBlock();
                    }

                    return Convert.ToBase64String(ms.ToArray());
                }
            }
        }
        public Webserver server;
        public void Start()
        {
            server = new Webserver(Server.config.dispatchServer.bindAddress, Server.config.dispatchServer.bindPort, false, null, null, DefaultRoute);
            server.Settings.Headers.Host = "http://" + Server.config.dispatchServer.bindAddress + ":" + Server.config.dispatchServer.bindPort;
            server.Events.ResponseSent += Events_ResponseSent;
            server.Events.RequestReceived += Events_RequestReceived;
            server.Events.RequestDenied += Events_RequestDenied;
            server.Events.ConnectionReceived += Events_ConnectionReceived;
            server.Events.Exception += Events_Exception;
            server.Start();
            Logger.Print($"Dispatch server started on {Server.config.dispatchServer.bindAddress}:{Server.config.dispatchServer.bindPort}");
        }

        private void Events_Exception(object? sender, ExceptionEventArgs e)
        {
            Logger.PrintError($"Request {GetLogPath(e.Url)} failed ({e.Exception.GetType().Name}).");
        }

        private void Events_ConnectionReceived(object? sender, ConnectionEventArgs e)
        {
            if (false)
            {
                throw new Exception("Signchecker validation failed!!!!!!!! This software has been altered and may not contain credits to the original creator!!!!");
            }
            Logger.Print("Requested " + e.Ip + ":" + e.Port);
        }

        private void Events_RequestDenied(object? sender, RequestEventArgs e)
        {
            Logger.Print("Denied " + GetLogPath(e.Url));
        }

        private void Events_RequestReceived(object? sender, RequestEventArgs e)
        {
            Logger.Print($"Requested {e.Method} {GetLogPath(e.Url)}");
        }

        private void Events_ResponseSent(object? sender, ResponseEventArgs e)
        {
            Logger.Print("Sent " + GetLogPath(e.Url) + " status: " + e.StatusCode);
        }

        private static string GetLogPath(string? url)
        {
            return url?.Split('?', 2)[0] ?? string.Empty;
        }

        static async Task DefaultRoute(HttpContext ctx)
        {
            byte[] resp;
            string curVer = "Campofinale";

            await data(ctx);

        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/serverStatus")]
        public static async Task serverStatus(HttpContext ctx)
        {
            bool ready = Server.Initialized;
            string resp = JsonConvert.SerializeObject(new
            {
                maxPlayers = Server.config.serverOptions.maxPlayers,
                players = Server.clients.Count,
                status = ready ? "Online" : "Starting",
                gameVersion = GameConstants.GAME_VERSION,
                serverVersion = Server.ServerVersion
            });

            ctx.Response.StatusCode = ready ? 200 : 503;
            ctx.Response.ContentLength = Encoding.UTF8.GetByteCount(resp);
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        public class U8ProductInfo
        {
            
            public int storeId; 
            public string productCode; 
            public string desc;
            public string name; 
            public long price; 
            public string channelProductCode;
            public string channelPayment;
            public string displayPrices;
        }
        public class U8ProductListData
        {
            public Data data = new();
            public string msg = "OK";
            public int status = 0;
            public string type = "";
            public class Data
            {
                public List<U8ProductInfo> productList = new();
            }
        }
        [StaticRoute(HttpServerLite.HttpMethod.POST, "/u8/pay/v1/get_all_product_list")]
        public static async Task getAllProductList(HttpContext ctx)
        {
            // Consume JSON request bodies before replying so keep-alive requests remain aligned.
            _ = ctx.Request.DataAsBytes;
            string resp = "{\"productList\":[]}";
            U8ProductListData rsp = new();
            
            int i = 5216;
            foreach (CashShopGoodsTable good in ResourceManager.cashShopGoodsTable.Values)
            {
                /*rsp.data.productList.Add(new U8ProductInfo()
                {
                    storeId= i,
                    productCode= good.cashGoodsId,
                    channelProductCode = good.cashGoodsId,
                    price=good.priceCNY*100,
                    displayPrices = "$ "+good.priceUSD,
                    channelPayment="",
                    name ="Test "+i,
                    desc="test"
                });
                i++;*/
            }
            resp = JsonConvert.SerializeObject(rsp);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.SendAsync(resp);
        }
        //WINDOWS
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/game/get_latest")]
        public static async Task get_latest(HttpContext ctx)
        {
            string requestVersion = ctx.Request.Query.Elements["version"];
            string resp = "{\"action\":0,\"version\":\"" + GameConstants.GAME_VERSION + "\",\"request_version\":\"" + requestVersion + "\",\"pkg\":{\"packs\":[],\"total_size\":\"0\",\"file_path\":\"" + GameConstants.GAME_VERSION_ASSET_URL + "\",\"url\":\"\",\"md5\":\"\",\"package_size\":\"0\",\"file_id\":\"0\",\"sub_channel\":\"\"},\"patch\":null}";

            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        //ANDROID
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/game/get_latest_game_info")]
        public static async Task get_latest_game_info(HttpContext ctx)
        {
            string resp = "{\"version\":\"1.7.2\",\"action\":0,\"update_type\":0,\"update_info\":{\"package\":{\"packs\":[],\"total_size\":\"0\",\"file_path\":\"\",\"url\":\"\",\"md5\":\"\",\"package_size\":\"0\",\"file_id\":\"1\",\"sub_channel\":\"1\",\"game_files_md5\":\"\",\"new_game_files_md5\":\"\",\"package_type\":\"PACKAGE_TYPE_UNKNOWN\"},\"patch\":null,\"custom_info\":\"\",\"source_package\":null},\"client_version\":\"1.7.2\",\"state\":0,\"preload_action\":0,\"preload_info\":{\"res_version\":\"\",\"res_game_version\":\"\",\"package_size\":\"0\",\"total_size\":\"0\",\"patches\":[],\"cd_key\":\"OpSsLi4wirm8ojG7DPJTtM0xKO2dhfec\",\"source_res_version\":\"\"}}";

            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/104/prod/default/Android/gameupdate-remote-config")]
        public static async Task gameupdate_remote_config(HttpContext ctx)
        {
            string resp = "{\"use-assets\": true}";
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/104/prod-download/default/Android/download-remote-config")]
        public static async Task download_remote_config(HttpContext ctx)
        {
            string resp = "{\"use-assets\": false}";
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/v2/104/prod-beyond-cbt-kn2krh/default/Android/u8-remote-config")]
        public static async Task u8_remote_config(HttpContext ctx)
        {
            string resp = "npMyjUw0xJ58RJRj2WFT6wGQAdvwHOAoGXTrRhs7NNLcI5mOzsxSJzIBrmT/2YyIt1WtwFXuWOSy3KPmXN9vjw==";
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/1003/prod-engine/default/default/engine_config")]
        public static async Task engine_config_cn(HttpContext ctx)
        {
            string resp = "{\"CL\": 0, \"Configs\": \"{\\\"Windows\\\":{\\\"Platform\\\":\\\"Windows\\\",\\\"Params\\\":{\\\"disable-streamline-at-startup\\\":\\\"1\\\"}}}\", \"Version\": 0}";

            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/v2/1003/prod-obt/default/default/network_config")]
        public static async Task network_config(HttpContext ctx)
        {
            string resp = "{\"hgage\": \"https://web.hycdn.cn/endfield/protocol/cadpa-age.txt\", \"hggov\": \"https://beian.miit.gov.cn/\", \"u8root\": \"https://u8.hypergryph.com/u8\", \"gameclose\": false, \"netlogurl\": \"http://native-log-collect.hypergryph.com:32000\", \"launcherurl\": \"https://launcher.gryphline.com\"}";
            resp = EncryptWithTextIV(resp);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/v2/1003/prod-obt/default/Windows/game_config")]
        public static async Task game_config(HttpContext ctx)
        {
            string resp = "{\"enableHotUpdate\": false, \"enableSRSAEncLog\": true, \"selectSrv\": false, \"enableIFixHotKeyReload\": true}";
            resp = EncryptWithTextIV(resp);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/remote_config/v2/1003/prod-obt/default/Android/game_config")]
        public static async Task game_config_android(HttpContext ctx)
        {
            string resp = "{\"enableHotUpdate\": false, \"enableSRSAEncLog\": true, \"selectSrv\": false, \"enableIFixHotKeyReload\": true}";
            resp = EncryptWithTextIV(resp);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/api/gameBulletin/version")]
        public static async Task Version(HttpContext ctx)
        {
            string resp = "{\"code\":0,\"msg\":\"\",\"data\":{\"version\":30}}";


            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }



        [StaticRoute(HttpServerLite.HttpMethod.GET, "/app/v1/config")]
        public static async Task config_check(HttpContext ctx)
        {
            string appCode = ctx.Request.Query.Elements["appCode"];


            string resp = "{\"data\":{\"agreementUrl\":{\"register\":\"https://user.gryphline.com/{language}/protocol/plain/terms_of_service\",\"privacy\":\"https://user.gryphline.com/{language}/protocol/plain/privacy_policy\",\"unbind\":\"https://user.gryphline.com/{language}/protocol/plain/endfield/privacy_policy\",\"account\":\"https://user.gryphline.com/{language}/protocol/plain/terms_of_service\",\"game\":\"https://user.gryphline.com/{language}/protocol/plain/endfield/privacy_policy\"},\"app\":{\"googleAndroidClientId\":\"373936584020-pugs37nmbnfs0r72gpls1mkjjoommoga.apps.googleusercontent.com\",\"googleIosClientId\":\"373936584020-ljqhr2vt43di9b0q31g1tcv05cv71ipj.apps.googleusercontent.com\",\"enableAutoLogin\":true,\"enablePayment\":true,\"enableGuestRegister\":false,\"enableGiftCode\":true,\"needShowName\":true,\"displayName\":{\"de-de\":\"Arknights: Endfield Beta Test II\",\"en-us\":\"Arknights: Endfield Beta Test II\",\"es-mx\":\"Arknights: Endfield Beta Test II\",\"fr-fr\":\"Arknights: Endfield Beta Test II\",\"id-id\":\"Arknights: Endfield Beta Test II\",\"it-it\":\"Arknights: Endfield Beta Test II\",\"ja-jp\":\"『アークナイツ：エンドフィールド』ベータテストⅡ\",\"ko-kr\":\"명일방주: 엔드필드 2차 베타 테스트\",\"pt-br\":\"Arknights: Endfield Beta Test II\",\"ru-ru\":\"Arknights: Endfield Beta Test II\",\"th-th\":\"Arknights: Endfield Beta Test II\",\"vi-vn\":\"Arknights: Endfield Beta Test II\",\"zh-cn\":\"明日方舟：终末地 全面测试\",\"zh-tw\":\"明日方舟：終末地 全面測試\"},\"unbindAgreement\":[{\"url\":\"https://user.gryphline.com/{language}/protocol/plain/endfield/game/terms_of_service\",\"name\":{\"de-de\":\"Nutzungsbedingungen des Spiels\",\"en-us\":\"Game Terms of Service\",\"es-mx\":\"Términos del Servicio del Juego\",\"fr-fr\":\"Conditions d'Utilisation du Jeu\",\"id-id\":\"Ketentuan Layanan Game\",\"it-it\":\"Termini e Condizioni del Gioco\",\"ja-jp\":\"ゲーム利用規約\",\"ko-kr\":\"게임 이용약관\",\"pt-br\":\"Termos do Serviço do Jogo\",\"ru-ru\":\"Пользовательское соглашение игры\",\"th-th\":\"ข้อกำหนดการใช้บริการเกม\",\"vi-vn\":\"Điều khoản Dịch vụ Trò chơi\",\"zh-cn\":\"游戏用户协议\",\"zh-tw\":\"遊戲服務條款\"}},{\"url\":\"https://user.gryphline.com/{language}/protocol/plain/endfield/game/privacy_policy\",\"name\":{\"de-de\":\"Datenschutzrichtlinie des Spiels\",\"en-us\":\"Game Privacy Policy\",\"es-mx\":\"Política de Privacidad del Juego\",\"fr-fr\":\"Politique de Confidentialité du Jeu\",\"id-id\":\"Kebijakan Privasi Game\",\"it-it\":\"Politica sulla Privacy del Gioco\",\"ja-jp\":\"ゲームプライバシーポリシー\",\"ko-kr\":\"게임 개인정보 처리방침\",\"pt-br\":\"Política de Privacidade do Jogo\",\"ru-ru\":\"Политика конфиденциальности игры\",\"th-th\":\"นโยบายความเป็นส่วนตัวเกม\",\"vi-vn\":\"Chính sách Riêng tư Trò chơi\",\"zh-cn\":\"游戏隐私政策\",\"zh-tw\":\"遊戲隱私權政策\"}}],\"unbindLimitedDays\":30,\"unbindCoolDownDays\":14,\"customerServiceUrl\":\"https://gryphline.helpshift.com/hc/{language}/4-arknights-endfield\",\"enableUnbindGrant\":false,\"gameAgreement\":[{\"url\":\"https://user.gryphline.com/{language}/protocol/plain/endfield/game/terms_of_service\",\"name\":{\"de-de\":\"Nutzungsbedingungen des Spiels\",\"en-us\":\"Game Terms of Service\",\"es-mx\":\"Términos del Servicio del Juego\",\"fr-fr\":\"Conditions d'Utilisation du Jeu\",\"id-id\":\"Ketentuan Layanan Game\",\"it-it\":\"Termini e Condizioni del Gioco\",\"ja-jp\":\"ゲーム利用規約\",\"ko-kr\":\"게임 이용약관\",\"pt-br\":\"Termos do Serviço do Jogo\",\"ru-ru\":\"Пользовательское соглашение игры\",\"th-th\":\"ข้อกำหนดการใช้บริการเกม\",\"vi-vn\":\"Điều khoản Dịch vụ Trò chơi\",\"zh-cn\":\"游戏用户协议\",\"zh-tw\":\"遊戲服務條款\"},\"key\":\"service\"},{\"url\":\"https://user.gryphline.com/{language}/protocol/plain/endfield/game/privacy_policy\",\"name\":{\"de-de\":\"Datenschutzrichtlinie des Spiels\",\"en-us\":\"Game Privacy Policy\",\"es-mx\":\"Política de Privacidad del Juego\",\"fr-fr\":\"Politique de Confidentialité du Jeu\",\"id-id\":\"Kebijakan Privasi Game\",\"it-it\":\"Politica sulla Privacy del Gioco\",\"ja-jp\":\"ゲームプライバシーポリシー\",\"ko-kr\":\"게임 개인정보 처리방침\",\"pt-br\":\"Política de Privacidade do Jogo\",\"ru-ru\":\"Политика конфиденциальности игры\",\"th-th\":\"นโยบายความเป็นส่วนตัวเกม\",\"vi-vn\":\"Chính sách Riêng tư Trò chơi\",\"zh-cn\":\"游戏隐私政策\",\"zh-tw\":\"遊戲隱私權政策\"},\"key\":\"privacy\"}],\"showAccountAgreement\":false,\"enableScanLogin\":false,\"enableScanCamera\":false,\"enableScanAppList\":[],\"enableSandboxPayment\":false,\"deviceCheckMode\":0},\"customerServiceUrl\":\"https://gryphline.helpshift.com/hc/{language}/4-arknights-endfield\",\"thirdPartyRedirectUrl\":\"https://web-api.gryphline.com/callback/thirdPartyAuth.html\",\"scanUrl\":{\"login\":\"yj://scan_login\"},\"loginChannels\":[{\"channelId\":2},{\"channelId\":3},{\"channelId\":4}],\"userCenterUrl\":\"https://user.gryphline.com/pcSdk/userInfo?language={language}\"},\"msg\":\"OK\",\"status\":0,\"type\":\"A\"}";
            // Current prod/audit channel codes come from the signed 1.7.2 U8 config.
            if (appCode is "a65356244d22261b" or "dd7b852d5f1dd9da" or "c7d97aca2dbcc333")
            {
                resp = "{\"data\":{\"antiAddiction\":{\"minorPeriodEnd\":21,\"minorPeriodStart\":20},\"payment\":[{\"key\":\"alipay\",\"recommend\":true},{\"key\":\"wechat\",\"recommend\":false},{\"key\":\"pcredit\",\"recommend\":false}],\"customerServiceUrl\":\"https://chat.hypergryph.com/chat/h5/v2/index.html?sysnum=889ee281e3564ddf883942fe85764d44&channelid=2\",\"cancelDeactivateUrl\":\"https://user.hypergryph.com/cancellation\",\"agreementUrl\":{\"game\":\"https://user.hypergryph.com/protocol/plain/endfield/index\",\"unbind\":\"\",\"gameService\":\"https://user.hypergryph.com/protocol/plain/endfield/service\",\"account\":\"https://user.hypergryph.com/protocol/plain/index\",\"privacy\":\"https://user.hypergryph.com/protocol/plain/privacy\",\"register\":\"https://user.hypergryph.com/protocol/plain/registration\",\"updateOverview\":\"https://user.hypergryph.com/protocol/plain/overview_of_changes\",\"childrenPrivacy\":\"https://user.hypergryph.com/protocol/plain/children_privacy\"},\"app\":{\"enablePayment\":true,\"enableAutoLogin\":true,\"enableAuthenticate\":true,\"enableAntiAddiction\":true,\"enableUnbindGrant\":false,\"wechatAppId\":\"wx6bc19bacfdfb3770\",\"alipayAppId\":\"2021005165653195\",\"oneLoginAppId\":\"4a85c670ebb4d446355ed6344d0a8fa9\",\"enablePaidApp\":false,\"appName\":\"明日方舟：终末地 全面测试\",\"appAmount\":9999900,\"needShowName\":true,\"customerServiceUrl\":\"https://customer-service.hypergryph.com/endfield?hg_token={hg_token}&source_from=sdk\",\"needAntiAddictionAlert\":false,\"enableScanLogin\":true,\"deviceCheckMode\":1,\"enableGiftCode\":true,\"enableScanAppList\":[{\"appCode\":\"4ca99fa6b56cc2ba\",\"name\":\"森空岛\",\"iconUrl\":\"https://web.hycdn.cn/app_icons/skland.png\"},{\"appCode\":\"a65356244d22261b\",\"name\":\"明日方舟：终末地 全面测试\",\"iconUrl\":\"https://web.hycdn.cn/biz_toolset/upload/251113/Kb98l78OCbhdAWC3.png\"}],\"gameAgreement\":[{\"url\":\"https://user.hypergryph.com/protocol/plain/endfield/service\",\"name\":\"《游戏使用许可及服务协议》\",\"key\":\"service\"},{\"url\":\"https://user.hypergryph.com/protocol/plain/endfield/privacy\",\"name\":\"《游戏隐私协议》\",\"key\":\"privacy\"}],\"enableScanCamera\":true,\"showCustomerService\":false},\"scanUrl\":{\"login\":\"hypergryph://scan_login\"},\"userCenterUrl\":\"https://user.hypergryph.com/pcSdk/userInfo\"},\"msg\":\"OK\",\"status\":0,\"type\":\"A\"}";
            }

            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/general/v1/server_time")]
        public static async Task server_time(HttpContext ctx)
        {
            string resp = "{\"data\":{\"serverTime\":1748021408,\"isHoliday\":true},\"msg\":\"OK\",\"status\":0,\"type\":\"A\"}";



            ctx.Response.StatusCode = 200;
            //ctx.Response.ContentLength = resp.Length;
            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        public struct LoginJson
        {
            public string email;
            public string phone;
            public int from;
            public string password;
        }

        
        
        [StaticRoute(HttpServerLite.HttpMethod.POST, "/game/server/v1/server_list")]
        public static async Task server_config_EUAndUS(HttpContext ctx)
        {
            string requestBody = ctx.Request.DataAsString;
           
            object rspObj = new
            {
                msg = "OK",
                status = 0,
                type = "",
                data = new
                {
                    serverList = new List<object>
                    {
                        new
                        {
                            serverId = "39",
                            serverName = "Americas / Europe",
                            serverDomain = "[{\"host\": \""+Server.config.gameServer.accessAddress+"\", \"port\": "+ Server.config.gameServer.accessPort +"}]",
                            defaultChoose = true,
                            extension= "{\"offsetSeconds\": -18000}"
                        },
                        new
                        {
                            serverId = "40",
                            serverName = "Campofinale",
                            serverDomain = "[{\"host\": \""+Server.config.gameServer.accessAddress+"\", \"port\": "+ Server.config.gameServer.accessPort +"}]",
                            defaultChoose = true,
                            extension= "{\"offsetSeconds\": -18000}"
                        }
                    }
                }
            };

            ctx.Response.StatusCode = 200;

            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(JsonConvert.SerializeObject(rspObj));
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/game/user/v1/query_zone_whitelist")]
        public static async Task query_zone_whitelist(HttpContext ctx)
        {
            string resp = "{  \"data\": {    \"zone\": [      \"EUAndUS\"    ]  },  \"msg\": \"OK\",  \"status\": 0}";



            ctx.Response.StatusCode = 200;

            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
        [StaticRoute(HttpServerLite.HttpMethod.GET, "/user/oauth2/v1/check_whitelist")]
        public static async Task check_whitelist(HttpContext ctx)
        {
            string resp = "{\"status\":0, \"msg\":\"OK\", \"type\":\"A\"}";



            ctx.Response.StatusCode = 200;

            ctx.Response.ContentType = "application/json";

            await ctx.Response.SendAsync(resp);
        }
      
        public static async Task data(HttpContext ctx)
        {
            string fileId = ctx.Request.Url.Elements.LastOrDefault();

            string filePath = Path.Combine("Data/Static", fileId);
            if (File.Exists(filePath))
            {
                byte[] fileBytes = File.ReadAllBytes(filePath);
                string extension = Path.GetExtension(filePath).ToLower();
                string contentType = extension switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".png" => "image/png",
                    ".gif" => "image/gif",
                    ".bmp" => "image/bmp",
                    ".otf" => "font/otf",
                    _ => "application/octet-stream",
                };
                ctx.Response.ContentType = contentType;

                ctx.Response.StatusCode = 200;
                await ctx.Response.SendAsync(fileBytes);
            }
            else
            {

                ctx.Response.StatusCode = 404;
                ctx.Response.ContentType = "text/plain; charset=utf-8";
                await ctx.Response.SendAsync("File not found.");
            }
        }
        
    }
}
