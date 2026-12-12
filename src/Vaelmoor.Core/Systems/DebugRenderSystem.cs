using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Core;

namespace Vaelmoor.Systems;

/// <summary>One line segment of the debug overlay, in world space.</summary>
public readonly struct DebugLine
{
    public DebugLine(Vector2 start, Vector2 end, Color color)
    {
        Start = start;
        End = end;
        Color = color;
    }

    public Vector2 Start { get; }

    public Vector2 End { get; }

    public Color Color { get; }
}

/// <summary>
/// F1 debug overlay. Draws a wireframe for every <see cref="ColliderComponent"/> (center-origin, so the
/// wireframe is exactly the physical AABB) and the frontal melee cone of every player entity. Projectile trajectories and enemy vision cones and hearing circles are added through
/// <see cref="SubmitTrajectory"/>, <see cref="SubmitVisionCone"/> and <see cref="SubmitHearingCircle"/>, so the
/// systems that own that data (T2.5, T3.4) can show it without the overlay knowing their components.
/// Every line goes through one 1x1 pixel texture, so drawing allocates nothing after the buffer warms up.
/// </summary>
public sealed class DebugRenderSystem : IDisposable
{
    /// <summary>Frontal cone rule from AGENTS.md: a target is in the melee cone when the dot product is at least this value.</summary>
    public const float MeleeConeDotThreshold = 0.5f;

    /// <summary>Length of the drawn player melee cone in world pixels.</summary>
    public const float MeleeConeRange = 56f;

    /// <summary>Segments used for a full hearing circle.</summary>
    public const int CircleSegments = 32;

    /// <summary>Segments used for the arc between the two edges of a cone.</summary>
    public const int ConeArcSegments = 12;

    private const float LineThickness = 1f;
    private const int InitialLineCapacity = 128;

    private static readonly Color _solidColliderColor = new(226, 132, 72);
    private static readonly Color _walkableColliderColor = new(96, 214, 128);
    private static readonly Color _meleeConeColor = new(240, 214, 96);
    private static readonly Color _trajectoryColor = new(120, 190, 255);
    private static readonly Color _visionConeColor = new(226, 124, 226);
    private static readonly Color _hearingCircleColor = new(140, 226, 210);

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly Camera2D _camera;
    private readonly SpriteBatch _spriteBatch;
    private readonly Texture2D _pixel;
    private readonly List<DebugLine> _lines = new(InitialLineCapacity);

    public DebugRenderSystem(EntityManager entities, GraphicsDevice graphicsDevice, Camera2D camera)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        ArgumentNullException.ThrowIfNull(camera);

        _transforms = entities.GetPool<TransformComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _camera = camera;

        _spriteBatch = new SpriteBatch(graphicsDevice);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });
    }

    /// <summary>True while the overlay is visible.</summary>
    public bool IsEnabled { get; private set; }

    /// <summary>Half angle of the melee cone derived from <see cref="MeleeConeDotThreshold"/>; 60 degrees for 0.5.</summary>
    public static float MeleeConeHalfAngleDegrees => GetHalfAngleDegrees(MeleeConeDotThreshold);

    /// <summary>Turns the overlay on or off. Bound to F1 by the game loop.</summary>
    public void Toggle()
    {
        IsEnabled = !IsEnabled;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
    }

    /// <summary>Half angle of the cone whose edge has the given dot product with the facing vector.</summary>
    public static float GetHalfAngleDegrees(float dotThreshold)
    {
        return MathF.Acos(Math.Clamp(dotThreshold, -1f, 1f)) * (180f / MathF.PI);
    }

    /// <summary>End point of one cone edge. <paramref name="side"/> is negative for the left edge and positive for the right.</summary>
    public static Vector2 GetConeEdge(Vector2 origin, Vector2 facing, float halfAngleDegrees, float range, int side)
    {
        float radians = MathHelper.ToRadians(MathF.Abs(halfAngleDegrees)) * (side < 0 ? -1f : 1f);
        Vector2 direction = Rotate(NormalizeOrDown(facing), radians);
        return origin + (direction * MathF.Max(range, 0f));
    }

    /// <summary>
    /// Point on the cone arc. <paramref name="t"/> runs from 0 at the left edge to 1 at the right edge,
    /// so the arc closes the cone between <see cref="GetConeEdge"/> calls.
    /// </summary>
    public static Vector2 GetArcPoint(Vector2 origin, Vector2 facing, float halfAngleDegrees, float range, float t)
    {
        float radians = MathHelper.ToRadians(MathF.Abs(halfAngleDegrees)) * ((2f * Math.Clamp(t, 0f, 1f)) - 1f);
        Vector2 direction = Rotate(NormalizeOrDown(facing), radians);
        return origin + (direction * MathF.Max(range, 0f));
    }

    /// <summary>Point on a circle. <paramref name="index"/> equal to <paramref name="segmentCount"/> closes the loop.</summary>
    public static Vector2 GetCirclePoint(Vector2 center, float radius, int index, int segmentCount)
    {
        if (segmentCount <= 0)
        {
            return center;
        }

        float angle = MathHelper.TwoPi * (index / (float)segmentCount);
        return center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * MathF.Max(radius, 0f);
    }

    /// <summary>End point of a projectile path that starts at <paramref name="start"/> and is alive for the given time.</summary>
    public static Vector2 GetTrajectoryEnd(Vector2 start, Vector2 velocity, float lifetime)
    {
        return start + (velocity * MathF.Max(lifetime, 0f));
    }

    /// <summary>Queues the path of a projectile as a single line.</summary>
    public void SubmitTrajectory(Vector2 start, Vector2 velocity, float lifetime)
    {
        _lines.Add(new DebugLine(start, GetTrajectoryEnd(start, velocity, lifetime), _trajectoryColor));
    }

    /// <summary>Queues the two edges and the closing arc of a vision cone.</summary>
    public void SubmitVisionCone(Vector2 origin, Vector2 facing, float range, float halfAngleDegrees)
    {
        AddConeLines(origin, facing, range, halfAngleDegrees, _visionConeColor);
    }

    /// <summary>Queues a hearing circle as a closed ring.</summary>
    public void SubmitHearingCircle(Vector2 center, float radius)
    {
        if (radius <= 0f)
        {
            return;
        }

        Vector2 previous = GetCirclePoint(center, radius, 0, CircleSegments);

        for (int i = 1; i <= CircleSegments; i++)
        {
            Vector2 point = GetCirclePoint(center, radius, i, CircleSegments);
            _lines.Add(new DebugLine(previous, point, _hearingCircleColor));
            previous = point;
        }
    }

    /// <summary>Draws the overlay. Does nothing while it is disabled.</summary>
    public void Draw()
    {
        if (!IsEnabled)
        {
            _lines.Clear();
            return;
        }

        _spriteBatch.Begin(transformMatrix: _camera.GetViewMatrix(), samplerState: SamplerState.PointClamp);

        DrawColliderWireframes();
        DrawPlayerMeleeCones();
        FlushQueuedLines();

        _spriteBatch.End();

        _lines.Clear();
    }

    public void Dispose()
    {
        _spriteBatch.Dispose();
        _pixel.Dispose();
    }

    private static Vector2 NormalizeOrDown(Vector2 facing)
    {
        return facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
    }

    private static Vector2 Rotate(Vector2 vector, float radians)
    {
        float cos = MathF.Cos(radians);
        float sin = MathF.Sin(radians);
        return new Vector2((vector.X * cos) - (vector.Y * sin), (vector.X * sin) + (vector.Y * cos));
    }

    private void AddConeLines(Vector2 origin, Vector2 facing, float range, float halfAngleDegrees, Color color)
    {
        Vector2 left = GetConeEdge(origin, facing, halfAngleDegrees, range, -1);
        Vector2 right = GetConeEdge(origin, facing, halfAngleDegrees, range, 1);

        _lines.Add(new DebugLine(origin, left, color));
        _lines.Add(new DebugLine(origin, right, color));

        Vector2 previous = left;

        for (int i = 1; i <= ConeArcSegments; i++)
        {
            Vector2 point = GetArcPoint(origin, facing, halfAngleDegrees, range, i / (float)ConeArcSegments);
            _lines.Add(new DebugLine(previous, point, color));
            previous = point;
        }
    }

    private void DrawColliderWireframes()
    {
        ReadOnlySpan<int> entities = _colliders.Entities;
        ReadOnlySpan<ColliderComponent> colliders = _colliders.Components;

        for (int i = 0; i < entities.Length; i++)
        {
            int entity = entities[i];

            if (!_transforms.Contains(entity))
            {
                continue;
            }

            ref readonly ColliderComponent collider = ref colliders[i];
            Rectangle bounds = CollisionSystem.GetWorldBounds(_transforms.Get(entity).Position, collider);
            Color color = collider.IsSolid ? _solidColliderColor : _walkableColliderColor;
            DrawWireRectangle(bounds, color);
        }
    }

    private void DrawPlayerMeleeCones()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player))
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);
            AddConeLines(transform.Position, transform.FacingDirection, MeleeConeRange, MeleeConeHalfAngleDegrees, _meleeConeColor);
        }
    }

    private void FlushQueuedLines()
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            DebugLine line = _lines[i];
            DrawLine(line.Start, line.End, line.Color);
        }
    }

    private void DrawWireRectangle(in Rectangle bounds, Color color)
    {
        Vector2 topLeft = new(bounds.Left, bounds.Top);
        Vector2 topRight = new(bounds.Right, bounds.Top);
        Vector2 bottomRight = new(bounds.Right, bounds.Bottom);
        Vector2 bottomLeft = new(bounds.Left, bounds.Bottom);

        DrawLine(topLeft, topRight, color);
        DrawLine(topRight, bottomRight, color);
        DrawLine(bottomRight, bottomLeft, color);
        DrawLine(bottomLeft, topLeft, color);
    }

    private void DrawLine(Vector2 start, Vector2 end, Color color)
    {
        Vector2 edge = end - start;
        float length = edge.Length();

        if (length <= 0f)
        {
            return;
        }

        _spriteBatch.Draw(
            _pixel,
            start,
            null,
            color,
            MathF.Atan2(edge.Y, edge.X),
            new Vector2(0f, 0.5f),
            new Vector2(length, LineThickness),
            SpriteEffects.None,
            0f);
    }
}
