using Campofinale.Game.Char;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;

namespace Campofinale.Packets.Cs
{
    public class HandleCsSceneRevival
    {
        [Server.Handler(CsMsgId.CsSceneRevival)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            if (session.sceneLoadState != Player.SceneLoadState.OK || session.sceneManager.GetCurScene() == null)
                return;

            List<Character> team = session.GetCurTeam();
            HashSet<ulong> revivedIds = new();
            foreach (Character character in team)
            {
                if (character.curHp >= 1) continue;
                double maxHp = character.CalcAttributes()[AttributeType.MaxHp].val;
                character.curHp = maxHp * 0.5;
                revivedIds.Add(character.guid);
            }

            foreach (Character character in team)
            {
                session.Send(ScMsgId.ScCharSyncStatus, new ScCharSyncStatus
                {
                    Objid = character.guid,
                    IsDead = character.curHp < 1,
                    BattleInfo = new() { Hp = character.curHp, Ultimatesp = character.ultimateSp }
                });
            }

            session.sceneManager.LoadCurrentTeamEntities();
            var selfScenePacket = new PacketScSelfSceneInfo(session, SelfInfoReasonType.SlrReviveDead);
            session.Send(selfScenePacket);
            session.Send(ScMsgId.ScSceneRevival, new ScSceneRevival(), packet.csHead.UpSeqid);

            if (revivedIds.Count > 0)
            {
                var selfScene = (ScSelfSceneInfo)selfScenePacket.set_body;
                // Reuse the character snapshots so both packets carry the same skill instance IDs.
                var enterView = new ScObjectEnterView
                {
                    Detail = new()
                    {
                        CharList = { selfScene.Detail.CharList.Where(character => revivedIds.Contains(character.CommonInfo.Id)) }
                    },
                    HasExtraObject = revivedIds.Count > 1
                };
                session.Send(ScMsgId.ScObjectEnterView, enterView);
                session.SaveCharacters();
            }
        }
    }
}
