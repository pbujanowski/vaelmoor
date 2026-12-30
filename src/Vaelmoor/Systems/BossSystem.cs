using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Drives <see cref="BossComponent"/> encounters (T8.3): phase transition at the configured health
/// threshold, Abyssal Carapace while phase 2 is active, and lantern exposure that opens a weak point.
/// Runs in the AI slot. Only writes component pools, so it allocates nothing per frame.
/// </summary>
public sealed class BossSystem : ISystem
{
    /// <summary>Seconds of continuous lantern exposure needed to open the weak point.</summary>
    public const float LightExposureRequired = 1.0f;

    /// <summary>Seconds the weak point stays open once exposed.</summary>
    public const float WeakPointDuration = 4.0f;

    /// <summary>Damage multiplier applied by Abyssal Carapace in phase 2.</summary>
    public const float AbyssalCarapaceDamageMultiplier = 0.25f;

    /// <summary>Lantern damage bonus multiplier applied while the weak point is open.</summary>
    public const float LanternWeaknessMultiplier = StealthSystem.LanternDamageMultiplier;

    /// <summary>Default radius in pixels used to test lantern illumination when no zone component is present.</summary>
    public const float DefaultLanternLightRadius = 260f;

    /// <summary>Dread added by a successful snuffing roar.</summary>
    public const float SnuffingRoarDread = 20f;

    /// <summary>Telegraph length of the snuffing roar, in seconds.</summary>
    public const float SnuffingRoarWindup = 1.1f;

    /// <summary>Telegraph length of the claw sweep, in seconds.</summary>
    public const float ClawSweepWindup = 0.75f;

    /// <summary>Ambient darkness of AshSwamp once the boss enters phase 2.</summary>
    public const float Phase2AmbientDarkness = 0.9f;

    /// <summary>Radius in pixels of the Snuffing Roar pulse.</summary>
    public const float SnuffingRoarRadius = 180f;

    /// <summary>Seconds between two boss abilities.</summary>
    public const float AbilityInterval = 3f;

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly ComponentPool<BossComponent> _bosses;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<DefenseComponent> _defenses;
    private readonly ComponentPool<AIComponent> _ais;

    /// <summary>Optional accessibility assist runtime; scales boss telegraphs and Dread gain live (T24.3).</summary>
    public AssistRuntime? Assist { get; set; }

    public BossSystem(EntityManager entities, EventBus events)
        : this(entities, events, null)
    {
    }

    public BossSystem(EntityManager entities, EventBus events, InputService? input)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        _entities = entities;
        _events = events;
        _bosses = entities.GetPool<BossComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _defenses = entities.GetPool<DefenseComponent>();
        _ais = entities.GetPool<AIComponent>();
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);
        ReadOnlySpan<int> bosses = _bosses.Entities;

        for (int i = 0; i < bosses.Length; i++)
        {
            int boss = bosses[i];

            if (!_stats.Contains(boss) || !_transforms.Contains(boss))
            {
                continue;
            }

            if (_stats.Get(boss).CurrentHealth <= 0f)
            {
                continue;
            }

            ref BossComponent bossData = ref _bosses.Get(boss);
            StatsComponent bossStats = _stats.Get(boss);

            // Encounter start hook (T26.7): publish once per boss, without touching timing or combat state.
            if (!bossData.IntroAnnounced)
            {
                bossData.IntroAnnounced = true;
                _events.Publish(new BossEncounterStartedEvent(boss, bossData.BossNameKey));
            }

            // Phase transition.
            if (bossData.CurrentPhase == 1
                && bossStats.MaxHealth > 0f
                && bossStats.CurrentHealth / bossStats.MaxHealth <= bossData.Phase2Threshold)
            {
                bossData.CurrentPhase = 2;
                bossData.AbilityCooldown = 0f;
                bossData.IsWeakPointExposed = false;
                bossData.LightExposureTimer = 0f;
                bossData.WeakPointTimer = 0f;
                bossData.RoarTimer = SnuffingRoarWindup * (Assist?.TelegraphWindowMultiplier ?? 1f);
                bossData.NextAbilityIsRoar = false;
                bossData.AbilityCooldown = AbilityInterval;
                RaisePlayersZoneDarkness();
                _events.Publish(new BossPhaseChangedEvent(boss, bossData.CurrentPhase));
            }

            // Tick weak point window.
            if (bossData.IsWeakPointExposed)
            {
                bossData.WeakPointTimer = MathF.Max(bossData.WeakPointTimer - step, 0f);

                if (bossData.WeakPointTimer <= 0f)
                {
                    bossData.IsWeakPointExposed = false;
                    bossData.LightExposureTimer = 0f;
                }
            }

            // Lantern exposure.
            if (!bossData.IsWeakPointExposed)
            {
                if (IsIlluminatedByLitLantern(boss, out Vector2 playerPosition))
                {
                    bossData.LightExposureTimer = MathF.Min(
                        bossData.LightExposureTimer + step,
                        LightExposureRequired);

                    if (bossData.LightExposureTimer >= LightExposureRequired)
                    {
                        bossData.IsWeakPointExposed = true;
                        bossData.WeakPointTimer = WeakPointDuration;
                    }
                }
                else
                {
                    bossData.LightExposureTimer = 0f;
                }
            }

            // Keep the lantern-exposed flag in sync so the +25% weakness bonus applies while open.
            ref StatsComponent mutableStats = ref _stats.Get(boss);
            mutableStats.IsLanternExposed = bossData.IsWeakPointExposed;

            // Abyssal carapace damage handling is resolved through IsWeakPointExposed; apply a
            // temporary damage multiplier on the boss stats is not needed because melee/projectile
            // systems check BossComponent through the helper below.

            // Aggressive charge toward the light source while the weak point is open.
            if (bossData.IsWeakPointExposed && _velocities.Contains(boss) && IsIlluminatedByLitLantern(boss, out Vector2 chargeTarget))
            {
                Vector2 toPlayer = chargeTarget - _transforms.Get(boss).Position;
                float length = toPlayer.Length();

                if (length > 0f)
                {
                    _velocities.Get(boss).Velocity = (toPlayer / length) * 120f;
                }
            }

            // Snuffing Roar telegraph: the boss holds still for the windup, then the radial pulse resolves.
            if (bossData.RoarTimer > 0f)
            {
                bossData.RoarTimer = MathF.Max(bossData.RoarTimer - step, 0f);

                if (bossData.IsWeakPointExposed == false && _velocities.Contains(boss))
                {
                    _velocities.Get(boss).Velocity = Vector2.Zero;
                }

                if (bossData.RoarTimer <= 0f)
                {
                    ResolveSnuffingRoar(_transforms.Get(boss).Position);
                    bossData.AbilityCooldown = AbilityInterval;
                }
            }

            // Ability cooldown: phase 1 alternates a telegraphed claw sweep with the Snuffing Roar.
            bossData.AbilityCooldown = MathF.Max(bossData.AbilityCooldown - step, 0f);

            if (bossData.AbilityCooldown <= 0f && bossData.RoarTimer <= 0f && HasPlayerInAggroRange(boss))
            {
                if (bossData.NextAbilityIsRoar)
                {
                    bossData.RoarTimer = SnuffingRoarWindup * (Assist?.TelegraphWindowMultiplier ?? 1f);
                    bossData.AbilityCooldown = AbilityInterval;
                    bossData.NextAbilityIsRoar = false;
                }
                else
                {
                    // The claw sweep runs through the normal ActionState attack with its 0.75s windup.
                    bossData.AbilityCooldown = AbilityInterval;
                    bossData.NextAbilityIsRoar = true;
                }
            }
        }
    }

    /// <summary>Raises the ambient darkness of every player's zone to <see cref="Phase2AmbientDarkness"/>.</summary>
    private void RaisePlayersZoneDarkness()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (_zones.Contains(player))
            {
                ref ZoneComponent zone = ref _zones.Get(player);
                zone.AmbientDarkness = MathF.Max(zone.AmbientDarkness, Phase2AmbientDarkness);
            }
        }
    }

    /// <summary>True when at least one living player is inside the boss aggro range.</summary>
    private bool HasPlayerInAggroRange(int boss)
    {
        float range = _ais.TryGet(boss, out AIComponent ai) ? MathF.Max(ai.AggroRange, 0f) : 400f;
        float rangeSquared = range * range;
        Vector2 bossPosition = _transforms.Get(boss).Position;
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player)
                || (_stats.Contains(player) && _stats.Get(player).CurrentHealth <= 0f))
            {
                continue;
            }

            if (Vector2.DistanceSquared(bossPosition, _transforms.Get(player).Position) <= rangeSquared)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Applies the Snuffing Roar pulse: every living player inside <see cref="SnuffingRoarRadius"/> that does not
    /// block or dodge loses its lantern flame and gains <see cref="SnuffingRoarDread"/> Dread.
    /// </summary>
    private void ResolveSnuffingRoar(Vector2 origin)
    {
        float radiusSquared = SnuffingRoarRadius * SnuffingRoarRadius;
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || !_stealths.Contains(player))
            {
                continue;
            }

            if (_stats.Contains(player) && _stats.Get(player).CurrentHealth <= 0f)
            {
                continue;
            }

            if (Vector2.DistanceSquared(origin, _transforms.Get(player).Position) > radiusSquared)
            {
                continue;
            }

            if (IsBlockingOrDodging(player))
            {
                continue;
            }

            _stealths.Get(player).IsLanternLit = false;

            if (_stats.Contains(player))
            {
                ref StatsComponent stats = ref _stats.Get(player);
                float roarDread = SnuffingRoarDread * (Assist?.DreadGainMultiplier ?? 1f);
                stats.CurrentDread = Math.Clamp(
                    stats.CurrentDread + roarDread,
                    stats.MinDreadFloor,
                    StatsComponent.MaxDread);
            }
        }
    }

    private bool IsBlockingOrDodging(int player)
    {
        if (_defenses.TryGet(player, out DefenseComponent defense)
            && (defense.IsBlocking
                || defense.IsGuarding
                || defense.ParryWindowRemaining > 0f
                || defense.InvulnerabilityRemaining > 0f))
        {
            return true;
        }

        if (_actions.TryGet(player, out ActionStateComponent action))
        {
            if (action.CurrentState == ActionState.Dodging && action.CurrentPhase != ActionPhase.None)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the boss is illuminated by a lit player lantern within range.</summary>
    public bool IsIlluminatedByLitLantern(int boss, out Vector2 playerPosition)
    {
        playerPosition = Vector2.Zero;
        if (!_transforms.Contains(boss))
        {
            return false;
        }

        Vector2 bossPosition = _transforms.Get(boss).Position;
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || !_stealths.TryGet(player, out StealthComponent stealth) || !stealth.IsLanternLit)
            {
                continue;
            }

            float radius = DefaultLanternLightRadius;

            if (_zones.TryGet(player, out ZoneComponent zone))
            {
                radius = MathF.Max(zone.LanternLightRadius, 0f);
            }

            if (Vector2.DistanceSquared(bossPosition, _transforms.Get(player).Position) <= radius * radius)
            {
                playerPosition = _transforms.Get(player).Position;
                return true;
            }
        }

        return false;
    }

    /// <summary>Damage multiplier for a boss hit, accounting for Abyssal Carapace and the weak point.</summary>
    public static float GetDamageMultiplier(in BossComponent boss)
    {
        if (boss.CurrentPhase < 2 || boss.IsWeakPointExposed)
        {
            return boss.IsWeakPointExposed ? StealthSystem.LanternDamageMultiplier : 1f;
        }

        return AbyssalCarapaceDamageMultiplier;
    }
}
