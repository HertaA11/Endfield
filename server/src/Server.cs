using Campofinale.Commands;
using Campofinale.Database;
using Campofinale.Game;
using Campofinale.Http;
using Campofinale.Protocol;
using Campofinale.Resource;
using StardustUtils;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;

namespace Campofinale
{
    public static class DateTimeExtensions
    {
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long ToUnixTimestampMilliseconds(this DateTime dateTime)
        {
            return (long)(dateTime - UnixEpoch).TotalMilliseconds;
        }
        public static DateTime GetNextDailyReset(this DateTime dateTime)
        {
            DateTime now = DateTime.UtcNow;
            DateTime todayReset = new DateTime(now.Year, now.Month, now.Day, 6, 0, 0, DateTimeKind.Utc);

            // Se siamo già passati oltre le 6:00 AM di oggi, ritorna le 6:00 AM di domani
            if (now >= todayReset)
                return todayReset.AddDays(1);
            else
                return todayReset;
        }
    }
    public class Server
    {

        public class HandlerAttribute : Attribute
        {
            public CsMsgId CmdId { get; set; }
            public HandlerAttribute(CsMsgId cmdID)
            {
                this.CmdId = cmdID;
            }
            public delegate void HandlerDelegate(Player client, int cmdId, Network.Packet packet);
        }
        public class CommandAttribute : Attribute
        {
            public string command;
            public string desc;
            public bool requiredTarget;
            public CommandAttribute(string cmdName, string desc = "No description", bool requireTarget = false)
            {
                this.command = cmdName;
                this.desc = desc;
                this.requiredTarget = requireTarget;
            }
            public delegate void HandlerDelegate(Player sender, string command, string[] args, Player target);
        }
        public static ConcurrentDictionary<long, Player> clients = new ConcurrentDictionary<long, Player>();
        private static long _nextConnectionId = 0;
        public static string ServerVersion = "1.3.0-dev";
        public static volatile bool Initialized = false;
        public static bool showLogs = true;
        public static bool showWarningLogs = true;
        public static bool showBodyLogs = false;
        public static Dispatch? dispatch;
        public static ConfigFile? config;
        public static List<CsMsgId> csMessageToHide = new() { CsMsgId.CsMoveObjectMove, CsMsgId.CsBattleOp, CsMsgId.CsPing };
        public static List<ScMsgId> scMessageToHide = new() { ScMsgId.ScMoveObjectMove, ScMsgId.ScPing, ScMsgId.ScObjectEnterView, ScMsgId.ScFactoryHsSync };

        /// <summary>
        /// 为每个连接分配一个不可变的递增 ID（线程安全），用作 clients 字典的键。
        /// </summary>
        public static long NextConnectionId() => Interlocked.Increment(ref _nextConnectionId);

        /// <summary>
        /// 按 roleId 查找在线玩家（线程安全）。玩家数量受 maxPlayers 限制，线性扫描成本可忽略。
        /// </summary>
        public static Player? GetClientByRoleId(ulong roleId)
        {
            foreach (var kvp in clients)
            {
                if (kvp.Value.roleId == roleId)
                    return kvp.Value;
            }
            return null;
        }

        /// <summary>
        /// 按 accountId 查找在线玩家（线程安全）。
        /// </summary>
        public static Player? GetClientByAccountId(string accountId)
        {
            foreach (var kvp in clients)
            {
                if (kvp.Value.accountId == accountId)
                    return kvp.Value;
            }
            return null;
        }

        public void Start(ConfigFile config)
        {
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                Type[] types = assembly.GetTypes();

                foreach (var type in types)
                {
                    NotifyManager.AddReqGroupHandler(type);
                    CommandManager.AddReqGroupHandler(type);
                }

                NotifyManager.Init();
                CommandManager.Init();
            }

            try { Logger.Initialize(); } catch (Exception logInitEx) { Console.WriteLine("[patch] Logger.Initialize skipped: " + logInitEx.Message); }
            Server.config = config;
            showLogs = config.logOptions.packets;
            showWarningLogs = config.logOptions.packetWarnings;
            showBodyLogs = config.logOptions.packetBodies;
            Logger.Print($"Starting server version {ServerVersion} with supported client version {GameConstants.GAME_VERSION} for Windows");
            Logger.Print($"Logs are {(showLogs ? "enabled" : "disabled")}");
            Logger.Print($"Warning logs are {(showWarningLogs ? "enabled" : "disabled")}");
            Logger.Print($"Packet body logs are {(showBodyLogs ? "enabled" : "disabled")}");
            if (false)
            {
                throw new Exception("Signchecker validation failed!!!!!!!! This software has been altered and may not contain credits to the original creator!!!!");
            }
            StartDBService();
            DatabaseManager.Init();
            ResourceManager.Init(config);
            new Thread(new ThreadStart(DispatchServer)).Start();
            Campofinale.Http.HotUpdateFiles.Start(config);

            IPAddress ipAddress = IPAddress.Parse(Server.config.gameServer.bindAddress);
            int port = Server.config.gameServer.bindPort;
            Socket serverSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            new Thread(new ThreadStart(CmdListener)).Start();
            new Thread(new ThreadStart(Update)).Start();
            try
            {
                serverSocket.Bind(new IPEndPoint(ipAddress, port));
                serverSocket.Listen(512);
                Logger.Print($"Server listening on {ipAddress}:{port}");
                Initialized = true;
                while (true)
                {
                    Socket? clientSocket = null;
                    Player? client = null;
                    try
                    {
                        clientSocket = serverSocket.Accept();
                        Logger.Print($"Connected new client: {clients.Count + 1} from {clientSocket.RemoteEndPoint} to {clientSocket.LocalEndPoint} at {DateTimeOffset.UtcNow:O}");
                        client = new Player(clientSocket);
                        clients.TryAdd(client.connectionId, client);
                        client.receivorThread.Start();
                    }
                    catch (SocketException ex) when (clientSocket == null &&
                        ex.SocketErrorCode is SocketError.Interrupted or SocketError.NotSocket or SocketError.OperationAborted)
                    {
                        Logger.PrintWarn($"Game listener stopped accepting connections: {ex.Message}");
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (client != null) clients.TryRemove(client.connectionId, out _);
                        clientSocket?.Dispose();
                        Logger.PrintError($"Accept/connection setup failed: {ex.Message}");
                        Thread.Sleep(100);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.PrintError($" {ex.Message}");
            }
            finally
            {
                Commands.FriendChatInput.Stop();
                Initialized = false;
                serverSocket.Close();
                Logger.Print("Server stopped.");
            }

        }
        public void Update()
        {
            while (true)
            {
                try
                {
                    foreach (var kvp in clients)
                    {
                        try { kvp.Value.Update(); }
                        catch (Exception error)
                        {
                            Logger.PrintError($"Player update failed (roleId={kvp.Value.roleId}): {error.Message}");
                        }
                    }
                    Thread.Sleep(250);
                    if (false)
                    {
                        throw new Exception("Signchecker validation failed!!!!!!!! This software has been altered and may not contain credits to the original creator!!!!");
                    }
                }
                catch (Exception ex)
                {
                    Logger.PrintError($"Server.Update error: {ex.Message}");
                }
            }
        }
        public void CmdListener()
        {
            while (true)
            {
                try
                {
                    string? cmd = Console.ReadLine();
                    if (cmd == null) return; // Detached/background servers have no console input.
                    string[] split = cmd.Split(" ");
                    string[] args = cmd.Split(" ").Skip(1).ToArray();
                    string command = split[0].ToLower();
                    CommandManager.Notify(null, command, args, GetClientByAccountId(CommandManager.targetId));
                }
                catch (Exception ex)
                {
                    Logger.PrintError(ex.Message);
                }

            }

        }
        public void DispatchServer()
        {
            dispatch = new Dispatch();
            dispatch.Start();
        }

        public static string ColoredText(string text, string color)
        {
            return text.Pastel(color);
        }
        public static void Shutdown()
        {
            foreach (var kvp in clients)
            {
                var player = kvp.Value;
                // 统一由 Disconnect 完成落盘（Save + 写队列排空），此处不再重复 Save
                player.Kick(CODE.ErrServerClosed);
            }
        }
        private static void StartDBService()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                try
                {
                    string mongodbService = "MongoDB";
                    using (ServiceController service = new ServiceController(mongodbService))
                    {
                        if (service.Status != ServiceControllerStatus.Running)
                        {
                            Logger.Print($"Starting {mongodbService} service...");
                            service.Start();
                            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                            Logger.Print($"Started {mongodbService} service");
                        }
                    }
                }
                catch (Exception e)
                {
                    Logger.PrintError($"Failed to Start MongoDB service: {e}");
                }
        }
    }
}
