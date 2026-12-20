using Campofinale.Game.Char;
using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Cs
{
    public class HandleCsCharLevelUp
    {

        [Server.Handler(CsMsgId.CsCharLevelUp)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsCharLevelUp req = packet.DecodeBody<CsCharLevelUp>();

            Character character = session.GetCharacter(req.CharObjId);
            if(character!=null)
            character.LevelUp(req.Items);

        }
       
    }
}
