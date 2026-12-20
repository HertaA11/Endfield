using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;
using Campofinale.Resource.Table;
using System.Reflection.Metadata;

namespace Campofinale.Packets.Sc
{
    public class PacketScActivitySync : Packet
    {

        public PacketScActivitySync(Player client) {

            ScActivitySync proto = new ScActivitySync()
            {
                Info =
                {
                }
            };
            
            var disabledActivityIds = Server.config?.serverOptions?.disabledActivityIds;
            foreach (ActivityTable activity in ResourceManager.activityTable.Values)
            {
                if (disabledActivityIds?.Contains(activity.id) == true)
                    continue;
                ActivityInfo info = new ActivityInfo()
                {
                    IsEnable = true,
                    Id = activity.id,
                    StartTime = DateTime.UtcNow.ToUnixTimestampMilliseconds() / 1000,
                    EndTime = DateTime.UtcNow.AddDays(20).ToUnixTimestampMilliseconds() / 1000,
                    IsUnlocked = true,
                    Status = 2,
                    Typ = (int)activity.type,
                    Conditions = new(),
                    Data = new()
                    {

                    }
                };
                switch (activity.type)
                {
                    case ActivityType.BeginnerGachaPool:
                    case ActivityType.Basic:
                        info.Data.BaseMultiStage = new();
                        break;
                    case ActivityType.CharacterTrial:
                        info.Data.CharTrial = new();
                        break;
                    case ActivityType.CalendarCheckin:
                        info.Data.CalendarCheckin = new();
                        break;
                    case ActivityType.ScratchOffLottery:
                        info.Data.Lottery = new() { Lottery = new() };
                        break;
                    case ActivityType.ReflowNew:
                        bool oneTimeRewardReceived;
                        lock (client.claimedReflowOneTimeRewards)
                            oneTimeRewardReceived = client.claimedReflowOneTimeRewards.Contains(activity.id);
                        info.Data.ReflowNew = new()
                        {
                            StartTime = info.StartTime,
                            EndTime = info.EndTime,
                            OneTimeRewardReceived = oneTimeRewardReceived,
                            Checkin = new() { LoginDays = 1 }
                        };
                        break;
                    case ActivityType.InviteBack:
                        info.Data.InviteBack = new();
                        break;
                    case ActivityType.Checkin:
                        info.Data.Checkin = new()
                        {
                            LoginDays = 1,

                        };
                        break;
                    case ActivityType.PhotoTaking:
                        info.Data.ConditionalMultiStage = new()
                        {
                            

                        };
                        break;
                    case ActivityType.NormalChallenge:
                        info.Data.GameEntrance = new()
                        {
                            

                        };
                        break;
                    case ActivityType.HighDifficultyChallenge:
                        info.Data.GameEntrance = new()
                        {


                        };
                        break;
                    case ActivityType.WeeklyTask:
                        info.Data.WeeklyTask = new()
                        {
                            CurWeekScore=0

                        };
                        foreach (ActivityWeeklyTaskTable task in ResourceManager.activityWeeklyTaskTable.Values.ToList())
                        {
                            info.Data.WeeklyTask.TaskInfo.Add(new ActivityConditionalStageInfo()
                            {
                                Id = task.taskId,

                            });

                        }
                        info.Data.WeeklyTask.MilestoneInfo.Add(new ActivityWeeklyTaskMilestone()
                        {
                            Id = "activity_weekly_task_1_milestone_1",

                        });
                        info.Data.WeeklyTask.MilestoneInfo.Add(new ActivityWeeklyTaskMilestone()
                        {
                            Id = "activity_weekly_task_1_milestone_2",

                        });
                        info.Data.WeeklyTask.MilestoneInfo.Add(new ActivityWeeklyTaskMilestone()
                        {
                            Id = "activity_weekly_task_1_milestone_3",

                        });
                        info.Data.WeeklyTask.MilestoneInfo.Add(new ActivityWeeklyTaskMilestone()
                        {
                            Id = "activity_weekly_task_1_milestone_4",

                        });
                        info.Data.WeeklyTask.MilestoneInfo.Add(new ActivityWeeklyTaskMilestone()
                        {
                            Id = "activity_weekly_task_1_milestone_5",

                        });
                        break;
                    case ActivityType.Reflow:
                        info.Data.Reflow = new()
                        {
                            StartTime = DateTime.UtcNow.ToUnixTimestampMilliseconds() / 1000,
                            EndTime = DateTime.UtcNow.AddDays(20).ToUnixTimestampMilliseconds() / 1000,

                        };
                        break;
                    default:
                        break;
                }
                proto.Info.Add(info);
            }
            SetData(ScMsgId.ScActivitySync, proto);
        }

    }
}
