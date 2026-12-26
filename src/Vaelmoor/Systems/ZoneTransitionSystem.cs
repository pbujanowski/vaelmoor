using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Moves the player between zones when it touches a portal (T6.1).
/// <para>
/// The system checks the AABB overlap of every <see cref="PlayerTagComponent"/> body with every
/// <see cref="ZonePortalComponent"/>. A walk-over portal triggers immediately; a portal with
/// <see cref="ZonePortalComponent.RequiresInteract"/> needs the interact key. After a transition the player must
/// leave the portal bounds and a short cooldown must pass before another transition may start, so the player never
/// bounces between two zones. The camera snaps to the new position, because the smoothing would otherwise pan across
/// the whole map. Runs in the <c>Interaction</c> slot, right after <see cref="InteractionSystem"/>.
/// </para>
/// </summary>
public sealed class ZoneTransitionSystem : ISystem
{
    /// <summary>Minimum time between two transitions, in seconds.</summary>
    public const float TransitionCooldownSeconds = 0.5f;

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<ZonePortalComponent> _portals;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ZoneTransitionService _transitions;
    private readonly InputService? _input;
    private readonly Camera2D? _camera;
    private readonly EventBus? _events;
    private readonly QuestService? _quests;

    private float _cooldown;
    private bool _insidePortal;

    public ZoneTransitionSystem(
        EntityManager entities,
        ZoneTransitionService transitions,
        InputService? input = null,
        Camera2D? camera = null,
        EventBus? events = null,
        QuestService? quests = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(transitions);

        _transitions = transitions;
        _input = input;
        _camera = camera;
        _events = events;
        _quests = quests;

        _transforms = entities.GetPool<TransformComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _portals = entities.GetPool<ZonePortalComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
    }

    /// <summary>Number of zone transitions since the system was created.</summary>
    public int TransitionCount { get; private set; }

    /// <summary>Portal that caused the last transition; <see cref="EntityManager.InvalidEntity"/> when none.</summary>
    public int LastPortalEntity { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>True while the cooldown after a transition blocks a new one.</summary>
    public bool IsCoolingDown => _cooldown > 0f;

    /// <summary>Checks the portal overlap and loads the target zone on a valid touch.</summary>
    public void Update(float dt)
    {
        if (_cooldown > 0f)
        {
            _cooldown = MathF.Max(_cooldown - MathF.Max(dt, 0f), 0f);
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || !_colliders.Contains(player))
            {
                continue;
            }

            if (!TryFindPortal(player, out int portalEntity, out ZonePortalComponent portal))
            {
                // Leaving every portal re-arms the edge trigger.
                _insidePortal = false;
                continue;
            }

            // A quest-sealed or item-sealed portal reports a readable localized reason once per approach (T11.5, T19.2).
            bool sealedByQuest = !string.IsNullOrWhiteSpace(portal.PrerequisiteQuestId)
                && _quests is not null
                && _quests.GetState(portal.PrerequisiteQuestId) != QuestState.Completed;

            if (sealedByQuest || IsPortalSealedByItems(player, in portal))
            {
                if (!_insidePortal)
                {
                    _insidePortal = true;
                    Vector2 portalPosition = _transforms.Get(portalEntity).Position;
                    _events?.Publish(new WorldPropMessageEvent(player, portalPosition, WorldPropMessageKind.PortalLocked));
                }

                return;
            }

            if (_insidePortal || _cooldown > 0f)
            {
                return;
            }

            if (portal.RequiresInteract && !(_input?.IsInteractPressed ?? false))
            {
                return;
            }

            Transition(player, portalEntity, portal);
            return;
        }
    }

    /// <summary>True when any item-seal group of the portal has none of its required items in the player's bag (T19.2).</summary>
    private bool IsPortalSealedByItems(int player, in ZonePortalComponent portal)
    {
        string[][] groups = portal.PrerequisiteItemGroups;

        if (groups is null || groups.Length == 0)
        {
            return false;
        }

        if (!_inventories.TryGet(player, out InventoryComponent inventory) || inventory is null)
        {
            return true;
        }

        for (int i = 0; i < groups.Length; i++)
        {
            string[] group = groups[i];

            if (group is null || group.Length == 0)
            {
                continue;
            }

            bool satisfied = false;

            for (int j = 0; j < group.Length; j++)
            {
                if (HasInventoryItem(inventory, group[j]))
                {
                    satisfied = true;
                    break;
                }
            }

            if (!satisfied)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasInventoryItem(InventoryComponent inventory, string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || inventory.Items is null)
        {
            return false;
        }

        for (int i = 0; i < inventory.Items.Count; i++)
        {
            InventorySlot slot = inventory.Items[i];

            if (slot.Quantity > 0 && string.Equals(slot.ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Loads the target zone, snaps the camera and arms the cooldown.</summary>
    private void Transition(int player, int portalEntity, in ZonePortalComponent portal)
    {
        if (!_transitions.LoadZone(portal.TargetZoneId, portal.TargetEntryTag, player))
        {
            return;
        }

        LastPortalEntity = portalEntity;
        TransitionCount++;
        _insidePortal = true;
        _cooldown = TransitionCooldownSeconds;
        _camera?.SnapTo(_transitions.SpawnPoint);
    }

    /// <summary>First portal whose box overlaps the body of <paramref name="player"/>.</summary>
    private bool TryFindPortal(int player, out int portalEntity, out ZonePortalComponent portal)
    {
        portalEntity = EntityManager.InvalidEntity;
        portal = default;

        Vector2 position = _transforms.Get(player).Position;
        ColliderComponent body = _colliders.Get(player);
        ReadOnlySpan<int> portals = _portals.Entities;

        for (int i = 0; i < portals.Length; i++)
        {
            int candidate = portals[i];

            if (!_transforms.Contains(candidate) || !_colliders.Contains(candidate))
            {
                continue;
            }

            ZonePortalComponent value = _portals.Get(candidate);

            if (string.IsNullOrWhiteSpace(value.TargetZoneId))
            {
                continue;
            }

            if (!Overlaps(position, body, _transforms.Get(candidate).Position, _colliders.Get(candidate)))
            {
                continue;
            }

            portalEntity = candidate;
            portal = value;
            return true;
        }

        return false;
    }

    /// <summary>True when the two center-anchored AABBs share at least one pixel (center-origin rule).</summary>
    public static bool Overlaps(Vector2 firstPosition, in ColliderComponent first, Vector2 secondPosition, in ColliderComponent second)
    {
        return GetLeft(firstPosition, first) < GetRight(secondPosition, second)
            && GetRight(firstPosition, first) > GetLeft(secondPosition, second)
            && GetTop(firstPosition, first) < GetBottom(secondPosition, second)
            && GetBottom(firstPosition, first) > GetTop(secondPosition, second);
    }

    private static float GetLeft(Vector2 position, in ColliderComponent collider)
    {
        return position.X + collider.Offset.X - (collider.Bounds.Width * 0.5f);
    }

    private static float GetRight(Vector2 position, in ColliderComponent collider)
    {
        return position.X + collider.Offset.X + (collider.Bounds.Width * 0.5f);
    }

    private static float GetTop(Vector2 position, in ColliderComponent collider)
    {
        return position.Y + collider.Offset.Y - (collider.Bounds.Height * 0.5f);
    }

    private static float GetBottom(Vector2 position, in ColliderComponent collider)
    {
        return position.Y + collider.Offset.Y + (collider.Bounds.Height * 0.5f);
    }
}
