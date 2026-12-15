using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// Draw data for one entity. <see cref="TextureKey"/> maps to an asset; when the asset is missing,
/// <see cref="Systems.RenderSystem"/> draws a greybox silhouette instead. Pure data.
/// </summary>
public struct SpriteComponent
{
    /// <summary>World-space default frame size: 64x64 world units (T7.1). Raw textures are 128x128 px at 2x density; physics stays 64u.</summary>
    public static readonly Point DefaultFrameSize = new(64, 64);

    /// <summary>Asset key looked up by the renderer, for example <c>player/vanguard</c>.</summary>
    public string TextureKey;

    /// <summary>Color multiplied over the sprite; greybox fallbacks use it as well.</summary>
    public Color Tint;

    /// <summary>Frame size in pixels. Sprites are anchored at their geometric center (center-origin rule).</summary>
    public Point FrameSize;

    /// <summary>Mirrors the sprite horizontally when the entity faces left.</summary>
    public bool FlipX;

    public SpriteComponent()
    {
        TextureKey = string.Empty;
        Tint = Color.White;
        FrameSize = DefaultFrameSize;
        FlipX = false;
    }

    public SpriteComponent(string textureKey)
        : this()
    {
        TextureKey = textureKey ?? string.Empty;
    }

    public SpriteComponent(string textureKey, Point frameSize, Color tint, bool flipX = false)
    {
        TextureKey = textureKey ?? string.Empty;
        Tint = tint;
        FrameSize = frameSize.X > 0 && frameSize.Y > 0 ? frameSize : DefaultFrameSize;
        FlipX = flipX;
    }
}
