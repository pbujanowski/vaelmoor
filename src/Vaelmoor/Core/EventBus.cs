namespace Vaelmoor;

/// <summary>
/// Generic, typed publish/subscribe bus for cross-system side effects (XP, quests, loot, SFX, floating text).
/// Handler arrays are allocated on subscribe, never on <see cref="Publish{T}"/>.
/// </summary>
public sealed class EventBus
{
    private readonly Dictionary<Type, object> _handlers = new();

    /// <summary>Registers a handler. The same handler is registered only once per event type.</summary>
    public void Subscribe<T>(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        if (!_handlers.TryGetValue(typeof(T), out object? box))
        {
            box = new HandlerList<T>();
            _handlers.Add(typeof(T), box);
        }

        ((HandlerList<T>)box).Add(handler);
    }

    /// <summary>Removes a handler. Returns <see langword="false"/> when it was not registered.</summary>
    public bool Unsubscribe<T>(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        return _handlers.TryGetValue(typeof(T), out object? box)
            && ((HandlerList<T>)box).Remove(handler);
    }

    /// <summary>
    /// Delivers <paramref name="evt"/> to every handler registered for <typeparamref name="T"/>
    /// at the moment the call starts. Handlers added or removed during the call take effect on the next publish.
    /// </summary>
    public void Publish<T>(T evt)
    {
        if (!_handlers.TryGetValue(typeof(T), out object? box))
        {
            return;
        }

        // The handler array is replaced, never changed, so this loop stays stable while handlers subscribe during publish.
        Action<T>[] handlers = ((HandlerList<T>)box).Handlers;

        for (int i = 0; i < handlers.Length; i++)
        {
            Action<T>? handler = handlers[i];
            if (handler is not null)
            {
                handler(evt);
            }
        }
    }

    /// <summary>Number of handlers registered for <typeparamref name="T"/>.</summary>
    public int SubscriberCount<T>()
    {
        return _handlers.TryGetValue(typeof(T), out object? box)
            ? ((HandlerList<T>)box).Handlers.Length
            : 0;
    }

    /// <summary>Removes every handler of every event type.</summary>
    public void Clear()
    {
        _handlers.Clear();
    }

    /// <summary>
    /// Immutable handler snapshot, replaced on every subscribe or unsubscribe.
    /// <see cref="Publish{T}"/> reads one snapshot, so handlers can change the list while it runs and no array is allocated during delivery.
    /// </summary>
    private sealed class HandlerList<T>
    {
        public HandlerList()
        {
            Handlers = Array.Empty<Action<T>>();
        }

        public Action<T>[] Handlers { get; private set; }

        public void Add(Action<T> handler)
        {
            if (Array.IndexOf(Handlers, handler) >= 0)
            {
                return;
            }

            Action<T>[] updated = new Action<T>[Handlers.Length + 1];
            Array.Copy(Handlers, updated, Handlers.Length);
            updated[Handlers.Length] = handler;
            Handlers = updated;
        }

        public bool Remove(Action<T> handler)
        {
            int index = Array.IndexOf(Handlers, handler);
            if (index < 0)
            {
                return false;
            }

            if (Handlers.Length == 1)
            {
                Handlers = Array.Empty<Action<T>>();
                return true;
            }

            Action<T>[] updated = new Action<T>[Handlers.Length - 1];
            Array.Copy(Handlers, 0, updated, 0, index);
            Array.Copy(Handlers, index + 1, updated, index, Handlers.Length - index - 1);
            Handlers = updated;
            return true;
        }
    }
}
