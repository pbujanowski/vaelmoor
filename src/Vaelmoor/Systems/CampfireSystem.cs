using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Campfire hub and resting (T5.2).
/// <para>
/// On the edge-triggered interact press the system looks for the nearest <see cref="CampfireComponent"/> that is
/// inside its own <see cref="CampfireComponent.InteractRange"/> and in front of the player's
/// <see cref="TransformComponent.FacingDirection"/> (8-directional aiming, no mouse). Resting restores 100% health
/// and stamina, clears <see cref="StatsComponent.CurrentDread"/>, then publishes <see cref="CampfireRestedEvent"/>
/// so the zone respawns its enemies and later systems hear about the rest. A campfire with
/// <see cref="CampfireComponent.AutoSave"/> also publishes <see cref="AutoSaveRequestedEvent"/>; the save system of
/// T5.3 subscribes to it, so resting works before that system exists.
/// </para>
/// <para>
/// The update only iterates the sparse-set pools, and the events are published on a key press, so resting frames
/// allocate nothing. Runs in the <c>Interaction</c> slot, before <see cref="InteractionSystem"/>, so a campfire
/// wins over an NPC that is also in reach.
/// </para>
/// </summary>
public sealed class CampfireSystem : ISystem
{
    /// <summary>Minimum dot between the player's facing and the direction to the campfire; <c>0.5</c> is the frontal 120° cone.</summary>
    public const float FacingDotThreshold = 0.5f;

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<CampfireComponent> _campfires;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly InputService _input;
    private readonly EventBus _events;

    public CampfireSystem(EntityManager entities, EventBus events, InputService input)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(input);

        _input = input;
        _events = events;

        _transforms = entities.GetPool<TransformComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _campfires = entities.GetPool<CampfireComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
    }

    /// <summary>Gold paid to rest at a campfire (T22.1); zero by default and raised by the Ashen Oath vow.</summary>
    public int RestGoldCost { get; set; }

    /// <summary>Campfire the player rested at last; <see cref="EntityManager.InvalidEntity"/> when none.</summary>
    public int LastRestedCampfire { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>Number of rests since the system was created.</summary>
    public int RestCount { get; private set; }

    /// <summary>Acts only on the edge-triggered interact press and rests at the first campfire in reach.</summary>
    public void Update(float dt)
    {
        if (!_input.IsInteractPressed)
        {
            return;
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);

            if (!TryFindCampfire(transform.Position, transform.FacingDirection, out int campfire))
            {
                continue;
            }

            if (!TryPayRestCost(player))
            {
                continue;
            }

            Rest(player, campfire);
            return;
        }
    }

    /// <summary>Restores the vitals of the player, lowers Dread to its floor (zero unless a branch set a minimum) and announces the rest.</summary>
    private void Rest(int player, int campfireEntity)
    {
        CampfireComponent campfire = _campfires.Get(campfireEntity);
        Vector2 restPosition = _transforms.Get(campfireEntity).Position;

        if (_stats.Contains(player))
        {
            ref StatsComponent stats = ref _stats.Get(player);
            stats.CurrentHealth = MathF.Max(stats.MaxHealth, 0f);
            stats.CurrentStamina = MathF.Max(stats.MaxStamina, 0f);
            stats.CurrentDread = MathF.Max(stats.MinDreadFloor, 0f);
            stats.LanternFuel = StatsComponent.MaxLanternFuel;
        }

        LastRestedCampfire = campfireEntity;
        RestCount++;

        _events.Publish(new CampfireRestedEvent(campfireEntity, player, restPosition, campfire.RespawnsZoneEnemies));

        if (campfire.AutoSave)
        {
            _events.Publish(new AutoSaveRequestedEvent(player, campfireEntity));
        }
    }

    /// <summary>
    /// Nearest campfire inside its interact range and in the frontal cone. A player standing exactly on the
    /// campfire may always rest, because there is no direction to check.
    /// </summary>
    private bool TryFindCampfire(Vector2 playerPosition, Vector2 facingDirection, out int nearestCampfire)
    {
        nearestCampfire = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        Vector2 facing = NormalizeOrZero(facingDirection);
        ReadOnlySpan<int> campfires = _campfires.Entities;

        for (int i = 0; i < campfires.Length; i++)
        {
            int campfire = campfires[i];

            if (!_transforms.Contains(campfire))
            {
                continue;
            }

            Vector2 delta = _transforms.Get(campfire).Position - playerPosition;
            float distanceSquared = delta.LengthSquared();
            float range = MathF.Max(_campfires.Get(campfire).InteractRange, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            if (distanceSquared > 0f
                && (facing.LengthSquared() <= 0f || Vector2.Dot(Vector2.Normalize(delta), facing) < FacingDotThreshold))
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestCampfire = campfire;
        }

        return nearestCampfire != EntityManager.InvalidEntity;
    }

    /// <summary>Charges the rest gold cost, if any; returns false when the player cannot afford it.</summary>
    private bool TryPayRestCost(int player)
    {
        if (RestGoldCost <= 0)
        {
            return true;
        }

        if (!_inventories.TryGet(player, out InventoryComponent inventory) || inventory.Gold < RestGoldCost)
        {
            return false;
        }

        inventory.Gold -= RestGoldCost;
        return true;
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private static Vector2 NormalizeOrZero(Vector2 direction)
    {
        return direction.LengthSquared() > 0f ? Vector2.Normalize(direction) : Vector2.Zero;
    }
}
