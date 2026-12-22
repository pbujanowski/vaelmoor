using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

/// <summary>
/// Gothic rhythmic combat gate for T7.1b: directional guards of the player and the intelligent humanoids, the guard
/// clank, the flanking and post-recovery bypass windows, the guard break stagger and the detached weapon pose layer.
/// </summary>
public sealed class GothicCombatTests : IDisposable
{
    private const float FrameTime = 1f / 60f;

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _left = new(-1f, 0f);

    /// <summary>Facing 120 degrees away from the hit direction: a flanking strike, but not a backstab.</summary>
    private static readonly Vector2 _flankFacing = new(0.5f, -0.866f);

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly Camera2D _camera = new(1280, 720);
    private readonly InputService _input = new();
    private readonly List<GuardClankEvent> _clanks = new();
    private readonly MeleeCombatSystem _combat;
    private readonly DefenseSystem _defense;
    private readonly AnimationSystem _animation;

    public GothicCombatTests()
    {
        _events.Subscribe<GuardClankEvent>(_clanks.Add);
        _combat = new MeleeCombatSystem(_entities, _events, _camera);
        _defense = new DefenseSystem(_entities, _events, _input);
        _animation = new AnimationSystem(_entities);
    }

    public void Dispose()
    {
        _animation.Dispose();
    }

    [Fact]
    public void FrontalStrikeOnARaisedGuardClanksForReducedDamageAndBuildsTheMeter()
    {
        int attacker = CreateAttacker(Vector2.Zero, _right);
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _left);

        _defense.Update(FrameTime);
        _combat.Update(FrameTime);

        GuardClankEvent clank = Assert.Single(_clanks);
        Assert.Equal(enemy, clank.DefenderId);
        Assert.Equal(attacker, clank.AttackerId);
        Assert.Equal(1f, clank.HitDirection.X, 3);

        float expectedDamage = MeleeCombatSystem.DefaultBaseDamage * MeleeCombatSystem.GuardDamageMultiplier;
        Assert.Equal(100f - expectedDamage, HealthOf(enemy), 3);
        Assert.True(GuardMeterOf(enemy) > 0f, "A clanged strike must wear the guard down.");
    }

    [Fact]
    public void FlankingStrikeOutsideOneHundredTenDegreesBypassesTheGuard()
    {
        CreateAttacker(Vector2.Zero, _right);
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _flankFacing);

        _defense.Update(FrameTime);
        _combat.Update(FrameTime);

        Assert.Empty(_clanks);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(enemy), 3);
        Assert.Equal(0f, GuardMeterOf(enemy));
    }

    [Fact]
    public void GuardDropsForTheCounterWindowRightAfterTheOwnAttackRecovery()
    {
        CreateAttacker(Vector2.Zero, _right);
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _left);

        _defense.Update(FrameTime);
        Assert.True(IsGuarding(enemy), "The guard must be up before the enemy attacks.");

        SetState(enemy, ActionState.Attacking, ActionPhase.Recovery);
        _defense.Update(FrameTime);
        Assert.False(IsGuarding(enemy), "An attacking enemy cannot guard.");

        SetState(enemy, ActionState.Idle, ActionPhase.None);
        _defense.Update(FrameTime);

        Assert.False(IsGuarding(enemy), "The guard must stay down right after the own recovery.");
        Assert.Equal(DefenseSystem.PostAttackGuardDrop, GuardDropOf(enemy), 3);

        _combat.Update(FrameTime);

        Assert.Empty(_clanks);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(enemy), 3);
    }

    [Fact]
    public void GuardMeterAtTheThresholdStaggersTheHolderAndResets()
    {
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _left);

        _defense.Update(FrameTime);

        ref DefenseComponent defense = ref _entities.GetPool<DefenseComponent>().Get(enemy);
        defense.GuardBreakMeter = DefenseSystem.GuardBreakThreshold;
        _defense.Update(FrameTime);

        Assert.Equal(ActionState.Staggered, StateOf(enemy).CurrentState);
        Assert.Equal(0f, GuardMeterOf(enemy));
        Assert.False(IsGuarding(enemy));
    }

    [Fact]
    public void FullGuardMeterStillBreaksWhenTheGuardComesDownOnTheSameFrame()
    {
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _left);

        _defense.Update(FrameTime);
        Assert.True(IsGuarding(enemy), "The guard must be up before the break.");

        // The holder starts its own attack as the meter fills: the guard comes down, but the full meter must still stagger.
        _entities.GetPool<DefenseComponent>().Get(enemy).GuardBreakMeter = DefenseSystem.GuardBreakThreshold;
        SetState(enemy, ActionState.Attacking, ActionPhase.Windup);
        _defense.Update(FrameTime);

        Assert.Equal(ActionState.Staggered, StateOf(enemy).CurrentState);
        Assert.Equal(0f, GuardMeterOf(enemy));
    }

    [Fact]
    public void RepeatedFrontalHitsBreakTheGuardStanceOpen()
    {
        int attacker = CreateAttacker(Vector2.Zero, _right);
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _left);

        _defense.Update(FrameTime);

        // 10 damage per strike builds (10 * 2.5) + 5 = 30 meter, so the fourth clank breaks the stance.
        for (int swing = 0; swing < 4; swing++)
        {
            ResetSwing(attacker);
            _combat.Update(FrameTime);
            _defense.Update(FrameTime);
        }

        Assert.Equal(4, _clanks.Count);
        Assert.Equal(ActionState.Staggered, StateOf(enemy).CurrentState);
    }

    [Theory]
    [InlineData("wpn_sword", WeaponPose.WindupOverhead)]
    [InlineData("wpn_halberd", WeaponPose.WindupOverhead)]
    [InlineData("wpn_dagger", WeaponPose.WindupSide)]
    [InlineData("wpn_crossbow", WeaponPose.WindupSide)]
    public void WeaponPoseReadsTheIncomingStrike(string weaponKey, WeaponPose expected)
    {
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _left);
        _entities.AddComponent(enemy, new VisualTransformComponent(weaponKey, "shd_iron"));

        SetState(enemy, ActionState.Attacking, ActionPhase.Windup);
        _animation.Update(FrameTime);

        Assert.Equal(expected, PoseOf(enemy));
    }

    [Fact]
    public void WeaponPoseFollowsGuardFollowThroughAndStagger()
    {
        int enemy = CreateGuardedEnemy(Vector2.Zero, _right);
        _entities.AddComponent(enemy, new VisualTransformComponent("wpn_sword", "shd_iron"));

        _defense.Update(FrameTime);
        _animation.Update(FrameTime);
        Assert.Equal(WeaponPose.GuardRaised, PoseOf(enemy));

        SetState(enemy, ActionState.Attacking, ActionPhase.Active);
        _animation.Update(FrameTime);
        Assert.Equal(WeaponPose.StrikeFollowThrough, PoseOf(enemy));

        SetState(enemy, ActionState.Staggered, ActionPhase.None);
        _animation.Update(FrameTime);
        Assert.Equal(WeaponPose.Staggered, PoseOf(enemy));

        SetState(enemy, ActionState.Idle, ActionPhase.None);
        _entities.GetPool<DefenseComponent>().Get(enemy).WantsGuard = false;
        _defense.Update(FrameTime);
        _animation.Update(FrameTime);
        Assert.Equal(WeaponPose.Idle, PoseOf(enemy));
    }

    [Fact]
    public void GuardRaisedMovesTheWeaponSocketInFrontOfAnIdleSocket()
    {
        Vector2 facing = _right;
        Vector2 idle = WeaponPoseRules.ResolveWeaponSocket(facing, WeaponPose.Idle);
        Vector2 guard = WeaponPoseRules.ResolveWeaponSocket(facing, WeaponPose.GuardRaised);

        Assert.True(guard.X > idle.X, "The raised guard must reach further forward than the idle stance.");
        Assert.True(WeaponPoseRules.ResolveWeaponAngle(facing, WeaponPose.GuardRaised)
            != WeaponPoseRules.ResolveWeaponAngle(facing, WeaponPose.Idle));
    }

    [Fact]
    public void HumanoidEnemyRaisesItsGuardAgainstAnApproachingPlayer()
    {
        EntityManager entities = new();
        EventBus events = new();
        InputService input = new();
        ActionStateSystem actionStates = new(entities, input);
        AISystem ai = new(entities, actionStates);

        int enemy = entities.CreateEntity();
        entities.AddComponent(enemy, new TransformComponent(Vector2.Zero, _right));
        entities.AddComponent(enemy, new VelocityComponent(100f));
        entities.AddComponent(enemy, new FactionComponent(Faction.HostileBandit));
        entities.AddComponent(enemy, new AIComponent("Human", Vector2.Zero, 300f, 40f));
        entities.AddComponent(enemy, new StatsComponent("DeserterBandit", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(enemy, new DefenseComponent(DefensiveStyle.ParryBlock) { GuardCapable = true });

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(new Vector2(70f, 0f), _left));
        entities.AddComponent(player, new VelocityComponent(180f) { Velocity = new Vector2(-180f, 0f) });
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });

        ai.Update(FrameTime);
        Assert.True(entities.GetPool<DefenseComponent>().Get(enemy).WantsGuard);

        DefenseSystem defense = new(entities, events, input);
        defense.Update(FrameTime);

        Assert.True(entities.GetPool<DefenseComponent>().Get(enemy).IsGuarding);
    }

    [Fact]
    public void BeastWithoutGuardCapabilityNeverRaisesAGuard()
    {
        int enemy = CreateGuardedEnemy(new Vector2(40f, 0f), _left);
        _entities.GetPool<DefenseComponent>().Get(enemy).GuardCapable = false;

        _defense.Update(FrameTime);

        Assert.False(IsGuarding(enemy));
    }

    private int CreateAttacker(Vector2 position, Vector2 facing)
    {
        int entity = _entities.CreateEntity();

        _entities.AddComponent(entity, new TransformComponent(position, facing));
        _entities.AddComponent(entity, new VelocityComponent(180f));
        _entities.AddComponent(entity, new PlayerTagComponent());
        _entities.AddComponent(entity, new FactionComponent(Faction.Player));
        _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(entity, new ActionStateComponent(ActionState.Attacking, ActionPhase.Active));

        return entity;
    }

    private int CreateGuardedEnemy(Vector2 position, Vector2 facing)
    {
        int entity = _entities.CreateEntity();

        _entities.AddComponent(entity, new TransformComponent(position, facing));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new FactionComponent(Faction.HostileBandit));
        _entities.AddComponent(entity, new StatsComponent("DeserterBandit", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(entity, new DefenseComponent(DefensiveStyle.ParryBlock)
        {
            GuardCapable = true,
            WantsGuard = true,
        });

        return entity;
    }

    private void ResetSwing(int attacker)
    {
        ref ActionStateComponent action = ref _entities.GetPool<ActionStateComponent>().Get(attacker);
        action.CurrentState = ActionState.Attacking;
        action.CurrentPhase = ActionPhase.Active;
        action.HasHitThisSwing = false;
    }

    private void SetState(int entity, ActionState state, ActionPhase phase)
    {
        ref ActionStateComponent action = ref _entities.GetPool<ActionStateComponent>().Get(entity);
        action.CurrentState = state;
        action.CurrentPhase = phase;
    }

    private ActionStateComponent StateOf(int entity)
    {
        return _entities.GetPool<ActionStateComponent>().Get(entity);
    }

    private float HealthOf(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity).CurrentHealth;
    }

    private float GuardMeterOf(int entity)
    {
        return _entities.GetPool<DefenseComponent>().Get(entity).GuardBreakMeter;
    }

    private float GuardDropOf(int entity)
    {
        return _entities.GetPool<DefenseComponent>().Get(entity).GuardDropRemaining;
    }

    private bool IsGuarding(int entity)
    {
        return _entities.GetPool<DefenseComponent>().Get(entity).IsGuarding;
    }

    private WeaponPose PoseOf(int entity)
    {
        return _entities.GetPool<VisualTransformComponent>().Get(entity).CurrentWeaponPose;
    }

    [Fact]
    public void CustomCombatTuningDrivesBackstabAndGuardMultipliers()
    {
        EntityManager entities = new();
        EventBus events = new();
        InputService input = new();
        CombatTuningConfig config = new()
        {
            Melee = new MeleeTuning
            {
                BackstabMultiplier = 2f,
                GuardDamageMultiplier = 0.5f,
            },
        };
        MeleeCombatSystem combat = new(entities, events, combatConfig: config);
        DefenseSystem defense = new(entities, events, input, combatConfig: config);

        int attacker = entities.CreateEntity();
        entities.AddComponent(attacker, new TransformComponent(Vector2.Zero, _right));
        entities.AddComponent(attacker, new VelocityComponent(180f));
        entities.AddComponent(attacker, new PlayerTagComponent());
        entities.AddComponent(attacker, new FactionComponent(Faction.Player));
        entities.AddComponent(attacker, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        entities.AddComponent(attacker, new ActionStateComponent(ActionState.Attacking, ActionPhase.Active));

        // Target faces the same way as the attacker, so the strike lands from behind as a backstab.
        int backstabTarget = entities.CreateEntity();
        entities.AddComponent(backstabTarget, new TransformComponent(new Vector2(40f, 0f), _right));
        entities.AddComponent(backstabTarget, new VelocityComponent(100f));
        entities.AddComponent(backstabTarget, new FactionComponent(Faction.HostileBeast));
        entities.AddComponent(backstabTarget, new StatsComponent("Wolf", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        entities.AddComponent(backstabTarget, new ActionStateComponent(ActionPhase.None));

        combat.Update(FrameTime);

        float backstabDamage = MeleeCombatSystem.DefaultBaseDamage * config.Melee.BackstabMultiplier;
        Assert.Equal(100f - backstabDamage, entities.GetPool<StatsComponent>().Get(backstabTarget).CurrentHealth, 3);

        // A guarded enemy facing the attacker takes the custom guard multiplier instead of the backstab multiplier.
        entities.GetPool<ActionStateComponent>().Get(attacker).HasHitThisSwing = false;
        int guarded = entities.CreateEntity();
        entities.AddComponent(guarded, new TransformComponent(new Vector2(40f, 0f), _left));
        entities.AddComponent(guarded, new VelocityComponent(100f));
        entities.AddComponent(guarded, new FactionComponent(Faction.HostileBandit));
        entities.AddComponent(guarded, new StatsComponent("DeserterBandit", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        entities.AddComponent(guarded, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(guarded, new DefenseComponent(DefensiveStyle.ParryBlock)
        {
            GuardCapable = true,
            WantsGuard = true,
        });

        defense.Update(FrameTime);
        combat.Update(FrameTime);

        float guardedDamage = MeleeCombatSystem.DefaultBaseDamage * config.Melee.GuardDamageMultiplier;
        Assert.Equal(100f - guardedDamage, entities.GetPool<StatsComponent>().Get(guarded).CurrentHealth, 3);
    }

    [Fact]
    public void SteadyStateCombatAndDefenseUpdateAllocatesNothing()
    {
        int attacker = CreateAttacker(Vector2.Zero, _right);
        CreateGuardedEnemy(new Vector2(40f, 0f), _left);

        for (int i = 0; i < 10; i++)
        {
            _defense.Update(FrameTime);
            _combat.Update(FrameTime);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            _defense.Update(FrameTime);
            _combat.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.True(_entities.GetPool<ActionStateComponent>().Get(attacker).HasHitThisSwing);
    }

    [Fact]
    public void IdleVisualTransformReturnsToZeroOffsetAndUnitScaleWithoutMutatingPosition()
    {
        Vector2 position = new(120f, 80f);
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position, _right));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new ActionStateComponent(ActionState.Idle, ActionPhase.None));
        _entities.AddComponent(entity, new SpriteAnimationComponent(AnimationClip.Idle));
        _entities.AddComponent(entity, new VisualTransformComponent("wpn_sword"));
        _entities.AddComponent(entity, new DefenseComponent(DefensiveStyle.ParryBlock));

        ref VisualTransformComponent visual = ref _entities.GetPool<VisualTransformComponent>().Get(entity);
        visual.VisualOffset = new Vector2(9f, -4f);
        visual.Scale = new Vector2(2f, 0.5f);
        visual.RotationRadians = 0.4f;
        visual.FlashAlpha = 1f;
        visual.FlashTint = KinematicsRules.WarmGlintColor;
        visual.WalkCycleTime = 2f;

        _animation.Update(FrameTime);

        visual = ref _entities.GetPool<VisualTransformComponent>().Get(entity);
        Assert.Equal(Vector2.Zero, visual.VisualOffset);
        Assert.Equal(Vector2.One, visual.Scale);
        Assert.Equal(0f, visual.RotationRadians);
        Assert.Equal(0f, visual.FlashAlpha);
        Assert.Equal(Color.White, visual.FlashTint);
        Assert.Equal(WeaponPose.Idle, visual.CurrentWeaponPose);
        Assert.Equal(position, _entities.GetPool<TransformComponent>().Get(entity).Position);
    }

    [Fact]
    public void WindupPullsBackSquashesAndEmitsAOneFrameGlintOnceBeforeActive()
    {
        List<TelegraphGlintEvent> glints = new();
        _events.Subscribe<TelegraphGlintEvent>(glints.Add);
        AnimationSystem animation = new(_entities, _events);

        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(new Vector2(50f, 50f), _right));
        _entities.AddComponent(entity, new ActionStateComponent(ActionState.Attacking, ActionPhase.Windup)
        {
            PhaseTimer = 0.3f,
        });
        _entities.AddComponent(entity, new VisualTransformComponent("wpn_sword", "shd_iron"));

        animation.Update(FrameTime);

        VisualTransformComponent visual = _entities.GetPool<VisualTransformComponent>().Get(entity);
        Assert.Equal(-KinematicsRules.WindupPullBack, visual.VisualOffset.X, 3);
        Assert.Equal(KinematicsRules.WindupScaleX, visual.Scale.X, 3);
        Assert.Equal(KinematicsRules.WindupScaleY, visual.Scale.Y, 3);
        Assert.Equal(0f, visual.FlashAlpha);
        Assert.Empty(glints);

        _entities.GetPool<ActionStateComponent>().Get(entity).PhaseTimer = KinematicsRules.GlintLeadTime;
        animation.Update(FrameTime);

        visual = _entities.GetPool<VisualTransformComponent>().Get(entity);
        Assert.Equal(1f, visual.FlashAlpha, 3);
        Assert.Equal(KinematicsRules.WarmGlintColor, visual.FlashTint);
        TelegraphGlintEvent glint = Assert.Single(glints);
        Assert.Equal(entity, glint.EntityId);
        Assert.Equal(KinematicsRules.WarmGlintColor, glint.GlintColor);

        // The glint lasts exactly one frame and never repeats for the same swing.
        animation.Update(FrameTime);
        visual = _entities.GetPool<VisualTransformComponent>().Get(entity);
        Assert.Equal(0f, visual.FlashAlpha);
        Assert.Single(glints);
    }

    [Fact]
    public void ActiveLungeSnapsForwardAndStretchesTheSprite()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(Vector2.Zero, _right));
        _entities.AddComponent(entity, new ActionStateComponent(ActionState.Attacking, ActionPhase.Active)
        {
            PhaseTimer = ActionStateSystem.AttackActiveDuration,
        });
        _entities.AddComponent(entity, new VisualTransformComponent("wpn_sword"));

        _animation.Update(FrameTime);

        VisualTransformComponent visual = _entities.GetPool<VisualTransformComponent>().Get(entity);
        Assert.Equal(KinematicsRules.ActiveLunge, visual.VisualOffset.X, 3);
        Assert.Equal(KinematicsRules.ActiveScaleX, visual.Scale.X, 3);
        Assert.Equal(KinematicsRules.ActiveScaleY, visual.Scale.Y, 3);
        Assert.Equal(Vector2.Zero, _entities.GetPool<TransformComponent>().Get(entity).Position);
    }

    [Fact]
    public void QuickBackstepHopsAwayFromFacingWithoutInvulnerabilityFrames()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(new Vector2(100f, 100f), _right));
        _entities.AddComponent(player, new VelocityComponent(180f));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });
        _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(player, new DefenseComponent(DefensiveStyle.ParryBlock) { GuardCapable = true });

        ActionStateSystem actionStates = new(_entities, _input);
        Assert.True(actionStates.TryStartAction(player, ActionState.Backstep));
        Assert.Equal(100f - ActionStateSystem.BackstepStaminaCost, _entities.GetPool<StatsComponent>().Get(player).CurrentStamina, 3);

        actionStates.Update(ActionStateSystem.BackstepWindupDuration);

        Assert.Equal(ActionState.Backstep, _entities.GetPool<ActionStateComponent>().Get(player).CurrentState);
        Assert.Equal(ActionPhase.Active, _entities.GetPool<ActionStateComponent>().Get(player).CurrentPhase);
        Assert.Equal(100f - ActionStateSystem.BackstepDistance, _entities.GetPool<TransformComponent>().Get(player).Position.X, 3);

        _defense.Update(FrameTime);
        Assert.Equal(0f, _entities.GetPool<DefenseComponent>().Get(player).InvulnerabilityRemaining);
    }
}
