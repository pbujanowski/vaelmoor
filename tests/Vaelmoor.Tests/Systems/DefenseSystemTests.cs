using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class DefenseSystemTests
{
    private const float FrameTime = 1f / 60f;

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _left = new(-1f, 0f);

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly DefenseSystem _system;
    private readonly MeleeCombatSystem _melee;
    private readonly List<DamageDealtEvent> _damageEvents = new();
    private readonly List<HitDefendedEvent> _defendedEvents = new();
    private readonly List<ShadowstepEvent> _shadowstepEvents = new();
    private readonly List<SnapShotFiredEvent> _snapShotEvents = new();

    public DefenseSystemTests()
    {
        _input = new InputService(_source);
        _system = new DefenseSystem(_entities, _events, _input);
        _melee = new MeleeCombatSystem(_entities, _events);

        _events.Subscribe<DamageDealtEvent>(_damageEvents.Add);
        _events.Subscribe<ShadowstepEvent>(_shadowstepEvents.Add);
        _events.Subscribe<SnapShotFiredEvent>(_snapShotEvents.Add);

        // Registered after the system so a test can also inspect the events that the defense system itself consumes.
        _events.Subscribe<HitDefendedEvent>(_defendedEvents.Add);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new DefenseSystem(null!, _events, _input));
        Assert.Throws<ArgumentNullException>(() => new DefenseSystem(_entities, null!, _input));
        Assert.Throws<ArgumentNullException>(() => new DefenseSystem(_entities, _events, null!));
    }

    [Fact]
    public void DisposeStopsTheSystemFromReactingToDefendedHits()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);
        SettleBlock();
        int subscribersBeforeDispose = _events.SubscriberCount<HitDefendedEvent>();

        _system.Dispose();
        StartAttack(attacker);
        _melee.Update(FrameTime);

        Assert.Equal(subscribersBeforeDispose - 1, _events.SubscriberCount<HitDefendedEvent>());
        Assert.Equal(DefenseOutcome.Blocked, Assert.Single(_defendedEvents).Outcome);
        Assert.Equal(100f, StaminaOf(defender), 3);
        Assert.Equal(ActionState.Attacking, StateOf(attacker).CurrentState);
    }

    [Fact]
    public void VanguardBlockCutsFrontalDamageToTheMultiplierAndSpendsStamina()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);

        SettleBlock();
        Assert.True(DefenseOf(defender).IsBlocking);

        StartAttack(attacker);
        _melee.Update(FrameTime);
        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage * DefenseSystem.BlockedDamageMultiplier, hit.Amount, 3);
        Assert.Equal(100f - hit.Amount, HealthOf(defender), 3);

        HitDefendedEvent defended = Assert.Single(_defendedEvents);
        Assert.Equal(DefenseOutcome.Blocked, defended.Outcome);
        Assert.Equal(100f - DefenseSystem.BlockStaminaCost, StaminaOf(defender), 3);
    }

    [Fact]
    public void BlockDoesNotReduceDamageFromBehind()
    {
        int attacker = CreateEntity(new Vector2(40f, 0f), Faction.HostileBeast, _left, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(Vector2.Zero, Faction.Player, new Vector2(0f, -1f), DefensiveStyle.ParryBlock);

        SettleBlock();
        StartAttack(attacker);
        _melee.Update(FrameTime);
        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, hit.Amount, 3);
        Assert.Empty(_defendedEvents);
        Assert.Equal(100f, StaminaOf(defender), 3);
    }

    [Fact]
    public void ParryInsideTheWindowRemovesDamageAndStaggersTheAttacker()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);

        Step(FrameTime, defenseOnly: true);
        StartAttack(attacker);

        _melee.Update(FrameTime);
        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(defender), 3);
        Assert.Equal(100f, StaminaOf(defender), 3);

        HitDefendedEvent defended = Assert.Single(_defendedEvents);
        Assert.Equal(DefenseOutcome.Parried, defended.Outcome);
        Assert.Equal(attacker, defended.AttackerId);

        ActionStateComponent attackerState = StateOf(attacker);
        Assert.Equal(ActionState.Staggered, attackerState.CurrentState);
        Assert.Equal(DefenseSystem.ParryStaggerDuration, attackerState.PhaseTimer, 3);
        Assert.Equal(0f, DefenseOf(defender).ParryWindowRemaining, 3);
    }

    [Fact]
    public void ParryWindowClosesAfterItsDuration()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);

        Step(FrameTime, defenseOnly: true);
        _system.Update(DefenseSystem.ParryWindow + 0.01f);
        Assert.Equal(0f, DefenseOf(defender).ParryWindowRemaining, 3);

        StartAttack(attacker);
        _melee.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(DefenseOutcome.Blocked, Assert.Single(_defendedEvents).Outcome);
        Assert.True(hit.Amount > 0f);
    }

    [Fact]
    public void OnlyOneHitIsParriedPerPress()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);

        Step(FrameTime, defenseOnly: true);
        _entities.GetPool<DefenseComponent>().Get(defender).ParryWindowRemaining = 0f;
        StartAttack(attacker);

        _melee.Update(FrameTime);

        Assert.Equal(DefenseOutcome.Blocked, Assert.Single(_defendedEvents).Outcome);
    }

    [Fact]
    public void BlockStaminaCostThatEmptiesTheBarStaggersTheDefender()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);
        _entities.GetPool<StatsComponent>().Get(defender).CurrentStamina = DefenseSystem.BlockStaminaCost;

        SettleBlock();
        StartAttack(attacker);
        _melee.Update(FrameTime);
        _system.Update(FrameTime);

        Assert.Equal(0f, StaminaOf(defender), 3);

        ActionStateComponent defenderState = StateOf(defender);
        Assert.Equal(ActionState.Staggered, defenderState.CurrentState);
        Assert.Equal(DefenseSystem.StaminaBreakStaggerDuration, defenderState.PhaseTimer, 3);
        Assert.False(DefenseOf(defender).IsBlocking);
    }

    [Fact]
    public void BlockingWithoutStaminaStaggersTheEntity()
    {
        int defender = CreateEntity(Vector2.Zero, Faction.Player, _left, DefensiveStyle.ParryBlock);
        _entities.GetPool<StatsComponent>().Get(defender).CurrentStamina = 0f;

        _system.Update(FrameTime);

        Assert.Equal(ActionState.Staggered, StateOf(defender).CurrentState);
        Assert.Equal(DefenseSystem.StaminaBreakStaggerDuration, StateOf(defender).PhaseTimer, 3);
        Assert.False(DefenseOf(defender).IsBlocking);
    }

    [Fact]
    public void InvulnerabilityFramesEvadeTheHitAndSkipDamageEvents()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);
        _entities.GetPool<DefenseComponent>().Get(defender).InvulnerabilityRemaining = 0.2f;
        StartAttack(attacker);

        _melee.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(defender), 3);
        Assert.Equal(DefenseOutcome.Evaded, Assert.Single(_defendedEvents).Outcome);
    }

    [Fact]
    public void InvulnerabilityFramesDecay()
    {
        int defender = CreateEntity(Vector2.Zero, Faction.Player, _left, DefensiveStyle.ParryBlock);
        _entities.GetPool<DefenseComponent>().Get(defender).InvulnerabilityRemaining = 0.2f;

        _system.Update(FrameTime);
        Assert.Equal(0.2f - FrameTime, DefenseOf(defender).InvulnerabilityRemaining, 3);

        _system.Update(1f);
        Assert.Equal(0f, DefenseOf(defender).InvulnerabilityRemaining, 3);
    }

    [Fact]
    public void NonParryClassesDoNotReduceDamageByBlocking()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);

        Step(FrameTime, defenseOnly: true);
        Assert.False(DefenseOf(defender).IsBlocking);

        StartAttack(attacker);
        _melee.Update(FrameTime);

        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, Assert.Single(_damageEvents).Amount, 3);
        Assert.Empty(_defendedEvents);
    }

    [Fact]
    public void StalkerDodgeNearAnAttackerTeleportsBehindItWithInvulnerability()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateEntity(new Vector2(60f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        StartAttack(attacker);
        StartDodge(stalker);

        Step(FrameTime, defenseOnly: true, pressDodge: true);

        Assert.Equal(new Vector2(-DefenseSystem.ShadowstepDistance, 0f), PositionOf(stalker));
        Assert.Equal(100f - DefenseSystem.ShadowstepStaminaCost, StaminaOf(stalker), 3);
        Assert.Equal(DefenseSystem.ShadowstepInvulnerability, DefenseOf(stalker).InvulnerabilityRemaining, 3);

        ShadowstepEvent step = Assert.Single(_shadowstepEvents);
        Assert.Equal(stalker, step.DefenderId);
        Assert.Equal(attacker, step.AttackerId);
    }

    [Fact]
    public void ShadowstepNeedsAnAttackingEnemyInRange()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateEntity(new Vector2(300f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        StartAttack(attacker);
        StartDodge(stalker);

        Step(FrameTime, defenseOnly: true, pressDodge: true);

        Assert.Equal(new Vector2(300f, 0f), PositionOf(stalker));
        Assert.Equal(100f, StaminaOf(stalker), 3);
        Assert.Empty(_shadowstepEvents);
    }

    [Fact]
    public void ShadowstepNeedsStamina()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateEntity(new Vector2(60f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        _entities.GetPool<StatsComponent>().Get(stalker).CurrentStamina = DefenseSystem.ShadowstepStaminaCost - 1f;
        StartAttack(attacker);
        StartDodge(stalker);

        Step(FrameTime, defenseOnly: true, pressDodge: true);

        Assert.Equal(new Vector2(60f, 0f), PositionOf(stalker));
        Assert.Equal(DefenseSystem.ShadowstepStaminaCost - 1f, StaminaOf(stalker), 3);
        Assert.Empty(_shadowstepEvents);
    }

    [Fact]
    public void ParryDoesNotTriggerFromBehind()
    {
        int attacker = CreateEntity(new Vector2(40f, 0f), Faction.HostileBeast, _left, DefensiveStyle.ParryBlock);
        int defender = CreateEntity(Vector2.Zero, Faction.Player, new Vector2(0f, -1f), DefensiveStyle.ParryBlock);

        Step(FrameTime, defenseOnly: true);
        StartAttack(attacker);
        _melee.Update(FrameTime);

        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, Assert.Single(_damageEvents).Amount, 3);
        Assert.Empty(_defendedEvents);
    }

    [Fact]
    public void ShadowstepDoesNotTriggerWhileAttacking()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateEntity(new Vector2(60f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        StartAttack(attacker);
        StartAttack(stalker);

        Step(FrameTime, defenseOnly: true, pressDodge: true);

        Assert.Empty(_shadowstepEvents);
        Assert.Equal(new Vector2(60f, 0f), PositionOf(stalker));
        Assert.Equal(100f, StaminaOf(stalker), 3);
    }

    [Fact]
    public void ShadowstepAlsoTriggersFromABlockPress()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateEntity(new Vector2(60f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        StartAttack(attacker);

        Step(FrameTime, defenseOnly: true, holdBlock: true);

        Assert.Single(_shadowstepEvents);
        Assert.Equal(new Vector2(-DefenseSystem.ShadowstepDistance, 0f), PositionOf(stalker));
    }

    [Fact]
    public void ShadowstepDoesNotRepeatWhileBlockIsHeld()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateEntity(new Vector2(60f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        StartAttack(attacker);

        Step(FrameTime, defenseOnly: true, holdBlock: true);
        Vector2 landing = PositionOf(stalker);

        Step(FrameTime, defenseOnly: true, holdBlock: true);

        Assert.Single(_shadowstepEvents);
        Assert.Equal(landing, PositionOf(stalker));
    }

    [Fact]
    public void WitchHunterDodgeGrantsInvulnerabilityAndFiresOneSnapShot()
    {
        int target = CreateEntity(new Vector2(120f, 0f), Faction.HostileBeast, _left, DefensiveStyle.ParryBlock);
        int hunter = CreateEntity(Vector2.Zero, Faction.Player, _right, DefensiveStyle.SnapShotDodge);
        StartDodge(hunter);

        Step(FrameTime, defenseOnly: true, pressDodge: true);

        Assert.Equal(DefenseSystem.SnapShotInvulnerability, DefenseOf(hunter).InvulnerabilityRemaining, 3);

        SnapShotFiredEvent shot = Assert.Single(_snapShotEvents);
        Assert.Equal(hunter, shot.ShooterId);
        Assert.Equal(target, shot.TargetId);
        Assert.Equal(1f, shot.Direction.X, 3);
        Assert.Equal(DefenseSystem.SnapShotDamage, shot.Damage, 3);
        Assert.Equal(DefenseSystem.SnapShotSlowFactor, shot.SlowFactor, 3);
        Assert.Equal(DefenseSystem.SnapShotSlowDuration, shot.SlowDuration, 3);

        Step(FrameTime, defenseOnly: true, pressDodge: false);

        Assert.Single(_snapShotEvents);
    }

    [Fact]
    public void SnapShotSkipsEnemiesBehindTheShooter()
    {
        int hunter = CreateEntity(Vector2.Zero, Faction.Player, _right, DefensiveStyle.SnapShotDodge);
        CreateEntity(new Vector2(-120f, 0f), Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        StartDodge(hunter);

        Step(FrameTime, defenseOnly: true, pressDodge: true);

        Assert.Empty(_snapShotEvents);
        Assert.Equal(DefenseSystem.SnapShotInvulnerability, DefenseOf(hunter).InvulnerabilityRemaining, 3);
    }

    [Fact]
    public void SnapShotIsFiredAgainByTheNextDodge()
    {
        CreateEntity(new Vector2(120f, 0f), Faction.HostileBeast, _left, DefensiveStyle.ParryBlock);
        int hunter = CreateEntity(Vector2.Zero, Faction.Player, _right, DefensiveStyle.SnapShotDodge);
        StartDodge(hunter);

        Step(FrameTime, defenseOnly: true, pressDodge: true);
        Assert.Single(_snapShotEvents);

        EndDodge(hunter);
        Step(FrameTime, defenseOnly: true);
        StartDodge(hunter);
        Step(FrameTime, defenseOnly: true);

        Assert.Equal(2, _snapShotEvents.Count);
    }

    [Fact]
    public void ClassMechanicIgnoresInputFromNonPlayerEntities()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int enemy = CreateEntity(new Vector2(60f, 0f), Faction.HostileMonster, _left, DefensiveStyle.Shadowstep);
        _entities.GetPool<ActionStateComponent>().Get(enemy).CurrentState = ActionState.Idle;
        StartAttack(attacker);

        Step(FrameTime, defenseOnly: true, pressDodge: true);

        Assert.Empty(_shadowstepEvents);
        Assert.Equal(new Vector2(60f, 0f), PositionOf(enemy));
    }

    [Fact]
    public void NegativeDeltaTimeDoesNotAdvanceTimers()
    {
        int defender = CreateEntity(Vector2.Zero, Faction.Player, _left, DefensiveStyle.ParryBlock);
        _entities.GetPool<DefenseComponent>().Get(defender).InvulnerabilityRemaining = 0.2f;

        _system.Update(-1f);

        Assert.Equal(0.2f, DefenseOf(defender).InvulnerabilityRemaining, 3);
    }

    [Fact]
    public void EntityWithoutDefenseComponentTakesFullDamage()
    {
        int attacker = CreateEntity(Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int target = _entities.CreateEntity();
        _entities.AddComponent(target, new TransformComponent(new Vector2(40f, 0f), _left));
        _entities.AddComponent(target, new ActionStateComponent(ActionState.Blocking, ActionPhase.None));
        _entities.AddComponent(target, new FactionComponent(Faction.Player));
        _entities.AddComponent(target, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        StartAttack(attacker);

        _melee.Update(FrameTime);

        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, Assert.Single(_damageEvents).Amount, 3);
    }

    /// <summary>Runs two defense frames: the first block press opens the parry window, the second one lets it close.</summary>
    private void SettleBlock()
    {
        Step(FrameTime, defenseOnly: true);
        _system.Update(DefenseSystem.ParryWindow + 0.01f);
    }

    private void Step(float dt, bool defenseOnly, bool pressDodge = false, bool holdBlock = false)
    {
        Keys[] keys = holdBlock
            ? new[] { InputService.BlockKey }
            : pressDodge
                ? new[] { InputService.DodgeKey }
                : Array.Empty<Keys>();

        _source.Keyboard = keys.Length == 0 ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();

        if (!defenseOnly)
        {
            _melee.Update(dt);
        }

        _system.Update(dt);
    }

    private int CreateEntity(Vector2 position, Faction faction, Vector2 facing, DefensiveStyle style)
    {
        int entity = _entities.CreateEntity();

        _entities.AddComponent(entity, new TransformComponent(position, facing));
        _entities.AddComponent(entity, new ActionStateComponent(ActionState.Blocking, ActionPhase.None));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new StatsComponent(style.ToString(), style)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });
        _entities.AddComponent(entity, new FactionComponent(faction));
        _entities.AddComponent(entity, new DefenseComponent(style));

        if (faction == Faction.Player)
        {
            _entities.AddComponent(entity, new PlayerTagComponent());
        }

        return entity;
    }

    private void StartAttack(int entity)
    {
        ref ActionStateComponent state = ref StateOfRef(entity);
        state.CurrentState = ActionState.Attacking;
        state.CurrentPhase = ActionPhase.Active;
        state.HasHitThisSwing = false;
    }

    private void StartDodge(int entity)
    {
        ref ActionStateComponent state = ref StateOfRef(entity);
        state.CurrentState = ActionState.Dodging;
        state.CurrentPhase = ActionPhase.Windup;
        state.PhaseTimer = ActionStateSystem.DodgeWindupDuration;
    }

    private void EndDodge(int entity)
    {
        ref ActionStateComponent state = ref StateOfRef(entity);
        state.CurrentState = ActionState.Idle;
        state.CurrentPhase = ActionPhase.None;
        state.PhaseTimer = 0f;
    }

    private ref ActionStateComponent StateOfRef(int entity)
    {
        return ref _entities.GetPool<ActionStateComponent>().Get(entity);
    }

    private ActionStateComponent StateOf(int entity)
    {
        return _entities.GetPool<ActionStateComponent>().Get(entity);
    }

    private DefenseComponent DefenseOf(int entity)
    {
        return _entities.GetPool<DefenseComponent>().Get(entity);
    }

    private Vector2 PositionOf(int entity)
    {
        return _entities.GetPool<TransformComponent>().Get(entity).Position;
    }

    private float HealthOf(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity).CurrentHealth;
    }

    private float StaminaOf(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity).CurrentStamina;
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
