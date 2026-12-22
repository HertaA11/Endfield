using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Cs;

public static class HandleCsFriendChatMsgSend
{
    [Server.Handler(CsMsgId.CsFriendChatMsgSend)]
    public static void Handle(Player session, CsMsgId command, Packet packet)
    {
        HandleCsFriendRobot.ChatMsgSend(session, packet);
    }
}
