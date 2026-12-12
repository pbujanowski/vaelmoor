using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Core;

namespace Vaelmoor.Systems;

/// <summary>
/// Moves every entity that has a <see cref="TransformComponent"/>, a <see cref="VelocityComponent"/> and a
/// <see cref="ColliderComponent"/> by <c>Velocity * dt</c>, resolving the X and Y axes separately against solid colliders.
/// Separating the axes lets an entity slide along a wall instead of stopping dead.
/// Entities without a collider are integrated by <see cref="MovementSystem"/>; no entity is moved twice.
/// </summary>
public sealed class CollisionSystem : ISystem
{
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<ColliderComponent> _colliders;

    public CollisionSystem(EntityManager entities)
    {
        ArgumentNullException.ThrowIfNull(entities);

        _transforms = entities.GetPool<TransformComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
    }

    public void Update(float dt)
    {
        ReadOnlySpan<int> entities = _colliders.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            int entity = entities[i];

            // Solids without a velocity are walls: they stay where they are.
            if (!_transforms.Contains(entity) || !_velocities.Contains(entity))
            {
                continue;
            }

            Vector2 delta = _velocities.Get(entity).Velocity * dt;

            if (delta.X != 0f)
            {
                MoveOnX(entity, ref _transforms.Get(entity), ref _colliders.Get(entity), delta.X);
            }

            if (delta.Y != 0f)
            {
                MoveOnY(entity, ref _transforms.Get(entity), ref _colliders.Get(entity), delta.Y);
            }
        }
    }

    /// <summary>
    /// World-space rectangle of a collider, rounded to whole pixels. The box is centered on the position
    /// plus the offset (center-origin rule). Used for debug drawing and tests.
    /// </summary>
    public static Rectangle GetWorldBounds(Vector2 position, in ColliderComponent collider)
    {
        Vector2 min = GetMinCorner(position, collider);

        return new Rectangle(
            (int)MathF.Round(min.X),
            (int)MathF.Round(min.Y),
            collider.Bounds.Width,
            collider.Bounds.Height);
    }

    /// <summary>Top-left world corner of a collider: position + offset - half size.</summary>
    public static Vector2 GetMinCorner(Vector2 position, in ColliderComponent collider)
    {
        return new Vector2(
            position.X + collider.Offset.X - (collider.Bounds.Width * 0.5f),
            position.Y + collider.Offset.Y - (collider.Bounds.Height * 0.5f));
    }

    /// <summary>Axis-aligned overlap test. Boxes that only touch at an edge do not overlap.</summary>
    public static bool Overlaps(Vector2 positionA, in ColliderComponent a, Vector2 positionB, in ColliderComponent b)
    {
        Vector2 minA = GetMinCorner(positionA, a);
        Vector2 minB = GetMinCorner(positionB, b);

        float leftA = minA.X;
        float topA = minA.Y;
        float rightA = leftA + a.Bounds.Width;
        float bottomA = topA + a.Bounds.Height;

        float leftB = minB.X;
        float topB = minB.Y;
        float rightB = leftB + b.Bounds.Width;
        float bottomB = topB + b.Bounds.Height;

        return leftA < rightB
            && rightA > leftB
            && topA < bottomB
            && bottomA > topB;
    }

    private void MoveOnX(int entity, ref TransformComponent transform, ref ColliderComponent collider, float deltaX)
    {
        Vector2 candidate = transform.Position;
        candidate.X += deltaX;

        ReadOnlySpan<int> entities = _colliders.Entities;
        ReadOnlySpan<ColliderComponent> colliders = _colliders.Components;

        for (int i = 0; i < entities.Length; i++)
        {
            int other = entities[i];

            if (other == entity || !colliders[i].IsSolid || !_transforms.Contains(other))
            {
                continue;
            }

            ref readonly ColliderComponent solid = ref colliders[i];
            Vector2 solidPosition = _transforms.Get(other).Position;

            if (!Overlaps(candidate, collider, solidPosition, solid))
            {
                continue;
            }

            float solidLeft = solidPosition.X + solid.Offset.X - (solid.Bounds.Width * 0.5f);
            float solidRight = solidLeft + solid.Bounds.Width;
            float halfWidth = collider.Bounds.Width * 0.5f;

            candidate.X = deltaX > 0f
                ? MathF.Min(candidate.X, solidLeft - collider.Offset.X - halfWidth)
                : MathF.Max(candidate.X, solidRight - collider.Offset.X + halfWidth);
        }

        transform.Position.X = candidate.X;
    }

    private void MoveOnY(int entity, ref TransformComponent transform, ref ColliderComponent collider, float deltaY)
    {
        Vector2 candidate = transform.Position;
        candidate.Y += deltaY;

        ReadOnlySpan<int> entities = _colliders.Entities;
        ReadOnlySpan<ColliderComponent> colliders = _colliders.Components;

        for (int i = 0; i < entities.Length; i++)
        {
            int other = entities[i];

            if (other == entity || !colliders[i].IsSolid || !_transforms.Contains(other))
            {
                continue;
            }

            ref readonly ColliderComponent solid = ref colliders[i];
            Vector2 solidPosition = _transforms.Get(other).Position;

            if (!Overlaps(candidate, collider, solidPosition, solid))
            {
                continue;
            }

            float solidTop = solidPosition.Y + solid.Offset.Y - (solid.Bounds.Height * 0.5f);
            float solidBottom = solidTop + solid.Bounds.Height;
            float halfHeight = collider.Bounds.Height * 0.5f;

            candidate.Y = deltaY > 0f
                ? MathF.Min(candidate.Y, solidTop - collider.Offset.Y - halfHeight)
                : MathF.Max(candidate.Y, solidBottom - collider.Offset.Y + halfHeight);
        }

        transform.Position.Y = candidate.Y;
    }
}
