using System.Globalization;
using Campofinale.Commands;
using Campofinale.Protocol;
using StardustUtils;

namespace Campofinale.Game
{
    /// <summary>
    /// The built-in console friend and each player's in-memory chat history.
    /// </summary>
    public static class RobotFriend
    {
        public const ulong RoleId = 99;
        public const string Name = "Campofinale";
        public const string ShortId = "2";
        public const string Signature = "Campofinale console friend!";
        public static string SignatureFor(Player player) =>
            FriendChatInput.Available(player) ? PlayerCommandInput.Hint : Signature;

        public static string GetRemark(ulong roleId)
        {
            var conversation = GetOrCreate(roleId);
            lock (conversation.Sync) return conversation.Remark;
        }

        public static void SetRemark(ulong roleId, string value)
        {
            var conversation = GetOrCreate(roleId);
            lock (conversation.Sync) conversation.Remark = value;
        }
        public const uint AdventureLevel = 3;
        public const int UserAvatarId = 8;
        public const int UserAvatarFrameId = 3;
        public const int BusinessCardTopicId = 9;

        private const int MaxHistoryPerPlayer = 100;

        private sealed class Conversation
        {
            public readonly object Sync = new();
            public readonly List<ScdFriendChatMsg> Messages = new();
            public uint ReadIndex;
            public uint NextIndex = 1;
            public string Remark = "";
        }

        private static readonly Dictionary<ulong, Conversation> Conversations = new();
        private static readonly object ConversationsSync = new();

        public static bool IsRobot(ulong roleId) => roleId == RoleId;

        private static Conversation GetOrCreate(ulong playerRoleId)
        {
            lock (ConversationsSync)
            {
                if (!Conversations.TryGetValue(playerRoleId, out var conversation))
                {
                    conversation = new Conversation();
                    Conversations.Add(playerRoleId, conversation);
                }
                return conversation;
            }
        }

        /// <summary>追加一条消息到会话，返回其单调递增的 msgIndex。</summary>
        public static uint Append(ulong playerRoleId, ScdFriendChatMsg message)
        {
            var conversation = GetOrCreate(playerRoleId);
            lock (conversation.Sync)
            {
                uint index = conversation.NextIndex++;
                message.MsgIndex = index;
                conversation.Messages.Add(message);
                // 只裁剪最早的若干条，msgIndex 仍保持单调递增
                if (conversation.Messages.Count > MaxHistoryPerPlayer)
                    conversation.Messages.RemoveRange(0, conversation.Messages.Count - MaxHistoryPerPlayer);
                return index;
            }
        }

        public static ScdFriendChatListData GetChatListEntry(ulong playerRoleId)
        {
            var conversation = GetOrCreate(playerRoleId);
            lock (conversation.Sync)
            {
                return new ScdFriendChatListData
                {
                    RoleId = RoleId,
                    ReadIndex = conversation.ReadIndex,
                    NewestIndex = conversation.NextIndex - 1,
                    DataType = FriendChatListSimpleSyncType.ChatListSimpleSyncDefault
                };
            }
        }

        public static uint MarkRead(ulong playerRoleId, uint readIndex)
        {
            var conversation = GetOrCreate(playerRoleId);
            lock (conversation.Sync)
            {
                readIndex = Math.Min(readIndex, conversation.NextIndex - 1);
                if (readIndex > conversation.ReadIndex)
                    conversation.ReadIndex = readIndex;
                return conversation.ReadIndex;
            }
        }

        /// <summary>按客户端请求的索引范围返回历史消息；all=true 时忽略范围。</summary>
        public static List<ScdFriendChatMsg> Query(ulong playerRoleId, uint startIndex, uint endIndex, bool all)
        {
            var conversation = GetOrCreate(playerRoleId);
            var result = new List<ScdFriendChatMsg>();
            lock (conversation.Sync)
            {
                foreach (var message in conversation.Messages)
                {
                    if (!all && (message.MsgIndex < startIndex || message.MsgIndex > endIndex))
                        continue;
                    result.Add(message.Clone());
                }
            }
            return result;
        }

        public static ScdFriendChatMsg? FromClientMessage(ulong playerRoleId, CsFriendChatMsgSend request)
        {
            var message = new ScdFriendChatMsg
            {
                OwnerId = playerRoleId,
                Ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Type = request.Type
            };
            if (request.Type == FriendChatMsgType.PresetText && request.PresetTextData is { } text)
            {
                message.PresetTextData = new ScdFriendChatMsgDataPresetText { NumId = text.NumId };
                return message;
            }
            if (request.Type == FriendChatMsgType.Emoji && request.EmojiData is { } emoji)
            {
                message.EmojiData = new ScdFriendChatMsgDataEmoji { NumId = emoji.NumId };
                return message;
            }
            return null;
        }

        public static ScdFriendChatMsg BuildReply(ScdFriendChatMsg original, int replyNumId)
        {
            var reply = original.Clone();
            reply.OwnerId = RoleId;
            reply.Ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (replyNumId != 0 && reply.PresetTextData != null)
                reply.PresetTextData.NumId = replyNumId;
            return reply;
        }

        public static bool TryExecuteCommand(Player player, ScdFriendChatMsg message, out int replyNumId)
        {
            replyNumId = 0;
            var settings = Server.config?.robotFriend;
            if (settings?.chatCommandsEnabled != true || message.PresetTextData is not { } text
                || !CommandManager.HasInGameAccess(player))
                return false;

            Logger.Print($"[RobotFriend] UID {player.accountId} preset text NumId={text.NumId}");
            string key = text.NumId.ToString(CultureInfo.InvariantCulture);
            var mappings = settings.presetTextCommands;
            if (mappings == null || !mappings.TryGetValue(key, out var entry)
                || entry == null || string.IsNullOrWhiteSpace(entry.command))
                return false;

            string command = entry.command.Trim().ToLowerInvariant();
            // Preset messages can be sent without typing a destructive command.
            if (command == "clearinv")
                return false;

            bool executed = CommandManager.TryRunInGame(player, command, entry.args ?? Array.Empty<string>(), out string result);
            Logger.Print($"[RobotFriend] UID {player.accountId} /{command}: {result.Replace("\n", " | ")}");
            if (executed)
                replyNumId = entry.replyNumId;
            return executed;
        }
    }
}
