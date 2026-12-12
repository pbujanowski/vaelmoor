using Microsoft.Xna.Framework;

using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Core.Tests.Components;

public sealed class SpriteComponentTests
{
    [Fact]
    public void DefaultConstructorUsesTheStandardFrameSize()
    {
        SpriteComponent sprite = new();

        Assert.Equal(string.Empty, sprite.TextureKey);
        Assert.Equal(Color.White, sprite.Tint);
        Assert.Equal(new Point(64, 64), sprite.FrameSize);
        Assert.False(sprite.FlipX);
    }

    [Fact]
    public void TextureKeyConstructorKeepsTheDefaults()
    {
        SpriteComponent sprite = new("player/vanguard");

        Assert.Equal("player/vanguard", sprite.TextureKey);
        Assert.Equal(SpriteComponent.DefaultFrameSize, sprite.FrameSize);
        Assert.Equal(Color.White, sprite.Tint);
    }

    [Fact]
    public void NullTextureKeyBecomesEmpty()
    {
        SpriteComponent sprite = new(null!);

        Assert.Equal(string.Empty, sprite.TextureKey);
    }

    [Fact]
    public void FullConstructorStoresEveryValue()
    {
        Color tint = new(10, 20, 30);

        SpriteComponent sprite = new("enemy/beast", new Point(32, 48), tint, flipX: true);

        Assert.Equal("enemy/beast", sprite.TextureKey);
        Assert.Equal(new Point(32, 48), sprite.FrameSize);
        Assert.Equal(tint, sprite.Tint);
        Assert.True(sprite.FlipX);
    }

    [Fact]
    public void EmptyFrameSizeFallsBackToTheDefault()
    {
        SpriteComponent sprite = new("enemy/beast", default, Color.White);

        Assert.Equal(SpriteComponent.DefaultFrameSize, sprite.FrameSize);
    }

    [Fact]
    public void ActionStateDefaultsToNoAction()
    {
        ActionStateComponent state = default;

        Assert.Equal(ActionPhase.None, state.Phase);
    }

    [Fact]
    public void ActionStateStoresThePhase()
    {
        ActionStateComponent state = new(ActionPhase.Windup);

        Assert.Equal(ActionPhase.Windup, state.Phase);
    }
}
