using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Models;

using Xunit;

namespace Vaelmoor.Tests.Core;

public sealed class ViewportManagerTests
{
    [Fact]
    public void SixteenByNineResolvesToThe1920x1080VirtualCanvas()
    {
        ViewportManager viewport = new(1920, 1080);

        Assert.Equal(Microsoft.Xna.Framework.Graphics.SamplerState.PointClamp, ViewportManager.BackBufferSampler);
        Assert.Equal(1920, viewport.VirtualWidth);
        Assert.Equal(1080, viewport.VirtualHeight);
        Assert.Equal(1f, viewport.PixelAspectRatio, 3);
        Assert.Equal(new Point(1920, 1080), ViewportManager.GetVirtualSize(1920, 1080));
    }

    [Fact]
    public void SixteenByTenSteamDeckResolvesTo1728x1080WithSquarePixels()
    {
        ViewportManager viewport = new(1280, 800);

        Assert.Equal(1728, viewport.VirtualWidth);
        Assert.Equal(1080, viewport.VirtualHeight);
        Assert.Equal(1f, viewport.PixelAspectRatio, 3);
        Assert.Equal(1.15f, viewport.UiScaleMultiplier, 3);
        Assert.Equal(new Rectangle(0, 0, 1280, 800), viewport.PresentDestination);
    }

    [Theory]
    [InlineData(1280, 720, 1920)]
    [InlineData(1920, 1080, 1920)]
    [InlineData(2560, 1440, 1920)]
    [InlineData(1280, 800, 1728)]
    [InlineData(1440, 900, 1728)]
    [InlineData(3440, 1440, 2560)]
    [InlineData(1024, 768, 1440)]
    public void VirtualWidthFollowsTheWindowAspectAndClamps(int width, int height, int expectedWidth)
    {
        Assert.Equal(expectedWidth, ViewportManager.ComputeVirtualWidth(width, height));
        Assert.Equal(1080, ViewportManager.GetVirtualSize(width, height).Y);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1920, 1080)]
    [InlineData(1920, 0)]
    public void DegenerateWindowSizesFallBackToThe1080pCanvas(int width, int height)
    {
        ViewportManager viewport = new(width, height);

        Assert.Equal(1920, viewport.VirtualWidth);
        Assert.Equal(1080, viewport.VirtualHeight);
        Assert.Equal(new Rectangle(0, 0, 1920, 1080), viewport.PresentDestination);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0d)]
    [InlineData(-1.6d)]
    public void InvalidAspectRatioFallsBackToSixteenByNine(double aspect)
    {
        Assert.Equal(1920, ViewportManager.ComputeVirtualWidth(aspect));
    }

    [Fact]
    public void UltrawidePresentationIsLetterboxedWithoutDistortion()
    {
        ViewportManager viewport = new(3440, 1440);

        Rectangle destination = viewport.PresentDestination;

        Assert.Equal(2560, viewport.VirtualWidth);
        Assert.True(destination.Width <= 3440);
        Assert.Equal(1440, destination.Height);
        Assert.Equal((3440 - destination.Width) / 2, destination.X);
        Assert.Equal(2560f / 1080f, destination.Width / (float)destination.Height, 2);
    }

    [Fact]
    public void UiScaleDefaultsTo115OnHandheldAspectsOnly()
    {
        Assert.Equal(1.15f, ViewportManager.DefaultUiScaleMultiplier(1280, 800), 3);
        Assert.Equal(1.15f, ViewportManager.DefaultUiScaleMultiplier(1440, 900), 3);
        Assert.Equal(1f, ViewportManager.DefaultUiScaleMultiplier(1920, 1080), 3);
        Assert.Equal(1f, ViewportManager.DefaultUiScaleMultiplier(2560, 1080), 3);
        Assert.Equal(1f, ViewportManager.DefaultUiScaleMultiplier(0, 0), 3);
    }

    [Theory]
    [InlineData(0.5f, 1.0f)]
    [InlineData(1.15f, 1.15f)]
    [InlineData(1.3f, 1.3f)]
    [InlineData(2.5f, 1.3f)]
    [InlineData(float.NaN, 1.0f)]
    public void UiScaleMultiplierIsClamped(float input, float expected)
    {
        ViewportManager viewport = new(1920, 1080)
        {
            UiScaleMultiplier = input,
        };

        Assert.Equal(expected, viewport.UiScaleMultiplier, 3);
    }

    [Fact]
    public void ResizeRebuildsTheVirtualCanvasAndKeepsTheUiScale()
    {
        ViewportManager viewport = new(1920, 1080)
        {
            UiScaleMultiplier = 1.2f,
        };

        viewport.Resize(1280, 800);

        Assert.Equal(1728, viewport.VirtualWidth);
        Assert.Equal(1080, viewport.VirtualHeight);
        Assert.Equal(1f, viewport.PixelAspectRatio, 3);
        Assert.Equal(1.2f, viewport.UiScaleMultiplier, 3);
    }

    [Fact]
    public void UiLayoutSizeDividesTheVirtualCanvasByTheScale()
    {
        ViewportManager viewport = new(1280, 800)
        {
            UiScaleMultiplier = 1.15f,
        };

        Point layout = viewport.UiLayoutSize;

        Assert.Equal(1503, layout.X);
        Assert.Equal(939, layout.Y);
        Assert.True(layout.X * 1.15f >= viewport.VirtualWidth - 2f);
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 800)]
    [InlineData(1280, 720)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    public void ScreenCenterMapsToTheCameraPosition(int width, int height)
    {
        ViewportManager viewport = new(width, height);
        Camera2D camera = new(viewport.VirtualWidth, viewport.VirtualHeight);
        camera.SnapTo(new Vector2(400f, -250f));

        Vector2 world = viewport.ScreenToWorld(new Vector2(width * 0.5f, height * 0.5f), camera);

        Assert.Equal(400f, world.X, 1);
        Assert.Equal(-250f, world.Y, 1);
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 800)]
    [InlineData(3440, 1440)]
    public void ScreenToWorldMatchesTheCameraTransformAtAnyPosition(int width, int height)
    {
        ViewportManager viewport = new(width, height);
        Camera2D camera = new(viewport.VirtualWidth, viewport.VirtualHeight);
        camera.SnapTo(new Vector2(120f, 80f));
        Vector2 worldPoint = new(340f, -110f);
        Vector2 virtualPoint = Vector2.Transform(worldPoint, camera.GetViewMatrix());
        Rectangle destination = viewport.PresentDestination;
        Vector2 screen = new(
            destination.X + (virtualPoint.X * destination.Width / viewport.VirtualWidth),
            destination.Y + (virtualPoint.Y * destination.Height / viewport.VirtualHeight));

        Vector2 roundTrip = ViewportManager.ScreenToWorld(screen, camera, width, height);

        // Letterboxed destinations use whole pixels, so allow half a world pixel of rounding on ultrawide windows.
        Assert.Equal(worldPoint.X, roundTrip.X, 0);
        Assert.Equal(worldPoint.Y, roundTrip.Y, 0);
    }

    [Fact]
    public void ScreenToWorldIgnoresTheUiScaleMultiplier()
    {
        ViewportManager smallUi = new(1280, 800) { UiScaleMultiplier = 1.0f };
        ViewportManager largeUi = new(1280, 800) { UiScaleMultiplier = 1.3f };
        Camera2D camera = new(smallUi.VirtualWidth, smallUi.VirtualHeight);
        camera.SnapTo(new Vector2(50f, 60f));
        Vector2 screen = new(1280f * 0.5f, 800f * 0.5f);

        Vector2 withSmallUi = smallUi.ScreenToWorld(screen, camera);
        Vector2 withLargeUi = largeUi.ScreenToWorld(screen, camera);

        Assert.Equal(new Vector2(50f, 60f), withSmallUi);
        Assert.Equal(withSmallUi, withLargeUi);
    }

    [Fact]
    public void ScreenToWorldWithoutACameraReturnsTheInput()
    {
        Vector2 screen = new(10f, 20f);

        Assert.Equal(screen, ViewportManager.ScreenToWorld(screen, null!, 1920, 1080));
    }

    [Fact]
    public void GameSettingsDefaultTo1080pWindowedWithVsync()
    {
        GameSettings settings = new();

        Assert.Equal(DisplayMode.Windowed, settings.DisplayMode);
        Assert.Equal("1920x1080", settings.WindowResolution);
        Assert.Equal(new Point(1920, 1080), settings.Resolution);
        Assert.True(settings.VSyncEnabled);
        Assert.Equal(1f, settings.UiScaleMultiplier, 3);
        Assert.Equal(1.15f, GameSettings.ForResolution(1280, 800).UiScaleMultiplier, 3);
    }

    [Fact]
    public void GameSettingsClampUiScaleAndRecoverFromBadResolution()
    {
        GameSettings settings = new()
        {
            UiScaleMultiplier = 9f,
            WindowResolution = "not-a-size",
        };

        Assert.Equal(1.3f, settings.UiScaleMultiplier, 3);
        Assert.Equal(new Point(1920, 1080), settings.Resolution);

        settings.UiScaleMultiplier = 0.2f;
        Assert.Equal(1f, settings.UiScaleMultiplier, 3);
    }

    [Fact]
    public void GameSettingsRoundTripThroughSettingsJson()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-settings-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "settings.json");

        try
        {
            GameSettings original = new()
            {
                DisplayMode = DisplayMode.BorderlessFullscreen,
                WindowResolution = "1280x800",
                VSyncEnabled = false,
                UiScaleMultiplier = 1.15f,
            };

            original.Save(path);
            GameSettings loaded = GameSettings.Load(path);

            Assert.Equal(DisplayMode.BorderlessFullscreen, loaded.DisplayMode);
            Assert.Equal("1280x800", loaded.WindowResolution);
            Assert.False(loaded.VSyncEnabled);
            Assert.Equal(1.15f, loaded.UiScaleMultiplier, 3);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void MissingOrBrokenSettingsFileFallsBackToDefaults()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-settings-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "settings.json");

        try
        {
            Assert.Equal(1920, GameSettings.Load(path).Resolution.X);

            Directory.CreateDirectory(directory);
            File.WriteAllText(path, "{ this is not json");

            GameSettings fallback = GameSettings.Load(path);
            Assert.Equal(new Point(1920, 1080), fallback.Resolution);
            Assert.True(fallback.VSyncEnabled);
            Assert.Equal(DisplayMode.Windowed, fallback.DisplayMode);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void CameraParameterlessConstructorMatchesTheViewportVirtualCanvas()
    {
        Camera2D camera = new();
        Point virtualCanvas = ViewportManager.GetVirtualSize(1920, 1080);

        Assert.Equal(virtualCanvas.X, camera.ViewportWidth);
        Assert.Equal(virtualCanvas.Y, camera.ViewportHeight);
    }

    [Fact]
    public void CameraTranslationIsSnappedToWholePixels()
    {
        Camera2D camera = new(1920, 1080);
        camera.Position = new Vector2(10.37f, -4.62f);

        Matrix view = camera.GetViewMatrix();

        Assert.Equal(MathF.Round(view.M41), view.M41);
        Assert.Equal(MathF.Round(view.M42), view.M42);
    }
}
