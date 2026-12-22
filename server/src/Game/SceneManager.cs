using Campofinale.Game.Entities;
using Campofinale.Game.Inventory;
using Campofinale.Packets.Sc;
using Campofinale.Resource;
using Campofinale.Resource.Dynamic;
using Campofinale.Resource.Table;
using MongoDB.Bson.Serialization.Attributes;
using StardustUtils;
using System;
using System.Diagnostics;
using System.Text.Json.Serialization;
using static Campofinale.Resource.Dynamic.SpawnerConfig;
using static Campofinale.Resource.ResourceManager;
using static Campofinale.Resource.ResourceManager.LevelScene.LevelData;
using static Campofinale.Resource.ResourceManager.LevelScene.LevelData.LevelFunctionAreaData;

namespace Campofinale.Game
{
    public class SceneManager
    {
        public List<Scene> scenes = new List<Scene>();
        public Player player;
        public List<Entity> globalEntities = new List<Entity>();
        public SceneManager(Player player)
        {

            this.player = player;

        }
        public void Update()
        {
            Scene current = GetCurScene();
            if (current != null)
            {
                try
                {
                    current.UpdateShowEntities();
                }
                catch (Exception e)
                {
                    Logger.PrintError($"SceneManager.Update error: {e.Message}");
                }
            }

        }
        public Entity GetEntity(ulong guid)
        {
            Scene scene = scenes.Find(s => s.sceneNumId == player.curSceneNumId);
            Entity en = globalEntities.Find(e => e.guid == guid);
            if (en != null)
            {
                return en;
            }
            if (scene != null)
            {
                return scene.GetEntity(guid);
            }

            return null;
        }
        public void LoadCurrentTeamEntities()
        {
            globalEntities.RemoveAll(e => e is EntityCharacter);
            foreach (Char.Character chara in player.GetCurTeam())
            {
                EntityCharacter ch = new(chara.guid, player.roleId);
                globalEntities.Add(ch);
            }
        }
        public void LoadCurrent()
        {
            Scene curscene = GetCurScene();
            string sceneConfigPath = curscene.info().defaultState.exportedSceneConfigPath;
            foreach (Scene scene in scenes.FindAll(s => s.info().defaultState.exportedSceneConfigPath == sceneConfigPath))
            {
                if (scene != null)
                {
                    scene.Load();
                }
            }


        }
        public Scene GetScene(int sceneId)
        {
            return scenes.Find(s => s.sceneNumId == sceneId);
        }
        public Scene GetCurScene()
        {
            return scenes.Find(s => s.sceneNumId == player.curSceneNumId);
        }
        public void SpawnEntity(Entity entity)
        {

            GetCurScene()?.SpawnEntity(entity);
        }
        public void KillEntity(ulong guid, bool killClient = false, int reason = 1)
        {
            Entity entity = GetEntity(guid);
            if (entity != null && entity is not EntityCharacter)
                GetScene(entity.sceneNumId)?.KillEntity(player, entity, killClient, reason);
        }
        public void CreateDrop(Vector3f pos, ResourceManager.RewardTable.ItemBundle bundle)
        {
            ItemTable info = ResourceManager.itemTable[bundle.id];
            Item item = new Item(player.roleId, info.id, bundle.count);
            EntityInteractive drop = new(info.modelKey, player.roleId, pos, new Vector3f(), GetCurScene().sceneNumId)
            {
                type = (ObjectType)5,
                curHp = 100,
                properties =
                {
                    new ParamKeyValue()
                    {
                        key="is_collected",
                        value = new()
                        {
                            type=ParamRealType.Bool,
                            valueArray=new ParamKeyValue.ParamValueAtom[1]
                            {
                                new ParamKeyValue.ParamValueAtom()
                                {


                                }
                            }
                        }
                    },
                    new ParamKeyValue()
                    {
                        key="item_id",
                        value = new()
                        {
                            type=ParamRealType.String,
                            valueArray=new ParamKeyValue.ParamValueAtom[1]
                            {
                                new ParamKeyValue.ParamValueAtom()
                                {

                                    valueString=info.id,
                                }
                            }
                        }
                    },

                }

            };


            drop.properties.Add(new ParamKeyValue()
            {
                key = "count",
                value = new()
                {
                    type = ParamRealType.Int,

                    valueArray = new ParamKeyValue.ParamValueAtom[1]
                    {
                        new ParamKeyValue.ParamValueAtom()
                        {
                            valueBit64=bundle.count
                        }
                    }
                }
            });
            if (item.InstanceType())
            {
                drop.properties.Add(new ParamKeyValue()
                {
                    key = "item_inst",
                    value = new()
                    {
                        type = ParamRealType.String,
                        valueArray = new ParamKeyValue.ParamValueAtom[1]
                        {
                            new ParamKeyValue.ParamValueAtom()
                            {
                                valueString=Newtonsoft.Json.JsonConvert.SerializeObject(item.ToProto().Inst)
                            }
                        }
                    }
                });
            }
            SpawnEntity(drop);
        }
        public ulong GetSceneGuid(int sceneNumId)
        {
            return scenes.Find(s => s.sceneNumId == sceneNumId).guid;
        }
        public void Load()
        {
            foreach (var level in ResourceManager.levelDatas)
            {
                int grade = 1;

                if (scenes.Find(s => s.sceneNumId == level.idNum) == null)
                {
                    // Get domain ID for this scene to set max SubmitEther level
                    string domainId = GetDomainIdForScene(level.idNum);
                    int maxSubmitEtherLevel = player.MissionsEnabled ? 1 : GetMaxSubmitEtherLevelForDomain(domainId);

                    scenes.Add(new Scene()
                    {
                        guid = (ulong)player.random.Next(),
                        ownerId = player.roleId,
                        sceneNumId = level.idNum,
                        grade = grade,
                        submitEtherLevel = maxSubmitEtherLevel, // Set to max level by default
                        submitEtherCount = 0
                    });
                }
            }
            // Update existing scenes to max SubmitEther level if not already set
            foreach (Scene scene in scenes)
            {
                if (player.MissionsEnabled) continue;
                LevelScene sc = ResourceManager.GetLevelData(scene.sceneNumId);
                if (sc == null) continue;

                // Auto-upgrade to max level for existing scenes
                string domainId = GetDomainIdForScene(scene.sceneNumId);
                int maxSubmitEtherLevel = GetMaxSubmitEtherLevelForDomain(domainId);
                if (scene.submitEtherLevel < maxSubmitEtherLevel)
                {
                    scene.submitEtherLevel = maxSubmitEtherLevel;
                }
            }

            List<Scene> Todelete = new();
            foreach (Scene scene in scenes)
            {
                LevelScene sc = ResourceManager.GetLevelData(scene.sceneNumId);
                if (sc == null) Todelete.Add(scene);
            }
            foreach (Scene scene in Todelete)
            {
                scenes.Remove(scene);
            }
        }

        public void UnloadAllByConfigPath(string sceneConfigPath)
        {
            foreach (Scene scene in scenes.FindAll(s => s.info().defaultState.exportedSceneConfigPath == sceneConfigPath))
            {
                if (scene != null)
                {
                    scene.Unload();
                }
            }
        }

        /// <summary>
        /// Gets the domain ID for a given scene by looking up the domainDataTable.
        /// Returns empty string if the scene is not found in any domain.
        /// </summary>
        private string GetDomainIdForScene(int sceneNumId)
        {
            try
            {
                LevelScene levelData = GetLevelData(sceneNumId);
                if (levelData == null) return "";

                DomainDataTable? table = domainDataTable.Values.ToList().Find(c => c.levelGroup.Contains(levelData.id));
                return table?.domainId ?? "";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>
        /// Gets the maximum SubmitEther level for a given domain.
        /// Based on EtherSubmitInfoTable.json:
        /// - map01 (domain_1): max level 18
        /// - map02 (domain_2): max level 8
        /// </summary>
        public static int GetMaxSubmitEtherLevelForDomain(string domainId)
        {
            // Map domain IDs to max levels based on EtherSubmitInfoTable.json
            switch (domainId)
            {
                case "domain_1":
                case "map01":
                    return 18; // map01 max level
                case "domain_2":
                case "map02":
                    return 8; // map02 max level
                default:
                    return 18; // Default to map01 max level
            }
        }
    }
    public class LevelScript
    {
        public ulong scriptId;
        public int state;
        public int stage;
        public Dictionary<string, ScriptProperty> properties = new();
    }
    public class Scene
    {
        private const int VisibilityPacketSize = 5;
        private static readonly string[] AlwaysResidentPatterns =
        {
            "campfire", "teleport", "_tp_", "save_point", "save_group",
            "checkpoint", "repatriate", "dungeon_entry", "barrierwall",
            "blockage", "levelgate", "locked_door", "_edoor", "int_fac_"
        };
        private readonly object entityLock = new();
        private readonly Dictionary<ulong, (EntityMonster Monster, long KilledAt)> respawningMonsters = new();

        public ulong ownerId;
        public ulong guid;
        public int sceneNumId;
        public Dictionary<string, int> collections = new();
        [BsonIgnore, JsonIgnore]
        private readonly List<Entity> entities = new();
        [BsonIgnore, JsonIgnore]
        public List<ulong> activeScripts = new();

        public List<LevelScript> scripts = new();
        public int grade = 1;
        public int submitEtherLevel = 1;
        public int submitEtherCount = 0;

        public int GetCollection(string id)
        {
            if (collections.ContainsKey(id))
            {
                return collections[id];
            }
            return 0;
        }

        public void AddCollection(string id, int amt)
        {
            if (collections.ContainsKey(id))
            {
                collections[id] += amt;
            }
            else
            {
                collections.Add(id, amt);
            }
        }
        public Entity GetEntity(ulong guid)
        {
            lock (entityLock)
                return entities.Find(e => e.guid == guid);
        }

        public bool ContainsEntityId(ulong guid)
        {
            lock (entityLock)
                return respawningMonsters.ContainsKey(guid) || entities.Exists(e => e.guid == guid);
        }

        private static bool UsesDynamicVisibility(Player owner, EntityVisibilitySettings settings)
        {
            return settings?.enabled == true && !owner.MissionsEnabled && owner.currentDungeon == null;
        }

        private static bool IsAlwaysResident(Entity entity)
        {
            if (entity.belongLevelScriptId != 0) return true;
            if (entity is EntityInteractive interactive &&
                interactive.properties.Any(property => property.key == "factory_inst_id")) return true;

            string template = entity switch
            {
                EntityNpc npc => npc.templateId,
                EntityInteractive item => item.templateId,
                _ => null
            };
            return template != null && AlwaysResidentPatterns.Any(
                pattern => template.Contains(pattern, StringComparison.OrdinalIgnoreCase));
        }

        internal void KillEntity(Player owner, Entity entity, bool killClient, int reason)
        {
            lock (entityLock)
            {
                if (!entities.Remove(entity)) return;

                bool dynamicVisibility = UsesDynamicVisibility(owner, Server.config.entityVisibility);
                if (entity is EntityMonster monster)
                {
                    LevelEnemyData data = info().levelData.enemies.Find(e => e.levelLogicId == monster.guid);
                    if (data != null && !data.respawnable)
                    {
                        owner.noSpawnAnymore.Add(monster.guid);
                    }
                    else if (dynamicVisibility && data != null && monster.belongLevelScriptId == 0)
                    {
                        respawningMonsters[monster.guid] = (monster, Environment.TickCount64);
                    }
                }

                if (killClient || (dynamicVisibility && entity.spawned))
                {
                    owner.Send(Protocol.ScMsgId.ScSceneDestroyEntity, new ScSceneDestroyEntity
                    {
                        Id = entity.guid,
                        Reason = reason,
                        SceneNumId = entity.sceneNumId,
                    });
                    if (dynamicVisibility && entity.spawned)
                        owner.Send(new PacketScObjectLeaveView(owner, new List<ulong> { entity.guid }));
                }
                entity.spawned = false;
                entity.OnDie();
            }
        }

        public void Unload()
        {
            lock (entityLock)
            {
                List<ulong> guids = new();
                foreach (Entity entity in entities.Where(e => e is not EntityCharacter && e.spawned))
                {
                    guids.Add(entity.guid);
                    entity.spawned = false;
                }
                entities.Clear();
                respawningMonsters.Clear();
                var owner = GetOwner();
                if (owner != null && guids.Count > 0)
                    owner.Send(new PacketScObjectLeaveView(owner, guids));
            }
        }
        public LevelScene info()
        {
            return ResourceManager.GetLevelData(sceneNumId);
        }
        public void Load()
        {
            lock (entityLock)
                LoadEntities();
        }

        private void LoadEntities()
        {
            if (grade == 0)
            {
                grade = 1;
            }
            Unload();
            LevelScene lv_scene = ResourceManager.GetLevelData(sceneNumId);

            LevelGradeInfo sceneGrade = null;
            LevelGradeTable table = null;
            ResourceManager.levelGradeTable.TryGetValue(lv_scene.id, out table);
            if (table != null)
            {
                sceneGrade = table.grades.Find(g => g.grade == grade);
            }
            if (sceneGrade == null)
            {
                sceneGrade = new()
                {
                    monsterBaseLevel = 1,
                    grade = 1,

                };
            }
            lv_scene.levelData.interactives.ForEach(en =>
            {
                if (GetOwner().noSpawnAnymore.Contains(en.levelLogicId) && sceneNumId != GameConstants.SceneIdBase)
                {
                    return;
                }
                EntityInteractive entity = new(en.entityDataIdKey, ownerId, en.position, en.rotation, sceneNumId, en.levelLogicId)
                {
                    belongLevelScriptId = en.belongLevelScriptId,
                    dependencyGroupId = en.dependencyGroupId,
                    levelLogicId = en.levelLogicId,
                    type = en.entityType,
                    properties = en.properties,
                    componentProperties = en.componentProperties,
                };
                entities.Add(entity);
            });
            lv_scene.levelData.factoryRegions.ForEach(en =>
            {
                if (GetOwner().noSpawnAnymore.Contains(en.levelLogicId) && sceneNumId != GameConstants.SceneIdBase)
                {
                    return;
                }
                EntityInteractive entity = new(en.entityDataIdKey, ownerId, en.position, en.rotation, sceneNumId, en.levelLogicId)
                {
                    belongLevelScriptId = en.belongLevelScriptId,
                    dependencyGroupId = 0,
                    levelLogicId = en.levelLogicId,
                    type = en.entityType,
                };

                entities.Add(entity);
            });
            Player owner = GetOwner();
            lv_scene.levelData.enemies.ForEach(en =>
            {
                if (owner.noSpawnAnymore.Contains(en.levelLogicId)
                    && (sceneNumId != GameConstants.SceneIdBase || UsesDynamicVisibility(owner, Server.config.entityVisibility))) return;

                EntityMonster entity = new(en.entityDataIdKey, sceneGrade.monsterBaseLevel + en.level, ownerId, en.position, en.rotation, sceneNumId, en.levelLogicId)
                {
                    type = en.entityType,
                    belongLevelScriptId = en.belongLevelScriptId,
                    levelLogicId = en.levelLogicId,

                };
                entity.defaultHide = en.defaultHide;
                entities.Add(entity);
            });
            lv_scene.levelData.npcs.ForEach(en =>
            {
                if (en.npcGroupId == null)
                {
                    en.npcGroupId = "";
                }
                if (en.npcGroupId.Contains("chr") && sceneNumId == GameConstants.SceneIdSpaceship) return;
                EntityNpc entity = new(en.entityDataIdKey, ownerId, en.position, en.rotation, sceneNumId, en.levelLogicId)
                {
                    belongLevelScriptId = en.belongLevelScriptId,
                    levelLogicId = en.levelLogicId,
                    type = en.entityType,

                };
                entity.defaultHide = en.defaultHide;
                entities.Add(entity);
            });
            GetOwner().factoryManager.chapters.ForEach(ch =>
            {
                ch.nodes.ForEach(n =>
                {
                    if (n.sceneNumId == sceneNumId)
                    {
                        n.SendEntity(GetOwner(), ch.chapterId);
                    }
                });
            });
            UpdateShowEntities();
        }

        public void SpawnEntity(Entity entity)
        {
            lock (entityLock)
            {
                int index = entities.FindIndex(e => e.guid == entity.guid);
                if (index < 0) entities.Add(entity);
                else entities[index] = entity;

                respawningMonsters.Remove(entity.guid);
                Player owner = GetOwner();
                if (owner == null) return;
                owner.Send(new PacketScObjectEnterView(owner, new List<Entity> { entity }));
                entity.spawned = true;
            }
        }
        public bool GetActiveScript(ulong id)
        {
            LevelScript script = scripts.Find(s => s.scriptId == id);
            if (script != null)
            {
                return script.state > 2;
            }
            else
            {
                return true;
            }
        }

        public void UpdateShowEntities()
        {
            Player owner = GetOwner();
            if (owner == null) return;

            lock (entityLock)
            {
                var settings = Server.config.entityVisibility;
                bool dynamicVisibility = UsesDynamicVisibility(owner, settings);
                float enterRadius = dynamicVisibility && settings.enterRadius > 0 && float.IsFinite(settings.enterRadius)
                    ? settings.enterRadius : 300f;
                float leaveRadius = dynamicVisibility && float.IsFinite(settings.leaveRadius)
                    ? Math.Max(enterRadius + 1f, settings.leaveRadius) : enterRadius + 60f;
                // Neighboring partitions sharing the same map are populated during Load.
                int budget = dynamicVisibility && sceneNumId == owner.curSceneNumId
                    ? Math.Max(1, settings.spawnBudgetPerTick) : int.MaxValue;
                bool wholeScene = sceneNumId == GameConstants.SceneIdBase;
                Vector3f position = owner.position;

                if (dynamicVisibility && respawningMonsters.Count > 0)
                {
                    long now = Environment.TickCount64;
                    foreach (var entry in respawningMonsters.ToArray())
                    {
                        if (now - entry.Value.KilledAt < settings.respawnCooldownMs) continue;
                        EntityMonster monster = entry.Value.Monster;
                        if (!entities.Exists(e => e.guid == monster.guid))
                        {
                            monster.Position = monster.BornPos;
                            monster.Rotation = monster.BornRot;
                            monster.curHp = monster.GetAttribValue(AttributeType.MaxHp);
                            entities.Add(monster);
                        }
                        respawningMonsters.Remove(entry.Key);
                    }
                }

                List<Entity> visibleCandidates = entities.FindAll(e => e is not EntityCharacter);
                List<Entity> toLeave = new();
                if (dynamicVisibility && !wholeScene)
                {
                    foreach (Entity entity in visibleCandidates)
                    {
                        if (!entity.spawned || entity.Position.Distance(position) <= leaveRadius || IsAlwaysResident(entity))
                            continue;
                        toLeave.Add(entity);
                    }
                    foreach (Entity[] chunk in toLeave.Chunk(VisibilityPacketSize))
                    {
                        owner.Send(new PacketScObjectLeaveView(owner, chunk.Select(e => e.guid).ToList()));
                        foreach (Entity entity in chunk)
                            entity.spawned = false;
                    }
                }

                var toSpawn = visibleCandidates
                    .Where(e => !e.spawned && (!e.defaultHide || (dynamicVisibility && e.belongLevelScriptId == 0))
                        && GetActiveScript(e.belongLevelScriptId))
                    .Select(e => (Entity: e, Distance: e.Position.Distance(position)))
                    .Where(candidate => wholeScene || candidate.Distance <= enterRadius)
                    .OrderBy(candidate => candidate.Distance)
                    .Take(budget)
                    .Select(candidate => candidate.Entity)
                    .ToList();

                foreach (Entity[] chunk in toSpawn.Chunk(VisibilityPacketSize))
                {
                    owner.Send(new PacketScObjectEnterView(owner, chunk.ToList()));
                    foreach (Entity entity in chunk)
                        entity.spawned = true;
                }

                if (settings?.debugLog == true && (toSpawn.Count > 0 || toLeave.Count > 0))
                    Logger.Print($"[Visibility] Scene {sceneNumId}: {toSpawn.Count} entered, {toLeave.Count} left");
            }
        }

        public Player GetOwner()
        {
            return Server.GetClientByRoleId(ownerId);
        }
        public void SpawnEnemyByScriptId(ulong id)
        {
            lock (entityLock)
            {
                List<Entity> scriptEntities = entities.FindAll(e => e is not EntityCharacter && e.belongLevelScriptId == id);
                Player owner = GetOwner();
                if (owner == null) return;
                owner.Send(new PacketScObjectEnterView(owner, scriptEntities));
                scriptEntities.ForEach(entity => entity.spawned = true);
            }
        }
        public void SpawnEnemy(ulong v, bool scriptSpawn = false)
        {
            LevelScene lv_scene = ResourceManager.GetLevelData(sceneNumId);
            LevelEnemyData en = lv_scene.levelData.enemies.Find(e => e.levelLogicId == v);
            if (en != null)
            {
                EntityMonster entity = new(en.entityDataIdKey, en.level, ownerId, en.position, en.rotation, sceneNumId, en.levelLogicId)
                {
                    type = en.entityType,
                    belongLevelScriptId = en.belongLevelScriptId,
                    levelLogicId = en.levelLogicId,
                };
                Logger.Print($"Enemy Id {v} found on scene {sceneNumId}:{lv_scene.mapIdStr}");
                SpawnEntity(entity);
            }
            else
            {
                Logger.PrintWarn($"Enemy Id {v} not found on scene {sceneNumId}:{lv_scene.mapIdStr}");
            }
        }
        public void SpawnEnemy(BattleSpawnEnemyActionDetail enemy)
        {
            LevelScene lv_scene = ResourceManager.GetLevelData(sceneNumId);
            LevelEnemyData en = lv_scene.levelData.enemies.Find(e => e.levelLogicId == enemy.SourceId);
            if (en != null)
            {
                EntityMonster entity = new(en.entityDataIdKey, en.level, ownerId, new Vector3f(enemy.Pos), new Vector3f(enemy.Rotation), sceneNumId, en.levelLogicId)
                {
                    type = en.entityType,
                    belongLevelScriptId = en.belongLevelScriptId,
                    levelLogicId = en.levelLogicId,
                };
                Logger.Print($"Enemy Id {en.levelLogicId} found on scene {sceneNumId}:{lv_scene.mapIdStr}, Spawning...");
                SpawnEntity(entity);
            }
            else
            {
                Logger.PrintWarn($"Enemy Id {enemy.SourceId} not found on scene {sceneNumId}:{lv_scene.mapIdStr}");
            }
        }
        public void SpawnWaveEnemy(ulong spawnerId, int waveId)
        {
            LevelScene scene = info();
            LevelSpawnerData data = scene.levelData.spawners.Find(s => s.spawnerId == spawnerId);
            if (data == null)
            {
                Logger.PrintWarn($"Spawner {spawnerId} not found in scene {sceneNumId}");
                return;
            }
            SpawnerConfig config = spawnerConfigs.Find(s => s.configId == data.configId);
            if (config == null || !config.waveMap.TryGetValue(waveId.ToString(), out var wave))
            {
                Logger.PrintWarn($"Wave {waveId} not found for scene {sceneNumId} spawner {spawnerId} ({data.configId})");
                return;
            }
            lock (entityLock)
            {
                foreach (var action in wave.groupMap.Values.SelectMany(group => group.actionMap.Values))
                {
                    EnemyLibraryData enemy = config.enemyLibrary.Find(e => e.key == action.libraryKey);
                    if (enemy == null) continue;
                    entities.Add(new EntityMonster(enemy.enemyId, enemy.enemyLevel, ownerId, action.position, action.rotation, sceneNumId)
                    {
                        belongLevelScriptId = data.belongLevelScriptId
                    });
                }
                Player owner = GetOwner();
                if (owner != null && UsesDynamicVisibility(owner, Server.config.entityVisibility))
                    UpdateShowEntities();
            }
        }


    }
}
