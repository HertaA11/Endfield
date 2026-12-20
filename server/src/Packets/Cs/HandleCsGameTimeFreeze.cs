using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Cs;

public static class HandleCsGameTimeFreeze
{
    [Server.Handler(CsMsgId.CsGameTimeFreezeStartReq)]
    public static void Start(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsGameTimeFreezeStartReq>();
        session.gameTimeFreezeReasons.Add(request.Reason);
        session.Send(ScMsgId.ScGameTimeFreezeStartRsp, new ScGameTimeFreezeStartRsp
        {
            Reason = request.Reason,
            InTimeFreeze = true
        }, packet.csHead.UpSeqid);
    }

    [Server.Handler(CsMsgId.CsGameTimeFreezeEndReq)]
    public static void End(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsGameTimeFreezeEndReq>();
        session.gameTimeFreezeReasons.Remove(request.Reason);
        session.Send(ScMsgId.ScGameTimeFreezeEndRsp, new ScGameTimeFreezeEndRsp
        {
            Reason = request.Reason,
            InTimeFreeze = session.gameTimeFreezeReasons.Count > 0
        }, packet.csHead.UpSeqid);
    }
}
