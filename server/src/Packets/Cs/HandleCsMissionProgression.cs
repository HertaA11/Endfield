using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs;

public static class HandleCsMissionProgression
{
    private static void Invalid(Player session, Packet packet) => session.Send(ScMsgId.ScNtfErrorCode,
        new ScNtfErrorCode { ErrorCode = (int)CODE.ErrCommonParamInvalid }, packet.csHead.UpSeqid);

    [Server.Handler(CsMsgId.CsAcceptMission)]
    public static void Accept(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsAcceptMission>();
        if (!session.missionSystem.AcceptMission(request.MissionId, packet.csHead.UpSeqid)) Invalid(session, packet);
    }

    [Server.Handler(CsMsgId.CsFailMission)]
    public static void Fail(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsFailMission>();
        if (!session.missionSystem.FailMission(request.MissionId, packet.csHead.UpSeqid)) Invalid(session, packet);
    }

    [Server.Handler(CsMsgId.CsMissionClientTriggerDone)]
    public static void ClientTrigger(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsMissionClientTriggerDone>();
        if (!session.missionSystem.AdvanceTrackedQuestStep(request.MissionId, request.SceneName,
            request.AreaId, packet.csHead.UpSeqid)) Invalid(session, packet);
    }

    [Server.Handler(CsMsgId.CsCompleteGuideGroup)]
    public static void Guide(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsCompleteGuideGroup>();
        if (!session.missionSystem.MarkGuideGroupCompleted(request.GuideGroupId, sequence: packet.csHead.UpSeqid))
        {
            Invalid(session, packet);
            return;
        }
        session.Send(ScMsgId.ScCompleteGuideGroup,
            new ScCompleteGuideGroup { GuideGroupId = request.GuideGroupId }, packet.csHead.UpSeqid);
    }

    [Server.Handler(CsMsgId.CsCompleteGuideGroupKeyStep)]
    public static void GuideKeyStep(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsCompleteGuideGroupKeyStep>();
        if (!session.missionSystem.MarkGuideGroupCompleted(request.GuideGroupId, keyStep: true,
            sequence: packet.csHead.UpSeqid))
        {
            Invalid(session, packet);
            return;
        }
        session.Send(ScMsgId.ScCompleteGuideGroupKeyStep,
            new ScCompleteGuideGroupKeyStep { GuideGroupId = request.GuideGroupId }, packet.csHead.UpSeqid);
    }
}
