using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    
    public class HandleCsCharBagSetCurrTeamIndex
    {
        [Server.Handler(CsMsgId.CsCharBagSetCurrTeamIndex)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsCharBagSetCurrTeamIndex req = packet.DecodeBody<CsCharBagSetCurrTeamIndex>();
            if (!session.IsValidTeamIndex(req.TeamIndex)
                || !session.IsValidTeamMembers(session.teams[req.TeamIndex].members, req.LeaderId))
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCommonParamInvalid
                }, packet.csHead.UpSeqid);
                return;
            }
            session.teamIndex = req.TeamIndex;
            session.teams[session.teamIndex].leader = req.LeaderId;
            session.Save();
            
            session.Send(new PacketScCharBagSetCurrTeamIndex(session), packet.csHead.UpSeqid);
            session.Send(new PacketScSelfSceneInfo(session,SelfInfoReasonType.SlrChangeTeam));
        }
    }
}
