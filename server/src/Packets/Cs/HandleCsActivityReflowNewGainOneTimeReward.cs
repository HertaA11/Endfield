using Campofinale.Network;
using Campofinale.Protocol;
using Campofinale.Resource;
using StardustUtils;

namespace Campofinale.Packets.Cs;

public static class HandleCsActivityReflowNewGainOneTimeReward
{
    [Server.Handler(CsMsgId.CsActivityReflowNewGainOneTimeReward)]
    public static void Handle(Player session, CsMsgId command, Packet packet)
    {
        var request = packet.DecodeBody<CsActivityReflowNewGainOneTimeReward>();
        if (string.IsNullOrEmpty(request.ActivityId)
            || !ResourceManager.activityTable.TryGetValue(request.ActivityId, out var activity)
            || activity == null || activity.type != ActivityType.ReflowNew)
        {
            SendError(session, packet, CODE.ErrActivityNotMatch);
            return;
        }
        if (!ResourceManager.activityReflowTable.TryGetValue(request.ActivityId, out var reflow)
            || reflow == null || reflow.activityId != request.ActivityId
            || string.IsNullOrEmpty(reflow.reflowCfg?.oneTimeRewardId)
            || !ResourceManager.rewardTable.TryGetValue(reflow.reflowCfg.oneTimeRewardId, out var reward)
            || reward == null || reward.rewardId != reflow.reflowCfg.oneTimeRewardId
            || reward.itemBundles == null || reward.itemBundles.Count == 0)
        {
            Logger.PrintWarn($"Missing one-time reflow reward configuration for {request.ActivityId}");
            SendError(session, packet, CODE.ErrActivityConfigNotFound);
            return;
        }

        // Validate the entire configured bundle before any inventory mutation.
        var rewardAmounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bundle in reward.itemBundles)
        {
            if (bundle == null || bundle.count <= 0 || string.IsNullOrEmpty(bundle.id)
                || !ResourceManager.itemTable.TryGetValue(bundle.id, out var itemConfig) || itemConfig == null)
            {
                Logger.PrintWarn($"Invalid item in reflow reward {reward.rewardId}");
                SendError(session, packet, CODE.ErrRewardInValid);
                return;
            }
            long totalAmount = (long)rewardAmounts.GetValueOrDefault(bundle.id) + bundle.count;
            if (totalAmount > int.MaxValue)
            {
                Logger.PrintWarn($"Item count overflow in reflow reward {reward.rewardId}");
                SendError(session, packet, CODE.ErrRewardInValid);
                return;
            }
            rewardAmounts[bundle.id] = (int)totalAmount;
        }

        lock (session.claimedReflowOneTimeRewards)
        {
            bool newClaim = false;
            if (!session.claimedReflowOneTimeRewards.Contains(request.ActivityId))
            {
                foreach (var bundle in rewardAmounts)
                {
                    var existing = session.inventoryManager.items.FindById(bundle.Key);
                    if (ResourceManager.itemTable[bundle.Key].maxStackCount != 1
                        && existing != null && existing.amount > int.MaxValue - bundle.Value)
                    {
                        Logger.PrintWarn($"Inventory count overflow for {bundle.Key} in reflow reward {reward.rewardId}");
                        SendError(session, packet, CODE.ErrRewardInValid);
                        return;
                    }
                }
                foreach (var bundle in rewardAmounts)
                {
                    // AddItem creates one instance for non-stackable templates.
                    bool isInstance = ResourceManager.itemTable[bundle.Key].maxStackCount == 1;
                    int copies = isInstance ? bundle.Value : 1;
                    int amount = isInstance ? 1 : bundle.Value;
                    for (int i = 0; i < copies; i++)
                    {
                        if (session.inventoryManager.AddItem(bundle.Key, amount) == null)
                        {
                            Logger.PrintWarn($"Unable to add {bundle.Key} from reflow reward {reward.rewardId}");
                            SendError(session, packet, CODE.ErrRewardInValid);
                            return;
                        }
                    }
                }
                session.claimedReflowOneTimeRewards.Add(request.ActivityId);
                newClaim = true;
            }
            try
            {
                // A retry after a failed save must persist the existing receipt
                // before success, without granting the inventory a second time.
                session.Save(waitForPlayerData: true);
            }
            catch (Exception error)
            {
                Logger.PrintError($"Failed to save one-time reflow claim for {request.ActivityId}: {error.Message}");
                SendError(session, packet, CODE.ErrDbsaveFailed);
                return;
            }
            if (newClaim)
            {
                Logger.Print($"Player {session.roleId} received one-time reflow reward {reward.rewardId} for {request.ActivityId}");
            }
            session.Send(ScMsgId.ScActivityReflowNewGainOneTimeReward, new ScActivityReflowNewGainOneTimeReward
            {
                ActivityId = request.ActivityId,
                OneTimeRewardReceived = true
            }, packet.csHead.UpSeqid);
        }
    }

    private static void SendError(Player session, Packet request, CODE code)
    {
        session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode { ErrorCode = (int)code }, request.csHead.UpSeqid);
    }
}
