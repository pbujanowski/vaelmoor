using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>
/// Text-only bestiary overlay (T8.4), opened with the <see cref="InputService.BestiaryKey"/> key. It shows the
/// discovered archetypes on the left and a wrapped, scrollable detail pane on the right (T14.5) with lore, light
/// hint and the tier 3 bonus. Drawing needs a graphics device; the toggle and selection logic also work headless.
/// </summary>
public sealed class BestiaryOverlay : IDisposable
{
    public const int MaxVisibleRows = 8;
    public const int PanelWidth = 880;
    public const int PanelPadding = 16;
    public const int ListWidth = 280;
    public const int DetailGap = 16;

    private const int BorderThickness = 2;
    private const float SelectionRepeatDelay = 0.25f;

    private static readonly Color _panelColor = new(18, 16, 24, 235);
    private static readonly Color _panelBorderColor = new(96, 84, 120);
    private static readonly Color _labelColor = new(236, 228, 210);
    private static readonly Color _hintColor = new(158, 150, 170);
    private static readonly Color _selectionColor = new(60, 52, 86);

    private readonly BestiaryService? _bestiary;
    private readonly LocalizationService? _localization;
    private readonly GraphicsDevice? _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly string[] _archetypeIds;
    private readonly string _maxKnowledgeLabel = "/" + BestiaryService.Tier3Threshold;
    private readonly SpriteBatch? _spriteBatch;
    private readonly Texture2D? _pixel;
    private string _titleLabel = string.Empty;
    private string _hintLabel = string.Empty;
    private string _unknownLabel = string.Empty;
    private string _tierLabel = string.Empty;
    private string _boonLabel = string.Empty;
    private string _boonLockedLabel = string.Empty;
    private string _boonProgressLabel = string.Empty;
    private string _boonCountLabel = string.Empty;
    private string _epilogueLabel = string.Empty;
    private float _selectionRepeatTimer;
    private int _scrollOffset;

    public BestiaryOverlay(
        BestiaryService? bestiary = null,
        GraphicsDevice? graphicsDevice = null,
        LocalizationService? localization = null,
        ViewportManager? viewportManager = null)
    {
        _bestiary = bestiary;
        _localization = localization;
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _archetypeIds = BuildArchetypeIds(bestiary);
        RefreshLabels();

        if (_localization is not null)
        {
            _localization.Changed += OnLocalizationChanged;
        }

        if (_graphicsDevice is not null)
        {
            _spriteBatch = new SpriteBatch(_graphicsDevice);
            _pixel = new Texture2D(_graphicsDevice, 1, 1);
            _pixel.SetData(new[] { Color.White });
        }
    }

    /// <summary>True while the bestiary overlay is shown.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Index of the selected archetype row.</summary>
    public int SelectedIndex { get; private set; }

    /// <summary>Archetype ids shown by the overlay, in data order.</summary>
    public IReadOnlyList<string> ArchetypeIds => _archetypeIds;

    /// <summary>Current pixel scroll offset of the detail pane (T14.5).</summary>
    public int ScrollOffset => _scrollOffset;

    /// <summary>Largest valid pixel scroll offset of the detail pane, updated on draw (T14.5).</summary>
    public int MaxScrollOffset { get; private set; }

    /// <summary>Number of zone completion boons unlocked in the tracked save (T22.4).</summary>
    public int UnlockedZoneRewardCount => _bestiary?.UnlockedZoneRewardCount ?? 0;

    /// <summary>Total number of zone completion boons defined in data (T22.4).</summary>
    public int ZoneRewardCount => _bestiary?.ZoneRewards.Count ?? 0;

    /// <summary>True once the global bestiary epilogue is unlocked (T22.4).</summary>
    public bool IsEpilogueUnlocked => _bestiary?.IsEpilogueUnlocked ?? false;

    /// <summary>Localized display name of the selected archetype's zone boon, or empty when unavailable.</summary>
    public string SelectedZoneBoonName => GetSelectedZoneBoonName();

    /// <summary>Localized description of the selected archetype's zone boon, or empty when unavailable.</summary>
    public string SelectedZoneBoonDescription => GetSelectedZoneBoonDescription();

    /// <summary>Width of the wrapped detail pane for a panel of <paramref name="panelWidth"/> layout units.</summary>
    public static int GetDetailPaneWidth(int panelWidth)
    {
        return Math.Max(1, panelWidth - (PanelPadding * 2) - ListWidth - DetailGap);
    }

    /// <summary>Opens or closes the overlay; opening resets the selection and scroll.</summary>
    public void Toggle()
    {
        IsOpen = !IsOpen;
        SelectedIndex = 0;
        _scrollOffset = 0;
        MaxScrollOffset = 0;
        _selectionRepeatTimer = 0f;
    }

    /// <summary>Scrolls the detail pane by <paramref name="deltaLines"/> text lines, clamped to the content (T14.5).</summary>
    public void ScrollLines(int deltaLines)
    {
        _scrollOffset = Math.Max(0, _scrollOffset + (deltaLines * HudRenderer.LineHeight));
    }

    /// <summary>Drives the B key toggle, vertical row selection and PageUp/PageDown detail scroll.</summary>
    public void Update(float dt, InputService input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.IsBestiaryPressed)
        {
            Toggle();
        }

        if (!IsOpen || _archetypeIds.Length == 0)
        {
            return;
        }

        if (input.IsScrollUpPressed)
        {
            ScrollLines(-1);
        }

        if (input.IsScrollDownPressed)
        {
            ScrollLines(1);
        }

        float vertical = input.MoveDirection.Y;

        if (MathF.Abs(vertical) <= 0.5f)
        {
            _selectionRepeatTimer = 0f;
            return;
        }

        if (_selectionRepeatTimer > 0f)
        {
            _selectionRepeatTimer -= MathF.Max(dt, 0f);

            if (_selectionRepeatTimer > 0f)
            {
                return;
            }
        }

        int delta = vertical > 0f ? 1 : -1;
        SelectedIndex = (SelectedIndex + delta + _archetypeIds.Length) % _archetypeIds.Length;
        _scrollOffset = 0;
        _selectionRepeatTimer = SelectionRepeatDelay;
    }

    /// <summary>Draws the overlay when it is open and a graphics device exists.</summary>
    public void Draw()
    {
        if (!IsOpen || _spriteBatch is null || _pixel is null || _graphicsDevice is null || _bestiary is null)
        {
            return;
        }

        float scale;
        Point viewport;

        if (_viewportManager is not null)
        {
            scale = _viewportManager.UiScaleMultiplier;
            viewport = _viewportManager.UiLayoutSize;
        }
        else
        {
            Viewport current = _graphicsDevice.Viewport;
            scale = HudRenderer.GetViewportScale(current.Width, current.Height);
            viewport = HudRenderer.GetVirtualViewportSize(current.Width, current.Height);
        }

        Point viewportPixels = new(
            Math.Max(1, (int)MathF.Round(viewport.X * scale)),
            Math.Max(1, (int)MathF.Round(viewport.Y * scale)));
        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        int lineHeight = HudRenderer.LineHeight;
        int nicePanelWidth = Math.Min(PanelWidth, Math.Max(1, viewport.X - (PanelPadding * 2)));
        int panelHeight = Math.Min(Math.Max(1, viewport.Y - (PanelPadding * 2)), 680);
        Rectangle panel = HudRenderer.AnchorCenter(viewport.X, viewport.Y, nicePanelWidth, panelHeight);

        _spriteBatch.Begin(
            samplerState: SamplerState.PointClamp,
            rasterizerState: UiTextLayout.ScissorRasterizerState,
            transformMatrix: transform);
        _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        _spriteBatch.Draw(_pixel, panel, _panelColor);
        DrawBorder(panel);

        int x = panel.X + PanelPadding;
        int y = panel.Y + PanelPadding;
        DrawLabel(_titleLabel, x, y, _labelColor);
        y += lineHeight + HudRenderer.ScaleUi(2);

        if (_archetypeIds.Length == 0)
        {
            DrawLabel(_unknownLabel, x, y, _hintColor);
            _spriteBatch.End();
            return;
        }

        SelectedIndex = Math.Clamp(SelectedIndex, 0, _archetypeIds.Length - 1);
        int visibleRows = Math.Min(_archetypeIds.Length, MaxVisibleRows);
        int firstRow = HudRenderer.GetFirstVisibleRow(SelectedIndex, _archetypeIds.Length, MaxVisibleRows);
        Rectangle detail = GetDetailPaneBounds(panel, lineHeight);
        Rectangle listClip = new(
            x - HudRenderer.ScaleUi(2),
            y - HudRenderer.ScaleUi(1),
            Math.Max(1, detail.X - HudRenderer.ScaleUi(6) - (x - HudRenderer.ScaleUi(2))),
            Math.Max(1, (detail.Y + detail.Height) - (y - HudRenderer.ScaleUi(1))));
        _graphicsDevice.ScissorRectangle = UiTextLayout.GetScissorRectangle(listClip, scale, viewportPixels);

        for (int i = 0; i < visibleRows; i++)
        {
            int index = firstRow + i;

            if (index == SelectedIndex)
            {
                _spriteBatch.Draw(
                    _pixel,
                    new Rectangle(x - HudRenderer.ScaleUi(2), y - HudRenderer.ScaleUi(1), ListWidth + HudRenderer.ScaleUi(4), lineHeight),
                    _selectionColor);
            }

            int knowledge = _bestiary.GetKnowledgePoints(_archetypeIds[index]);
            int rowX = DrawLabel(_archetypeIds[index], x, y, knowledge > 0 ? _labelColor : _hintColor);
            rowX = DrawNumber(knowledge, rowX + HudRenderer.ScaleUi(10), y, _hintColor);
            DrawLabel(_maxKnowledgeLabel, rowX + HudRenderer.ScaleUi(2), y, _hintColor);
            y += lineHeight;
        }

        int tier = _bestiary.GetTier(_archetypeIds[SelectedIndex]);
        DrawDetailPane(detail, lineHeight, tier, scale, viewportPixels);

        _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        DrawLabel(_hintLabel, panel.X + PanelPadding, panel.Bottom - PanelPadding - lineHeight, _hintColor);

        _spriteBatch.End();
    }

    public void Dispose()
    {
        if (_localization is not null)
        {
            _localization.Changed -= OnLocalizationChanged;
        }

        _spriteBatch?.Dispose();
        _pixel?.Dispose();
    }

    private static Rectangle GetDetailPaneBounds(Rectangle panel, int lineHeight)
    {
        int left = panel.X + PanelPadding + ListWidth + DetailGap;
        int top = panel.Y + PanelPadding + lineHeight + HudRenderer.ScaleUi(2);
        int width = Math.Max(1, panel.Right - PanelPadding - left);
        int height = Math.Max(1, panel.Bottom - PanelPadding - lineHeight - HudRenderer.ScaleUi(6) - top);
        return new Rectangle(left, top, width, height);
    }

    private void DrawDetailPane(Rectangle detail, int lineHeight, int tier, float scale, Point viewportPixels)
    {
        if (_bestiary is null)
        {
            return;
        }

        string archetypeId = _archetypeIds[Math.Clamp(SelectedIndex, 0, _archetypeIds.Length - 1)];
        BestiaryDefinition? entry = _bestiary.GetEntry(archetypeId);

        if (entry is null)
        {
            return;
        }

        if (tier < BestiaryService.Tier1Threshold)
        {
            _scrollOffset = 0;
            MaxScrollOffset = 0;
            DrawLabel(_unknownLabel, detail.X, detail.Y, _hintColor);
            return;
        }

        string lore = _localization?.Get(entry.LoreTextKey) ?? entry.LoreTextKey;
        string light = tier >= BestiaryService.Tier2Threshold
            ? _localization?.Get(entry.LightReactionKey) ?? entry.LightReactionKey
            : string.Empty;
        BestiaryZoneRewardDefinition? reward = _bestiary.GetZoneRewardForArchetype(archetypeId);
        bool boonUnlocked = reward is not null && _bestiary.IsZoneRewardUnlocked(reward.ZoneId);
        string boonName = reward is null ? string.Empty : _localization?.Get(reward.NameKey) ?? reward.NameKey;
        string boonDesc = reward is null ? string.Empty : _localization?.Get(reward.DescriptionKey) ?? reward.DescriptionKey;
        string boonHeader = boonUnlocked ? _boonLabel : _boonLockedLabel;
        int mastered = reward is null ? 0 : _bestiary.GetZoneMasteredCount(reward.ZoneId);
        int archetypeTotal = reward is null ? 0 : _bestiary.GetZoneArchetypeCount(reward.ZoneId);

        int width = detail.Width;
        int lines = CountWrapped(lore, width)
            + CountWrapped(light, width)
            + CountWrapped(boonHeader, width)
            + CountWrapped(boonName, width)
            + CountWrapped(boonDesc, width)
            + 1
            + (_bestiary.IsEpilogueUnlocked ? 1 : 0);
        int contentHeight = lines * lineHeight;
        MaxScrollOffset = UiTextLayout.MaxScrollOffset(contentHeight, detail.Height);
        _scrollOffset = UiTextLayout.ClampScroll(_scrollOffset, contentHeight, detail.Height);

        _graphicsDevice!.ScissorRectangle = UiTextLayout.GetScissorRectangle(detail, scale, viewportPixels);
        int y = detail.Y - _scrollOffset;

        y = DrawWrappedText(lore, detail.X, y, width, lineHeight, detail, _labelColor);

        if (light.Length > 0)
        {
            y = DrawWrappedText(light, detail.X, y, width, lineHeight, detail, _hintColor);
        }

        if (reward is not null)
        {
            y += lineHeight;
            y = DrawWrappedText(boonHeader, detail.X, y, width, lineHeight, detail, _hintColor);

            if (boonUnlocked)
            {
                y = DrawWrappedText(boonName, detail.X, y, width, lineHeight, detail, _labelColor);
            }

            y = DrawWrappedText(boonDesc, detail.X, y, width, lineHeight, detail, _hintColor);

            if (y + lineHeight > detail.Y && y < detail.Bottom)
            {
                int rowX = DrawLabel(_boonProgressLabel, detail.X, y, _hintColor);
                rowX = DrawNumber(mastered, rowX + HudRenderer.ScaleUi(8), y, _labelColor);
                rowX = DrawLabel(_boonCountLabel, rowX, y, _hintColor);
                DrawNumber(archetypeTotal, rowX, y, _labelColor);
            }

            y += lineHeight;
        }

        if (_bestiary.IsEpilogueUnlocked)
        {
            DrawWrappedText(_epilogueLabel, detail.X, y, width, lineHeight, detail, _labelColor);
        }
    }

    private int DrawWrappedText(string? text, int x, int y, int width, int lineHeight, Rectangle clip, Color color)
    {
        if (string.IsNullOrEmpty(text))
        {
            return y;
        }

        Span<TextLineSlice> lines = stackalloc TextLineSlice[64];
        int count = UiTextLayout.WrapText(text, width, 1f, lines);
        int stored = Math.Min(count, lines.Length);

        for (int i = 0; i < stored; i++)
        {
            if (y + lineHeight > clip.Y && y < clip.Bottom)
            {
                TextLineSlice slice = lines[i];
                HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, text, slice.Start, slice.Length, x, y, color);
            }

            y += lineHeight;
        }

        if (count > stored)
        {
            y += (count - stored) * lineHeight;
        }

        return y;
    }

    private static int CountWrapped(string? text, int width)
    {
        return string.IsNullOrEmpty(text) ? 0 : UiTextLayout.WrapText(text, width, 1f, Span<TextLineSlice>.Empty);
    }

    private static TextLineSlice FirstSlice(string? text, int width)
    {
        Span<TextLineSlice> buffer = stackalloc TextLineSlice[1];
        UiTextLayout.WrapText(text, width, 1f, buffer);
        return buffer[0];
    }

    private void RefreshLabels()
    {
        if (_localization is null)
        {
            return;
        }

        _titleLabel = _localization.Get("hud.bestiary.title");
        _hintLabel = _localization.Get("hud.bestiary.hint");
        _unknownLabel = _localization.Get("hud.bestiary.unknown");
        _tierLabel = _localization.Get("hud.bestiary.tier");
        _boonLabel = _localization.Get("hud.bestiary.boon");
        _boonLockedLabel = _localization.Get("hud.bestiary.boonLocked");
        _boonProgressLabel = _localization.Get("hud.bestiary.boonProgress");
        _boonCountLabel = _localization.Get("hud.bestiary.boonCount");
        _epilogueLabel = _localization.Get("hud.bestiary.epilogue");
    }

    private string GetSelectedZoneBoonName()
    {
        if (_bestiary is null || _archetypeIds.Length == 0)
        {
            return string.Empty;
        }

        string archetypeId = _archetypeIds[Math.Clamp(SelectedIndex, 0, _archetypeIds.Length - 1)];
        BestiaryZoneRewardDefinition? reward = _bestiary.GetZoneRewardForArchetype(archetypeId);
        return reward is null ? string.Empty : _localization?.Get(reward.NameKey) ?? reward.NameKey;
    }

    private string GetSelectedZoneBoonDescription()
    {
        if (_bestiary is null || _archetypeIds.Length == 0)
        {
            return string.Empty;
        }

        string archetypeId = _archetypeIds[Math.Clamp(SelectedIndex, 0, _archetypeIds.Length - 1)];
        BestiaryZoneRewardDefinition? reward = _bestiary.GetZoneRewardForArchetype(archetypeId);
        return reward is null ? string.Empty : _localization?.Get(reward.DescriptionKey) ?? reward.DescriptionKey;
    }

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshLabels();
    }

    private void DrawBorder(Rectangle box)
    {
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Left, box.Top, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Bottom - BorderThickness, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Top, BorderThickness, box.Height), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Right - BorderThickness, box.Top, BorderThickness, box.Height), _panelBorderColor);
    }

    private int DrawLabel(string? text, int x, int y, Color color)
    {
        return HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, text, x, y, color);
    }

    private int DrawNumber(int value, int x, int y, Color color)
    {
        return HudRenderer.DrawOverlayNumber(_spriteBatch!, _pixel!, value, x, y, color);
    }

    private static string[] BuildArchetypeIds(BestiaryService? bestiary)
    {
        if (bestiary is null)
        {
            return Array.Empty<string>();
        }

        string[] ids = new string[bestiary.Bestiary.Count];
        int index = 0;

        foreach (KeyValuePair<string, BestiaryDefinition> pair in bestiary.Bestiary)
        {
            ids[index++] = pair.Key;
        }

        return ids;
    }
}
