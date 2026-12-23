using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.UI;

public sealed class WindowSizingTests
{
    [Fact]
    public void WindowKeepsThe1080pSizeOnALargerDisplay()
    {
        Assert.Equal(new Point(1920, 1080), VaelmoorGame.FitToDisplay(1920, 1080, 2560, 1440));
    }

    [Fact]
    public void WindowShrinksOnA1080pDisplaySoTheBottomFitsBelowTheTitleBarAndTaskbar()
    {
        Point size = VaelmoorGame.FitToDisplay(1920, 1080, 1920, 1080);

        Assert.Equal(1920, size.X);
        Assert.True(size.Y <= 1080 - 100);
    }

    [Fact]
    public void WindowShrinksOnASmallerDisplay()
    {
        Assert.Equal(new Point(1280, 620), VaelmoorGame.FitToDisplay(1920, 1080, 1280, 720));
    }

    [Fact]
    public void UnknownDisplaySizeKeepsTheDesiredSize()
    {
        Assert.Equal(new Point(1920, 1080), VaelmoorGame.FitToDisplay(1920, 1080, 0, 0));
    }

    [Fact]
    public void ViewportCanvasStaysFullHeightWithAspectAwareWidthOn16By9And16By10()
    {
        ViewportManager wide = new(1920, 1080);
        ViewportManager handheld = new(1280, 800);

        Assert.Equal(1920, wide.VirtualWidth);
        Assert.Equal(1080, wide.VirtualHeight);
        Assert.Equal(new Point(1920, 1080), ViewportManager.GetVirtualSize(1920, 1080));
        Assert.Equal(1728, handheld.VirtualWidth);
        Assert.Equal(1080, handheld.VirtualHeight);
        Assert.Equal(new Point(1728, 1080), ViewportManager.GetVirtualSize(1280, 800));
    }

    [Fact]
    public void PresentationScaleIsIntegralAt1080pAnd4KWithCrisp16By10Fallback()
    {
        Assert.Equal(1f, ViewportManager.GetPresentationScale(1920, 1080), 3);
        Assert.Equal(2f, ViewportManager.GetPresentationScale(3840, 2160), 3);
        Assert.Equal(1280f / 1728f, ViewportManager.GetPresentationScale(1280, 800), 4);
        Assert.Equal(new Rectangle(0, 0, 3840, 2160), new ViewportManager(3840, 2160).PresentDestination);
        Assert.Equal(new Rectangle(0, 0, 1280, 800), new ViewportManager(1280, 800).PresentDestination);
        Assert.Equal(SamplerState.PointClamp, ViewportManager.BackBufferSampler);

        ViewportManager viewport = new(1280, 800);
        Camera2D camera = new(viewport.VirtualWidth, viewport.VirtualHeight);

        Assert.Equal(13.5f, viewport.VirtualWidth / (RenderSystem.WorldTileSize * camera.Zoom), 3);
        Assert.Equal(8.4375f, viewport.VirtualHeight / (RenderSystem.WorldTileSize * camera.Zoom), 3);
    }
}
