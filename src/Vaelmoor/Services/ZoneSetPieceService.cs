using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>
/// Runs the handcrafted one-shot set-piece encounter of each zone (T23.3).
/// <para>
/// Each zone defines at most one <see cref="ZoneSetPieceDefinition"/> with a zone-entry, proximity or interaction
/// trigger, an authored enemy list with a hard spawn cap, and a reward. The first living player whose
/// <see cref="ZoneComponent"/> names the zone and who meets the trigger fires it exactly once per run. The firing is
/// persisted through a <see cref="QuestService"/> world flag, so it survives save and load and clears automatically
/// when a new run resets quest progress.
/// </para>
/// <para>
/// The update only walks sparse-set pools, reads the player's zone component and compares distance squared, so
/// resting frames allocate nothing. Enemies are spawned through <see cref="DataLoader.SpawnEnemy"/> and reuses their
/// existing AI roles; elites go through <see cref="DataLoader.MakeElite"/>.
/// </para>
/// </summary>
public sealed class ZoneSetPieceService : ISystem
{
    /// <summary>Prefix of the world flag recording that a set-piece has fired.</summary>
    public const string FlagPrefix = "setpiece.";

    /// <summary>Frontal dot threshold for interaction triggers; matches InteractionSystem.</summary>
    public const float InteractionFacingDotThreshold = 0.5f;

    private readonly EntityManager _entities;
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly EventBus _events;
    private readonly InputService? _input;
    private readonly QuestService _quests;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly Dictionary<string, ZoneSetPieceDefinition> _setPieces = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _flags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string> _warn;

    public ZoneSetPieceService(
        EntityManager entities,
        IReadOnlyDictionary<string, ZoneDefinition> zones,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        IReadOnlyDictionary<string, ItemDefinition>? items,
        EventBus events,
        InputService? input,
        QuestService quests,
        Action<string>? warningSink = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(quests);

        _entities = entities;
        _enemies = enemies;
        _items = items;
        _events = events;
        _input = input;
        _quests = quests;
        _transforms = entities.GetPool<TransformComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _warn = warningSink ?? DefaultWarningSink;

        foreach (KeyValuePair<string, ZoneDefinition> pair in zones)
        {
            ZoneSetPieceDefinition? piece = pair.Value?.SetPiece;

            if (piece is null || string.IsNullOrWhiteSpace(pair.Value!.Id) || string.IsNullOrWhiteSpace(piece.Id))
            {
                continue;
            }

            _setPieces[pair.Value.Id] = piece;
            _flags[pair.Value.Id] = GetFlag(pair.Value.Id, piece.Id);
        }
    }

    /// <summary>Number of set-pieces that have fired this run.</summary>
    public int TriggeredCount { get; private set; }

    /// <summary>Zone id whose set-piece fired last, or an empty string.</summary>
    public string LastTriggeredZoneId { get; private set; } = string.Empty;

    /// <summary>Set-piece id that fired last, or an empty string.</summary>
    public string LastTriggeredSetPieceId { get; private set; } = string.Empty;

    /// <summary>Enemies spawned by the last set-piece trigger.</summary>
    public int LastSpawnedCount { get; private set; }

    /// <summary>Per-run world flag that records the one-shot firing of one set-piece.</summary>
    public static string GetFlag(string zoneId, string setPieceId)
    {
        return FlagPrefix + (zoneId ?? string.Empty).Trim() + "." + (setPieceId ?? string.Empty).Trim();
    }

    /// <summary>True when the set-piece of <paramref name="zoneId"/> has already fired this run.</summary>
    public bool IsTriggered(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || !_flags.TryGetValue(zoneId.Trim(), out string? flag))
        {
            return false;
        }

        return _quests.HasWorldFlag(flag);
    }

    /// <summary>Checks the active player's zone against its set-piece trigger; fires at most once per run.</summary>
    public void Update(float dt)
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            if (!_zones.TryGet(player, out ZoneComponent zoneComponent))
            {
                continue;
            }

            string zoneId = zoneComponent.ZoneId;

            if (string.IsNullOrWhiteSpace(zoneId)
                || !_setPieces.TryGetValue(zoneId, out ZoneSetPieceDefinition? piece)
                || !_flags.TryGetValue(zoneId, out string? flag)
                || _quests.HasWorldFlag(flag))
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);

            if (!IsTriggerMet(piece, transform.Position, transform.FacingDirection))
            {
                continue;
            }

            Trigger(player, zoneId, piece, flag, transform.Position);
            return;
        }
    }

    /// <summary>
    /// Fires the set-piece of <paramref name="zoneId"/> for <paramref name="player"/> when it has not fired yet.
    /// Public so tests and scripted encounters can invoke a trigger without a full frame.
    /// </summary>
    public bool Trigger(int player, string zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId)
            || !_setPieces.TryGetValue(zoneId.Trim(), out ZoneSetPieceDefinition? piece)
            || !_flags.TryGetValue(zoneId.Trim(), out string? flag)
            || _quests.HasWorldFlag(flag))
        {
            return false;
        }

        Vector2 position = _transforms.TryGet(player, out TransformComponent transform) ? transform.Position : Vector2.Zero;
        Trigger(player, zoneId.Trim(), piece, flag, position);
        return true;
    }

    private bool IsTriggerMet(ZoneSetPieceDefinition piece, Vector2 position, Vector2 facing)
    {
        switch (piece.TriggerKind)
        {
            case ZoneSetPieceTriggerKind.ZoneEntry:
                return true;

            case ZoneSetPieceTriggerKind.Proximity:
                {
                    Vector2 trigger = TileCenter(piece.TriggerTileX, piece.TriggerTileY);
                    float radius = MathF.Max(piece.TriggerRadius, 0f);
                    return Vector2.DistanceSquared(position, trigger) <= radius * radius;
                }

            case ZoneSetPieceTriggerKind.Interaction:
                {
                    if (_input?.IsInteractPressed != true)
                    {
                        return false;
                    }

                    Vector2 trigger = TileCenter(piece.TriggerTileX, piece.TriggerTileY);
                    Vector2 delta = trigger - position;
                    float distanceSquared = delta.LengthSquared();
                    float radius = MathF.Max(piece.TriggerRadius, 0f);

                    if (distanceSquared > radius * radius)
                    {
                        return false;
                    }

                    if (distanceSquared <= 0f)
                    {
                        return true;
                    }

                    Vector2 facingVector = facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : Vector2.Zero;
                    return facingVector.LengthSquared() <= 0f
                        || Vector2.Dot(Vector2.Normalize(delta), facingVector) >= InteractionFacingDotThreshold;
                }

            default:
                return false;
        }
    }

    private void Trigger(int player, string zoneId, ZoneSetPieceDefinition piece, string flag, Vector2 position)
    {
        _quests.SetWorldFlag(flag);
        TriggeredCount++;
        LastTriggeredZoneId = zoneId;
        LastTriggeredSetPieceId = piece.Id;
        LastSpawnedCount = SpawnEnemies(piece);
        GrantReward(player, piece.Reward);
        _events.Publish(new ZoneSetPieceTriggeredEvent(
            player,
            zoneId,
            piece.Id,
            piece.TitleKey,
            piece.LoreKey,
            position));
    }

    private int SpawnEnemies(ZoneSetPieceDefinition piece)
    {
        int spawnCount = Math.Min(piece.MaxSpawns, piece.Spawns.Count);
        spawnCount = Math.Min(spawnCount, ZoneLoaderService.MaxSetPieceSpawns);
        int spawned = 0;

        for (int i = 0; i < spawnCount; i++)
        {
            ZoneSetPieceSpawnDefinition spawn = piece.Spawns[i];

            if (!_enemies.TryGetValue(spawn.EnemyId, out EnemyDefinition? definition) || definition is null)
            {
                _warn($"Set-piece '{piece.Id}' references unknown enemy '{spawn.EnemyId}'; it is skipped.");
                continue;
            }

            Vector2 spawnPosition = TileCenter(spawn.TileX, spawn.TileY);
            int enemy = DataLoader.SpawnEnemy(_entities, definition, spawnPosition);

            if (spawn.Elite)
            {
                DataLoader.MakeElite(_entities, enemy);
            }

            spawned++;
        }

        return spawned;
    }

    private void GrantReward(int player, ZoneSetPieceRewardDefinition reward)
    {
        if (reward.Xp > 0)
        {
            _events.Publish(new ExperienceRequestedEvent(player, reward.Xp));
        }

        if (!_inventories.TryGet(player, out InventoryComponent inventory))
        {
            return;
        }

        if (reward.Gold > 0)
        {
            inventory.Gold += reward.Gold;
        }

        for (int i = 0; i < reward.Items.Count; i++)
        {
            ZoneSetPieceItemRewardDefinition item = reward.Items[i];

            if (string.IsNullOrWhiteSpace(item.ItemId) || item.Quantity <= 0)
            {
                continue;
            }

            AddItem(inventory, item.ItemId, item.Quantity);
        }
    }

    private void AddItem(InventoryComponent inventory, string itemId, int quantity)
    {
        List<InventorySlot> items = inventory.Items;
        int maxStack = GetMaxStack(itemId);

        for (int i = 0; i < items.Count; i++)
        {
            if (!string.Equals(items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int current = items[i].Quantity;
            int added = maxStack > 0 ? Math.Min(quantity, Math.Max(maxStack - current, 0)) : quantity;

            if (added > 0)
            {
                items[i] = new InventorySlot(items[i].ItemId, current + added, items[i].UpgradeLevel);
            }

            return;
        }

        int remaining = quantity;

        while (remaining > 0 && items.Count < inventory.MaxSlots)
        {
            int added = maxStack > 0 ? Math.Min(remaining, maxStack) : remaining;

            if (added <= 0)
            {
                break;
            }

            items.Add(new InventorySlot(itemId, added));
            remaining -= added;
        }
    }

    private int GetMaxStack(string itemId)
    {
        return _items is not null && _items.TryGetValue(itemId, out ItemDefinition? definition)
            ? definition.MaxStack
            : 0;
    }

    private static Vector2 TileCenter(int tileX, int tileY)
    {
        return new Vector2(
            (tileX + 0.5f) * ZoneLoaderService.MapTileSize,
            (tileY + 0.5f) * ZoneLoaderService.MapTileSize);
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private static void DefaultWarningSink(string message)
    {
        System.Diagnostics.Debug.WriteLine("[ZoneSetPieceService] " + message);
    }
}
