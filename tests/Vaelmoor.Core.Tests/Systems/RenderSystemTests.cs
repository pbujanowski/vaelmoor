using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Core.Tests.Systems;

public sealed class RenderSystemTests
{
    [Fact]
    public void DestinationRectangleIsCenteredOnThePosition()
    {
        Rectangle destination = RenderSystem.GetDestinationRectangle(new Vector2(100f, 100f), new Point(64, 64));

        Assert.Equal(new Rectangle(68, 68, 64, 64), destination);
        Assert.Equal(100f, destination.Center.X, 3);
        Assert.Equal(100f, destination.Center.Y, 3);
    }

    [Fact]
    public void DestinationRectangleUsesTheFrameSize()
    {
        Rectangle destination = RenderSystem.GetDestinationRectangle(new Vector2(100f, 50f), new Point(40, 24));

        Assert.Equal(new Rectangle(80, 38, 40, 24), destination);
    }

    [Fact]
    public void DestinationRectangleMatchesTheColliderBoundsOfTheSameSize()
    {
        Vector2 position = new(300f, 200f);
        Rectangle destination = RenderSystem.GetDestinationRectangle(position, new Point(52, 34));
        Rectangle bounds = CollisionSystem.GetWorldBounds(position, new ColliderComponent(52, 34, isSolid: true));

        Assert.Equal(bounds, destination);
    }

    [Fact]
    public void DestinationRectangleFallsBackToTheDefaultFrameSize()
    {
        Rectangle destination = RenderSystem.GetDestinationRectangle(Vector2.Zero, default);

        Assert.Equal(SpriteComponent.DefaultFrameSize.X, destination.Width);
        Assert.Equal(SpriteComponent.DefaultFrameSize.Y, destination.Height);
    }

    [Fact]
    public void FacingPointerFollowsTheNormalizedFacing()
    {
        Vector2 end = RenderSystem.GetFacingPointerEnd(Vector2.Zero, new Vector2(3f, 0f), 10f);

        Assert.Equal(10f, end.X, 3);
        Assert.Equal(0f, end.Y, 3);
    }

    [Fact]
    public void FacingPointerDefaultsToDownForAZeroVector()
    {
        Vector2 end = RenderSystem.GetFacingPointerEnd(Vector2.Zero, Vector2.Zero, 10f);

        Assert.Equal(0f, end.X, 3);
        Assert.Equal(10f, end.Y, 3);
    }

    [Fact]
    public void FacingPointerIsDiagonalForDiagonalFacing()
    {
        Vector2 end = RenderSystem.GetFacingPointerEnd(Vector2.Zero, new Vector2(1f, 1f), 10f);

        Assert.Equal(7.071f, end.X, 3);
        Assert.Equal(7.071f, end.Y, 3);
    }

    [Fact]
    public void GreyboxColorIsStableForTheSameKey()
    {
        Assert.Equal(RenderSystem.GetGreyboxColor("player/vanguard"), RenderSystem.GetGreyboxColor("player/vanguard"));
    }

    [Fact]
    public void GreyboxColorDiffersForDifferentKeys()
    {
        Assert.NotEqual(RenderSystem.GetGreyboxColor("player/vanguard"), RenderSystem.GetGreyboxColor("world/wall"));
    }

    [Fact]
    public void GreyboxColorIsOpaque()
    {
        Assert.Equal(255, RenderSystem.GetGreyboxColor("world/wall").A);
        Assert.Equal(255, RenderSystem.GetGreyboxColor(null).A);
        Assert.Equal(255, RenderSystem.GetGreyboxColor(string.Empty).A);
    }

    [Fact]
    public void GreyboxColorOfAnEmptyKeyIsNeutral()
    {
        Assert.Equal(RenderSystem.GetGreyboxColor(null), RenderSystem.GetGreyboxColor(string.Empty));
    }

    [Fact]
    public void NoFlashWhenNotInWindup()
    {
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: false, time: 0.2f));
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: false, time: 0f));
    }

    [Fact]
    public void WindupFlashAlternatesWhiteAndRed()
    {
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: 0f));
        Assert.NotEqual(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: 0.2f));
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: 0.25f));
    }

    [Fact]
    public void DisplayTintKeepsTheSpriteTintOutsideWindup()
    {
        SpriteComponent sprite = new("player/vanguard", new Point(64, 64), new Color(200, 100, 50));

        Assert.Equal(sprite.Tint, RenderSystem.GetDisplayTint(sprite, isWindup: false, time: 1f));
        Assert.Equal(sprite.Tint, RenderSystem.GetDisplayTint(sprite, isWindup: false, time: 0.2f));
    }

    [Fact]
    public void NegativeTimeCountsAsTheFirstWindupBeat()
    {
        Assert.Equal(Color.White, RenderSystem.GetFlashColor(isWindup: true, time: -1f));
    }

    [Fact]
    public void MultiplyTintMultipliesEveryChannel()
    {
        Color first = new(255, 128, 0, 255);
        Color second = new(128, 255, 0, 255);

        Color result = RenderSystem.MultiplyTint(first, second);

        Assert.Equal(new Color(128, 128, 0, 255), result);
    }

    [Fact]
    public void DisplayTintKeepsASaturatedTintThroughTheWhiteFlash()
    {
        SpriteComponent sprite = new("player/vanguard", new Point(64, 64), new Color(200, 100, 50));

        Assert.Equal(sprite.Tint, RenderSystem.GetDisplayTint(sprite, isWindup: true, time: 0f));
    }

    [Fact]
    public void DisplayTintTurnsRedDuringTheWindupBeat()
    {
        SpriteComponent sprite = new("player/vanguard", new Point(64, 64), Color.White);

        Color tint = RenderSystem.GetDisplayTint(sprite, isWindup: true, time: 0.2f);

        Assert.True(tint.R > tint.G);
        Assert.True(tint.R > tint.B);
    }
}
