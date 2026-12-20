using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public class HandleCsUpdateQuestObjective
    {
        
        [Server.Handler(CsMsgId.CsUpdateQuestObjective)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsUpdateQuestObjective req = packet.DecodeBody<CsUpdateQuestObjective>();
            if (!session.missionSystem.UpdateObjectives(req, packet.csHead.UpSeqid))
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCommonParamInvalid
                }, packet.csHead.UpSeqid);
            }
        }
       
    }
}
