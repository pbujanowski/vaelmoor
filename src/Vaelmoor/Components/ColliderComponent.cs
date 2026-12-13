using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// Axis-aligned collision box. <see cref="Bounds"/> holds the size, which is centered on
/// <see cref="TransformComponent.Position"/>; <see cref="Offset"/> shifts that center. Pure data.
/// </summary>
public struct ColliderComponent
{
    /// <summary>Box size in pixels; the box is centered on the entity position plus the offset.</summary>
    public Rectangle Bounds;

    /// <summary>Shift of the box center relative to the entity position, in pixels. Zero means centered.</summary>
    public Vector2 Offset;

    /// <summary>Solid colliders block movement; non-solid ones only report overlap (triggers).</summary>
    public bool IsSolid;

    public ColliderComponent(int width, int height, bool isSolid)
        : this(new Rectangle(0, 0, width, height), Vector2.Zero, isSolid)
    {
    }

    public ColliderComponent(Rectangle bounds, Vector2 offset, bool isSolid)
    {
        Bounds = bounds;
        Offset = offset;
        IsSolid = isSolid;
    }
}
