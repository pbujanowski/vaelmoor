using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Turns the move input of the player into a velocity and an aim direction, then integrates the position of
/// every entity that has a <see cref="TransformComponent"/> and a <see cref="VelocityComponent"/> but no
/// <see cref="ColliderComponent"/>. Entities with a collider are integrated by <see cref="CollisionSystem"/>
/// so walls resolve per axis; no entity is moved twice.
/// Writes only the component pools, so it allocates nothing per frame.
/// </summary>
public sealed class MovementSystem : ISystem
{
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly IReadOnlyDictionary<string, RelicDefinition> _relics;
    private readonly InputService _input;

    public MovementSystem(
        EntityManager entities,
        InputService input,
        IReadOnlyDictionary<string, RelicDefinition>? relics = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(input);

        _transforms = entities.GetPool<TransformComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
        _stealths = entities.GetPool<StealthComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _relics = relics ?? RelicCatalog.Default;
        _input = input;
    }

    public void Update(float dt)
    {
        ApplyPlayerInput();
        IntegratePositions(dt);
    }

    /// <summary>
    /// Sets the player velocity from the move input. While block is held the aim stays locked, which enables strafing.
    /// </summary>
    private void ApplyPlayerInput()
    {
        Vector2 direction = _input.MoveDirection;
        bool isMoving = direction.LengthSquared() > 0f;

        if (isMoving && direction.LengthSquared() != 1f)
        {
            direction = Vector2.Normalize(direction);
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int entity = players[i];

            if (!_velocities.Contains(entity) || !_transforms.Contains(entity))
            {
                continue;
            }

            ref VelocityComponent velocity = ref _velocities.Get(entity);
            float speedScale = _stealths.TryGet(entity, out StealthComponent stealth) && stealth.IsCrouching
                ? StealthComponent.CrouchSpeedMultiplier
                : 1f;

            if (RelicCatalog.TryGetEquipped(_relics, _inventories, entity, out RelicDefinition relic))
            {
                speedScale *= MathF.Max(relic.MovementSpeedMultiplier, 0f);
            }

            velocity.Velocity = direction * velocity.BaseSpeed * speedScale;

            if (isMoving && !_input.IsBlockHeld)
            {
                _transforms.Get(entity).FacingDirection = direction;
            }
        }
    }

    private void IntegratePositions(float dt)
    {
        ReadOnlySpan<int> movers = _velocities.Entities;

        for (int i = 0; i < movers.Length; i++)
        {
            int entity = movers[i];

            if (!_transforms.Contains(entity) || _colliders.Contains(entity))
            {
                continue;
            }

            Vector2 velocity = _velocities.Get(entity).Velocity;
            ref TransformComponent transform = ref _transforms.Get(entity);
            transform.Position += velocity * dt;
        }
    }
}
