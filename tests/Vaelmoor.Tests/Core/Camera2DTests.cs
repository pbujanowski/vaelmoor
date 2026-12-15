using Microsoft.Xna.Framework;

using Vaelmoor;

using Xunit;

namespace Vaelmoor.Tests.Core;

public sealed class Camera2DTests
{
    [Fact]
    public void ParameterlessConstructorDefaultsTo1080pAndOnePointFiveZoom()
    {
        Camera2D camera = new();

        Assert.Equal(1920, Camera2D.VirtualWidth);
        Assert.Equal(1080, Camera2D.VirtualHeight);
        Assert.Equal(1.5f, Camera2D.DefaultZoom, 3);
        Assert.Equal(1920, camera.ViewportWidth);
        Assert.Equal(1080, camera.ViewportHeight);
        Assert.Equal(1.5f, camera.Zoom, 3);
        Assert.Equal(1280f, camera.ViewportWidth / camera.Zoom, 2);
        Assert.Equal(720f, camera.ViewportHeight / camera.Zoom, 2);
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
}
