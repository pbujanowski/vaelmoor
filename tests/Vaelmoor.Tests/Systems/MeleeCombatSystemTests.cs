using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class MeleeCombatSystemTests
{
    private const float FrameTime = 1f / 60f;

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _left = new(-1f, 0f);
    private static readonly Vector2 _down = new(0f, 1f);

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly Camera2D _camera = new(1280, 720);
    private readonly List<DamageDealtEvent> _damageEvents = new();
    private readonly List<EntityDiedEvent> _deathEvents = new();
    private readonly MeleeCombatSystem _system;

    public MeleeCombatSystemTests()
    {
        _events.Subscribe<DamageDealtEvent>(_damageEvents.Add);
        _events.Subscribe<EntityDiedEvent>(_deathEvents.Add);
        _system = new MeleeCombatSystem(_entities, _events, _camera);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new MeleeCombatSystem(null!, _events));
        Assert.Throws<ArgumentNullException>(() => new MeleeCombatSystem(_entities, null!));
    }

    [Theory]
    [InlineData(ActionState.Idle, ActionPhase.None)]
    [InlineData(ActionState.Attacking, ActionPhase.Windup)]
    [InlineData(ActionState.Attacking, ActionPhase.Recovery)]
    [InlineData(ActionState.Blocking, ActionPhase.Active)]
    [InlineData(ActionState.Dodging, ActionPhase.Active)]
    public void DamageOnlyHappensDuringTheAttackingActivePhase(ActionState state, ActionPhase phase)
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, state, phase);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(target));
        Assert.False(StateOf(attacker).HasHitThisSwing);
    }

    [Fact]
    public void ActiveSwingDamagesHostileTargetInTheCone()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(attacker, hit.SourceId);
        Assert.Equal(target, hit.TargetId);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, hit.Amount);
        Assert.False(hit.IsCrit);
        Assert.Equal(1f, hit.HitDirection.X, 3);
        Assert.Equal(0f, hit.HitDirection.Y, 3);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(target));
        Assert.True(StateOf(attacker).HasHitThisSwing);
    }

    [Fact]
    public void HasHitThisSwingStopsFurtherDamageOnLaterFrames()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);
        _system.Update(FrameTime);
        _system.Update(FrameTime);

        Assert.Single(_damageEvents);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(target));
    }

    [Fact]
    public void SwingWithoutATargetCanHitLaterInTheActiveWindow()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(-40f, 0f), Faction.HostileBeast, _right);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.False(StateOf(attacker).HasHitThisSwing);

        _entities.GetPool<TransformComponent>().Get(target).Position = new Vector2(40f, 0f);
        _system.Update(FrameTime);

        Assert.Single(_damageEvents);
        Assert.True(StateOf(attacker).HasHitThisSwing);
    }

    [Fact]
    public void TargetsOutsideTheFrontalConeAreNotHit()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int behind = CreateCombatant(new Vector2(-40f, 0f), Faction.HostileBeast, _right);
        int side = CreateCombatant(new Vector2(0f, 40f), Faction.HostileBeast, _up());
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(behind));
        Assert.Equal(100f, HealthOf(side));
    }

    [Fact]
    public void TargetsOutsideWeaponRangeAreNotHit()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int outside = CreateCombatant(new Vector2(MeleeCombatSystem.DefaultWeaponRange + 1f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(outside));
    }

    [Fact]
    public void TargetAtExactlyWeaponRangeIsHit()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(MeleeCombatSystem.DefaultWeaponRange, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Single(_damageEvents);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(target), 3);
    }

    [Fact]
    public void WeaponRangeIsConfigurable()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(30f, 0f), Faction.HostileBeast, _left);
        _system.WeaponRange = 20f;
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);
        Assert.Empty(_damageEvents);

        _system.WeaponRange = 40f;
        _system.Update(FrameTime);
        Assert.Single(_damageEvents);
    }

    [Theory]
    [InlineData(Faction.Player, false)]
    [InlineData(Faction.HostileBeast, true)]
    [InlineData(Faction.HostileBandit, true)]
    [InlineData(Faction.HostileMonster, true)]
    [InlineData(Faction.NeutralNPC, false)]
    public void OnlyHostileFactionsAreHit(Faction targetFaction, bool shouldHit)
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        CreateCombatant(new Vector2(40f, 0f), targetFaction, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Equal(shouldHit ? 1 : 0, _damageEvents.Count);
    }

    [Fact]
    public void BeastsBanditsAndMonstersFightEachOther()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.HostileBandit, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileMonster, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Single(_damageEvents);
    }

    [Fact]
    public void NeutralNpcNeverDamagesAnyone()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.NeutralNPC, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.Player, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
    }

    [Fact]
    public void DamageScalesWithStrengthAndDexterity()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, strength: 10, dexterity: 8);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        float expected = MeleeCombatSystem.DefaultBaseDamage
            + (10f * MeleeCombatSystem.DefaultStrengthDamageScale)
            + (8f * MeleeCombatSystem.DefaultDexterityDamageScale);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(expected, hit.Amount, 3);
        Assert.Equal(100f - expected, HealthOf(target), 3);
    }

    [Fact]
    public void AttackingFromBehindMultipliesDamageByBackstab()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _right);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage * MeleeCombatSystem.BackstabMultiplier, hit.Amount, 3);
        Assert.True(hit.IsCrit);
        Assert.Equal(100f - (MeleeCombatSystem.DefaultBaseDamage * MeleeCombatSystem.BackstabMultiplier), HealthOf(target), 3);
    }

    [Fact]
    public void UnawareTargetTakesBackstabDamageEvenWhenFacingTheAttacker()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left, isUnaware: true);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage * MeleeCombatSystem.BackstabMultiplier, hit.Amount, 3);
        Assert.True(hit.IsCrit);
        Assert.Equal(100f - (MeleeCombatSystem.DefaultBaseDamage * MeleeCombatSystem.BackstabMultiplier), HealthOf(target), 3);
    }

    [Fact]
    public void LanternExposedTargetTakesBonusDamage()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileMonster, _left);
        _entities.GetPool<StatsComponent>().Get(target).IsLanternExposed = true;
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        float expected = MeleeCombatSystem.DefaultBaseDamage * StealthSystem.LanternDamageMultiplier;
        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(expected, hit.Amount, 3);
        Assert.Equal(100f - expected, HealthOf(target), 3);
    }

    [Fact]
    public void FacingTheAttackerWithASmallDotDoesNotBackstab()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        Vector2 partlyAway = Vector2.Normalize(new Vector2(0.5f, 0.866f));
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, partlyAway);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, hit.Amount, 3);
        Assert.False(hit.IsCrit);
    }

    [Fact]
    public void HitAppliesKnockbackImpulseToTheTargetVelocity()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        _entities.GetPool<VelocityComponent>().Get(target).Velocity = new Vector2(5f, 7f);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Vector2 velocity = _entities.GetPool<VelocityComponent>().Get(target).Velocity;
        Assert.Equal(5f + MeleeCombatSystem.DefaultKnockbackForce, velocity.X, 3);
        Assert.Equal(7f, velocity.Y, 3);
    }

    [Fact]
    public void KnockbackForceIsConfigurable()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        _system.KnockbackForce = 50f;
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Equal(50f, _entities.GetPool<VelocityComponent>().Get(target).Velocity.X, 3);
    }

    [Fact]
    public void TargetWithoutVelocityIsStillDamaged()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        _entities.RemoveComponent<VelocityComponent>(target);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Single(_damageEvents);
        Assert.False(_entities.HasComponent<VelocityComponent>(target));
    }

    [Fact]
    public void PlayerHitStartsHitstopAndCameraShake()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.True(_system.IsHitstopActive);
        Assert.Equal(MeleeCombatSystem.HitstopDuration, _system.HitstopRemaining, 3);
        Assert.True(_camera.IsShaking);
    }

    [Fact]
    public void EnemyHitDoesNotStartHitstopOrCameraShake()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.HostileBeast, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.Player, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Single(_damageEvents);
        Assert.False(_system.IsHitstopActive);
        Assert.False(_camera.IsShaking);
    }

    [Fact]
    public void PlayerHitWithoutCameraStillStartsHitstop()
    {
        MeleeCombatSystem systemWithoutCamera = new(_entities, _events);
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        systemWithoutCamera.Update(FrameTime);

        Assert.True(systemWithoutCamera.IsHitstopActive);
    }

    [Fact]
    public void HitstopDecaysToZeroAndIgnoresNegativeDeltaTime()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);
        _system.Update(FrameTime);

        _system.Update(-1f);
        Assert.Equal(MeleeCombatSystem.HitstopDuration, _system.HitstopRemaining, 3);

        _system.Update(MeleeCombatSystem.HitstopDuration);
        Assert.Equal(0f, _system.HitstopRemaining, 3);
        Assert.False(_system.IsHitstopActive);
    }

    [Fact]
    public void DeathPublishesEntityDiedAndClampsHealthToZero()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left, health: 5f);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        DamageDealtEvent damage = Assert.Single(_damageEvents);
        EntityDiedEvent death = Assert.Single(_deathEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, damage.Amount, 3);
        Assert.Equal(target, death.EntityId);
        Assert.Equal(attacker, death.KillerId);
        Assert.Equal(0f, HealthOf(target));
    }

    [Fact]
    public void AlreadyDeadTargetIsIgnored()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left, health: 0f);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.Empty(_deathEvents);
    }

    [Fact]
    public void SwingHitsEveryHostileTargetInTheConeOnce()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        int first = CreateCombatant(new Vector2(35f, 10f), Faction.HostileBeast, _left);
        int second = CreateCombatant(new Vector2(35f, -10f), Faction.HostileBandit, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);
        _system.Update(FrameTime);

        Assert.Equal(2, _damageEvents.Count);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(first), 3);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(second), 3);
    }

    [Fact]
    public void EntityWithoutStatsCannotBeDamaged()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left, hasStats: false);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
    }

    [Fact]
    public void AttackerWithoutFactionDoesNotHit()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, hasFaction: false);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
    }

    [Fact]
    public void AttackerWithoutStatsUsesBaseDamage()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, hasStats: false);
        int target = CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, hit.Amount, 3);
        Assert.Equal(100f - MeleeCombatSystem.DefaultBaseDamage, HealthOf(target), 3);
    }

    [Fact]
    public void ZeroDistanceHitUsesTheAttackerFacingAsHitDirection()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        CreateCombatant(Vector2.Zero, Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(_right.X, hit.HitDirection.X, 3);
        Assert.Equal(_right.Y, hit.HitDirection.Y, 3);
    }

    [Fact]
    public void ZeroFacingFallsBackToDown()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        _entities.GetPool<TransformComponent>().Get(attacker).FacingDirection = Vector2.Zero;
        CreateCombatant(new Vector2(0f, 40f), Faction.HostileBeast, _up());
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Single(_damageEvents);
    }

    [Fact]
    public void DeadAttackerDoesNotSwing()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right, health: 0f);
        CreateCombatant(new Vector2(40f, 0f), Faction.HostileBeast, _left);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.False(_system.IsHitstopActive);
        Assert.False(_camera.IsShaking);
    }

    [Fact]
    public void PlayerSwingWithoutATargetDoesNotStartHitstopOrShake()
    {
        int attacker = CreateCombatant(Vector2.Zero, Faction.Player, _right);
        SetState(attacker, ActionState.Attacking, ActionPhase.Active);

        _system.Update(FrameTime);

        Assert.Empty(_damageEvents);
        Assert.False(_system.IsHitstopActive);
        Assert.False(_camera.IsShaking);
    }

    private static Vector2 _up()
    {
        return new Vector2(0f, -1f);
    }

    private int CreateCombatant(
        Vector2 position,
        Faction faction,
        Vector2 facing,
        float health = 100f,
        int strength = 0,
        int dexterity = 0,
        bool isUnaware = false,
        bool hasStats = true,
        bool hasFaction = true)
    {
        Vector2 actualFacing = facing.LengthSquared() > 0f ? facing : _down;
        int entity = _entities.CreateEntity();

        _entities.AddComponent(entity, new TransformComponent(position, actualFacing));
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(entity, new VelocityComponent(100f));

        if (hasStats)
        {
            _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
            {
                Strength = strength,
                Dexterity = dexterity,
                CurrentHealth = health,
                MaxHealth = health,
            });
        }

        if (hasFaction)
        {
            _entities.AddComponent(entity, new FactionComponent(faction, isUnaware));

            if (faction == Faction.Player)
            {
                _entities.AddComponent(entity, new PlayerTagComponent());
            }
        }

        return entity;
    }

    private void SetState(int entity, ActionState state, ActionPhase phase)
    {
        ref ActionStateComponent action = ref _entities.GetPool<ActionStateComponent>().Get(entity);
        action.CurrentState = state;
        action.CurrentPhase = phase;
        action.HasHitThisSwing = false;
    }

    private ActionStateComponent StateOf(int entity)
    {
        return _entities.GetPool<ActionStateComponent>().Get(entity);
    }

    private float HealthOf(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity).CurrentHealth;
    }
}
