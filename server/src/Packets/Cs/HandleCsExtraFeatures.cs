using System;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using StardustUtils;

namespace Campofinale.Packets.Cs
{
    /// <summary>
    /// 协议缺口里几项玩家可见、且服务端已有对应状态/响应的功能。
    /// 全部为 RPC 语义，回包统一带 UpSeqid。
    /// </summary>
    public class HandleCsExtraFeatures
    {
        /// <summary>冒险之书里调整世界等级，真实改变玩家状态并持久化。</summary>
        [Server.Handler(CsMsgId.CsAdventureSetWorldLevel)]
        public static void SetWorldLevel(Player session, CsMsgId cmdId, Packet packet)
        {
            CsAdventureSetWorldLevel req = packet.DecodeBody<CsAdventureSetWorldLevel>();
            int requested = req.WorldLevel;

            // 官方语义：只能设置到已解锁的世界等级上限
            if (requested < 1 || requested > (int)session.unlockWorldLevel)
            {
                Logger.PrintWarn($"[Adventure] {session.nickname} requested invalid world level {requested} " +
                                 $"(unlock={session.unlockWorldLevel})");
                requested = (int)Math.Min(Math.Max(1, session.worldLevel), session.unlockWorldLevel);
            }

            session.worldLevel = (uint)requested;
            session.lastSetWorldLevelTs = DateTime.UtcNow.ToUnixTimestampMilliseconds();

            session.Send(ScMsgId.ScAdventureWorldLevelModify, new ScAdventureWorldLevelModify
            {
                WorldLevel = (int)session.worldLevel,
                UnlockWorldLevel = (int)session.unlockWorldLevel,
                LastSetWorldLevelTs = session.lastSetWorldLevelTs
            }, packet.csHead.UpSeqid);
            session.Send(new PacketScAdventureSyncAll(session));
            session.Save();
        }

        /// <summary>成就展示位修改：回响应避免客户端一直等待（服务端暂不持久化展示位）。</summary>
        [Server.Handler(CsMsgId.CsAchieveDisplayInfoChange)]
        public static void AchieveDisplayInfoChange(Player session, CsMsgId cmdId, Packet packet)
        {
            CsAchieveDisplayInfoChange req = packet.DecodeBody<CsAchieveDisplayInfoChange>();
            session.Send(ScMsgId.ScAchieveDisplayInfoChange, new ScAchieveDisplayInfoChange(),
                packet.csHead.UpSeqid);
        }

        /// <summary>钱包流水查询：服务端未记录流水，返回空记录以免客户端卡住。</summary>
        [Server.Handler(CsMsgId.CsWalletRecordRequire)]
        public static void WalletRecordRequire(Player session, CsMsgId cmdId, Packet packet)
        {
            CsWalletRecordRequire req = packet.DecodeBody<CsWalletRecordRequire>();
            session.Send(ScMsgId.ScSyncWalletRecord,
                new ScSyncWalletRecord { Record = new WalletMoneyRecord() }, packet.csHead.UpSeqid);
        }
    }
}
