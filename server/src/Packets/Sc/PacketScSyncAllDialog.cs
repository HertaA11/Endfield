using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;
using StardustUtils;

namespace Campofinale.Packets.Sc
{
    public class PacketScSyncAllDialog : Packet
    {
        public PacketScSyncAllDialog(Player player) {
            ScSyncAllDialog dialogues = new()
            {

            };
            foreach (var item in ResourceManager.dialogIdTable.dialogStrToNum)
            {
                try
                {
                    dialogues.DialogList.Add(new Dialog()
                    {
                        DialogId = item.Value,

                    });
                }
                catch (Exception ex)
                {
                    Logger.PrintWarn($"PacketScSyncAllDialog: failed to add dialog {item.Key}: {ex.Message}");
                }

            }

            SetData(ScMsgId.ScSyncAllDialog, dialogues);
        }
    }
}
