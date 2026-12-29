using System.Diagnostics;
using System.Text.Json;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>One item listed by a merchant, with the prices the shop charges and pays (T7.5).</summary>
public sealed class ShopStockEntry
{
    public string ItemId { get; init; } = string.Empty;

    /// <summary>Gold the shop charges; <c>0</c> means the shop does not sell the item.</summary>
    public int BuyPrice { get; init; }

    /// <summary>Gold the shop pays; <c>0</c> means the shop does not buy the item.</summary>
    public int SellPrice { get; init; }
}

/// <summary>
/// One world-flag-gated merchant variant loaded from <c>Data/Shops/shops.json</c> (T23.2). Active variants are
/// merged in data order: removals apply first, then <see cref="Stock"/> replaces or adds entries, and the first
/// active variant with a line supplies <see cref="KeeperLineKey"/>. <see cref="BuyPriceMultiplier"/> scales the
/// base catalogue's buy prices before variant overrides are applied.
/// </summary>
public sealed class ShopVariantDefinition
{
    public string Flag { get; init; } = string.Empty;

    /// <summary>Localization key of the shopkeeper line shown while this variant is active.</summary>
    public string KeeperLineKey { get; init; } = string.Empty;

    /// <summary>Multiplier applied to the base stock's buy prices; <c>1.0</c> means no discount or markup.</summary>
    public float BuyPriceMultiplier { get; init; } = 1f;

    /// <summary>Item ids removed from the base catalogue while this variant is active.</summary>
    public IReadOnlyList<string> RemovedItemIds { get; init; } = Array.Empty<string>();

    /// <summary>Stock entries that replace (by item id) or add to the base catalogue.</summary>
    public IReadOnlyList<ShopStockEntry> Stock { get; init; } = Array.Empty<ShopStockEntry>();
}

/// <summary>
/// Immutable merchant definition loaded from <c>Data/Shops/shops.json</c> (T7.5, T23.2). The stock list doubles as
/// the buy catalogue and the sell-price table, so every item a shop handles has exactly one price pair.
/// </summary>
public sealed class ShopDefinition
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Localization key of the shop title, for example <c>shop.quartermaster.name</c>.</summary>
    public string NameKey { get; init; } = string.Empty;

    /// <summary>NPC that opens this shop, for example <c>Quartermaster</c>; empty when no NPC hosts it.</summary>
    public string NpcId { get; init; } = string.Empty;

    /// <summary>Localization key of the active shopkeeper line; empty means no line is shown (T23.2).</summary>
    public string KeeperLineKey { get; init; } = string.Empty;

    public IReadOnlyList<ShopStockEntry> Stock { get; init; } = Array.Empty<ShopStockEntry>();

    /// <summary>World-flag-gated merchant variants in data order (T23.2).</summary>
    public IReadOnlyList<ShopVariantDefinition> Variants { get; init; } = Array.Empty<ShopVariantDefinition>();

    /// <summary>Offers that rotate one per campfire rest from shops.json, selected by rest count (T26.4).</summary>
    public IReadOnlyList<ShopStockEntry> RotationOffers { get; init; } = Array.Empty<ShopStockEntry>();

    /// <summary>Localization key of the rotating-offer keeper line; empty when the shop has no rotation (T26.4).</summary>
    public string RotationLineKey { get; init; } = string.Empty;

    /// <summary>First stock entry of <paramref name="itemId"/>, matched case-insensitively.</summary>
    public bool TryGetEntry(string itemId, out ShopStockEntry entry)
    {
        for (int i = 0; i < Stock.Count; i++)
        {
            if (string.Equals(Stock[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                entry = Stock[i];
                return true;
            }
        }

        entry = null!;
        return false;
    }
}

/// <summary>
/// Data-driven merchant service (T7.5, T15.6).
/// <para>
/// <see cref="TryBuyItem"/> charges the shop price and stacks the item into the player's
/// <see cref="InventoryComponent"/>; <see cref="TrySellItem"/> pays the sell price and removes the stacks.
/// Every successful call publishes a <see cref="TransactionCompletedEvent"/> for audio and floating-text feedback
/// and never calls another system directly (AGENTS.md event-driven rule). Failed calls change nothing.
/// </para>
/// <para>
/// The service is not an <see cref="ISystem"/>: it runs on UI input only. All lookups use the sparse-set pools and
/// the shop/item dictionaries, so a transaction allocates no gameplay objects while the game is running.
/// </para>
/// </summary>
public sealed class ShopService
{
    public const string ShopsFileName = "shops.json";

    private const string ShopsFolderName = "Shops";

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, ShopDefinition> _shops;
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
    private readonly QuestService? _quests;
    private readonly Dictionary<string, ResolvedShopCache> _resolvedShops = new(StringComparer.OrdinalIgnoreCase);
    private readonly ComponentPool<InventoryComponent> _inventories;

    public ShopService(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, ShopDefinition> shops,
        IReadOnlyDictionary<string, ItemDefinition> items,
        QuestService? quests = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(items);

        _entities = entities;
        _events = events;
        _shops = shops;
        _items = items;
        _quests = quests;
        _inventories = entities.GetPool<InventoryComponent>();
    }

    /// <summary>Loads the shipped shops from <c>{AppContext.BaseDirectory}/Data/Shops/shops.json</c>.</summary>
    public static IReadOnlyDictionary<string, ShopDefinition> LoadShops(Action<string>? warningSink = null)
    {
        return LoadShops(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, ShopsFolderName), warningSink);
    }

    /// <summary>Loads every valid shop from <c>{shopsDirectory}/shops.json</c>; malformed entries are skipped.</summary>
    public static IReadOnlyDictionary<string, ShopDefinition> LoadShops(string shopsDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shopsDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, ShopDefinition> shops = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(shopsDirectory, ShopsFileName);

        if (!File.Exists(path))
        {
            warn($"Shop data file not found: {path}");
            return shops;
        }

        ShopFileDto? file = ReadShopFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return shops;
        }

        if (file?.Shops is null)
        {
            warn(file is null
                ? $"Shop data file is empty or null: {path}"
                : $"Shop data file has no 'shops' array: {path}");

            return shops;
        }

        for (int i = 0; i < file.Shops.Length; i++)
        {
            ShopDefinitionDto? dto = file.Shops[i];

            if (dto is null)
            {
                warn($"Skipping null shop entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateShop(dto, i, path, warn, out ShopDefinition shop))
            {
                continue;
            }

            if (!shops.TryAdd(shop.Id, shop))
            {
                warn($"Skipping duplicate shop '{shop.Id}' in {path}; the first definition wins.");
            }
        }

        return shops;
    }

    /// <summary>Campfire rests counted for the merchant stock rotation (T26.4); zero at the start of a run.</summary>
    public int RestCount { get; private set; }

    /// <summary>Advances the merchant stock rotation by one campfire rest (T26.4).</summary>
    public void AdvanceRest()
    {
        RestCount = RestCount == int.MaxValue ? 0 : RestCount + 1;
        _resolvedShops.Clear();
    }

    /// <summary>Resets the merchant stock rotation for a fresh run or an NG+ cycle (T26.4).</summary>
    public void ResetRotation()
    {
        RestCount = 0;
        _resolvedShops.Clear();
    }

    /// <summary>Shop hosted by an NPC id, or an empty string when the NPC only talks.</summary>
    public string FindShopIdForNpc(string? npcId)
    {
        if (string.IsNullOrWhiteSpace(npcId))
        {
            return string.Empty;
        }

        foreach (KeyValuePair<string, ShopDefinition> pair in _shops)
        {
            if (string.Equals(pair.Value.NpcId, npcId, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value.Id;
            }
        }

        return string.Empty;
    }

    /// <summary>Shop definition by id, matched case-insensitively.</summary>
    public bool TryGetShop(string shopId, out ShopDefinition shop)
    {
        if (string.IsNullOrWhiteSpace(shopId))
        {
            shop = null!;
            return false;
        }

        if (_shops.TryGetValue(shopId, out ShopDefinition? found))
        {
            shop = ResolveShop(found);
            return true;
        }

        shop = null!;
        return false;
    }

    /// <summary>Highest sell price any active shop pays for the item; <c>0</c> when nobody buys it.</summary>
    public int GetSellPrice(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return 0;
        }

        int best = 0;

        foreach (KeyValuePair<string, ShopDefinition> pair in _shops)
        {
            if (TryGetShop(pair.Key, out ShopDefinition shop)
                && shop.TryGetEntry(itemId, out ShopStockEntry entry))
            {
                best = Math.Max(best, Math.Max(entry.SellPrice, 0));
            }
        }

        return best;
    }

    /// <summary>Whether any active shop lists the item for sale.</summary>
    public bool CanBuy(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return false;
        }

        foreach (KeyValuePair<string, ShopDefinition> pair in _shops)
        {
            if (TryGetShop(pair.Key, out ShopDefinition shop)
                && shop.TryGetEntry(itemId, out ShopStockEntry entry)
                && entry.BuyPrice > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the base shop when no variant flag is set, otherwise the cached definition merged from every active
    /// flag variant (T23.2). Recomputes only when the matching variant mask changes, so UI draw calls do not allocate
    /// in steady state.
    /// </summary>
    private ShopDefinition ResolveShop(ShopDefinition source)
    {
        IReadOnlyList<ShopVariantDefinition> variants = source.Variants;
        ulong activeMask = 0;

        if (_quests is not null && variants.Count > 0)
        {
            int bitCount = Math.Min(variants.Count, 62);

            for (int i = 0; i < bitCount; i++)
            {
                if (_quests.HasWorldFlag(variants[i].Flag))
                {
                    activeMask |= 1UL << i;
                }
            }
        }

        int rotationIndex = RotationIndex(source);

        if (activeMask == 0 && rotationIndex < 0)
        {
            return source;
        }

        if (_resolvedShops.TryGetValue(source.Id, out ResolvedShopCache cached)
            && ReferenceEquals(cached.Source, source)
            && cached.ActiveMask == activeMask
            && cached.RotationIndex == rotationIndex)
        {
            return cached.Shop;
        }

        ShopDefinition resolved = BuildResolvedShop(source, activeMask, rotationIndex);
        _resolvedShops[source.Id] = new ResolvedShopCache(source, activeMask, rotationIndex, resolved);
        return resolved;
    }

    private int RotationIndex(ShopDefinition source)
    {
        int offerCount = source.RotationOffers.Count;
        return offerCount <= 0 || RestCount <= 0 ? -1 : (RestCount - 1) % offerCount;
    }

    private static ShopDefinition BuildResolvedShop(ShopDefinition source, ulong activeMask, int rotationIndex)
    {
        IReadOnlyList<ShopVariantDefinition> variants = source.Variants;
        float baseBuyMultiplier = 1f;

        for (int i = 0; i < variants.Count && i < 62; i++)
        {
            if ((activeMask & (1UL << i)) != 0
                && variants[i].BuyPriceMultiplier > 0f
                && variants[i].BuyPriceMultiplier != 1f)
            {
                baseBuyMultiplier *= variants[i].BuyPriceMultiplier;
            }
        }

        List<ShopStockEntry> stock = new(source.Stock.Count);
        IReadOnlyList<ShopStockEntry> baseStock = source.Stock;

        for (int i = 0; i < baseStock.Count; i++)
        {
            ShopStockEntry entry = baseStock[i];
            int buyPrice = entry.BuyPrice;

            if (buyPrice > 0 && baseBuyMultiplier != 1f)
            {
                buyPrice = Math.Max(1, (int)MathF.Round(buyPrice * baseBuyMultiplier));
            }

            stock.Add(new ShopStockEntry
            {
                ItemId = entry.ItemId,
                BuyPrice = buyPrice,
                SellPrice = entry.SellPrice,
            });
        }

        string keeperLineKey = string.Empty;

        for (int i = 0; i < variants.Count && i < 62; i++)
        {
            if ((activeMask & (1UL << i)) == 0)
            {
                continue;
            }

            ShopVariantDefinition variant = variants[i];

            if (keeperLineKey.Length == 0 && !string.IsNullOrWhiteSpace(variant.KeeperLineKey))
            {
                keeperLineKey = variant.KeeperLineKey;
            }

            IReadOnlyList<string> removed = variant.RemovedItemIds;

            for (int r = 0; r < removed.Count; r++)
            {
                string removedId = removed[r];

                for (int s = stock.Count - 1; s >= 0; s--)
                {
                    if (string.Equals(stock[s].ItemId, removedId, StringComparison.OrdinalIgnoreCase))
                    {
                        stock.RemoveAt(s);
                    }
                }
            }

            IReadOnlyList<ShopStockEntry> overrides = variant.Stock;

            for (int s = 0; s < overrides.Count; s++)
            {
                ShopStockEntry entry = overrides[s];
                int existing = -1;

                for (int t = 0; t < stock.Count; t++)
                {
                    if (string.Equals(stock[t].ItemId, entry.ItemId, StringComparison.OrdinalIgnoreCase))
                    {
                        existing = t;
                        break;
                    }
                }

                ShopStockEntry replacement = new()
                {
                    ItemId = entry.ItemId,
                    BuyPrice = entry.BuyPrice,
                    SellPrice = entry.SellPrice,
                };

                if (existing >= 0)
                {
                    stock[existing] = replacement;
                }
                else
                {
                    stock.Add(replacement);
                }
            }
        }

        if (rotationIndex >= 0 && rotationIndex < source.RotationOffers.Count)
        {
            ShopStockEntry rotating = source.RotationOffers[rotationIndex];
            int existing = -1;

            for (int t = 0; t < stock.Count; t++)
            {
                if (string.Equals(stock[t].ItemId, rotating.ItemId, StringComparison.OrdinalIgnoreCase))
                {
                    existing = t;
                    break;
                }
            }

            ShopStockEntry replacement = new()
            {
                ItemId = rotating.ItemId,
                BuyPrice = rotating.BuyPrice,
                SellPrice = rotating.SellPrice,
            };

            if (existing >= 0)
            {
                stock[existing] = replacement;
            }
            else
            {
                stock.Add(replacement);
            }

            if (keeperLineKey.Length == 0 && !string.IsNullOrWhiteSpace(source.RotationLineKey))
            {
                keeperLineKey = source.RotationLineKey;
            }
        }

        return new ShopDefinition
        {
            Id = source.Id,
            NameKey = source.NameKey,
            NpcId = source.NpcId,
            KeeperLineKey = keeperLineKey,
            Stock = stock,
            Variants = Array.Empty<ShopVariantDefinition>(),
        };
    }

    /// <summary>Number of items of one id in the player's inventory, summed over every stack.</summary>
    public int CountItem(int playerEntityId, string itemId)
    {
        if (!_inventories.TryGet(playerEntityId, out InventoryComponent inventory)
            || string.IsNullOrWhiteSpace(itemId))
        {
            return 0;
        }

        int total = 0;
        List<InventorySlot> slots = inventory.Items;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Quantity > 0
                && string.Equals(slots[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                total += slots[i].Quantity;
            }
        }

        return total;
    }

    /// <summary>
    /// Buys one item from a shop. Returns <see langword="false"/> when the player, shop or stock entry is missing,
    /// the shop does not sell the item, the purse is too small, or the inventory has no room for the stack.
    /// </summary>
    public bool TryBuyItem(int playerEntityId, string shopId, string itemId)
    {
        if (!_entities.IsAlive(playerEntityId)
            || string.IsNullOrWhiteSpace(itemId)
            || !_items.TryGetValue(itemId, out ItemDefinition? item)
            || !TryGetShop(shopId, out ShopDefinition shop)
            || !shop.TryGetEntry(item.Id, out ShopStockEntry entry)
            || entry.BuyPrice <= 0
            || !_inventories.TryGet(playerEntityId, out InventoryComponent inventory))
        {
            return false;
        }

        if (inventory.Gold < entry.BuyPrice || !CanAddItem(inventory, item))
        {
            return false;
        }

        inventory.Gold -= entry.BuyPrice;
        AddItem(inventory, item, 1);
        _events.Publish(new TransactionCompletedEvent(
            playerEntityId,
            shop.Id,
            item.Id,
            1,
            -entry.BuyPrice,
            TransactionKind.Buy));

        return true;
    }

    /// <summary>
    /// Sells <paramref name="quantity"/> of an owned item to the shop that pays the most for it. Returns
    /// <see langword="false"/> when the player does not own that many, the quantity is not positive, or no shop buys
    /// the item.
    /// </summary>
    public bool TrySellItem(int playerEntityId, string itemId, int quantity)
    {
        if (!_entities.IsAlive(playerEntityId)
            || string.IsNullOrWhiteSpace(itemId)
            || quantity <= 0
            || !_inventories.TryGet(playerEntityId, out InventoryComponent inventory)
            || !_items.TryGetValue(itemId, out ItemDefinition? item))
        {
            return false;
        }

        int sellPrice = GetSellPrice(item.Id);

        if (sellPrice <= 0 || CountItem(playerEntityId, item.Id) < quantity)
        {
            return false;
        }

        RemoveItems(inventory, item.Id, quantity);
        inventory.Gold = Math.Max(inventory.Gold + (sellPrice * quantity), 0);
        _events.Publish(new TransactionCompletedEvent(
            playerEntityId,
            string.Empty,
            item.Id,
            quantity,
            sellPrice * quantity,
            TransactionKind.Sell));

        return true;
    }

    /// <summary>Whether the inventory can take one more copy of the item, respecting <see cref="ItemDefinition.MaxStack"/>.</summary>
    public static bool CanAddItem(InventoryComponent inventory, ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(item);

        List<InventorySlot> slots = inventory.Items;
        int maxStack = Math.Max(item.MaxStack, 0);

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Quantity <= 0
                || !string.Equals(slots[i].ItemId, item.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (maxStack == 0 || slots[i].Quantity < maxStack)
            {
                return true;
            }
        }

        return slots.Count < inventory.MaxSlots && (maxStack == 0 || maxStack >= 1);
    }

    private static void AddItem(InventoryComponent inventory, ItemDefinition item, int quantity)
    {
        List<InventorySlot> slots = inventory.Items;
        int maxStack = Math.Max(item.MaxStack, 0);

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Quantity <= 0
                || !string.Equals(slots[i].ItemId, item.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (maxStack > 0 && slots[i].Quantity + quantity > maxStack)
            {
                continue;
            }

            slots[i] = new InventorySlot(slots[i].ItemId, slots[i].Quantity + quantity);
            return;
        }

        slots.Add(new InventorySlot(item.Id, quantity));
    }

    private static void RemoveItems(InventoryComponent inventory, string itemId, int quantity)
    {
        int remaining = quantity;
        List<InventorySlot> slots = inventory.Items;

        for (int i = slots.Count - 1; i >= 0 && remaining > 0; i--)
        {
            if (slots[i].Quantity <= 0
                || !string.Equals(slots[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int removed = Math.Min(slots[i].Quantity, remaining);
            remaining -= removed;

            if (removed < slots[i].Quantity)
            {
                slots[i] = new InventorySlot(slots[i].ItemId, slots[i].Quantity - removed);
            }
            else
            {
                slots.RemoveAt(i);
            }
        }
    }

    private static int FindSlotIndex(InventoryComponent inventory, string itemId)
    {
        List<InventorySlot> slots = inventory.Items;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].Quantity > 0
                && string.Equals(slots[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryCreateShop(
        ShopDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out ShopDefinition shop)
    {
        shop = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping shop entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        string id = dto.Id.Trim();

        if (string.IsNullOrWhiteSpace(dto.NameKey))
        {
            warn($"Skipping shop '{id}' in {path}: missing 'nameKey'.");
            return false;
        }

        ShopStockEntry[] entries = CopyStock(dto.Stock, $"shop '{id}'", path, warn);

        if (entries.Length == 0)
        {
            warn($"Shop '{id}' in {path} has no valid stock; it will trade nothing.");
        }

        List<ShopVariantDefinition> variantList = new();
        ShopVariantDto?[]? variantDtos = dto.Variants;
        HashSet<string> seenFlags = new(StringComparer.OrdinalIgnoreCase);

        if (variantDtos is not null)
        {
            for (int i = 0; i < variantDtos.Length; i++)
            {
                ShopVariantDto? variantDto = variantDtos[i];

                if (variantDto is null || string.IsNullOrWhiteSpace(variantDto.Flag))
                {
                    warn($"Skipping variant {i} of shop '{id}' in {path}: missing 'flag'.");
                    continue;
                }

                string flag = variantDto.Flag.Trim();

                if (!seenFlags.Add(flag))
                {
                    warn($"Skipping duplicate variant flag '{flag}' of shop '{id}' in {path}: the first definition wins.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(variantDto.KeeperLineKey))
                {
                    warn($"Skipping variant '{flag}' of shop '{id}' in {path}: missing 'keeperLineKey'.");
                    continue;
                }

                float buyMultiplier = variantDto.BuyPriceMultiplier ?? 1f;

                if (!float.IsFinite(buyMultiplier) || buyMultiplier <= 0f)
                {
                    warn($"Skipping variant '{flag}' of shop '{id}' in {path}: 'buyPriceMultiplier' must be positive.");
                    continue;
                }

                ShopStockEntry[] variantStock = CopyStock(
                    variantDto.Stock,
                    $"shop '{id}' variant '{flag}'",
                    path,
                    warn);
                List<string> removed = new();
                string[]? removedDtos = variantDto.RemovedItemIds;

                if (removedDtos is not null)
                {
                    for (int r = 0; r < removedDtos.Length; r++)
                    {
                        if (!string.IsNullOrWhiteSpace(removedDtos[r]))
                        {
                            removed.Add(removedDtos[r].Trim());
                        }
                    }
                }

                if (variantStock.Length == 0 && removed.Count == 0 && buyMultiplier == 1f)
                {
                    warn($"Skipping variant '{flag}' of shop '{id}' in {path}: it changes neither stock nor prices.");
                    continue;
                }

                variantList.Add(new ShopVariantDefinition
                {
                    Flag = flag,
                    KeeperLineKey = variantDto.KeeperLineKey.Trim(),
                    BuyPriceMultiplier = buyMultiplier,
                    RemovedItemIds = removed,
                    Stock = variantStock,
                });
            }
        }

        ShopStockEntry[] rotationOffers = Array.Empty<ShopStockEntry>();
        string rotationLineKey = string.Empty;

        if (dto.Rotation is not null)
        {
            rotationLineKey = dto.Rotation.KeeperLineKey?.Trim() ?? string.Empty;
            rotationOffers = CopyStock(dto.Rotation.Offers, $"shop '{id}' rotation", path, warn);

            if (rotationLineKey.Length == 0)
            {
                warn($"Shop '{id}' in {path}: rotation is missing 'keeperLineKey'; the rotation is skipped.");
                rotationOffers = Array.Empty<ShopStockEntry>();
            }
        }

        shop = new ShopDefinition
        {
            Id = id,
            NameKey = dto.NameKey.Trim(),
            NpcId = dto.NpcId?.Trim() ?? string.Empty,
            KeeperLineKey = dto.KeeperLineKey?.Trim() ?? string.Empty,
            Stock = entries,
            Variants = variantList,
            RotationOffers = rotationOffers,
            RotationLineKey = rotationOffers.Length > 0 ? rotationLineKey : string.Empty,
        };

        return true;
    }

    private static ShopStockEntry[] CopyStock(
        ShopStockDto?[]? stock,
        string ownerLabel,
        string path,
        Action<string> warn)
    {
        List<ShopStockEntry> entries = new(stock?.Length ?? 0);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        if (stock is null)
        {
            return Array.Empty<ShopStockEntry>();
        }

        for (int i = 0; i < stock.Length; i++)
        {
            ShopStockDto? entry = stock[i];

            if (entry is null || string.IsNullOrWhiteSpace(entry.ItemId))
            {
                warn($"Skipping stock entry {i} of {ownerLabel} in {path}: missing 'itemId'.");
                continue;
            }

            if (entry.BuyPrice < 0 || entry.SellPrice < 0)
            {
                warn($"Skipping stock entry '{entry.ItemId}' of {ownerLabel} in {path}: prices cannot be negative.");
                continue;
            }

            if (entry.BuyPrice == 0 && entry.SellPrice == 0)
            {
                warn($"Skipping stock entry '{entry.ItemId}' of {ownerLabel} in {path}: it has no buy or sell price.");
                continue;
            }

            string itemId = entry.ItemId.Trim();

            if (!seen.Add(itemId))
            {
                warn($"Skipping duplicate stock entry '{itemId}' of {ownerLabel} in {path}.");
                continue;
            }

            entries.Add(new ShopStockEntry
            {
                ItemId = itemId,
                BuyPrice = entry.BuyPrice,
                SellPrice = entry.SellPrice,
            });
        }

        return entries.ToArray();
    }

    private static ShopFileDto? ReadShopFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ShopFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Shop data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Shop data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Shop data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[ShopService] " + message);
    }

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private sealed class ShopFileDto
    {
        public ShopDefinitionDto?[]? Shops { get; set; }
    }

    private sealed class ShopDefinitionDto
    {
        public string? Id { get; set; }

        public string? NameKey { get; set; }

        public string? NpcId { get; set; }

        public string? KeeperLineKey { get; set; }

        public ShopStockDto?[]? Stock { get; set; }

        public ShopVariantDto?[]? Variants { get; set; }

        public ShopRotationDto? Rotation { get; set; }
    }

    private sealed class ShopRotationDto
    {
        public string? KeeperLineKey { get; set; }

        public ShopStockDto?[]? Offers { get; set; }
    }

    private sealed class ShopVariantDto
    {
        public string? Flag { get; set; }

        public string? KeeperLineKey { get; set; }

        public float? BuyPriceMultiplier { get; set; }

        public string[]? RemovedItemIds { get; set; }

        public ShopStockDto?[]? Stock { get; set; }
    }

    private sealed class ShopStockDto
    {
        public string? ItemId { get; set; }

        public int BuyPrice { get; set; }

        public int SellPrice { get; set; }
    }

    private readonly record struct ResolvedShopCache(
        ShopDefinition Source,
        ulong ActiveMask,
        int RotationIndex,
        ShopDefinition Shop);
}
