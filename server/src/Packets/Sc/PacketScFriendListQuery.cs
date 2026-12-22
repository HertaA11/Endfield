using Campofinale.Game;
using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Sc
{
    public class PacketScFriendListQuery : Packet
    {

        public PacketScFriendListQuery(Player client, CsFriendListQuery req) {

            ScFriendListQuery proto = new ScFriendListQuery()
            {
                FriendList =
                {
                    new FriendFriendInfo()
                    {
                        RemarkName = RobotFriend.GetRemark(client.roleId),
                        FriendUserInfo = new()
                        {

                            BaseData = new()
                            {
                                RoleId = RobotFriend.RoleId,
                                Name = RobotFriend.Name,
                                ShortId = RobotFriend.ShortId,
                                Online = true,
                                AdventureLevel = RobotFriend.AdventureLevel,
                                Signature = RobotFriend.SignatureFor(client),
                                UserAvatarId = RobotFriend.UserAvatarId,
                                UserAvatarFrameId = RobotFriend.UserAvatarFrameId,
                                BusinessCardTopicId = RobotFriend.BusinessCardTopicId
                            }
                        }
                        
                    }
                }
                
            };
           
            SetData(ScMsgId.ScFriendListQuery, proto);
        }

    }
}
