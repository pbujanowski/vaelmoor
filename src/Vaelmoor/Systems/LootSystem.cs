using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// World loot and pickup system (T3.5).
/// <para>
/// Subscribes to <see cref="EntityDiedEvent"/>: when a non-player entity dies, its
/// <see cref="StatsComponent.ClassId"/> resolves the <see cref="EnemyDefinition"/> in <c>enemies.json</c>, whose
/// <see cref="EnemyDefinition.DropTableId"/> is rolled against <c>Data/Items/dropTables.json</c>. Every successful
/// roll spawns one drop entity with a <see cref="WorldDropComponent"/> at the death position.
/// </para>
/// <para>
/// Every frame it advances <see cref="WorldDropComponent.BobTimer"/> and looks for a living player with an
/// <see cref="InventoryComponent"/>. A drop is collected when the player is inside its
/// <see cref="WorldDropComponent.PickupRadius"/>, or inside the wider interact range (a multiple of the radius)
/// while the interact key is pressed. A collected item is stacked into the inventory, published as an
/// <see cref="ItemCollectedEvent"/> (quests and audio react to it) and the drop entity is destroyed. A full
/// inventory leaves the drop in the world, so nothing is lost silently.
/// </para>
/// <para>
/// Runs in the <c>Loot</c> slot of the AGENTS.md order, after the projectile system and before cleanup. It only
/// iterates sparse-set spans and reuses one destroy buffer, so a frame allocates nothing in steady state.
/// </para>
/// </summary>
public sealed class LootSystem : ISystem, IDisposable
{
    /// <summary>Pseudo item id used by drop tables for coins; a drop with this id fills the purse instead of a slot (T7.5).</summary>
    public const string GoldItemId = "Gold";

    private const int InitialDestroyCapacity = 8;

    private readonly EntityManager _entities;
    private readonly ComponentPool<WorldDropComponent> _drops;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly string[] _relicIds;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<TrainingEnemyComponent> _trainingEnemies;
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
    private readonly IReadOnlyDictionary<string, DropTableDefinition> _dropTables;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly InputService _input;
    private readonly EventBus _events;
    private readonly Random _random;

    // Reused every frame; the buffer only grows when a frame collects more drops than ever before.
    private readonly List<int> _toDestroy = new(InitialDestroyCapacity);

    // Entity ids whose drop table was already rolled. One death may be published more than once, and an id is
    // forgotten as soon as cleanup destroyed the entity so a reused id can drop again.
    private readonly List<int> _rolledDeaths = new(InitialDestroyCapacity);

    public LootSystem(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        IReadOnlyDictionary<string, DropTableDefinition> dropTables,
        InputService input,
        Random? random = null,
        IReadOnlyDictionary<string, ItemDefinition>? items = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(dropTables);
        ArgumentNullException.ThrowIfNull(input);

        _entities = entities;
        _events = events;
        _enemies = enemies;
        _dropTables = dropTables;
        _items = items;
        _input = input;
        _random = random ?? new Random();
        _relicIds = BuildRelicIds();

        _drops = entities.GetPool<WorldDropComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _trainingEnemies = entities.GetPool<TrainingEnemyComponent>();

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
    }

    /// <summary>
    /// Additive chance in the <c>0..1</c> range that a non-elite kill drops one random cursed relic (T22.1); zero
    /// by default, raised by the active Run Vows.
    /// </summary>
    public float RelicDropChanceBonus { get; set; }

    /// <summary>Advances the bobbing timers, then collects every drop a living player may reach.</summary>
    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        PruneRolledDeaths();
        _toDestroy.Clear();

        ReadOnlySpan<int> drops = _drops.Entities;

        for (int i = 0; i < drops.Length; i++)
        {
            int dropEntity = drops[i];

            if (!_transforms.Contains(dropEntity))
            {
                _toDestroy.Add(dropEntity);
                continue;
            }

            ref WorldDropComponent drop = ref _drops.Get(dropEntity);
            drop.BobTimer += step;

            Vector2 position = _transforms.Get(dropEntity).Position;

            if (!TryFindCollector(position, in drop, out int collector))
            {
                continue;
            }

            bool collected = string.Equals(drop.ItemId, GoldItemId, StringComparison.OrdinalIgnoreCase)
                ? TryAddGold(collector, drop.Quantity)
                : TryAddItem(collector, drop.ItemId, drop.Quantity);

            if (!collected)
            {
                continue;
            }

            _events.Publish(new ItemCollectedEvent(collector, drop.ItemId, drop.Quantity));
            _toDestroy.Add(dropEntity);
        }

        for (int i = 0; i < _toDestroy.Count; i++)
        {
            _entities.DestroyEntity(_toDestroy[i]);
        }

        _toDestroy.Clear();
    }

    private static string[] BuildRelicIds()
    {
        IReadOnlyDictionary<string, RelicDefinition> relics = RelicCatalog.Default;
        string[] ids = new string[relics.Count];
        int index = 0;

        foreach (KeyValuePair<string, RelicDefinition> pair in relics)
        {
            ids[index++] = pair.Key;
        }

        Array.Sort(ids, StringComparer.OrdinalIgnoreCase);
        return ids;
    }

    /// <summary>Removes the death subscription. The event bus keeps no reference to the system afterwards.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _toDestroy.Clear();
        _rolledDeaths.Clear();
    }

    /// <summary>Rolls the drop table of the dead enemy and spawns one world drop per successful entry.</summary>
    private void OnEntityDied(EntityDiedEvent evt)
    {
        int dead = evt.EntityId;

        if (!_entities.IsAlive(dead)
            || _players.Contains(dead)
            || !_transforms.Contains(dead)
            || !_stats.TryGet(dead, out StatsComponent stats))
        {
            return;
        }

        if (_trainingEnemies.Contains(dead)
            || !_enemies.TryGetValue(stats.ClassId, out EnemyDefinition? definition)
            || !_dropTables.TryGetValue(definition.DropTableId, out DropTableDefinition? table)
            || _rolledDeaths.Contains(dead))
        {
            return;
        }

        _rolledDeaths.Add(dead);

        Vector2 position = _transforms.Get(dead).Position;
        IReadOnlyList<DropEntry> entries = table.Drops;

        for (int i = 0; i < entries.Count; i++)
        {
            DropEntry entry = entries[i];

            if (_random.NextDouble() >= entry.Chance)
            {
                continue;
            }

            int quantity = RollQuantity(entry);

            if (string.Equals(entry.ItemId, GoldItemId, StringComparison.OrdinalIgnoreCase))
            {
                quantity = ScaleGoldDrop(quantity, stats.GoldDropMultiplier);
            }

            DropTableLoader.SpawnDrop(_entities, entry.ItemId, quantity, position);
        }

        if (stats.IsElite)
        {
            SpawnGuaranteedRelic(position);
        }
        else if (RelicDropChanceBonus > 0f && _random.NextDouble() < Math.Min(RelicDropChanceBonus, 1f))
        {
            SpawnGuaranteedRelic(position);
        }
    }

    /// <summary>Drops one random cursed relic from <c>relics.json</c> for an elite enemy kill (T8.4).</summary>
    private void SpawnGuaranteedRelic(Vector2 position)
    {
        if (_relicIds.Length == 0)
        {
            return;
        }

        string relicId = _relicIds[_random.Next(_relicIds.Length)];
        DropTableLoader.SpawnDrop(_entities, relicId, 1, position);
    }

    /// <summary>Scales a coin drop by the enemy gold multiplier (T8.5); a drop never falls below one coin.</summary>
    private static int ScaleGoldDrop(int quantity, float multiplier)
    {
        if (quantity <= 0 || !float.IsFinite(multiplier) || multiplier <= 0f)
        {
            return quantity;
        }

        return Math.Max(1, (int)MathF.Round(quantity * multiplier, MidpointRounding.AwayFromZero));
    }

    /// <summary>Uniform quantity inside the inclusive <c>minQuantity..maxQuantity</c> range of the entry.</summary>
    private int RollQuantity(in DropEntry entry)
    {
        if (entry.MaxQuantity <= entry.MinQuantity || entry.MaxQuantity == int.MaxValue)
        {
            return entry.MinQuantity;
        }

        return _random.Next(entry.MinQuantity, entry.MaxQuantity + 1);
    }

    /// <summary>Forgets the rolled ids of entities that cleanup destroyed, so a recycled id may drop again.</summary>
    private void PruneRolledDeaths()
    {
        for (int i = _rolledDeaths.Count - 1; i >= 0; i--)
        {
            if (_entities.IsAlive(_rolledDeaths[i]))
            {
                continue;
            }

            int last = _rolledDeaths.Count - 1;
            _rolledDeaths[i] = _rolledDeaths[last];
            _rolledDeaths.RemoveAt(last);
        }
    }

    /// <summary>
    /// First living player that may collect the drop: inside the automatic radius, or inside the wider interact
    /// range while the interact key is pressed. Returns <see langword="false"/> when nobody is in reach.
    /// </summary>
    private bool TryFindCollector(Vector2 dropPosition, in WorldDropComponent drop, out int collector)
    {
        ReadOnlySpan<int> players = _players.Entities;
        float autoRadius = MathF.Max(drop.PickupRadius, 0f);
        float autoRadiusSquared = autoRadius * autoRadius;
        float interactRadius = autoRadius * WorldDropComponent.InteractRadiusMultiplier;
        float interactRadiusSquared = interactRadius * interactRadius;

        for (int i = 0; i < players.Length; i++)
        {
            int candidate = players[i];

            if (!_transforms.Contains(candidate)
                || !_inventories.Contains(candidate)
                || IsDead(candidate))
            {
                continue;
            }

            float distanceSquared = Vector2.DistanceSquared(_transforms.Get(candidate).Position, dropPosition);

            if (distanceSquared <= autoRadiusSquared
                || (_input.IsInteractPressed && distanceSquared <= interactRadiusSquared))
            {
                collector = candidate;
                return true;
            }
        }

        collector = EntityManager.InvalidEntity;
        return false;
    }

    /// <summary>
    /// Adds a coin drop to the purse of the collector (T7.5). Coins never occupy an inventory slot, so a full
    /// backpack still collects gold; the value saturates at <see cref="int.MaxValue"/> instead of overflowing.
    /// </summary>
    private bool TryAddGold(int entity, int quantity)
    {
        if (quantity <= 0 || !_inventories.TryGet(entity, out InventoryComponent inventory))
        {
            return false;
        }

        inventory.Gold = quantity > int.MaxValue - inventory.Gold
            ? int.MaxValue
            : inventory.Gold + quantity;

        return true;
    }

    /// <summary>
    /// Stacks the item into an existing slot, or appends a new one. Returns <see langword="false"/> when the
    /// entity has no inventory, the quantity is empty, every slot is taken, or the pickup would exceed the
    /// data-driven <see cref="ItemDefinition.MaxStack"/> of the item (T6.4).
    /// </summary>
    private bool TryAddItem(int entity, string itemId, int quantity)
    {
        if (quantity <= 0 || !_inventories.TryGet(entity, out InventoryComponent inventory))
        {
            return false;
        }

        List<InventorySlot> items = inventory.Items;
        int maxStack = GetMaxStack(itemId);

        for (int i = 0; i < items.Count; i++)
        {
            if (!string.Equals(items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (maxStack > 0 && items[i].Quantity + quantity > maxStack)
            {
                return false;
            }

            items[i] = new InventorySlot(items[i].ItemId, items[i].Quantity + quantity);
            return true;
        }

        if (items.Count >= inventory.MaxSlots || (maxStack > 0 && quantity > maxStack))
        {
            return false;
        }

        items.Add(new InventorySlot(itemId, quantity));
        return true;
    }

    /// <summary>Maximum stack of an item; <c>0</c> (unlimited) when there is no item catalogue or entry.</summary>
    private int GetMaxStack(string itemId)
    {
        return _items is not null && _items.TryGetValue(itemId, out ItemDefinition? item)
            ? Math.Max(item.MaxStack, 0)
            : 0;
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }
}
