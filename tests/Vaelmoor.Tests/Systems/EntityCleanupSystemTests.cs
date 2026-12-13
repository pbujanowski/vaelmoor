using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class EntityCleanupSystemTests : IDisposable
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly EntityCleanupSystem _system;

    public EntityCleanupSystemTests()
    {
        _system = new EntityCleanupSystem(_entities, _events);
    }

    public void Dispose()
    {
        _system.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new EntityCleanupSystem(null!, _events));
        Assert.Throws<ArgumentNullException>(() => new EntityCleanupSystem(_entities, null!));
    }

    [Fact]
    public void DeathEventDestroysTheEnemyDuringUpdate()
    {
        int enemy = CreateEnemy();
        int player = CreatePlayer();

        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(1, _system.PendingDeathCount);
        Assert.True(_entities.IsAlive(enemy));

        _system.Update(FrameTime);

        Assert.False(_entities.IsAlive(enemy));
        Assert.Equal(0, _system.PendingDeathCount);
    }

    [Fact]
    public void DeathEventKeepsThePlayerAlive()
    {
        int player = CreatePlayer();

        _events.Publish(new EntityDiedEvent(player, player));
        _system.Update(FrameTime);

        Assert.True(_entities.IsAlive(player));
        Assert.True(_entities.HasComponent<PlayerTagComponent>(player));
    }

    [Fact]
    public void DeathEventRemovesEveryComponentOfTheEnemy()
    {
        int enemy = CreateEnemy();

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));
        _system.Update(FrameTime);

        Assert.False(_entities.HasComponent<StatsComponent>(enemy));
        Assert.False(_entities.HasComponent<FactionComponent>(enemy));
    }

    [Fact]
    public void SeveralDeathsInOneFrameAreAllDestroyed()
    {
        int first = CreateEnemy();
        int second = CreateEnemy();
        int player = CreatePlayer();

        _events.Publish(new EntityDiedEvent(first, player));
        _events.Publish(new EntityDiedEvent(second, player));

        Assert.Equal(2, _system.PendingDeathCount);

        _system.Update(FrameTime);

        Assert.False(_entities.IsAlive(first));
        Assert.False(_entities.IsAlive(second));
        Assert.True(_entities.IsAlive(player));
    }

    [Fact]
    public void DuplicateDeathEventQueuesTheEntityOnce()
    {
        int enemy = CreateEnemy();

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(1, _system.PendingDeathCount);

        _system.Update(FrameTime);

        Assert.False(_entities.IsAlive(enemy));
        Assert.Equal(0, _system.PendingDeathCount);
    }

    [Fact]
    public void DeathOfAnAlreadyDestroyedEntityIsIgnored()
    {
        int enemy = CreateEnemy();
        _entities.DestroyEntity(enemy);

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        _system.Update(FrameTime);

        Assert.Equal(0, _system.PendingDeathCount);
    }

    [Fact]
    public void EnemyStaysAliveUntilTheNextUpdate()
    {
        int enemy = CreateEnemy();

        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.True(_entities.IsAlive(enemy));
        Assert.Equal(1, _entities.Count);
    }

    [Fact]
    public void DisposeStopsHandlingDeathEvents()
    {
        int enemy = CreateEnemy();

        _system.Dispose();
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(0, _system.PendingDeathCount);
        Assert.True(_entities.IsAlive(enemy));
    }

    [Fact]
    public void UpdateWithoutDeathsKeepsEveryEntity()
    {
        int enemy = CreateEnemy();
        int player = CreatePlayer();

        _system.Update(FrameTime);

        Assert.True(_entities.IsAlive(enemy));
        Assert.True(_entities.IsAlive(player));
    }

    private int CreateEnemy()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 60f,
        });
        _entities.AddComponent(entity, new FactionComponent(Faction.HostileBeast));
        return entity;
    }

    private int CreatePlayer()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new PlayerTagComponent());
        _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 160f,
            MaxHealth = 160f,
        });
        _entities.AddComponent(entity, new FactionComponent(Faction.Player));
        return entity;
    }
}
