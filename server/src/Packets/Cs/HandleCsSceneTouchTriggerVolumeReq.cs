using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    /// <summary>
    /// Acknowledge client trigger-volume enter/leave reports.
    /// This keeps the transport contract intact while the individual
    /// level-script event graph is implemented incrementally.
    /// </summary>
    public static class HandleCsSceneTouchTriggerVolumeReq
    {
        [Server.Handler(CsMsgId.CsSceneTouchTriggerVolumeReq)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsSceneTouchTriggerVolumeReq req = packet.DecodeBody<CsSceneTouchTriggerVolumeReq>();
            bool validScene = req.SceneNumId == session.curSceneNumId;
            var levelData = validScene ? ResourceManager.GetLevelData(req.SceneNumId) : null;
            var scriptData = levelData?.levelData.levelScripts.Find(s => s.scriptId == req.ScriptId);
            bool validVolume = scriptData?.triggerVolumes?.ContainsKey((uint)req.ScriptLocalId) == true;
            int errorCode = validScene && validVolume ? 0 : (int)CODE.ErrCommonParamInvalid;

            // The client uses this response to complete the trigger-volume
            // request. A count of one represents the first enter observation;
            // leave reports clear the role-inside bit and expose count zero.
            int triggerCount = !req.IsLeaveAction && validVolume ? 1 : 0;
            ScSceneTouchTriggerVolumeRsp response = new()
            {
                SceneNumId = req.SceneNumId,
                ScriptId = req.ScriptId,
                ScriptLocalId = req.ScriptLocalId,
                IsLeaveAction = req.IsLeaveAction,
                IsHidden = false,
                TriggerCount = triggerCount,
                ErrorCode = errorCode,
                ErrorDetails = errorCode == 0 ? string.Empty : "Unknown scene trigger volume",
                IsRoleInside = validVolume && !req.IsLeaveAction,
            };
            session.Send(ScMsgId.ScSceneTouchTriggerVolumeRsp, response, packet.csHead.UpSeqid);
        }
    }
}
