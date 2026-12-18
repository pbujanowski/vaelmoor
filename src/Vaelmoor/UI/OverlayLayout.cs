using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>
/// Shared layout helpers for the menu overlays (T8.6): resolves the UI-layout viewport the overlays draw in.
/// Every method is allocation free.
/// </summary>
internal static class OverlayLayout
{
    private static readonly Point _defaultViewport = new(1280, 720);

    /// <summary>Resolves the layout size (virtual canvas divided by the UI scale) and the active UI scale.</summary>
    public static void ResolveViewport(GraphicsDevice? graphicsDevice, ViewportManager? viewportManager, out Point viewport, out float scale)
    {
        if (viewportManager is not null)
        {
            scale = viewportManager.UiScaleMultiplier;
            viewport = viewportManager.UiLayoutSize;
            return;
        }

        if (graphicsDevice is not null)
        {
            Viewport current = graphicsDevice.Viewport;
            scale = HudRenderer.GetViewportScale(current.Width, current.Height);
            Point virtualViewport = HudRenderer.GetVirtualViewportSize(current.Width, current.Height);
            viewport = new Point(
                Math.Max(1, (int)MathF.Round(virtualViewport.X / scale)),
                Math.Max(1, (int)MathF.Round(virtualViewport.Y / scale)));
            return;
        }

        scale = 1f;
        viewport = _defaultViewport;
    }
}
