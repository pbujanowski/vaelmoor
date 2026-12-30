using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.UI;

namespace Vaelmoor.Systems;

/// <summary>
/// Draws every <see cref="SpriteComponent"/> with its texture when the asset exists, or as a color-coded
/// greybox silhouette with a <see cref="TransformComponent.FacingDirection"/> pointer when it does not.
/// Everything is centered on <see cref="TransformComponent.Position"/>, so visual edges match collider edges.
/// A missing texture never crashes the game. The camera follows the player here.
/// </summary>
public sealed class RenderSystem : IDisposable
{
    /// <summary>Standard raw texture size in pixels (2x texel density over <see cref="WorldTileSize"/>, T7.1/T13.2).</summary>
    public const int TexturePixelSize = AssetResolution.CharacterCanvas;

    /// <summary>World-space tile size in world units; physics, colliders, lantern radii, and map coordinates stay 64u.</summary>
    public const float WorldTileSize = AssetResolution.CharacterWorldFrame;

    /// <summary>Boss raw texture size in pixels (T7.1).</summary>
    public const int BossTexturePixelSize = AssetResolution.BossCanvas;

    /// <summary>Detached weapon/shield raw texture size in pixels (T7.1).</summary>
    public const int WeaponTexturePixelSize = AssetResolution.GearCanvas;

    /// <summary>Source texels per world unit: shared with <see cref="Camera2D.DefaultZoom"/> so 1080p is 1:1 (T13.1).</summary>
    public const float TexelsPerWorldUnit = Camera2D.SourceTexelsPerWorldUnit;

    /// <summary>World-space size of one source texel at the standard 128px texture density (T10.4, T13.1).</summary>
    public const float TexelWorldSize = 1f / TexelsPerWorldUnit;

    /// <summary>World-space length of a detached weapon overlay: 64 px at the canonical 2 px/u tier (T13.2).</summary>
    public const float WeaponWorldSize = AssetResolution.GearWorldFrame;

    /// <summary>World-space size of a detached shield overlay: 64 px at the canonical 2 px/u tier (T13.2).</summary>
    public const float ShieldWorldSize = AssetResolution.GearWorldFrame;

    /// <summary>World-space size of a modular 64x64 armor overlay drawn over the torso (T15.1).</summary>
    public const float ArmorWorldSize = AssetResolution.IconWorldFrame;

    /// <summary>Radial glow diameter in world units around a lit off-hand lantern (T15.1).</summary>
    public const float LanternGlowWorldSize = 44f;

    /// <summary>Side length in world units of the bright amber lantern core drawn at the hand socket (T15.1).</summary>
    public const float LanternCoreWorldSize = 5f;

    /// <summary>Angular speed of the lit-lantern glow pulse in radians per second (T15.1).</summary>
    public const float LanternGlowPulseSpeed = 5f;

    /// <summary>Smallest scale factor of the pulsing lantern glow (T15.1).</summary>
    public const float LanternGlowMinScale = 0.85f;

    /// <summary>Largest scale factor of the pulsing lantern glow (T15.1).</summary>
    public const float LanternGlowMaxScale = 1.15f;

    /// <summary>Thickness of the greybox line that replaces a missing weapon or shield overlay (T7.1b).</summary>
    public const float GearGreyboxThickness = 3f;

    /// <summary>Fixed number of spark lines of the guard-clank burst pool (T7.1b).</summary>
    public const int MaxSparks = 24;

    /// <summary>Fixed size of the pre-allocated biome weather particle pool (T21.1).</summary>
    public const int MaxWeatherParticles = 128;

    /// <summary>Biome-driven weather particle style of the active zone (T21.1).</summary>
    public enum WeatherKind
    {
        None,
        Ash,
        Rain,
        Embers,
        Spores,
    }

    private static readonly Color _weatherAshColor = new Color(196, 190, 178) * 0.55f;
    private static readonly Color _weatherRainColor = new Color(150, 172, 205) * 0.62f;
    private static readonly Color _weatherEmberColor = new Color(255, 170, 80);
    private static readonly Color _weatherSporeColor = new Color(170, 230, 170) * 0.7f;

    /// <summary>Spark lines that one guard clank spawns.</summary>
    public const int SparksPerClank = 6;

    /// <summary>Lifetime of a guard-clank spark, in seconds.</summary>
    public const float SparkLifetime = 0.18f;

    /// <summary>Maximum length of a guard-clank spark, in world units.</summary>
    public const float SparkLength = 10f;

    /// <summary>Windup flash toggles per second.</summary>
    public const float WindupFlashRate = 8f;

    /// <summary>Radius in world units of the subtle ground reticle under the player (T10.5).</summary>
    public const float GroundReticleRadius = 36f;

    /// <summary>Alpha strength of the ground reticle (T10.5).</summary>
    public const float GroundReticleAlpha = 0.30f;

    /// <summary>Distance in world units from the entity center down to the sprite foot anchor (T10.5).</summary>
    public const float GroundReticleFeetOffset = 22f;

    /// <summary>Angular half-sweep of the ground reticle arc, in radians.</summary>
    public const float GroundReticleHalfSweep = MathF.PI / 3f;

    /// <summary>Number of line segments that approximate the ground reticle arc.</summary>
    public const int GroundReticleSegments = 12;

    /// <summary>Thickness of the ground reticle and facing-pointer helper lines in world units.</summary>
    public const float GroundReticleThickness = 2f;

    /// <summary>Initial size of the reusable Y-sort buffer; it only grows when the sprite count exceeds it.</summary>
    public const int InitialSortCapacity = 64;

    private static readonly Color _flashColor = new(228, 44, 44);
    private static readonly Color _groundReticleColor =
        new Color(0xCF, 0xC6, 0xB4) * GroundReticleAlpha;
    private static readonly Color _lanternLitTint = new(255, 210, 122);
    private static readonly Color _neutralGrey = new(140, 138, 148);
    private static readonly Color _wallCampColor = new(126, 82, 46);
    private static readonly Color _wallWoodsColor = new(34, 58, 40);
    private static readonly Color _wallSwampColor = new(94, 106, 68);
    private static readonly Color _worldPortalColor = new(64, 220, 230);
    private static readonly Color _darknessColor = new(0, 0, 0);
    private static readonly Color _lanternGlowColor = new(242, 161, 60);
    private static readonly Color _sparkColor = new(255, 210, 122);

    /// <summary>Side length in pixels of the generated radial light and glow textures (T6.5).</summary>
    public const int LightTextureSize = 128;

    /// <summary>Peak alpha of the warm additive glow inside the lantern light circle (T6.5).</summary>
    public const float LanternGlowStrength = 0.3f;

    // Cached once so Span.Sort never has to box a struct comparer or allocate a delegate per frame.
    private static readonly Comparison<RenderEntry> _sortComparison = CompareEntries;

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<SpriteComponent> _sprites;
    private readonly ComponentPool<ColliderComponent> _colliders;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<SpriteAnimationComponent> _animations;
    private readonly ComponentPool<StealthComponent> _stealths;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<VisualTransformComponent> _visuals;
    private readonly ComponentPool<EquipmentComponent> _equipment;
    private readonly ComponentPool<NPCComponent> _npcs;
    private readonly ComponentPool<EliteAffixComponent> _affixes;
    private readonly ComponentPool<CampfireComponent> _campfires;
    private readonly ComponentPool<WorldPropComponent> _worldProps;
    private readonly ComponentPool<WorldDropComponent> _worldDrops;
    private readonly ComponentPool<ZonePortalComponent> _portals;
    private readonly ComponentPool<AIComponent> _ais;
    private readonly LocalizationService? _localization;
    private readonly InputService? _input;
    private readonly EventBus? _events;

    private int _closestInteractable;
    private string _closestInteractionPrompt = string.Empty;
    private InputDeviceType _promptDevice = InputDeviceType.Keyboard;
    private readonly string[] _promptStrings = new string[8];
    private readonly Dictionary<int, string> _npcNameCache = new();
    private bool _suppressPrompts;

    private readonly Camera2D _camera;
    private readonly SpriteBatch _spriteBatch;
    private readonly Texture2D _pixel;
    private readonly Texture2D _lightTexture;
    private readonly Texture2D _glowTexture;
    private readonly Func<string, Texture2D?>? _textureLookup;
    private readonly Action<string> _warningSink;

    // Pre-cached per-direction hand anchor offsets (T10.5), indexed by FacingCardinal.
    private static readonly Vector2[] _mainHandAnchors =
    {
        new(15f, 2f),
        new(-15f, 2f),
        new(17f, 1f),
        new(-17f, 1f),
    };

    private static readonly Vector2[] _offHandAnchors =
    {
        new(-15f, 2f),
        new(15f, 2f),
        new(11f, 3f),
        new(-11f, 3f),
    };

    // Pre-allocated, reused every frame so Draw() never allocates in steady state.
    private RenderEntry[] _sortBuffer = new RenderEntry[InitialSortCapacity];

    // Fixed spark pool of the guard-clank burst (T7.1b); filled round-robin and never grown.
    private readonly Spark[] _sparks = new Spark[MaxSparks];

    // Fixed biome weather pool (T21.1); pre-allocated once and never grown.
    private readonly WeatherParticle[] _weatherParticles = new WeatherParticle[MaxWeatherParticles];
    private WeatherKind _weatherKind = WeatherKind.None;

    private int _nextSpark;
    private bool _missingTextureWarned;
    private float _flashTime;
    private bool _reduceFlashes;
    private bool _highContrastTelegraphs;

    /// <summary>
    /// Ground tiles of the active zone. Drawn before the Y-sorted entities and culled to the camera viewport, so a
    /// zone needs no floor entity and the draw cost follows the visible tiles (T6.1). <see langword="null"/> draws
    /// no floor.
    /// </summary>
    public ZoneFloorLayer? FloorLayer
    {
        get => _floorLayer;
        set
        {
            _floorLayer = value;
            int required = value?.Decor.Length ?? 0;

            if (_decorBuffer.Length < required)
            {
                _decorBuffer = new FloorDecorSprite[required];
            }
        }
    }

    private ZoneFloorLayer? _floorLayer;
    private FloorDecorSprite[] _decorBuffer = Array.Empty<FloorDecorSprite>();

    /// <summary>
    /// Creates the renderer. Pass <paramref name="events"/> to draw the guard-clank spark burst; without it the
    /// renderer is a pure sprite pass.
    /// </summary>
    public RenderSystem(
        EntityManager entities,
        GraphicsDevice graphicsDevice,
        Camera2D camera,
        Func<string, Texture2D?>? textureLookup = null,
        Action<string>? warningSink = null,
        EventBus? events = null,
        LocalizationService? localization = null,
        InputService? input = null)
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
        _stealths = entities.GetPool<StealthComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _visuals = entities.GetPool<VisualTransformComponent>();
        _equipment = entities.GetPool<EquipmentComponent>();
        _npcs = entities.GetPool<NPCComponent>();
        _affixes = entities.GetPool<EliteAffixComponent>();
        _campfires = entities.GetPool<CampfireComponent>();
        _worldProps = entities.GetPool<WorldPropComponent>();
        _worldDrops = entities.GetPool<WorldDropComponent>();
        _portals = entities.GetPool<ZonePortalComponent>();
        _ais = entities.GetPool<AIComponent>();
        _localization = localization;
        _input = input;
        _events = events;
        _camera = camera;
        _textureLookup = textureLookup;
        _warningSink = warningSink ?? DefaultWarningSink;

        _spriteBatch = new SpriteBatch(graphicsDevice);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });
        _lightTexture = CreateRadialTexture(graphicsDevice, _darknessColor);
        _glowTexture = CreateRadialTexture(graphicsDevice, _lanternGlowColor);

        if (_events is not null)
        {
            _events.Subscribe<GuardClankEvent>(OnGuardClank);
            _events.Subscribe<InputDeviceChangedEvent>(OnInputDeviceChanged);
            _events.Subscribe<LocalizationChangedEvent>(OnLocalizationChanged);
        }

        _closestInteractable = EntityManager.InvalidEntity;
        _closestInteractionPrompt = string.Empty;
        _promptDevice = _input?.ActiveDevice ?? InputDeviceType.Keyboard;
        RebuildPromptCache();
        RebuildNpcNameCache();
    }

    /// <summary>
    /// Screen-space darkness of a zone: <c>0</c> in a safe hub or when the data has no darkness, otherwise the
    /// zone's <see cref="ZoneComponent.AmbientDarkness"/> (T6.5).
    /// </summary>
    public static float GetDarknessLevel(in ZoneComponent zone)
    {
        if (zone.Kind == ZoneKind.Safe)
        {
            return 0f;
        }

        return Math.Clamp(zone.AmbientDarkness, 0f, 1f);
    }

    /// <summary>Smallest darkness brightness calibration offset (T8.6).</summary>
    public const float MinDarknessBrightnessOffset = -0.15f;

    /// <summary>Largest darkness brightness calibration offset (T8.6).</summary>
    public const float MaxDarknessBrightnessOffset = 0.15f;

    private float _darknessBrightnessOffset;

    /// <summary>
    /// Monitor calibration of the ambient darkness overlay, clamped to <c>-0.15..+0.15</c> (T8.6). A positive
    /// offset brightens the overlay (lowers its alpha); a negative offset deepens it.
    /// </summary>
    public float DarknessBrightnessOffset
    {
        get => _darknessBrightnessOffset;
        set => _darknessBrightnessOffset = float.IsFinite(value)
            ? Math.Clamp(value, MinDarknessBrightnessOffset, MaxDarknessBrightnessOffset)
            : 0f;
    }

    /// <summary>Dims hit/telegraph flashes, weather flicker and glow pulses when enabled (T24.3).</summary>
    public bool ReduceFlashes
    {
        get => _reduceFlashes;
        set => _reduceFlashes = value;
    }

    /// <summary>Adds a bright outline and brightness boost to enemy wind-up telegraphs independent of hue (T24.3).</summary>
    public bool HighContrastTelegraphs
    {
        get => _highContrastTelegraphs;
        set => _highContrastTelegraphs = value;
    }

    /// <summary>Alpha scale applied to hit/visual flashes while <see cref="ReduceFlashes"/> is enabled (T24.3).</summary>
    public const float ReducedFlashAlphaScale = 0.4f;

    /// <summary>Applies the brightness calibration to a darkness level; the result stays in <c>0..1</c>.</summary>
    public static float ApplyDarknessBrightnessOffset(float darkness, float offset)
    {
        float clamped = Math.Clamp(darkness, 0f, 1f);
        float calibrated = float.IsFinite(offset) ? offset : 0f;
        return Math.Clamp(clamped - calibrated, 0f, 1f);
    }

    /// <summary>Screen-space overlay tint for a darkness level in the <c>0..1</c> range: black with the level as alpha (T6.5).</summary>
    public static Color GetDarknessTint(float darkness)
    {
        return GetDarknessTint(darkness, 0f);
    }

    /// <summary>Screen-space overlay tint with the darkness brightness calibration applied (T8.6).</summary>
    public static Color GetDarknessTint(float darkness, float brightnessOffset)
    {
        float adjusted = ApplyDarknessBrightnessOffset(darkness, brightnessOffset);
        byte alpha = (byte)MathF.Round(adjusted * 255f);
        return new Color(_darknessColor.R, _darknessColor.G, _darknessColor.B, alpha);
    }

    /// <summary>Radius in world pixels of the clear light circle: the lit lantern radius or the unlit halo (T6.5).</summary>
    public static float GetLightRadius(in ZoneComponent zone, bool isLanternLit)
    {
        return MathF.Max(isLanternLit ? zone.LanternLightRadius : zone.UnlitLightRadius, 0f);
    }

    /// <summary>
    /// World position projected to screen pixels through the camera's snapped translation (T6.5, T13.1),
    /// matching <see cref="Camera2D.GetViewMatrix"/> exactly so overlays cannot drift by sub-pixels.
    /// </summary>
    public static Vector2 WorldToScreen(Vector2 worldPosition, Camera2D camera)
    {
        float zoom = MathF.Max(camera.Zoom, 0.01f);
        Vector2 offset = worldPosition - camera.GetSnappedPosition();
        return (offset * zoom) + new Vector2(camera.ViewportWidth * 0.5f, camera.ViewportHeight * 0.5f);
    }

    /// <summary>
    /// Builds a radial 128x128 texture once at startup: dark texture with alpha rising from clear center to full
    /// edge, or warm glow with alpha fading smoothly from center to zero edge. Built outside Draw, so drawing allocates nothing.
    /// </summary>
    private static Texture2D CreateRadialTexture(GraphicsDevice graphicsDevice, Color color)
    {
        Texture2D texture = new(graphicsDevice, LightTextureSize, LightTextureSize);
        Color[] pixels = new Color[LightTextureSize * LightTextureSize];
        float center = (LightTextureSize - 1) * 0.5f;
        bool isGlow = color.R > 0 || color.G > 0 || color.B > 0;

        for (int y = 0; y < LightTextureSize; y++)
        {
            for (int x = 0; x < LightTextureSize; x++)
            {
                float dx = (x - center) / center;
                float dy = (y - center) / center;
                float distance = MathF.Sqrt((dx * dx) + (dy * dy));
                float t = Math.Clamp(distance, 0f, 1f);
                float alpha = isGlow
                    ? MathF.Pow(1f - t, 2.2f)
                    : (t * t) * (3f - (2f * t));
                pixels[(y * LightTextureSize) + x] = new Color(color.R, color.G, color.B, (byte)MathF.Round(alpha * 255f));
            }
        }

        texture.SetData(pixels);
        return texture;
    }

    /// <summary>
    /// Snaps an entity's final draw position (physics position plus visual offset) to the screen-pixel grid of
    /// the active zoom. Only the draw argument changes; the transform keeps its continuous floating-point value.
    /// </summary>
    public static Vector2 GetSnappedDrawPosition(Vector2 position, Vector2 visualOffset, float zoom)
    {
        return Camera2D.SnapToPixelGrid(position + visualOffset, zoom);
    }

    /// <summary>
    /// Snaps a world position to source-texel increments (<see cref="TexelWorldSize"/> = 0.5 u at 2 texels/unit).
    /// At <see cref="Camera2D.DefaultZoom"/> this equals the screen-pixel grid; used for floor tiles, whose
    /// integer 64u grid always lands on an exact texel and virtual-pixel boundary (T13.1).
    /// </summary>
    public static Vector2 SnapToTexelGrid(Vector2 position)
    {
        return new Vector2(
            MathF.Round(position.X / TexelWorldSize) * TexelWorldSize,
            MathF.Round(position.Y / TexelWorldSize) * TexelWorldSize);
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
    /// Resolves the texture-space frame dimensions for a loaded sprite texture, decoupling raw pixel density
    /// (<see cref="TexturePixelSize"/> = 128 px, <see cref="BossTexturePixelSize"/> = 256 px) from world-space
    /// <see cref="SpriteComponent.FrameSize"/> (<see cref="WorldTileSize"/> = 64 u).
    /// Single-frame square textures return their full dimensions; horizontal sprite-sheet strips return square
    /// <c>textureHeight x textureHeight</c> cells.
    /// </summary>
    public static Point GetTextureFrameSize(int textureWidth, int textureHeight)
    {
        if (textureWidth <= 0 || textureHeight <= 0)
        {
            return new Point(TexturePixelSize, TexturePixelSize);
        }

        if (textureWidth >= textureHeight && textureWidth % textureHeight == 0)
        {
            return new Point(textureHeight, textureHeight);
        }

        return new Point(textureWidth, textureHeight);
    }

    /// <summary>
    /// World-space destination size for a sprite with the given texture. A standard 128 px texture whose
    /// component frame was authored at the default frame size (64, or a stale 128) draws at
    /// <see cref="WorldTileSize"/> (64 u), so characters and tiles keep exactly the pre-T7.1 footprint
    /// (2x texel density, zero rebalancing). Boss (256 px) textures keep their authored component frame
    /// size so T8.3 can size the boss footprint in data. Small authored frames (loot 16 u, bolts 12 u)
    /// and sprite sheets keep their component size, as does the greybox fallback for a missing texture.
    /// </summary>
    public static Point GetWorldFrameSize(string? textureKey, int textureWidth, int textureHeight, Point componentFrameSize)
    {
        if (textureWidth <= 0 || textureHeight <= 0)
        {
            return componentFrameSize.X > 0 && componentFrameSize.Y > 0
                ? componentFrameSize
                : SpriteComponent.DefaultFrameSize;
        }

        Point textureFrame = GetTextureFrameSize(textureWidth, textureHeight);
        int worldTile = (int)WorldTileSize;

        // Single-frame standard textures map to one world tile only when the component frame was authored
        // at the default world size (or stale texture size); crafted small frames keep their size.
        bool isStandardFrame = componentFrameSize.X == (int)WorldTileSize && componentFrameSize.Y == (int)WorldTileSize
            || componentFrameSize.X == textureFrame.X && componentFrameSize.Y == textureFrame.Y;

        if (isStandardFrame
            && textureWidth == textureFrame.X && textureHeight == textureFrame.Y
            && (textureFrame.X == TexturePixelSize || textureFrame.X == WeaponTexturePixelSize))
        {
            return new Point(worldTile, worldTile);
        }

        return componentFrameSize.X > 0 && componentFrameSize.Y > 0
            ? componentFrameSize
            : SpriteComponent.DefaultFrameSize;
    }

    /// <summary>
    /// Source rectangle of one frame in a horizontal sprite sheet strip. When the texture is smaller than the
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

    /// <summary>Tint of the subtle ground reticle under the player (<c>#CFC6B4</c> at <c>0.30</c> alpha, T10.5).</summary>
    public static Color GetGroundReticleColor()
    {
        return _groundReticleColor;
    }

    /// <summary>True when equipped gear must render behind the character body (facing up, T10.5).</summary>
    public static bool ShouldDrawGearBehindBody(FacingCardinal cardinal)
    {
        return DirectionalSpriteRules.IsBehindBody(cardinal);
    }

    /// <summary>Cardinal profile sprite is mirrored horizontally only when the actor faces left (T10.5).</summary>
    public static SpriteEffects GetCardinalSpriteEffects(FacingCardinal cardinal, bool flipX)
    {
        bool flip = DirectionalSpriteRules.IsMirrored(cardinal) ^ flipX;
        return flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
    }

    /// <summary>Equipped gear overlays mirror together with the left-facing character profile (T10.5).</summary>
    public static SpriteEffects GetGearSpriteEffects(FacingCardinal cardinal)
    {
        return DirectionalSpriteRules.IsMirrored(cardinal)
            ? SpriteEffects.FlipHorizontally
            : SpriteEffects.None;
    }

    /// <summary>Tints a lit lantern overlay bright amber; other gear and the unlit lantern keep the base tint.</summary>
    public static Color GetGearTint(string? textureKey, bool isLanternLit, Color baseTint)
    {
        if (!isLanternLit || !string.Equals(textureKey, "wpn_lantern", StringComparison.OrdinalIgnoreCase))
        {
            return baseTint;
        }

        return MultiplyTint(baseTint, _lanternLitTint);
    }

    /// <summary>Pre-cached main-hand anchor offset relative to the entity center for a cardinal facing (T10.5).</summary>
    public static Vector2 GetMainHandAnchor(FacingCardinal cardinal)
    {
        int index = (int)cardinal;
        return (uint)index < (uint)_mainHandAnchors.Length ? _mainHandAnchors[index] : _mainHandAnchors[0];
    }

    /// <summary>Pre-cached off-hand anchor offset relative to the entity center for a cardinal facing (T10.5).</summary>
    public static Vector2 GetOffHandAnchor(FacingCardinal cardinal)
    {
        int index = (int)cardinal;
        return (uint)index < (uint)_offHandAnchors.Length ? _offHandAnchors[index] : _offHandAnchors[0];
    }

    /// <summary>Warm amber core color (<c>#FFD27A</c>) of a lit lantern and its glow pulse (T15.1).</summary>
    public static Color GetLanternCoreColor()
    {
        return _lanternLitTint;
    }

    /// <summary>Pulsing <c>0..1</c> strength of the lit-lantern glow, deterministic from elapsed render time (T15.1).</summary>
    public static float GetLanternGlowPulse(float time)
    {
        return 0.5f + (0.5f * MathF.Sin(time * LanternGlowPulseSpeed));
    }

    /// <summary>Cardinal offset of a modular armor overlay from the entity center; boots sit lower on the legs (T15.1).</summary>
    public static Vector2 GetArmorOverlayOffset(string? armorTextureKey, FacingCardinal cardinal)
    {
        if (!string.Equals(armorTextureKey, "armor_bogwalker_boots", StringComparison.OrdinalIgnoreCase))
        {
            return Vector2.Zero;
        }

        return cardinal == FacingCardinal.Up ? new Vector2(0f, 11f) : new Vector2(0f, 13f);
    }

    /// <summary>Returns the lit-lantern core/glow color when the lantern is lit, otherwise transparent (T15.1).</summary>
    public static Color GetLanternGlowColor(bool isLanternLit)
    {
        return isLanternLit ? _lanternLitTint : Color.Transparent;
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

    /// <summary>
    /// Tint applied to the sprite texture with the reduced-flash comfort option (T24.3). The windup flash is blended
    /// halfway toward neutral white, so the telegraph remains readable without a harsh full-strength pulse.
    /// </summary>
    public static Color GetDisplayTint(in SpriteComponent sprite, bool isWindup, float time, bool reduceFlashes)
    {
        Color flash = GetFlashColor(isWindup, time);

        if (reduceFlashes)
        {
            flash = Color.Lerp(flash, Color.White, 0.5f);
        }

        return MultiplyTint(sprite.Tint, flash);
    }

    /// <summary>
    /// Brightness/outline cue for high-contrast telegraphs (T24.3): lifts every channel toward white so the wind-up
    /// reads independently of the enemy's hue.
    /// </summary>
    public static Color ApplyHighContrastTelegraph(Color tint)
    {
        const float lift = 0.35f;
        return new Color(
            (byte)MathF.Round(tint.R + ((255 - tint.R) * lift)),
            (byte)MathF.Round(tint.G + ((255 - tint.G) * lift)),
            (byte)MathF.Round(tint.B + ((255 - tint.B) * lift)),
            tint.A);
    }

    /// <summary>
    /// Blends a sprite tint toward the telegraph glint color by <paramref name="flashAlpha"/> (T7.2). A zero or
    /// negative alpha keeps the tint unchanged, so an idle sprite renders exactly like before.
    /// </summary>
    public static Color ApplyFlashTint(Color tint, Color flashTint, float flashAlpha)
    {
        if (flashAlpha <= 0f)
        {
            return tint;
        }

        float alpha = Math.Clamp(flashAlpha, 0f, 1f);
        return new Color(
            (byte)MathF.Round(tint.R + ((flashTint.R - tint.R) * alpha)),
            (byte)MathF.Round(tint.G + ((flashTint.G - tint.G) * alpha)),
            (byte)MathF.Round(tint.B + ((flashTint.B - tint.B) * alpha)),
            tint.A);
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
    /// <summary>Sprite key of the final boss The Void Shepherd (T19.2).</summary>
    public const string VoidShepherdTextureKey = "boss_void_shepherd";

    /// <summary>Distance in pixels within which a lit lantern exposes the true Void Shepherd's amber core (T19.2).</summary>
    public const float VoidShepherdCoreGlowRadius = 140f;

    /// <summary>Amber core glow color of the true Void Shepherd (#FFD27A, T19.2).</summary>
    public static readonly Color VoidShepherdCoreGlowColor = new(0xFF, 0xD2, 0x7A);

    /// <summary>Purely dark grey color of every Void Shepherd mirror clone (T19.2).</summary>
    public static readonly Color VoidShepherdCloneColor = new(0x48, 0x48, 0x48);

    /// <summary>
    /// True only for the real Void Shepherd when a lit lantern is within <see cref="VoidShepherdCoreGlowRadius"/>;
    /// mirror clones never show the amber core (T19.2).
    /// </summary>
    public static bool ShouldRenderVoidShepherdCoreGlow(
        bool isShadowClone,
        Vector2 bossPosition,
        Vector2 playerPosition,
        bool isLanternLit)
    {
        if (isShadowClone || !isLanternLit)
        {
            return false;
        }

        return Vector2.DistanceSquared(bossPosition, playerPosition)
            <= VoidShepherdCoreGlowRadius * VoidShepherdCoreGlowRadius;
    }

    /// <summary>Maximum distance in pixels at which an entity counts as interactable for the world-space prompt.</summary>
    public const float InteractionRange = 72f;

    /// <summary>Maximum distance in pixels at which an NPC nameplate is shown.</summary>
    public const float NameplateRange = 160f;

    /// <summary>Vertical offset above the target at which the interaction badge is drawn.</summary>
    public const float PromptYOffset = 72f;

    /// <summary>Vertical offset above an NPC at which its nameplate is drawn.</summary>
    public const float NameplateYOffset = 46f;

    public int ClosestInteractableEntity => _closestInteractable;
    public int ClosestInteractable => _closestInteractable;
    public string ClosestPrompt => _closestInteractionPrompt;
    public string InteractionPromptText => _closestInteractionPrompt;

    public string ClosestInteractionPrompt => _closestInteractionPrompt;

    public bool PromptsSuppressed
    {
        get => _suppressPrompts;
        set => _suppressPrompts = value;
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);
        _flashTime += step;
        AdvanceSparks(step);
        UpdateWeather(step);
        GameplaySystemPipeline.HitstopTimer.Update(step);
        _camera.UpdateImpulse(step);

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

        bool lanternLit = false;
        Vector2 lanternPlayerPosition = Vector2.Zero;
        ReadOnlySpan<int> lanternPlayers = _players.Entities;

        for (int i = 0; i < lanternPlayers.Length; i++)
        {
            int candidate = lanternPlayers[i];

            if (_transforms.Contains(candidate)
                && _stealths.TryGet(candidate, out StealthComponent lanternStealth)
                && lanternStealth.IsLanternLit)
            {
                lanternLit = true;
                lanternPlayerPosition = _transforms.Get(candidate).Position;
                break;
            }
        }

        for (int i = 0; i < sorted.Length; i++)
        {
            int entity = sorted[i].EntityId;
            ref readonly SpriteComponent sprite = ref _sprites.Get(entity);
            TransformComponent transform = _transforms.Get(entity);
            bool hasAction = _actions.TryGet(entity, out ActionStateComponent action);
            bool isWindup = hasAction && action.CurrentPhase == ActionPhase.Windup;
            bool hasVisual = _visuals.TryGet(entity, out VisualTransformComponent visual);
            Color tint = GetDisplayTint(sprite, isWindup, _flashTime, _reduceFlashes);

            if (isWindup && _highContrastTelegraphs)
            {
                tint = ApplyHighContrastTelegraph(tint);
            }

            bool isShadowClone = _ais.TryGet(entity, out AIComponent aiState) && aiState.IsShadowClone;

            if (hasVisual)
            {
                float visualFlashAlpha = visual.FlashAlpha;
                if (_reduceFlashes)
                {
                    visualFlashAlpha *= ReducedFlashAlphaScale;
                }

                tint = ApplyFlashTint(tint, visual.FlashTint, visualFlashAlpha);

                if (visual.HitFlashTimer > 0f)
                {
                    float hitFlashAlpha = Math.Clamp(visual.HitFlashTimer / 0.08f, 0f, 1f);
                    if (_reduceFlashes)
                    {
                        hitFlashAlpha *= ReducedFlashAlphaScale;
                    }

                    tint = ApplyFlashTint(tint, new Color(0xF2, 0xEC, 0xE1), hitFlashAlpha);
                }
            }

            Vector2 visualPosition = hasVisual
                ? GetSnappedDrawPosition(transform.Position, visual.VisualOffset, _camera.Zoom)
                : Camera2D.SnapToPixelGrid(transform.Position, _camera.Zoom);
            Vector2 visualScale = hasVisual ? visual.Scale : Vector2.One;
            float rotation = hasVisual ? visual.RotationRadians : 0f;
            FacingCardinal cardinal = hasVisual ? visual.FacingCardinal : FacingCardinal.Down;
            string textureKey = hasVisual
                ? DirectionalSpriteRules.GetTextureKey(sprite.TextureKey, cardinal)
                : sprite.TextureKey;
            Texture2D? texture = ResolveTexture(textureKey);
            Point worldFrame = texture is not null
                ? GetWorldFrameSize(textureKey, texture.Width, texture.Height, sprite.FrameSize)
                : (sprite.FrameSize.X > 0 && sprite.FrameSize.Y > 0 ? sprite.FrameSize : SpriteComponent.DefaultFrameSize);
            Rectangle destination = GetDestinationRectangle(visualPosition, worldFrame);
            bool drawGearBehind = hasVisual && ShouldDrawGearBehindBody(cardinal);

            if (isWindup && _highContrastTelegraphs)
            {
                DrawHighContrastOutline(destination);
            }

            if (drawGearBehind)
            {
                DrawDetachedGear(entity, ref visual, hasVisual, transform.Position, tint);
            }

            if (isShadowClone)
            {
                _spriteBatch.Draw(_pixel, destination, VoidShepherdCloneColor);
            }
            else if (texture is not null)
            {
                int frameIndex = _animations.TryGet(entity, out SpriteAnimationComponent animation) ? animation.FrameIndex : 0;
                Point textureFrameSize = GetTextureFrameSize(texture.Width, texture.Height);
                Rectangle source = GetSourceRectangle(texture.Width, texture.Height, textureFrameSize, frameIndex);
                SpriteEffects effects = GetCardinalSpriteEffects(cardinal, sprite.FlipX);
                Vector2 origin = new(source.Width * 0.5f, source.Height * 0.5f);
                Vector2 drawScale = new(
                    worldFrame.X / (float)Math.Max(source.Width, 1),
                    worldFrame.Y / (float)Math.Max(source.Height, 1));
                _spriteBatch.Draw(texture, visualPosition, source, tint, rotation, origin, drawScale * visualScale, effects, 0f);
            }
            else
            {
                _spriteBatch.Draw(
                    _pixel,
                    visualPosition,
                    null,
                    MultiplyTint(GetGreyboxColor(textureKey), tint),
                    rotation,
                    new Vector2(0.5f),
                    new Vector2(worldFrame.X, worldFrame.Y) * visualScale,
                    SpriteEffects.None,
                    0f);
            }

            if (!isShadowClone
                && string.Equals(textureKey, VoidShepherdTextureKey, StringComparison.OrdinalIgnoreCase)
                && ShouldRenderVoidShepherdCoreGlow(false, transform.Position, lanternPlayerPosition, lanternLit))
            {
                Rectangle coreBounds = new(
                    (int)MathF.Round(visualPosition.X) - 6,
                    (int)MathF.Round(visualPosition.Y) - 20,
                    12,
                    14);
                _spriteBatch.Draw(_pixel, coreBounds, VoidShepherdCoreGlowColor);
            }

            if (hasVisual)
            {
                DrawArmorOverlay(entity, ref visual, cardinal, sprite.FlipX, transform.Position, tint);
            }

            if (!drawGearBehind)
            {
                DrawDetachedGear(entity, ref visual, hasVisual, transform.Position, tint);
            }

            if (hasAction && hasVisual && action.CurrentState == ActionState.Attacking && action.CurrentPhase == ActionPhase.Active)
            {
                DrawSlashArc(visualPosition, transform.FacingDirection, KinematicsRules.GetGlintColor(visual.WeaponTextureKey));
            }
        }

        DrawSparks();
        DrawWeather();

        UpdateInteractionPrompts();

        _spriteBatch.End();

        DrawInteractionOverlaysScreenSpace();

        DrawDarknessOverlay();
        DrawLitLanternOverlay();
    }

    /// <summary>
    /// Screen-space darkness overlay (T6.5). Drawn after the world entities and before the floating text and HUD,
    /// so those stay fully readable. Four dark rectangles cover the viewport outside the light circle's bounding
    /// square and one radial texture covers the square itself, so no pixel is darkened twice. Uses only pre-built
    /// textures, so a frame allocates nothing.
    /// </summary>
    private void DrawDarknessOverlay()
    {
        if (!TryGetLivingPlayer(out int player, out Vector2 playerPosition))
        {
            return;
        }

        if (!_zones.TryGet(player, out ZoneComponent zone))
        {
            return;
        }

        float darkness = GetDarknessLevel(in zone);

        if (darkness <= 0f)
        {
            return;
        }

        darkness = ApplyDarknessBrightnessOffset(darkness, _darknessBrightnessOffset);

        if (darkness <= 0f)
        {
            return;
        }

        bool isLanternLit = _stealths.TryGet(player, out StealthComponent stealth) && stealth.IsLanternLit;
        float radius = GetLightRadius(in zone, isLanternLit);

        // NightEyes widens the unlit halo from 90px to 135px in dark zones (T7.6).
        if (!isLanternLit && _skills.TryGet(player, out SkillComponent skills) && skills.GetRank("NightEyes") > 0)
        {
            radius *= StealthSystem.NightEyesUnlitRadiusMultiplier;
        }

        if (radius <= 0f)
        {
            return;
        }

        Vector2 screenPosition = WorldToScreen(playerPosition, _camera);
        float screenRadius = radius * MathF.Max(_camera.Zoom, 0.01f);
        int width = _camera.ViewportWidth;
        int height = _camera.ViewportHeight;
        int centerX = (int)MathF.Round(screenPosition.X);
        int centerY = (int)MathF.Round(screenPosition.Y);
        int r = (int)MathF.Ceiling(screenRadius);
        int left = centerX - r;
        int right = centerX + r;
        int top = centerY - r;
        int bottom = centerY + r;
        Color darkTint = GetDarknessTint(darkness, 0f);

        _spriteBatch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);

        int clampedTop = Math.Clamp(top, 0, height);
        int clampedBottom = Math.Clamp(bottom, 0, height);
        int clampedLeft = Math.Clamp(left, 0, width);
        int clampedRight = Math.Clamp(right, 0, width);

        if (clampedTop > 0)
        {
            _spriteBatch.Draw(_pixel, new Rectangle(0, 0, width, clampedTop), darkTint);
        }

        if (clampedBottom < height)
        {
            _spriteBatch.Draw(_pixel, new Rectangle(0, clampedBottom, width, height - clampedBottom), darkTint);
        }

        int bandHeight = clampedBottom - clampedTop;

        if (bandHeight > 0)
        {
            if (clampedLeft > 0)
            {
                _spriteBatch.Draw(_pixel, new Rectangle(0, clampedTop, clampedLeft, bandHeight), darkTint);
            }

            if (clampedRight < width)
            {
                _spriteBatch.Draw(_pixel, new Rectangle(clampedRight, clampedTop, width - clampedRight, bandHeight), darkTint);
            }
        }

        if (r > 0)
        {
            Rectangle circleBounds = new(left, top, r * 2, r * 2);
            _spriteBatch.Draw(_lightTexture, circleBounds, darkTint);
        }

        _spriteBatch.End();
    }

    /// <summary>Position of the first living player, if one has a transform.</summary>
    private bool TryGetLivingPlayer(out int player, out Vector2 position)
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int candidate = players[i];

            if (!_transforms.Contains(candidate))
            {
                continue;
            }

            if (_statsContainsDead(candidate))
            {
                continue;
            }

            player = candidate;
            position = _transforms.Get(candidate).Position;
            return true;
        }

        player = EntityManager.InvalidEntity;
        position = default;
        return false;
    }

    private bool _statsContainsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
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
        Vector2 cameraPosition = _camera.GetSnappedPosition();
        int tileSize = layout.TileSize;
        int minX = Math.Clamp((int)MathF.Floor((cameraPosition.X - halfWidth) / tileSize), 0, layout.Width - 1);
        int maxX = Math.Clamp((int)MathF.Ceiling((cameraPosition.X + halfWidth) / tileSize), 0, layout.Width - 1);
        int minY = Math.Clamp((int)MathF.Floor((cameraPosition.Y - halfHeight) / tileSize), 0, layout.Height - 1);
        int maxY = Math.Clamp((int)MathF.Ceiling((cameraPosition.Y + halfHeight) / tileSize), 0, layout.Height - 1);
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

                Vector2 tileOrigin = SnapToTexelGrid(new Vector2(x * tileSize, y * tileSize));
                Rectangle destination = new((int)MathF.Round(tileOrigin.X), (int)MathF.Round(tileOrigin.Y), tileSize, tileSize);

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

        FloorDecorSprite[] decor = floor.Decor;

        if (decor.Length == 0)
        {
            return;
        }

        int visibleDecor = CollectVisibleDecor(decor, cameraPosition, halfWidth, halfHeight, tileSize, _decorBuffer);
        float halfTile = tileSize * 0.5f;

        for (int i = 0; i < visibleDecor; i++)
        {
            FloorDecorSprite scatter = _decorBuffer[i];
            Texture2D? scatterTexture = ResolveTexture(scatter.TextureKey);
            Color scatterGreybox = GetGreyboxColor(scatter.TextureKey);
            Vector2 topLeft = SnapToTexelGrid(scatter.Position - new Vector2(halfTile, halfTile));
            Rectangle destination = new((int)MathF.Round(topLeft.X), (int)MathF.Round(topLeft.Y), tileSize, tileSize);

            if (scatterTexture is not null)
            {
                _spriteBatch.Draw(scatterTexture, destination, Color.White);
            }
            else
            {
                _spriteBatch.Draw(_pixel, destination, scatterGreybox);
            }
        }
    }

    /// <summary>
    /// Copies the ground scatter sprites inside the camera view into <paramref name="destination"/> and returns
    /// the count. Used by the floor pass so drawing scatter allocates nothing per frame (T15.5).
    /// </summary>
    public static int CollectVisibleDecor(
        IReadOnlyList<FloorDecorSprite> decor,
        Vector2 cameraPosition,
        float halfWidth,
        float halfHeight,
        int tileSize,
        Span<FloorDecorSprite> destination)
    {
        ArgumentNullException.ThrowIfNull(decor);

        float halfTile = tileSize * 0.5f;
        float minX = cameraPosition.X - halfWidth - halfTile;
        float maxX = cameraPosition.X + halfWidth + halfTile;
        float minY = cameraPosition.Y - halfHeight - halfTile;
        float maxY = cameraPosition.Y + halfHeight + halfTile;
        int count = 0;

        for (int i = 0; i < decor.Count && count < destination.Length; i++)
        {
            FloorDecorSprite sprite = decor[i];

            if (sprite.Position.X < minX
                || sprite.Position.X > maxX
                || sprite.Position.Y < minY
                || sprite.Position.Y > maxY)
            {
                continue;
            }

            destination[count] = sprite;
            count++;
        }

        return count;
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

    private void DrawHighContrastOutline(Rectangle bounds)
    {
        const int thickness = 2;
        Color outline = new(255, 255, 255, 235);
        _spriteBatch.Draw(_pixel, new Rectangle(bounds.Left - thickness, bounds.Top - thickness, bounds.Width + (thickness * 2), thickness), outline);
        _spriteBatch.Draw(_pixel, new Rectangle(bounds.Left - thickness, bounds.Bottom, bounds.Width + (thickness * 2), thickness), outline);
        _spriteBatch.Draw(_pixel, new Rectangle(bounds.Left - thickness, bounds.Top, thickness, bounds.Height), outline);
        _spriteBatch.Draw(_pixel, new Rectangle(bounds.Right, bounds.Top, thickness, bounds.Height), outline);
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

    /// <summary>
    /// Draws the detached weapon and shield overlays of an entity at its pre-cached per-direction hand anchors
    /// (T7.1b, T10.5). A lit lantern is tinted bright amber. A missing overlay falls back to a greybox line, so the
    /// pose stays readable without an asset.
    /// </summary>
    private void DrawDetachedGear(int entity, ref VisualTransformComponent visual, bool hasVisual, Vector2 basePosition, Color tint)
    {
        if (!hasVisual)
        {
            return;
        }

        string weaponKey = visual.WeaponTextureKey;
        string shieldKey = visual.ShieldTextureKey;

        if (_equipment.TryGet(entity, out EquipmentComponent equipment))
        {
            weaponKey = EquipmentVisualRules.ResolveMainHandTextureKey(equipment.MainHandItemId);
            shieldKey = EquipmentVisualRules.ResolveOffHandTextureKey(equipment.OffHandItemId);
        }

        bool isLanternLit = _stealths.TryGet(entity, out StealthComponent stealth) && stealth.IsLanternLit;
        FacingCardinal cardinal = visual.FacingCardinal;
        Vector2 anchor = GetSnappedDrawPosition(basePosition, visual.VisualOffset, _camera.Zoom);

        if (shieldKey.Length > 0)
        {
            DrawGearOverlay(
                shieldKey,
                anchor + GetOffHandAnchor(cardinal),
                visual.ShieldAngle,
                ShieldWorldSize,
                GetGearTint(shieldKey, isLanternLit, tint),
                cardinal);
        }

        if (weaponKey.Length > 0)
        {
            DrawGearOverlay(
                weaponKey,
                anchor + GetMainHandAnchor(cardinal),
                visual.WeaponAngle,
                WeaponWorldSize,
                GetGearTint(weaponKey, isLanternLit, tint),
                cardinal);
        }
    }

    /// <summary>
    /// Draws the equipped modular armor overlay between the character body and the detached weapon layer (T15.1).
    /// A missing overlay texture falls back to a translucent greybox panel so the layer stays debuggable.
    /// </summary>
    private void DrawArmorOverlay(
        int entity,
        ref VisualTransformComponent visual,
        FacingCardinal cardinal,
        bool flipX,
        Vector2 basePosition,
        Color tint)
    {
        string armorKey = visual.ArmorTextureKey;

        if (_equipment.TryGet(entity, out EquipmentComponent equipment))
        {
            armorKey = EquipmentVisualRules.ResolveArmorTextureKey(equipment.ArmorItemId);
        }

        if (armorKey.Length == 0)
        {
            return;
        }

        Vector2 position = GetSnappedDrawPosition(basePosition, visual.VisualOffset, _camera.Zoom);
        position = Camera2D.SnapToPixelGrid(position + GetArmorOverlayOffset(armorKey, cardinal), _camera.Zoom);
        Texture2D? texture = ResolveTexture(armorKey);
        SpriteEffects effects = GetCardinalSpriteEffects(cardinal, flipX);

        if (texture is null)
        {
            _spriteBatch.Draw(
                _pixel,
                position,
                null,
                MultiplyTint(GetGreyboxColor(armorKey), tint) * 0.45f,
                visual.RotationRadians,
                new Vector2(0.5f),
                (new Vector2(ArmorWorldSize, ArmorWorldSize)) * visual.Scale,
                effects,
                0f);
            return;
        }

        Vector2 scale = new(ArmorWorldSize / texture.Width, ArmorWorldSize / texture.Height);
        scale *= visual.Scale;
        Vector2 origin = new(texture.Width * 0.5f, texture.Height * 0.5f);
        _spriteBatch.Draw(texture, position, null, tint, visual.RotationRadians, origin, scale, effects, 0f);
    }

    /// <summary>
    /// Draws a localized warm lantern halo and bright core at the player's off-hand socket after the darkness
    /// overlay, so the lit lantern stays luminous instead of being dimmed or washing the whole light radius orange.
    /// Uses pre-built textures and no allocations.
    /// </summary>
    private void DrawLitLanternOverlay()
    {
        if (!TryGetLivingPlayer(out int player, out Vector2 playerPosition))
        {
            return;
        }

        if (!_stealths.TryGet(player, out StealthComponent stealth) || !stealth.IsLanternLit)
        {
            return;
        }

        if (!_visuals.TryGet(player, out VisualTransformComponent visual))
        {
            return;
        }

        string offHandKey = visual.ShieldTextureKey;

        if (_equipment.TryGet(player, out EquipmentComponent equipment))
        {
            offHandKey = EquipmentVisualRules.ResolveOffHandTextureKey(equipment.OffHandItemId);
        }

        if (!string.Equals(offHandKey, "wpn_lantern", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Vector2 anchor = GetSnappedDrawPosition(playerPosition, visual.VisualOffset, _camera.Zoom);
        Vector2 socketWorld = anchor + GetOffHandAnchor(visual.FacingCardinal);
        Vector2 socketScreen = WorldToScreen(socketWorld, _camera);
        float zoom = MathF.Max(_camera.Zoom, 0.01f);
        float pulse = GetLanternGlowPulse(_flashTime);
        if (_reduceFlashes)
        {
            pulse = 0.5f;
        }

        float glowScale = LanternGlowMinScale + ((LanternGlowMaxScale - LanternGlowMinScale) * pulse);
        float haloDiameter = LanternGlowWorldSize * glowScale * zoom;
        Color haloColor = _lanternLitTint * (LanternGlowStrength * (0.7f + (0.3f * pulse)));
        float coreDiameter = LanternCoreWorldSize * (0.8f + (0.4f * pulse)) * zoom;
        Color coreColor = new Color(255, 242, 210, 255) * (0.85f + (0.15f * pulse));

        _spriteBatch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.Additive);
        _spriteBatch.Draw(
            _glowTexture,
            socketScreen,
            null,
            haloColor,
            0f,
            new Vector2(0.5f),
            haloDiameter / LightTextureSize,
            SpriteEffects.None,
            0f);
        _spriteBatch.Draw(
            _glowTexture,
            socketScreen,
            null,
            coreColor,
            0f,
            new Vector2(0.5f),
            coreDiameter / LightTextureSize,
            SpriteEffects.None,
            0f);
        _spriteBatch.End();
    }

    /// <summary>
    /// Draws the procedural slash-arc decal in front of an attacking entity while the swing is active (T7.2).
    /// The arc is a short fan of line segments in the glint color, so no texture or allocation is needed.
    /// </summary>
    private void DrawSlashArc(Vector2 center, Vector2 facing, Color color)
    {
        Vector2 direction = facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
        float centerAngle = MathF.Atan2(direction.Y, direction.X);
        const float HalfSweep = 0.95f;
        const float Radius = 30f;
        const int Segments = 6;
        Vector2 previous = default;

        for (int i = 0; i <= Segments; i++)
        {
            float angle = centerAngle - HalfSweep + ((2f * HalfSweep) * (i / (float)Segments));
            Vector2 point = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * Radius;

            if (i > 0)
            {
                DrawLine(previous, point, color, 2f);
            }

            previous = point;
        }
    }

    private void DrawGearOverlay(
        string textureKey,
        Vector2 position,
        float angle,
        float worldSize,
        Color tint,
        FacingCardinal cardinal)
    {
        position = Camera2D.SnapToPixelGrid(position, _camera.Zoom);
        Texture2D? texture = ResolveTexture(textureKey);
        SpriteEffects effects = GetGearSpriteEffects(cardinal);

        if (texture is null)
        {
            _spriteBatch.Draw(
                _pixel,
                position,
                null,
                MultiplyTint(GetGreyboxColor(textureKey), tint),
                angle,
                new Vector2(0.5f),
                new Vector2(worldSize, GearGreyboxThickness),
                effects,
                0f);
            return;
        }

        float scale = worldSize / texture.Width;
        Vector2 origin = new(texture.Width * 0.5f, texture.Height * 0.5f);
        _spriteBatch.Draw(texture, position, null, tint, angle, origin, scale, effects, 0f);
    }

    /// <summary>Queues a metallic spark burst at the guard of the defender (T7.1b). Runs inside the event handler.</summary>
    private void OnGuardClank(GuardClankEvent evt)
    {
        if (!_transforms.TryGet(evt.DefenderId, out TransformComponent transform))
        {
            return;
        }

        Vector2 hitDirection = evt.HitDirection.LengthSquared() > 0f ? Vector2.Normalize(evt.HitDirection) : new Vector2(1f, 0f);
        float centerAngle = MathF.Atan2(hitDirection.Y, hitDirection.X) + MathF.PI;

        for (int i = 0; i < SparksPerClank; i++)
        {
            float spread = (((i / (float)(SparksPerClank - 1)) - 0.5f) * 1.8f);
            _sparks[_nextSpark] = new Spark(transform.Position, centerAngle + spread, SparkLifetime);
            _nextSpark = (_nextSpark + 1) % MaxSparks;
        }
    }

    private void AdvanceSparks(float dt)
    {
        for (int i = 0; i < _sparks.Length; i++)
        {
            ref Spark spark = ref _sparks[i];

            if (spark.Remaining <= 0f)
            {
                continue;
            }

            spark.Remaining = MathF.Max(spark.Remaining - dt, 0f);
        }
    }

    /// <summary>Draws the live spark lines; the burst shrinks and fades out towards the end of its lifetime.</summary>
    private void DrawSparks()
    {
        for (int i = 0; i < _sparks.Length; i++)
        {
            ref Spark spark = ref _sparks[i];

            if (spark.Remaining <= 0f)
            {
                continue;
            }

            float progress = 1f - (spark.Remaining / SparkLifetime);
            Vector2 direction = new(MathF.Cos(spark.Angle), MathF.Sin(spark.Angle));
            DrawLine(spark.Origin, spark.Origin + (direction * (SparkLength * progress)), _sparkColor, 2f);
        }
    }

    /// <summary>Maps a zone id to its weather particle style, or <see cref="WeatherKind.None"/> (T21.1).</summary>
    public static WeatherKind GetWeatherKind(string? zoneId)
    {
        if (string.IsNullOrEmpty(zoneId))
        {
            return WeatherKind.None;
        }

        return zoneId switch
        {
            "AshSwamp" => WeatherKind.Ash,
            "CursedWoods" => WeatherKind.Rain,
            "CharredAbbey" => WeatherKind.Embers,
            "SunkenCatacombs" => WeatherKind.Spores,
            _ => WeatherKind.None,
        };
    }

    private static float WeatherFraction(int index, float step)
    {
        float value = index * step;
        return value - MathF.Floor(value);
    }

    /// <summary>Deterministic velocity of weather particle <paramref name="index"/> for a biome.</summary>
    public static Vector2 GetWeatherVelocity(WeatherKind kind, int index)
    {
        float speed = 0.7f + (0.6f * WeatherFraction(index, 0.381966f));
        float sway = (WeatherFraction(index, 0.618034f) - 0.5f);

        return kind switch
        {
            WeatherKind.Ash => new Vector2((-9f * speed) + (sway * 6f), 13f * speed),
            WeatherKind.Rain => new Vector2(52f * speed, 190f * speed),
            WeatherKind.Embers => new Vector2((-4f * speed) + (sway * 10f), -20f * speed),
            WeatherKind.Spores => new Vector2(sway * 9f, -7f * speed),
            _ => Vector2.Zero,
        };
    }

    /// <summary>Tint of weather particle <paramref name="index"/> with a slow flicker for glowing embers and spores.</summary>
    public static Color GetWeatherColor(WeatherKind kind, int index, float time)
    {
        Color baseColor = kind switch
        {
            WeatherKind.Ash => _weatherAshColor,
            WeatherKind.Rain => _weatherRainColor,
            WeatherKind.Embers => _weatherEmberColor,
            WeatherKind.Spores => _weatherSporeColor,
            _ => Color.Transparent,
        };

        if (kind == WeatherKind.Embers || kind == WeatherKind.Spores)
        {
            float flicker = 0.65f + (0.35f * MathF.Sin((time * 3.5f) + (index * 0.7f)));
            return baseColor * flicker;
        }

        return baseColor;
    }

    /// <summary>Deterministically scatters weather particles across the view box on startup or zone change (T21.1).</summary>
    public static void InitializeWeather(
        Span<WeatherParticle> particles,
        WeatherKind kind,
        Vector2 center,
        float halfWidth,
        float halfHeight)
    {
        for (int i = 0; i < particles.Length; i++)
        {
            if (kind == WeatherKind.None)
            {
                particles[i] = default;
                continue;
            }

            float u = WeatherFraction(i + 1, 0.618034f);
            float v = WeatherFraction(i + 1, 0.754878f);
            Vector2 position = new(
                center.X + ((u - 0.5f) * 2f * halfWidth),
                center.Y + ((v - 0.5f) * 2f * halfHeight));
            particles[i] = new WeatherParticle(position, GetWeatherVelocity(kind, i));
        }
    }

    /// <summary>Advances the weather pool in place and wraps particles inside the view box; allocates nothing (T21.1).</summary>
    public static void AdvanceWeather(
        Span<WeatherParticle> particles,
        WeatherKind kind,
        Vector2 center,
        float halfWidth,
        float halfHeight,
        float dt)
    {
        if (kind == WeatherKind.None || dt <= 0f || halfWidth <= 0f || halfHeight <= 0f)
        {
            return;
        }

        float spanX = halfWidth * 2f;
        float spanY = halfHeight * 2f;

        for (int i = 0; i < particles.Length; i++)
        {
            ref WeatherParticle particle = ref particles[i];
            particle.Position += particle.Velocity * dt;
            particle.Phase += dt;

            float minX = center.X - halfWidth;
            float minY = center.Y - halfHeight;

            while (particle.Position.X < minX)
            {
                particle.Position.X += spanX;
            }

            while (particle.Position.X > minX + spanX)
            {
                particle.Position.X -= spanX;
            }

            while (particle.Position.Y < minY)
            {
                particle.Position.Y += spanY;
            }

            while (particle.Position.Y > minY + spanY)
            {
                particle.Position.Y -= spanY;
            }
        }
    }

    /// <summary>
    /// Projects the active weather pool to pixel-snapped draw rectangles (1x1 pixels, 1x3 for rain streaks) without
    /// allocating. Returns the number of rectangles written to <paramref name="destination"/> (T21.1).
    /// </summary>
    public static int CollectWeatherRects(
        ReadOnlySpan<WeatherParticle> particles,
        WeatherKind kind,
        Vector2 cameraCenter,
        float halfWidth,
        float halfHeight,
        float zoom,
        Span<Rectangle> destination)
    {
        if (kind == WeatherKind.None)
        {
            return 0;
        }

        int height = kind == WeatherKind.Rain ? 3 : 1;
        int count = Math.Min(particles.Length, destination.Length);
        float minX = cameraCenter.X - halfWidth;
        float maxX = cameraCenter.X + halfWidth;
        float minY = cameraCenter.Y - halfHeight;
        float maxY = cameraCenter.Y + halfHeight;

        for (int i = 0; i < count; i++)
        {
            Vector2 position = particles[i].Position;

            if (position.X < minX || position.X > maxX || position.Y < minY || position.Y > maxY)
            {
                destination[i] = default;
                continue;
            }

            Vector2 snapped = Camera2D.SnapToPixelGrid(position, zoom);
            destination[i] = new Rectangle(
                (int)MathF.Round(snapped.X),
                (int)MathF.Round(snapped.Y),
                1,
                height);
        }

        return count;
    }

    private void UpdateWeather(float dt)
    {
        if (!TryGetPlayerZone(out ZoneComponent zone))
        {
            _weatherKind = WeatherKind.None;
            return;
        }

        WeatherKind kind = GetWeatherKind(zone.ZoneId);
        Vector2 center = _camera.GetSnappedPosition();
        float zoom = MathF.Max(_camera.Zoom, 0.01f);
        float halfWidth = _camera.ViewportWidth / (2f * zoom);
        float halfHeight = _camera.ViewportHeight / (2f * zoom);

        if (kind != _weatherKind)
        {
            _weatherKind = kind;
            InitializeWeather(_weatherParticles, kind, center, halfWidth, halfHeight);
        }

        AdvanceWeather(_weatherParticles, kind, center, halfWidth, halfHeight, dt);
    }

    private bool TryGetPlayerZone(out ZoneComponent zone)
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            if (_zones.TryGet(players[i], out zone))
            {
                return true;
            }
        }

        zone = default;
        return false;
    }

    private void DrawWeather()
    {
        WeatherKind kind = _weatherKind;

        if (kind == WeatherKind.None)
        {
            return;
        }

        Vector2 center = _camera.GetSnappedPosition();
        float zoom = MathF.Max(_camera.Zoom, 0.01f);
        float halfWidth = _camera.ViewportWidth / (2f * zoom);
        float halfHeight = _camera.ViewportHeight / (2f * zoom);

        for (int i = 0; i < _weatherParticles.Length; i++)
        {
            ref WeatherParticle particle = ref _weatherParticles[i];

            if (particle.Position.X < center.X - halfWidth
                || particle.Position.X > center.X + halfWidth
                || particle.Position.Y < center.Y - halfHeight
                || particle.Position.Y > center.Y + halfHeight)
            {
                continue;
            }

            Vector2 snapped = Camera2D.SnapToPixelGrid(particle.Position, zoom);
            Rectangle rect = new(
                (int)MathF.Round(snapped.X),
                (int)MathF.Round(snapped.Y),
                1,
                kind == WeatherKind.Rain ? 3 : 1);
            Color weatherColor = GetWeatherColor(kind, i, _flashTime);
            if (_reduceFlashes)
            {
                weatherColor = new Color(weatherColor.R, weatherColor.G, weatherColor.B, (byte)MathF.Round(weatherColor.A * ReducedFlashAlphaScale));
            }

            _spriteBatch.Draw(_pixel, rect, weatherColor);
        }
    }

    /// <summary>One biome weather particle of the fixed 128-slot pool (T21.1).</summary>
    public struct WeatherParticle
    {
        public WeatherParticle(Vector2 position, Vector2 velocity)
        {
            Position = position;
            Velocity = velocity;
            Phase = 0f;
        }

        public Vector2 Position;

        public Vector2 Velocity;

        public float Phase;
    }

    /// <summary>One spark line of the guard-clank burst.</summary>
    private struct Spark
    {
        public Spark(Vector2 origin, float angle, float remaining)
        {
            Origin = origin;
            Angle = angle;
            Remaining = remaining;
        }

        public Vector2 Origin;

        public float Angle;

        public float Remaining;
    }

    private void DrawInteractionOverlaysScreenSpace()
    {
        if (_suppressPrompts)
        {
            return;
        }

        if (!TryGetLivingPlayer(out int player, out Vector2 playerPosition))
        {
            return;
        }

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.AlphaBlend);

        // NPC nameplates
        ReadOnlySpan<int> npcs = _npcs.Entities;
        for (int i = 0; i < npcs.Length; i++)
        {
            int entity = npcs[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            Vector2 pos = _transforms.Get(entity).Position;
            float distance = Vector2.Distance(playerPosition, pos);
            if (distance > NameplateRange)
            {
                continue;
            }

            Vector2 screen = WorldToScreen(new Vector2(pos.X, pos.Y - NameplateYOffset), _camera);
            string name = _npcNameCache.TryGetValue(entity, out string? cached)
                ? cached
                : (_localization?.Get(_npcs.Get(entity).NameKey) ?? _npcs.Get(entity).NameKey);
            int nameWidth = HudRenderer.MeasureTextWidth(name);
            int pillWidth = nameWidth + 16;
            int pillHeight = HudRenderer.ScaledGlyphHeight + 6;
            int pillX = (int)MathF.Round(screen.X - pillWidth * 0.5f);
            int pillY = (int)MathF.Round(screen.Y - pillHeight * 0.5f);
            _spriteBatch.Draw(_pixel, new Rectangle(pillX, pillY, pillWidth, pillHeight), new Color(18, 16, 22, 191));
            int textY = pillY + 3;
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel, name, pillX + 8, textY, new Color(207, 198, 180));
        }

        // Affixed elite nameplates: a tinted pill names the affix within nameplate range (T26.1).
        ReadOnlySpan<int> affixed = _affixes.Entities;
        for (int i = 0; i < affixed.Length; i++)
        {
            int entity = affixed[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            Vector2 pos = _transforms.Get(entity).Position;
            if (Vector2.Distance(playerPosition, pos) > NameplateRange)
            {
                continue;
            }

            EliteAffixComponent affix = _affixes.Get(entity);
            Vector2 screen = WorldToScreen(new Vector2(pos.X, pos.Y - NameplateYOffset), _camera);
            string name = _localization?.Get(affix.NameKey) ?? affix.NameKey;
            int nameWidth = HudRenderer.MeasureTextWidth(name);
            int pillWidth = nameWidth + 16;
            int pillHeight = HudRenderer.ScaledGlyphHeight + 6;
            int pillX = (int)MathF.Round(screen.X - pillWidth * 0.5f);
            int pillY = (int)MathF.Round(screen.Y - pillHeight * 0.5f);
            _spriteBatch.Draw(_pixel, new Rectangle(pillX, pillY, pillWidth, pillHeight), new Color(18, 16, 22, 210));
            _spriteBatch.Draw(_pixel, new Rectangle(pillX, pillY, 3, pillHeight), affix.Tint);
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel, name, pillX + 8, pillY + 3, affix.Tint);
        }

        // Interaction badge
        if (_closestInteractable != EntityManager.InvalidEntity && _transforms.Contains(_closestInteractable))
        {
            Vector2 pos = _transforms.Get(_closestInteractable).Position;
            Vector2 screen = WorldToScreen(new Vector2(pos.X, pos.Y - PromptYOffset), _camera);
            string prompt = _closestInteractionPrompt;
            string key = string.Empty;
            string label = prompt;
            int spaceIndex = prompt.IndexOf("  ", StringComparison.Ordinal);
            if (spaceIndex >= 0)
            {
                key = prompt.Substring(0, spaceIndex);
                label = prompt.Substring(spaceIndex + 2);
            }

            int labelWidth = HudRenderer.MeasureTextWidth(label);
            int badgeWidth = 24;
            int gap = 8;
            int pillWidth = badgeWidth + gap + labelWidth + 12;
            int pillHeight = HudRenderer.ScaledGlyphHeight + 6;
            int pillX = (int)MathF.Round(screen.X - pillWidth * 0.5f);
            int pillY = (int)MathF.Round(screen.Y - pillHeight * 0.5f);
            int badgeX = pillX;
            int textY = pillY + 3;

            _spriteBatch.Draw(_pixel, new Rectangle(pillX, pillY, pillWidth, pillHeight), new Color(18, 16, 22, 230));
            _spriteBatch.Draw(_pixel, new Rectangle(badgeX, pillY, badgeWidth, pillHeight), new Color(212, 155, 75, 255));
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel, key, badgeX + 4, textY, new Color(18, 16, 22));
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel, label, badgeX + badgeWidth + gap, textY, new Color(207, 198, 180));
        }

        _spriteBatch.End();
    }

    private void OnInputDeviceChanged(InputDeviceChangedEvent evt)
    {
        _promptDevice = evt.NewDevice;
        RebuildPromptCache();
    }

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RebuildPromptCache();
        RebuildNpcNameCache();
    }

    private void RebuildPromptCache()
    {
        InputDeviceType device = _promptDevice;
        string keyBadge = device == InputDeviceType.GamePad ? "A" : "E";
        string talk = _localization?.Get("world.interact.talk") ?? "Talk";
        string rest = _localization?.Get("world.interact.rest") ?? "Rest";
        string take = _localization?.Get("world.interact.take") ?? "Take";
        string inspect = _localization?.Get("world.interact.inspect") ?? "Inspect";

        _promptStrings[0] = keyBadge + "  " + talk;
        _promptStrings[1] = keyBadge + "  " + rest;
        _promptStrings[2] = keyBadge + "  " + take;
        _promptStrings[3] = keyBadge + "  " + inspect;
    }

    private void RebuildNpcNameCache()
    {
        _npcNameCache.Clear();
        ReadOnlySpan<int> npcs = _npcs.Entities;
        for (int i = 0; i < npcs.Length; i++)
        {
            int entity = npcs[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            NPCComponent npc = _npcs.Get(entity);
            string name = _localization?.Get(npc.NameKey) ?? npc.NameKey;
            _npcNameCache[entity] = name;
        }
    }

    private int FindClosestInteractableEntity(Vector2 playerPosition)
    {
        int closest = EntityManager.InvalidEntity;
        float closestDistance = InteractionRange;

        // NPCs
        ReadOnlySpan<int> npcs = _npcs.Entities;
        for (int i = 0; i < npcs.Length; i++)
        {
            int entity = npcs[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            float distance = Vector2.Distance(playerPosition, _transforms.Get(entity).Position);
            if (distance <= InteractionRange && distance < closestDistance)
            {
                closestDistance = distance;
                closest = entity;
            }
        }

        // Campfires
        ReadOnlySpan<int> campfires = _campfires.Entities;
        for (int i = 0; i < campfires.Length; i++)
        {
            int entity = campfires[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            float distance = Vector2.Distance(playerPosition, _transforms.Get(entity).Position);
            if (distance <= InteractionRange && distance < closestDistance)
            {
                closestDistance = distance;
                closest = entity;
            }
        }

        // World props interactables (lore tablets, altars, corpses, gates)
        ReadOnlySpan<int> props = _worldProps.Entities;
        for (int i = 0; i < props.Length; i++)
        {
            int entity = props[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            WorldPropComponent prop = _worldProps.Get(entity);
            bool interactable = prop.Kind == WorldPropKind.LoreTablet
                || prop.Kind == WorldPropKind.LoreAltar
                || prop.Kind == WorldPropKind.CorpseClue
                || prop.Kind == WorldPropKind.OneWayGate
                || prop.Kind == WorldPropKind.TrialBrazier
                || prop.Kind == WorldPropKind.Shrine
                || prop.Kind == WorldPropKind.TrainingPost;
            if (!interactable)
            {
                continue;
            }

            float distance = Vector2.Distance(playerPosition, _transforms.Get(entity).Position);
            if (distance <= InteractionRange && distance < closestDistance)
            {
                closestDistance = distance;
                closest = entity;
            }
        }

        // World drops
        ReadOnlySpan<int> drops = _worldDrops.Entities;
        for (int i = 0; i < drops.Length; i++)
        {
            int entity = drops[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            float distance = Vector2.Distance(playerPosition, _transforms.Get(entity).Position);
            if (distance <= InteractionRange && distance < closestDistance)
            {
                closestDistance = distance;
                closest = entity;
            }
        }

        // Zone portals requiring interact
        ReadOnlySpan<int> portals = _portals.Entities;
        for (int i = 0; i < portals.Length; i++)
        {
            int entity = portals[i];
            if (!_transforms.Contains(entity))
            {
                continue;
            }

            ZonePortalComponent portal = _portals.Get(entity);
            if (!portal.RequiresInteract)
            {
                continue;
            }

            float distance = Vector2.Distance(playerPosition, _transforms.Get(entity).Position);
            if (distance <= InteractionRange && distance < closestDistance)
            {
                closestDistance = distance;
                closest = entity;
            }
        }

        return closest;
    }

    private string GetPromptForEntity(int entity)
    {
        if (_npcs.Contains(entity))
        {
            return _promptStrings[0];
        }

        if (_campfires.Contains(entity))
        {
            return _promptStrings[1];
        }

        if (_worldDrops.Contains(entity))
        {
            return _promptStrings[2];
        }

        if (_worldProps.Contains(entity))
        {
            WorldPropComponent prop = _worldProps.Get(entity);
            if (prop.Kind == WorldPropKind.LoreTablet || prop.Kind == WorldPropKind.LoreAltar || prop.Kind == WorldPropKind.CorpseClue || prop.Kind == WorldPropKind.Shrine || prop.Kind == WorldPropKind.TrainingPost)
            {
                return _promptStrings[3];
            }
        }

        return _promptStrings[0];
    }

    public void UpdateInteractionPrompts()
    {
        if (_suppressPrompts)
        {
            _closestInteractable = EntityManager.InvalidEntity;
            _closestInteractionPrompt = string.Empty;
            return;
        }

        if (!TryGetLivingPlayer(out int player, out Vector2 playerPosition))
        {
            _closestInteractable = EntityManager.InvalidEntity;
            _closestInteractionPrompt = string.Empty;
            return;
        }

        int closest = FindClosestInteractableEntity(playerPosition);
        _closestInteractable = closest;
        _closestInteractionPrompt = closest == EntityManager.InvalidEntity ? string.Empty : GetPromptForEntity(closest);
    }

    public void Dispose()
    {
        if (_events is not null)
        {
            _events.Unsubscribe<GuardClankEvent>(OnGuardClank);
            _events.Unsubscribe<InputDeviceChangedEvent>(OnInputDeviceChanged);
            _events.Unsubscribe<LocalizationChangedEvent>(OnLocalizationChanged);
        }


        _spriteBatch.Dispose();
        _pixel.Dispose();
        _lightTexture.Dispose();
        _glowTexture.Dispose();
    }

    public static bool IsInteractionRange(float distance) => distance <= InteractionRange;

    public static bool IsWithinInteractionRange(float distance) => distance <= InteractionRange;

    public static bool IsInteractableInRange(float distance) => distance <= InteractionRange;

    public static bool IsNameplateVisible(float distance) => distance <= NameplateRange;

    public static bool IsNameplateRange(float distance) => distance <= NameplateRange;

    public static string GetInteractionKeyBadge(InputDeviceType device) => device == InputDeviceType.GamePad ? "A" : "E";

    public static string GetInteractionBadge(InputDeviceType device) => GetInteractionKeyBadge(device);

    public static string FormatInteractionPrompt(InputDeviceType device, string action) =>
        GetInteractionKeyBadge(device) + "  " + (action ?? string.Empty);

    public static string FormatPrompt(InputDeviceType device, string action) => FormatInteractionPrompt(device, action);

    public static int FindClosestInteractable(
        EntityManager entities,
        Vector2 playerPosition)
    {
        return FindClosestInteractable(entities, playerPosition, InteractionRange);
    }

    public static int FindClosestInteractable(
        EntityManager entities,
        Vector2 playerPosition,
        float maxRange)
    {
        ArgumentNullException.ThrowIfNull(entities);

        int closest = EntityManager.InvalidEntity;
        float closestDistance = maxRange;

        ComponentPool<TransformComponent> transforms = entities.GetPool<TransformComponent>();

        void Consider<TComponent>(ComponentPool<TComponent> pool) where TComponent : struct
        {
            ReadOnlySpan<int> items = pool.Entities;
            for (int i = 0; i < items.Length; i++)
            {
                int entity = items[i];
                if (!transforms.Contains(entity))
                {
                    continue;
                }

                float distance = Vector2.Distance(playerPosition, transforms.Get(entity).Position);
                if (distance <= maxRange && distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = entity;
                }
            }
        }

        if (entities.GetPool<NPCComponent>() is ComponentPool<NPCComponent> npcs)
        {
            Consider(npcs);
        }

        if (entities.GetPool<CampfireComponent>() is ComponentPool<CampfireComponent> campfires)
        {
            Consider(campfires);
        }

        if (entities.GetPool<WorldDropComponent>() is ComponentPool<WorldDropComponent> drops)
        {
            Consider(drops);
        }

        if (entities.GetPool<ZonePortalComponent>() is ComponentPool<ZonePortalComponent> portals)
        {
            ComponentPool<ZonePortalComponent> typed = portals;
            ReadOnlySpan<int> items = typed.Entities;
            for (int i = 0; i < items.Length; i++)
            {
                int entity = items[i];
                if (!transforms.Contains(entity))
                {
                    continue;
                }

                ZonePortalComponent portal = typed.Get(entity);
                if (!portal.RequiresInteract)
                {
                    continue;
                }

                float distance = Vector2.Distance(playerPosition, transforms.Get(entity).Position);
                if (distance <= maxRange && distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = entity;
                }
            }
        }

        if (entities.GetPool<WorldPropComponent>() is ComponentPool<WorldPropComponent> props)
        {
            ComponentPool<WorldPropComponent> typed = props;
            ReadOnlySpan<int> items = typed.Entities;
            for (int i = 0; i < items.Length; i++)
            {
                int entity = items[i];
                if (!transforms.Contains(entity))
                {
                    continue;
                }

                WorldPropComponent prop = typed.Get(entity);
                bool interactable = prop.Kind == WorldPropKind.LoreTablet
                    || prop.Kind == WorldPropKind.LoreAltar
                    || prop.Kind == WorldPropKind.CorpseClue
                    || prop.Kind == WorldPropKind.OneWayGate
                    || prop.Kind == WorldPropKind.TrialBrazier
                    || prop.Kind == WorldPropKind.Shrine
                    || prop.Kind == WorldPropKind.TrainingPost;
                if (!interactable)
                {
                    continue;
                }

                float distance = Vector2.Distance(playerPosition, transforms.Get(entity).Position);
                if (distance <= maxRange && distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = entity;
                }
            }
        }

        return closest;
    }

    public static bool TryFindClosestInteractable(
        EntityManager entities,
        Vector2 playerPosition,
        out int entity)
    {
        entity = FindClosestInteractable(entities, playerPosition);
        return entity != EntityManager.InvalidEntity;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[RenderSystem] " + message);
    }
}
