using Vaelmoor.Components;

namespace Vaelmoor.Systems;

/// <summary>
/// Removes dead entities at the end of the frame (T3.2b). It listens to <see cref="EntityDiedEvent"/> and queues
/// every reported entity, then destroys the queued non-player entities in <see cref="Update"/>.
/// <para>
/// The player entity is never destroyed by death cleanup, because respawn (T5.2) needs it to survive.
/// Unknown or already destroyed ids are ignored, so several events for the same entity are harmless.
/// Runs last, in the <c>Cleanup</c> slot of the AGENTS.md system order, after every combat system published
/// its events. The queue is pre-allocated and reused, so a frame allocates nothing in steady state.
/// </para>
/// </summary>
public sealed class EntityCleanupSystem : ISystem, IDisposable
{
    /// <summary>Initial size of the reused death queue.</summary>
    public const int InitialPendingCapacity = 8;

    private readonly EntityManager _entities;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly EventBus _events;
    private readonly List<int> _pendingDeaths = new(InitialPendingCapacity);

    public EntityCleanupSystem(EntityManager entities, EventBus events)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        _entities = entities;
        _players = entities.GetPool<PlayerTagComponent>();
        _events = events;

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
    }

    /// <summary>Number of deaths waiting for the next <see cref="Update"/>.</summary>
    public int PendingDeathCount => _pendingDeaths.Count;

    /// <summary>Destroys every queued non-player entity that is still alive, then clears the queue.</summary>
    public void Update(float dt)
    {
        for (int i = 0; i < _pendingDeaths.Count; i++)
        {
            int entity = _pendingDeaths[i];

            if (_players.Contains(entity))
            {
                continue;
            }

            _entities.DestroyEntity(entity);
        }

        _pendingDeaths.Clear();
    }

    /// <summary>Removes the death subscription.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _pendingDeaths.Clear();
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        // One death can be published more than once; queue it only once so the id is destroyed a single time.
        if (_pendingDeaths.Contains(evt.EntityId))
        {
            return;
        }

        _pendingDeaths.Add(evt.EntityId);
    }
}
