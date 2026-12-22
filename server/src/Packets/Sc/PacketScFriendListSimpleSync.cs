using Campofinale.Game;
using Campofinale.Network;
using Campofinale.Protocol;

namespace Campofinale.Packets.Sc
{
    public class PacketScFriendListSimpleSync : Packet
    {

        public PacketScFriendListSimpleSync(Player client) {

           
            ScFriendListSimpleSync proto = new ScFriendListSimpleSync()
            {
                
                FriendList =
                {
                    new ScdFriendFriendSimpleInfo()
                    {
                        AdventureLevel=RobotFriend.AdventureLevel,
                        Name=RobotFriend.Name,
                        Online=true,
                        RoleId=RobotFriend.RoleId,
                        Signature=RobotFriend.SignatureFor(client),
                        RemarkName=RobotFriend.GetRemark(client.roleId),
                        UserAvatarFrameId=RobotFriend.UserAvatarFrameId,
                        UserAvatarId=RobotFriend.UserAvatarId,
                        BusinessCardTopicId=RobotFriend.BusinessCardTopicId,
                        ShortId=RobotFriend.ShortId,
                        ThirdAccountData = new()
                        {
                            ThirdAccountDataType=HgThirdAccountType.AccountTypeDefault
                        },
                        LastLoginType=HgThirdAccountType.AccountTypeDefault
                    }
                },
                
                
            };
           
            SetData(ScMsgId.ScFriendListSimpleSync, proto);
        }

    }
}
