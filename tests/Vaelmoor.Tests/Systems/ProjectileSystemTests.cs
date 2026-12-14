using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class ProjectileSystemTests
{
    private const float FrameTime = 1f / 60f;

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _down = new(0f, 1f);

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly List<DamageDealtEvent> _damageEvents = new();
    private readonly List<EntityDiedEvent> _deathEvents = new();
    private readonly ProjectileSystem _system;

    public ProjectileSystemTests()
    {
        _events.Subscribe<DamageDealtEvent>(_damageEvents.Add);
        _events.Subscribe<EntityDiedEvent>(_deathEvents.Add);
        _system = new ProjectileSystem(_entities, _events);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ProjectileSystem(null!, _events));
        Assert.Throws<ArgumentNullException>(() => new ProjectileSystem(_entities, null!));
    }

    [Fact]
    public void ActivePhaseSpawnsOneProjectileAndNoSecond()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        StartSwing(shooter);

        _system.Update(FrameTime);

        Assert.Equal(1, ProjectileCount());
        Assert.Equal(ProjectileSystem.MuzzleOffset, PositionOf(ProjectileAt(0)).X, 3);

        _system.Update(FrameTime);

        Assert.Equal(1, ProjectileCount());
    }

    [Theory]
    [InlineData(ActionState.Idle, ActionPhase.None)]
    [InlineData(ActionState.Attacking, ActionPhase.Windup)]
    [InlineData(ActionState.Attacking, ActionPhase.Recovery)]
    [InlineData(ActionState.Dodging, ActionPhase.Active)]
    [InlineData(ActionState.Blocking, ActionPhase.None)]
    public void OnlyTheAttackingActivePhaseFires(ActionState state, ActionPhase phase)
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        SetState(shooter, state, phase);

        _system.Update(FrameTime);

        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void OneProjectileIsFiredPerSwing()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);

        StartSwing(shooter);
        _system.Update(FrameTime);
        Assert.Equal(1, ProjectileCount());

        SetState(shooter, ActionState.Idle, ActionPhase.None);
        _system.Update(FrameTime);

        StartSwing(shooter);
        _system.Update(FrameTime);
        Assert.Equal(2, ProjectileCount());
    }

    [Theory]
    [InlineData("Sword")]
    [InlineData("Dagger")]
    [InlineData("")]
    public void NonRangedWeaponTypesDoNotFire(string weaponType)
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, weaponType);
        StartSwing(shooter);

        _system.Update(FrameTime);

        Assert.Equal(0, ProjectileCount());
    }

    [Theory]
    [InlineData("Bow")]
    [InlineData("bow")]
    [InlineData("Crossbow")]
    [InlineData("crossbow")]
    public void BowAndCrossbowFire(string weaponType)
    {
        Assert.True(ProjectileSystem.IsRangedWeaponType(weaponType));
    }

    [Fact]
    public void ProjectileFiresAlongTheExactFacingWhenNoHostileIsInTheCone()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        CreateTarget(new Vector2(100f, 60f), Faction.HostileBeast);
        StartSwing(shooter);

        _system.Update(FrameTime);

        ProjectileComponent projectile = DataOf(ProjectileAt(0));
        Assert.Equal(_right.X, projectile.Direction.X, 3);
        Assert.Equal(_right.Y, projectile.Direction.Y, 3);
    }

    [Fact]
    public void SoftAimSnapsToTheClosestHostileInsideTheCone()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        CreateTarget(new Vector2(100f, 5f), Faction.HostileBeast);
        CreateTarget(new Vector2(250f, 0f), Faction.HostileBandit);
        StartSwing(shooter);

        _system.Update(FrameTime);

        ProjectileComponent projectile = DataOf(ProjectileAt(0));
        Vector2 expected = Vector2.Normalize(new Vector2(100f, 5f));
        Assert.Equal(expected.X, projectile.Direction.X, 3);
        Assert.Equal(expected.Y, projectile.Direction.Y, 3);
    }

    [Fact]
    public void SoftAimIgnoresHostilesBeyondTheWeaponRange()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, maxRange: 80f);
        CreateTarget(new Vector2(200f, 0f), Faction.HostileBeast);
        StartSwing(shooter);

        _system.Update(FrameTime);

        ProjectileComponent projectile = DataOf(ProjectileAt(0));
        Assert.Equal(_right.X, projectile.Direction.X, 3);
    }

    [Fact]
    public void SoftAimIgnoresFriendlyAndNeutralEntities()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        CreateTarget(new Vector2(100f, 0f), Faction.Player);
        CreateTarget(new Vector2(150f, 0f), Faction.NeutralNPC);
        StartSwing(shooter);

        _system.Update(FrameTime);

        ProjectileComponent projectile = DataOf(ProjectileAt(0));
        Assert.Equal(_right.X, projectile.Direction.X, 3);
    }

    [Fact]
    public void SoftAimIgnoresHostilesBehindTheShooter()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        CreateTarget(new Vector2(-100f, 0f), Faction.HostileBeast);
        StartSwing(shooter);

        _system.Update(FrameTime);

        ProjectileComponent projectile = DataOf(ProjectileAt(0));
        Assert.Equal(_right.X, projectile.Direction.X, 3);
    }

    [Fact]
    public void ProjectileUsesTheWeaponValues()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, damage: 12f, speed: 90f, maxRange: 120f);
        StartSwing(shooter);

        _system.Update(FrameTime);

        ProjectileComponent projectile = DataOf(ProjectileAt(0));
        Assert.Equal(shooter, projectile.OwnerId);
        Assert.Equal(Faction.Player, projectile.OwnerFaction);
        Assert.Equal(12f, projectile.Damage, 3);
        Assert.Equal(90f, projectile.Speed, 3);
        Assert.Equal(120f, projectile.MaxRange, 3);
        Assert.Equal(0f, projectile.DistanceTraveled, 3);
    }

    [Fact]
    public void ProjectileMovesAlongItsDirectionEachFrame()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f, maxRange: 1000f);
        StartSwing(shooter);
        _system.Update(FrameTime);

        _system.Update(0.1f);

        int projectile = ProjectileAt(0);
        Assert.Equal(ProjectileSystem.MuzzleOffset + 10f, PositionOf(projectile).X, 3);
        Assert.Equal(0f, PositionOf(projectile).Y, 3);
        Assert.Equal(10f, DataOf(projectile).DistanceTraveled, 3);
    }

    [Fact]
    public void HitDealsDamageAndPublishesDamageDealt()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, damage: 15f, speed: 100f, maxRange: 1000f);
        int target = CreateTarget(new Vector2(60f, 0f), Faction.HostileBeast);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(shooter, hit.SourceId);
        Assert.Equal(target, hit.TargetId);
        Assert.Equal(15f, hit.Amount, 3);
        Assert.False(hit.IsCrit);
        Assert.Equal(_right.X, hit.HitDirection.X, 3);
        Assert.Equal(85f, HealthOf(target), 3);
        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void LanternExposedTargetTakesBonusDamageFromProjectiles()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, damage: 15f, speed: 100f, maxRange: 1000f);
        int target = CreateTarget(new Vector2(60f, 0f), Faction.HostileMonster);
        _entities.GetPool<StatsComponent>().Get(target).IsLanternExposed = true;
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        float expected = 15f * StealthSystem.LanternDamageMultiplier;
        DamageDealtEvent hit = Assert.Single(_damageEvents);
        Assert.Equal(expected, hit.Amount, 3);
        Assert.Equal(100f - expected, HealthOf(target), 3);
    }

    [Fact]
    public void KillingHitPublishesEntityDied()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, damage: 20f, speed: 100f);
        int target = CreateTarget(new Vector2(60f, 0f), Faction.HostileBeast, health: 5f);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        EntityDiedEvent death = Assert.Single(_deathEvents);
        Assert.Equal(target, death.EntityId);
        Assert.Equal(shooter, death.KillerId);
        Assert.Equal(0f, HealthOf(target), 3);
    }

    [Fact]
    public void OwnerAndFriendlyEntitiesAreNotHit()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f);
        int friendly = CreateTarget(new Vector2(60f, 0f), Faction.Player);
        _entities.AddComponent(shooter, new PlayerTagComponent());
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(friendly), 3);
        Assert.Equal(1, ProjectileCount());
    }

    [Fact]
    public void NeutralEntitiesAreNotHit()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f);
        int neutral = CreateTarget(new Vector2(60f, 0f), Faction.NeutralNPC);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Empty(_damageEvents);
        Assert.Equal(100f, HealthOf(neutral), 3);
    }

    [Fact]
    public void SolidWallDestroysTheProjectile()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f);
        CreateWall(new Vector2(60f, 0f), 20, 20);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Equal(0, ProjectileCount());
        Assert.Empty(_damageEvents);
    }

    [Fact]
    public void ProjectileIsDestroyedAfterItsMaxRange()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f, maxRange: 50f);
        StartSwing(shooter);

        _system.Update(FrameTime);
        Assert.Equal(1, ProjectileCount());

        _system.Update(0.6f);

        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void HitAppliesTheSlowAndRestoresTheOriginalSpeedAfterTheDuration()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f, slowEffect: 0.5f, slowDuration: 1f);
        int target = CreateTarget(new Vector2(60f, 0f), Faction.HostileBeast);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Equal(50f, BaseSpeedOf(target), 3);

        _system.Update(0.4f);
        Assert.Equal(50f, BaseSpeedOf(target), 3);

        _system.Update(0.7f);
        Assert.Equal(100f, BaseSpeedOf(target), 3);
        Assert.False(_entities.HasComponent<SlowComponent>(target));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0f)]
    [InlineData(1.5f)]
    [InlineData(-0.5f)]
    public void SlowIsNotAppliedWhenTheEffectLeavesTheSpeedUnchangedOrIsInvalid(float slowEffect)
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f, slowEffect: slowEffect, slowDuration: 1f);
        int target = CreateTarget(new Vector2(60f, 0f), Faction.HostileBeast);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Equal(100f, BaseSpeedOf(target), 3);
        Assert.False(_entities.HasComponent<SlowComponent>(target));
    }

    [Fact]
    public void SecondSlowRefreshesTheDurationAndRestoresTheOriginalSpeedOnce()
    {
        int target = CreateTarget(new Vector2(60f, 0f), Faction.HostileBeast);
        int firstShooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f, slowEffect: 0.5f, slowDuration: 1f);
        StartSwing(firstShooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);
        Assert.Equal(50f, BaseSpeedOf(target), 3);

        int secondShooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f, slowEffect: 0.25f, slowDuration: 2f);
        StartSwing(secondShooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Equal(25f, BaseSpeedOf(target), 3);
        Assert.Equal(2f, SlowOf(target).RemainingSeconds, 3);

        _system.Update(1.4f);
        Assert.Equal(25f, BaseSpeedOf(target), 3);

        _system.Update(0.7f);
        Assert.Equal(100f, BaseSpeedOf(target), 3);
        Assert.False(_entities.HasComponent<SlowComponent>(target));
    }

    [Fact]
    public void DeadEntityIsNotHit()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f);
        int corpse = CreateTarget(new Vector2(60f, 0f), Faction.HostileBeast, health: 0f);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Empty(_damageEvents);
        Assert.Equal(0f, HealthOf(corpse), 3);
        Assert.Equal(1, ProjectileCount());
    }

    [Fact]
    public void SlowIsSkippedForATargetWithoutVelocity()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f, slowEffect: 0.5f, slowDuration: 1f);
        int target = CreateTarget(new Vector2(60f, 0f), Faction.HostileBeast);
        _entities.RemoveComponent<VelocityComponent>(target);
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.False(_entities.HasComponent<SlowComponent>(target));
        Assert.Single(_damageEvents);
    }

    [Fact]
    public void TargetWithColliderIsHitByTheSweptSegment()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 200f, maxRange: 1000f);
        int target = CreateTarget(new Vector2(120f, 0f), Faction.HostileBeast);
        _entities.AddComponent(target, new ColliderComponent(new Rectangle(0, 0, 24, 24), Vector2.Zero, isSolid: false));
        StartSwing(shooter);

        _system.Update(FrameTime);
        _system.Update(0.5f);

        Assert.Single(_damageEvents);
        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void SnapShotEventSpawnsABoltWithTheEventValues()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);

        _events.Publish(new SnapShotFiredEvent(shooter, EntityManager.InvalidEntity, _right, 6f, 0.5f, 1.5f));

        Assert.Equal(1, ProjectileCount());

        ProjectileComponent bolt = DataOf(ProjectileAt(0));
        Assert.Equal(shooter, bolt.OwnerId);
        Assert.Equal(6f, bolt.Damage, 3);
        Assert.Equal(0.5f, bolt.SlowEffect, 3);
        Assert.Equal(1.5f, bolt.SlowDuration, 3);
        Assert.Equal(ProjectileSystem.SnapShotRange, bolt.MaxRange, 3);
        Assert.Equal(ProjectileSystem.MuzzleOffset, PositionOf(ProjectileAt(0)).X, 3);
    }

    [Fact]
    public void SnapShotFromAnEntityWithoutTransformIsIgnored()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        _entities.RemoveComponent<TransformComponent>(shooter);

        _events.Publish(new SnapShotFiredEvent(shooter, EntityManager.InvalidEntity, _right, 6f, 0.5f, 1.5f));

        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void DisposeStopsTheSnapShotSubscription()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player);
        int subscribers = _events.SubscriberCount<SnapShotFiredEvent>();

        _system.Dispose();
        _events.Publish(new SnapShotFiredEvent(shooter, EntityManager.InvalidEntity, _right, 6f, 0.5f, 1.5f));

        Assert.Equal(subscribers - 1, _events.SubscriberCount<SnapShotFiredEvent>());
        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void NegativeDeltaTimeDoesNotMoveProjectiles()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f);
        StartSwing(shooter);
        _system.Update(FrameTime);

        _system.Update(-1f);

        Assert.Equal(ProjectileSystem.MuzzleOffset, PositionOf(ProjectileAt(0)).X, 3);
        Assert.Equal(0f, DataOf(ProjectileAt(0)).DistanceTraveled, 3);
    }

    [Fact]
    public void ShootersWithoutTransformOrFactionDoNotFire()
    {
        int noTransform = CreateShooter(Vector2.Zero, _right, Faction.Player);
        int noFaction = CreateShooter(Vector2.Zero, _right, Faction.Player);
        _entities.RemoveComponent<TransformComponent>(noTransform);
        _entities.RemoveComponent<FactionComponent>(noFaction);
        StartSwing(noTransform);
        StartSwing(noFaction);

        _system.Update(FrameTime);

        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void DeadShooterDoesNotFire()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, health: 0f);
        StartSwing(shooter);

        _system.Update(FrameTime);

        Assert.Equal(0, ProjectileCount());
    }

    [Fact]
    public void DistanceToSegmentClampsToTheEndPoints()
    {
        Vector2 start = Vector2.Zero;
        Vector2 end = new(10f, 0f);

        Assert.Equal(25f, ProjectileSystem.DistanceSquaredToSegment(new Vector2(5f, 5f), start, end), 3);
        Assert.Equal(100f, ProjectileSystem.DistanceSquaredToSegment(new Vector2(20f, 0f), start, end), 3);
        Assert.Equal(0f, ProjectileSystem.DistanceSquaredToSegment(start, start, start), 3);
    }

    [Fact]
    public void ZeroDirectionFallsBackToDown()
    {
        int shooter = CreateShooter(Vector2.Zero, _right, Faction.Player, speed: 100f);
        StartSwing(shooter);
        _system.Update(FrameTime);
        _entities.GetPool<ProjectileComponent>().Get(ProjectileAt(0)).Direction = Vector2.Zero;

        _system.Update(0.1f);

        Assert.Equal(ProjectileSystem.MuzzleOffset, PositionOf(ProjectileAt(0)).X, 3);
        Assert.Equal(10f, PositionOf(ProjectileAt(0)).Y, 3);
    }

    private int CreateShooter(
        Vector2 position,
        Vector2 facing,
        Faction faction,
        string weaponType = "Bow",
        float damage = 10f,
        float speed = 100f,
        float maxRange = 400f,
        float slowEffect = 1f,
        float slowDuration = 0f,
        float health = 100f)
    {
        int entity = _entities.CreateEntity();

        _entities.AddComponent(entity, new TransformComponent(position, facing));
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new FactionComponent(faction));
        _entities.AddComponent(entity, new StatsComponent("WitchHunter", DefensiveStyle.SnapShotDodge)
        {
            CurrentHealth = health,
            MaxHealth = 100f,
        });
        _entities.AddComponent(entity, new RangedWeaponComponent(weaponType, damage, speed, maxRange, slowEffect, slowDuration));

        return entity;
    }

    private int CreateTarget(Vector2 position, Faction faction, float health = 100f)
    {
        int entity = _entities.CreateEntity();

        _entities.AddComponent(entity, new TransformComponent(position, _down));
        _entities.AddComponent(entity, new VelocityComponent(100f));
        _entities.AddComponent(entity, new FactionComponent(faction));
        _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = health,
            MaxHealth = 100f,
        });

        return entity;
    }

    private void CreateWall(Vector2 position, int width, int height)
    {
        int wall = _entities.CreateEntity();

        _entities.AddComponent(wall, new TransformComponent(position));
        _entities.AddComponent(wall, new ColliderComponent(width, height, isSolid: true));
    }

    private void StartSwing(int entity)
    {
        SetState(entity, ActionState.Attacking, ActionPhase.Active);
    }

    private void SetState(int entity, ActionState state, ActionPhase phase)
    {
        ref ActionStateComponent action = ref _entities.GetPool<ActionStateComponent>().Get(entity);
        action.CurrentState = state;
        action.CurrentPhase = phase;
        action.HasHitThisSwing = false;
    }

    private int ProjectileCount()
    {
        return _entities.GetPool<ProjectileComponent>().Count;
    }

    private int ProjectileAt(int index)
    {
        return _entities.GetPool<ProjectileComponent>().Entities[index];
    }

    private ProjectileComponent DataOf(int projectile)
    {
        return _entities.GetPool<ProjectileComponent>().Get(projectile);
    }

    private Vector2 PositionOf(int entity)
    {
        return _entities.GetPool<TransformComponent>().Get(entity).Position;
    }

    private float HealthOf(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity).CurrentHealth;
    }

    private float BaseSpeedOf(int entity)
    {
        return _entities.GetPool<VelocityComponent>().Get(entity).BaseSpeed;
    }

    private SlowComponent SlowOf(int entity)
    {
        return _entities.GetPool<SlowComponent>().Get(entity);
    }
}
