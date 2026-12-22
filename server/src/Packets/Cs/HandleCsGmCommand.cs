using Campofinale.Commands;
using Campofinale.Network;
using Campofinale.Protocol;
using StardustUtils;

namespace Campofinale.Packets.Cs
{
    public static class HandleCsGmCommand
    {
        [Server.Handler(CsMsgId.CsGmCommand)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsGmCommand req = packet.DecodeBody<CsGmCommand>();
            string result = Execute(session, req.Command);

            // GM 请求是 RPC 语义，客户端按 UpSeqid 等待响应，必须带回 seq
            session.Send(ScMsgId.ScGmCommand, new ScGmCommand { Result = result }, packet.csHead.UpSeqid);
        }

        /// <summary>解析并执行一条指令文本，返回可直接回给客户端的结果文本。</summary>
        private static string Execute(Player session, string raw)
        {
            if (Server.config?.gmCommand?.enabled != true || !CommandManager.HasInGameAccess(session))
                return "GM commands are disabled for this connection";

            // 允许 "/give item all" 与 "give item all" 两种写法；简单按空格切分，
            // 与网页控制台的指令格式保持一致（不含引号语义）。
            string[] parts = raw.Trim()
                .TrimStart('/')
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return "Empty command";

            string command = parts[0].ToLowerInvariant();
            string[] args = parts[1..];
            if (command == "clearinv" && (args.Length != 1 || args[0] != "confirm"))
                return "Use: /clearinv confirm";

            if (CommandManager.TryRunInGame(session, command, args, out string result))
                Logger.Print($"[GmCommand] UID {session.accountId} ran /{command}");
            return result;
        }
    }
}
