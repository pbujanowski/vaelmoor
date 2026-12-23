using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Vaelmoor.UI;

/// <summary>Start and length of one wrapped line inside an existing string (T14.5).</summary>
public readonly struct TextLineSlice
{
    public TextLineSlice(int start, int length)
    {
        Start = start;
        Length = length;
    }

    /// <summary>Index of the first character of the line in the source string.</summary>
    public int Start { get; }

    /// <summary>Number of characters in the line.</summary>
    public int Length { get; }
}

/// <summary>
/// Shared zero-allocation text wrapping, scroll clamping and scissor clipping helpers for the HUD and overlays
/// (T14.5). Wrapping works on slices of the existing localized string, so no <c>string[]</c> or <c>Substring</c>
/// instances are created per frame.
/// </summary>
public static class UiTextLayout
{
    /// <summary>Largest number of lines one <see cref="DrawWrapped"/> call can draw.</summary>
    public const int MaxWrappedLines = 128;

    private static readonly RasterizerState _scissorRasterizerState = new()
    {
        CullMode = CullMode.None,
        ScissorTestEnable = true,
    };

    /// <summary>Shared rasterizer state with scissor testing enabled for clipped text panes.</summary>
    public static RasterizerState ScissorRasterizerState => _scissorRasterizerState;

    /// <summary>Pixel width of one glyph at <paramref name="scale"/>.</summary>
    public static int GlyphAdvance(float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0f)
        {
            return 0;
        }

        return (int)MathF.Round(HudRenderer.GlyphAdvance * scale);
    }

    /// <summary>Pixel width of a run of <paramref name="length"/> glyphs at <paramref name="scale"/>.</summary>
    public static int MeasureLineWidth(int length, float scale = 1f)
    {
        if (length <= 0 || !float.IsFinite(scale) || scale <= 0f)
        {
            return 0;
        }

        float advance = (HudRenderer.GlyphWidth + HudRenderer.GlyphSpacing) * HudRenderer.TextScale * scale;
        float spacing = HudRenderer.GlyphSpacing * HudRenderer.TextScale * scale;
        return (int)MathF.Round((length * advance) - spacing);
    }

    /// <summary>Pixel width of one wrapped line slice at <paramref name="scale"/>.</summary>
    public static int MeasureLineWidth(in TextLineSlice line, float scale = 1f)
    {
        return MeasureLineWidth(line.Length, scale);
    }

    /// <summary>
    /// Wraps <paramref name="text"/> into slices no wider than <paramref name="maxWidth"/> at <paramref name="scale"/>.
    /// Breaks at spaces, hard-breaks words that are longer than a full line, and trims leading/trailing spaces.
    /// Returns the total number of lines; only the first <c>outputLines.Length</c> slices are written, so callers
    /// can pass an empty span to count lines without storing them. Never allocates.
    /// </summary>
    public static int WrapText(string? text, float maxWidth, float scale, Span<TextLineSlice> outputLines)
    {
        if (string.IsNullOrEmpty(text) || !float.IsFinite(maxWidth) || maxWidth <= 0f
            || !float.IsFinite(scale) || scale <= 0f)
        {
            return 0;
        }

        float advance = (HudRenderer.GlyphWidth + HudRenderer.GlyphSpacing) * HudRenderer.TextScale * scale;
        float spacing = HudRenderer.GlyphSpacing * HudRenderer.TextScale * scale;
        int maxChars = (int)MathF.Floor((maxWidth + spacing) / advance);

        if (maxChars < 1)
        {
            maxChars = 1;
        }

        int length = text.Length;
        int position = 0;
        int written = 0;

        while (position < length)
        {
            while (position < length && (text[position] == '\r' || text[position] == '\n'))
            {
                position++;
            }

            if (position >= length)
            {
                break;
            }

            int lineStart = position;
            int cursor = position;
            int breakAt = -1;

            while (cursor < length && text[cursor] != '\r' && text[cursor] != '\n')
            {
                if (cursor - lineStart >= maxChars)
                {
                    break;
                }

                if (text[cursor] == ' ' || text[cursor] == '\t')
                {
                    if (cursor > lineStart)
                    {
                        breakAt = cursor;
                    }
                }

                cursor++;
            }

            int lineEnd;

            if (cursor < length && text[cursor] != '\r' && text[cursor] != '\n')
            {
                lineEnd = breakAt > lineStart ? breakAt : cursor;
            }
            else
            {
                lineEnd = cursor;
            }

            int trimmedEnd = lineEnd;

            while (trimmedEnd > lineStart && (text[trimmedEnd - 1] == ' ' || text[trimmedEnd - 1] == '\t'))
            {
                trimmedEnd--;
            }

            if (written < outputLines.Length)
            {
                outputLines[written] = new TextLineSlice(lineStart, trimmedEnd - lineStart);
            }

            written++;
            position = lineEnd;

            while (position < length && (text[position] == ' ' || text[position] == '\t'))
            {
                position++;
            }
        }

        return written;
    }

    /// <summary>Largest valid scroll offset in pixels for a content block inside a viewport of the given height.</summary>
    public static int MaxScrollOffset(int contentHeight, int viewportHeight)
    {
        return Math.Max(0, contentHeight - Math.Max(viewportHeight, 0));
    }

    /// <summary>Clamps a pixel scroll offset into <c>0..MaxScrollOffset</c>.</summary>
    public static int ClampScroll(int scrollOffset, int contentHeight, int viewportHeight)
    {
        int max = MaxScrollOffset(contentHeight, viewportHeight);
        return Math.Clamp(Math.Max(scrollOffset, 0), 0, max);
    }

    /// <summary>
    /// Scissor rectangle in render-target pixels for a panel given in UI-layout units, clamped to the target
    /// <paramref name="viewport"/>. Returns an empty rectangle for degenerate input.
    /// </summary>
    public static Rectangle GetScissorRectangle(Rectangle panel, float scale, Point viewport)
    {
        if (panel.Width <= 0 || panel.Height <= 0 || viewport.X <= 0 || viewport.Y <= 0
            || !float.IsFinite(scale) || scale <= 0f)
        {
            return Rectangle.Empty;
        }

        int left = (int)MathF.Floor(panel.Left * scale);
        int top = (int)MathF.Floor(panel.Top * scale);
        int right = (int)MathF.Ceiling(panel.Right * scale);
        int bottom = (int)MathF.Ceiling(panel.Bottom * scale);
        Rectangle scaled = new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        return Rectangle.Intersect(scaled, new Rectangle(0, 0, viewport.X, viewport.Y));
    }

    /// <summary>
    /// Draws wrapped text starting at <paramref name="y"/> inside a pane of <paramref name="maxWidth"/>. When
    /// <paramref name="maxVisibleLines"/> is greater than zero the text is scrolled by
    /// <paramref name="scrollOffset"/> in pixels and clipped to the visible line window. Never allocates.
    /// </summary>
    public static int DrawWrapped(
        SpriteBatch spriteBatch,
        Texture2D pixel,
        string? text,
        int x,
        int y,
        int maxWidth,
        int lineHeight,
        int maxVisibleLines,
        int scrollOffset,
        Color color,
        float scale = 1f)
    {
        ArgumentNullException.ThrowIfNull(spriteBatch);
        ArgumentNullException.ThrowIfNull(pixel);

        if (string.IsNullOrEmpty(text) || maxWidth <= 0 || lineHeight <= 0)
        {
            return 0;
        }

        Span<TextLineSlice> lines = stackalloc TextLineSlice[MaxWrappedLines];
        int count = WrapText(text, maxWidth, scale, lines);
        int stored = Math.Min(count, lines.Length);
        int firstLine = lineHeight > 0 ? Math.Max(scrollOffset, 0) / lineHeight : 0;
        int lastLine = maxVisibleLines > 0 ? Math.Min(stored, firstLine + maxVisibleLines) : stored;
        int drawY = y - (firstLine * lineHeight) + (Math.Max(scrollOffset, 0) % lineHeight);

        for (int i = firstLine; i < lastLine; i++)
        {
            TextLineSlice line = lines[i];
            HudRenderer.DrawOverlayText(spriteBatch, pixel, text, line.Start, line.Length, x, drawY, color);
            drawY += lineHeight;
        }

        return count;
    }
}
