using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    internal class HandleCsTrackMission
    {
        [Server.Handler(CsMsgId.CsTrackMission)]
        public static void Handle(Player session, CsMsgId msgId, Packet packet)
        {
            CsTrackMission req = packet.DecodeBody<CsTrackMission>();
            if (!session.missionSystem.TrackMission(req.MissionId, packet.csHead.UpSeqid))
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrMissionTrackNotExist
                }, packet.csHead.UpSeqid);
            }
        }

        [Server.Handler(CsMsgId.CsStopTrackingMission)]
        public static void StopTracking(Player session, CsMsgId msgId, Packet packet)
        {
            if (!session.missionSystem.TrackMission("", packet.csHead.UpSeqid))
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode
                {
                    ErrorCode = (int)CODE.ErrMissionTrackNotExist
                }, packet.csHead.UpSeqid);
        }
    }
}
