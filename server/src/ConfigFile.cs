namespace Campofinale
{
    public class ConfigFile
    {
        public MongoDatabaseSettings mongoDatabase = new();
        public DispatchServerSettings dispatchServer = new();
        public GameserverSettings gameServer = new();
        public ServerOptions serverOptions = new();
        public LogSettings logOptions = new();
        public ResourcePathsSettings resourcePaths = new();
        public EntityVisibilitySettings entityVisibility = new();
        public RobotFriendSettings robotFriend = new();
        public GmCommandSettings gmCommand = new();
        public HotUpdateSettings hotUpdate = new();
    }
    public class HotUpdateSettings
    {
        public bool enabled = true;
        public int bindPort = 10002;
        public string directory = "../hotupdate";
        public string version = "12641590-7";
        public string mainSuffix = "uGNh7Oqquj3mkB56";
        public string initialSuffix = "0CgSA7b2yGavluh7";
    }
    public class ServerOptions
    {
        public int defaultSceneNumId = 87;
        public int maxPlayers = 20;
        /// <summary>
        /// Experimental, Mission System is still a work in progress.
        /// </summary>
        public bool missionsEnabled = false;

        //public bool giveAllItems = false;

        public bool disableLevelscripts = true;
        /// <summary>
        /// Current client RSA PKCS1 handshake and continuous ChaCha20 transport.
        /// </summary>
        public bool useEncryption = true;
        /// <summary>Use the client's built-in UID login with a local patch and a valid local grant.</summary>
        public bool clientMockLogin = false;
        /// <summary>Numeric UID for loopback plaintext mock login; "*" allows separate numeric test identities. Empty disables it.</summary>
        public string localMockLoginUid = "";
        /// <summary>Activities excluded from synchronization when their UI resources are unavailable in the installed client.</summary>
        public List<string> disabledActivityIds = new();
        /// <summary>Dedicated local account UIDs that use a fresh story progression instead of free testing.</summary>
        public List<string> storyModeUids = new();
        /// <summary>Exact account UIDs permitted to run enabled in-game commands over loopback.</summary>
        public List<string> inGameCommandUids = new();
        public ServerOptions()
        {
        }

    }
    public class RobotFriendSettings
    {
        public bool chatCommandsEnabled = false;
        public bool echoUnknownMessages = true;
        /// <summary>Maps a client preset-text NumId to a server command.</summary>
        public Dictionary<string, RobotFriendCommandEntry> presetTextCommands = new();
    }
    public class RobotFriendCommandEntry
    {
        public string command = "";
        public string[] args = Array.Empty<string>();
        /// <summary>Reply preset-text NumId. Zero reuses the incoming NumId.</summary>
        public int replyNumId = 0;
    }
    public class GmCommandSettings
    {
        public bool enabled = false;
    }
    public class LogSettings
    {
        public bool packets = true;
        public bool packetWarnings = true;
        public bool packetBodies = false;
        public bool debugPrint = false;
        public List<string> packetBodyMessages = new(); // List of message names to output body for

        public LogSettings()
        {
        }
    }
    public class GameserverSettings
    {
        public string bindAddress = "127.0.0.1";
        public int bindPort = 30000;
        public string accessAddress = "127.0.0.1";
        public int accessPort = 30000;
        public bool useExternalAuthSdk = false;
        public string externalAuthSdkUrl = "";
        public GameserverSettings()
        {
        }
    }
    public class DispatchServerSettings
    {
        public string bindAddress = "127.0.0.1";
        public int bindPort = 5000;
        public string accessAddress = "127.0.0.1";
        public int accessPort = 5000;
        public string emailFormat = "@campofinale.ps";
        /// <summary>远端配置响应的 AES-CBC 密钥（Base64）。留空则使用代码内置默认值。</summary>
        public string aesKey = "";
        public DispatchServerSettings()
        {

        }
    }
    public class MongoDatabaseSettings
    {
        public string uri = "mongodb://localhost:27017";
        public string collection = "Campofinale";
        public MongoDatabaseSettings()
        {
        }
    }
    public class ResourcePathsSettings
    {
        public string baseDirectory = "./";
        public string tableCfgPath = "TableCfg";
        public string jsonPath = "Json";
        public string dynamicAssetsPath = "DynamicAssets";
        public ResourcePathsSettings()
        {
        }
    }
}
