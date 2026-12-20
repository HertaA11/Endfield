using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Cs;

public static class HandleCsBitsetRemoveAll
{
    [Server.Handler(CsMsgId.CsBitsetRemoveAll)]
    public static void Handle(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsBitsetRemoveAll>();
        if (session.bitsetManager.bitsets.TryGetValue(request.Type, out var values))
        {
            values.Clear();
        }
        session.Send(ScMsgId.ScBitsetRemoveAll, new ScBitsetRemoveAll { Type = request.Type }, packet.csHead.UpSeqid);
    }
}
