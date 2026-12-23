using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Vaelmoor;

/// <summary>
/// Owns the fixed-virtual-height backbuffer and the aspect-aware virtual width (T7.7), so the game renders
/// crisply on 16:9 monitors, 16:10 handhelds (Steam Deck) and ultrawide displays. The virtual canvas is always
/// <see cref="BaseVirtualHeight"/> pixels high; its width follows the window aspect ratio and is clamped to
/// <see cref="MinVirtualWidth"/>..<see cref="MaxVirtualWidth"/>. At 1920x1080 the canvas is presented 1:1 and at
/// 3840x2160 at an exact integer 2x; 1280x800 (16:10) is the documented nearest-neighbour fallback, presenting the
/// 1728x1080 canvas at 0.7407x. The backbuffer is always presented with <see cref="SamplerState.PointClamp"/> to
/// preserve pixel-art crispness (T7.7, T13.1).
/// </summary>
public sealed class ViewportManager : IDisposable
{
    /// <summary>Fixed virtual height of the backbuffer (1080p HD target).</summary>
    public const int BaseVirtualHeight = 1080;

    /// <summary>Smallest virtual width the backbuffer may use.</summary>
    public const int MinVirtualWidth = 1440;

    /// <summary>Largest virtual width the backbuffer may use (ultrawide upper bound).</summary>
    public const int MaxVirtualWidth = 2560;

    /// <summary>Smallest allowed UI scale multiplier.</summary>
    public const float MinUiScaleMultiplier = 1.0f;

    /// <summary>Largest allowed UI scale multiplier.</summary>
    public const float MaxUiScaleMultiplier = 1.3f;

    /// <summary>Default UI scale multiplier for 1280x800 handhelds and other 16:10 displays.</summary>
    public const float HandheldUiScaleMultiplier = 1.15f;

    private const float HandheldAspectMin = 1.59f;
    private const float HandheldAspectMax = 1.61f;

    private readonly GraphicsDevice? _graphicsDevice;
    private RenderTarget2D? _backBuffer;
    private float _uiScaleMultiplier = 1f;

    /// <summary>Headless manager for tests: computes sizes and conversions without a graphics device.</summary>
    public ViewportManager(int windowWidth, int windowHeight)
    {
        Resize(windowWidth, windowHeight);
        _uiScaleMultiplier = DefaultUiScaleMultiplier(WindowWidth, WindowHeight);
    }

    /// <summary>Manager that also owns the <see cref="RenderTarget2D"/> backbuffer of <paramref name="graphicsDevice"/>.</summary>
    public ViewportManager(GraphicsDevice graphicsDevice, int windowWidth, int windowHeight)
        : this(windowWidth, windowHeight)
    {
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        _graphicsDevice = graphicsDevice;
        RebuildBackBuffer();
    }

    /// <summary>Current virtual (backbuffer) width in pixels.</summary>
    public int VirtualWidth { get; private set; } = 1920;

    /// <summary>Current virtual (backbuffer) height in pixels (always <see cref="BaseVirtualHeight"/>).</summary>
    public int VirtualHeight { get; private set; } = BaseVirtualHeight;

    /// <summary>Current window client width in pixels.</summary>
    public int WindowWidth { get; private set; } = 1920;

    /// <summary>Current window client height in pixels.</summary>
    public int WindowHeight { get; private set; } = 1080;

    /// <summary>Ratio of the window aspect to the virtual aspect; <c>1.0</c> when virtual pixels are square on screen.</summary>
    public float PixelAspectRatio { get; private set; } = 1f;

    /// <summary>UI scale multiplier applied on top of the 1.5x 1080p base UI scale, clamped to <c>1.0..1.3</c>.</summary>
    public float UiScaleMultiplier
    {
        get => _uiScaleMultiplier;
        set => _uiScaleMultiplier = ClampUiScale(value);
    }

    /// <summary>The render-target backbuffer, or <see langword="null"/> for a headless manager.</summary>
    public RenderTarget2D? BackBuffer => _backBuffer;

    /// <summary>Sampler state locked to nearest-neighbour for pixel-art crispness; the only sampler used to present the backbuffer.</summary>
    public static SamplerState BackBufferSampler => SamplerState.PointClamp;

    /// <summary>Destination rectangle of the backbuffer inside the window, centred and aspect-correct (letterboxed).</summary>
    public Rectangle PresentDestination
    {
        get
        {
            if (WindowWidth <= 0 || WindowHeight <= 0)
            {
                return Rectangle.Empty;
            }

            float scale = GetPresentationScale(WindowWidth, WindowHeight);
            int width = Math.Max(1, (int)MathF.Round(VirtualWidth * scale));
            int height = Math.Max(1, (int)MathF.Round(VirtualHeight * scale));
            return new Rectangle((WindowWidth - width) / 2, (WindowHeight - height) / 2, width, height);
        }
    }

    /// <summary>Layout size of the UI canvas in unscaled UI units, so a batch scaled by <see cref="UiScaleMultiplier"/> fills the virtual canvas.</summary>
    public Point UiLayoutSize
    {
        get
        {
            float scale = _uiScaleMultiplier;
            return new Point(
                Math.Max(1, (int)MathF.Round(VirtualWidth / scale)),
                Math.Max(1, (int)MathF.Round(VirtualHeight / scale)));
        }
    }

    /// <summary>Recomputes the virtual canvas for a new window size and rebuilds the backbuffer. Keeps the UI scale.</summary>
    public void Resize(int windowWidth, int windowHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0)
        {
            windowWidth = 1920;
            windowHeight = 1080;
        }

        WindowWidth = windowWidth;
        WindowHeight = windowHeight;
        VirtualWidth = ComputeVirtualWidth(windowWidth, windowHeight);
        VirtualHeight = BaseVirtualHeight;
        PixelAspectRatio = ComputePixelAspectRatio(windowWidth, windowHeight, VirtualWidth, BaseVirtualHeight);
        RebuildBackBuffer();
    }

    // ---------- Static helpers (testable without a graphics device) ----------

    /// <summary>Virtual width for a window aspect ratio: <c>round(1080 * aspect)</c>, clamped to <c>1440..2560</c>.</summary>
    public static int ComputeVirtualWidth(double aspectRatio)
    {
        if (!double.IsFinite(aspectRatio) || aspectRatio <= 0d)
        {
            aspectRatio = 16d / 9d;
        }

        int width = (int)Math.Round(BaseVirtualHeight * aspectRatio);
        return Math.Clamp(width, MinVirtualWidth, MaxVirtualWidth);
    }

    /// <summary>
    /// Uniform scale from virtual-canvas pixels to window pixels: <c>1</c> at 1920x1080, <c>2</c> at 3840x2160,
    /// and <c>0.7407</c> for the 1280x800 16:10 nearest-neighbour fallback (T13.1).
    /// </summary>
    public static float GetPresentationScale(int windowWidth, int windowHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0)
        {
            return 1f;
        }

        int virtualWidth = ComputeVirtualWidth(windowWidth, windowHeight);
        return MathF.Min(windowWidth / (float)virtualWidth, windowHeight / (float)BaseVirtualHeight);
    }

    /// <summary>Virtual width for a window size. Invalid sizes fall back to the 16:9 canvas.</summary>
    public static int ComputeVirtualWidth(int windowWidth, int windowHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0)
        {
            return ComputeVirtualWidth(16d / 9d);
        }

        return ComputeVirtualWidth((double)windowWidth / windowHeight);
    }

    /// <summary>Virtual canvas size for a window size: aspect-aware width and the fixed 1080 height.</summary>
    public static Point GetVirtualSize(int windowWidth, int windowHeight)
    {
        return new Point(ComputeVirtualWidth(windowWidth, windowHeight), BaseVirtualHeight);
    }

    /// <summary>Ratio of the window aspect to the virtual aspect; <c>1.0</c> when pixels are square.</summary>
    public static float ComputePixelAspectRatio(int windowWidth, int windowHeight, int virtualWidth, int virtualHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0 || virtualWidth <= 0 || virtualHeight <= 0)
        {
            return 1f;
        }

        float windowAspect = windowWidth / (float)windowHeight;
        float virtualAspect = virtualWidth / (float)virtualHeight;
        return virtualAspect <= 0f ? 1f : windowAspect / virtualAspect;
    }

    /// <summary>Ratio of the window aspect to the virtual aspect for a window size.</summary>
    public static float ComputePixelAspectRatio(int windowWidth, int windowHeight)
    {
        return ComputePixelAspectRatio(
            windowWidth,
            windowHeight,
            ComputeVirtualWidth(windowWidth, windowHeight),
            BaseVirtualHeight);
    }

    /// <summary>Clamps a UI scale multiplier to <c>1.0..1.3</c>; non-finite values fall back to <c>1.0</c>.</summary>
    public static float ClampUiScale(float multiplier)
    {
        if (!float.IsFinite(multiplier))
        {
            return MinUiScaleMultiplier;
        }

        return Math.Clamp(multiplier, MinUiScaleMultiplier, MaxUiScaleMultiplier);
    }

    /// <summary>Default UI scale: <c>1.15</c> on 1280x800 and other 16:10 handheld aspect ratios, otherwise <c>1.0</c>.</summary>
    public static float DefaultUiScaleMultiplier(int windowWidth, int windowHeight)
    {
        if (windowWidth == 1280 && windowHeight == 800)
        {
            return HandheldUiScaleMultiplier;
        }

        if (windowWidth <= 0 || windowHeight <= 0)
        {
            return MinUiScaleMultiplier;
        }

        float aspect = windowWidth / (float)windowHeight;
        return aspect > HandheldAspectMin && aspect < HandheldAspectMax
            ? HandheldUiScaleMultiplier
            : MinUiScaleMultiplier;
    }

    /// <summary>Converts a window pixel position to virtual-canvas coordinates, undoing letterboxing and scaling.</summary>
    public static Vector2 ScreenToVirtual(Vector2 screenPosition, int windowWidth, int windowHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0)
        {
            return screenPosition;
        }

        int virtualWidth = ComputeVirtualWidth(windowWidth, windowHeight);
        float scale = GetPresentationScale(windowWidth, windowHeight);
        int destinationWidth = Math.Max(1, (int)MathF.Round(virtualWidth * scale));
        int destinationHeight = Math.Max(1, (int)MathF.Round(BaseVirtualHeight * scale));
        float offsetX = (windowWidth - destinationWidth) * 0.5f;
        float offsetY = (windowHeight - destinationHeight) * 0.5f;

        return new Vector2(
            (screenPosition.X - offsetX) * virtualWidth / destinationWidth,
            (screenPosition.Y - offsetY) * BaseVirtualHeight / destinationHeight);
    }

    /// <summary>
    /// Converts a window pixel position to world coordinates for a camera whose viewport is the virtual canvas.
    /// The UI scale multiplier does not affect world coordinates.
    /// </summary>
    public static Vector2 ScreenToWorld(Vector2 screenPosition, Camera2D camera, int windowWidth, int windowHeight)
    {
        if (camera is null)
        {
            return screenPosition;
        }

        Vector2 virtualPosition = ScreenToVirtual(screenPosition, windowWidth, windowHeight);
        Matrix inverse = Matrix.Invert(camera.GetViewMatrix());
        return Vector2.Transform(virtualPosition, inverse);
    }

    /// <summary>Instance overload that converts using this manager's current window size.</summary>
    public Vector2 ScreenToWorld(Vector2 screenPosition, Camera2D camera)
    {
        return ScreenToWorld(screenPosition, camera, WindowWidth, WindowHeight);
    }

    /// <summary>Converts a window pixel position to virtual-canvas coordinates for this manager's window size.</summary>
    public Vector2 ScreenToVirtual(Vector2 screenPosition)
    {
        return ScreenToVirtual(screenPosition, WindowWidth, WindowHeight);
    }

    public void Dispose()
    {
        _backBuffer?.Dispose();
        _backBuffer = null;
    }

    private void RebuildBackBuffer()
    {
        if (_graphicsDevice is null)
        {
            return;
        }

        _backBuffer?.Dispose();
        _backBuffer = null;
        _backBuffer = new RenderTarget2D(_graphicsDevice, VirtualWidth, BaseVirtualHeight);
    }
}
