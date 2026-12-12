namespace Vaelmoor.Core;

/// <summary>
/// Holds the entity store, the event bus and the ordered system list.
/// <see cref="Update"/> runs every system once, in registration order, so gameplay stays deterministic.
/// </summary>
public sealed class World
{
    private readonly List<ISystem> _systems = new();
    private bool _started;

    public World()
        : this(new EntityManager(), new EventBus())
    {
    }

    public World(EntityManager entities, EventBus events)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        Entities = entities;
        Events = events;
    }

    public EntityManager Entities { get; }

    public EventBus Events { get; }

    /// <summary>Systems in execution order.</summary>
    public IReadOnlyList<ISystem> Systems => _systems;

    public int SystemCount => _systems.Count;

    /// <summary>
    /// Appends a system. The list is sealed once <see cref="Update"/> starts, so a running game cannot change its order.
    /// </summary>
    public void AddSystem(ISystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        if (_started)
        {
            throw new InvalidOperationException("Systems cannot be registered after the world has started updating.");
        }

        if (_systems.Contains(system))
        {
            throw new ArgumentException("System is already registered.", nameof(system));
        }

        _systems.Add(system);
    }

    public void Update(float dt)
    {
        _started = true;

        for (int i = 0; i < _systems.Count; i++)
        {
            _systems[i].Update(dt);
        }
    }
}
