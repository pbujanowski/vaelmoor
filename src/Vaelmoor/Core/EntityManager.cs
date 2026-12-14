namespace Vaelmoor;

/// <summary>
/// Creates and destroys entities (plain <see cref="int"/> IDs) and owns one <see cref="ComponentPool{T}"/> per component type.
/// Freed IDs are reused from a stack, so creation and destruction allocate nothing after warm-up.
/// </summary>
public sealed class EntityManager
{
    /// <summary>ID value that never refers to a live entity.</summary>
    public const int InvalidEntity = -1;

    private readonly Dictionary<Type, IComponentPool> _poolsByType = new();
    private readonly List<IComponentPool> _pools = new();

    private bool[] _alive;
    private int[] _freeIds;
    private int _freeCount;
    private int _nextId;

    public EntityManager()
        : this(16)
    {
    }

    public EntityManager(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        int initialCapacity = Math.Max(capacity, 1);
        _alive = new bool[initialCapacity];
        _freeIds = new int[initialCapacity];
    }

    /// <summary>Number of live entities.</summary>
    public int Count { get; private set; }

    /// <summary>Number of component pools created so far.</summary>
    public int PoolCount => _pools.Count;

    public int CreateEntity()
    {
        int id;

        if (_freeCount > 0)
        {
            id = _freeIds[--_freeCount];
            _alive[id] = true;
        }
        else
        {
            id = _nextId++;
            EnsureIdCapacity(id);
            _alive[id] = true;
        }

        Count++;
        return id;
    }

    /// <summary>Destroys the entity, removes all its components and returns its ID to the free stack.</summary>
    public bool DestroyEntity(int entity)
    {
        if (!IsAlive(entity))
        {
            return false;
        }

        for (int i = 0; i < _pools.Count; i++)
        {
            _pools[i].Remove(entity);
        }

        _alive[entity] = false;
        Count--;

        if (_freeCount == _freeIds.Length)
        {
            Array.Resize(ref _freeIds, _freeIds.Length * 2);
        }

        _freeIds[_freeCount++] = entity;
        return true;
    }

    public bool IsAlive(int entity)
    {
        return entity >= 0
            && entity < _nextId
            && _alive[entity];
    }

    /// <summary>Returns the pool for <typeparamref name="T"/>, creating it on first use.</summary>
    public ComponentPool<T> GetPool<T>()
        where T : notnull
    {
        if (_poolsByType.TryGetValue(typeof(T), out IComponentPool? existing))
        {
            return (ComponentPool<T>)existing;
        }

        ComponentPool<T> pool = new();
        _poolsByType.Add(typeof(T), pool);
        _pools.Add(pool);
        return pool;
    }

    public void AddComponent<T>(int entity, in T component)
        where T : notnull
    {
        EnsureAlive(entity);
        GetPool<T>().Add(entity, component);
    }

    /// <summary>Removes the component. Returns <see langword="false"/> when the entity has none.</summary>
    public bool RemoveComponent<T>(int entity)
        where T : notnull
    {
        return _poolsByType.TryGetValue(typeof(T), out IComponentPool? pool) && pool.Remove(entity);
    }

    public bool TryGetComponent<T>(int entity, out T component)
        where T : notnull
    {
        if (_poolsByType.TryGetValue(typeof(T), out IComponentPool? pool))
        {
            return ((ComponentPool<T>)pool).TryGet(entity, out component);
        }

        component = default!;
        return false;
    }

    public bool HasComponent<T>(int entity)
        where T : notnull
    {
        return _poolsByType.TryGetValue(typeof(T), out IComponentPool? pool)
            && ((ComponentPool<T>)pool).Contains(entity);
    }

    /// <summary>
    /// Appends every live entity ID to <paramref name="destination"/>. The caller owns the list, so a zone reset
    /// can iterate the live entities without a heap allocation of its own.
    /// </summary>
    public void CollectEntities(List<int> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        for (int entity = 0; entity < _nextId; entity++)
        {
            if (_alive[entity])
            {
                destination.Add(entity);
            }
        }
    }

    /// <summary>Destroys every entity and removes every component, keeping pool and ID capacity.</summary>
    public void Clear()
    {
        for (int i = 0; i < _pools.Count; i++)
        {
            _pools[i].Clear();
        }

        Array.Clear(_alive, 0, _alive.Length);
        _freeCount = 0;
        _nextId = 0;
        Count = 0;
    }

    private void EnsureAlive(int entity)
    {
        if (!IsAlive(entity))
        {
            throw new ArgumentException($"Entity {entity} is not alive.", nameof(entity));
        }
    }

    private void EnsureIdCapacity(int entity)
    {
        if (entity < _alive.Length)
        {
            return;
        }

        int newSize = Math.Max(_alive.Length * 2, entity + 1);
        Array.Resize(ref _alive, newSize);

        if (_freeIds.Length < newSize)
        {
            Array.Resize(ref _freeIds, newSize);
        }
    }
}
