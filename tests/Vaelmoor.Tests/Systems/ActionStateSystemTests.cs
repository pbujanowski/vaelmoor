using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class ActionStateSystemTests
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly ActionStateSystem _system;

    public ActionStateSystemTests()
    {
        _input = new InputService(_source);
        _system = new ActionStateSystem(_entities, _input);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ActionStateSystem(null!, _input));
        Assert.Throws<ArgumentNullException>(() => new ActionStateSystem(_entities, null!));
    }

    [Fact]
    public void AttackInputStartsWindupAndSpendsStamina()
    {
        int player = CreatePlayer();

        Step(FrameTime, Keys.J);

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Attacking, state.CurrentState);
        Assert.Equal(ActionPhase.Windup, state.CurrentPhase);
        Assert.Equal(ActionStateSystem.AttackWindupDuration, state.WindupDuration);
        Assert.Equal(ActionStateSystem.AttackActiveDuration, state.ActiveDuration);
        Assert.Equal(ActionStateSystem.AttackRecoveryDuration, state.RecoveryDuration);
        Assert.False(state.HasHitThisSwing);
        Assert.Equal(100f - ActionStateSystem.AttackStaminaCost, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void ForgeWindupReductionShortensThePlayerAttackWindup()
    {
        int player = CreatePlayer();
        _entities.AddComponent(player, new EquipmentComponent { MainHandWindupReduction = 0.02f });

        Step(FrameTime, Keys.J);

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Attacking, state.CurrentState);
        Assert.Equal(ActionStateSystem.AttackWindupDuration - 0.02f, state.WindupDuration, 5);
    }

    [Fact]
    public void DodgeInputWhileMovingForwardStartsDodgeWithItsOwnTimings()
    {
        int player = CreatePlayer();

        Step(FrameTime, Keys.Space, Keys.D);

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Dodging, state.CurrentState);
        Assert.Equal(ActionPhase.Windup, state.CurrentPhase);
        Assert.Equal(ActionStateSystem.DodgeWindupDuration, state.WindupDuration);
        Assert.Equal(ActionStateSystem.DodgeActiveDuration, state.ActiveDuration);
        Assert.Equal(ActionStateSystem.DodgeRecoveryDuration, state.RecoveryDuration);
        Assert.Equal(100f - ActionStateSystem.DodgeStaminaCost, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void SpaceWhileStandingStillStartsTheGroundedQuickBackstep()
    {
        int player = CreatePlayer();

        Step(FrameTime, Keys.Space);

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Backstep, state.CurrentState);
        Assert.Equal(ActionPhase.Windup, state.CurrentPhase);
        Assert.Equal(ActionStateSystem.BackstepWindupDuration, state.WindupDuration);
        Assert.Equal(ActionStateSystem.BackstepActiveDuration, state.ActiveDuration);
        Assert.Equal(ActionStateSystem.BackstepRecoveryDuration, state.RecoveryDuration);
        Assert.Equal(100f - ActionStateSystem.BackstepStaminaCost, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void BackstepHopsAwayFromFacingOnItsActiveFrame()
    {
        int player = CreatePlayer();

        Step(FrameTime, Keys.Space);
        Assert.Equal(Vector2.Zero, _entities.GetPool<TransformComponent>().Get(player).Position);

        Step(ActionStateSystem.BackstepWindupDuration);

        Assert.Equal(-ActionStateSystem.BackstepDistance, _entities.GetPool<TransformComponent>().Get(player).Position.X, 3);
        Assert.Equal(0f, _entities.GetPool<TransformComponent>().Get(player).Position.Y, 3);
        Assert.Equal(ActionPhase.Active, StateOf(player).CurrentPhase);
    }

    [Fact]
    public void HoldingBackwardWithSpaceAlsoStartsTheBackstep()
    {
        int player = CreatePlayer();

        Step(FrameTime, Keys.Space, Keys.A);

        Assert.Equal(ActionState.Backstep, StateOf(player).CurrentState);
    }

    [Fact]
    public void AttackAdvancesWindupActiveRecoveryAndReturnsToIdle()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));

        Assert.Equal(ActionPhase.Windup, StateOf(player).CurrentPhase);

        _system.Update(ActionStateSystem.AttackWindupDuration);
        Assert.Equal(ActionState.Attacking, StateOf(player).CurrentState);
        Assert.Equal(ActionPhase.Active, StateOf(player).CurrentPhase);

        _system.Update(ActionStateSystem.AttackActiveDuration);
        Assert.Equal(ActionPhase.Recovery, StateOf(player).CurrentPhase);

        _system.Update(ActionStateSystem.AttackRecoveryDuration);
        Assert.Equal(ActionState.Idle, StateOf(player).CurrentState);
        Assert.Equal(ActionPhase.None, StateOf(player).CurrentPhase);
        Assert.Equal(0f, StateOf(player).PhaseTimer);
    }

    [Fact]
    public void OneLargeFrameCanRunThroughEveryPhase()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));

        _system.Update(1f);

        Assert.Equal(ActionState.Idle, StateOf(player).CurrentState);
        Assert.Equal(ActionPhase.None, StateOf(player).CurrentPhase);
    }

    [Fact]
    public void HasHitThisSwingSurvivesTheSwingAndResetsOnTheNextStart()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));
        _system.Update(ActionStateSystem.AttackWindupDuration);

        Pool().Get(player).HasHitThisSwing = true;
        _system.Update(ActionStateSystem.AttackActiveDuration);
        _system.Update(ActionStateSystem.AttackRecoveryDuration);
        Assert.True(StateOf(player).HasHitThisSwing);

        Assert.True(_system.TryStartAction(player, ActionState.Attacking));
        Assert.False(StateOf(player).HasHitThisSwing);
    }

    [Fact]
    public void EntityWithoutStatsCanStillAct()
    {
        int player = CreatePlayer(hasStats: false);

        Step(FrameTime, Keys.J);

        Assert.Equal(ActionState.Attacking, StateOf(player).CurrentState);
    }

    [Fact]
    public void AttackIsRejectedWithoutEnoughStamina()
    {
        int player = CreatePlayer(stamina: ActionStateSystem.AttackStaminaCost - 1f);

        Step(FrameTime, Keys.J);

        Assert.Equal(ActionState.Idle, StateOf(player).CurrentState);
        Assert.Equal(ActionPhase.None, StateOf(player).CurrentPhase);
        Assert.Equal(ActionStateSystem.AttackStaminaCost - 1f, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void ExactStaminaPaysForTheAction()
    {
        int player = CreatePlayer(stamina: ActionStateSystem.AttackStaminaCost);

        Step(FrameTime, Keys.J);

        Assert.Equal(ActionState.Attacking, StateOf(player).CurrentState);
        Assert.Equal(0f, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void StaminaRegeneratesWhileIdleAndClampsToMaximum()
    {
        int player = CreatePlayer(stamina: 50f, regen: 20f);

        _system.Update(1f);

        Assert.Equal(70f, StatsOf(player).CurrentStamina);

        _system.Update(10f);

        Assert.Equal(100f, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void StaminaDoesNotRegenerateDuringAnAction()
    {
        int player = CreatePlayer(regen: 20f);
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));

        _system.Update(0.05f);

        Assert.Equal(100f - ActionStateSystem.AttackStaminaCost, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void MovingEntityRegeneratesStaminaAndReportsMoving()
    {
        int player = CreatePlayer(stamina: 50f, regen: 20f, velocity: new Vector2(100f, 0f));

        _system.Update(0.5f);

        Assert.Equal(ActionState.Moving, StateOf(player).CurrentState);
        Assert.Equal(60f, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void InputPressedNearTheEndOfRecoveryChainsIntoTheNextAttack()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));
        _system.Update(ActionStateSystem.AttackWindupDuration);
        _system.Update(ActionStateSystem.AttackActiveDuration);
        _system.Update(ActionStateSystem.AttackRecoveryDuration - 0.1f);

        Step(FrameTime, Keys.J);
        Assert.Equal(ActionState.Attacking, StateOf(player).CurrentState);
        Assert.Equal(ActionPhase.Recovery, StateOf(player).CurrentPhase);
        Assert.Equal(ActionState.Attacking, StateOf(player).BufferedAction);

        for (int i = 0; i < 7; i++)
        {
            Step(FrameTime);
        }

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Attacking, state.CurrentState);
        Assert.Equal(ActionPhase.Windup, state.CurrentPhase);
        Assert.Null(state.BufferedAction);
        Assert.Equal(100f - (2f * ActionStateSystem.AttackStaminaCost), StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void InputPressedEarlyInRecoveryExpiresAfterTheBufferWindow()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));
        _system.Update(ActionStateSystem.AttackWindupDuration);
        _system.Update(ActionStateSystem.AttackActiveDuration);

        Step(FrameTime, Keys.J);
        Assert.Equal(ActionState.Attacking, StateOf(player).BufferedAction);

        Step(ActionStateSystem.InputBufferWindow + 0.01f);
        Assert.Null(StateOf(player).BufferedAction);
        Assert.Equal(ActionPhase.Recovery, StateOf(player).CurrentPhase);

        Step(ActionStateSystem.AttackRecoveryDuration);
        Assert.Equal(ActionState.Idle, StateOf(player).CurrentState);
        Assert.Equal(100f - ActionStateSystem.AttackStaminaCost, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void BufferedActionIsDroppedWhenStaminaRunsOut()
    {
        int player = CreatePlayer(regen: 0f);
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));
        _entities.GetPool<StatsComponent>().Get(player).CurrentStamina = ActionStateSystem.AttackStaminaCost - 1f;
        _system.Update(ActionStateSystem.AttackWindupDuration);
        _system.Update(ActionStateSystem.AttackActiveDuration);
        _system.Update(ActionStateSystem.AttackRecoveryDuration - 0.1f);

        Step(FrameTime, Keys.J);

        for (int i = 0; i < 7; i++)
        {
            Step(FrameTime);
        }

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Idle, state.CurrentState);
        Assert.Null(state.BufferedAction);
        Assert.Equal(0f, state.BufferTimer);
    }

    [Fact]
    public void EnemyActionsAdvanceWithoutPlayerInput()
    {
        int enemy = CreateEntity(new ActionStateComponent(ActionPhase.None));

        Assert.True(_system.TryStartAction(enemy, ActionState.Attacking));
        _system.Update(ActionStateSystem.AttackWindupDuration);

        Assert.Equal(ActionState.Attacking, StateOf(enemy).CurrentState);
        Assert.Equal(ActionPhase.Active, StateOf(enemy).CurrentPhase);

        Step(FrameTime, Keys.J);

        Assert.Equal(ActionState.Attacking, StateOf(enemy).CurrentState);
        Assert.Null(StateOf(enemy).BufferedAction);
    }

    [Fact]
    public void ConfiguredSwingTimingsArePreservedWhenTheActionStarts()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None)
        {
            WindupDuration = 0.75f,
            ActiveDuration = 0.1f,
            RecoveryDuration = 0.9f,
        });

        Assert.True(_system.TryStartAction(enemy, ActionState.Attacking));

        ActionStateComponent state = StateOf(enemy);
        Assert.Equal(0.75f, state.WindupDuration);
        Assert.Equal(0.1f, state.ActiveDuration);
        Assert.Equal(0.9f, state.RecoveryDuration);
        Assert.Equal(0.75f, state.PhaseTimer);
    }

    [Fact]
    public void ConfiguredSwingTimingsDriveThePhaseProgression()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None)
        {
            WindupDuration = 0.75f,
            ActiveDuration = 0.1f,
            RecoveryDuration = 0.9f,
        });
        Assert.True(_system.TryStartAction(enemy, ActionState.Attacking));

        _system.Update(0.5f);
        Assert.Equal(ActionPhase.Windup, StateOf(enemy).CurrentPhase);

        _system.Update(0.25f);
        Assert.Equal(ActionPhase.Active, StateOf(enemy).CurrentPhase);

        _system.Update(0.1f);
        Assert.Equal(ActionPhase.Recovery, StateOf(enemy).CurrentPhase);

        _system.Update(0.5f);
        Assert.Equal(ActionState.Attacking, StateOf(enemy).CurrentState);

        _system.Update(0.4f);
        Assert.Equal(ActionState.Idle, StateOf(enemy).CurrentState);
    }

    [Fact]
    public void MissingSwingTimingsFallBackToTheSharedDefaults()
    {
        int enemy = CreateEntity(new ActionStateComponent(ActionPhase.None));

        Assert.True(_system.TryStartAction(enemy, ActionState.Attacking));

        ActionStateComponent state = StateOf(enemy);
        Assert.Equal(ActionStateSystem.AttackWindupDuration, state.WindupDuration);
        Assert.Equal(ActionStateSystem.AttackActiveDuration, state.ActiveDuration);
        Assert.Equal(ActionStateSystem.AttackRecoveryDuration, state.RecoveryDuration);
    }

    [Fact]
    public void PartiallyConfiguredSwingKeepsOnlyTheConfiguredFields()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None)
        {
            WindupDuration = 0.6f,
        });

        Assert.True(_system.TryStartAction(enemy, ActionState.Attacking));

        ActionStateComponent state = StateOf(enemy);
        Assert.Equal(0.6f, state.WindupDuration);
        Assert.Equal(ActionStateSystem.AttackActiveDuration, state.ActiveDuration);
        Assert.Equal(ActionStateSystem.AttackRecoveryDuration, state.RecoveryDuration);
    }

    [Fact]
    public void NegativeConfiguredTimingsFallBackToTheSharedDefaults()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None)
        {
            WindupDuration = -1f,
            ActiveDuration = -1f,
            RecoveryDuration = -1f,
        });

        Assert.True(_system.TryStartAction(enemy, ActionState.Attacking));

        ActionStateComponent state = StateOf(enemy);
        Assert.Equal(ActionStateSystem.AttackWindupDuration, state.WindupDuration);
        Assert.Equal(ActionStateSystem.AttackActiveDuration, state.ActiveDuration);
        Assert.Equal(ActionStateSystem.AttackRecoveryDuration, state.RecoveryDuration);
    }

    [Fact]
    public void StaggeredEntityCannotActAndRecoversAfterItsTimer()
    {
        int enemy = CreateEntity(new ActionStateComponent(ActionState.Staggered, ActionPhase.None));
        Pool().Get(enemy).PhaseTimer = 0.5f;

        Assert.False(_system.TryStartAction(enemy, ActionState.Attacking));
        Assert.Equal(ActionState.Staggered, StateOf(enemy).CurrentState);

        _system.Update(0.5f);

        Assert.Equal(ActionState.Idle, StateOf(enemy).CurrentState);
        Assert.Equal(ActionPhase.None, StateOf(enemy).CurrentPhase);
    }

    [Fact]
    public void StaggeredPlayerIgnoresAttackInput()
    {
        int player = CreatePlayer();
        Pool().Get(player).CurrentState = ActionState.Staggered;
        Pool().Get(player).PhaseTimer = 0.5f;

        Step(FrameTime, Keys.J);

        Assert.Equal(ActionState.Staggered, StateOf(player).CurrentState);
        Assert.Null(StateOf(player).BufferedAction);
    }

    [Fact]
    public void TryStartActionRejectsUnknownEntityAndUnsupportedStates()
    {
        int player = CreatePlayer();

        Assert.False(_system.TryStartAction(999, ActionState.Attacking));
        Assert.False(_system.TryStartAction(player, ActionState.Idle));
        Assert.False(_system.TryStartAction(player, ActionState.Blocking));
        Assert.False(_system.TryStartAction(player, ActionState.Staggered));

        Assert.True(_system.TryStartAction(player, ActionState.Attacking));
        Assert.False(_system.TryStartAction(player, ActionState.Dodging));
    }

    [Fact]
    public void BlockInputSetsBlockingAndReleasingItReturnsToIdle()
    {
        int player = CreatePlayer();

        Step(FrameTime, Keys.K);
        Assert.Equal(ActionState.Blocking, StateOf(player).CurrentState);

        Step(FrameTime);
        Assert.Equal(ActionState.Idle, StateOf(player).CurrentState);
    }

    [Fact]
    public void BlockingPausesStaminaRegeneration()
    {
        int player = CreatePlayer(stamina: 50f, regen: 20f);

        Step(FrameTime, Keys.K);
        Assert.Equal(ActionState.Blocking, StateOf(player).CurrentState);
        Assert.Equal(50f, StatsOf(player).CurrentStamina);

        Step(FrameTime);
        Assert.Equal(ActionState.Idle, StateOf(player).CurrentState);
        Assert.Equal(50f + (20f * FrameTime), StatsOf(player).CurrentStamina, precision: 3);
    }

    [Fact]
    public void BufferedDodgeChainsAfterTheAttackRecovery()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));
        _system.Update(ActionStateSystem.AttackWindupDuration);
        _system.Update(ActionStateSystem.AttackActiveDuration);
        _system.Update(ActionStateSystem.AttackRecoveryDuration - 0.1f);

        Step(FrameTime, Keys.Space, Keys.D);
        Assert.Equal(ActionState.Dodging, StateOf(player).BufferedAction);

        for (int i = 0; i < 7; i++)
        {
            Step(FrameTime);
        }

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Dodging, state.CurrentState);
        Assert.Equal(ActionPhase.Windup, state.CurrentPhase);
        Assert.Null(state.BufferedAction);
        Assert.Equal(
            100f - ActionStateSystem.AttackStaminaCost - ActionStateSystem.DodgeStaminaCost,
            StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void BufferPressedDuringWindupExpiresBeforeRecoveryEnds()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));

        Step(FrameTime, Keys.J);
        Assert.Equal(ActionState.Attacking, StateOf(player).BufferedAction);

        Step(ActionStateSystem.AttackWindupDuration + ActionStateSystem.AttackActiveDuration);

        Assert.Null(StateOf(player).BufferedAction);
        Assert.Equal(ActionPhase.Recovery, StateOf(player).CurrentPhase);

        Step(ActionStateSystem.AttackRecoveryDuration);

        Assert.Equal(ActionState.Idle, StateOf(player).CurrentState);
        Assert.Equal(100f - ActionStateSystem.AttackStaminaCost, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void NegativeDeltaTimeIsIgnored()
    {
        int player = CreatePlayer();
        Assert.True(_system.TryStartAction(player, ActionState.Attacking));

        _system.Update(-1f);

        ActionStateComponent state = StateOf(player);
        Assert.Equal(ActionState.Attacking, state.CurrentState);
        Assert.Equal(ActionPhase.Windup, state.CurrentPhase);
        Assert.Equal(ActionStateSystem.AttackWindupDuration, state.PhaseTimer);
        Assert.Equal(100f - ActionStateSystem.AttackStaminaCost, StatsOf(player).CurrentStamina);
    }

    [Fact]
    public void ZeroLengthPhasesCompleteInsteadOfHanging()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new ActionStateComponent(ActionState.Attacking, ActionPhase.Windup));

        _system.Update(FrameTime);

        ActionStateComponent state = StateOf(enemy);
        Assert.Equal(ActionState.Idle, state.CurrentState);
        Assert.Equal(ActionPhase.None, state.CurrentPhase);
    }

    [Fact]
    public void NonPlayerNeverReactToPlayerInput()
    {
        int enemy = CreateEntity(new ActionStateComponent(ActionPhase.None));

        Step(FrameTime, Keys.J);
        Step(FrameTime, Keys.Space);

        Assert.Equal(ActionState.Idle, StateOf(enemy).CurrentState);
    }

    [Fact]
    public void CustomCombatTuningDrivesTimingsStaminaAndInputBuffer()
    {
        EntityManager entities = new();
        FakeInputSource source = new();
        InputService input = new(source);
        CombatTuningConfig config = new()
        {
            Action = new ActionTuning
            {
                AttackStaminaCost = 7f,
                AttackWindupDuration = 0.31f,
                AttackActiveDuration = 0.14f,
                AttackRecoveryDuration = 0.42f,
                InputBufferWindow = 0.25f,
            },
        };
        ActionStateSystem system = new(entities, input, combatConfig: config);

        int player = entities.CreateEntity();
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new TransformComponent(Vector2.Zero, new Vector2(1f, 0f)));
        entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });

        source.Keyboard = new KeyboardState(Keys.J);
        input.Update();
        system.Update(FrameTime);

        ActionStateComponent state = entities.GetPool<ActionStateComponent>().Get(player);
        Assert.Equal(ActionState.Attacking, state.CurrentState);
        Assert.Equal(0.31f, state.WindupDuration, 4);
        Assert.Equal(0.14f, state.ActiveDuration, 4);
        Assert.Equal(0.42f, state.RecoveryDuration, 4);
        Assert.Equal(100f - 7f, entities.GetPool<StatsComponent>().Get(player).CurrentStamina, 3);

        source.Keyboard = new KeyboardState(Keys.Space, Keys.D);
        input.Update();
        system.Update(FrameTime);

        ActionStateComponent buffered = entities.GetPool<ActionStateComponent>().Get(player);
        Assert.Equal(0.25f, buffered.BufferTimer, 4);
        Assert.Equal(ActionState.Dodging, buffered.BufferedAction);
    }

    private int CreatePlayer(
        bool hasStats = true,
        float stamina = 100f,
        float regen = 0f,
        Vector2 velocity = default)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new PlayerTagComponent());
        _entities.AddComponent(entity, new TransformComponent(Vector2.Zero, new Vector2(1f, 0f)));
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));

        if (hasStats)
        {
            _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
            {
                CurrentStamina = stamina,
                MaxStamina = 100f,
                StaminaRegenRate = regen,
            });
        }

        if (velocity != Vector2.Zero)
        {
            _entities.AddComponent(entity, new VelocityComponent(velocity, 100f));
        }

        return entity;
    }

    private int CreateEntity(ActionStateComponent actionState)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, actionState);
        return entity;
    }

    private void Step(float dt, params Keys[] keys)
    {
        _source.Keyboard = keys.Length == 0 ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();
        _system.Update(dt);
    }

    private ComponentPool<ActionStateComponent> Pool()
    {
        return _entities.GetPool<ActionStateComponent>();
    }

    private ActionStateComponent StateOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out ActionStateComponent state));
        return state;
    }

    private StatsComponent StatsOf(int entity)
    {
        Assert.True(_entities.TryGetComponent(entity, out StatsComponent stats));
        return stats;
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }
}
