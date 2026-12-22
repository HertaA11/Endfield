using Campofinale.Network;
using Campofinale.Protocol;
using Google.Protobuf;
using System.Net.Sockets;
using Campofinale.Packets.Sc;
using Campofinale.Game.Char;
using Campofinale.Resource;
using Campofinale.Game.Inventory;
using static Campofinale.Resource.ResourceManager;
using Campofinale.Database;
using Campofinale.Game;
using Campofinale.Game.Gacha;
using Campofinale.Game.Spaceship;
using Campofinale.Game.Dungeons;
using Campofinale.Game.Factory;
using Campofinale.Game.MissionSys;
using System.Drawing;
using Campofinale.Game.Adventure;
using static Campofinale.Player;
using StardustUtils;
using Campofinale.Game.BP;
using Campofinale.Game.MapMarks;
using Campofinale.Game.Domain;
using Campofinale.Resource.Table;
namespace Campofinale
{
    public class GuidRandomizer
    {
        public ulong v = 1;
        public List<ulong> usedGuids = new();
        public Random random = new();
        public Player player;
        public GuidRandomizer(Player p)
        {
            this.player = p;
        }
        public ulong Next()
        {
            if (v + 1 >= IdConst.LogicIdSegment)
            {
                v = IdConst.MaxLogicIdBound + 1;
            }
            v++;
            return (ulong)v;
        }

        public ulong NextRand()
        {
            var maxGuid = IdConst.MaxLogicIdBound + 1;

            // 用有限次循环替代递归，避免冲突时栈溢出
            for (int attempt = 0; attempt < 64; attempt++)
            {
                ulong val = (ulong)random.NextInt64((long)maxGuid, (long)IdConst.MaxRuntimeClientId);

                if (val <= v)
                    continue;

                Scene scene = player.sceneManager.GetCurScene();
                if (scene?.ContainsEntityId(val) == true)
                    continue;

                if (usedGuids.Contains(val))
                    continue;

                usedGuids.Add(val);
                return val;
            }

            // 多次冲突后回退到单调递增序列，保证必然返回一个可用值
            return Next();
        }
    }
    public class PlayerSafeZoneInfo
    {
        public int sceneNumId;
        public Vector3f position;
        public Vector3f rotation;
    }

    public class PlayerPersonalData
    {
        public string signature = "Campofinale never dies!!";
        public int userAvatarId = 3;
        public int userAvatarFrameId = 8;
        public int businessCardTopicId = 9;
        public bool businessCardExpandFlag = false;
        public List<ulong> charList = [];
    }

    public class Player
    {
        public List<string> temporanyChatMessages = new(); //Currently chat system support predefined messages..
        public HashSet<int> gameTimeFreezeReasons = new();
        public readonly HashSet<string> claimedReflowOneTimeRewards = new(StringComparer.Ordinal);
        public GuidRandomizer random;
        public Thread receivorThread;
        public Socket socket;
        /// <summary>连接级不可变 ID，用作在线玩家集合的键。</summary>
        public readonly long connectionId;
        private readonly object sendLock = new();
        private readonly ClientTransport transport = new();
        private ulong lastSentDownSequence;
        private readonly AsyncLocal<ulong?> requestSequenceContext = new();
        private ulong latestReceivedSequence;

        internal ulong? CurrentRequestSequence
        {
            get => requestSequenceContext.Value;
            set
            {
                lock (sendLock)
                {
                    requestSequenceContext.Value = value;
                    if (value.HasValue) latestReceivedSequence = Math.Max(latestReceivedSequence, value.Value);
                }
            }
        }

        public void EnableEncryption(byte[] key, byte[] nonce)
        {
            lock (sendLock) transport.Enable(key, nonce);
        }
        /// <summary>每玩家数据库写队列：保证落盘顺序并异步执行，不阻塞接收线程。</summary>
        private readonly PlayerDbWriteQueue _dbQueue = new();
        /// <summary>批量发送缓冲：非 null 时所有 Send 先累积于此，EndSendBatch 时合并为单次 socket 写。</summary>
        private List<byte[]>? sendBatch = null;
        /// <summary>
        /// 1.7.2 NetUtil.MAX_RECEIVE_PACK_BODY_SIZE / MAX_MERGE_PACK_BODY_SIZE。
        /// 客户端按 current_pack_index * 0xC000 重组，非末片必须正好 49152 字节。
        /// </summary>
        private const int MaxPacketChunkSize = 0xC000;
        /// <summary>网络包头固定长度：1 字节 head 长度 + 2 字节 body 长度。</summary>
        private const int PacketHeaderSize = 3;
        private const int ReceiveBodyTimeoutMs = 30_000;
        private const long AutoSaveIntervalMs = 30_000;
        private long nextAutoSaveAt = Environment.TickCount64 + AutoSaveIntervalMs;
        //Data
        public string accountId = "";
        public bool IsStoryMode => Server.config?.serverOptions?.storyModeUids?.Contains(accountId) == true;
        public bool MissionsEnabled => IsStoryMode || Server.config?.serverOptions?.missionsEnabled == true;
        public string nickname = "Endministrator";
        public ulong roleId = 1;
        public Gender gender = Gender.GenFemale;
        public bool roleCreationCompleted;
        public uint level = 20;
        public uint xp = 0;
        public uint worldLevel = 7;
        public uint unlockWorldLevel = 7;
        public long lastSetWorldLevelTs = 0;
        public Vector3f position;
        public Vector3f rotation;
        public Vector3f safeZonePoint; //Don't need to be saved
        public int curSceneNumId;
        public List<Character> chars = new List<Character>();
        // 角色内存索引：加速按 guid / templateId 的查找（原为 O(n) 线性扫描）
        private Dictionary<ulong, Character> charsByGuid = new();
        private Dictionary<string, Character> charsById = new();
        public InventoryManager inventoryManager;
        public SpaceshipManager spaceshipManager;
        public SceneManager sceneManager;
        public GachaManager gachaManager;
        public BitsetManager bitsetManager;
        public FactoryManager factoryManager;
        public MissionSystem missionSystem;
        public AdventureBookManager adventureBookManager;
        public BattlePassManager battlePassManager;
        public MapMarkManager mapMarkManager;
        public DomainDepotManager domainDepotManager;
        public int teamIndex = 0;
        public List<Team> teams = new List<Team>();
        public List<Mail> mails = new List<Mail>();
        public List<int> unlockedSystems = new();
        public List<ulong> noSpawnAnymore = new();
        public long maxDashEnergy = 250;
        public uint curStamina = 10;
        public long nextRecoverTime = 0;
        public long nextDailyReset = 0;
        public Dungeon currentDungeon;
        public PlayerSafeZoneInfo savedSaveZone;
        public PlayerPersonalData personalData = new();
        public byte[] clientSetting = new byte[0];
        /// <summary>体力自然恢复上限。</summary>
        private const uint StaminaNaturalCap = 200;
        /// <summary>体力硬上限（奖励/付费体力可突破自然恢复上限，但不超过此值）。</summary>
        private const uint StaminaHardCap = 999;
        public uint maxStamina
        {
            get
            {
                return StaminaNaturalCap;
            }
        }
        public bool Initialized = false;
        // Serialize commands from the local friend bar with this player's incoming packets.
        internal readonly object PlayerInputLock = new();

        public Player(Socket socket)
        {
            this.random = new(this);
            this.socket = socket;
            connectionId = Server.NextConnectionId();
            // 使用线程安全的 64 位随机源生成 roleId，避免 new Random() 同种子碰撞导致数据冲突
            roleId = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
            bitsetManager = new(this);
            inventoryManager = new(this);
            sceneManager = new(this);
            gachaManager = new(this);
            spaceshipManager = new(this);
            factoryManager = new(this);
            missionSystem = new(this);
            adventureBookManager = new(this);
            battlePassManager = new(this);
            mapMarkManager = new(this);
            domainDepotManager = new(this);
            receivorThread = new Thread(new ThreadStart(Receive));

        }
        public List<Character> GetCurTeam()
        {
            if (!IsValidTeamIndex(teamIndex)) return new();
            return teams[teamIndex].members.Select(GetCharacter).Where(character => character != null).ToList();
        }

        public bool IsValidTeamIndex(int index) => index >= 0 && index < teams.Count && teams[index] != null;

        public bool IsValidTeamMembers(IEnumerable<ulong> memberGuids, ulong leader, bool allowEmpty = false)
        {
            if (memberGuids == null) return false;
            var members = memberGuids.ToList();
            if (members.Count == 0) return allowEmpty && leader == 0;
            return members.Count <= 4 && members.Distinct().Count() == members.Count
                && members.All(guid => guid != 0 && GetCharacter(guid) != null)
                && members.Contains(leader);
        }

        // Repair legacy team references before their GUIDs are exposed by login
        // or scene synchronization. Keep owned characters and their progress intact.
        public bool NormalizeTeams()
        {
            bool changed = false;
            if (teams == null || teams.Count == 0)
            {
                teams = Enumerable.Range(0, 5).Select(_ => new Team()).ToList();
                changed = true;
            }
            if (!IsValidTeamIndex(teamIndex))
            {
                teamIndex = 0;
                changed = true;
            }
            var ownedGuids = chars.Where(character => character != null && character.guid != 0)
                .Select(character => character.guid).ToHashSet();
            for (int index = 0; index < teams.Count; index++)
            {
                if (teams[index] == null)
                {
                    teams[index] = new Team();
                    changed = true;
                }
                var team = teams[index];
                var members = (team.members ?? new()).Where(ownedGuids.Contains).Distinct().Take(4).ToList();
                if (team.members == null || !team.members.SequenceEqual(members))
                {
                    team.members = members;
                    changed = true;
                }
                if (!members.Contains(team.leader) && team.leader != members.FirstOrDefault())
                {
                    team.leader = members.FirstOrDefault();
                    changed = true;
                }
            }
            var current = teams[teamIndex];
            if (current.members.Count == 0)
            {
                string preferredId = gender == Gender.GenMale ? "chr_0002_endminm"
                    : gender == Gender.GenFemale ? "chr_0003_endminf" : "";
                var fallback = chars.FirstOrDefault(character => character != null && character.guid != 0
                        && character.id == preferredId)
                    ?? chars.FirstOrDefault(character => character != null && character.guid != 0);
                if (fallback != null)
                {
                    current.members.Add(fallback.guid);
                    current.leader = fallback.guid;
                    changed = true;
                }
            }
            return changed;
        }
        public bool Load(string accountId)
        {
            this.accountId = accountId;
            PlayerData data = DatabaseManager.db.GetPlayerById(this.accountId);

            if (data != null)
            {
                nickname = data.nickname;
                position = data.position;
                rotation = data.rotation;
                curSceneNumId = data.curSceneNumId;
                teams = data.teams;
                roleId = data.roleId;
                random.v = data.totalGuidCount;
                teamIndex = data.teamIndex;
                if (data.unlockedSystems != null)
                    unlockedSystems = data.unlockedSystems;
                if (data.noSpawnAnymore != null)
                    noSpawnAnymore = data.noSpawnAnymore;
                lock (claimedReflowOneTimeRewards)
                {
                    claimedReflowOneTimeRewards.Clear();
                    if (data.claimedReflowOneTimeRewards != null)
                        claimedReflowOneTimeRewards.UnionWith(data.claimedReflowOneTimeRewards);
                }
                maxDashEnergy = data.maxDashEnergy;
                curStamina = data.curStamina;
                nextRecoverTime = data.nextRecoverTime;
                if (data.clientSetting != null)
                {
                    clientSetting = data.clientSetting;
                }
                roleCreationCompleted = data.roleCreationCompleted;
                if (IsStoryMode)
                    gender = roleCreationCompleted ? data.gender : Gender.GenInvalid;
                else if (data.gender > 0)
                    gender = data.gender;
                level = data.level;
                xp = data.xp;
                worldLevel = data.worldLevel;
                unlockWorldLevel = data.unlockWorldLevel;
                lastSetWorldLevelTs = data.lastSetWorldLevelTs;

                LoadCharacters();
                if (NormalizeTeams())
                    Logger.PrintWarn("Repaired stale team references using this player's owned characters.");
                if (GetCurTeam().Count == 0)
                    throw new InvalidDataException("The saved player has no owned character for its active team.");
                mails = DatabaseManager.db.LoadMails(roleId);
                inventoryManager.Load();
                // Load bag and ensure bag items reference the same Item objects from items.items
                // This prevents data inconsistency where bag items and items.items have different object instances
                if (data.bag != null)
                {
                    inventoryManager.items.bag = new Dictionary<int, Item>();
                    foreach (var bagEntry in data.bag)
                    {
                        int gridIndex = bagEntry.Key;
                        Item bagItem = bagEntry.Value;

                        // Find the corresponding item in items.items by guid
                        // This ensures bag items reference the same Item objects from items.items
                        Item? existingItem = inventoryManager.items.FindByGuid(bagItem.guid);
                        if (existingItem != null)
                        {
                            // Use the item from items.items to ensure consistency
                            inventoryManager.items.bag[gridIndex] = existingItem;
                        }
                        else
                        {
                            // Item not found in items.items, add it
                            // This handles edge cases where bag has items not in items collection
                            Logger.PrintWarn($"[Player.Load] Bag item {bagItem.id} (guid={bagItem.guid}) not found in items.items, adding it");
                            inventoryManager.items.AddRaw(bagItem);
                            DatabaseManager.db.UpsertItem(bagItem);
                            inventoryManager.items.bag[gridIndex] = bagItem;
                        }
                    }
                }
                spaceshipManager.Load();
                if (data.scenes != null)
                {
                    sceneManager.scenes = data.scenes;
                }
                nextDailyReset = data.nextDailyReset;
                bitsetManager.Load(data.bitsets);
                savedSaveZone = data.savedSafeZone;
                personalData = data.personalData;
                if (personalData == null)
                {
                    personalData = new();
                }
            }
            else
            {
                Initialize(); //only if no account found
            }
            missionSystem.Load();
            adventureBookManager.Load();
            sceneManager.Load();
            factoryManager.Load();
            battlePassManager.Load();
            mapMarkManager.Load();
            ValidateEquipmentReferences();
            return (data != null);
        }
        public void LoadCharacters()
        {
            chars = DatabaseManager.db.LoadCharacters(roleId);
            RebuildCharacterIndex();
        }
        /// <summary>
        /// Get the character using the guid *Added in 1.0.7*
        /// </summary>
        /// <param name="guid"></param>
        /// <returns></returns>
        public Character GetCharacter(ulong guid)
        {
            return charsByGuid.TryGetValue(guid, out var c) ? c : null;
        }
        /// <summary>
        /// Get the character using the template id
        /// </summary>
        /// <param name="templateId"></param>
        /// <returns>Character</returns>
        public Character GetCharacter(string templateId)
        {
            return charsById.TryGetValue(templateId, out var c) ? c : null;
        }
        /// <summary>重建角色内存索引（guid / templateId）。在批量加载或直接修改 chars 后调用。</summary>
        public void RebuildCharacterIndex()
        {
            charsByGuid = new Dictionary<ulong, Character>();
            charsById = new Dictionary<string, Character>();
            foreach (var c in chars)
            {
                if (c == null) continue;
                charsByGuid[c.guid] = c;
                if (!charsById.ContainsKey(c.id)) charsById[c.id] = c;
            }
        }
        /// <summary>将单个角色加入索引。</summary>
        public void IndexCharacter(Character c)
        {
            if (c == null) return;
            charsByGuid[c.guid] = c;
            if (!charsById.ContainsKey(c.id)) charsById[c.id] = c;
        }
        /// <summary>将单个角色移出索引。</summary>
        public void UnindexCharacter(Character c)
        {
            if (c == null) return;
            if (charsByGuid.TryGetValue(c.guid, out var g) && ReferenceEquals(g, c)) charsByGuid.Remove(c.guid);
            if (charsById.TryGetValue(c.id, out var i) && ReferenceEquals(i, c)) charsById.Remove(c.id);
        }
        /// <summary>
        /// Add a character with template id if not present in the chars list *Added in 1.1.6*
        /// </summary>
        /// <param name="id"></param>
        public Character AddCharacter(string id, bool notify = false)
        {
            Character chara = GetCharacter(id);
            if (chara == null)
            {
                chara = new Character(roleId, id, 1);
                chars.Add(chara);
                IndexCharacter(chara);
                // Save character to database immediately
                DatabaseManager.db.UpsertCharacter(chara);
                if (notify)
                {
                    Send(new PacketScCharBagAddChar(this, chara));
                }
            }
            return chara;
        }
        /// <summary>
        /// Add a character with template id and level if not present in the chars list *Added in 1.1.6*
        /// </summary>
        /// <param name="id"></param>
        public Character AddCharacter(string id, int level, bool notify = false)
        {
            Character chara = GetCharacter(id);
            if (chara == null)
            {
                chara = new Character(roleId, id, level);
                chars.Add(chara);
                IndexCharacter(chara);
                // Save character to database immediately
                DatabaseManager.db.UpsertCharacter(chara);
                if (notify)
                {
                    Send(new PacketScCharBagAddChar(this, chara));
                    Item weapon = inventoryManager.items.FindByGuid(chara.weaponGuid);
                    if (weapon != null) Send(new PacketScItemBagScopeModify(this, weapon));
                }
            }
            return chara;
        }
        /// <summary>
        /// Remove a character using template id *Added in 1.1.6*
        /// </summary>
        /// <param name="id"></param>
        public void RemoveCharacter(string id)
        {
            Character chara = GetCharacter(id);
            if (chara == null)
            {
                return;
            }
            if (!chars.Any(character => character != chara && character.guid != 0))
            {
                Logger.PrintWarn("Cannot remove the player's last owned character.");
                return;
            }
            chars.Remove(chara);
            UnindexCharacter(chara);
            NormalizeTeams();
            // Delete character from database immediately
            DatabaseManager.db.DeleteCharacter(chara);
            Send(new PacketScCharBagDelChar(this, chara));
        }
        public void ReplaceCharacter(string id, string newId)
        {
            Character chara = GetCharacter(id);
            if (chara == null)
            {
                return;
            }
            chara.id = newId;
            RebuildCharacterIndex();
            Send(new PacketScSyncCharBagInfo(this));
        }
        public void Initialize()
        {
            if (MissionsEnabled)
            {
                chars.Add(new Character(roleId, "chr_0002_endminm", 1));
                missionSystem.AddMission("e0m0", MissionState.Processing);
                if (IsStoryMode)
                {
                    level = 1;
                    xp = 0;
                    worldLevel = 1;
                    unlockWorldLevel = 1;
                    gender = Gender.GenInvalid;
                    var openingMission = ResourceManager.missionDataTable.Find(m => m.missionId == "e0m0")
                        ?? throw new InvalidDataException("The configured story opening mission is missing.");
                    var openingScene = ResourceManager.GetLevelData(openingMission.levelId);
                    if (openingScene.idNum <= 0)
                        throw new InvalidDataException("The story opening scene is missing.");
                    curSceneNumId = openingScene.idNum;
                    position = openingScene.playerInitPos;
                    rotation = openingScene.playerInitRot;
                }
                // missionSystem.GetQuestById("e0m0_q#6").state = QuestState.Processing;
            }
            else
            {
                foreach (var item in ResourceManager.characterTable)
                {
                    chars.Add(new Character(roleId, item.Key, 1));
                }
                UnlockImportantSystems();
            }
            /* if (Server.config.serverOptions.giveAllItems)
             {
                 foreach (var item in itemTable)
                 {
                     if (item.Value.GetStorage() != ItemStorageSpace.BagAndFactoryDepot)
                     {
                         if (item.Value.maxStackCount == -1)
                         {
                             inventoryManager.items.Add(new Item(roleId, item.Value.id, 100000));
                         }
                         else
                         {
                             inventoryManager.items.Add(new Item(roleId, item.Value.id, item.Value.maxStackCount));
                         }
                     }
                 }
             }*/

            RebuildCharacterIndex();

            teams.Add(new Team()
            {
                leader = chars[0].guid,
                members = { chars[0].guid }
            });
            teams.Add(new Team());
            teams.Add(new Team());
            teams.Add(new Team());
            teams.Add(new Team());
            bitsetManager.Load(new Dictionary<int, List<int>>());
            mails.Add(new Mail()
            {
                expireTime = DateTime.UtcNow.AddDays(30).ToUnixTimestampMilliseconds() / 1000,
                guid = random.NextRand(),
                mailSubType = MailSubType.Default,
                mailType = MailType.Mail,
                owner = roleId,
                sendTime = DateTime.UtcNow.ToUnixTimestampMilliseconds() / 1000,

                content = new()
                {
                    content = "Campofinale PS",
                    senderName = "Team Stardust",
                    title = "Campofinale PS"
                },
                rewards = MissionsEnabled ? new() : new()
                {
                    new MailReward("item_gold", 100000),
                    new MailReward("item_diamond", 10000),
                    new MailReward("item_originium_recharge", 10000)
                }
            });
            spaceshipManager.Load();
            // Save newly created characters to database
            foreach (Character c in chars)
            {
                DatabaseManager.db.UpsertCharacter(c);
            }
        }
        public void UnlockImportantSystems()
        {
            foreach (UnlockSystemType type in Enum.GetValues(typeof(UnlockSystemType)))
            {
                unlockedSystems.Add((int)type);
            }
        }
        public void EnterScene()
        {
            if (curSceneNumId == 0)
            {
                EnterScene(Server.config.serverOptions.defaultSceneNumId); //or 101                
            }
            else
            {
                sceneLoadState = SceneLoadState.Loading;
                Send(ScMsgId.ScChangeSceneBeginNotify, new ScChangeSceneBeginNotify() { Position = position.ToProto(), SceneNumId = curSceneNumId });
                Send(new PacketScEnterSceneNotify(this, curSceneNumId));
            }
            if (savedSaveZone == null || savedSaveZone.sceneNumId == 0)
            {
                savedSaveZone = new PlayerSafeZoneInfo()
                {
                    sceneNumId = curSceneNumId,
                    position = this.position,
                    rotation = this.rotation
                };
            }
        }
        public enum SceneLoadState
        {
            OK = 0,
            Loading = 1,

        }
        public SceneLoadState sceneLoadState = 0;


        public void EnterScene(int sceneNumId, Vector3f pos, Vector3f rot, PassThroughData passThroughData = null)
        {
            // if (!LoadFinish) return;
            if (GetLevelData(sceneNumId) != null)
            {
                LevelScene curLvData = GetLevelData(curSceneNumId);
                if (curLvData != null)
                {
                    string sceneConfigPathCur = curLvData.defaultState.exportedSceneConfigPath;
                    string sceneConfigPathNew = GetLevelData(sceneNumId).defaultState.exportedSceneConfigPath;
                    if (sceneConfigPathCur != sceneConfigPathNew)
                    {
                        sceneManager.UnloadAllByConfigPath(sceneConfigPathCur);
                    }
                }
                curSceneNumId = sceneNumId;
                position = pos;
                rotation = rot;
                MarkSceneVisited(sceneNumId);
                sceneLoadState = SceneLoadState.Loading;
                Send(ScMsgId.ScChangeSceneBeginNotify, new ScChangeSceneBeginNotify() { Position = position.ToProto(), SceneNumId = sceneNumId });
                Send(new PacketScEnterSceneNotify(this, sceneNumId, pos, passThroughData));
                //sceneManager.LoadCurrent();
            }
            else
            {
                Logger.PrintError($"Scene {sceneNumId} not found");
            }
        }
        /// <summary>
        /// Seamless Crossing scene is not working, self scene info is not modifying the current scene num id in the client...
        /// </summary>
        /// <param name="sceneNumId"></param>
        public void SeamlessEnterScene(int sceneNumId)
        {
            if (curSceneNumId != sceneNumId && sceneLoadState == SceneLoadState.OK)
            {
                sceneLoadState = SceneLoadState.Loading;
                curSceneNumId = sceneNumId;
                Send(new PacketScSelfSceneInfo(this, SelfInfoReasonType.SlrSeamlesslyEnterScene));
                ScFactoryModifyChapterScene modify = new()
                {
                    ChapterId = GetCurrentChapter(),
                    SceneId = sceneNumId,
                    Tms = DateTime.UtcNow.ToUnixTimestampMilliseconds()
                };
                Send(ScMsgId.ScFactoryModifyChapterScene, modify);
                ScSceneCrossSceneStatus cross = new()
                {
                    ObjId = teams[teamIndex].leader,
                    SceneNumId = curSceneNumId
                };
                Send(ScMsgId.ScSceneCrossSceneStatus, cross);


                sceneManager.LoadCurrentTeamEntities();
                sceneManager.LoadCurrent();
                sceneLoadState = SceneLoadState.OK;
            }
        }
        public void EnterScene(int sceneNumId)
        {
            if (GetLevelData(sceneNumId) != null)
            {
                //sceneManager.UnloadCurrent(true);
                LevelScene curLvData = GetLevelData(curSceneNumId);
                if (curLvData != null)
                {
                    string sceneConfigPathCur = curLvData.defaultState.exportedSceneConfigPath;
                    string sceneConfigPathNew = GetLevelData(sceneNumId).defaultState.exportedSceneConfigPath;
                    if (sceneConfigPathCur != sceneConfigPathNew)
                    {
                        sceneManager.UnloadAllByConfigPath(sceneConfigPathCur);
                    }
                }

                curSceneNumId = sceneNumId;
                position = GetLevelData(sceneNumId).playerInitPos;
                rotation = GetLevelData(sceneNumId).playerInitRot;
                MarkSceneVisited(sceneNumId);
                // sceneManager.LoadCurrent();
                sceneLoadState = SceneLoadState.Loading;
                Send(ScMsgId.ScChangeSceneBeginNotify, new ScChangeSceneBeginNotify() { Position=position.ToProto(),SceneNumId=sceneNumId});
                Send(new PacketScEnterSceneNotify(this, sceneNumId));

            }
            else
            {
                Logger.PrintError($"Scene {sceneNumId} not found");
            }

        }

        private void MarkSceneVisited(int sceneNumId)
        {
            if (!MissionsEnabled || sceneNumId <= 0)
                return;
            int type = (int)BitsetType.LevelHaveBeen;
            if (bitsetManager.bitsets.TryGetValue(type, out var visited) && visited.Contains(sceneNumId))
                return;
            bitsetManager.AddValue(BitsetType.LevelHaveBeen, sceneNumId);
            if (Initialized)
            {
                Send(new PacketScSyncAllBitset(this));
                Send(new PacketScSyncAllRoleScene(this));
            }
        }

        public bool SocketConnected(Socket s)
        {
            try
            {
                return !((s.Poll(1000, SelectMode.SelectRead) && (s.Available == 0)) || !s.Connected);
            }
            catch (Exception e)
            {
                return false;
            }

        }
        public void Send(Packet packet, ulong seq = 0, uint totalPackCount = 1, uint currentPackIndex = 0)
        {
            SendMessage(packet.cmdId, packet.set_body, seq, totalPackCount, currentPackIndex);
        }
        public void Send(ScMsgId id, IMessage mes, ulong seq = 0, uint totalPackCount = 1, uint currentPackIndex = 0)
        {
            SendMessage((int)id, mes, seq, totalPackCount, currentPackIndex);
        }
        public void Send(Packet packet)
        {
            SendMessage(packet.cmdId, packet.set_body, 0, 1, 0);
        }

        private void SendMessage(int command, IMessage message, ulong sequence, uint totalPackCount, uint currentPackIndex)
        {
            byte[] body = message.ToByteArray();
            bool suppliedFragment = totalPackCount != 1 || currentPackIndex != 0;
            if (suppliedFragment && body.Length > MaxPacketChunkSize)
                throw new InvalidDataException("An explicitly supplied fragment exceeds the 1.7.2 body limit.");
            int fragmentCount = suppliedFragment ? 1 : Math.Max(1, (int)((body.LongLength + MaxPacketChunkSize - 1) / MaxPacketChunkSize));

            lock (sendLock)
            {
                ulong requestAcknowledgement = sequence != 0
                    ? sequence
                    : CurrentRequestSequence ?? latestReceivedSequence;
                CSHead? messageHead = null;
                for (int index = 0; index < fragmentCount; index++)
                {
                    int offset = index * MaxPacketChunkSize;
                    int length = Math.Min(MaxPacketChunkSize, body.Length - offset);
                    byte[] fragment = body.AsSpan(offset, length).ToArray();
                    uint count = suppliedFragment ? totalPackCount : (uint)fragmentCount;
                    uint fragmentIndex = suppliedFragment ? currentPackIndex : (uint)index;
                    ulong acknowledgement = messageHead?.UpSeqid ?? requestAcknowledgement;
                    byte[] frame = fragmentCount == 1 && !suppliedFragment
                        ? Packet.EncodePacket(command, message, acknowledgement, count, fragmentIndex)
                        : Packet.EncodePacket(command, fragment, acknowledgement, count, fragmentIndex);
                    CSHead head = CSHead.Parser.ParseFrom(frame, PacketHeaderSize, frame[0]);
                    if (messageHead == null)
                    {
                        // Packet.seqNext is shared with other sessions and incoming acknowledgements.
                        // Freeze this message's sequence and prevent that shared counter from rolling
                        // this player's next complete message backwards.
                        ulong downSequence = lastSentDownSequence;
                        if (fragmentIndex == 0) downSequence = Math.Max(lastSentDownSequence + 1, head.DownSeqid);
                        else if (downSequence == 0) downSequence = head.DownSeqid;
                        lastSentDownSequence = downSequence;
                        messageHead = head.Clone();
                        messageHead.DownSeqid = downSequence;
                        messageHead.UpSeqid = requestAcknowledgement;
                    }
                    if (head.DownSeqid != messageHead.DownSeqid || head.UpSeqid != messageHead.UpSeqid)
                    {
                        head.DownSeqid = messageHead.DownSeqid;
                        head.UpSeqid = messageHead.UpSeqid;
                        byte[] encodedHead = head.ToByteArray();
                        frame = new byte[PacketHeaderSize + encodedHead.Length + fragment.Length];
                        Packet.PutByte(frame, checked((byte)encodedHead.Length), 0);
                        Packet.PutUInt16(frame, checked((ushort)fragment.Length), 1);
                        encodedHead.CopyTo(frame, PacketHeaderSize);
                        fragment.CopyTo(frame, PacketHeaderSize + encodedHead.Length);
                    }
                    Send(frame);
                }
            }
        }
        /// <summary>
        /// 进入批量发送模式：后续所有 Send 先缓冲到内存，直到 EndSendBatch 才一次性写入 socket。
        /// 用于登录等需要连续发送大量小包的场景，减少 socket 写次数与锁竞争。
        /// </summary>
        public void BeginSendBatch()
        {
            sendBatch ??= new List<byte[]>();
        }

        /// <summary>
        /// 结束批量发送模式，将缓冲的所有包合并为单个字节流一次性发送。
        /// </summary>
        public void EndSendBatch()
        {
            List<byte[]>? batch = sendBatch;
            sendBatch = null;
            if (batch == null || batch.Count == 0)
                return;

            int total = 0;
            foreach (var b in batch)
                total += b.Length;

            byte[] merged = new byte[total];
            int offset = 0;
            foreach (var b in batch)
            {
                Buffer.BlockCopy(b, 0, merged, offset, b.Length);
                offset += b.Length;
            }
            Send(merged);
        }

        public void Send(byte[] data)
        {
            // 批量发送模式：仅缓冲，不立即写 socket
            if (sendBatch != null)
            {
                sendBatch.Add(data);
                return;
            }

            try
            {
                lock (sendLock)
                {
                    data = (byte[])data.Clone();
                    transport.EncryptFrames(data);
                    int totalSent = 0;
                    while (totalSent < data.Length)
                    {
                        int sent = socket.Send(data, totalSent, data.Length - totalSent, SocketFlags.None);
                        if (sent <= 0)
                            throw new SocketException((int)SocketError.ConnectionReset);
                        totalSent += sent;
                    }
                }
            }
            catch (Exception e)
            {
                Disconnect();
            }

        }
        public static byte[] ConcatenateByteArrays(byte[] array1, byte[] array2)
        {
            return array1.Concat(array2).ToArray();
        }

        public void Receive()
        {
            try
            {
                while (SocketConnected(socket))
                {
                    byte[] header = new byte[PacketHeaderSize];
                    if (!ReceiveExactly(socket, header, PacketHeaderSize))
                        break;

                    byte headLength = header[0];
                    ushort bodyLength = Packet.GetUInt16(header, 1);
                    byte[] moreData = new byte[bodyLength + headLength];
                    if (!ReceiveExactly(socket, moreData, moreData.Length, ReceiveBodyTimeoutMs))
                        break;

                    transport.DecryptPayload(moreData);

                    byte[] buffer = ConcatenateByteArrays(header, moreData);
                    Packet packet = Packet.Read(this, buffer);

                    if (Server.config.logOptions.packets && !Server.csMessageToHide.Contains((CsMsgId)packet.csHead.Msgid))
                    {
                        Logger.Print("Received Packet: " + ((CsMsgId)packet.csHead.Msgid).ToString().Pastel(Color.LightCyan) + $" Id: {packet.csHead.Msgid} with {packet.finishedBody.Length} Bytes");
                        if (Server.config.logOptions.packetBodies)
                        {
                            // Try to parse and print as JSON, fallback to hex if parsing fails
                            string bodyStr = PacketBodyParser.TryParsePacketBody((CsMsgId)packet.csHead.Msgid, packet.finishedBody);
                            Logger.Print(bodyStr);
                        }
                        // Logger.Print(BitConverter.ToString(packet.finishedBody).Replace("-", string.Empty).ToLower());
                    }

                    try
                    {
                        lock (PlayerInputLock)
                        {
                            NotifyManager.Notify(this, (CsMsgId)packet.cmdId, packet);
                            long now = Environment.TickCount64;
                            if (Initialized && now >= nextAutoSaveAt)
                            {
                                Save();
                                nextAutoSaveAt = now + AutoSaveIntervalMs;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        Logger.PrintError("Error while notify packet: " + e.Message + ": " + e.StackTrace);
                    }
                }
            }
            catch (SocketException)
            {
                // 连接被对端关闭，属正常断开流程，静默处理
            }
            catch (Exception e)
            {
                Logger.PrintError($"Receive loop error: {e.Message}");
            }
            Disconnect();
        }

        /// <summary>
        /// 从 socket 中循环读取，直到读满 count 个字节（避免 TCP 粘包/半包时读不满）。
        /// 返回 false 表示连接已关闭或对端重置。
        /// </summary>
        private static bool ReceiveExactly(Socket s, byte[] buffer, int count, int timeoutMs = 0)
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            int total = 0;
            int previousTimeout = timeoutMs > 0 ? s.ReceiveTimeout : 0;
            try
            {
                while (total < count)
                {
                    if (timeoutMs > 0)
                    {
                        long remaining = deadline - Environment.TickCount64;
                        if (remaining <= 0) return false;
                        s.ReceiveTimeout = (int)remaining;
                    }
                    int read = s.Receive(buffer, total, count - total, SocketFlags.None);
                    if (read <= 0) return false;
                    total += read;
                }
                return true;
            }
            finally
            {
                if (timeoutMs > 0) s.ReceiveTimeout = previousTimeout;
            }
        }
        public void Kick(CODE code, string optionalMsg = "")
        {
            Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode()
            {
                Details = optionalMsg,
                ErrorCode = (int)code
            });
            Disconnect();
        }
        public void Disconnect()
        {
            lock (PlayerInputLock)
            {
                Commands.FriendChatInput.Close(this);
                FinishDisconnect();
            }
        }
        private void FinishDisconnect()
        {
            Server.clients.TryRemove(this.connectionId, out _);
            if (Initialized)
            {
                if (currentDungeon != null)
                {
                    curSceneNumId = currentDungeon.prevPlayerSceneNumId;
                    position = currentDungeon.prevPlayerPos;
                    rotation = currentDungeon.prevPlayerRot;
                    currentDungeon = null;
                }
                Initialized = false;
                Save();
                // 断开 socket 前等待写队列排空，确保最终落盘完成、数据不丢
                _dbQueue.Dispose();
                Logger.Print($"{nickname} Disconnected");
                socket.Disconnect(false);
            }
        }
        public void Save(bool waitForPlayerData = false)
        {
            // 同步构造全量快照，随后入队落盘；普通保存异步执行，
            // 关键奖励可等待基础数据写入，确保成功应答后重连能读到领取记录。
            PlayerData playerData = BuildPlayerData();
            List<Character> charSnapshot = chars.ToList();
            var playerDataSaved = waitForPlayerData
                ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
                : null;

            lock (mails)
            {
                var mailSnapshot = mails.ToArray();
                _dbQueue.Enqueue(async () =>
                {
                    try
                    {
                        await DatabaseManager.db.UpsertPlayerDataAsync(playerData).ConfigureAwait(false);
                        playerDataSaved?.TrySetResult();
                    }
                    catch (Exception error)
                    {
                        playerDataSaved?.TrySetException(error);
                        throw;
                    }
                    await inventoryManager.SaveAsync().ConfigureAwait(false);
                    await spaceshipManager.SaveAsync().ConfigureAwait(false);
                    await adventureBookManager.SaveAsync().ConfigureAwait(false);
                    await factoryManager.SaveAsync().ConfigureAwait(false);
                    await missionSystem.SaveAsync().ConfigureAwait(false);
                    await mapMarkManager.SaveAsync().ConfigureAwait(false);
                    await DatabaseManager.db.UpsertCharactersAsync(charSnapshot).ConfigureAwait(false);
                    await DatabaseManager.db.UpsertMailsAsync(mailSnapshot).ConfigureAwait(false);
                });
            }
            // Critical reward responses must not precede their saved claim state.
            playerDataSaved?.Task.GetAwaiter().GetResult();
        }

        /// <summary>构造玩家基础数据快照（PlayerData 独立新建 + 集合浅拷贝，避免异步执行期间结构性修改）。</summary>
        private PlayerData BuildPlayerData()
        {
            List<string> claimedReflowRewardSnapshot;
            lock (claimedReflowOneTimeRewards)
                claimedReflowRewardSnapshot = claimedReflowOneTimeRewards.ToList();
            return new PlayerData()
            {
                accountId = accountId,
                curSceneNumId = curSceneNumId,
                level = level,
                nickname = nickname,
                position = position,
                rotation = rotation,
                roleId = roleId,
                teams = teams.Select(team => new Team
                {
                    name = team.name,
                    leader = team.leader,
                    members = team.members.ToList()
                }).ToList(),
                xp = xp,
                worldLevel = worldLevel,
                unlockWorldLevel = unlockWorldLevel,
                lastSetWorldLevelTs = lastSetWorldLevelTs,
                totalGuidCount = random.v,
                teamIndex = teamIndex,
                unlockedSystems = unlockedSystems.ToList(),
                maxDashEnergy = maxDashEnergy,
                curStamina = curStamina,
                nextRecoverTime = nextRecoverTime,
                noSpawnAnymore = noSpawnAnymore.ToList(),
                claimedReflowOneTimeRewards = claimedReflowRewardSnapshot,
                scenes = sceneManager.scenes.ToList(),
                bitsets = new Dictionary<int, List<int>>(bitsetManager.bitsets),
                savedSafeZone = savedSaveZone,
                personalData = personalData,
                gender = gender,
                roleCreationCompleted = roleCreationCompleted,
                bag = new Dictionary<int, Item>(inventoryManager.items.bag),
                nextDailyReset = nextDailyReset,
                clientSetting = clientSetting
            };
        }
        public void AddStamina(uint stamina)
        {
            curStamina += stamina;
            if (curStamina > StaminaHardCap)
            {
                curStamina = StaminaHardCap;
            }
            if (Initialized) Send(new PacketScSyncStamina(this));
        }
        public void Update()
        {
            //Check recover time
            long curtimestamp = DateTime.UtcNow.ToUnixTimestampMilliseconds();
            if (curtimestamp >= nextRecoverTime)
            {
                nextRecoverTime = DateTime.UtcNow.AddMinutes(7).ToUnixTimestampMilliseconds();
                if (curStamina < maxStamina)
                {
                    AddStamina(1);
                }
            }
            if (curtimestamp >= nextDailyReset && adventureBookManager.data != null)
            {
                nextDailyReset = DateTime.UtcNow.GetNextDailyReset().ToUnixTimestampMilliseconds();
                adventureBookManager.DailyReset();
                if (Initialized)
                    this.Send(new PacketScAdventureBookSync(this));
            }
            if (sceneLoadState == 0)
                sceneManager.Update();
            factoryManager.Update();
        }
        public void SaveMails()
        {
            DatabaseManager.db.UpsertMails(mails);
        }
        public void SaveCharacters()
        {
            DatabaseManager.db.UpsertCharacters(chars);
        }

        public void QueueSaveCharacter(Character character) => QueueSaveCharacters(new[] { character });

        public void QueueSaveCharacters(IReadOnlyList<Character> characters)
        {
            var snapshot = characters.ToArray();
            _dbQueue.Enqueue(() => DatabaseManager.db.UpsertCharactersAsync(snapshot));
        }

        public void QueueSaveEquipmentItems(IReadOnlyList<Item> items)
        {
            var snapshot = items.ToArray();
            _dbQueue.Enqueue(() => DatabaseManager.db.UpsertItemsAsync(snapshot));
        }

        public ulong[] DeleteMails(ulong? mailId = null)
        {
            lock (mails)
            {
                var ids = mails.Where(mail => !mailId.HasValue || mail.guid == mailId.Value)
                    .Select(mail => mail.guid).ToArray();
                if (ids.Length == 0) return ids;
                mails.RemoveAll(mail => !mailId.HasValue || mail.guid == mailId.Value);
                ulong owner = roleId;
                _dbQueue.Enqueue(() => DatabaseManager.db.DeleteMailsAsync(owner, ids));
                return ids;
            }
        }

        private void ValidateEquipmentReferences()
        {
            var items = inventoryManager.items;
            var changedCharacters = new List<Character>();
            var changedWeapons = new List<Item>();
            var attachedGems = new HashSet<ulong>();
            foreach (var character in chars)
            {
                character.equipCol ??= new();
                bool changed = false;
                if (character.weaponGuid != 0 &&
                    FindItemType(character.weaponGuid) != ItemValuableDepotType.Weapon)
                {
                    character.weaponGuid = 0;
                    changed = true;
                }
                for (int slot = 0; slot < 4; slot++)
                {
                    if (!character.equipCol.TryGetValue(slot, out ulong guid) ||
                        (guid != 0 && items.FindByGuid(guid) == null))
                    {
                        character.equipCol[slot] = 0;
                        changed = true;
                    }
                }
                if (changed) changedCharacters.Add(character);
            }
            foreach (var item in items.items)
            {
                if (item.attachGemId == 0) continue;
                if (FindItemType(item.guid) == ItemValuableDepotType.Weapon &&
                    FindItemType(item.attachGemId) == ItemValuableDepotType.WeaponGem &&
                    attachedGems.Add(item.attachGemId)) continue;
                item.attachGemId = 0;
                changedWeapons.Add(item);
            }
            if (changedCharacters.Count > 0) QueueSaveCharacters(changedCharacters);
            if (changedWeapons.Count > 0) QueueSaveEquipmentItems(changedWeapons);

            ItemValuableDepotType? FindItemType(ulong guid)
            {
                var item = items.FindByGuid(guid);
                return item != null && itemTable.ContainsKey(item.id) ? item.ItemType : null;
            }
        }

        public void EnterDungeon(string dungeonId, CsEnterDungeon req)
        {
            Dungeon dungeon = new()
            {
                player = this,
                prevPlayerPos = position,
                prevPlayerRot = rotation,
                prevPlayerSceneNumId = curSceneNumId,
                table = ResourceManager.dungeonTable[dungeonId],
                req = req
            };
            this.currentDungeon = dungeon;
            dungeon.Enter();
        }

        public void LeaveDungeon(CsLeaveDungeon req)
        {
            if (currentDungeon != null)
                currentDungeon.Leave();
        }

        public string GetCurrentChapter()
        {
            try
            {
                LevelScene cur = GetLevelData(curSceneNumId);
                if (cur == null || string.IsNullOrEmpty(cur.id) || domainDataTable == null)
                {
                    return "";
                }
                DomainDataTable table = domainDataTable.Values
                    .FirstOrDefault(c => c.levelGroup != null && c.levelGroup.Contains(cur.id));
                return table != null ? table.domainId : "";
            }
            catch (Exception e)
            {
                Logger.PrintWarn($"GetCurrentChapter failed: {e.Message}");
                return "";
            }
        }

        public RoleBaseInfo GetRoleBaseInfo()
        {
            long curtimestamp = DateTime.UtcNow.ToUnixTimestampMilliseconds();
            try
            {
                return new RoleBaseInfo()
                {
                    LeaderCharId = teams[teamIndex].leader,
                    LeaderPosition = position.ToProto(),
                    LeaderRotation = rotation.ToProto(),
                    ServerTs = (ulong)curtimestamp,
                    SceneName = ResourceManager.GetLevelData(curSceneNumId).mapIdStr
                };
            }
            catch (Exception e)
            {

                return new RoleBaseInfo()
                {
                    LeaderCharId = teams[teamIndex].leader,
                    LeaderPosition = position.ToProto(),
                    LeaderRotation = rotation.ToProto(),
                    ServerTs = (ulong)curtimestamp
                };
            }

        }
        /// <summary>
        /// Unlock a system
        /// </summary>
        /// <param name="none"></param>
        public void UnlockSystem(UnlockSystemType t)
        {
            unlockedSystems.Add((int)t);
            Send(ScMsgId.ScUnlockSystem, new ScUnlockSystem()
            {
                UnlockSystemType = (int)t
            });
        }

        public void AddToTeam(int index, ulong guid)
        {
            if (IsValidTeamIndex(index) && GetCharacter(guid) != null
                && teams[index].members.Count < 4 && !teams[index].members.Contains(guid))
            {
                teams[index].members.Add(guid);
                if (!teams[index].members.Contains(teams[index].leader)) teams[index].leader = guid;
                Send(new PacketScCharBagSetTeam(this, teams[index], index));
                if (index == this.teamIndex)
                    Send(new PacketScSelfSceneInfo(this, Resource.SelfInfoReasonType.SlrChangeTeam));
            }

        }

        public void RestTeam()
        {
            GetCurTeam().ForEach(chara =>
            {
                chara.curHp = chara.CalcAttributes()[AttributeType.MaxHp].val;
            });
           
            sceneManager.LoadCurrentTeamEntities();
            Send(new PacketScSelfSceneInfo(this, SelfInfoReasonType.SlrReviveDead));
            Send(new PacketScSelfSceneInfo(this, SelfInfoReasonType.SlrReviveRest));
            GetCurTeam().ForEach(chara =>
            {
                ScCharSyncStatus state = new ScCharSyncStatus()
                {
                    Objid = chara.guid,
                    IsDead = chara.curHp < 1,
                    BattleInfo = new()
                    {
                        Hp = chara.curHp,
                        Ultimatesp = chara.ultimateSp
                    }
                };
                Send(ScMsgId.ScCharSyncStatus, state);
                Send(ScMsgId.ScSceneRevival, new ScSceneRevival()
                {
                    
                });
            });
        }
    }
}
