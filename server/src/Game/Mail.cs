using Campofinale.Resource;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.IdGenerators;

namespace Campofinale.Game
{
    public class Mail
    {
        [BsonId(IdGenerator = typeof(ObjectIdGenerator))]
        public ObjectId _id { get; set; }
        public ulong owner;
        public long sendTime = 0;
        public long expireTime = 0;
        public ulong guid = 0;
        public bool isStar = false;
        public bool claimed = false;
        public bool isRead = false;
        public MailType mailType;
        public MailSubType mailSubType;
        public Mail_Content content;
        /// <summary>邮件附件奖励。旧存档没有该字段时反序列化为 null，读取处已做兼容。</summary>
        public List<MailReward> rewards = new();
        public Mail() { }


        public CsMailDef ToProto()
        {
            CsMailDef msg = new CsMailDef()
            {
                ExpireTime = expireTime,
                MailId=guid,
                IsAttachmentGot=claimed,
                IsRead=isRead,
                IsStar=isStar,
                MailType=(int)mailType,
                MailSubType=(int)mailSubType,
                SendTime=sendTime,
                MailContent = new()
                {
                    Content=content.content,
                    SenderName=content.senderName,
                    Title=content.title,
                    TemplateId=content.templateId,
                    SenderIcon= "Mail/mail_endfield"
                }
            };
            if (rewards != null)
            {
                foreach (var reward in rewards)
                {
                    if (string.IsNullOrEmpty(reward.id) || reward.count <= 0) continue;
                    msg.ItemList.Add(new RewardItem { Id = reward.id, Count = reward.count });
                }
            }
            return msg;
        }
    }

    /// <summary>邮件附件的本地存储结构，避免把 protobuf 生成类直接写进 MongoDB。</summary>
    public struct MailReward
    {
        public string id;
        public int count;
        public MailReward(string id, int count) { this.id = id; this.count = count; }
    }

    public struct Mail_Content
    {
        public string templateId = "";
        public string title = "";
        public string content = "";
        public string senderName = "";

        public Mail_Content() { }
    }
}
