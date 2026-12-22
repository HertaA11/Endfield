using Campofinale.Game.Char;
using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Sc
{
    public class PacketCharSkillLevelUp : Packet
    {
        public PacketCharSkillLevelUp(Character character, SkillLevelInfo levelInfo)
        {
            ScCharSkillLevelUp skillLevelUp = new()
            {
                CharObjId = character.guid,
                LevelInfo = levelInfo,
            };
            SetData(ScMsgId.ScCharSkillLevelUp, skillLevelUp);
        }
    }
}
