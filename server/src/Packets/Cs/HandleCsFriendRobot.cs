using Campofinale.Game;
using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public static class HandleCsFriendRobot
    {
        private static bool Guard(Player session, ulong targetRoleId)
        {
            if (session.Initialized && RobotFriend.IsRobot(targetRoleId))
                return true;
            session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
            {
                ErrorCode = (int)(session.Initialized ? CODE.ErrFriendNotInFriendList : CODE.ErrCommonMsgClosed)
            });
            return false;
        }

        [Server.Handler(CsMsgId.CsFriendRemarkNameModify)]
        public static void ModifyRemark(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendRemarkNameModify>();
            if (!Guard(session, req.RoleId)) return;
            RobotFriend.SetRemark(session.roleId, req.RemarkName);
            session.Send(ScMsgId.ScFriendRemarkNameModify, new ScFriendRemarkNameModify
            {
                RoleId = req.RoleId, RemarkName = RobotFriend.GetRemark(session.roleId)
            }, packet.csHead.UpSeqid);
        }

        [Server.Handler(CsMsgId.CsFriendChatCreate)]
        public static void ChatCreate(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendChatCreate>();
            if (!Guard(session, req.RoleId)) return;

            // 协议无 ScFriendChatCreate；客户端以 ScFriendChatListAdd 建立会话条目
            session.Send(ScMsgId.ScFriendChatListAdd, new ScFriendChatListAdd
            {
                Data = RobotFriend.GetChatListEntry(session.roleId)
            });
            Commands.FriendChatInput.Open(session);
        }

        internal static void ChatMsgSend(Player session, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendChatMsgSend>();
            if (!Guard(session, req.TargetRoleId)) return;

            var message = RobotFriend.FromClientMessage(session.roleId, req);
            if (message == null)
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrCommonParamInvalid
                });
                return;
            }
            uint ownIndex = RobotFriend.Append(session.roleId, message);

            // 先确认玩家自己发出的这条消息
            session.Send(ScMsgId.ScFriendChatMsgReceiveNotify, new ScFriendChatMsgReceiveNotify
            {
                TargetRoleId = RobotFriend.RoleId,
                NewestIndex = ownIndex,
                ExtraFlag = req.ExtraFlag,
                FromSelf = true
            });

            // 预设文本 ID 命中配置时执行服务端指令，回复可指定独立的确认文本 ID
            if (message.PresetTextData != null) Commands.FriendChatInput.Open(session);
            bool executed = RobotFriend.TryExecuteCommand(session, message, out int replyNumId);
            bool echoUnknown = Server.config?.robotFriend?.echoUnknownMessages ?? true;
            if (!executed && !echoUnknown) return;

            // 再推送机器人回复（确认气泡），客户端据此拉取新消息
            uint replyIndex = RobotFriend.Append(session.roleId, RobotFriend.BuildReply(message, replyNumId));
            session.Send(ScMsgId.ScFriendChatMsgReceiveNotify, new ScFriendChatMsgReceiveNotify
            {
                TargetRoleId = RobotFriend.RoleId,
                NewestIndex = replyIndex,
                ExtraFlag = FriendChatMsgExtraFlag.None,
                FromSelf = false
            });
        }

        [Server.Handler(CsMsgId.CsFriendChatMsgQuery)]
        public static void ChatMsgQuery(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendChatMsgQuery>();
            if (!Guard(session, req.TargetRoleId)) return;

            var response = new ScFriendChatMsgQuery { TargetRoleId = req.TargetRoleId };
            response.MsgList.AddRange(RobotFriend.Query(session.roleId, req.StartIndex, req.EndIndex, req.All));
            session.Send(ScMsgId.ScFriendChatMsgQuery, response);
        }

        [Server.Handler(CsMsgId.CsFriendChatMsgRead)]
        public static void ChatMsgRead(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendChatMsgRead>();
            if (!Guard(session, req.TargetRoleId)) return;

            session.Send(ScMsgId.ScFriendChatMsgRead, new ScFriendChatMsgRead
            {
                TargetRoleId = req.TargetRoleId,
                ReadIndex = RobotFriend.MarkRead(session.roleId, req.ReadIndex)
            });
        }

        // Some client builds send this only when removing a conversation.
        [Server.Handler(CsMsgId.CsFriendChatClose)]
        public static void ChatClose(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendChatClose>();
            if (req.RoleId.Count == 0 || req.RoleId.Contains(RobotFriend.RoleId))
                Commands.FriendChatInput.Close(session);
        }

        [Server.Handler(CsMsgId.CsFriendBusinessCardQuery)]
        public static void BusinessCardQuery(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendBusinessCardQuery>();
            if (!Guard(session, req.RoleId)) return;

            session.Send(ScMsgId.ScFriendBusinessCardQuery, new ScFriendBusinessCardQuery
            {
                RoleId = RobotFriend.RoleId,
                Type = FriendBusinessCardType.Friend,
                FriendData = new FriendBusinessCardDataFriend
                {
                    RemarkName = RobotFriend.GetRemark(session.roleId),
                    BaseData = new SroleInfo
                    {
                        Name = RobotFriend.Name,
                        ShortId = RobotFriend.ShortId,
                        Signature = RobotFriend.SignatureFor(session),
                        AdventureLevel = RobotFriend.AdventureLevel,
                        UserAvatarId = RobotFriend.UserAvatarId,
                        UserAvatarFrameId = RobotFriend.UserAvatarFrameId,
                        BusinessCardTopicId = RobotFriend.BusinessCardTopicId
                    }
                }
            });
        }

        [Server.Handler(CsMsgId.CsFriendSroleCharQuery)]
        public static void SroleCharQuery(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendSroleCharQuery>();
            if (!Guard(session, req.RoleId)) return;

            // 机器人没有真实角色数据，返回空列表而非不响应
            session.Send(ScMsgId.ScFriendSroleCharQuery, new ScFriendSroleCharQuery
            {
                RoleId = RobotFriend.RoleId
            });
        }

        [Server.Handler(CsMsgId.CsFriendVisitSpaceship)]
        public static void VisitSpaceship(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendVisitSpaceship>();
            if (!Guard(session, req.RoleId)) return;

            session.Send(ScMsgId.ScFriendVisitSpaceship, new ScFriendVisitSpaceship
            {
                RoleId = RobotFriend.RoleId
            });
        }

        [Server.Handler(CsMsgId.CsFriendChatMsgInstantInfoQuery)]
        public static void ChatMsgInstantInfoQuery(Player session, CsMsgId cmdId, Packet packet)
        {
            var req = packet.DecodeBody<CsFriendChatMsgInstantInfoQuery>();
            if (!Guard(session, req.TargetRoleId)) return;

            session.Send(ScMsgId.ScFriendChatMsgInstantInfoQuery, new ScFriendChatMsgInstantInfoQuery
            {
                TargetRoleId = req.TargetRoleId
            });
        }

        // 以下请求在单人私服里没有真实数据源，返回结构正确的空结果，
        // 避免客户端等待超时或服务端持续打印 "Can't find handler"。
        [Server.Handler(CsMsgId.CsFriendRequestListQuery)]
        public static void RequestListQuery(Player session, CsMsgId cmdId, Packet packet)
            => session.Send(ScMsgId.ScFriendRequestListQuery, new ScFriendRequestListQuery());

        [Server.Handler(CsMsgId.CsFriendRequestListSimpleSync)]
        public static void RequestListSimpleSync(Player session, CsMsgId cmdId, Packet packet)
            => session.Send(ScMsgId.ScFriendRequestListSimpleSync, new ScFriendRequestListSimpleSync());

        [Server.Handler(CsMsgId.CsFriendSearchNameQuery)]
        public static void SearchNameQuery(Player session, CsMsgId cmdId, Packet packet)
            => session.Send(ScMsgId.ScFriendSearchNameQuery, new ScFriendSearchNameQuery());

        [Server.Handler(CsMsgId.CsFriendStrangerRecommendQuery)]
        public static void StrangerRecommendQuery(Player session, CsMsgId cmdId, Packet packet)
            => session.Send(ScMsgId.ScFriendStrangerRecommendQuery, new ScFriendStrangerRecommendQuery());
    }
}
