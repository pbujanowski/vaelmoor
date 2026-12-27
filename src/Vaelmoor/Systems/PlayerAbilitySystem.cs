using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Off-hand ritual catalysts (T17.2). When the player presses the Ability action with a catalyst equipped, the
/// catalyst spends a survival resource and casts its dark magic effect:
/// <list type="bullet">
/// <item><see cref="CatalystResource.LanternFuel"/> (CinderCenser): a short frontal cone of burning ash that damages,
/// ignites enemies and detonates oil barrels inside the cone.</item>
/// <item><see cref="CatalystResource.Dread"/> (VoidIdol): a radial psychic shriek that staggers and slows nearby
/// foes while adding Dread to the caster.</item>
/// <item><see cref="CatalystResource.Health"/> (BloodChalice): a long narrow spine that deals heavy damage and guard
/// meter damage, and breaks a full guard; refused when the cost would kill the caster.</item>
/// </list>
/// Everything is read from reusable sparse-set pools and item data, so the update allocates nothing per frame.
/// </summary>
public sealed class PlayerAbilitySystem : ISystem
{
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<EquipmentComponent> _equipments;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<SlowComponent> _slows;
    private readonly ComponentPool<BurnComponent> _burns;
    private readonly ComponentPool<DefenseComponent> _defenses;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly InputService _input;
    private readonly EventBus _events;
    private readonly WorldPropSystem? _worldProps;
    private readonly CombatTuningConfig _tuning;

    public PlayerAbilitySystem(
        EntityManager entities,
        InputService input,
        IReadOnlyDictionary<string, ItemDefinition>? items,
        EventBus events,
        WorldPropSystem? worldProps = null,
        CombatTuningConfig? combatConfig = null,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(events);

        _players = entities.GetPool<PlayerTagComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _equipments = entities.GetPool<EquipmentComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _slows = entities.GetPool<SlowComponent>();
        _burns = entities.GetPool<BurnComponent>();
        _defenses = entities.GetPool<DefenseComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _items = items;
        _relics = relics ?? RelicCatalog.Default;
        _input = input;
        _events = events;
        _worldProps = worldProps;
        _tuning = combatConfig ?? DataLoader.CombatDefaults;
    }

    public void Update(float dt)
    {
        if (!_input.IsAbilityPressed || _items is null)
        {
            return;
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player)
                || !_stats.Contains(player)
                || !_equipments.Contains(player)
                || !_factions.Contains(player))
            {
                continue;
            }

            ref StatsComponent stats = ref _stats.Get(player);

            if (stats.CurrentHealth <= 0f)
            {
                continue;
            }

            EquipmentComponent equipment = _equipments.Get(player);

            if (string.IsNullOrEmpty(equipment.OffHandItemId)
                || !_items.TryGetValue(equipment.OffHandItemId, out ItemDefinition? item)
                || item.CatalystResource == CatalystResource.None)
            {
                continue;
            }

            TryCast(player, item, ref stats);
        }
    }

    /// <summary>Pays the catalyst resource and runs its effect. Returns false when the caster cannot pay.</summary>
    public bool TryCast(int player, ItemDefinition item)
    {
        if (item is null || !_stats.Contains(player) || !_transforms.Contains(player) || !_factions.Contains(player))
        {
            return false;
        }

        return TryCast(player, item, ref _stats.Get(player));
    }

    private bool TryCast(int player, ItemDefinition item, ref StatsComponent stats)
    {
        if (!TrySpend(item.CatalystResource, item.CatalystCost, ref stats))
        {
            return false;
        }

        Vector2 origin = _transforms.Get(player).Position;
        Vector2 facing = NormalizeOrDown(_transforms.Get(player).FacingDirection);
        float range = MathF.Max(item.CatalystRange, 0f);
        float rangeSquared = range * range;
        float coneDot = item.CatalystConeDot;
        bool radial = coneDot <= 0f;
        FactionComponent playerFaction = _factions.Get(player);
        float catalystPower = GetCatalystPowerMultiplier(player);

        if (item.CatalystResource == CatalystResource.LanternFuel)
        {
            _worldProps?.DetonateOilBarrelsInCone(origin, facing, range, radial ? 0f : coneDot);
        }

        ReadOnlySpan<int> candidates = _factions.Entities;

        for (int i = 0; i < candidates.Length; i++)
        {
            int target = candidates[i];

            if (target == player || !_transforms.Contains(target) || !_stats.Contains(target))
            {
                continue;
            }

            if (!playerFaction.IsHostileTo(_factions.Get(target)))
            {
                continue;
            }

            ref StatsComponent targetStats = ref _stats.Get(target);

            if (targetStats.CurrentHealth <= 0f)
            {
                continue;
            }

            Vector2 toTarget = _transforms.Get(target).Position - origin;
            float distanceSquared = toTarget.LengthSquared();

            if (distanceSquared > rangeSquared)
            {
                continue;
            }

            Vector2 hitDirection = distanceSquared > 0f ? Vector2.Normalize(toTarget) : facing;

            if (!radial && Vector2.Dot(facing, hitDirection) < coneDot)
            {
                continue;
            }

            ApplyEffects(player, target, item, catalystPower, hitDirection, ref targetStats);
        }

        return true;
    }

    private static bool TrySpend(CatalystResource resource, float cost, ref StatsComponent stats)
    {
        float amount = MathF.Max(cost, 0f);

        switch (resource)
        {
            case CatalystResource.LanternFuel:
                if (stats.LanternFuel < amount)
                {
                    return false;
                }

                stats.LanternFuel -= amount;
                return true;

            case CatalystResource.Dread:
                stats.CurrentDread = MathF.Min(StatsComponent.MaxDread, stats.CurrentDread + amount);
                return true;

            case CatalystResource.Health:
                // The blood cost must never kill the caster; casting needs strictly more HP than the cost.
                if (stats.CurrentHealth <= amount)
                {
                    return false;
                }

                stats.CurrentHealth -= amount;
                return true;

            default:
                return false;
        }
    }

    /// <summary>Relic catalyst power multiplier of the caster, or 1 when no catalyst relic is equipped (T22.2).</summary>
    private float GetCatalystPowerMultiplier(int player)
    {
        if (!RelicCatalog.TryGetEquipped(_relics, _inventories, player, out RelicDefinition relic)
            || relic.CatalystPowerMultiplier <= 0f)
        {
            return 1f;
        }

        return relic.CatalystPowerMultiplier;
    }

    private void ApplyEffects(
        int source,
        int target,
        ItemDefinition item,
        float catalystPower,
        Vector2 hitDirection,
        ref StatsComponent targetStats)
    {
        bool died = false;

        if (item.CatalystDamage > 0f)
        {
            float damage = item.CatalystDamage * catalystPower;
            float actual = MathF.Min(damage, targetStats.CurrentHealth);
            targetStats.CurrentHealth = MathF.Max(targetStats.CurrentHealth - damage, 0f);
            died = targetStats.CurrentHealth <= 0f;

            if (actual > 0f)
            {
                _events.Publish(new DamageDealtEvent(source, target, actual, isCrit: false, hitDirection));

                if (died)
                {
                    _events.Publish(new EntityDiedEvent(target, source));
                }
            }
        }

        if (item.CatalystIgniteDuration > 0f && item.CatalystIgniteDamagePerSecond > 0f)
        {
            float remaining = item.CatalystIgniteDuration;
            float damagePerSecond = item.CatalystIgniteDamagePerSecond * catalystPower;
            float pending = 0f;

            if (_burns.TryGet(target, out BurnComponent existing))
            {
                remaining = MathF.Max(existing.Remaining, remaining);
                damagePerSecond = MathF.Max(existing.DamagePerSecond, damagePerSecond);
                pending = existing.PendingDamage;
            }

            _burns.Add(target, new BurnComponent(source, remaining, damagePerSecond) { PendingDamage = pending });
            targetStats.IsIgnited = true;
        }

        if (item.CatalystSlowMultiplier > 0f && item.CatalystSlowMultiplier < 1f && item.CatalystSlowDuration > 0f)
        {
            ApplySlow(target, item.CatalystSlowMultiplier, item.CatalystSlowDuration);
        }

        if (item.CatalystStaggerDuration > 0f && !died)
        {
            Stagger(target, item.CatalystStaggerDuration);
        }

        if (item.CatalystGuardDamage > 0f && _defenses.Contains(target) && !died)
        {
            ApplyGuardDamage(target, item.CatalystGuardDamage * catalystPower);
        }
    }

    private void ApplySlow(int target, float multiplier, float duration)
    {
        if (!_velocities.Contains(target))
        {
            return;
        }

        ref VelocityComponent velocity = ref _velocities.Get(target);

        if (_slows.TryGet(target, out SlowComponent existing))
        {
            existing.RemainingSeconds = MathF.Max(existing.RemainingSeconds, duration);
            existing.SpeedMultiplier = multiplier;
            _slows.Add(target, existing);
            velocity.BaseSpeed = existing.OriginalBaseSpeed * multiplier;
            return;
        }

        _slows.Add(target, new SlowComponent(velocity.BaseSpeed, multiplier, duration));
        velocity.BaseSpeed *= multiplier;
    }

    private void Stagger(int target, float duration)
    {
        if (!_actions.Contains(target))
        {
            return;
        }

        ref ActionStateComponent action = ref _actions.Get(target);
        action.CurrentState = ActionState.Staggered;
        action.CurrentPhase = ActionPhase.None;
        action.PhaseTimer = MathF.Max(action.PhaseTimer, duration);
        action.HasHitThisSwing = false;
        action.BufferedAction = null;
        action.BufferTimer = 0f;
    }

    private void ApplyGuardDamage(int target, float guardDamage)
    {
        ref DefenseComponent defense = ref _defenses.Get(target);
        float threshold = _tuning.Defense.GuardBreakThreshold > 0f
            ? _tuning.Defense.GuardBreakThreshold
            : DefenseSystem.GuardBreakThreshold;

        defense.GuardBreakMeter = MathF.Min(defense.GuardBreakMeter + guardDamage, threshold);

        if (defense.GuardBreakMeter < threshold || _actions.Contains(target)
            && _actions.Get(target).CurrentState == ActionState.Staggered)
        {
            return;
        }

        defense.GuardBreakMeter = 0f;
        defense.IsGuarding = false;
        defense.GuardDropRemaining = MathF.Max(defense.GuardDropRemaining, _tuning.Defense.PostAttackGuardDrop);
        Stagger(target, _tuning.Defense.GuardBreakStaggerDuration);
        Vector2 position = _transforms.TryGet(target, out TransformComponent transform) ? transform.Position : Vector2.Zero;
        _events.Publish(new GuardBreakEvent(target, position));
    }

    private static Vector2 NormalizeOrDown(Vector2 direction)
    {
        return direction.LengthSquared() > 0f ? Vector2.Normalize(direction) : Vector2.UnitY;
    }
}
