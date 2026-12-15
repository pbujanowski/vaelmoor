using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Draws every <see cref="SpriteComponent"/> with its texture when the asset exists, or as a color-coded
/// greybox silhouette with a <see cref="TransformComponent.FacingDirection"/> pointer when it does not.
/// Everything is centered on <see cref="TransformComponent.Position"/>, so visual edges match collider edges.
/// A missing texture never crashes the game. The camera follows the player here.
/// </summary>
public sealed class RenderSystem : IDisposable
{
    /// <summary>Windup flash toggles per second.</summary>
    public const float WindupFlashRate = 8f;

    /// <summary>Initial size of the reusable Y-sort buffer; it only grows when the sprite count exceeds it.</summary>
    public const int InitialSortCapacity = 64;

    private static readonly Color _flashColor = new(228, 44, 44);
    private static readonly Color _facingPointerColor = new(250, 238, 200);
    private static readonly Color _neutralGrey = new(140, 138, 148);
    private static readonly Color _wallCampColor = new(126, 82, 46);
    private static readonly Color _wallWoodsColor = new(34, 58, 40);
    private static readonly Color _wallSwampColor = new(94, 106, 68);
    private static readonly Color _worldPortalColor = new(64, 220, 230);

    // Cached once so Span.Sort never has to box a struct comparer or allocate a delegate per frame.
    private static readonly Comparison<RenderEntry> _sortComparison = CompareEntries;

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<SpriteComponent> _sprites;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<SpriteAnimationComponent> _animations;
    private readonly Camera2D _camera;
    private readonly SpriteBatch _spriteBatch;
    private readonly Texture2D _pixel;
    private readonly Func<string, Texture2D?>? _textureLookup;
    private readonly Action<string> _warningSink;

    // Pre-allocated, reused every frame so Draw() never allocates in steady state.
    private RenderEntry[] _sortBuffer = new RenderEntry[InitialSortCapacity];

    private bool _missingTextureWarned;
    private float _flashTime;

    /// <summary>
    /// Ground tiles of the active zone. Drawn before the Y-sorted entities and culled to the camera viewport, so a
    /// zone needs no floor entity and the draw cost follows the visible tiles (T6.1). <see langword="null"/> draws
    /// no floor.
    /// </summary>
    public ZoneFloorLayer? FloorLayer { get; set; }

    public RenderSystem(EntityManager entities, GraphicsDevice graphicsDevice, Camera2D camera, Func<string, Texture2D?>? textureLookup = null, Action<string>? warningSink = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        ArgumentNullException.ThrowIfNull(camera);

        _transforms = entities.GetPool<TransformComponent>();
        _sprites = entities.GetPool<SpriteComponent>();
        _colliders = entities.GetPool<ColliderComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _animations = entities.GetPool<SpriteAnimationComponent>();
        _camera = camera;
        _textureLookup = textureLookup;
        _warningSink = warningSink ?? DefaultWarningSink;

        _spriteBatch = new SpriteBatch(graphicsDevice);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });
    }

    /// <summary>Centered screen rectangle of a sprite: position minus half the size.</summary>
    public static Rectangle GetDestinationRectangle(Vector2 position, Point frameSize)
    {
        int width = frameSize.X > 0 ? frameSize.X : SpriteComponent.DefaultFrameSize.X;
        int height = frameSize.Y > 0 ? frameSize.Y : SpriteComponent.DefaultFrameSize.Y;

        return new Rectangle(
            (int)MathF.Round(position.X - (width * 0.5f)),
            (int)MathF.Round(position.Y - (height * 0.5f)),
            width,
            height);
    }

    /// <summary>
    /// Source rectangle of one frame in a horizontal 64x64 sprite sheet strip. When the texture is smaller than the
    /// requested frame, the whole texture is returned, so a single sprite (or a broken sheet) still draws.
    /// </summary>
    public static Rectangle GetSourceRectangle(int textureWidth, int textureHeight, Point frameSize, int frameIndex)
    {
        int frameWidth = frameSize.X > 0 ? frameSize.X : SpriteComponent.DefaultFrameSize.X;
        int frameHeight = frameSize.Y > 0 ? frameSize.Y : SpriteComponent.DefaultFrameSize.Y;
        int frame = Math.Max(frameIndex, 0);

        if (textureWidth < (frame + 1) * frameWidth || textureHeight < frameHeight)
        {
            return new Rectangle(0, 0, textureWidth, textureHeight);
        }

        return new Rectangle(frame * frameWidth, 0, frameWidth, frameHeight);
    }

    /// <summary>End point of the facing pointer that the greybox silhouette shows.</summary>
    public static Vector2 GetFacingPointerEnd(Vector2 anchor, Vector2 facingDirection, float length)
    {
        Vector2 direction = facingDirection.LengthSquared() > 0f
            ? Vector2.Normalize(facingDirection)
            : new Vector2(0f, 1f);

        return anchor + (direction * length);
    }

    /// <summary>
    /// Stable greybox color derived from the texture key. The same key always gives the same color,
    /// so entities stay recognizable without an asset. Biome walls and portals use hand-picked colors that
    /// survive the missing-asset fallback, and an empty key gives a neutral grey.
    /// </summary>
    public static Color GetGreyboxColor(string? textureKey)
    {
        if (string.IsNullOrEmpty(textureKey))
        {
            return _neutralGrey;
        }

        switch (textureKey)
        {
            case "wall_camp":
                return _wallCampColor;

            case "wall_woods":
                return _wallWoodsColor;

            case "wall_swamp":
                return _wallSwampColor;

            case "world_portal":
                return _worldPortalColor;
        }

        uint hash = 2166136261u;

        for (int i = 0; i < textureKey.Length; i++)
        {
            hash ^= textureKey[i];
            hash *= 16777619u;
        }

        float hue = (hash % 360u) / 360f;
        return FromHsv(hue, 0.45f, 0.8f);
    }

    /// <summary>
    /// Flash color for the windup telegraph: white on even beats, red on odd beats.
    /// A negative time counts as zero, so the first beat is always white.
    /// </summary>
    public static Color GetFlashColor(bool isWindup, float time)
    {
        if (!isWindup)
        {
            return Color.White;
        }

        int beat = (int)(MathF.Max(time, 0f) * WindupFlashRate);
        return (beat & 1) == 0 ? Color.White : _flashColor;
    }

    /// <summary>Tint applied to the sprite texture, including the windup flash.</summary>
    public static Color GetDisplayTint(in SpriteComponent sprite, bool isWindup, float time)
    {
        return MultiplyTint(sprite.Tint, GetFlashColor(isWindup, time));
    }

    /// <summary>Component-wise tint multiply; MonoGame's <see cref="Color"/> has no color-by-color operator.</summary>
    public static Color MultiplyTint(Color first, Color second)
    {
        return new Color(
            (byte)((first.R * second.R) / 255),
            (byte)((first.G * second.G) / 255),
            (byte)((first.B * second.B) / 255),
            (byte)((first.A * second.A) / 255));
    }

    /// <summary>
    /// Depth key for Y-sorting: the collider's bottom edge when the entity has a collider, otherwise the
    /// entity center. Lower values are drawn first, so entities lower on screen overlap those above them.
    /// </summary>
    public static float GetSortY(Vector2 position, in ColliderComponent collider)
    {
        return position.Y + collider.Offset.Y + (collider.Bounds.Height * 0.5f);
    }

    /// <summary>
    /// Fills <paramref name="destination"/> with one entry per renderable sprite, in ECS order, without allocating.
    /// Sprites without a transform are skipped because there is nothing to position them with. Returns the entry count.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="destination"/> cannot hold every entry.</exception>
    public static int CollectRenderEntries(
        ReadOnlySpan<int> spriteEntities,
        ComponentPool<TransformComponent> transforms,
        ComponentPool<ColliderComponent> colliders,
        Span<RenderEntry> destination)
    {
        ArgumentNullException.ThrowIfNull(transforms);
        ArgumentNullException.ThrowIfNull(colliders);

        int count = 0;

        for (int i = 0; i < spriteEntities.Length; i++)
        {
            int entity = spriteEntities[i];

            if (!transforms.Contains(entity))
            {
                continue;
            }

            if (count >= destination.Length)
            {
                throw new ArgumentException("The render entry buffer is too small for every sprite.", nameof(destination));
            }

            Vector2 position = transforms.Get(entity).Position;
            float sortY = colliders.TryGet(entity, out ColliderComponent collider)
                ? GetSortY(position, collider)
                : position.Y;

            destination[count++] = new RenderEntry(entity, sortY);
        }

        return count;
    }

    /// <summary>
    /// Sorts entries in place by ascending depth, with the entity ID breaking ties so equal depths keep a
    /// deterministic draw order. Uses a cached comparison delegate, so no LINQ and no per-frame allocation.
    /// </summary>
    public static void SortRenderEntries(Span<RenderEntry> entries)
    {
        entries.Sort(_sortComparison);
    }

    /// <summary>Orders render entries by depth, then by entity ID for determinism.</summary>
    private static int CompareEntries(RenderEntry x, RenderEntry y)
    {
        int depth = x.SortY.CompareTo(y.SortY);
        return depth != 0 ? depth : x.EntityId.CompareTo(y.EntityId);
    }

    /// <summary>One queued sprite: its entity ID and depth key.</summary>
    public readonly struct RenderEntry
    {
        public RenderEntry(int entityId, float sortY)
        {
            EntityId = entityId;
            SortY = sortY;
        }

        public int EntityId { get; }

        public float SortY { get; }
    }

    /// <summary>Advances the camera follow and the flash timer. Call once per frame before <see cref="Draw"/>.</summary>
    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);
        _flashTime += step;

        if (TryGetPlayerPosition(out Vector2 playerPosition))
        {
            _camera.Follow(playerPosition, step);
        }
        else
        {
            _camera.UpdateShake(step);
        }
    }

    public void Draw()
    {
        _spriteBatch.Begin(transformMatrix: _camera.GetViewMatrix(), samplerState: SamplerState.PointClamp);

        DrawFloor();

        ReadOnlySpan<int> spriteEntities = _sprites.Entities;
        EnsureSortCapacity(spriteEntities.Length);

        int count = CollectRenderEntries(spriteEntities, _transforms, _colliders, _sortBuffer.AsSpan());
        Span<RenderEntry> sorted = _sortBuffer.AsSpan(0, count);
        SortRenderEntries(sorted);

        for (int i = 0; i < sorted.Length; i++)
        {
            int entity = sorted[i].EntityId;
            ref readonly SpriteComponent sprite = ref _sprites.Get(entity);
            TransformComponent transform = _transforms.Get(entity);
            bool isWindup = _actions.TryGet(entity, out ActionStateComponent action) && action.CurrentPhase == ActionPhase.Windup;
            Color tint = GetDisplayTint(sprite, isWindup, _flashTime);
            Rectangle destination = GetDestinationRectangle(transform.Position, sprite.FrameSize);
            Texture2D? texture = ResolveTexture(sprite.TextureKey);

            if (texture is not null)
            {
                int frameIndex = _animations.TryGet(entity, out SpriteAnimationComponent animation) ? animation.FrameIndex : 0;
                Rectangle source = GetSourceRectangle(texture.Width, texture.Height, sprite.FrameSize, frameIndex);
                SpriteEffects effects = sprite.FlipX ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                _spriteBatch.Draw(texture, destination, source, tint, 0f, Vector2.Zero, effects, 0f);
            }
            else
            {
                _spriteBatch.Draw(_pixel, destination, MultiplyTint(GetGreyboxColor(sprite.TextureKey), tint));
            }

            DrawFacingPointer(entity, transform, destination);
        }

        _spriteBatch.End();
    }

    /// <summary>
    /// Draws the walkable floor tiles that the camera can see, in world space, before the sorted entities. The loop
    /// walks the visible tile range only and never allocates.
    /// </summary>
    private void DrawFloor()
    {
        ZoneFloorLayer? floor = FloorLayer;

        if (floor is null)
        {
            return;
        }

        ZoneMapLayout layout = floor.Layout;

        if (layout.IsEmpty)
        {
            return;
        }

        float zoom = MathF.Max(_camera.Zoom, 0.01f);
        float halfWidth = _camera.ViewportWidth / (2f * zoom);
        float halfHeight = _camera.ViewportHeight / (2f * zoom);
        int tileSize = layout.TileSize;
        int minX = Math.Clamp((int)MathF.Floor((_camera.Position.X - halfWidth) / tileSize), 0, layout.Width - 1);
        int maxX = Math.Clamp((int)MathF.Ceiling((_camera.Position.X + halfWidth) / tileSize), 0, layout.Width - 1);
        int minY = Math.Clamp((int)MathF.Floor((_camera.Position.Y - halfHeight) / tileSize), 0, layout.Height - 1);
        int maxY = Math.Clamp((int)MathF.Ceiling((_camera.Position.Y + halfHeight) / tileSize), 0, layout.Height - 1);
        Texture2D? texture = ResolveTexture(floor.GroundTextureKey);
        Color greybox = GetGreyboxColor(floor.GroundTextureKey);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                if (layout.GetTile(x, y) != ZoneTile.Floor)
                {
                    continue;
                }

                Rectangle destination = new(x * tileSize, y * tileSize, tileSize, tileSize);

                if (texture is not null)
                {
                    _spriteBatch.Draw(texture, destination, Color.White);
                }
                else
                {
                    _spriteBatch.Draw(_pixel, destination, greybox);
                }
            }
        }
    }

    private static Color FromHsv(float hue, float saturation, float value)
    {
        float sector = hue * 6f;
        int index = (int)sector % 6;
        float fraction = sector - MathF.Floor(sector);

        float p = value * (1f - saturation);
        float q = value * (1f - (saturation * fraction));
        float t = value * (1f - (saturation * (1f - fraction)));

        (float r, float g, float b) = index switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q),
        };

        return new Color(r, g, b, 1f);
    }

    private bool TryGetPlayerPosition(out Vector2 position)
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (_transforms.Contains(player))
            {
                position = _transforms.Get(player).Position;
                return true;
            }
        }

        position = Vector2.Zero;
        return false;
    }

    private Texture2D? ResolveTexture(string? textureKey)
    {
        if (_textureLookup is null || string.IsNullOrEmpty(textureKey))
        {
            return null;
        }

        Texture2D? texture = _textureLookup(textureKey);

        if (texture is null && !_missingTextureWarned)
        {
            _missingTextureWarned = true;
            _warningSink($"Sprite texture '{textureKey}' is missing; drawing greybox silhouettes.");
        }

        return texture;
    }

    /// <summary>
    /// Draws the facing pointer, but only for active actors. Static obstacles have no velocity, so their
    /// transforms carry no meaningful facing and they get no pointer line.
    /// </summary>
    private void DrawFacingPointer(int entity, in TransformComponent transform, Rectangle destination)
    {
        if (!_velocities.Contains(entity))
        {
            return;
        }

        float length = MathF.Min(destination.Width, destination.Height) * 0.5f;

        if (length <= 0f)
        {
            return;
        }

        Vector2 anchor = new(destination.Center.X, destination.Center.Y);
        Vector2 end = GetFacingPointerEnd(anchor, transform.FacingDirection, length);
        DrawLine(anchor, end, _facingPointerColor, 2f);
    }

    private void DrawLine(Vector2 start, Vector2 end, Color color, float thickness)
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
            new Vector2(length, thickness),
            SpriteEffects.None,
            0f);
    }

    private void EnsureSortCapacity(int required)
    {
        if (required <= _sortBuffer.Length)
        {
            return;
        }

        int newSize = Math.Max(_sortBuffer.Length * 2, required);
        Array.Resize(ref _sortBuffer, newSize);
    }

    public void Dispose()
    {
        _spriteBatch.Dispose();
        _pixel.Dispose();
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[RenderSystem] " + message);
    }
}
