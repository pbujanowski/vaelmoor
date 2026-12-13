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

    private readonly ComponentPool<DefenseComponent> _defenses;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly EventBus _events;
    private readonly InputService _input;

    public DefenseSystem(EntityManager entities, EventBus events, InputService input)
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
        _events = events;
        _input = input;

        _events.Subscribe<HitDefendedEvent>(OnHitDefended);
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

            ApplyClassMechanic(entity, ref defense, blockJustPressed);
            StaggerWhenOutOfStamina(entity, ref defense);
        }
    }

    /// <summary>Removes a handler subscription and the state it owns. The entity manager keeps no reference to it.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<HitDefendedEvent>(OnHitDefended);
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

                Stagger(evt.AttackerId, ParryStaggerDuration);
                break;

            default:
                break;
        }
    }

    private void SpendBlockStamina(int defender)
    {
        if (!_stats.Contains(defender))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(defender);
        stats.CurrentStamina = MathF.Max(stats.CurrentStamina - BlockStaminaCost, 0f);

        if (stats.CurrentStamina <= 0f && _defenses.Contains(defender))
        {
            _defenses.Get(defender).BlockHeld = false;
            _defenses.Get(defender).IsBlocking = false;
            _defenses.Get(defender).ParryWindowRemaining = 0f;
            Stagger(defender, StaminaBreakStaggerDuration);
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
    }

    /// <summary>
    /// Reads the action state, not the input, so a staggered, attacking or dodging entity never blocks. The frame that
    /// the block starts opens the parry window.
    /// </summary>
    private void RefreshBlockState(int entity, ref DefenseComponent defense)
    {
        bool blocking = _actions.Contains(entity) && _actions.Get(entity).CurrentState == ActionState.Blocking;

        defense.BlockHeld = blocking;
        defense.BlockedDamageMultiplier = BlockedDamageMultiplier;
        defense.IsBlocking = blocking && defense.Style == DefensiveStyle.ParryBlock;

        if (!defense.IsBlocking)
        {
            defense.ParryWindowRemaining = 0f;
        }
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
                break;
        }
    }

    /// <summary>Vanguard parry: a fresh block press opens the window in which a frontal hit is parried.</summary>
    private static void OpenParryWindow(ref DefenseComponent defense, bool blockJustPressed)
    {
        if (!defense.IsBlocking)
        {
            return;
        }

        if (blockJustPressed)
        {
            defense.ParryWindowRemaining = ParryWindow;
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

        if (!TryFindNearestAttacker(entity, ShadowstepRange, out int attacker))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(entity);

        if (stats.CurrentStamina < ShadowstepStaminaCost)
        {
            return;
        }

        stats.CurrentStamina -= ShadowstepStaminaCost;

        TransformComponent attackerTransform = _transforms.Get(attacker);
        Vector2 behind = attackerTransform.Position - (NormalizeOrDown(attackerTransform.FacingDirection) * ShadowstepDistance);
        _transforms.Get(entity).Position = behind;

        defense.InvulnerabilityRemaining = MathF.Max(defense.InvulnerabilityRemaining, ShadowstepInvulnerability);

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
        defense.InvulnerabilityRemaining = MathF.Max(defense.InvulnerabilityRemaining, SnapShotInvulnerability);

        if (!TryFindNearestEnemyInFront(entity, SnapShotRange, out int target))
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
            SnapShotDamage,
            SnapShotSlowFactor,
            SnapShotSlowDuration));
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

            if (distanceSquared > 0f && Vector2.Dot(facing, Vector2.Normalize(toCandidate)) < SnapShotConeDotThreshold)
            {
                continue;
            }

            bestSquared = distanceSquared;
            target = candidate;
            found = true;
        }

        return found;
    }

    private bool IsDead(int entity)
    {
        return _stats.Contains(entity) && _stats.Get(entity).CurrentHealth <= 0f;
    }

    private static Vector2 NormalizeOrDown(Vector2 facing)
    {
        return facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
    }
}
