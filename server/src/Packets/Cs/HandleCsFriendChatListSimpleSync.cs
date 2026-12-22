using Campofinale.Game;
using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Cs
{
    public static class HandleCsFriendChatListSimpleSync
    {
        [Server.Handler(CsMsgId.CsFriendChatListSimpleSync)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            var request = packet.DecodeBody<CsFriendChatListSimpleSync>();
            var response = new ScFriendChatListSimpleSync();
            if (session.Initialized && request.Type == FriendChatListSimpleSyncType.ChatListSimpleSyncDefault)
                response.DataList.Add(RobotFriend.GetChatListEntry(session.roleId));
            session.Send(ScMsgId.ScFriendChatListSimpleSync, response, packet.csHead.UpSeqid);
        }
    }
}
