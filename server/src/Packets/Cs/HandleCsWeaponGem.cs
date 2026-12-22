using Campofinale.Game.Inventory;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    /// <summary>
    /// 武器宝石镶嵌/拆卸，设计迁移自 perlica-rs 的 handlers/weapon/gem.rs。
    /// 原服务端两个消息都没有 handler，Item.attachGemId 从未被写入过。
    /// 关键语义：同一颗 gem 只能挂一把武器，镶嵌到新武器前先从旧武器摘下。
    /// </summary>
    public class HandleCsWeaponGem
    {
        [Server.Handler(CsMsgId.CsWeaponAttachGem)]
        public static void OnAttachGem(Player session, CsMsgId cmdId, Packet packet)
        {
            CsWeaponAttachGem req = packet.DecodeBody<CsWeaponAttachGem>();
            var items = session.inventoryManager.items;

            Item? weapon = items.FindByGuid(req.Weaponid);
            if (weapon == null || weapon.owner != session.roleId || weapon.ItemType != ItemValuableDepotType.Weapon)
            {
                SendError(session, packet, CODE.ErrWeaponNotFound);
                return;
            }
            Item? gem = items.FindByGuid(req.Gemid);
            if (gem == null || gem.owner != session.roleId || gem.ItemType != ItemValuableDepotType.WeaponGem)
            {
                SendError(session, packet, CODE.ErrItemBagItemInstNotFound);
                return;
            }

            List<Item> changedWeapons = items.items.FindAll(other =>
                other.guid != weapon.guid && other.owner == session.roleId
                && other.attachGemId == gem.guid && other.ItemType == ItemValuableDepotType.Weapon);
            if (weapon.locked || changedWeapons.Any(other => other.locked))
            {
                SendError(session, packet, CODE.ErrItemBagItemLocked);
                return;
            }

            ScWeaponAttachGem response = new() { Weaponid = weapon.guid, Gemid = gem.guid };
            foreach (Item other in changedWeapons)
            {
                other.attachGemId = 0;
                response.DetachGemWeaponid = other.guid;
            }

            if (weapon.attachGemId != gem.guid)
            {
                response.DetachGemid = weapon.attachGemId;
                weapon.attachGemId = gem.guid;
                changedWeapons.Add(weapon);
            }
            if (changedWeapons.Count == 0)
            {
                session.Send(ScMsgId.ScWeaponAttachGem, response, packet.csHead.UpSeqid);
                return;
            }

            session.QueueSaveEquipmentItems(changedWeapons);
            session.Send(ScMsgId.ScWeaponAttachGem, response, packet.csHead.UpSeqid);
            foreach (Item item in changedWeapons)
                session.Send(new PacketScItemBagScopeModify(session, item));
            session.Send(new PacketScItemBagScopeModify(session, gem));
            SendGemUpdate(session, response.DetachGemid);
            session.Send(new PacketScSyncCharBagInfo(session));
        }

        [Server.Handler(CsMsgId.CsWeaponDetachGem)]
        public static void OnDetachGem(Player session, CsMsgId cmdId, Packet packet)
        {
            CsWeaponDetachGem req = packet.DecodeBody<CsWeaponDetachGem>();
            var items = session.inventoryManager.items;

            Item? weapon = items.FindByGuid(req.Weaponid);
            if (weapon == null || weapon.owner != session.roleId || weapon.ItemType != ItemValuableDepotType.Weapon)
            {
                SendError(session, packet, CODE.ErrWeaponNotFound);
                return;
            }
            if (weapon.locked)
            {
                SendError(session, packet, CODE.ErrItemBagItemLocked);
                return;
            }

            ScWeaponDetachGem response = new() { Weaponid = weapon.guid, DetachGemid = weapon.attachGemId };
            if (weapon.attachGemId != 0)
            {
                weapon.attachGemId = 0;
                session.QueueSaveEquipmentItems(new[] { weapon });
            }

            session.Send(ScMsgId.ScWeaponDetachGem, response, packet.csHead.UpSeqid);
            if (response.DetachGemid != 0)
            {
                session.Send(new PacketScItemBagScopeModify(session, weapon));
                SendGemUpdate(session, response.DetachGemid);
            }
        }

        private static void SendGemUpdate(Player session, ulong guid)
        {
            if (guid == 0)
                return;
            Item? gem = session.inventoryManager.items.FindByGuid(guid);
            if (gem != null && gem.owner == session.roleId && gem.ItemType == ItemValuableDepotType.WeaponGem)
                session.Send(new PacketScItemBagScopeModify(session, gem));
        }

        private static void SendError(Player session, Packet packet, CODE code)
        {
            session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode { ErrorCode = (int)code }, packet.csHead.UpSeqid);
        }
    }
}
