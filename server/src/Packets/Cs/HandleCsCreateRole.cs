using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public class HandleCsCreateRole
    {
        
        [Server.Handler(CsMsgId.CsCreateRole)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsCreateRole req = packet.DecodeBody<CsCreateRole>();
            string roleName = req.RoleName.Trim();
            if (roleName.Length == 0 || roleName.Length > 32 || roleName.Any(char.IsControl)
                || req.Gender is not (Gender.GenMale or Gender.GenFemale))
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCommonParamInvalid
                }, packet.csHead.UpSeqid);
                return;
            }
            if (session.roleCreationCompleted)
            {
                if (session.nickname != roleName || session.gender != req.Gender)
                {
                    session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                    {
                        ErrorCode = (int)CODE.ErrCommonParamInvalid
                    }, packet.csHead.UpSeqid);
                    return;
                }
                session.Send(new PacketScSyncBaseData(session), packet.csHead.UpSeqid);
                session.Send(ScMsgId.ScCreateRole, new ScCreateRole(), packet.csHead.UpSeqid);
                HandleCsSceneSetLevelScriptActive.SendOpeningWallEventIfReady(session);
                return;
            }
            if (session.chars.Count < 2)
            {
                string selectedId = req.Gender == Gender.GenMale ? "chr_0002_endminm" : "chr_0003_endminf";
                string otherId = req.Gender == Gender.GenMale ? "chr_0003_endminf" : "chr_0002_endminm";
                var selected = session.AddCharacter(selectedId, true);
                session.RemoveCharacter(otherId);
                session.teamIndex = 0;
                session.teams[0].leader = selected.guid;
                session.teams[0].members = new() { selected.guid };
                session.Send(ScMsgId.ScCharBagSetTeam, new ScCharBagSetTeam
                {
                    CharTeam = { session.teams[0].members },
                    LeaderId = selected.guid,
                    ScopeName = 1,
                    TeamIndex = 0,
                    TeamType = CharBagTeamType.Main
                }, packet.csHead.UpSeqid);
            }
            session.nickname = roleName;
            session.gender = req.Gender;
            session.roleCreationCompleted = true;
            session.Save(waitForPlayerData: true);
            // The create response has no profile fields. Refresh cached player
            // information before its completion callback resumes the opening script.
            session.Send(new PacketScSyncBaseData(session), packet.csHead.UpSeqid);
            session.Send(ScMsgId.ScCreateRole, new ScCreateRole(), packet.csHead.UpSeqid);
            HandleCsSceneSetLevelScriptActive.SendOpeningWallEventIfReady(session);
        }
       
    }
}
