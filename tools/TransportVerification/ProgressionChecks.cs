using System.Net.Sockets;
using Campofinale;
using Campofinale.Database;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;
using Newtonsoft.Json;
using Google.Protobuf;
using Campofinale.Game;

internal static class ProgressionChecks
{
    private static ConfigFile ReadConfig(string root) => JsonConvert.DeserializeObject<ConfigFile>(
        File.ReadAllText(Path.Combine(root, "run", "server_config.json")))
        ?? throw new InvalidDataException("Missing local configuration.");

    public static void PrepareStoryAccount(string root, string uid)
    {
        var config = ReadConfig(root);
        if (uid != "172000001" || !config.serverOptions.storyModeUids.Contains(uid))
            throw new InvalidOperationException("Only the configured dedicated story account can be provisioned.");
        var database = new Database(config.mongoDatabase.uri, config.mongoDatabase.collection);
        if (database.GetPlayerById(uid) != null)
            throw new InvalidOperationException("This UID already has a player. No existing progress was changed.");
        var account = database.GetAccountByUid(uid);
        bool created = account == null;
        if (created)
        {
            if (database.CreateAccount("local_mock_" + uid, uid).Item2 != 0)
                throw new InvalidOperationException("Unable to create the dedicated story account.");
            account = database.GetAccountByUid(uid);
        }
        if (account?.username != "local_mock_" + uid)
            throw new InvalidOperationException("The requested UID belongs to another account.");
        Console.WriteLine(JsonConvert.SerializeObject(new { uid, created, playerInitialized = false }));
    }

    public static Task Run(string root)
    {
        Environment.CurrentDirectory = Path.Combine(root, "run");
        Server.config = ReadConfig(root);
        ResourceManager.Init(Server.config);
        if (ResourceManager.missingResources) throw new InvalidDataException("Missing client resources.");
        string verificationDatabase = "Campofinale_172_progress_" + Guid.NewGuid().ToString("N");
        DatabaseManager.db = new Database(Server.config.mongoDatabase.uri, verificationDatabase);
        Console.WriteLine("Verification database retained: " + verificationDatabase);

        using var freeSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var free = new Player(freeSocket) { accountId = "91721720000002000", roleId = 739101, curSceneNumId = 87 };
        free.bitsetManager.Load(new());
        Require(!free.MissionsEnabled && !free.IsStoryMode, "existing free accounts keep their original mode");
        var freeMap = (ScSyncAllRoleScene)new PacketScSyncAllRoleScene(free).set_body;
        var expectedAreas = ResourceManager.sceneAreaTable.Values
            .Where(area => ResourceManager.levelDatas.Any(scene => scene.id == area.sceneId))
            .Select(area => (area.sceneId, area.areaId)).ToHashSet();
        var actualAreas = freeMap.UnlockAreaInfo.SelectMany(scene => scene.UnlockAreaId.Select(area => (scene.SceneId, area))).ToHashSet();
        Require(expectedAreas.Count > 0 && actualAreas.SetEquals(expectedAreas),
            "free map sync includes every configured region with its actual scene ID");

        using var storySocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var story = new Player(storySocket) { accountId = "91721720000001000", roleId = 739102, curSceneNumId = 87,
            position = new(), rotation = new() };
        story.teams.Add(new Team { leader = 1 });
        story.bitsetManager.Load(new());
        Require(story.IsStoryMode && story.MissionsEnabled, "only configured story UIDs enable mission progression");
        Require(story.bitsetManager.bitsets[(int)BitsetType.LevelHaveBeen].SequenceEqual(new[] { 87 }),
            "fresh story account visits only the opening scene");
        Require(story.bitsetManager.bitsets[(int)BitsetType.InteractiveActive].Count == 0,
            "fresh story account receives no automatic global teleport activation");
        var storyMap = (ScSyncAllRoleScene)new PacketScSyncAllRoleScene(story).set_body;
        Require(storyMap.UnlockAreaInfo.Where(scene => scene.UnlockAreaId.Count > 0)
            .All(scene => scene.SceneId == "indie_dg002"), "story map excludes unvisited world regions");
        story.missionSystem.Load();
        var initial = story.missionSystem.ToProto();
        Require(initial.TrackMissionId == "e0m0" && initial.Missions.TryGetValue("e0m0", out var opening)
            && opening.MissionState == (int)MissionState.Processing, "story begins with the actual active opening mission");
        Require(initial.CurQuests.TryGetValue("e0m0_q#1", out var first)
            && first.QuestState == (int)QuestState.Processing,
            "the dependency graph selects quest 1 rather than lexicographic quest 10");
        Require(initial.CurQuests.Values.Count(quest => quest.QuestState == (int)QuestState.Processing) == 1,
            "only the opening quest is active before any story events");
        Require(initial.Missions.Values.All(mission => mission.MissionState != (int)MissionState.Completed),
            "story synchronization does not mark unplayed missions as completed");
        story.missionSystem.Save();
        var restored = new Campofinale.Game.MissionSys.MissionSystem(story);
        restored.Load();
        Require(restored.ToProto().ToByteString().Equals(initial.ToByteString()),
            "opening mission and quest state survive reload without duplicate initialization");
        story.BeginSendBatch();
        var openingCondition = ResourceManager.missionDataTable.Find(mission => mission.missionId == "e0m0")!
            .questDic["e0m0_q#1"].objectiveList[0].condition;
        Require(!story.missionSystem.UpdateObjectives(new CsUpdateQuestObjective
        {
            QuestId = "e0m0_q#1",
            ObjectiveValueOps = { new ObjectiveValueOp { ConditionId = openingCondition.uniqueId, Value = 1 } }
        }, 91) && story.missionSystem.GetQuestById("e0m0_q#1")!.state == QuestState.Processing,
            "client values cannot complete the opening server-event placeholder");
        story.missionSystem.CompleteQuest("e0m0_q#1");
        Require(story.missionSystem.GetQuestById("e0m0_q#2")!.state == QuestState.Processing
            && story.missionSystem.GetQuestById("e0m0_q#10")!.state == QuestState.None,
            "a server completion activates the real dependency successor rather than dictionary order");

        var candidate = ResourceManager.missionDataTable.SelectMany(mission => mission.questDic.Values
            .Select(quest => (mission, quest)))
            .First(entry => entry.quest.objectiveList.Count == 1
                && !entry.quest.objectiveList[0].condition.conditionType.Contains("ServerPlaceHolder")
                && entry.quest.objectiveList[0].condition._progressToCompare?.constValue is >= 2 and < 100
                && entry.quest.objectiveList[0].condition._comparer?.constValue == 3);
        using var counterSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var counterPlayer = new Player(counterSocket) { accountId = story.accountId, roleId = 739103,
            position = new(), rotation = new() };
        counterPlayer.teams.Add(new Team { leader = 1 });
        counterPlayer.BeginSendBatch();
        counterPlayer.missionSystem.missions.Add(new(candidate.mission.missionId, MissionState.Processing));
        counterPlayer.missionSystem.quests.Add(new(candidate.quest.questId, QuestState.Processing));
        var counterCondition = candidate.quest.objectiveList[0].condition;
        int target = counterCondition._progressToCompare!.constValue!.Value;
        CsUpdateQuestObjective CounterRequest(string condition, int value, bool add = false) => new()
        {
            QuestId = candidate.quest.questId,
            ObjectiveValueOps = { new ObjectiveValueOp { ConditionId = condition, Value = value, IsAdd = add } }
        };
        Require(!counterPlayer.missionSystem.UpdateObjectives(CounterRequest("__unknown_condition__", 1), 92)
            && counterPlayer.missionSystem.GetQuestById(candidate.quest.questId)!.objectiveValues.Count == 0,
            "unknown objective IDs are rejected without changing persisted progress");
        Require(counterPlayer.missionSystem.UpdateObjectives(CounterRequest(counterCondition.uniqueId, target - 1), 93),
            "a configured objective accepts partial progress below its actual threshold");
        var counterRestored = new Campofinale.Game.MissionSys.MissionSystem(counterPlayer);
        counterRestored.Load();
        Require(counterRestored.GetQuestById(candidate.quest.questId)!.objectiveValues[counterCondition.uniqueId] == target - 1
            && counterRestored.GetQuestById(candidate.quest.questId)!.state == QuestState.Processing,
            "partial objective counters survive reload without completing their quest");
        Require(!counterPlayer.missionSystem.UpdateObjectives(CounterRequest(counterCondition.uniqueId, int.MaxValue, true), 94)
            && !counterPlayer.missionSystem.UpdateObjectives(CounterRequest(counterCondition.uniqueId, -1), 95),
            "overflowing and negative objective operations are rejected");
        Require(counterPlayer.missionSystem.UpdateObjectives(CounterRequest(counterCondition.uniqueId, 1, true), 96)
            && counterPlayer.missionSystem.GetQuestById(candidate.quest.questId)!.state == QuestState.Completed,
            "incremental progress completes a quest only at the resource-defined threshold");
        Console.WriteLine("PASS account-specific map and opening-mission progression");
        return Task.CompletedTask;
    }

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
