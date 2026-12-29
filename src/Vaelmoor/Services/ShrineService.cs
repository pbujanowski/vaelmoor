using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>Kind of payment one wayside shrine option asks for (T26.4).</summary>
public enum ShrineCostType
{
    None,
    Health,
    Gold,
    LanternFuel,
}

/// <summary>Kind of boon one wayside shrine option grants from existing run resources (T26.4).</summary>
public enum ShrineGrantType
{
    Health,
    LanternFuel,
    Dread,
    Gold,
    Experience,
    Item,
}

/// <summary>One authored bargain of a wayside shrine (T26.4). Pure data.</summary>
public sealed class ShrineOptionDefinition
{
    public string Id { get; init; } = string.Empty;

    public string LabelKey { get; init; } = string.Empty;

    public ShrineCostType CostType { get; init; }

    public int CostAmount { get; init; }

    public ShrineGrantType GrantType { get; init; }

    public int GrantAmount { get; init; }

    public string ItemId { get; init; } = string.Empty;

    /// <summary>Dread added as an accepted curse; zero when the bargain carries no curse (T26.4).</summary>
    public float CurseDread { get; init; }
}

/// <summary>One wayside shrine placed on a zone tile and rendered with the lore altar prop (T26.4).</summary>
public sealed class ShrineDefinition
{
    public string Id { get; init; } = string.Empty;

    public string ZoneId { get; init; } = string.Empty;

    public int TileX { get; init; }

    public int TileY { get; init; }

    public string TitleKey { get; init; } = string.Empty;

    public string FlavorKey { get; init; } = string.Empty;

    public IReadOnlyList<ShrineOptionDefinition> Options { get; init; } = Array.Empty<ShrineOptionDefinition>();

    /// <summary>Finds an option by id, matched case-insensitively.</summary>
    public bool TryGetOption(string? optionId, out ShrineOptionDefinition option)
    {
        if (!string.IsNullOrWhiteSpace(optionId))
        {
            for (int i = 0; i < Options.Count; i++)
            {
                if (string.Equals(Options[i].Id, optionId, StringComparison.OrdinalIgnoreCase))
                {
                    option = Options[i];
                    return true;
                }
            }
        }

        option = null!;
        return false;
    }
}

/// <summary>
/// Wayside shrine bargains and their one-shot-per-run state (T26.4). Each shrine sits on an authored
/// <see cref="ShrineDefinition"/> from <c>zones.json</c> and trades existing run resources (health, gold, lantern
/// fuel, Dread, experience, items) for one another; accepting a curse is simply extra Dread on top of the bargain.
/// The completed shrine ids live in <see cref="Models.SaveData.CompletedShrineIds"/> and are cleared on a new run or
/// an NG+ cycle by <see cref="SaveService"/>.
/// </summary>
public sealed class ShrineService
{
    /// <summary>Localization key of the line shown by a shrine that was already used this run (T26.4).</summary>
    public const string ExhaustedFlavorKey = "shrine.exhausted.flavor";

    /// <summary>Sprite key the shrine conversation borrows from the existing lore altar prop.</summary>
    public const string PortraitKey = "prop_lore_altar";

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly ProgressionSystem? _progression;
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
    private readonly Dictionary<string, ShrineDefinition> _shrines = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _completed = new(StringComparer.OrdinalIgnoreCase);
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<InventoryComponent> _inventories;

    public ShrineService(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, ZoneDefinition> zones,
        ProgressionSystem? progression,
        IReadOnlyDictionary<string, ItemDefinition> items)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(items);

        _entities = entities;
        _events = events;
        _progression = progression;
        _items = items;
        _stats = entities.GetPool<StatsComponent>();
        _inventories = entities.GetPool<InventoryComponent>();

        foreach (ZoneDefinition zone in zones.Values)
        {
            IReadOnlyList<ShrineDefinition> shrines = zone.Shrines;

            for (int i = 0; i < shrines.Count; i++)
            {
                ShrineDefinition shrine = shrines[i];

                if (!string.IsNullOrWhiteSpace(shrine.Id))
                {
                    _shrines[shrine.Id] = shrine;
                }
            }
        }
    }

    /// <summary>Shrine id used by the last successful bargain; empty when no shrine was used yet (T26.4).</summary>
    public string LastUsedShrineId { get; private set; } = string.Empty;

    /// <summary>Option id confirmed on the last successful bargain; empty when no shrine was used yet (T26.4).</summary>
    public string LastUsedOptionId { get; private set; } = string.Empty;

    /// <summary>Ids of the shrines already used in this run.</summary>
    public IReadOnlyCollection<string> CompletedShrineIds => _completed;

    /// <summary>Shrine definition by id, matched case-insensitively.</summary>
    public bool TryGetShrine(string? shrineId, out ShrineDefinition shrine)
    {
        if (!string.IsNullOrWhiteSpace(shrineId) && _shrines.TryGetValue(shrineId, out ShrineDefinition? found))
        {
            shrine = found;
            return true;
        }

        shrine = null!;
        return false;
    }

    /// <summary>True when the shrine was already used in this run.</summary>
    public bool IsCompleted(string? shrineId)
    {
        return !string.IsNullOrWhiteSpace(shrineId) && _completed.Contains(shrineId);
    }

    /// <summary>Whether the player can pay the option's cost right now, ignoring the one-shot check.</summary>
    public bool CanAfford(int player, string? shrineId, string? optionId)
    {
        if (!_entities.IsAlive(player)
            || !_stats.Contains(player)
            || !TryGetShrine(shrineId, out ShrineDefinition shrine)
            || !shrine.TryGetOption(optionId, out ShrineOptionDefinition option))
        {
            return false;
        }

        InventoryComponent? inventory = _inventories.TryGet(player, out InventoryComponent found) ? found : null;
        return CanAfford(_stats.Get(player), inventory, option);
    }

    /// <summary>
    /// Applies one shrine bargain exactly once per run. Returns <see langword="false"/> without changing any state
    /// when the player is missing, the shrine or option is unknown, the shrine was already used, or the player cannot
    /// pay the cost (dry purse, too little health, too little lantern oil, or a full inventory for item boons).
    /// </summary>
    public bool TryUse(int player, string? shrineId, string? optionId)
    {
        if (!_entities.IsAlive(player)
            || !_stats.Contains(player)
            || !TryGetShrine(shrineId, out ShrineDefinition shrine)
            || _completed.Contains(shrine.Id)
            || !shrine.TryGetOption(optionId, out ShrineOptionDefinition option))
        {
            return false;
        }

        InventoryComponent? inventory = _inventories.TryGet(player, out InventoryComponent foundInventory) ? foundInventory : null;

        if (!CanAfford(_stats.Get(player), inventory, option))
        {
            return false;
        }

        ItemDefinition? grantItem = null;

        if (option.GrantType == ShrineGrantType.Item)
        {
            if (option.GrantAmount <= 0
                || string.IsNullOrWhiteSpace(option.ItemId)
                || !_items.TryGetValue(option.ItemId, out grantItem)
                || inventory is null
                || !ShopService.CanAddItem(inventory, grantItem))
            {
                return false;
            }
        }

        if (option.GrantType == ShrineGrantType.Experience && _progression is null)
        {
            return false;
        }

        if ((option.CostType == ShrineCostType.Gold || option.GrantType == ShrineGrantType.Gold) && inventory is null)
        {
            return false;
        }

        ref StatsComponent stats = ref _stats.Get(player);

        switch (option.CostType)
        {
            case ShrineCostType.Health:
                stats.CurrentHealth = MathF.Max(0f, stats.CurrentHealth - option.CostAmount);
                break;

            case ShrineCostType.Gold:
                inventory!.Gold = Math.Max(inventory.Gold - option.CostAmount, 0);
                break;

            case ShrineCostType.LanternFuel:
                stats.LanternFuel = MathF.Max(0f, stats.LanternFuel - option.CostAmount);
                break;
        }

        if (option.CurseDread > 0f)
        {
            stats.CurrentDread = Math.Clamp(stats.CurrentDread + option.CurseDread, 0f, StatsComponent.MaxDread);
        }

        switch (option.GrantType)
        {
            case ShrineGrantType.Health:
                stats.CurrentHealth = MathF.Min(stats.MaxHealth, stats.CurrentHealth + option.GrantAmount);
                break;

            case ShrineGrantType.LanternFuel:
                stats.LanternFuel = MathF.Min(StatsComponent.MaxLanternFuel, stats.LanternFuel + option.GrantAmount);
                break;

            case ShrineGrantType.Dread:
                stats.CurrentDread = Math.Clamp(stats.CurrentDread + option.GrantAmount, 0f, StatsComponent.MaxDread);
                break;

            case ShrineGrantType.Gold:
                inventory!.Gold = Math.Max(inventory.Gold + option.GrantAmount, 0);
                break;

            case ShrineGrantType.Experience:
                _progression!.AwardExperience(player, option.GrantAmount);
                break;

            case ShrineGrantType.Item:
                AddItem(inventory!, grantItem!, option.GrantAmount);
                break;
        }

        _completed.Add(shrine.Id);
        LastUsedShrineId = shrine.Id;
        LastUsedOptionId = option.Id;
        _events.Publish(new ShrineUsedEvent(player, shrine.Id, option.Id));
        return true;
    }

    /// <summary>Copies the completed shrine ids into a save snapshot list (T26.4).</summary>
    public void CopyCompletedShrineIds(List<string> destination)
    {
        if (destination is null)
        {
            return;
        }

        destination.Clear();

        foreach (string id in _completed)
        {
            destination.Add(id);
        }
    }

    /// <summary>Restores the completed shrine ids from a save snapshot; unknown ids are ignored (T26.4).</summary>
    public void RestoreCompletedShrineIds(IEnumerable<string>? ids)
    {
        _completed.Clear();

        if (ids is null)
        {
            return;
        }

        foreach (string id in ids)
        {
            if (!string.IsNullOrWhiteSpace(id) && _shrines.ContainsKey(id))
            {
                _completed.Add(id);
            }
        }
    }

    /// <summary>Clears the one-shot state for a fresh run or an NG+ cycle (T26.4).</summary>
    public void ResetRun()
    {
        _completed.Clear();
        LastUsedShrineId = string.Empty;
        LastUsedOptionId = string.Empty;
    }

    private static bool CanAfford(in StatsComponent stats, InventoryComponent? inventory, ShrineOptionDefinition option)
    {
        if (option.CostAmount <= 0)
        {
            return true;
        }

        return option.CostType switch
        {
            ShrineCostType.None => true,
            // Health costs must leave the player alive, so they need strictly more health than the price.
            ShrineCostType.Health => stats.CurrentHealth > option.CostAmount,
            ShrineCostType.Gold => inventory is not null && inventory.Gold >= option.CostAmount,
            ShrineCostType.LanternFuel => stats.LanternFuel >= option.CostAmount,
            _ => false,
        };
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
}
