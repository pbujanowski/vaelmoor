using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Shared combat action state machine for the player and every enemy. It advances
/// <see cref="ActionPhase.Windup"/> -> <see cref="ActionPhase.Active"/> -> <see cref="ActionPhase.Recovery"/> -> idle,
/// spends stamina when an action starts, regenerates stamina while the entity is free, and buffers player
/// attack/dodge presses so an input made just before the recovery ends still chains into the next action.
/// Runs after the input/AI systems and before <see cref="MovementSystem"/> (AGENTS.md order).
/// Only writes component pools, so it allocates nothing per frame.
/// </summary>
public sealed class ActionStateSystem : ISystem
{
    /// <summary>How long a buffered player action stays valid, in seconds.</summary>
    public const float InputBufferWindow = 0.15f;

    /// <summary>Stamina spent when an attack starts. Placeholder tuning until combat data is data-driven.</summary>
    public const float AttackStaminaCost = 12f;

    /// <summary>Stamina spent when a dodge starts. Placeholder tuning until combat data is data-driven.</summary>
    public const float DodgeStaminaCost = 18f;

    /// <summary>Telegraph length of a player attack, in seconds.</summary>
    public const float AttackWindupDuration = 0.2f;

    /// <summary>Damage window of a player attack, in seconds.</summary>
    public const float AttackActiveDuration = 0.12f;

    /// <summary>Cooldown of a player attack, in seconds.</summary>
    public const float AttackRecoveryDuration = 0.35f;

    /// <summary>Telegraph length of a dodge, in seconds.</summary>
    public const float DodgeWindupDuration = 0.05f;

    /// <summary>Invulnerability window of a dodge, in seconds (consumed by the defense system in T2.4).</summary>
    public const float DodgeActiveDuration = 0.18f;

    /// <summary>Cooldown of a dodge, in seconds.</summary>
    public const float DodgeRecoveryDuration = 0.22f;

    /// <summary>Stamina spent by the universal quick backstep (T7.2).</summary>
    public const float BackstepStaminaCost = 12f;

    /// <summary>Distance of the quick backstep hop away from the facing direction, in pixels (T7.2).</summary>
    public const float BackstepDistance = 36f;

    /// <summary>Telegraph length of the quick backstep, in seconds (T7.2).</summary>
    public const float BackstepWindupDuration = 0.05f;

    /// <summary>Active window of the quick backstep, in seconds (T7.2).</summary>
    public const float BackstepActiveDuration = 0.12f;

    /// <summary>Recovery of the quick backstep, in seconds (T7.2).</summary>
    public const float BackstepRecoveryDuration = 0.18f;

    /// <summary>Shortest attack windup the forge windup reduction can reach, in seconds (T7.5).</summary>
    public const float MinimumAttackWindupDuration = 0.01f;

    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<EquipmentComponent> _equipments;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly EventBus? _events;
    private readonly InputService _input;
    private readonly CombatTuningConfig _tuning;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;

    public ActionStateSystem(
        EntityManager entities,
        InputService input,
        EventBus? events = null,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null,
        CombatTuningConfig? combatConfig = null,
        IReadOnlyDictionary<string, ItemDefinition>? items = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(input);

        _actions = entities.GetPool<ActionStateComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _equipments = entities.GetPool<EquipmentComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _relics = relics ?? RelicCatalog.Default;
        _events = events;
        _input = input;
        _tuning = combatConfig ?? DataLoader.CombatDefaults;
        _items = items;
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        TickBuffers(step);
        ReadPlayerInput();

        ReadOnlySpan<int> entities = _actions.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            int entity = entities[i];
            ref ActionStateComponent state = ref _actions.Get(entity);

            ConsumeAttackRequest(entity, ref state);
            AdvanceAction(entity, ref state, step);
            RefreshPassiveState(entity, ref state);
            RegenerateStamina(entity, in state, step);
        }

        ConsumeBufferedActions();
    }

    /// <summary>
    /// Starts an attack or a dodge for any entity. Returns <see langword="false"/> when the entity has no
    /// action state, is busy, or cannot pay the stamina cost. AI systems (T3.2) use this for enemy attacks.
    /// </summary>
    public bool TryStartAction(int entity, ActionState action)
    {
        if (!_actions.Contains(entity))
        {
            return false;
        }

        ref ActionStateComponent state = ref _actions.Get(entity);
        return TryBeginAction(entity, ref state, action);
    }

    private void ConsumeAttackRequest(int entity, ref ActionStateComponent state)
    {
        if (!state.AttackRequested)
        {
            return;
        }

        // The request is one-shot: it drops even when the entity is busy or cannot pay the stamina cost.
        state.AttackRequested = false;
        TryBeginAction(entity, ref state, ActionState.Attacking);
    }

    private static bool IsPhasedAction(ActionState state)
    {
        return state is ActionState.Attacking or ActionState.Dodging or ActionState.Backstep;
    }

    private static bool CanStartAction(in ActionStateComponent state)
    {
        return state.CurrentPhase == ActionPhase.None
            && state.CurrentState is ActionState.Idle or ActionState.Moving or ActionState.Blocking;
    }

    private float GetStaminaCost(int entity, ActionState action)
    {
        float cost = action switch
        {
            ActionState.Attacking => _tuning.Action.AttackStaminaCost,
            ActionState.Backstep => _tuning.Action.BackstepStaminaCost,
            _ => _tuning.Action.DodgeStaminaCost,
        };

        if (action == ActionState.Backstep
            && RelicCatalog.TryGetEquipped(_relics, _inventories, entity, out RelicDefinition relic))
        {
            cost *= MathF.Max(relic.BackstepStaminaCostMultiplier, 0f);
        }

        return cost;
    }

    private void ReadPlayerInput()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_actions.Contains(player))
            {
                continue;
            }

            ref ActionStateComponent state = ref _actions.Get(player);

            if (_input.IsAttackPressed)
            {
                HandleActionInput(player, ref state, ActionState.Attacking);
            }
            else if (_input.IsBackstepPressed && IsHoldingBack(player))
            {
                // Space / GamePad A while holding backward or standing still is the universal quick backstep (T7.2).
                HandleActionInput(player, ref state, ActionState.Backstep);
            }
            else if (_input.IsDodgePressed)
            {
                // Moving forward keeps the class-specific defensive technique on the primary ability input (T7.2).
                HandleActionInput(player, ref state, ActionState.Dodging);
            }
        }
    }

    /// <summary>
    /// True when the player holds a direction away from its facing or no direction at all, so the defensive press
    /// becomes the universal grounded backstep instead of the class dodge (T7.2).
    /// </summary>
    private bool IsHoldingBack(int player)
    {
        Vector2 move = _input.MoveDirection;

        if (move.LengthSquared() <= 0f)
        {
            return true;
        }

        if (!_transforms.TryGet(player, out TransformComponent transform) || transform.FacingDirection.LengthSquared() <= 0f)
        {
            return true;
        }

        Vector2 facing = Vector2.Normalize(transform.FacingDirection);
        return Vector2.Dot(move, facing) <= 0f;
    }

    /// <summary>
    /// Starts the action when the player is free; otherwise queues it for the last part of the running action.
    /// The queue expires after <see cref="InputBufferWindow"/>, so only presses close to the end of recovery chain.
    /// </summary>
    private void HandleActionInput(int player, ref ActionStateComponent state, ActionState action)
    {
        if (CanStartAction(in state))
        {
            TryBeginAction(player, ref state, action);
            return;
        }

        if (IsPhasedAction(state.CurrentState))
        {
            state.BufferedAction = action;
            state.BufferTimer = _tuning.Action.InputBufferWindow;
        }
    }

    private bool TryBeginAction(int entity, ref ActionStateComponent state, ActionState action)
    {
        if (!IsPhasedAction(action) || !CanStartAction(in state))
        {
            return false;
        }

        if (!TrySpendStamina(entity, GetStaminaCost(entity, action)))
        {
            return false;
        }

        if (action == ActionState.Attacking)
        {
            if (TryGetEquippedWeapon(entity, out ItemDefinition weapon))
            {
                // Weapon archetype overrides (T26.2): a dagger is quick and short, a great weapon slow and wide.
                WeaponTiming timing = WeaponArchetype.Resolve(weapon, _tuning);
                state.WindupDuration = MathF.Max(timing.Windup, _tuning.Action.MinimumAttackWindupDuration);
                state.ActiveDuration = timing.Active;
                state.RecoveryDuration = timing.Recovery;
            }
            else
            {
                if (_players.Contains(entity))
                {
                    state.WindupDuration = MathF.Max(GetAttackWindup(entity), _tuning.Action.MinimumAttackWindupDuration);
                }

                ApplyFallbackTimings(ref state, _tuning.Action.AttackWindupDuration, _tuning.Action.AttackActiveDuration, GetAttackRecovery(entity));
            }

            if (state.WindupDuration > 0f
                && RelicCatalog.TryGetEquipped(_relics, _inventories, entity, out RelicDefinition relic))
            {
                state.WindupDuration *= MathF.Max(relic.WindupDurationMultiplier, 0f);
            }
        }
        else if (action == ActionState.Backstep)
        {
            state.WindupDuration = _tuning.Action.BackstepWindupDuration;
            state.ActiveDuration = _tuning.Action.BackstepActiveDuration;
            state.RecoveryDuration = _tuning.Action.BackstepRecoveryDuration;
        }
        else
        {
            state.WindupDuration = _tuning.Action.DodgeWindupDuration;
            state.ActiveDuration = _tuning.Action.DodgeActiveDuration;
            state.RecoveryDuration = _tuning.Action.DodgeRecoveryDuration;
        }

        state.CurrentState = action;
        state.CurrentPhase = ActionPhase.Windup;
        state.PhaseTimer = state.WindupDuration;
        state.HasHitThisSwing = false;
        state.TelegraphGlintPlayed = false;
        state.BufferedAction = null;
        state.BufferTimer = 0f;

        if (action == ActionState.Attacking && !_players.Contains(entity))
        {
            Vector2 position = _transforms.TryGet(entity, out TransformComponent transform) ? transform.Position : Vector2.Zero;
            _events?.Publish(new EnemyAttackWindupEvent(entity, position));
        }

        return true;
    }

    /// <summary>
    /// Attack recovery of an entity: <see cref="AttackRecoveryDuration"/> scaled by the recovery multiplier of the
    /// equipped weapon (T6.4). An entity without equipment keeps the baseline cooldown.
    /// </summary>
    private float GetAttackRecovery(int entity)
    {
        float baseRecovery = _tuning.Action.AttackRecoveryDuration;

        if (!_equipments.TryGet(entity, out EquipmentComponent equipment) || equipment.RecoveryMultiplier <= 0f)
        {
            return baseRecovery;
        }

        float multiplier = Math.Clamp(equipment.RecoveryMultiplier, 0.1f, 1f);
        return baseRecovery * multiplier;
    }

    /// <summary>Main-hand weapon of an entity, when the item catalogue knows it (T26.2).</summary>
    private bool TryGetEquippedWeapon(int entity, out ItemDefinition weapon)
    {
        weapon = null!;

        if (_items is null
            || !_equipments.TryGet(entity, out EquipmentComponent equipment)
            || string.IsNullOrEmpty(equipment.MainHandItemId))
        {
            return false;
        }

        if (_items.TryGetValue(equipment.MainHandItemId, out ItemDefinition? found) && found is not null)
        {
            weapon = found;
            return true;
        }

        return false;
    }

    /// <summary>Attack windup of an entity, using the baseline windup from combat tuning.</summary>
    private float GetAttackWindup(int entity)
    {
        _ = entity;
        return _tuning.Action.AttackWindupDuration;
    }

    /// <summary>
    /// Keeps per-entity attack timings that were configured on the component (for example from
    /// <c>enemies.json</c>) and only fills the fields that are still zero with the player defaults.
    /// </summary>
    private static void ApplyFallbackTimings(ref ActionStateComponent state, float windup, float active, float recovery)
    {
        if (state.WindupDuration <= 0f)
        {
            state.WindupDuration = windup;
        }

        if (state.ActiveDuration <= 0f)
        {
            state.ActiveDuration = active;
        }

        if (state.RecoveryDuration <= 0f)
        {
            state.RecoveryDuration = recovery;
        }
    }

    private bool TrySpendStamina(int entity, float cost)
    {
        if (!_stats.Contains(entity) || cost <= 0f)
        {
            return true;
        }

        ref StatsComponent stats = ref _stats.Get(entity);

        if (stats.CurrentStamina < cost)
        {
            return false;
        }

        stats.CurrentStamina -= cost;
        return true;
    }

    private void TickBuffers(float dt)
    {
        ReadOnlySpan<int> entities = _actions.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            ref ActionStateComponent state = ref _actions.Get(entities[i]);

            if (state.BufferedAction is null)
            {
                continue;
            }

            state.BufferTimer -= dt;

            if (state.BufferTimer <= 0f)
            {
                state.BufferedAction = null;
                state.BufferTimer = 0f;
            }
        }
    }

    private void ConsumeBufferedActions()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_actions.Contains(player))
            {
                continue;
            }

            ref ActionStateComponent state = ref _actions.Get(player);

            if (state.BufferedAction is not ActionState buffered || state.BufferTimer <= 0f)
            {
                continue;
            }

            if (!CanStartAction(in state))
            {
                continue;
            }

            // A failed start (for example without enough stamina) drops the queue instead of retrying.
            if (!TryBeginAction(player, ref state, buffered))
            {
                state.BufferedAction = null;
                state.BufferTimer = 0f;
            }
        }
    }

    /// <summary>
    /// Advances the phase timer and rolls any overshoot into the next phase, so one large frame can pass
    /// several zero-length phases without losing time.
    /// </summary>
    private void AdvanceAction(int entity, ref ActionStateComponent state, float dt)
    {
        if (!IsPhasedAction(state.CurrentState))
        {
            if (state.CurrentState == ActionState.Staggered)
            {
                state.PhaseTimer -= dt;

                if (state.PhaseTimer <= 0f)
                {
                    CompleteAction(ref state);
                }
            }

            return;
        }

        state.PhaseTimer -= dt;

        while (state.PhaseTimer <= 0f)
        {
            switch (state.CurrentPhase)
            {
                case ActionPhase.Windup:
                    state.CurrentPhase = ActionPhase.Active;
                    state.PhaseTimer += state.ActiveDuration;

                    if (state.CurrentState == ActionState.Backstep)
                    {
                        ApplyBackstepHop(entity);
                    }
                    else if (state.CurrentState == ActionState.Dodging)
                    {
                        PublishDodge(entity);
                    }

                    break;

                case ActionPhase.Active:
                    state.CurrentPhase = ActionPhase.Recovery;
                    state.PhaseTimer += state.RecoveryDuration;
                    break;

                default:
                    CompleteAction(ref state);
                    return;
            }
        }
    }

    private static void CompleteAction(ref ActionStateComponent state)
    {
        state.CurrentState = ActionState.Idle;
        state.CurrentPhase = ActionPhase.None;
        state.PhaseTimer = 0f;
    }

    /// <summary>
    /// Moves the entity 36u away from its facing direction on the active frame of the backstep (T7.2). The hop is a
    /// crisp displacement with no invulnerability frames, so it only changes spacing; the collision system runs
    /// after this system and resolves any wall overlap for collider entities.
    /// </summary>
    private void ApplyBackstepHop(int entity)
    {
        if (!_transforms.Contains(entity))
        {
            return;
        }

        ref TransformComponent transform = ref _transforms.Get(entity);
        Vector2 facing = transform.FacingDirection.LengthSquared() > 0f
            ? Vector2.Normalize(transform.FacingDirection)
            : new Vector2(0f, 1f);

        transform.Position -= facing * _tuning.Action.BackstepDistance;
        _events?.Publish(new BackstepEvent(entity, transform.Position));
    }

    private void PublishDodge(int entity)
    {
        Vector2 position = _transforms.TryGet(entity, out TransformComponent transform) ? transform.Position : Vector2.Zero;
        _events?.Publish(new DodgeEvent(entity, position));
    }

    /// <summary>Keeps Idle/Moving/Blocking in sync with movement and the block input while the entity is free.</summary>
    private void RefreshPassiveState(int entity, ref ActionStateComponent state)
    {
        if (state.CurrentPhase != ActionPhase.None || IsPhasedAction(state.CurrentState) || state.CurrentState == ActionState.Staggered)
        {
            return;
        }

        if (_players.Contains(entity) && _input.IsBlockHeld)
        {
            state.CurrentState = ActionState.Blocking;
            return;
        }

        state.CurrentState = IsMoving(entity) ? ActionState.Moving : ActionState.Idle;
    }

    private bool IsMoving(int entity)
    {
        return _velocities.TryGet(entity, out VelocityComponent velocity) && velocity.Velocity.LengthSquared() > 0f;
    }

    private void RegenerateStamina(int entity, in ActionStateComponent state, float dt)
    {
        if (state.CurrentState is not (ActionState.Idle or ActionState.Moving) || !_stats.Contains(entity))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(entity);

        float maxStamina = MathF.Max(stats.MaxStamina, 0f);
        float regenScale = MathF.Max(stats.StaminaRegenMultiplier, 0f);
        float regenerated = stats.CurrentStamina + (stats.StaminaRegenRate * regenScale * dt);
        stats.CurrentStamina = Math.Clamp(regenerated, 0f, maxStamina);
    }
}
