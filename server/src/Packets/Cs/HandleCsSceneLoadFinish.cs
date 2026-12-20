using Campofinale.Game;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;
using static Campofinale.Resource.ResourceManager;

namespace Campofinale.Packets.Cs
{
    public class HandleCsSceneLoadFinish
    {
        [Server.Handler(CsMsgId.CsSceneLoadFinish)]
        public static void HandleSceneFinish(Player session, CsMsgId cmdId, Packet packet)
        {
            CsSceneLoadFinish req = packet.DecodeBody<CsSceneLoadFinish>();
            if (session.sceneLoadState != Player.SceneLoadState.Loading || req.SceneNumId != session.curSceneNumId)
            {
                return;
            }

            if (session.IsStoryMode && session.curSceneNumId == HandleCsSceneSetLevelScriptActive.OpeningSceneId)
            {
                var scene = session.sceneManager.GetCurScene();
                // A new client-side scene starts with inactive script instances.
                // Activation and running are runtime states, not resume checkpoints.
                scene.activeScripts.Clear();
                foreach (var script in scene.scripts)
                {
                    if (script.state is (int)LevelScriptState.Active or (int)LevelScriptState.Running)
                        script.state = (int)LevelScriptState.Enabled;
                }
            }
            session.Send(new PacketScSelfSceneInfo(session, SelfInfoReasonType.SlrEnterScene));
            session.sceneManager.LoadCurrentTeamEntities();
            session.sceneManager.LoadCurrent();
            
            if (session.curSceneNumId == GameConstants.SceneIdSpaceship)
            {
                session.Send(new PacketScSyncGameMode(session, "spaceship"));
            }
            else
            {
                
                if (session.currentDungeon != null && session.curSceneNumId==GetSceneNumIdFromLevelData(session.currentDungeon.table.sceneId))
                {
                    session.Send(new PacketScSyncGameMode(session, "dungeon_race"));
                }
                else
                {
                    session.currentDungeon = null;
                    session.Send(new PacketScSyncGameMode(session, ""));
                }
                    
            }
            session.sceneLoadState = Player.SceneLoadState.OK;
        }
    }
}
