using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Core;

public sealed class Camera2DTests
{
    [Fact]
    public void ParameterlessConstructorDefaultsTo1080pAndIntegerTexelZoom()
    {
        Camera2D camera = new();

        Assert.Equal(1920, Camera2D.VirtualWidth);
        Assert.Equal(1080, Camera2D.VirtualHeight);
        Assert.Equal(2f, Camera2D.SourceTexelsPerWorldUnit, 3);
        Assert.Equal(2f, Camera2D.DefaultZoom, 3);
        Assert.Equal(1920, camera.ViewportWidth);
        Assert.Equal(1080, camera.ViewportHeight);
        Assert.Equal(2f, camera.Zoom, 3);
        Assert.Equal(960f, camera.ViewportWidth / camera.Zoom, 2);
        Assert.Equal(540f, camera.ViewportHeight / camera.Zoom, 2);
    }

    [Fact]
    public void DefaultZoomFramesFifteenByEightPointFourTilesAt1080p()
    {
        Camera2D camera = new();

        float visibleTilesX = camera.ViewportWidth / (RenderSystem.WorldTileSize * camera.Zoom);
        float visibleTilesY = camera.ViewportHeight / (RenderSystem.WorldTileSize * camera.Zoom);

        Assert.Equal(15f, visibleTilesX, 3);
        Assert.Equal(8.4375f, visibleTilesY, 3);
    }

    [Fact]
    public void DefaultZoomMapsEverySourceTexelToWholeScreenPixels()
    {
        Camera2D camera = new(1920, 1080);
        float standardTileScreen = RenderSystem.WorldTileSize * camera.Zoom;
        float bossScreen = RenderSystem.BossTexturePixelSize * RenderSystem.TexelWorldSize * camera.Zoom;

        Assert.Equal(128f, standardTileScreen, 3);
        Assert.Equal(256f, bossScreen, 3);
        Assert.Equal(0f, standardTileScreen % 1f, 3);
        Assert.Equal(0f, bossScreen % 1f, 3);
        Assert.Equal(128f, RenderSystem.TexturePixelSize * RenderSystem.TexelWorldSize * camera.Zoom, 3);
    }

    [Fact]
    public void SnapToTexelGridCoincidesWithScreenPixelGridAtDefaultZoom()
    {
        Vector2[] samples =
        {
            new(100.37f, -55.12f),
            new(0.26f, 0.24f),
            new(-3.76f, 7.51f),
            new(64f, 128f),
        };

        foreach (Vector2 sample in samples)
        {
            Vector2 pixelSnapped = Camera2D.SnapToPixelGrid(sample, Camera2D.DefaultZoom);
            Vector2 texelSnapped = RenderSystem.SnapToTexelGrid(sample);

            Assert.Equal(texelSnapped, pixelSnapped);
            Assert.Equal(0f, (pixelSnapped.X * Camera2D.DefaultZoom) - MathF.Round(pixelSnapped.X * Camera2D.DefaultZoom), 3);
            Assert.Equal(0f, (pixelSnapped.Y * Camera2D.DefaultZoom) - MathF.Round(pixelSnapped.Y * Camera2D.DefaultZoom), 3);
        }
    }

    [Fact]
    public void SnappedWorldPositionsProjectToWholePixelsThroughTheViewMatrix()
    {
        Camera2D camera = new(1920, 1080)
        {
            Position = new Vector2(10.37f, -4.81f),
        };
        Matrix view = camera.GetViewMatrix();

        Vector2[] samples =
        {
            new(100.37f, -55.12f),
            new(0.26f, 0.24f),
            new(-3.76f, 7.51f),
        };

        foreach (Vector2 sample in samples)
        {
            Vector2 snapped = Camera2D.SnapToPixelGrid(sample, camera.Zoom);
            Vector2 screen = Vector2.Transform(snapped, view);

            Assert.Equal(MathF.Round(screen.X), screen.X, 3);
            Assert.Equal(MathF.Round(screen.Y), screen.Y, 3);
        }
    }

    [Fact]
    public void ViewMatrixTranslationStaysOnWholePixelsDuringShake()
    {
        Camera2D camera = new(1920, 1080);
        camera.SnapTo(new Vector2(10.37f, -4.81f));
        camera.Shake(8f, 0.5f);

        for (int i = 0; i < 12; i++)
        {
            camera.Follow(new Vector2(100.23f, 40.77f), 1f / 60f);
            camera.UpdateShake(1f / 60f);
            Matrix view = camera.GetViewMatrix();

            Assert.Equal(MathF.Round(view.M41), view.M41, 3);
            Assert.Equal(MathF.Round(view.M42), view.M42, 3);
        }
    }

    [Fact]
    public void SixteenByTenVirtualCanvasKeepsTheSameTileHeight()
    {
        ViewportManager viewport = new(1280, 800);
        Camera2D camera = new(viewport.VirtualWidth, viewport.VirtualHeight);

        Assert.Equal(1728, camera.ViewportWidth);
        Assert.Equal(1080, camera.ViewportHeight);
        Assert.Equal(13.5f, camera.ViewportWidth / (RenderSystem.WorldTileSize * camera.Zoom), 3);
        Assert.Equal(8.4375f, camera.ViewportHeight / (RenderSystem.WorldTileSize * camera.Zoom), 3);
        Assert.Equal(1280f / 1728f, ViewportManager.GetPresentationScale(1280, 800), 4);
    }

    [Fact]
    public void SteadyStateCameraUpdateAndSnappingDoNotAllocate()
    {
        Camera2D camera = new(1920, 1080);
        camera.SnapTo(new Vector2(10.3f, 4.7f));
        camera.Shake(4f, 0.5f);
        Vector2 position = new(42.123f, 19.987f);

        for (int i = 0; i < 20; i++)
        {
            camera.Follow(new Vector2(24.5f, -8.25f), 1f / 60f);
            camera.UpdateShake(1f / 60f);
            _ = camera.GetSnappedPosition();
            _ = camera.GetViewMatrix();
            _ = Camera2D.SnapToPixelGrid(position, camera.Zoom);
            _ = RenderSystem.SnapToTexelGrid(position);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            camera.Follow(new Vector2(24.5f, -8.25f), 1f / 60f);
            camera.UpdateShake(1f / 60f);
            _ = camera.GetSnappedPosition();
            _ = camera.GetViewMatrix();
            _ = Camera2D.SnapToPixelGrid(position, camera.Zoom);
            _ = RenderSystem.SnapToTexelGrid(position);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void ConstructorRejectsNonPositiveViewport()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Camera2D(0, 720));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Camera2D(1280, 0));
    }

    [Fact]
    public void SetViewportRejectsNonPositiveSize()
    {
        Camera2D camera = new(1280, 720);

        Assert.Throws<ArgumentOutOfRangeException>(() => camera.SetViewport(0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.SetViewport(10, -1));
    }

    [Fact]
    public void SetViewportUpdatesTheViewSize()
    {
        Camera2D camera = new(1280, 720);

        camera.SetViewport(800, 600);

        Assert.Equal(800, camera.ViewportWidth);
        Assert.Equal(600, camera.ViewportHeight);
        Assert.Equal(new Vector2(400f, 300f), camera.ViewportCenter);
    }

    [Fact]
    public void ViewMatrixCentersTheCameraPosition()
    {
        Camera2D camera = new(800, 600)
        {
            Position = new Vector2(100f, 200f),
        };

        Vector2 screen = Vector2.Transform(camera.Position, camera.GetViewMatrix());

        Assert.Equal(400f, screen.X, 3);
        Assert.Equal(300f, screen.Y, 3);
    }

    [Fact]
    public void ViewMatrixScalesAroundTheViewportCenter()
    {
        Camera2D camera = new(800, 600)
        {
            Position = new Vector2(100f, 200f),
            Zoom = 2f,
        };

        Vector2 screen = Vector2.Transform(new Vector2(110f, 200f), camera.GetViewMatrix());

        Assert.Equal(420f, screen.X, 3);
        Assert.Equal(300f, screen.Y, 3);
    }

    [Fact]
    public void SnapToPlacesTheCameraImmediately()
    {
        Camera2D camera = new(800, 600);

        camera.SnapTo(new Vector2(50f, 70f));

        Assert.Equal(new Vector2(50f, 70f), camera.Position);
    }

    [Fact]
    public void FollowSmoothsTowardTheTarget()
    {
        Camera2D camera = new(800, 600);
        camera.SnapTo(Vector2.Zero);

        camera.Follow(new Vector2(100f, 0f), 1f / 60f);

        Assert.True(camera.Position.X > 0f);
        Assert.True(camera.Position.X < 100f);
    }

    [Fact]
    public void FollowConvergesOnTheTarget()
    {
        Camera2D camera = new(800, 600);
        camera.SnapTo(Vector2.Zero);

        for (int i = 0; i < 120; i++)
        {
            camera.Follow(new Vector2(100f, 60f), 1f / 60f);
        }

        Assert.Equal(100f, camera.Position.X, 1);
        Assert.Equal(60f, camera.Position.Y, 1);
    }

    [Fact]
    public void FollowIsFrameRateIndependent()
    {
        Camera2D singleStep = new(800, 600);
        Camera2D twoSteps = new(800, 600);
        singleStep.SnapTo(Vector2.Zero);
        twoSteps.SnapTo(Vector2.Zero);

        singleStep.Follow(new Vector2(100f, 0f), 0.1f);
        twoSteps.Follow(new Vector2(100f, 0f), 0.05f);
        twoSteps.Follow(new Vector2(100f, 0f), 0.05f);

        Assert.Equal(singleStep.Position.X, twoSteps.Position.X, 2);
    }

    [Fact]
    public void FollowWithZeroSmoothingSnapsToTheTarget()
    {
        Camera2D camera = new(800, 600)
        {
            Smoothing = 0f,
        };

        camera.Follow(new Vector2(30f, 40f), 1f / 60f);

        Assert.Equal(new Vector2(30f, 40f), camera.Position);
    }

    [Fact]
    public void FollowWithNonPositiveDeltaTimeDoesNotMove()
    {
        Camera2D camera = new(800, 600);
        camera.SnapTo(new Vector2(10f, 10f));

        camera.Follow(new Vector2(100f, 100f), -1f);

        Assert.Equal(new Vector2(10f, 10f), camera.Position);
    }

    [Fact]
    public void ShakeStartsOffsetFreeThenDisplaces()
    {
        Camera2D camera = new(800, 600);

        camera.Shake(10f, 0.5f);

        Assert.True(camera.IsShaking);
        Assert.Equal(Vector2.Zero, camera.ShakeOffset);

        camera.UpdateShake(0.1f);

        Assert.NotEqual(Vector2.Zero, camera.ShakeOffset);
        Assert.True(camera.ShakeOffset.Length() <= 10f);
    }

    [Fact]
    public void ShakeOffsetFeedsTheViewMatrix()
    {
        Camera2D camera = new(100, 100);

        camera.Shake(8f, 0.5f);
        camera.UpdateShake(0.25f);
        Vector2 screen = Vector2.Transform(Vector2.Zero, camera.GetViewMatrix());

        Assert.NotEqual(new Vector2(50f, 50f), screen);
    }

    [Fact]
    public void ShakeEndsAfterItsDuration()
    {
        Camera2D camera = new(800, 600);

        camera.Shake(10f, 0.5f);
        camera.UpdateShake(0.2f);
        camera.UpdateShake(0.4f);

        Assert.False(camera.IsShaking);
        Assert.Equal(Vector2.Zero, camera.ShakeOffset);
        Assert.Equal(new Vector2(400f, 300f), Vector2.Transform(camera.Position, camera.GetViewMatrix()));
    }

    [Fact]
    public void ZeroDurationShakeNeverDisplaces()
    {
        Camera2D camera = new(800, 600);

        camera.Shake(10f, 0f);
        camera.UpdateShake(0.1f);

        Assert.False(camera.IsShaking);
        Assert.Equal(Vector2.Zero, camera.ShakeOffset);
    }

    [Fact]
    public void ShakeRejectsNegativeIntensity()
    {
        Camera2D camera = new(800, 600);

        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Shake(-1f, 0.5f));
    }

    [Fact]
    public void LockedCameraDoesNotFollowOrShake()
    {
        Camera2D camera = new(800, 600);
        camera.SnapTo(Vector2.Zero);
        camera.Shake(10f, 0.5f);
        camera.UpdateShake(0.1f);
        Assert.True(camera.IsShaking);

        camera.IsLocked = true;

        Assert.False(camera.IsShaking);
        Assert.Equal(Vector2.Zero, camera.ShakeOffset);

        Vector2 before = camera.Position;
        camera.Follow(new Vector2(100f, 60f), 1f / 60f);
        camera.Shake(5f, 0.25f);
        camera.SnapTo(new Vector2(50f, 70f));

        Assert.Equal(before, camera.Position);
        Assert.False(camera.IsShaking);
    }

    [Fact]
    public void UnlockedCameraResumesTracking()
    {
        Camera2D camera = new(800, 600);
        camera.SnapTo(Vector2.Zero);
        camera.IsLocked = true;
        camera.Follow(new Vector2(100f, 0f), 1f / 60f);
        Assert.Equal(Vector2.Zero, camera.Position);

        camera.IsLocked = false;
        camera.Follow(new Vector2(100f, 0f), 1f / 60f);

        Assert.True(camera.Position.X > 0f);
        Assert.True(camera.Position.X < 100f);
    }
}
