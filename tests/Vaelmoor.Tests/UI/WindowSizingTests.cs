using Microsoft.Xna.Framework;

using Vaelmoor;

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
}
