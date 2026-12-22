using System;
using System.Collections.Generic;
using System.Linq;
using Campofinale.Database;
using Campofinale.Game;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;
using StardustUtils;

namespace Campofinale.Packets.Cs
{
    /// <summary>
    /// 邮件系统交互补全：已读 / 标星 / 删除 / 领取附件。
    /// 服务端原本只实现 CsGetMail（拉列表），客户端在邮件界面上的其余操作全部无响应。
    /// 所有请求均为 RPC 语义，回包统一带 UpSeqid。
    /// </summary>
    public class HandleCsMail
    {
        [Server.Handler(CsMsgId.CsReadMail)]
        public static void ReadMail(Player session, CsMsgId cmdId, Packet packet)
        {
            CsReadMail req = packet.DecodeBody<CsReadMail>();
            Mail? mail = Find(session, req.MailId);
            if (mail == null) { InvalidMail(session, packet.csHead.UpSeqid); return; }
            mail.isRead = true;
            DatabaseManager.db.UpsertMail(mail);
            session.Send(ScMsgId.ScReadMail, new ScReadMail { MailId = req.MailId }, packet.csHead.UpSeqid);
        }

        [Server.Handler(CsMsgId.CsMarkStarMail)]
        public static void MarkStarMail(Player session, CsMsgId cmdId, Packet packet)
        {
            CsMarkStarMail req = packet.DecodeBody<CsMarkStarMail>();
            Mail? mail = Find(session, req.MailId);
            if (mail == null) { InvalidMail(session, packet.csHead.UpSeqid); return; }
            mail.isStar = req.IsStar;
            DatabaseManager.db.UpsertMail(mail);
            session.Send(ScMsgId.ScMarkStarMail,
                new ScMarkStarMail { MailId = req.MailId, IsStar = req.IsStar }, packet.csHead.UpSeqid);
        }

        [Server.Handler(CsMsgId.CsDeleteMail)]
        public static void DeleteMail(Player session, CsMsgId cmdId, Packet packet)
        {
            CsDeleteMail req = packet.DecodeBody<CsDeleteMail>();
            ulong[] ids = session.DeleteMails(req.MailId);
            NotifyDeleted(session, ids, packet.csHead.UpSeqid);
        }

        [Server.Handler(CsMsgId.CsDeleteAllMail)]
        public static void DeleteAllMail(Player session, CsMsgId cmdId, Packet packet)
        {
            NotifyDeleted(session, session.DeleteMails(), packet.csHead.UpSeqid);
        }

        [Server.Handler(CsMsgId.CsGetMailAttachment)]
        public static void GetMailAttachment(Player session, CsMsgId cmdId, Packet packet)
        {
            CsGetMailAttachment req = packet.DecodeBody<CsGetMailAttachment>();
            var res = new ScGetMailAttachment();
            Mail? mail = Find(session, req.MailId);
            if (mail == null || mail.claimed)
                res.FailedMailIdList.Add(req.MailId);
            else
                Claim(session, mail, res);
            session.Send(ScMsgId.ScGetMailAttachment, res, packet.csHead.UpSeqid);
            if (res.SuccessMailIdList.Count > 0) SyncAfterClaim(session);
        }

        [Server.Handler(CsMsgId.CsGetAllMailAttachment)]
        public static void GetAllMailAttachment(Player session, CsMsgId cmdId, Packet packet)
        {
            var res = new ScGetMailAttachment();
            foreach (var mail in session.mails.ToList())
            {
                if (mail.claimed) continue;
                Claim(session, mail, res);
            }
            session.Send(ScMsgId.ScGetMailAttachment, res, packet.csHead.UpSeqid);
            if (res.SuccessMailIdList.Count > 0) SyncAfterClaim(session);
        }

        private static Mail? Find(Player session, ulong mailId)
            => session.mails.Find(m => m.guid == mailId);

        private static void InvalidMail(Player session, ulong sequence) =>
            session.Send(ScMsgId.ScNtfErrorCode,
                new ScNtfErrorCode { ErrorCode = (int)CODE.ErrCommonParamInvalid }, sequence);

        private static void Claim(Player session, Mail mail, ScGetMailAttachment res)
        {
            try
            {
                // Validate every template before granting the first reward. A stale
                // or invalid attachment must not be marked as successfully claimed.
                if (mail.rewards != null && mail.rewards.Any(reward =>
                    string.IsNullOrEmpty(reward.id) || reward.count <= 0 ||
                    ResourceManager.GetItemTable(reward.id) == null))
                    throw new InvalidDataException("The mail contains an invalid attachment.");
                if (mail.rewards != null)
                {
                    foreach (var reward in mail.rewards)
                    {
                        if (session.inventoryManager.AddItem(reward.id, reward.count, notify: false) == null)
                            throw new InvalidOperationException("The attachment cannot be added to the inventory.");
                    }
                }
                mail.claimed = true;
                mail.isRead = true;
                DatabaseManager.db.UpsertMail(mail);
                res.SuccessMailIdList.Add(mail.guid);
            }
            catch (Exception e)
            {
                Logger.PrintError($"[Mail] Failed to grant attachment of mail {mail.guid}: {e.Message}");
                res.FailedMailIdList.Add(mail.guid);
            }
        }

        private static void NotifyDeleted(Player session, IEnumerable<ulong> ids, ulong seq)
        {
            var notify = new ScDelMailNotify();
            notify.MailIdList.AddRange(ids);
            session.Send(ScMsgId.ScDelMailNotify, notify, seq);
            session.Send(new PacketScSyncAllMail(session));
        }

        /// <summary>领取附件后刷新背包/钱包/邮件列表，保证客户端界面即时可见。</summary>
        private static void SyncAfterClaim(Player session)
        {
            foreach (ItemValuableDepotType type in Enum.GetValues<ItemValuableDepotType>())
            {
                if (type != ItemValuableDepotType.Invalid)
                    session.Send(new PacketScItemBagScopeSync(session, type));
            }
            session.Send(new PacketScSyncWallet(session));
            session.Send(new PacketScGetMail(session));
            session.Save();
        }
    }
}
