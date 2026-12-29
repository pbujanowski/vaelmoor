using Microsoft.Xna.Framework;

namespace Vaelmoor;

/// <summary>
/// Follows a world target with smooth <see cref="Vector2.Lerp"/> motion and adds a decaying screen-shake offset.
/// It holds no graphics resources, so the math is unit-testable without a window.
/// </summary>
public sealed class Camera2D
{
    /// <summary>Virtual viewport width of the 16:9 reference canvas (T7.1).</summary>
    public const int VirtualWidth = 1920;

    /// <summary>Virtual viewport height at the 1080p HD rendering target (T7.1).</summary>
    public const int VirtualHeight = ViewportManager.BaseVirtualHeight;

    /// <summary>Source art density: one world unit covers two source texels (128 px art over a 64 u tile, T13.1).</summary>
    public const float SourceTexelsPerWorldUnit = 2f;

    /// <summary>
    /// Default camera zoom at 1080p: one source texel maps to one virtual pixel, which is one presented screen
    /// pixel at 1920x1080 and two integer screen pixels at 3840x2160 (T13.1).
    /// </summary>
    public const float DefaultZoom = SourceTexelsPerWorldUnit;

    /// <summary>Smoothing sharpness per second. Higher values follow faster.</summary>
    public const float DefaultSmoothing = 8f;

    /// <summary>Shake amplitude multiplier used by the reduced-shake comfort setting (T24.3).</summary>
    public const float ReducedShakeScale = 0.5f;

    private float _shakeScale = 1f;

    private Vector2 _target;
    private Vector2 _shakeOffset;
    private float _shakeRemaining;
    private float _shakeDuration;
    private float _shakeIntensity;

    private Vector2 _impulseOffset;
    private Vector2 _impulseInitial;
    private float _impulseRemaining;
    private float _impulseDuration = 0.12f;
    private uint _randomState = 0x9E3779B9u;

    public Camera2D()
        : this(ViewportManager.GetVirtualSize(VirtualWidth, VirtualHeight).X, ViewportManager.GetVirtualSize(VirtualWidth, VirtualHeight).Y)
    {
    }

    public Camera2D(int viewportWidth, int viewportHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);

        ViewportWidth = viewportWidth;
        ViewportHeight = viewportHeight;
    }

    private bool _isLocked;

    /// <summary>When true, the camera freezes at its current position: follow, snap and shake are all suppressed.</summary>
    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            _isLocked = value;

            if (value)
            {
                _shakeOffset = Vector2.Zero;
                _shakeRemaining = 0f;
                _impulseOffset = Vector2.Zero;
                _impulseInitial = Vector2.Zero;
                _impulseRemaining = 0f;
            }
        }
    }

    /// <summary>Center of the view in world pixels.</summary>
    public Vector2 Position { get; set; }

    /// <summary>Zoom factor; <see cref="DefaultZoom"/> (<c>2</c>) maps 1 world unit to 2 virtual screen pixels at 1080p.</summary>
    public float Zoom { get; set; } = DefaultZoom;

    /// <summary>Follow sharpness per second.</summary>
    public float Smoothing { get; set; } = DefaultSmoothing;

    /// <summary>
    /// Live amplitude multiplier for shake and directional impulses, clamped to <c>0..1</c> (T24.3). Defaults to
    /// <c>1</c>; the reduced-shake setting applies <see cref="ReducedShakeScale"/>.
    /// </summary>
    public float ShakeScale
    {
        get => _shakeScale;
        set => _shakeScale = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
    }

    public int ViewportWidth { get; private set; }

    public int ViewportHeight { get; private set; }

    /// <summary>Current shake displacement in world pixels.</summary>
    public Vector2 ShakeOffset => _shakeOffset + _impulseOffset;

    public bool IsShaking => _shakeRemaining > 0f || _impulseRemaining > 0f;

    /// <summary>Current directional hit-impulse displacement in world pixels.</summary>
    public Vector2 ImpulseOffset => _impulseOffset;

    public bool IsImpulsing => _impulseRemaining > 0f;

    /// <summary>Center of the screen in input (unscaled) space.</summary>
    public Vector2 ViewportCenter => new(ViewportWidth * 0.5f, ViewportHeight * 0.5f);

    public void SetViewport(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        ViewportWidth = width;
        ViewportHeight = height;
    }

    /// <summary>Places the camera on the target without smoothing. No-op while <see cref="IsLocked"/> is true.</summary>
    public void SnapTo(Vector2 targetPosition)
    {
        if (IsLocked)
        {
            return;
        }

        _target = targetPosition;
        Position = targetPosition;
    }

    /// <summary>
    /// Smooths the camera toward the target and advances the screen shake.
    /// The smoothing step uses <see cref="Vector2.Lerp"/> with an exponential weight, so the result does not depend on the frame rate.
    /// </summary>
    public void Follow(Vector2 targetPosition, float dt)
    {
        if (IsLocked)
        {
            _shakeOffset = Vector2.Zero;
            _shakeRemaining = 0f;
            return;
        }

        _target = targetPosition;

        float weight = Smoothing <= 0f
            ? 1f
            : 1f - MathF.Exp(-Smoothing * MathF.Max(dt, 0f));

        Position = Vector2.Lerp(Position, _target, Math.Clamp(weight, 0f, 1f));
        UpdateShake(dt);
    }

    /// <summary>Starts a screen shake. A new call replaces the running one. No-op while <see cref="IsLocked"/> is true.</summary>
    public void Shake(float intensity, float duration)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(intensity);

        if (IsLocked)
        {
            return;
        }

        _shakeIntensity = intensity;
        _shakeDuration = MathF.Max(duration, 0f);
        _shakeRemaining = _shakeDuration;

        if (_shakeDuration <= 0f || intensity <= 0f)
        {
            _shakeOffset = Vector2.Zero;
        }
    }

    /// <summary>Starts a directional camera punch. No-op while <see cref="IsLocked"/> is true.</summary>
    public void AddDirectionalImpulse(Vector2 direction, float magnitude)
    {
        if (IsLocked)
        {
            return;
        }

        _impulseInitial = direction * magnitude;
        _impulseOffset = _impulseInitial * _shakeScale;
        _impulseDuration = 0.12f;
        _impulseRemaining = _impulseDuration;
    }

    /// <summary>Advances and damps the directional impulse. Safe to call every frame.</summary>
    public void UpdateImpulse(float dt)
    {
        if (IsLocked)
        {
            _impulseOffset = Vector2.Zero;
            _impulseInitial = Vector2.Zero;
            _impulseRemaining = 0f;
            return;
        }

        if (_impulseRemaining <= 0f)
        {
            _impulseOffset = Vector2.Zero;
            _impulseInitial = Vector2.Zero;
            return;
        }

        _impulseRemaining = MathF.Max(_impulseRemaining - MathF.Max(dt, 0f), 0f);

        if (_impulseRemaining <= 0f)
        {
            _impulseOffset = Vector2.Zero;
            _impulseInitial = Vector2.Zero;
            return;
        }

        float fade = _impulseDuration > 0f ? _impulseRemaining / _impulseDuration : 0f;
        _impulseOffset = _impulseInitial * fade * _shakeScale;
    }

    /// <summary>Advances the shake and fades it out. Does nothing when no shake runs.</summary>
    public void UpdateShake(float dt)
    {
        if (IsLocked)
        {
            _shakeOffset = Vector2.Zero;
            _shakeRemaining = 0f;
            return;
        }

        if (_shakeRemaining <= 0f)
        {
            _shakeOffset = Vector2.Zero;
            UpdateImpulse(dt);
            return;
        }

        _shakeRemaining = MathF.Max(_shakeRemaining - MathF.Max(dt, 0f), 0f);

        if (_shakeRemaining <= 0f)
        {
            _shakeOffset = Vector2.Zero;
            UpdateImpulse(dt);
            return;
        }

        float fade = _shakeRemaining / _shakeDuration;
        _shakeOffset = new Vector2(NextSignedRandom(), NextSignedRandom()) * _shakeIntensity * fade * _shakeScale;

        UpdateImpulse(dt);
    }

    /// <summary>
    /// Snaps a continuous world position to the screen-pixel grid of the given zoom without touching the
    /// simulation: <c>Round(p * zoom) / zoom</c> lands exactly on a whole screen pixel after scaling.
    /// With <see cref="DefaultZoom"/> the grid is also the source-texel grid (<c>0.5 u</c>).
    /// </summary>
    public static Vector2 SnapToPixelGrid(Vector2 worldPosition, float zoom)
    {
        float safeZoom = zoom > 0.01f ? zoom : 0.01f;

        return new Vector2(
            MathF.Round(worldPosition.X * safeZoom) / safeZoom,
            MathF.Round(worldPosition.Y * safeZoom) / safeZoom);
    }

    /// <summary>
    /// Current camera center including shake, snapped to the final virtual-pixel grid. The view matrix,
    /// overlay projection and tests share this value so nothing renders between whole screen pixels (T13.1).
    /// </summary>
    public Vector2 GetSnappedPosition()
    {
        float zoom = Zoom > 0.01f ? Zoom : 0.01f;
        return SnapToPixelGrid(Position + _shakeOffset + _impulseOffset, zoom);
    }

    /// <summary>World-to-screen matrix that centers the snapped <see cref="Position"/> on the viewport.</summary>
    public Matrix GetViewMatrix()
    {
        // Snap the camera translation (including shake) to the virtual pixel grid; Position stays sub-pixel smooth.
        float zoom = Zoom > 0.01f ? Zoom : 0.01f;
        Vector2 snapped = GetSnappedPosition();

        float translationX = (-snapped.X * zoom) + (ViewportWidth * 0.5f);
        float translationY = (-snapped.Y * zoom) + (ViewportHeight * 0.5f);

        return Matrix.CreateScale(zoom, zoom, 1f)
            * Matrix.CreateTranslation(translationX, translationY, 0f);
    }

    /// <summary>Deterministic pseudo-random value in <c>[-1, 1]</c>; a linear congruential generator allocates nothing.</summary>
    private float NextSignedRandom()
    {
        _randomState = (_randomState * 1664525u) + 1013904223u;
        return (((_randomState >> 8) & 0xFFFF) / 32767.5f) - 1f;
    }
}
