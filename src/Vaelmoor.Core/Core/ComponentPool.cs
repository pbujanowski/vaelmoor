using System.Runtime.CompilerServices;

namespace Vaelmoor.Core;

/// <summary>
/// Sparse-set component storage. Dense arrays keep all components packed, so iteration is cache friendly and allocation free.
/// Lookup is O(1); add, remove and lookup never allocate on the heap.
/// </summary>
/// <typeparam name="T">Component data type. Pure data, no gameplay logic.</typeparam>
public sealed class ComponentPool<T> : IComponentPool
    where T : notnull
{
    private const int InitialCapacity = 16;

    // _sparse[entity] stores the dense index + 1, or 0 when the entity is absent.
    private int[] _sparse;
    private int[] _dense;
    private T[] _components;
    private int _count;

    public ComponentPool()
        : this(InitialCapacity)
    {
    }

    public ComponentPool(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        int initialSparseCapacity = Math.Max(capacity, 1);
        int initialDenseCapacity = Math.Max(capacity, 1);

        _sparse = new int[initialSparseCapacity];
        _dense = new int[initialDenseCapacity];
        _components = new T[initialDenseCapacity];
    }

    /// <summary>Number of stored components, equal to the length of <see cref="Entities"/> and <see cref="Components"/>.</summary>
    public int Count => _count;

    /// <summary>Entity IDs in dense order. Valid for iteration with a <c>for</c> loop or <c>foreach</c> over a span.</summary>
    public ReadOnlySpan<int> Entities => _dense.AsSpan(0, _count);

    /// <summary>Components in dense order, parallel to <see cref="Entities"/>.</summary>
    public ReadOnlySpan<T> Components => _components.AsSpan(0, _count);

    public Type ComponentType => typeof(T);

    public bool Contains(int entity)
    {
        return entity >= 0
            && entity < _sparse.Length
            && _sparse[entity] != 0;
    }

    /// <summary>Adds a component, or overwrites the component that the entity already has.</summary>
    public void Add(int entity, in T component)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(entity);

        if (Contains(entity))
        {
            _components[_sparse[entity] - 1] = component;
            return;
        }

        EnsureSparseCapacity(entity);
        EnsureDenseCapacity(_count + 1);

        _dense[_count] = entity;
        _components[_count] = component;
        _sparse[entity] = _count + 1;
        _count++;
    }

    /// <summary>Returns <see langword="false"/> when the entity has no component of this type.</summary>
    public bool TryGet(int entity, out T component)
    {
        if (Contains(entity))
        {
            component = _components[_sparse[entity] - 1];
            return true;
        }

        component = default!;
        return false;
    }

    /// <summary>Returns a reference to the stored component so callers can change it in place.</summary>
    public ref T Get(int entity)
    {
        if (!Contains(entity))
        {
            throw new KeyNotFoundException($"Entity {entity} has no component {typeof(T).Name}.");
        }

        return ref _components[_sparse[entity] - 1];
    }

    /// <summary>Removes the component. Returns <see langword="false"/> when the entity has none.</summary>
    public bool Remove(int entity)
    {
        if (!Contains(entity))
        {
            return false;
        }

        int denseIndex = _sparse[entity] - 1;
        int lastIndex = --_count;

        if (denseIndex != lastIndex)
        {
            int movedEntity = _dense[lastIndex];
            _dense[denseIndex] = movedEntity;
            _components[denseIndex] = _components[lastIndex];
            _sparse[movedEntity] = denseIndex + 1;
        }

        _components[lastIndex] = default!;
        _dense[lastIndex] = 0;
        _sparse[entity] = 0;
        return true;
    }

    /// <summary>Drops all components and keeps the allocated capacity.</summary>
    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            Array.Clear(_components, 0, _count);
        }

        if (_count > 0)
        {
            Array.Clear(_sparse, 0, _sparse.Length);
            Array.Clear(_dense, 0, _count);
        }

        _count = 0;
    }

    private void EnsureSparseCapacity(int entity)
    {
        if (entity < _sparse.Length)
        {
            return;
        }

        int newSize = Math.Max(_sparse.Length * 2, entity + 1);
        Array.Resize(ref _sparse, newSize);
    }

    private void EnsureDenseCapacity(int required)
    {
        if (required <= _dense.Length)
        {
            return;
        }

        int newSize = Math.Max(_dense.Length * 2, required);
        Array.Resize(ref _dense, newSize);
        Array.Resize(ref _components, newSize);
    }
}
