using Campofinale.Database;
using Campofinale.Protocol;
using Campofinale.Resource;
using Campofinale.Resource.Json;
using Newtonsoft.Json.Linq;
using System.Globalization;

namespace Campofinale.Game.MissionSys;

public class MissionSystem
{
    public Player owner;
    public List<GameMission> missions = new();
    public List<GameQuest> quests = new();
    public string curMission = "e0m0";
    public List<string> completedGuideGroups = new();
    public List<string> completedKeySteps = new();

    public MissionSystem(Player owner) { this.owner = owner; }

    private MissionRuntimeAsset? GetMissionData(string id) =>
        ResourceManager.missionDataTable.Find(mission => mission.missionId == id);

    public MissionRuntimeAsset.QuestInfo? GetQuestData(string id) =>
        ResourceManager.missionDataTable.SelectMany(mission => mission.questDic.Values)
            .FirstOrDefault(quest => quest.questId == id);

    public GameQuest? GetQuestById(string id) => quests.Find(quest => quest.questId == id);

    public ScSyncAllMission ToProto()
    {
        if (!owner.MissionsEnabled)
        {
            var sandbox = new ScSyncAllMission();
            foreach (var mission in ResourceManager.missionDataTable)
            {
                var entry = new Mission
                {
                    MissionId = mission.missionId,
                    MissionState = (int)MissionState.Completed,
                    SucceedId = mission.onMissionCompletedId
                };
                PopulateMissionProperties(entry, mission);
                sandbox.Missions.TryAdd(mission.missionId, entry);
            }
            return sandbox;
        }

        var sync = new ScSyncAllMission { TrackMissionId = curMission };
        foreach (var mission in missions)
        {
            var data = GetMissionData(mission.missionId);
            if (data == null) continue;
            var entry = new Mission
            {
                MissionId = mission.missionId,
                MissionState = (int)mission.state,
                SucceedId = mission.state == MissionState.Completed ? data.onMissionCompletedId : -1
            };
            PopulateMissionProperties(entry, data, mission.variables);
            sync.Missions.TryAdd(mission.missionId, entry);
        }
        foreach (var quest in quests)
        {
            var data = GetQuestData(quest.questId);
            if (data == null || quest.state == QuestState.None) continue;
            sync.CurQuests.TryAdd(quest.questId, BuildQuest(quest, data));
        }
        return sync;
    }

    private static void PopulateMissionProperties(Mission mission, MissionRuntimeAsset data,
        IReadOnlyDictionary<string, int>? variables = null)
    {
        if (data.properties == null || data.propertyIdToKeyMap == null) return;
        foreach (var mapping in data.propertyIdToKeyMap)
        {
            var property = data.properties.Find(entry => entry?.key == mapping.Value);
            if (property?.value?.valueArray == null) continue;
            var parameter = property.ToProto();
            if (parameter == null) continue;
            if (property.value.type == ParamRealType.Int
                && variables != null && variables.TryGetValue(property.key, out int value))
            {
                parameter.ValueIntList.Clear();
                parameter.ValueIntList.Add(value);
            }
            mission.Properties[mapping.Key] = parameter;
        }
    }

    private Quest BuildQuest(GameQuest quest, MissionRuntimeAsset.QuestInfo data)
    {
        var result = new Quest { QuestId = quest.questId, QuestState = (int)quest.state };
        foreach (var objective in data.objectiveList)
        {
            var condition = objective.condition;
            if (string.IsNullOrEmpty(condition?.uniqueId)) continue;
            int value = quest.objectiveValues.GetValueOrDefault(condition.uniqueId);
            result.QuestObjectives.Add(new QuestObjective
            {
                ConditionId = condition.uniqueId,
                IsComplete = quest.state == QuestState.Completed
                    || (quest.objectiveValues.ContainsKey(condition.uniqueId) && IsComplete(condition, value)),
                Values = { { condition.uniqueId, value } }
            });
        }
        return result;
    }

    // Dynamic expressions are deliberately left to the real server event logic.
    private static bool IsComplete(MissionRuntimeAsset.QuestInfo.QuestObjective.ObjectiveCond condition, int value)
    {
        if (IsConditionType(condition, "ReachDestination") || IsConditionType(condition, "CheckGuideGroupComplete"))
            return value >= 1;
        if (condition._progressToCompare?.constValue is not int target
            || condition._comparer?.constValue is not int comparison)
            return false;
        return comparison switch
        {
            0 => value == target,
            1 => value != target,
            2 => value > target,
            3 => value >= target,
            4 => value < target,
            5 => value <= target,
            _ => false
        };
    }

    private MissionData Snapshot() => new()
    {
        roleId = owner.roleId,
        curMission = curMission,
        missions = missions.Select(mission => new GameMission(mission.missionId, mission.state)
        {
            variables = new Dictionary<string, int>(mission.variables ?? new(), StringComparer.Ordinal)
        }).ToList(),
        quests = quests.Select(quest => new GameQuest(quest.questId, quest.state)
        {
            objectiveValues = new Dictionary<string, int>(quest.objectiveValues, StringComparer.Ordinal)
        }).ToList(),
        completedGuideGroups = completedGuideGroups.ToList(),
        completedKeySteps = completedKeySteps.ToList()
    };

    public void Save()
    {
        if (owner.MissionsEnabled || completedGuideGroups.Count > 0 || completedKeySteps.Count > 0)
            DatabaseManager.db.UpsertMissionData(Snapshot());
    }
    public Task SaveAsync() => owner.MissionsEnabled || completedGuideGroups.Count > 0 || completedKeySteps.Count > 0
        ? DatabaseManager.db.UpsertMissionDataAsync(Snapshot()) : Task.CompletedTask;

    public void Load()
    {
        var data = DatabaseManager.db.LoadMissionData(owner.roleId);
        if (data != null)
        {
            missions = data.missions ?? new();
            quests = data.quests ?? new();
            foreach (var quest in quests)
                quest.objectiveValues ??= new(StringComparer.Ordinal);
            foreach (var mission in missions)
                mission.variables ??= new(StringComparer.Ordinal);
            curMission = data.curMission ?? "";
            completedGuideGroups = NormalizeGuideIds(data.completedGuideGroups);
            completedKeySteps = NormalizeGuideIds(data.completedKeySteps);
            if (!string.IsNullOrEmpty(curMission) && !CanTrack(curMission)) curMission = "";
        }
        EnsureInitialized();
    }

    public void EnsureInitialized(string initialMissionId = "e0m0")
    {
        if (!owner.MissionsEnabled || missions.Count != 0 || quests.Count != 0) return;
        if (GetMissionData(initialMissionId) == null) return;
        AddMission(initialMissionId, MissionState.Processing);
        curMission = initialMissionId;
        Save();
    }

    // Keep the package's real e0m0 opening and dependency graph when importing
    // the reference bootstrap API. A lexical first-quest fallback skips branches.
    public void EnsureBootstrap() => EnsureInitialized();

    public bool AcceptMission(string id, ulong sequence = 0)
    {
        if (!owner.MissionsEnabled) return false;
        var mission = missions.Find(entry => entry.missionId == id);
        var data = GetMissionData(id);
        if (mission == null || data == null || mission.state != MissionState.Available) return false;
        mission.state = MissionState.Processing;
        curMission = id;
        var activated = ActivateReadyQuests(data);
        Save();
        owner.Send(ScMsgId.ScMissionStateUpdate, new ScMissionStateUpdate
        {
            MissionId = id, MissionState = (int)mission.state, SucceedId = -1
        }, sequence);
        foreach (var quest in activated) NotifyQuest(quest, data.questDic[quest.questId]);
        owner.Send(ScMsgId.ScTrackMissionChange, new ScTrackMissionChange { MissionId = id });
        return true;
    }

    public bool FailMission(string id, ulong sequence = 0)
    {
        if (!owner.MissionsEnabled) return false;
        var mission = missions.Find(entry => entry.missionId == id);
        var data = GetMissionData(id);
        if (mission == null || data == null || mission.state != MissionState.Processing) return false;
        mission.state = MissionState.Failed;
        if (curMission == id) curMission = "";
        foreach (var quest in quests.Where(quest => data.questDic.ContainsKey(quest.questId)
            && quest.state == QuestState.Processing))
            quest.state = QuestState.Failed;
        Save();
        owner.Send(ScMsgId.ScMissionStateUpdate, new ScMissionStateUpdate
        {
            MissionId = id, MissionState = (int)mission.state, SucceedId = data.onMissionFailedId
        }, sequence);
        owner.Send(ScMsgId.ScTrackMissionChange, new ScTrackMissionChange { MissionId = curMission });
        return true;
    }

    private static bool IsConditionType(MissionRuntimeAsset.QuestInfo.QuestObjective.ObjectiveCond condition, string name) =>
        condition.conditionType?.StartsWith("Beyond.Gameplay." + name + ",", StringComparison.Ordinal) == true;

    // The reference increments an arbitrary tracked objective for every trigger.
    // Only a matching configured destination, backed by the server position, is
    // enough evidence to advance here; server placeholders stay server-owned.
    public bool AdvanceTrackedQuestStep(string missionId, string sceneName, string areaId, ulong sequence = 0)
    {
        if (!owner.MissionsEnabled || missionId != curMission || string.IsNullOrWhiteSpace(areaId)) return false;
        var mission = missions.Find(entry => entry.missionId == missionId && entry.state == MissionState.Processing);
        var data = GetMissionData(missionId);
        var scene = ResourceManager.GetLevelData(owner.curSceneNumId);
        if (mission == null || data == null || scene == null || scene.id != sceneName
            || !IsInsideMissionArea(areaId)) return false;
        foreach (var quest in quests.Where(quest => quest.state == QuestState.Processing
            && data.questDic.ContainsKey(quest.questId)).OrderBy(quest => data.questDic[quest.questId].flowIndex))
        {
            var objective = data.questDic[quest.questId].objectiveList.FirstOrDefault(objective =>
                objective.condition != null && IsConditionType(objective.condition, "ReachDestination")
                && objective.condition._mapId?.constValue == sceneName
                && objective.condition._areaId?.constValue == areaId);
            if (objective != null)
                return SetServerObjectiveValue(quest.questId, objective.condition.uniqueId, 1, sequence);
        }
        return false;
    }

    private bool IsInsideMissionArea(string areaId)
    {
        if (owner.position == null || !float.IsFinite(owner.position.x) || !float.IsFinite(owner.position.y)
            || !float.IsFinite(owner.position.z) || ResourceManager.missionAreaTable?.m_areas == null
            || !ResourceManager.missionAreaTable.m_areas.TryGetValue(owner.curSceneNumId.ToString(CultureInfo.InvariantCulture), out var areas)
            || !areas.TryGetValue(areaId, out var raw) || raw == null) return false;
        var shape = (raw as JToken ?? JToken.FromObject(raw))["shape"];
        var center = shape?["position"];
        if (center == null) return false;
        float dx = owner.position.x - ((float?)center["x"] ?? 0);
        float dy = owner.position.y - ((float?)center["y"] ?? 0);
        float dz = owner.position.z - ((float?)center["z"] ?? 0);
        const float tolerance = 2f;
        if ((int?)shape?["type"] == 2)
        {
            float radius = (float?)shape?["radius"] ?? 0;
            return float.IsFinite(radius) && radius > 0 && dx * dx + dy * dy + dz * dz <= (radius + tolerance) * (radius + tolerance);
        }
        if ((int?)shape?["type"] != 1 || shape?["size"] is not JToken size) return false;
        var angles = shape["eulerAngles"];
        // Only yaw-rotated boxes have a supported authoritative geometry here.
        if (Math.Abs((float?)angles?["x"] ?? 0) > .01f || Math.Abs((float?)angles?["z"] ?? 0) > .01f) return false;
        float yaw = ((float?)angles?["y"] ?? 0) * MathF.PI / 180f;
        float localX = dx * MathF.Cos(yaw) - dz * MathF.Sin(yaw);
        float localZ = dx * MathF.Sin(yaw) + dz * MathF.Cos(yaw);
        return Math.Abs(localX) <= ((float?)size["x"] ?? 0) / 2 + tolerance
            && Math.Abs(dy) <= ((float?)size["y"] ?? 0) / 2 + tolerance
            && Math.Abs(localZ) <= ((float?)size["z"] ?? 0) / 2 + tolerance;
    }

    private static bool IsGuideId(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 256
        && !id.Any(character => char.IsControl(character) || char.IsWhiteSpace(character));

    private static List<string> NormalizeGuideIds(IEnumerable<string>? ids) => (ids ?? Enumerable.Empty<string>())
        .Where(IsGuideId).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).Take(4096).ToList();

    public bool MarkGuideGroupCompleted(string id, bool keyStep = false, ulong sequence = 0)
    {
        if (!IsGuideId(id)) return false;
        var list = keyStep ? completedKeySteps : completedGuideGroups;
        if (!list.Contains(id, StringComparer.Ordinal))
        {
            if (list.Count >= 4096) return false;
            list.Add(id);
            list.Sort(StringComparer.Ordinal);
            Save();
        }
        if (!owner.MissionsEnabled) return true;
        foreach (var quest in quests.Where(quest => quest.state == QuestState.Processing).ToList())
        {
            var data = GetQuestData(quest.questId);
            if (data == null) continue;
            foreach (var objective in data.objectiveList.Where(objective => objective.condition != null
                && IsConditionType(objective.condition, "CheckGuideGroupComplete")
                && objective.condition._guideGroupId?.constValue == id
                && objective.condition._completeType?.constValue == (keyStep ? 1 : 0)).ToList())
                SetServerObjectiveValue(quest.questId, objective.condition.uniqueId, 1, sequence);
        }
        return true;
    }

    public ScSyncAllGuide BuildGuideSync()
    {
        var sync = new ScSyncAllGuide();
        foreach (var id in NormalizeGuideIds(completedGuideGroups))
            sync.GuideGroupList.Add(new GuideGroupInfo { GuideGroupId = id, GuideState = (int)GuideState.Completed });
        sync.CompletedRepeatAcceptGuideGroupList.AddRange(NormalizeGuideIds(completedKeySteps));
        return sync;
    }

    public void AddMission(string id, MissionState state = MissionState.Available, bool notify = false)
    {
        if (!owner.MissionsEnabled) return;
        var data = GetMissionData(id);
        if (data == null || missions.Any(mission => mission.missionId == id)) return;
        missions.Add(new GameMission(id, state));
        foreach (var questData in data.questDic.Values)
            if (GetQuestById(questData.questId) == null)
                quests.Add(new GameQuest(questData.questId, QuestState.None));
        var activated = state == MissionState.Processing ? ActivateReadyQuests(data) : new List<GameQuest>();
        Save();
        if (!notify) return;
        owner.Send(ScMsgId.ScMissionStateUpdate, new ScMissionStateUpdate
        {
            MissionId = id,
            MissionState = (int)state,
            SucceedId = state == MissionState.Completed ? data.onMissionCompletedId : -1
        });
        foreach (var quest in activated) NotifyQuest(quest, data.questDic[quest.questId]);
    }

    private List<GameQuest> ActivateReadyQuests(MissionRuntimeAsset mission)
    {
        var activated = new List<GameQuest>();
        foreach (var data in mission.questDic.Values.OrderBy(quest => quest.flowIndex))
        {
            var quest = GetQuestById(data.questId);
            if (quest == null || quest.state != QuestState.None) continue;
            if ((data.prevQuestIdList ?? new()).Any(previous => GetQuestById(previous)?.state != QuestState.Completed))
                continue;
            quest.state = QuestState.Processing;
            activated.Add(quest);
        }
        return activated;
    }

    public void AddQuest(MissionRuntimeAsset.QuestInfo data, bool notify = false)
    {
        if (!owner.MissionsEnabled) return;
        if (GetQuestById(data.questId) != null) return;
        var quest = new GameQuest(data.questId);
        quests.Add(quest);
        Save();
        if (notify) NotifyQuest(quest, data);
    }

    public void ProcessQuest(string id)
    {
        if (!owner.MissionsEnabled) return;
        var quest = GetQuestById(id);
        var data = GetQuestData(id);
        if (quest == null || data == null || quest.state == QuestState.Completed) return;
        if ((data.prevQuestIdList ?? new()).Any(previous => GetQuestById(previous)?.state != QuestState.Completed)) return;
        quest.state = QuestState.Processing;
        Save();
        NotifyQuest(quest, data);
    }

    public bool SetMissionVariable(string missionId, string key, int value, ulong sequence = 0)
    {
        if (!owner.MissionsEnabled || string.IsNullOrEmpty(key)) return false;
        var mission = missions.Find(entry => entry.missionId == missionId);
        var data = GetMissionData(missionId);
        if (mission == null || data?.propertyIdToKeyMap == null) return false;
        var property = data.properties?.Find(entry => entry?.key == key
            && entry.value?.type == ParamRealType.Int);
        if (property?.value?.valueArray == null) return false;
        int? propertyId = data.propertyIdToKeyMap.Where(entry => entry.Value == key)
            .Select(entry => (int?)entry.Key).FirstOrDefault();
        if (!propertyId.HasValue) return false;
        var parameter = property.ToProto();
        if (parameter == null) return false;
        parameter.ValueIntList.Clear();
        parameter.ValueIntList.Add(value);
        mission.variables ??= new(StringComparer.Ordinal);
        if (mission.variables.GetValueOrDefault(key) == value && mission.variables.ContainsKey(key))
            return true;
        mission.variables[key] = value;
        owner.Send(ScMsgId.ScUpdateMissionProperty, new ScUpdateMissionProperty
        {
            MissionId = missionId,
            Properties = { { propertyId.Value, parameter } }
        }, sequence);
        Save();
        return true;
    }

    public bool SetServerObjectiveValue(string questId, string conditionId, int value, ulong sequence = 0)
    {
        if (!owner.MissionsEnabled) return false;
        var quest = GetQuestById(questId);
        var data = GetQuestData(questId);
        if (quest == null || data == null || quest.state != QuestState.Processing
            || string.IsNullOrEmpty(conditionId) || value < 0)
            return false;
        if (!data.objectiveList.Any(objective => objective.condition?.uniqueId == conditionId))
            return false;
        quest.objectiveValues[conditionId] = value;
        var complete = data.objectiveList.Count > 0 && data.objectiveList.All(objective =>
            objective.condition != null
            && quest.objectiveValues.TryGetValue(objective.condition.uniqueId, out int current)
            && IsComplete(objective.condition, current));
        if (complete)
            CompleteQuest(questId, sequence);
        else
        {
            Save();
            owner.Send(ScMsgId.ScQuestObjectivesUpdate, new ScQuestObjectivesUpdate
            {
                QuestId = questId,
                QuestObjectives = { BuildQuest(quest, data).QuestObjectives }
            }, sequence);
        }
        return true;
    }

    private void NotifyQuest(GameQuest quest, MissionRuntimeAsset.QuestInfo data, ulong sequence = 0)
    {
        owner.Send(ScMsgId.ScQuestObjectivesUpdate, new ScQuestObjectivesUpdate
        {
            QuestId = quest.questId,
            QuestObjectives = { BuildQuest(quest, data).QuestObjectives }
        }, sequence);
        owner.Send(ScMsgId.ScQuestStateUpdate, new ScQuestStateUpdate
        {
            QuestId = quest.questId,
            QuestState = (int)quest.state,
            RoleBaseInfo = owner.GetRoleBaseInfo()
        }, sequence);
    }

    public bool UpdateObjectives(CsUpdateQuestObjective request, ulong sequence)
    {
        var quest = GetQuestById(request.QuestId);
        var data = GetQuestData(request.QuestId);
        if (!owner.MissionsEnabled || quest == null || data == null || quest.state != QuestState.Processing) return false;
        var allowed = data.objectiveList.Select(objective => objective.condition?.uniqueId)
            .OfType<string>().Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var next = new Dictionary<string, int>(quest.objectiveValues, StringComparer.Ordinal);
        foreach (var operation in request.ObjectiveValueOps)
        {
            if (!allowed.Contains(operation.ConditionId) || operation.Value < 0) return false;
            var condition = data.objectiveList.First(objective =>
                objective.condition?.uniqueId == operation.ConditionId).condition;
            // These placeholders are advanced by real server script events,
            // never by accepting an arbitrary client-supplied completion value.
            if (string.IsNullOrEmpty(condition.conditionType)
                || condition.conditionType.Contains("GameConditionServerPlaceHolder", StringComparison.Ordinal)
                || IsConditionType(condition, "ReachDestination")
                || IsConditionType(condition, "CheckGuideGroupComplete"))
                return false;
            long value = operation.IsAdd
                ? (long)next.GetValueOrDefault(operation.ConditionId) + operation.Value
                : operation.Value;
            if (value > int.MaxValue) return false;
            next[operation.ConditionId] = (int)value;
        }
        quest.objectiveValues = next;
        // Zero-valued comparisons still require a real objective update.
        bool complete = request.ObjectiveValueOps.Count > 0 && data.objectiveList.Count > 0
            && data.objectiveList.All(objective => objective.condition != null
                && next.TryGetValue(objective.condition.uniqueId, out int value)
                && IsComplete(objective.condition, value));
        if (complete) CompleteQuest(request.QuestId, sequence);
        else
        {
            Save();
            owner.Send(ScMsgId.ScQuestObjectivesUpdate, new ScQuestObjectivesUpdate
            {
                QuestId = quest.questId,
                QuestObjectives = { BuildQuest(quest, data).QuestObjectives }
            }, sequence);
        }
        return true;
    }

    public void CompleteQuest(string id, ulong sequence = 0)
    {
        if (!owner.MissionsEnabled) return;
        var quest = GetQuestById(id);
        var data = GetQuestData(id);
        if (quest == null || data == null || quest.state != QuestState.Processing) return;
        quest.state = QuestState.Completed;
        var mission = ResourceManager.missionDataTable.Find(entry => entry.questDic.ContainsKey(id));
        var activated = mission == null ? new List<GameQuest>() : ActivateReadyQuests(mission);
        Save();
        NotifyQuest(quest, data, sequence);
        foreach (var next in activated) NotifyQuest(next, mission!.questDic[next.questId], sequence);
        // The real mission event must complete the mission and grant its rewards.
    }

    private bool CanTrack(string id) => missions.Any(mission => mission.missionId == id
        && (mission.state is MissionState.Available or MissionState.Processing)
        && GetMissionData(id) != null);

    public bool TrackMission(string id, ulong sequence = 0)
    {
        if (!owner.MissionsEnabled) return false;
        if (!string.IsNullOrEmpty(id) && !CanTrack(id)) return false;
        curMission = id;
        Save();
        owner.Send(ScMsgId.ScTrackMissionChange, new ScTrackMissionChange { MissionId = curMission }, sequence);
        return true;
    }

    public void CompleteMission(string id)
    {
        if (!owner.MissionsEnabled) return;
        var mission = missions.Find(entry => entry.missionId == id);
        var data = GetMissionData(id);
        if (mission == null || data == null || mission.state == MissionState.Completed) return;
        mission.state = MissionState.Completed;
        if (curMission == id) curMission = "";
        Save();
        owner.Send(ScMsgId.ScMissionStateUpdate, new ScMissionStateUpdate
        {
            MissionId = id,
            MissionState = (int)mission.state,
            SucceedId = data.onMissionCompletedId
        });
        owner.Send(ScMsgId.ScTrackMissionChange, new ScTrackMissionChange { MissionId = curMission });
    }
}
