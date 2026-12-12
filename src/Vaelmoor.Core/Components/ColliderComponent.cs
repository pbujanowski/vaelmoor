using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// Axis-aligned collision box. <see cref="Bounds"/> holds the size, <see cref="Offset"/> places its
/// top-left corner relative to <see cref="TransformComponent.Position"/> (the feet of the sprite). Pure data.
/// </summary>
public struct ColliderComponent
{
    /// <summary>Box size in pixels; the location is derived from the position and the offset.</summary>
    public Rectangle Bounds;

    /// <summary>Top-left corner of the box relative to the entity position, in pixels.</summary>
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
