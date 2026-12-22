using Campofinale.Game.Char;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public class HandleCsCharSkillLevelUp
    {
        [Server.Handler(CsMsgId.CsCharSkillLevelUp)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsCharSkillLevelUp req = packet.DecodeBody<CsCharSkillLevelUp>();
            Character? character = session.GetCharacter(req.CharObjId);
            if (character == null)
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCharNotFound
                }, packet.csHead.UpSeqid);
                return;
            }

            var (levelInfo, changed) = character.RaiseSkillLevel(req.SkillId);
            if (levelInfo == null)
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCharSkillUpLevelNotGeneric
                }, packet.csHead.UpSeqid);
                return;
            }

            if (changed)
                session.QueueSaveCharacter(character);
            session.Send(new PacketCharSkillLevelUp(character, levelInfo), packet.csHead.UpSeqid);
        }
    }
}
