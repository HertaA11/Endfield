using Campofinale.Database;
using Campofinale.Packets.Sc;

namespace Campofinale.Game.Inventory
{
    public class InventoryList
    {
        public List<Item> items = new();
        public Dictionary<int, Item> bag = new();
        public int maxBagSize = 30;

        // 内存索引：加速按 guid / id 查找，避免热路径 O(n) 线性扫描
        private Dictionary<ulong, Item> _byGuid = new();
        private Dictionary<string, Item> _byId = new();

        public Player player;
        public InventoryList(Player player)
        {
            this.player = player;
        }
        public enum FindType
        {
            Items,
            FactoryDepots,
            Bag
        }
        public void UpdateInventoryPacket()
        {

        }
        public void UpdateBagInventoryPacket()
        {
            player.Send(new PacketScItemBagScopeSync(this.player, Resource.ItemValuableDepotType.Invalid));
        }
        private void AddToBagAvailableSlot(Item item)
        {
            for (int i = 0; i < maxBagSize; i++)
            {
                if (!bag.ContainsKey(i))
                {
                    bag.Add(i, item);
                    return;
                }
            }
        }
        ///
        ///<summary>Add a item directly to the bag if there is enough space or increment current stack value</summary>
        /// Item must be saved to items collection first, then added to bag
        ///
        public bool AddToBag(Item item)
        {
            // First, check if there's an existing stackable item in bag that can be merged
            Item? existOne = Find(i => i.id == item.id && i.amount < i.GetItemTable().maxStackCount, FindType.Bag);
            if (existOne != null)
            {
                // Found existing stackable item in bag, merge with it
                if (existOne.amount + item.amount > existOne.GetItemTable().maxStackCount)
                {
                    // Stack would overflow, fill existing stack to max and create new stack if possible
                    int max = existOne.GetItemTable().maxStackCount;
                    int toAddInNewSlotAmount = existOne.amount + item.amount - max;
                    item.amount = toAddInNewSlotAmount;
                    if (SlotAvailableInBag())
                    {
                        existOne.amount = max;
                        DatabaseManager.db.UpsertItem(existOne);
                        // Add new item to items collection and bag
                        // Use guid comparison instead of reference comparison for safety
                        Item? existingItem = items.Find(i => i.guid == item.guid);
                        if (existingItem == null)
                        {
                            AddRaw(item);
                        }
                        else
                        {
                            // Use existing item from items collection to ensure consistency
                            item = existingItem;
                        }
                        DatabaseManager.db.UpsertItem(item);
                        AddToBagAvailableSlot(item);
                        UpdateBagInventoryPacket();
                        return true;
                    }
                    else
                    {
                        // Bag is full, cannot add new stack
                        return false;
                    }
                }
                else
                {
                    // Can merge into existing stack
                    existOne.amount += item.amount;
                    DatabaseManager.db.UpsertItem(existOne);
                    UpdateBagInventoryPacket();
                    // Don't add the new item object to items collection since we merged with existing one
                    return true;
                }
            }
            else
            {
                // No existing stackable item in bag, add as new item
                if (bag.Count < maxBagSize)
                {
                    // Ensure item is in items collection before adding to bag
                    // Use guid comparison instead of reference comparison for safety
                    Item? existingItem = items.Find(i => i.guid == item.guid);
                    if (existingItem == null)
                    {
                        AddRaw(item);
                    }
                    else
                    {
                        // Use existing item from items collection to ensure consistency
                        item = existingItem;
                    }
                    DatabaseManager.db.UpsertItem(item);
                    AddToBagAvailableSlot(item);
                    UpdateBagInventoryPacket();
                    return true;
                }
                else
                {
                    return false;
                }
            }
        }
        public bool SlotAvailableInBag()
        {
            bool availableSlot = false;
            for (int i = 0; i < maxBagSize; i++)
            {
                if (!bag.ContainsKey(i))
                {
                    return true;
                }
            }
            return availableSlot;
        }
        public Item FindInAll(Predicate<Item> match)
        {
            var item = items.Find(match);
            if (item != null)
            {
                return item;
            }
            var itemB = bag.Values.ToList().Find(match);
            if (itemB != null)
            {
                return itemB;
            }
            return null;
        }
        public Item? Find(Predicate<Item> match, FindType findType = FindType.Items)
        {
            switch (findType)
            {
                case FindType.Items:
                    var item = items.Find(match);
                    if (item != null)
                    {
                        return item;
                    }
                    break;
                case FindType.FactoryDepots:
                    //TODO
                    break;
                case FindType.Bag:
                    var itemB = bag.Values.ToList().Find(match);
                    if (itemB != null)
                    {
                        return itemB;
                    }
                    break;
            }

            return null;
        }

        /// <summary>按 guid 精确查找（O(1)）。</summary>
        public Item FindByGuid(ulong guid) => _byGuid.TryGetValue(guid, out var item) ? item : null;
        /// <summary>按 id 精确查找（O(1)），返回首个匹配项（与 List.Find 语义一致）。</summary>
        public Item FindById(string id) => _byId.TryGetValue(id, out var item) ? item : null;

        /// <summary>将物品加入列表并维护索引。</summary>
        public void AddRaw(Item item)
        {
            if (item == null) return;
            items.Add(item);
            IndexAdd(item);
        }
        /// <summary>从列表移除物品并维护索引，返回是否移除成功。</summary>
        public bool RemoveRaw(Item item)
        {
            if (item == null) return false;
            if (items.Remove(item))
            {
                IndexRemove(item);
                return true;
            }
            return false;
        }
        /// <summary>重建整个索引（批量加载或直接修改 items 后调用）。</summary>
        public void RebuildIndex()
        {
            _byGuid = new Dictionary<ulong, Item>();
            _byId = new Dictionary<string, Item>();
            foreach (var item in items)
            {
                if (item == null) continue;
                IndexAdd(item);
            }
        }
        private void IndexAdd(Item item)
        {
            _byGuid[item.guid] = item;
            if (!_byId.ContainsKey(item.id)) _byId[item.id] = item;
        }
        private void IndexRemove(Item item)
        {
            if (_byGuid.TryGetValue(item.guid, out var g) && ReferenceEquals(g, item)) _byGuid.Remove(item.guid);
            if (_byId.TryGetValue(item.id, out var i) && ReferenceEquals(i, item)) _byId.Remove(item.id);
        }

        public List<Item> FindAll(Predicate<Item> match, FindType findType = FindType.Items)
        {
            switch (findType)
            {
                case FindType.Items:
                    return items.FindAll(match);
                case FindType.FactoryDepots:
                    //TODO
                    break;
                case FindType.Bag:
                    var itemB = bag.Values.ToList().FindAll(match);
                    return itemB;
            }

            return null;
        }
        ///<summary>
        ///Add an item to the inventory (or increment it's amount if it's not an instance type, else add a new one or add to bag if it's a Factory item
        ///</summary>
        public Item Add(Item item)
        {
            if (item.StorageSpace() == Resource.ItemStorageSpace.BagAndFactoryDepot)
            {
                AddToBag(item);
                return null;
            }
            if (item.InstanceType())
            {
                AddRaw(item);
                DatabaseManager.db.UpsertItem(item);
                return item;
            }
            else
            {
                Item? exist = Find(i => i.id == item.id);
                if (exist != null)
                {
                    exist.amount += item.amount;
                    DatabaseManager.db.UpsertItem(exist);
                    return exist;
                }
                else
                {
                    AddRaw(item);
                    DatabaseManager.db.UpsertItem(item);
                    return item;
                }
            }

        }
        /// <summary>
        /// Get the item amount from all depots
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public int GetItemAmount(string id)
        {
            int amt = 0;
            Item item = Find(i => i.id == id);
            if (item != null)
            {
                amt += item.amount;
            }
            List<Item> bagItems = FindAll(i => i.id == id, FindType.Bag);
            foreach (Item bagItem in bagItems)
            {
                amt += bagItem.amount;
            }

            return amt;
        }
        public void Remove(Item item)
        {
            if (items.Remove(item))
            {
                IndexRemove(item);
                this.player.Send(new PacketScItemBagScopeModify(this.player, item));
                DatabaseManager.db.DeleteItem(item);
            }
            else if (RemoveFromBag(item))
            {
                UpdateBagInventoryPacket();
            }
        }

        private bool RemoveFromBag(Item item)
        {
            for (int i = 0; i < maxBagSize; i++)
            {
                Item bagItem = null;
                if (bag.ContainsKey(i))
                {
                    bagItem = bag[i];
                    if (bagItem.guid == item.guid)
                    {
                        bag.Remove(i);
                        return true;
                    }
                }
            }
            return false;
        }
        /// <summary>
        /// Move item from bag grid to another position
        /// </summary>
        /// <param name="fromGrid"></param>
        /// <param name="toGrid"></param>
        public void MoveBagItem(int fromGrid, int toGrid)
        {
            Item item1 = bag[fromGrid];
            Item item2 = null;
            if (bag.ContainsKey(toGrid))
            {
                item2 = bag[toGrid];
            }
            bag[toGrid] = item1;
            if (item2 != null)
            {
                bag[fromGrid] = item2;
            }
            else
            {
                bag.Remove(fromGrid);
            }
            UpdateBagInventoryPacket();
        }
    }
}
