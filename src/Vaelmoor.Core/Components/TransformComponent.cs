using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// World position and combat orientation of an entity. Pure data; <see cref="Systems.MovementSystem"/> drives it.
/// </summary>
public struct TransformComponent
{
    /// <summary>
    /// World position in pixels. This is the exact geometric center of the entity: colliders, sprites and
    /// debug bounds are all derived from it (center-origin rule, AGENTS.md).
    /// </summary>
    public Vector2 Position;

    /// <summary>
    /// Normalized aim vector. Defaults to <c>(0, 1)</c> (down), which is the south facing of the 8-directional set.
    /// </summary>
    public Vector2 FacingDirection;

    public TransformComponent(Vector2 position)
        : this(position, new Vector2(0f, 1f))
    {
    }

    public TransformComponent(Vector2 position, Vector2 facingDirection)
    {
        Position = position;
        FacingDirection = facingDirection;
    }
}
