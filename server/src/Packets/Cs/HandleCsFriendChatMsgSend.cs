using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs;

public static class HandleCsFriendChatMsgSend
{
    [Server.Handler(CsMsgId.CsFriendChatMsgSend)]
    public static void Handle(Player session, CsMsgId command, Packet packet)
    {
        session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
        {
            ErrorCode = (int)CODE.ErrCommonMsgClosed,
            Details = "{\"message\":\"Chat is not implemented on this local server\"}"
        }, packet.csHead.UpSeqid);
    }
}
