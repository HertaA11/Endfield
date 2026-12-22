namespace Campofinale.Resource.Json
{
    //Beyond.Gameplay.MissionRuntimeAsset
    public class MissionRuntimeAsset
    {
        public string missionId;
        public string rewardId;
        public MissionType missionType;
        public string charId;
        public string levelId;
        public Dictionary<string, QuestInfo> questDic;
        public int onMissionAcceptId;
        public int onMissionCompletedId;
        public int onMissionFailedId;
        public List<ResourceManager.LevelScene.LevelData.ParamKeyValue>? properties = new();
        public Dictionary<int, string>? propertyIdToKeyMap = new();

        public class QuestInfo
        {
            public string questId;
            public bool optional;
            public bool autoSucceed;
            public bool autoRestartWhenFailed;
            public int objectiveConditionNum;
            public List<string> prevQuestIdList = new();
            public int flowIndex;
            public string rewardId;
            public List<QuestObjective> objectiveList;

            public class QuestObjective
            {
                public ObjectiveCond condition;

                public class ObjectiveCond
                {
                    public string uniqueId;
                    [Newtonsoft.Json.JsonProperty("$type")]
                    public string conditionType = "";
                    public ConstantIntParameter? _progressToCompare;
                    public ConstantIntParameter? _comparer;
                    public ConstantStringParameter? _areaId;
                    public ConstantStringParameter? _mapId;
                    public ConstantStringParameter? _guideGroupId;
                    public ConstantIntParameter? _completeType;
                }

                public class ConstantStringParameter
                {
                    public string? constValue;
                }

                public class ConstantIntParameter
                {
                    public int? constValue;
                }
            }
        }
        public enum MissionType
        {
            Main = 0,
            Char = 1,
            Factory = 2,
            Bloc = 3,
            Hide = 4,
            Misc = 5,
            Dungeon = 6,
            World = 7,
            WeekRaid = 8,
            FakeMain = 9,
            Side = 10,
            Activity = 11,
        }
    }
}
