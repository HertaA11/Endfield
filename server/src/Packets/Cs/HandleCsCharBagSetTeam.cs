using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public class HandleCsCharBagSetTeam
    {

        [Server.Handler(CsMsgId.CsCharBagSetTeam)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsCharBagSetTeam req = packet.DecodeBody<CsCharBagSetTeam>();
            if (!session.IsValidTeamIndex(req.TeamIndex)
                || !session.IsValidTeamMembers(req.CharTeam, req.LeaderId, req.TeamIndex != session.teamIndex))
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCommonParamInvalid
                }, packet.csHead.UpSeqid);
                return;
            }

            session.teams[req.TeamIndex].leader=req.LeaderId;
            session.teams[req.TeamIndex].members= req.CharTeam.ToList();
            session.Save();
            session.Send(new PacketScSelfSceneInfo(session, Resource.SelfInfoReasonType.SlrChangeTeam));
            session.Send(new PacketScCharBagSetTeam(session,session.teams[req.TeamIndex], req.TeamIndex),packet.csHead.UpSeqid);
            
        }
       
    }
}
