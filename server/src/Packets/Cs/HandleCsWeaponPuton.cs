using Campofinale.Game.Char;
using Campofinale.Game.Inventory;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public class HandleCsWeaponPuton
    {
        [Server.Handler(CsMsgId.CsWeaponPuton)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsWeaponPuton req = packet.DecodeBody<CsWeaponPuton>();
            Character? character = session.GetCharacter(req.Charid);
            if (character == null)
            {
                SendError(session, packet, CODE.ErrCharNotFound);
                return;
            }

            var items = session.inventoryManager.items;
            Item? weapon = items.FindByGuid(req.Weaponid);
            if (weapon == null || weapon.owner != session.roleId || weapon.ItemType != ItemValuableDepotType.Weapon)
            {
                SendError(session, packet, CODE.ErrWeaponNotFound);
                return;
            }

            if (!ResourceManager.weaponBasicTable.TryGetValue(weapon.id, out var weaponConfig)
                || !ResourceManager.characterTable.TryGetValue(character.id, out var characterConfig)
                || characterConfig.weaponType != weaponConfig.weaponType)
            {
                SendError(session, packet, CODE.ErrCommonParamInvalid);
                return;
            }

            ScWeaponPuton response = new() { Charid = req.Charid, Weaponid = req.Weaponid };
            if (character.weaponGuid == req.Weaponid)
            {
                session.Send(ScMsgId.ScWeaponPuton, response, packet.csHead.UpSeqid);
                return;
            }

            Character? previousHolder = session.chars.Find(c => c.weaponGuid == req.Weaponid);
            ulong oldWeaponGuid = character.weaponGuid;
            Item? oldWeapon = oldWeaponGuid == 0 ? null : items.FindByGuid(oldWeaponGuid);
            if (previousHolder != null && oldWeaponGuid != 0)
            {
                if (oldWeapon == null || oldWeapon.owner != session.roleId || oldWeapon.ItemType != ItemValuableDepotType.Weapon
                    || !ResourceManager.weaponBasicTable.TryGetValue(oldWeapon.id, out var oldWeaponConfig)
                    || !ResourceManager.characterTable.TryGetValue(previousHolder.id, out var holderConfig)
                    || holderConfig.weaponType != oldWeaponConfig.weaponType)
                {
                    SendError(session, packet, CODE.ErrCommonParamInvalid);
                    return;
                }
            }

            response.Offweaponid = oldWeaponGuid;
            character.weaponGuid = req.Weaponid;
            if (previousHolder != null)
            {
                previousHolder.weaponGuid = oldWeaponGuid;
                response.PutOffCharid = previousHolder.guid;
                session.QueueSaveCharacters(new[] { character, previousHolder });
            }
            else
            {
                session.QueueSaveCharacter(character);
            }

            session.Send(ScMsgId.ScWeaponPuton, response, packet.csHead.UpSeqid);
            session.Send(new PacketScItemBagScopeModify(session, weapon));
            if (oldWeapon != null && oldWeapon.owner == session.roleId && oldWeapon.ItemType == ItemValuableDepotType.Weapon)
                session.Send(new PacketScItemBagScopeModify(session, oldWeapon));
        }

        private static void SendError(Player session, Packet packet, CODE code)
        {
            session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode { ErrorCode = (int)code }, packet.csHead.UpSeqid);
        }
    }
}
