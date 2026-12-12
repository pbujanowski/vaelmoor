using Vaelmoor.Core;

using Xunit;

namespace Vaelmoor.Core.Tests.Core;

public sealed class EntityManagerTests
{
    private struct Position
    {
        public float X;
    }

    private struct Velocity
    {
        public static Velocity Default => default;
    }

    private sealed class Tag
    {
    }

    [Fact]
    public void CreateEntityReturnsUniqueIds()
    {
        EntityManager manager = new();

        int first = manager.CreateEntity();
        int second = manager.CreateEntity();

        Assert.NotEqual(first, second);
        Assert.Equal(2, manager.Count);
        Assert.True(manager.IsAlive(first));
        Assert.True(manager.IsAlive(second));
    }

    [Fact]
    public void DestroyEntityMakesIdNotAliveAndFreesCount()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();

        Assert.True(manager.DestroyEntity(id));

        Assert.False(manager.IsAlive(id));
        Assert.Equal(0, manager.Count);
    }

    [Fact]
    public void DestroyEntityReturnsFalseForDeadOrUnknownIds()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();
        manager.DestroyEntity(id);

        Assert.False(manager.DestroyEntity(id));
        Assert.False(manager.DestroyEntity(99));
        Assert.False(manager.DestroyEntity(-1));
    }

    [Fact]
    public void FreedIdIsReused()
    {
        EntityManager manager = new();
        int first = manager.CreateEntity();
        manager.DestroyEntity(first);

        int reused = manager.CreateEntity();

        Assert.Equal(first, reused);
        Assert.True(manager.IsAlive(reused));
        Assert.Equal(1, manager.Count);
    }

    [Fact]
    public void IsAliveIsFalseForNegativeAndUncreatedIds()
    {
        EntityManager manager = new();
        manager.CreateEntity();

        Assert.False(manager.IsAlive(-1));
        Assert.False(manager.IsAlive(500));
    }

    [Fact]
    public void AddComponentStoresDataAndPoolCount()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();

        manager.AddComponent(id, new Position { X = 3f });

        Assert.True(manager.TryGetComponent<Position>(id, out Position position));
        Assert.Equal(3f, position.X);
        Assert.True(manager.HasComponent<Position>(id));
        Assert.Equal(1, manager.GetPool<Position>().Count);
    }

    [Fact]
    public void AddComponentThrowsForDeadEntity()
    {
        EntityManager manager = new();

        Assert.Throws<ArgumentException>(() => manager.AddComponent(0, new Position()));
    }

    [Fact]
    public void GetPoolReturnsTheSameInstancePerType()
    {
        EntityManager manager = new();

        Assert.Same(manager.GetPool<Position>(), manager.GetPool<Position>());
        Assert.NotSame(manager.GetPool<Position>(), manager.GetPool<Velocity>());
        Assert.Equal(2, manager.PoolCount);
    }

    [Fact]
    public void HasComponentIsFalseWhenNoPoolExistsForType()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();

        Assert.False(manager.HasComponent<Position>(id));
        Assert.False(manager.TryGetComponent<Position>(id, out _));
        Assert.Equal(0, manager.PoolCount);
    }

    [Fact]
    public void RemoveComponentRemovesOnlyThatType()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();
        manager.AddComponent(id, new Position());
        manager.AddComponent(id, new Velocity());

        Assert.True(manager.RemoveComponent<Position>(id));

        Assert.False(manager.HasComponent<Position>(id));
        Assert.True(manager.HasComponent<Velocity>(id));
        Assert.False(manager.RemoveComponent<Position>(id));
    }

    [Fact]
    public void DestroyEntityRemovesEveryComponentOfThatEntity()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();
        int other = manager.CreateEntity();
        manager.AddComponent(id, new Position());
        manager.AddComponent(id, new Tag());
        manager.AddComponent(other, new Position());

        manager.DestroyEntity(id);

        Assert.False(manager.HasComponent<Position>(id));
        Assert.False(manager.HasComponent<Tag>(id));
        Assert.True(manager.HasComponent<Position>(other));
        Assert.Equal(1, manager.GetPool<Position>().Count);
    }

    [Fact]
    public void DestroyOfReusedIdDoesNotLeaveStaleComponents()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();
        manager.AddComponent(id, new Position { X = 1f });
        manager.DestroyEntity(id);

        int reuse = manager.CreateEntity();

        Assert.Equal(id, reuse);
        Assert.False(manager.HasComponent<Position>(reuse));
    }

    [Fact]
    public void ManyEntitiesGrowStorage()
    {
        EntityManager manager = new(1);

        for (int i = 0; i < 200; i++)
        {
            int id = manager.CreateEntity();
            manager.AddComponent(id, new Position { X = i });
        }

        Assert.Equal(200, manager.Count);
        Assert.Equal(200, manager.GetPool<Position>().Count);
        Assert.Equal(199f, manager.GetPool<Position>().Components[199].X);
    }

    [Fact]
    public void ClearRemovesEntitiesAndComponents()
    {
        EntityManager manager = new();
        int id = manager.CreateEntity();
        manager.AddComponent(id, new Position());

        manager.Clear();

        Assert.Equal(0, manager.Count);
        Assert.False(manager.IsAlive(id));
        Assert.Equal(0, manager.GetPool<Position>().Count);
        Assert.Equal(0, manager.CreateEntity());
    }

    [Fact]
    public void IterationOverPoolDoesNotAllocate()
    {
        EntityManager manager = new();
        for (int i = 0; i < 50; i++)
        {
            int id = manager.CreateEntity();
            manager.AddComponent(id, new Position { X = i });
        }

        ComponentPool<Position> pool = manager.GetPool<Position>();
        float total = 0f;

        for (int warmup = 0; warmup < 100; warmup++)
        {
            total += Sum(pool) + Lookup(manager);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
        {
            total += Sum(pool) + Lookup(manager);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(total > 0f);
    }

    private static float Sum(ComponentPool<Position> pool)
    {
        ReadOnlySpan<int> entities = pool.Entities;
        ReadOnlySpan<Position> components = pool.Components;
        float total = 0f;

        for (int i = 0; i < entities.Length; i++)
        {
            total += components[i].X;
        }

        return total;
    }

    private static float Lookup(EntityManager manager)
    {
        float total = 0f;

        for (int i = 0; i < 50; i++)
        {
            if (manager.TryGetComponent<Position>(i, out Position position))
            {
                total += position.X;
            }
        }

        return total;
    }
}
