using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// Current movement vector in pixels per second and the top speed that drives it. Pure data.
/// </summary>
public struct VelocityComponent
{
    /// <summary>Velocity in pixels per second.</summary>
    public Vector2 Velocity;

    /// <summary>Speed used when a movement input is active, in pixels per second.</summary>
    public float BaseSpeed;

    public VelocityComponent(float baseSpeed)
        : this(Vector2.Zero, baseSpeed)
    {
    }

    public VelocityComponent(Vector2 velocity, float baseSpeed)
    {
        Velocity = velocity;
        BaseSpeed = baseSpeed;
    }
}
