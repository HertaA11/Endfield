using Campofinale.Network;
using Campofinale.Protocol;
using Newtonsoft.Json;

namespace Campofinale.Packets.Sc
{
    public class PacketScSyncAllMission : Packet
    {

        public PacketScSyncAllMission(Player client) {

           // ScSyncAllMission RSP = JsonConvert.DeserializeObject<ScSyncAllMission>(File.ReadAllText("Data/Pcap/019_SC_SYNC_ALL_MISSION.json"));
            SetData(ScMsgId.ScSyncAllMission, client.missionSystem.ToProto());
           // SetData(ScMsgId.ScSyncAllMission, RSP);
        }

    }
}
