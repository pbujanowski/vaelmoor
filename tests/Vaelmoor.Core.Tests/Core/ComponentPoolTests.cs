using Vaelmoor.Core;

using Xunit;

namespace Vaelmoor.Core.Tests.Core;

public sealed class ComponentPoolTests
{
    private static readonly int[] _expectedEntityOrder = new[] { 10, 30 };
    private struct Position
    {
        public float X;
        public float Y;

        public Position(float x, float y)
        {
            X = x;
            Y = y;
        }
    }

    private sealed class Health
    {
        public int Current { get; set; }
    }

    [Fact]
    public void AddIncreasesCountAndStoresValues()
    {
        ComponentPool<Position> pool = new();

        pool.Add(3, new Position(1f, 2f));

        Assert.Equal(1, pool.Count);
        Assert.True(pool.TryGet(3, out Position stored));
        Assert.Equal(1f, stored.X);
        Assert.Equal(2f, stored.Y);
        Assert.True(pool.Contains(3));
    }

    [Fact]
    public void AddTwiceOverwritesWithoutGrowingCount()
    {
        ComponentPool<Position> pool = new();

        pool.Add(1, new Position(1f, 1f));
        pool.Add(1, new Position(5f, 7f));

        Assert.Equal(1, pool.Count);
        Assert.True(pool.TryGet(1, out Position stored));
        Assert.Equal(5f, stored.X);
        Assert.Equal(7f, stored.Y);
    }

    [Fact]
    public void TryGetOnMissingEntityReturnsFalseAndDefault()
    {
        ComponentPool<Position> pool = new();
        pool.Add(0, new Position(1f, 1f));

        Assert.False(pool.TryGet(7, out Position stored));
        Assert.Equal(0f, stored.X);
    }

    [Fact]
    public void RemoveSwapsLastComponentIntoTheHole()
    {
        ComponentPool<Position> pool = new();
        pool.Add(10, new Position(1f, 0f));
        pool.Add(20, new Position(2f, 0f));
        pool.Add(30, new Position(3f, 0f));

        Assert.True(pool.Remove(20));

        Assert.Equal(2, pool.Count);
        Assert.False(pool.Contains(20));
        Assert.Equal(_expectedEntityOrder, pool.Entities.ToArray());
        Assert.Equal(3f, pool.Components[1].X);
        Assert.True(pool.Contains(30));
    }

    [Fact]
    public void RemoveMissingEntityReturnsFalse()
    {
        ComponentPool<Position> pool = new();

        Assert.False(pool.Remove(4));
        Assert.False(pool.Remove(-1));
    }

    [Fact]
    public void RemovedEntityCanBeAddedAgain()
    {
        ComponentPool<Position> pool = new();
        pool.Add(2, new Position(1f, 1f));
        pool.Remove(2);

        pool.Add(2, new Position(9f, 9f));

        Assert.Equal(1, pool.Count);
        Assert.True(pool.TryGet(2, out Position stored));
        Assert.Equal(9f, stored.X);
    }

    [Fact]
    public void GetRefMutatesStoredComponent()
    {
        ComponentPool<Position> pool = new();
        pool.Add(1, new Position(0f, 0f));

        pool.Get(1).X = 42f;

        Assert.True(pool.TryGet(1, out Position stored));
        Assert.Equal(42f, stored.X);
    }

    [Fact]
    public void GetThrowsForMissingEntity()
    {
        ComponentPool<Position> pool = new();

        Assert.Throws<KeyNotFoundException>(() => pool.Get(5));
    }

    [Fact]
    public void NegativeEntityThrows()
    {
        ComponentPool<Position> pool = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => pool.Add(-1, new Position()));
        Assert.False(pool.Contains(-1));
    }

    [Fact]
    public void LargeEntityIdsGrowSparseArray()
    {
        ComponentPool<Position> pool = new(1);
        pool.Add(1000, new Position(3f, 4f));

        Assert.Equal(1, pool.Count);
        Assert.True(pool.TryGet(1000, out Position stored));
        Assert.Equal(4f, stored.Y);
    }

    [Fact]
    public void ClearRemovesEverythingAndKeepsUsable()
    {
        ComponentPool<Position> pool = new();
        pool.Add(1, new Position(1f, 1f));
        pool.Add(2, new Position(2f, 2f));

        pool.Clear();

        Assert.Equal(0, pool.Count);
        Assert.Equal(0, pool.Entities.Length);
        Assert.False(pool.Contains(1));

        pool.Add(1, new Position(7f, 8f));
        Assert.Equal(1, pool.Count);
        Assert.True(pool.TryGet(1, out Position stored));
        Assert.Equal(7f, stored.X);
    }

    [Fact]
    public void ClassComponentsAreReleasedOnRemove()
    {
        ComponentPool<Health> pool = new();
        pool.Add(1, new Health { Current = 10 });

        pool.Remove(1);

        Assert.Equal(0, pool.Count);
        Assert.False(pool.Contains(1));
    }

    [Fact]
    public void IterationAndLookupDoNotAllocate()
    {
        ComponentPool<Position> pool = new();
        for (int i = 0; i < 64; i++)
        {
            pool.Add(i, new Position(i, i));
        }

        float sum = 0f;
        for (int warmup = 0; warmup < 100; warmup++)
        {
            sum += Sum(pool);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            sum += Sum(pool);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(sum > 0f);
    }

    private static float Sum(ComponentPool<Position> pool)
    {
        ReadOnlySpan<Position> components = pool.Components;
        float total = 0f;

        for (int i = 0; i < components.Length; i++)
        {
            if (pool.TryGet(pool.Entities[i], out Position found))
            {
                total += found.X + pool.Get(pool.Entities[i]).Y;
            }
        }

        return total;
    }
}
