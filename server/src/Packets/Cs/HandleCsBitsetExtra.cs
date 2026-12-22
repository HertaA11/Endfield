using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;
using StardustUtils;

namespace Campofinale.Packets.Cs
{
    /// <summary>
    /// Bitset / Wiki 缺口 handler。设计迁移自 perlica-rs 的 handlers/bitset.rs
    /// 与 unlock.rs（其 BitsetManager 是 HashSet，支持 unset_many / 全量同步）。
    /// 这几个 Cs 消息在协议里有定义但服务端完全没有 handler。
    /// </summary>
    public class HandleCsBitsetExtra
    {
        /// <summary>CsUnlockWiki 无对应 Sc 消息（官方即 fire-and-forget），只更新 bitset。</summary>
        [Server.Handler(CsMsgId.CsUnlockWiki)]
        public static void OnUnlockWiki(Player session, CsMsgId cmdId, Packet packet)
        {
            CsUnlockWiki req = packet.DecodeBody<CsUnlockWiki>();
            session.bitsetManager.AddValue(BitsetType.Wiki, (int)req.WikiId);
            session.Send(new PacketScBitsetAdd(session, (int)BitsetType.Wiki, new List<uint> { req.WikiId }));
            session.Save();
        }

        [Server.Handler(CsMsgId.CsMarkWikiRead)]
        public static void OnMarkWikiRead(Player session, CsMsgId cmdId, Packet packet)
        {
            CsMarkWikiRead req = packet.DecodeBody<CsMarkWikiRead>();
            List<uint> ids = new();
            foreach (uint id in req.WikiIds)
            {
                session.bitsetManager.AddValue(BitsetType.Wiki, (int)id);
                ids.Add(id);
            }
            if (ids.Count > 0)
                session.Send(new PacketScBitsetAdd(session, (int)BitsetType.Wiki, ids));
            session.Save();
        }
    }
}
