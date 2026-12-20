using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public class HandleCsCharBagSetTeamLeader
    {

        [Server.Handler(CsMsgId.CsCharBagSetTeamLeader)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsCharBagSetTeamLeader req = packet.DecodeBody<CsCharBagSetTeamLeader>();
            if (req.TeamType != CharBagTeamType.Main || !session.IsValidTeamIndex(req.TeamIndex)
                || !session.IsValidTeamMembers(session.teams[req.TeamIndex].members, req.Leaderid))
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCommonParamInvalid
                }, packet.csHead.UpSeqid);
                return;
            }

            session.teams[req.TeamIndex].leader=req.Leaderid;
            session.Save();
            ScCharBagSetTeamLeader rsp = new()
            {
                Leaderid = req.Leaderid,
                TeamIndex = req.TeamIndex,
                ScopeName = 1,
                TeamType = req.TeamType,
            };
            session.Send(ScMsgId.ScCharBagSetTeamLeader, rsp, packet.csHead.UpSeqid);
            
        }
       
    }
}
