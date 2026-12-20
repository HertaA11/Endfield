namespace Campofinale.Resource.Table;

[TableCfgType("TableCfg/ActivityReflowTable.json", LoadPriority.LOW)]
public class ActivityReflowTable : TableCfgResource
{
    public string activityId = "";
    public ReflowConfig reflowCfg = new();

    public class ReflowConfig
    {
        public string oneTimeRewardId = "";
    }
}
