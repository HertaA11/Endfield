using Campofinale.Resource.Json;

namespace Campofinale.Resource.Table
{
    [TableCfgType("TableCfg/ActivityWeeklyTaskTable.json", LoadPriority.LOW)]
    public class ActivityWeeklyTaskTable : TableCfgResource
    {
        public string activityId;
        public string taskId;
    }
}
