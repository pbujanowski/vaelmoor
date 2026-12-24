using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Interactive world props (T8.1): light-revealed bear traps, detonating oil barrels and permanent one-way shortcut
/// gates. Runs in the <c>Collision</c> slot right after <see cref="CollisionSystem"/>, so bodies that stepped on a
/// trap or bumped a barrel are already resolved.
/// <para>
/// Traps stay nearly invisible until a lit lantern reaches them, then snap shut on the first living body (player or
/// enemy), dealing <see cref="BearTrapDamage"/> damage, staggering it and applying a bleed. Oil barrels are solid
/// and explode when a lantern-lit player swings at them or a fire projectile touches them, leaving a burning oil
/// patch that lights its area and burns every entity inside. One-way gates are solid until the player unlocks them
/// from the reverse side; the unlocked shortcut ids persist in <c>SaveData.UnlockedShortcuts</c>.
/// </para>
/// The update only walks sparse-set pools with reusable scratch lists, so it allocates nothing per frame.
/// </summary>
public sealed class WorldPropSystem : ISystem
{
    /// <summary>Alpha of a light-revealed prop that sits in darkness.</summary>
    public const float HiddenAlpha = 0.12f;

    /// <summary>Alpha of a bear trap inside the light of a lit lantern.</summary>
    public const float VisibleAlpha = 1f;

    /// <summary>Damage dealt by a snapping bear trap.</summary>
    public const float BearTrapDamage = 18f;

    /// <summary>Seconds the victim is staggered by a bear trap.</summary>
    public const float BearTrapStaggerDuration = 1.5f;

    /// <summary>Seconds the bear trap bleed lasts.</summary>
    public const float BearTrapBleedDuration = 3f;

    /// <summary>Bleed damage per second applied by a bear trap.</summary>
    public const float BearTrapBleedDamagePerSecond = 3f;

    /// <summary>Radius of the burning oil patch left by an exploding barrel.</summary>
    public const float OilExplosionRadius = 110f;

    /// <summary>Seconds the burning oil patch burns.</summary>
    public const float BurningOilDuration = 8f;

    /// <summary>Fire damage per second of the burning oil patch.</summary>
    public const float BurningOilDamagePerSecond = 10f;

    /// <summary>Default radius of the lit lantern light when the player has no zone component.</summary>
    public const float DefaultLanternLightRadius = ZoneLoaderService.DefaultLanternLightRadius;

    /// <summary>Range in pixels within which the interact key reaches a one-way gate.</summary>
    public const float GateInteractRange = 72f;

    /// <summary>Frontal dot threshold for interacting with a one-way gate.</summary>
    public const float GateInteractDotThreshold = 0.5f;

    /// <summary>Melee reach used when a player swing checks an oil barrel.</summary>
    public const float BarrelMeleeReach = 56f;

    /// <summary>Frontal dot threshold for hitting an oil barrel.</summary>
    public const float BarrelConeDotThreshold = 0.5f;

    /// <summary>Projectile flag that marks a fire projectile.</summary>
    public const string FireProjectileKey = "projectile/fire";

    private static readonly Color _hiddenTint = new(255, 255, 255, (int)MathF.Round(HiddenAlpha * 255f));
    private static readonly Color _visibleTint = new(235, 242, 255, 255);
    private static readonly Color _triggeredTint = new(120, 110, 100, 255);
    private static readonly Color _oilFireTint = new(255, 140, 48);
    private static readonly Color _openGateTint = new(120, 220, 150, 255);
    private static readonly Color _closedGateTint = new(150, 140, 160, 255);
    private static readonly Point _defaultFrame = new(
        AssetResolution.CharacterWorldFrame,
        AssetResolution.CharacterWorldFrame);

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly InputService? _input;
    private readonly BestiaryService? _bestiary;
    private readonly ComponentPool<WorldPropComponent> _props;
    private readonly ComponentPool<BurningOilComponent> _oils;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<SpriteComponent> _sprites;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<PoisonComponent> _poisons;
    private readonly ComponentPool<ProjectileComponent> _projectiles;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly HashSet<string> _unlockedShortcuts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<int> _scratch = new();
    private readonly List<int> _pendingBarrels = new();

    public WorldPropSystem(
        EntityManager entities,
        EventBus events,
        InputService? input = null,
        BestiaryService? bestiary = null,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        _entities = entities;
        _events = events;
        _input = input;
        _bestiary = bestiary;
        _props = entities.GetPool<WorldPropComponent>();
        _oils = entities.GetPool<BurningOilComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
        _sprites = entities.GetPool<SpriteComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _poisons = entities.GetPool<PoisonComponent>();
        _projectiles = entities.GetPool<ProjectileComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _relics = relics ?? RelicCatalog.Default;
    }

    public WorldPropSystem(EntityManager entities, EventBus events, BestiaryService? bestiary, InputService? input = null)
        : this(entities, events, input, bestiary)
    {
    }

    public WorldPropSystem(EntityManager entities, EventBus events, BestiaryService bestiary)
        : this(entities, events, null, bestiary)
    {
    }

    /// <summary>Number of burning oil patches currently alive.</summary>
    public int BurningOilCount => _oils.Entities.Length;

    /// <summary>Gate the player interacted with on the last interact press; invalid when none.</summary>
    public int LastInteractedGate { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>Corpse/altar prop inspected on the last interact press; invalid when none.</summary>
    public int LastInspectedProp { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>Archetype unlocked by the last corpse/altar inspection.</summary>
    public string LastInspectedArchetype { get; private set; } = string.Empty;

    /// <summary>Message published on the last interact press; <see langword="null"/> when nothing was published.</summary>
    public WorldPropMessageKind? LastMessageKind { get; private set; }

    /// <summary>Ids of permanently unlocked shortcuts.</summary>
    public IReadOnlyCollection<string> UnlockedShortcuts => _unlockedShortcuts;

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        UpdateGates();
        UpdateInspections();
        UpdateBearTraps();
        UpdateOilBarrels();
        UpdateBurningOil(step);
    }

    /// <summary>True when a shortcut id has been unlocked permanently.</summary>
    public bool IsShortcutUnlocked(string shortcutId)
    {
        return !string.IsNullOrWhiteSpace(shortcutId) && _unlockedShortcuts.Contains(shortcutId);
    }

    /// <summary>Copies the unlocked shortcut ids into a save list.</summary>
    public void CopyUnlockedShortcuts(List<string> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        foreach (string id in _unlockedShortcuts)
        {
            destination.Add(id);
        }
    }

    /// <summary>Replaces the unlocked shortcut ids from a save snapshot.</summary>
    public void RestoreUnlockedShortcuts(IEnumerable<string>? shortcutIds)
    {
        _unlockedShortcuts.Clear();

        if (shortcutIds is null)
        {
            return;
        }

        foreach (string id in shortcutIds)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                _unlockedShortcuts.Add(id.Trim());
            }
        }
    }

    /// <summary>True when <paramref name="point"/> lies inside any burning oil patch, so the area is lit.</summary>
    public bool IsPointLitByBurningOil(Vector2 point)
    {
        return TryGetBurningOilLightRadius(point, out _);
    }

    /// <summary>Largest burning-oil light radius covering <paramref name="point"/>; zero when none covers it.</summary>
    public bool TryGetBurningOilLightRadius(Vector2 point, out float radius)
    {
        radius = 0f;
        ReadOnlySpan<int> oils = _oils.Entities;

        for (int i = 0; i < oils.Length; i++)
        {
            int oil = oils[i];

            if (!_transforms.Contains(oil))
            {
                continue;
            }

            BurningOilComponent oilData = _oils.Get(oil);
            float distanceSquared = Vector2.DistanceSquared(point, _transforms.Get(oil).Position);

            if (distanceSquared <= oilData.Radius * oilData.Radius && oilData.Radius > radius)
            {
                radius = oilData.Radius;
            }
        }

        return radius > 0f;
    }

    /// <summary>Syncs gate states from the unlocked set and handles the interact key from either side of a gate.</summary>
    private void UpdateGates()
    {
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int entity = props[i];
            ref WorldPropComponent prop = ref _props.Get(entity);

            if (prop.Kind != WorldPropKind.OneWayGate || prop.IsOpen)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(prop.PropId) && _unlockedShortcuts.Contains(prop.PropId))
            {
                OpenGate(entity, ref prop);
            }
        }

        if (_input?.IsInteractPressed != true)
        {
            return;
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);

            if (!TryFindGate(transform.Position, transform.FacingDirection, out int gate))
            {
                continue;
            }

            TryUseGate(player, gate, transform.Position);
            return;
        }
    }

    private void OpenGate(int gateEntity, ref WorldPropComponent prop)
    {
        prop.IsOpen = true;

        if (_colliders.Contains(gateEntity))
        {
            ref ColliderComponent collider = ref _colliders.Get(gateEntity);
            collider.IsSolid = false;
        }

        if (_sprites.Contains(gateEntity))
        {
            _sprites.Get(gateEntity).Tint = _openGateTint;
        }
    }

    private bool TryFindGate(Vector2 playerPosition, Vector2 facingDirection, out int nearestGate)
    {
        nearestGate = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        Vector2 facing = NormalizeOrZero(facingDirection);
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int entity = props[i];
            ref readonly WorldPropComponent prop = ref _props.Get(entity);

            if (prop.Kind != WorldPropKind.OneWayGate || !_transforms.Contains(entity))
            {
                continue;
            }

            Vector2 delta = _transforms.Get(entity).Position - playerPosition;
            float distanceSquared = delta.LengthSquared();
            float range = MathF.Max(prop.EffectRadius > 0f ? prop.EffectRadius : GateInteractRange, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            if (distanceSquared > 0f
                && (facing.LengthSquared() <= 0f || Vector2.Dot(Vector2.Normalize(delta), facing) < GateInteractDotThreshold))
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestGate = entity;
        }

        return nearestGate != EntityManager.InvalidEntity;
    }

    private void TryUseGate(int player, int gateEntity, Vector2 playerPosition)
    {
        ref WorldPropComponent prop = ref _props.Get(gateEntity);
        LastInteractedGate = gateEntity;
        Vector2 gatePosition = _transforms.Get(gateEntity).Position;

        if (prop.IsOpen)
        {
            return;
        }

        Vector2 delta = playerPosition - gatePosition;
        Vector2 lockedSide = prop.LockedSide.LengthSquared() > 0f
            ? Vector2.Normalize(prop.LockedSide)
            : -Vector2.UnitX;

        if (delta.LengthSquared() > 0f && Vector2.Dot(Vector2.Normalize(delta), lockedSide) > 0f)
        {
            PublishMessage(player, gatePosition, WorldPropMessageKind.GateLocked);
            return;
        }

        if (!string.IsNullOrWhiteSpace(prop.PropId))
        {
            _unlockedShortcuts.Add(prop.PropId);
        }

        OpenGate(gateEntity, ref prop);
        PublishMessage(player, gatePosition, WorldPropMessageKind.GateUnlocked);
    }

    private void PublishMessage(int player, Vector2 position, WorldPropMessageKind kind)
    {
        LastMessageKind = kind;
        _events.Publish(new WorldPropMessageEvent(player, position, kind));
    }

    /// <summary>Reveals traps inside a lit lantern radius and snaps armed traps on the first body that overlaps them.</summary>
    private void UpdateInspections()
    {
        if (_input?.IsInteractPressed != true)
        {
            return;
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);

            if (!TryFindInspectionProp(transform.Position, transform.FacingDirection, out int prop))
            {
                continue;
            }

            InspectProp(player, prop, transform.Position);
            return;
        }
    }

    private bool TryFindInspectionProp(Vector2 playerPosition, Vector2 facingDirection, out int nearestProp)
    {
        nearestProp = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        Vector2 facing = NormalizeOrZero(facingDirection);
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int entity = props[i];

            if (!_transforms.Contains(entity))
            {
                continue;
            }

            ref readonly WorldPropComponent prop = ref _props.Get(entity);

            if (prop.Kind != WorldPropKind.CorpseClue && prop.Kind != WorldPropKind.LoreAltar && prop.Kind != WorldPropKind.LoreTablet)
            {
                continue;
            }

            if (prop.IsTriggered)
            {
                continue;
            }

            Vector2 delta = _transforms.Get(entity).Position - playerPosition;
            float distanceSquared = delta.LengthSquared();
            float range = MathF.Max(prop.EffectRadius > 0f ? prop.EffectRadius : 72f, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            if (distanceSquared > 0f
                && (facing.LengthSquared() <= 0f || Vector2.Dot(Vector2.Normalize(delta), facing) < 0.5f))
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestProp = entity;
        }

        return nearestProp != EntityManager.InvalidEntity;
    }

    private void InspectProp(int player, int propEntity, Vector2 playerPosition)
    {
        ref WorldPropComponent prop = ref _props.Get(propEntity);
        LastInspectedProp = propEntity;
        string archetype = GetLinkedArchetype(prop);
        LastInspectedArchetype = archetype;
        prop.IsTriggered = true;

        if (!string.IsNullOrWhiteSpace(archetype))
        {
            _bestiary?.Inspect(archetype);
        }

        LastMessageKind = WorldPropMessageKind.LoreDiscovered;
        _events.Publish(new WorldPropMessageEvent(player, _transforms.Get(propEntity).Position, WorldPropMessageKind.LoreDiscovered));
    }

    private static string GetLinkedArchetype(in WorldPropComponent prop)
    {
        return !string.IsNullOrWhiteSpace(prop.ArchetypeId) ? prop.ArchetypeId : prop.LoreKey;
    }

    private void UpdateBearTraps()
    {
        _scratch.Clear();
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int entity = props[i];

            if (!_transforms.Contains(entity))
            {
                continue;
            }

            ref WorldPropComponent prop = ref _props.Get(entity);

            if (prop.Kind != WorldPropKind.BearTrap)
            {
                continue;
            }

            if (_sprites.Contains(entity))
            {
                bool visible = prop.IsTriggered
                    || IsInsideLitLantern(_transforms.Get(entity).Position)
                    || AreTrapsVisibleInDarkness();

                if (!prop.IsTriggered)
                {
                    _sprites.Get(entity).Tint = visible ? _visibleTint : _hiddenTint;
                }
            }

            if (prop.IsTriggered)
            {
                continue;
            }

            Vector2 trapPosition = _transforms.Get(entity).Position;
            float radius = MathF.Max(prop.EffectRadius > 0f ? prop.EffectRadius : 24f, 0f);
            float radiusSquared = radius * radius;
            ReadOnlySpan<int> bodies = _stats.Entities;

            for (int j = 0; j < bodies.Length; j++)
            {
                int victim = bodies[j];

                if (victim == entity || !_transforms.Contains(victim) || IsDead(victim))
                {
                    continue;
                }

                if (Vector2.DistanceSquared(_transforms.Get(victim).Position, trapPosition) > radiusSquared)
                {
                    continue;
                }

                TriggerBearTrap(entity, victim);
                break;
            }
        }
    }

    private void TriggerBearTrap(int trapEntity, int victim)
    {
        ref WorldPropComponent prop = ref _props.Get(trapEntity);
        prop.IsTriggered = true;

        if (_sprites.Contains(trapEntity))
        {
            _sprites.Get(trapEntity).Tint = _triggeredTint;
        }

        ref StatsComponent stats = ref _stats.Get(victim);
        bool wasAlive = stats.CurrentHealth > 0f;
        float actual = MathF.Min(BearTrapDamage, stats.CurrentHealth);
        stats.CurrentHealth = MathF.Max(stats.CurrentHealth - BearTrapDamage, 0f);

        if (actual > 0f)
        {
            _events.Publish(new DamageDealtEvent(trapEntity, victim, actual, isCrit: false, Vector2.Zero));

            if (wasAlive && stats.CurrentHealth <= 0f)
            {
                _events.Publish(new EntityDiedEvent(victim, trapEntity));
            }
        }

        if (_actions.Contains(victim))
        {
            ref ActionStateComponent action = ref _actions.Get(victim);
            action.CurrentState = ActionState.Staggered;
            action.CurrentPhase = ActionPhase.None;
            action.PhaseTimer = BearTrapStaggerDuration;
            action.HasHitThisSwing = false;
            action.BufferedAction = null;
            action.BufferTimer = 0f;
        }

        float remaining = BearTrapBleedDuration;
        float pending = 0f;

        if (_poisons.TryGet(victim, out PoisonComponent existing))
        {
            remaining = MathF.Max(existing.Remaining, remaining);
            pending = existing.PendingDamage;
        }

        _poisons.Add(victim, new PoisonComponent(trapEntity, remaining, BearTrapBleedDamagePerSecond) { PendingDamage = pending });
    }

    /// <summary>True when any living player wears a relic that reveals traps in unlit darkness (T8.4).</summary>
    private bool AreTrapsVisibleInDarkness()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (IsDead(player))
            {
                continue;
            }

            if (RelicCatalog.TryGetEquipped(_relics, _inventories, player, out RelicDefinition relic)
                && relic.TrapsVisibleInDarkness)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsInsideLitLantern(Vector2 point)
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            if (!_stealths.TryGet(player, out StealthComponent stealth) || !stealth.IsLanternLit)
            {
                continue;
            }

            float radius = _zones.TryGet(player, out ZoneComponent zone)
                ? MathF.Max(zone.LanternLightRadius, 0f)
                : DefaultLanternLightRadius;

            if (Vector2.DistanceSquared(point, _transforms.Get(player).Position) <= radius * radius)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Detonates every untriggered oil barrel inside a cone (or a radial area when <paramref name="coneDot"/> is zero or
    /// less) around <paramref name="origin"/> (T17.2, Cinder Censer). Returns the number of detonated barrels.
    /// </summary>
    public int DetonateOilBarrelsInCone(Vector2 origin, Vector2 facing, float range, float coneDot)
    {
        _pendingBarrels.Clear();
        float rangeSquared = MathF.Max(range, 0f) * MathF.Max(range, 0f);
        Vector2 normalizedFacing = NormalizeOrZero(facing);
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int entity = props[i];

            if (!_transforms.Contains(entity) || _props.Get(entity).Kind != WorldPropKind.OilBarrel)
            {
                continue;
            }

            ref WorldPropComponent prop = ref _props.Get(entity);

            if (prop.IsTriggered)
            {
                continue;
            }

            Vector2 toBarrel = _transforms.Get(entity).Position - origin;
            float distanceSquared = toBarrel.LengthSquared();

            if (distanceSquared > rangeSquared)
            {
                continue;
            }

            if (coneDot > 0f && distanceSquared > 0f && normalizedFacing.LengthSquared() > 0f
                && Vector2.Dot(Vector2.Normalize(toBarrel), normalizedFacing) < coneDot)
            {
                continue;
            }

            prop.IsTriggered = true;
            _pendingBarrels.Add(entity);
        }

        int count = _pendingBarrels.Count;

        for (int i = 0; i < count; i++)
        {
            DetonateOilBarrel(_pendingBarrels[i]);
        }

        _pendingBarrels.Clear();
        return count;
    }

    /// <summary>Detonates barrels struck by a lantern-lit player swing or touched by a fire projectile.</summary>
    private void UpdateOilBarrels()
    {
        _pendingBarrels.Clear();
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int entity = props[i];

            if (!_transforms.Contains(entity) || _props.Get(entity).Kind != WorldPropKind.OilBarrel)
            {
                continue;
            }

            ref WorldPropComponent prop = ref _props.Get(entity);

            if (prop.IsTriggered)
            {
                continue;
            }

            if (IsStruckByLitPlayer(entity, _transforms.Get(entity).Position))
            {
                prop.IsTriggered = true;
                _pendingBarrels.Add(entity);
                continue;
            }

            if (IsTouchedByFireProjectile(entity, _transforms.Get(entity).Position))
            {
                prop.IsTriggered = true;
                _pendingBarrels.Add(entity);
            }
        }

        for (int i = 0; i < _pendingBarrels.Count; i++)
        {
            DetonateOilBarrel(_pendingBarrels[i]);
        }

        _pendingBarrels.Clear();
    }

    private bool IsStruckByLitPlayer(int barrel, Vector2 barrelPosition)
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            if (!_stealths.TryGet(player, out StealthComponent stealth) || !stealth.IsLanternLit)
            {
                continue;
            }

            if (!_actions.TryGet(player, out ActionStateComponent action)
                || action.CurrentState != ActionState.Attacking
                || action.CurrentPhase != ActionPhase.Active)
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);
            Vector2 toBarrel = barrelPosition - transform.Position;
            float distanceSquared = toBarrel.LengthSquared();

            if (distanceSquared > BarrelMeleeReach * BarrelMeleeReach)
            {
                continue;
            }

            Vector2 facing = NormalizeOrZero(transform.FacingDirection);

            if (distanceSquared > 0f
                && facing.LengthSquared() > 0f
                && Vector2.Dot(Vector2.Normalize(toBarrel), facing) < BarrelConeDotThreshold)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private bool IsTouchedByFireProjectile(int barrel, Vector2 barrelPosition)
    {
        ReadOnlySpan<int> projectiles = _projectiles.Entities;

        for (int i = 0; i < projectiles.Length; i++)
        {
            int projectile = projectiles[i];

            if (!_transforms.Contains(projectile) || projectile == barrel)
            {
                continue;
            }

            ProjectileComponent data = _projectiles.Get(projectile);

            if (!data.IsFire)
            {
                continue;
            }

            if (OverlapsBodies(projectile, barrel, barrelPosition, 28f))
            {
                return true;
            }
        }

        return false;
    }

    private bool OverlapsBodies(int first, int second, Vector2 secondPosition, float fallbackRadius)
    {
        if (!_transforms.Contains(first))
        {
            return false;
        }

        Vector2 firstPosition = _transforms.Get(first).Position;

        if (_colliders.TryGet(first, out ColliderComponent firstCollider)
            && _colliders.TryGet(second, out ColliderComponent secondCollider))
        {
            return CollisionSystem.Overlaps(firstPosition, firstCollider, secondPosition, secondCollider);
        }

        return Vector2.DistanceSquared(firstPosition, secondPosition) <= fallbackRadius * fallbackRadius;
    }

    private void DetonateOilBarrel(int barrel)
    {
        if (!_transforms.Contains(barrel))
        {
            return;
        }

        Vector2 position = _transforms.Get(barrel).Position;

        int oil = _entities.CreateEntity();
        _entities.AddComponent(oil, new TransformComponent(position));
        _entities.AddComponent(oil, new BurningOilComponent(
            0,
            BurningOilDuration,
            OilExplosionRadius,
            BurningOilDamagePerSecond));
        _entities.AddComponent(oil, new SpriteComponent("prop_oil_fire", _defaultFrame, _oilFireTint));

        _entities.DestroyEntity(barrel);
    }

    /// <summary>Ticks every burning oil patch and burns all entities inside its radius.</summary>
    private void UpdateBurningOil(float dt)
    {
        if (dt <= 0f)
        {
            return;
        }

        _scratch.Clear();
        ReadOnlySpan<int> oils = _oils.Entities;

        for (int i = oils.Length - 1; i >= 0; i--)
        {
            int oilEntity = oils[i];
            ref BurningOilComponent oil = ref _oils.Get(oilEntity);

            oil.Remaining = MathF.Max(oil.Remaining - dt, 0f);
            oil.PendingDamage += oil.DamagePerSecond * dt;

            int wholeDamage = (int)oil.PendingDamage;

            if (wholeDamage > 0)
            {
                oil.PendingDamage -= wholeDamage;

                if (_transforms.Contains(oilEntity))
                {
                    ApplyFireDamage(oilEntity, oil.SourceId, _transforms.Get(oilEntity).Position, oil.Radius, wholeDamage);
                }
            }

            if (oil.Remaining <= 0f)
            {
                _scratch.Add(oilEntity);
            }
        }

        for (int i = 0; i < _scratch.Count; i++)
        {
            _entities.DestroyEntity(_scratch[i]);
        }

        _scratch.Clear();
    }

    private void ApplyFireDamage(int oilEntity, int sourceId, Vector2 center, float radius, int damage)
    {
        float radiusSquared = radius * radius;
        ReadOnlySpan<int> bodies = _stats.Entities;

        for (int i = 0; i < bodies.Length; i++)
        {
            int target = bodies[i];

            if (target == oilEntity || !_transforms.Contains(target) || IsDead(target))
            {
                continue;
            }

            if (Vector2.DistanceSquared(_transforms.Get(target).Position, center) > radiusSquared)
            {
                continue;
            }

            ref StatsComponent stats = ref _stats.Get(target);
            bool wasAlive = stats.CurrentHealth > 0f;
            float actual = MathF.Min((float)damage, stats.CurrentHealth);
            stats.CurrentHealth = MathF.Max(stats.CurrentHealth - (float)damage, 0f);

            if (actual <= 0f)
            {
                continue;
            }

            _events.Publish(new DamageDealtEvent(sourceId, target, actual, isCrit: false, Vector2.Zero));

            if (wasAlive && stats.CurrentHealth <= 0f)
            {
                _events.Publish(new EntityDiedEvent(target, sourceId));
            }
        }
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private static Vector2 NormalizeOrZero(Vector2 direction)
    {
        return direction.LengthSquared() > 0f ? Vector2.Normalize(direction) : Vector2.Zero;
    }
}
