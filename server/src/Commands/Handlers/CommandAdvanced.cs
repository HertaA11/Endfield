using System;
using System.Linq;
using Campofinale.Database;
using Campofinale.Game.Char;
using Campofinale.Game.Inventory;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;
using StardustUtils;
using static Campofinale.Resource.ResourceManager;

namespace Campofinale.Commands.Handlers
{
    /// <summary>
    /// 高级管理指令集。全部 [Server.Command] 反射自动注册，
    /// CsGmCommand（官方 GM 通道）与机器人好友预设文本通道共用同一套指令。
    /// requiredTarget = true：游戏内以玩家自己为目标，网页控制台以 /target 设定的目标为准。
    /// </summary>
    public static class CommandAdvanced
    {
        /// <summary>满级与对应突破节点（level &gt; 80 → charBreak70）。</summary>
        private const int MaxCharLevel = 90;
        private const string MaxBreakNode = "charBreak70";
        /// <summary>角色潜能上限（终末地角色 0~6）。</summary>
        private const uint MaxPotential = 6;
        /// <summary>与 Player.StaminaHardCap 保持一致（该常量为 private，这里镜像）。</summary>
        private const uint StaminaHardCap = 999;

        [Server.Command("giveallchars", "Add all characters at max level", true)]
        public static void GiveAllChars(Player sender, string cmd, string[] args, Player target)
        {
            var allCharIds = characterTable.Values.Select(c => c.charId).Distinct().ToList();
            int added = 0, skipped = 0;
            foreach (var charId in allCharIds)
            {
                if (string.IsNullOrEmpty(charId)) continue;
                if (target.GetCharacter(charId) != null) { skipped++; continue; }

                var ch = new Character(target.roleId, charId, MaxCharLevel) { breakNode = MaxBreakNode };
                target.chars.Add(ch);
                target.IndexCharacter(ch);
                target.Send(new PacketScCharBagAddChar(target, ch));
                added++;
            }
            target.SaveCharacters();
            target.Save();
            CommandManager.SendMessage(sender, $"Added {added} characters at Lv{MaxCharLevel} (skipped {skipped} existing).");
        }

        [Server.Command("charmax", "Max out all owned characters (level/break/potential)", true)]
        public static void CharMax(Player sender, string cmd, string[] args, Player target)
        {
            if (target.chars.Count == 0)
            {
                CommandManager.SendMessage(sender, "No characters to upgrade.");
                return;
            }
            foreach (var ch in target.chars)
            {
                ch.level = MaxCharLevel;
                ch.breakNode = MaxBreakNode;
                ch.potential = MaxPotential;
            }
            target.Send(new PacketScSyncCharBagInfo(target));
            target.SaveCharacters();
            target.Save();
            CommandManager.SendMessage(sender, $"Maxed out {target.chars.Count} characters (Lv{MaxCharLevel}, {MaxBreakNode}, potential {MaxPotential}).");
        }

        [Server.Command("stamina", "Set stamina (0-999)", true)]
        public static void Stamina(Player sender, string cmd, string[] args, Player target)
        {
            if (args.Length < 1 || !uint.TryParse(args[0], out uint val))
            {
                CommandManager.SendMessage(sender, "Use: /stamina (0-999)");
                return;
            }
            target.curStamina = Math.Min(val, StaminaHardCap);
            target.Send(new PacketScSyncStamina(target));
            target.Save();
            CommandManager.SendMessage(sender, $"Stamina set to {target.curStamina} for {target.nickname}.");
        }

        [Server.Command("playerlevel", "Set player adventure level", true)]
        public static void PlayerLevel(Player sender, string cmd, string[] args, Player target)
        {
            if (args.Length < 1 || !uint.TryParse(args[0], out uint lvl))
            {
                CommandManager.SendMessage(sender, "Use: /playerlevel (level)");
                return;
            }
            target.level = Math.Max(1, lvl);
            target.xp = 0;
            target.Send(new PacketScAdventureSyncAll(target));
            target.Save();
            CommandManager.SendMessage(sender, $"Player level set to {target.level} for {target.nickname}.");
        }

        [Server.Command("worldlevel", "Set world level (1 ~ unlockWorldLevel)", true)]
        public static void WorldLevel(Player sender, string cmd, string[] args, Player target)
        {
            if (args.Length < 1 || !int.TryParse(args[0], out int wl))
            {
                CommandManager.SendMessage(sender, $"Use: /worldlevel (1-{target.unlockWorldLevel})");
                return;
            }
            int clamped = Math.Clamp(wl, 1, (int)target.unlockWorldLevel);
            target.worldLevel = (uint)clamped;
            target.lastSetWorldLevelTs = DateTime.UtcNow.ToUnixTimestampMilliseconds();
            target.Send(ScMsgId.ScAdventureWorldLevelModify, new ScAdventureWorldLevelModify
            {
                WorldLevel = (int)target.worldLevel,
                UnlockWorldLevel = (int)target.unlockWorldLevel,
                LastSetWorldLevelTs = target.lastSetWorldLevelTs
            });
            target.Send(new PacketScAdventureSyncAll(target));
            target.Save();
            CommandManager.SendMessage(sender, $"World level set to {target.worldLevel} (unlock cap {target.unlockWorldLevel}) for {target.nickname}.");
        }

        [Server.Command("clearinv", "Clear all bag items (irreversible)", true)]
        public static void ClearInv(Player sender, string cmd, string[] args, Player target)
        {
            var items = target.inventoryManager.items;
            int removed = 0;
            // 快照后逐条移除，避免迭代时修改集合
            var snapshot = items.items.Concat(items.bag.Values).DistinctBy(item => item.guid).ToList();
            items.bag.Clear();
            foreach (var item in snapshot)
            {
                items.RemoveRaw(item);
                DatabaseManager.db.DeleteItem(item);
                removed++;
            }
            foreach (var character in target.chars)
            {
                character.weaponGuid = 0;
                if (character.equipCol != null)
                    foreach (int slot in character.equipCol.Keys.ToList())
                        character.equipCol[slot] = 0;
            }
            target.SaveCharacters();
            target.Send(new PacketScSyncCharBagInfo(target));
            // 全仓库 + 钱包同步，确保客户端界面即时清空
            foreach (ItemValuableDepotType type in Enum.GetValues<ItemValuableDepotType>())
            {
                if (type != ItemValuableDepotType.Invalid)
                    target.Send(new PacketScItemBagScopeSync(target, type));
            }
            target.Send(new PacketScSyncWallet(target));
            target.Save();
            Logger.PrintWarn($"[clearinv] {target.nickname} cleared {removed} items by command.");
            CommandManager.SendMessage(sender, $"Cleared {removed} items from {target.nickname}. This cannot be undone.");
        }
    }
}
