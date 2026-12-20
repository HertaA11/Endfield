using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;
using StardustUtils;

namespace Campofinale.Packets.Cs;

public static class HandleCsMissionEventTrigger
{
    [Server.Handler(CsMsgId.CsMissionEventTrigger)]
    public static void Handle(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsMissionEventTrigger>();
        bool active = session.MissionsEnabled && session.missionSystem.missions.Any(mission =>
            mission.missionId == request.MissionId
            && mission.state is MissionState.Available or MissionState.Processing);
        if (!active || string.IsNullOrWhiteSpace(request.EventName) || request.EventName.Length > 256
            || request.EventName.Any(char.IsControl))
        {
            session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
            {
                ErrorCode = (int)CODE.ErrCommonParamInvalid
            }, packet.csHead.UpSeqid);
            return;
        }
        // The protocol response acknowledges delivery. Completing objectives
        // requires an actual server action, which is not supplied by this event.
        Logger.PrintWarn($"Mission event received without configured server actions: {request.MissionId}/{request.EventName}");
        session.Send(ScMsgId.ScMissionEventTrigger, new ScMissionEventTrigger
        {
            MissionId = request.MissionId,
            EventName = request.EventName
        }, packet.csHead.UpSeqid);
    }
}
