using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Class-specific defense (T2.4). Every frame it turns the block/dodge input into the
/// <see cref="DefenseComponent"/> that the combat system reads when a swing lands, then uses
/// <see cref="HitDefendedEvent"/> to spend block stamina and to stagger a parried attacker:
/// <list type="bullet">
/// <item>Vanguard (<see cref="DefensiveStyle.ParryBlock"/>): holding Block cuts frontal damage to
/// <see cref="BlockedDamageMultiplier"/> at a stamina cost; a hit inside <see cref="ParryWindow"/> of a block press is
/// parried for no damage and staggers the attacker.</item>
/// <item>Stalker (<see cref="DefensiveStyle.Shadowstep"/>): a block or dodge press next to an attacking enemy spends
/// stamina, moves the Stalker behind that enemy and grants invulnerability frames.</item>
/// <item>WitchHunter (<see cref="DefensiveStyle.SnapShotDodge"/>): a dodge grants invulnerability frames and fires one
/// automatic crossbow bolt through <see cref="SnapShotFiredEvent"/> (the projectile system owns the bolt, T2.5).</item>
/// </list>
/// <item>Directional guard (T7.1b): guard-capable entities (the player and intelligent humanoids) hold
/// <see cref="DefenseComponent.IsGuarding"/> up while they want the guard, build
/// <see cref="DefenseComponent.GuardBreakMeter"/> from <see cref="GuardClankEvent"/>, drop the guard for
/// <see cref="PostAttackGuardDrop"/> seconds after their own attack recovery and are staggered when the meter
/// reaches <see cref="GuardBreakThreshold"/>.</item>
/// An entity whose stamina runs out while blocking is staggered. Runs after Combat and before Projectiles in the
/// deterministic order, and writes component pools only, so it allocates nothing per frame.
/// </summary>
public sealed class DefenseSystem : ISystem
{
    /// <summary>Frontal cone rule for a block: the defender must face the attacker with at least this dot product.</summary>
    public const float FrontalBlockDotThreshold = 0.5f;

    /// <summary>Damage multiplier of a blocked frontal hit: 85% of the damage is removed.</summary>
    public const float BlockedDamageMultiplier = 0.15f;

    /// <summary>Stamina spent for every blocked hit. Placeholder tuning until combat data is data-driven.</summary>
    public const float BlockStaminaCost = 15f;

    /// <summary>
    /// Seconds after a block press in which a frontal hit is parried instead of blocked. A press that happens while
    /// an enemy is already in its active phase always falls inside this window.
    /// </summary>
    public const float ParryWindow = 0.15f;

    /// <summary>How long a parried attacker stays in <see cref="ActionState.Staggered"/>, in seconds.</summary>
    public const float ParryStaggerDuration = 1.5f;

    /// <summary>How long an entity that runs out of stamina while blocking stays staggered, in seconds.</summary>
    public const float StaminaBreakStaggerDuration = 1.5f;

    /// <summary>Distance behind the attacker that a shadowstep lands on, in pixels.</summary>
    public const float ShadowstepDistance = 32f;

    /// <summary>How close an attacking enemy must be for a shadowstep to trigger, in pixels.</summary>
    public const float ShadowstepRange = 96f;

    /// <summary>Stamina spent by a shadowstep. Placeholder tuning until combat data is data-driven.</summary>
    public const float ShadowstepStaminaCost = 20f;

    /// <summary>Invulnerability frames granted by a shadowstep, in seconds.</summary>
    public const float ShadowstepInvulnerability = 0.25f;

    /// <summary>Invulnerability frames granted by a snap shot dodge, in seconds.</summary>
    public const float SnapShotInvulnerability = 0.2f;

    /// <summary>Reach of the automatic snap shot bolt, in pixels.</summary>
    public const float SnapShotRange = 220f;

    /// <summary>Frontal cone rule for the snap shot target: the enemy must be in front of the shooter.</summary>
    public const float SnapShotConeDotThreshold = 0.5f;

    /// <summary>Damage of the automatic snap shot bolt. Placeholder tuning until combat data is data-driven.</summary>
    public const float SnapShotDamage = 6f;

    /// <summary>Movement multiplier of the slow that a snap shot bolt applies, for example <c>0.5</c> for half speed.</summary>
    public const float SnapShotSlowFactor = 0.5f;

    /// <summary>Length of the snap shot slow, in seconds.</summary>
    public const float SnapShotSlowDuration = 1.5f;

    /// <summary>Guard meter value at which the guard breaks and the holder is staggered (T7.1b).</summary>
    public const float GuardBreakThreshold = 100f;

    /// <summary>Guard meter gained per point of damage a guard absorbs. Placeholder tuning until combat is data-driven.</summary>
    public const float GuardBreakGainPerHit = 2.5f;

    /// <summary>Flat guard meter gained by any guarded hit, so weak strikes still wear the guard down.</summary>
    public const float GuardBreakFlatGain = 5f;

    /// <summary>Guard meter lost per second while the guard is down.</summary>
    public const float GuardBreakDecayPerSecond = 18f;

    /// <summary>
    /// Seconds the guard stays down right after the own attack recovery ends, which opens the Gothic counter-attack
    /// window (T7.1b).
    /// </summary>
    public const float PostAttackGuardDrop = 0.45f;

    /// <summary>How long a guard that reaches <see cref="GuardBreakThreshold"/> stays staggered, in seconds.</summary>
    public const float GuardBreakStaggerDuration = 1.2f;

    /// <summary>
    /// Guard arc as a dot product: the guard only protects against hits inside 110 degrees of the facing direction, so
    /// 110 degrees off-facing (cosine -0.342) or more is a flanking strike that bypasses the guard.
    /// </summary>
    public const float GuardArcDotThreshold = -0.342f;

    /// <summary>ShieldBash rank 1 blunt damage dealt to a parried attacker (T7.6).</summary>
    public const float ShieldBashDamageRank1 = 15f;

    /// <summary>ShieldBash rank 2 blunt damage dealt to a parried attacker (T7.6).</summary>
    public const float ShieldBashDamageRank2 = 30f;

    /// <summary>Knockback impulse in pixels per second that ShieldBash pushes the parried attacker with (T7.6).</summary>
    public const float ShieldBashKnockbackForce = 400f;

    /// <summary>Radius in pixels of the LanternWard blinding cone (T7.6).</summary>
    public const float LanternWardRadius = 110f;

    /// <summary>Movement speed multiplier of the slow that LanternWard applies to enemies in front (T7.6).</summary>
    public const float LanternWardSlowMultiplier = 0.7f;

    /// <summary>Seconds the LanternWard slow lasts, refreshed every frame while blocking (T7.6).</summary>
    public const float LanternWardSlowDuration = 0.25f;

    /// <summary>Stamina cost reduction of IronResolve rank 1 (T7.6).</summary>
    public const float IronResolveReductionRank1 = 0.25f;

    /// <summary>Stamina cost reduction of IronResolve rank 2 (T7.6).</summary>
    public const float IronResolveReductionRank2 = 0.40f;

    /// <summary>Invisibility duration in seconds granted by ShadowVeil rank 1 (T7.6).</summary>
    public const float ShadowVeilDurationRank1 = 1.5f;

    /// <summary>Invisibility duration in seconds granted by ShadowVeil rank 2 (T7.6).</summary>
    public const float ShadowVeilDurationRank2 = 2.5f;

    private readonly ComponentPool<DefenseComponent> _defenses;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<SlowComponent> _slows;
    private readonly ComponentPool<DetectionComponent> _detections;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly EventBus _events;
    private readonly InputService _input;
    private readonly CombatTuningConfig _tuning;

    public DefenseSystem(
        EntityManager entities,
        EventBus events,
        InputService input,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null,
        CombatTuningConfig? combatConfig = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(input);

        _defenses = entities.GetPool<DefenseComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _slows = entities.GetPool<SlowComponent>();
        _detections = entities.GetPool<DetectionComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _relics = relics ?? RelicCatalog.Default;
        _events = events;
        _input = input;
        _tuning = combatConfig ?? DataLoader.CombatDefaults;

        _events.Subscribe<HitDefendedEvent>(OnHitDefended);
        _events.Subscribe<GuardClankEvent>(OnGuardClank);
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        ReadOnlySpan<int> defenders = _defenses.Entities;

        for (int i = 0; i < defenders.Length; i++)
        {
            int entity = defenders[i];
            ref DefenseComponent defense = ref _defenses.Get(entity);

            SyncStyle(entity, ref defense);
            AdvanceTimers(ref defense, step);

            bool blockWasHeld = defense.BlockHeld;
            RefreshBlockState(entity, ref defense);
            bool blockJustPressed = defense.BlockHeld && !blockWasHeld;

            RefreshGuard(entity, ref defense, step);
            ApplyClassMechanic(entity, ref defense, blockJustPressed);
            StaggerWhenOutOfStamina(entity, ref defense);
        }
    }

    /// <summary>Removes a handler subscription and the state it owns. The entity manager keeps no reference to it.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<HitDefendedEvent>(OnHitDefended);
        _events.Unsubscribe<GuardClankEvent>(OnGuardClank);
    }

    /// <summary>
    /// Adds the weight of a clanged strike to the guard meter of the defender. The meter break itself is handled by
    /// <see cref="RefreshGuard"/>, so one rule decides when a guard fails.
    /// </summary>
    private void OnGuardClank(GuardClankEvent evt)
    {
        if (!_defenses.Contains(evt.DefenderId))
        {
            return;
        }

        ref DefenseComponent defense = ref _defenses.Get(evt.DefenderId);
        float gain = (MathF.Max(evt.GuardDamage, 0f) * _tuning.Defense.GuardBreakGainPerHit) + _tuning.Defense.GuardBreakFlatGain;
        defense.GuardBreakMeter = Math.Clamp(defense.GuardBreakMeter + gain, 0f, _tuning.Defense.GuardBreakThreshold);
    }

    /// <summary>Spends block stamina on a blocked hit, or staggers the attacker on a parry.</summary>
    private void OnHitDefended(HitDefendedEvent evt)
    {
        switch (evt.Outcome)
        {
            case DefenseOutcome.Blocked:
                SpendBlockStamina(evt.DefenderId);
                break;

            case DefenseOutcome.Parried:
                if (_defenses.Contains(evt.DefenderId))
                {
                    _defenses.Get(evt.DefenderId).ParryWindowRemaining = 0f;
                }

                _events.Publish(new ParrySuccessEvent(evt.DefenderId, evt.AttackerId));
                Stagger(evt.AttackerId, _tuning.Defense.ParryStaggerDuration);
                ApplyShieldBash(evt.DefenderId, evt.AttackerId);
                ApplyParryRelicReward(evt.DefenderId);
                break;

            default:
                break;
        }
    }

    private void ApplyShieldBash(int defender, int attacker)
    {
        if (!_skills.TryGet(defender, out SkillComponent defenderSkills))
        {
            return;
        }

        int rank = defenderSkills.GetRank("ShieldBash");

        if (rank <= 0 || !_stats.Contains(attacker))
        {
            return;
        }

        ref StatsComponent attackerStats = ref _stats.Get(attacker);

        if (attackerStats.CurrentHealth <= 0f)
        {
            return;
        }

        float damage = rank >= 2 ? _tuning.Defense.ShieldBashDamageRank2 : _tuning.Defense.ShieldBashDamageRank1;
        attackerStats.CurrentHealth = MathF.Max(attackerStats.CurrentHealth - damage, 0f);

        Vector2 knockbackDirection = Vector2.UnitX;

        if (_transforms.Contains(defender) && _transforms.Contains(attacker))
        {
            Vector2 toAttacker = _transforms.Get(attacker).Position - _transforms.Get(defender).Position;
            knockbackDirection = toAttacker.LengthSquared() > 0f ? Vector2.Normalize(toAttacker) : knockbackDirection;
        }

        if (_velocities.Contains(attacker))
        {
            _velocities.Get(attacker).Velocity += knockbackDirection * _tuning.Defense.ShieldBashKnockbackForce;
        }

        _events.Publish(new DamageDealtEvent(defender, attacker, damage, false, knockbackDirection));

        if (attackerStats.CurrentHealth <= 0f)
        {
            _events.Publish(new EntityDiedEvent(attacker, defender));
        }
    }

    private void SpendBlockStamina(int defender)
    {
        if (!_stats.Contains(defender))
        {
            return;
        }

        int rank = 0;

        if (_skills.TryGet(defender, out SkillComponent defenderSkills))
        {
            rank = defenderSkills.GetRank("IronResolve");
        }

        float reduction = rank switch
        {
            1 => _tuning.Defense.IronResolveReductionRank1,
            >= 2 => _tuning.Defense.IronResolveReductionRank2,
            _ => 0f,
        };

        float cost = _tuning.Defense.BlockStaminaCost * MathF.Max(1f - reduction, 0f);

        ref StatsComponent stats = ref _stats.Get(defender);
        stats.CurrentStamina = MathF.Max(stats.CurrentStamina - cost, 0f);

        if (stats.CurrentStamina <= 0f && _defenses.Contains(defender))
        {
            _defenses.Get(defender).BlockHeld = false;
            _defenses.Get(defender).IsBlocking = false;
            _defenses.Get(defender).ParryWindowRemaining = 0f;
            Stagger(defender, _tuning.Defense.StaminaBreakStaggerDuration);
        }
    }

    private void Stagger(int entity, float duration)
    {
        if (!_actions.Contains(entity))
        {
            return;
        }

        ref ActionStateComponent state = ref _actions.Get(entity);
        state.CurrentState = ActionState.Staggered;
        state.CurrentPhase = ActionPhase.None;
        state.PhaseTimer = MathF.Max(duration, 0f);
        state.BufferedAction = null;
        state.BufferTimer = 0f;
    }

    /// <summary>Keeps the class mechanic data-driven: the stat block of the entity is the source of truth.</summary>
    private void SyncStyle(int entity, ref DefenseComponent defense)
    {
        if (_stats.Contains(entity))
        {
            defense.Style = _stats.Get(entity).DefensiveStyle;
        }
    }

    private static void AdvanceTimers(ref DefenseComponent defense, float dt)
    {
        defense.ParryWindowRemaining = MathF.Max(defense.ParryWindowRemaining - dt, 0f);
        defense.InvulnerabilityRemaining = MathF.Max(defense.InvulnerabilityRemaining - dt, 0f);
        defense.GuardDropRemaining = MathF.Max(defense.GuardDropRemaining - dt, 0f);
    }

    /// <summary>
    /// Reads the action state, not the input, so a staggered, attacking or dodging entity never blocks. The frame that
    /// the block starts opens the parry window.
    /// </summary>
    private void RefreshBlockState(int entity, ref DefenseComponent defense)
    {
        bool blocking = _actions.Contains(entity) && _actions.Get(entity).CurrentState == ActionState.Blocking;

        defense.BlockHeld = blocking;
        defense.BlockedDamageMultiplier = _tuning.Defense.BlockedDamageMultiplier;
        defense.IsBlocking = blocking && defense.Style == DefensiveStyle.ParryBlock;

        if (!defense.IsBlocking)
        {
            defense.ParryWindowRemaining = 0f;
        }
    }

    /// <summary>
    /// Writes the directional guard state (T7.1b): the guard is raised while the entity wants it and is free, stays
    /// down for <see cref="PostAttackGuardDrop"/> seconds after the own attack recovery, decays its meter while down and
    /// breaks into <see cref="ActionState.Staggered"/> at <see cref="GuardBreakThreshold"/>. The player guard follows the
    /// held Block input, an enemy guard follows the intent that <see cref="AISystem"/> wrote.
    /// </summary>
    private void RefreshGuard(int entity, ref DefenseComponent defense, float dt)
    {
        bool attacking = IsAttacking(entity);

        if (defense.WasAttackingLastFrame && !attacking)
        {
            defense.GuardDropRemaining = MathF.Max(defense.GuardDropRemaining, _tuning.Defense.PostAttackGuardDrop);
        }

        defense.WasAttackingLastFrame = attacking;

        if (!defense.GuardCapable)
        {
            defense.IsGuarding = false;
            return;
        }

        bool isPlayer = _players.Contains(entity);
        bool wantsGuard = isPlayer ? defense.BlockHeld : defense.WantsGuard;
        bool guardIsDropped = !isPlayer && defense.GuardDropRemaining > 0f;

        defense.IsGuarding = wantsGuard
            && !guardIsDropped
            && !attacking
            && !IsStaggered(entity)
            && !IsDodging(entity)
            && !IsBackstepping(entity);

        if (RelicCatalog.TryGetEquipped(_relics, _inventories, entity, out RelicDefinition relic)
            && (!relic.CanBlock || !relic.CanParry))
        {
            // Cursed relics such as the Shattered Navigator's Compass disable guard and parry entirely;
            // the owner keeps Backstep because footwork is handled by ActionStateSystem.
            defense.IsGuarding = false;
            defense.IsBlocking = false;
            defense.BlockHeld = false;
            defense.ParryWindowRemaining = 0f;
            return;
        }

        // A full meter breaks the guard even if the guard just came down (attack, dodge or stagger
        // started on the same frame as the clank); otherwise the meter would decay away unspent.
        if (defense.GuardBreakMeter >= _tuning.Defense.GuardBreakThreshold && !IsStaggered(entity))
        {
            defense.GuardBreakMeter = 0f;
            defense.IsGuarding = false;
            defense.GuardDropRemaining = MathF.Max(defense.GuardDropRemaining, _tuning.Defense.PostAttackGuardDrop);
            Stagger(entity, _tuning.Defense.GuardBreakStaggerDuration);
            PublishGuardBreak(entity);
            return;
        }

        if (!defense.IsGuarding)
        {
            defense.GuardBreakMeter = MathF.Max(defense.GuardBreakMeter - (_tuning.Defense.GuardBreakDecayPerSecond * dt), 0f);
            return;
        }
    }

    private bool IsAttacking(int entity)
    {
        return _actions.Contains(entity) && _actions.Get(entity).CurrentState == ActionState.Attacking;
    }

    private bool IsStaggered(int entity)
    {
        return _actions.Contains(entity) && _actions.Get(entity).CurrentState == ActionState.Staggered;
    }

    /// <summary>True while the grounded quick backstep runs (T7.2); the class defense mechanics ignore it.</summary>
    private bool IsBackstepping(int entity)
    {
        return _actions.Contains(entity) && _actions.Get(entity).CurrentState == ActionState.Backstep;
    }

    private void PublishGuardBreak(int entity)
    {
        Vector2 position = _transforms.TryGet(entity, out TransformComponent transform) ? transform.Position : Vector2.Zero;
        _events.Publish(new GuardBreakEvent(entity, position));
    }

    private void ApplyClassMechanic(int entity, ref DefenseComponent defense, bool blockJustPressed)
    {
        switch (defense.Style)
        {
            case DefensiveStyle.Shadowstep:
                if (blockJustPressed || (IsDodgePressed(entity) && IsDodging(entity)))
                {
                    TryShadowstep(entity, ref defense);
                }

                break;

            case DefensiveStyle.SnapShotDodge:
                ApplySnapShotDodge(entity, ref defense);
                break;

            default:
                OpenParryWindow(ref defense, blockJustPressed);
                ApplyLanternWard(entity, ref defense);
                break;
        }
    }

    /// <summary>Vanguard parry: a fresh block press opens the window in which a frontal hit is parried.</summary>
    private void OpenParryWindow(ref DefenseComponent defense, bool blockJustPressed)
    {
        if (!defense.IsBlocking)
        {
            return;
        }

        if (blockJustPressed)
        {
            defense.ParryWindowRemaining = _tuning.Defense.ParryWindow;
        }
    }

    private void ApplyLanternWard(int entity, ref DefenseComponent defense)
    {
        if (!defense.IsBlocking || !_skills.TryGet(entity, out SkillComponent skills) || skills.GetRank("LanternWard") <= 0)
        {
            return;
        }

        if (!_stealths.TryGet(entity, out StealthComponent stealth) || !stealth.IsLanternLit || !_transforms.Contains(entity))
        {
            return;
        }

        if (!_factions.TryGet(entity, out FactionComponent defenderFaction))
        {
            return;
        }

        Vector2 origin = _transforms.Get(entity).Position;
        Vector2 facing = NormalizeOrDown(_transforms.Get(entity).FacingDirection);
        float radius = _tuning.Defense.LanternWardRadius;
        float radiusSquared = radius * radius;

        ReadOnlySpan<int> candidates = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (candidate == entity
                || !_transforms.Contains(candidate)
                || !defenderFaction.IsHostileTo(factions[i]))
            {
                continue;
            }

            Vector2 toCandidate = _transforms.Get(candidate).Position - origin;
            float distanceSquared = toCandidate.LengthSquared();

            if (distanceSquared > radiusSquared || distanceSquared <= 0f)
            {
                continue;
            }

            Vector2 direction = toCandidate / MathF.Sqrt(distanceSquared);

            if (Vector2.Dot(facing, direction) < _tuning.Melee.ConeDotThreshold)
            {
                continue;
            }

            if (!_velocities.Contains(candidate))
            {
                continue;
            }

            // Apply a short slow; refreshed each frame while blocking.
            if (_slows.TryGet(candidate, out SlowComponent existing))
            {
                existing.RemainingSeconds = MathF.Max(existing.RemainingSeconds, _tuning.Defense.LanternWardSlowDuration);
                existing.SpeedMultiplier = _tuning.Defense.LanternWardSlowMultiplier;
                _slows.Add(candidate, existing);
                _velocities.Get(candidate).BaseSpeed = existing.OriginalBaseSpeed * _tuning.Defense.LanternWardSlowMultiplier;
            }
            else
            {
                _slows.Add(candidate, new SlowComponent(_velocities.Get(candidate).BaseSpeed, _tuning.Defense.LanternWardSlowMultiplier, _tuning.Defense.LanternWardSlowDuration));
                _velocities.Get(candidate).BaseSpeed *= _tuning.Defense.LanternWardSlowMultiplier;
            }
        }
    }

    private bool IsDodgePressed(int entity)
    {
        return _players.Contains(entity) && _input.IsDodgePressed;
    }

    /// <summary>
    /// True while the entity runs a dodge. The press only teleports once the action state machine accepted the dodge,
    /// so a dodge that is merely buffered (the entity is attacking or staggered) never interrupts the running action.
    /// </summary>
    private bool IsDodging(int entity)
    {
        return _actions.Contains(entity) && _actions.Get(entity).CurrentState == ActionState.Dodging;
    }

    /// <summary>Stalker: dash behind the nearest attacking enemy with a stamina cost and invulnerability frames.</summary>
    private void TryShadowstep(int entity, ref DefenseComponent defense)
    {
        if (!_transforms.Contains(entity) || !_stats.Contains(entity))
        {
            return;
        }

        if (!TryFindNearestAttacker(entity, _tuning.Defense.ShadowstepRange, out int attacker))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(entity);

        if (stats.CurrentStamina < _tuning.Defense.ShadowstepStaminaCost)
        {
            return;
        }

        stats.CurrentStamina -= _tuning.Defense.ShadowstepStaminaCost;

        TransformComponent attackerTransform = _transforms.Get(attacker);
        Vector2 behind = attackerTransform.Position - (NormalizeOrDown(attackerTransform.FacingDirection) * _tuning.Defense.ShadowstepDistance);
        _transforms.Get(entity).Position = behind;

        defense.InvulnerabilityRemaining = MathF.Max(defense.InvulnerabilityRemaining, _tuning.Defense.ShadowstepInvulnerability);

        // ShadowVeil: invisibility and awareness reset when the lantern is unlit.
        if (_skills.TryGet(entity, out SkillComponent skillComponent))
        {
            int rank = skillComponent.GetRank("ShadowVeil");

            if (rank > 0)
            {
                float duration = rank >= 2 ? _tuning.Defense.ShadowVeilDurationRank2 : _tuning.Defense.ShadowVeilDurationRank1;

                if (_stealths.Contains(entity))
                {
                    ref StealthComponent stealth = ref _stealths.Get(entity);
                    stealth.InvisibilityRemaining = MathF.Max(stealth.InvisibilityRemaining, duration);

                    if (!stealth.IsLanternLit)
                    {
                        ResetEnemyAwareness();
                    }
                }
            }
        }

        _events.Publish(new ShadowstepEvent(entity, attacker, behind));
    }

    /// <summary>WitchHunter: the first frame of a dodge grants invulnerability frames and fires one snap shot.</summary>
    private void ApplySnapShotDodge(int entity, ref DefenseComponent defense)
    {
        bool dodging = _actions.Contains(entity)
            && _actions.Get(entity).CurrentState == ActionState.Dodging
            && _actions.Get(entity).CurrentPhase != ActionPhase.None;

        if (!dodging)
        {
            defense.DodgePerkApplied = false;
            return;
        }

        if (defense.DodgePerkApplied)
        {
            return;
        }

        defense.DodgePerkApplied = true;
        defense.InvulnerabilityRemaining = MathF.Max(defense.InvulnerabilityRemaining, _tuning.Defense.SnapShotInvulnerability);

        if (!TryFindNearestEnemyInFront(entity, _tuning.Defense.SnapShotRange, out int target))
        {
            return;
        }

        TransformComponent shooterTransform = _transforms.Get(entity);
        Vector2 toTarget = _transforms.Get(target).Position - shooterTransform.Position;
        Vector2 direction = toTarget.LengthSquared() > 0f ? Vector2.Normalize(toTarget) : NormalizeOrDown(shooterTransform.FacingDirection);

        _events.Publish(new SnapShotFiredEvent(
            entity,
            target,
            direction,
            _tuning.Defense.SnapShotDamage,
            _tuning.Defense.SnapShotSlowFactor,
            _tuning.Defense.SnapShotSlowDuration));
    }

    /// <summary>An entity that keeps blocking without stamina is staggered instead of defending.</summary>
    private void StaggerWhenOutOfStamina(int entity, ref DefenseComponent defense)
    {
        if (!defense.BlockHeld || !_stats.Contains(entity))
        {
            return;
        }

        if (_stats.Get(entity).CurrentStamina > 0f)
        {
            return;
        }

        defense.BlockHeld = false;
        defense.IsBlocking = false;
        defense.ParryWindowRemaining = 0f;
        Stagger(entity, StaminaBreakStaggerDuration);
    }

    /// <summary>Nearest hostile entity that is in the windup or active phase of an attack, inside <paramref name="range"/>.</summary>
    private bool TryFindNearestAttacker(int defender, float range, out int attacker)
    {
        attacker = EntityManager.InvalidEntity;

        if (!_transforms.Contains(defender) || !_factions.Contains(defender))
        {
            return false;
        }

        Vector2 defenderPosition = _transforms.Get(defender).Position;
        FactionComponent defenderFaction = _factions.Get(defender);
        float bestSquared = range * range;
        bool found = false;

        ReadOnlySpan<int> candidates = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (candidate == defender
                || !defenderFaction.IsHostileTo(factions[i].Faction)
                || !_transforms.Contains(candidate)
                || !_actions.Contains(candidate)
                || IsDead(candidate))
            {
                continue;
            }

            ActionStateComponent state = _actions.Get(candidate);

            if (state.CurrentState != ActionState.Attacking
                || (state.CurrentPhase != ActionPhase.Windup && state.CurrentPhase != ActionPhase.Active))
            {
                continue;
            }

            float distanceSquared = Vector2.DistanceSquared(defenderPosition, _transforms.Get(candidate).Position);

            if (distanceSquared > bestSquared || (found && distanceSquared >= bestSquared))
            {
                continue;
            }

            bestSquared = distanceSquared;
            attacker = candidate;
            found = true;
        }

        return found;
    }

    /// <summary>Nearest hostile entity inside the frontal cone of the shooter, used by the snap shot bolt.</summary>
    private bool TryFindNearestEnemyInFront(int shooter, float range, out int target)
    {
        target = EntityManager.InvalidEntity;

        if (!_transforms.Contains(shooter) || !_factions.Contains(shooter))
        {
            return false;
        }

        TransformComponent shooterTransform = _transforms.Get(shooter);
        Vector2 facing = NormalizeOrDown(shooterTransform.FacingDirection);
        FactionComponent shooterFaction = _factions.Get(shooter);
        float bestSquared = range * range;
        bool found = false;

        ReadOnlySpan<int> candidates = _factions.Entities;
        ReadOnlySpan<FactionComponent> factions = _factions.Components;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (candidate == shooter
                || !shooterFaction.IsHostileTo(factions[i].Faction)
                || !_transforms.Contains(candidate)
                || IsDead(candidate))
            {
                continue;
            }

            Vector2 toCandidate = _transforms.Get(candidate).Position - shooterTransform.Position;
            float distanceSquared = toCandidate.LengthSquared();

            if (distanceSquared > bestSquared || (found && distanceSquared >= bestSquared))
            {
                continue;
            }

            if (distanceSquared > 0f && Vector2.Dot(facing, Vector2.Normalize(toCandidate)) < _tuning.Defense.SnapShotConeDotThreshold)
            {
                continue;
            }

            bestSquared = distanceSquared;
            target = candidate;
            found = true;
        }

        return found;
    }

    private void ResetEnemyAwareness()
    {
        ReadOnlySpan<int> sensors = _detections.Entities;

        for (int i = 0; i < sensors.Length; i++)
        {
            int enemy = sensors[i];

            if (!_detections.Contains(enemy))
            {
                continue;
            }

            ref DetectionComponent detection = ref _detections.Get(enemy);
            detection.AwarenessMeter = 0f;

            if (_factions.Contains(enemy))
            {
                _factions.Get(enemy).IsUnaware = true;
            }
        }
    }

    private bool IsDead(int entity)
    {
        return _stats.Contains(entity) && _stats.Get(entity).CurrentHealth <= 0f;
    }

    /// <summary>Applies the parry blessing of an equipped cursed relic: stamina and health restored on a parry.</summary>
    private void ApplyParryRelicReward(int defender)
    {
        if (!_stats.Contains(defender)
            || !RelicCatalog.TryGetEquipped(_relics, _inventories, defender, out RelicDefinition relic))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(defender);

        if (relic.ParryStaminaRestore > 0f)
        {
            float maxStamina = MathF.Max(stats.MaxStamina, 0f);
            stats.CurrentStamina = MathF.Min(stats.CurrentStamina + relic.ParryStaminaRestore, maxStamina);
        }

        if (relic.ParryHeal > 0f && stats.CurrentHealth > 0f)
        {
            float maxHealth = MathF.Max(stats.MaxHealth, 0f);
            stats.CurrentHealth = MathF.Min(stats.CurrentHealth + relic.ParryHeal, maxHealth);
        }
    }

    private static Vector2 NormalizeOrDown(Vector2 facing)
    {
        return facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
    }
}
