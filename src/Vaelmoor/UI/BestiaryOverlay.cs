using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>
/// Text-only bestiary overlay (T8.4), opened with the <see cref="InputService.BestiaryKey"/> key. It shows the
/// discovered archetypes, their knowledge tier progress, the unlocked lore and light hint, and the tier 3 bonus.
/// Drawing needs a graphics device; the toggle and selection logic also work headless in unit tests.
/// </summary>
public sealed class BestiaryOverlay : IDisposable
{
    public const int MaxVisibleRows = 8;
    public const int PanelWidth = 720;

    private const int PanelPadding = 8;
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
    private string _backstabLabel = string.Empty;
    private string _guardBreakLabel = string.Empty;
    private string _dreadLabel = string.Empty;
    private float _selectionRepeatTimer;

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

    /// <summary>Opens or closes the overlay; opening resets the selection.</summary>
    public void Toggle()
    {
        IsOpen = !IsOpen;
        SelectedIndex = 0;
        _selectionRepeatTimer = 0f;
    }

    /// <summary>Drives the B key toggle and the vertical row selection.</summary>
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

        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        int lineHeight = HudRenderer.LineHeight;
        int visibleRows = Math.Min(_archetypeIds.Length, MaxVisibleRows);
        int bodyRows = Math.Max(visibleRows, 1);
        int panelHeight = (PanelPadding * 3) + (lineHeight * (bodyRows + 6));
        Rectangle panel = HudRenderer.AnchorCenter(viewport.X, viewport.Y, PanelWidth, panelHeight);

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
        _spriteBatch.Draw(_pixel, panel, _panelColor);
        DrawBorder(panel);

        int x = panel.X + PanelPadding;
        int y = panel.Y + PanelPadding;
        DrawLabel(_titleLabel, x, y, _labelColor);
        y += lineHeight + HudRenderer.ScaleUi(2);

        if (_archetypeIds.Length == 0)
        {
            DrawLabel(_unknownLabel, x, y, _hintColor);
        }
        else
        {
            SelectedIndex = Math.Clamp(SelectedIndex, 0, _archetypeIds.Length - 1);
            int firstRow = HudRenderer.GetFirstVisibleRow(SelectedIndex, _archetypeIds.Length, MaxVisibleRows);

            for (int i = 0; i < visibleRows; i++)
            {
                int index = firstRow + i;

                if (index == SelectedIndex)
                {
                    _spriteBatch.Draw(
                        _pixel,
                        new Rectangle(x - HudRenderer.ScaleUi(2), y - HudRenderer.ScaleUi(1), PanelWidth - (PanelPadding * 2) + HudRenderer.ScaleUi(4), lineHeight),
                        _selectionColor);
                }

                int knowledge = _bestiary.GetKnowledgePoints(_archetypeIds[index]);
                int tier = _bestiary.GetTier(_archetypeIds[index]);
                int rowX = DrawLabel(_archetypeIds[index], x, y, knowledge > 0 ? _labelColor : _hintColor);
                rowX = DrawNumber(knowledge, rowX + HudRenderer.ScaleUi(10), y, _hintColor);
                DrawLabel(_maxKnowledgeLabel, rowX + HudRenderer.ScaleUi(2), y, _hintColor);

                int tierX = panel.Right - PanelPadding - HudRenderer.MeasureTextWidth(_tierLabel) - HudRenderer.GlyphAdvance;
                tierX = DrawLabel(_tierLabel, tierX, y, _hintColor);
                DrawNumber(tier, tierX + HudRenderer.GlyphAdvance, y, _hintColor);
                y += lineHeight;
            }
        }

        y += HudRenderer.ScaleUi(4);
        DrawSelectedEntry(x, panel.Right - PanelPadding, ref y, lineHeight);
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

    private void DrawSelectedEntry(int x, int right, ref int y, int lineHeight)
    {
        if (_bestiary is null || _archetypeIds.Length == 0)
        {
            return;
        }

        string archetypeId = _archetypeIds[Math.Clamp(SelectedIndex, 0, _archetypeIds.Length - 1)];
        BestiaryDefinition? entry = _bestiary.GetEntry(archetypeId);
        int tier = _bestiary.GetTier(archetypeId);

        if (entry is null)
        {
            return;
        }

        if (tier < BestiaryService.Tier1Threshold)
        {
            DrawLabel(_unknownLabel, x, y, _hintColor);
            y += lineHeight;
            return;
        }

        string lore = _localization?.Get(entry.LoreTextKey) ?? entry.LoreTextKey;
        DrawLabel(lore, x, y, _labelColor);
        y += lineHeight;

        if (tier >= BestiaryService.Tier2Threshold)
        {
            string light = _localization?.Get(entry.LightReactionKey) ?? entry.LightReactionKey;
            DrawLabel(light, x, y, _hintColor);
            y += lineHeight;
        }

        if (tier >= BestiaryService.Tier3Threshold)
        {
            if (entry.BackstabDamageBonus > 0f)
            {
                int bonusX = DrawLabel("+", x, y, _labelColor);
                bonusX = DrawNumber((int)MathF.Round(entry.BackstabDamageBonus * 100f), bonusX + HudRenderer.ScaleUi(2), y, _labelColor);
                DrawLabel("%", bonusX + HudRenderer.ScaleUi(2), y, _labelColor);
                DrawLabel(_backstabLabel, x + HudRenderer.MeasureTextWidth("+99% "), y, _labelColor);
                y += lineHeight;
            }
            else if (entry.GuardBreakBonus > 0f)
            {
                int bonusX = DrawLabel("+", x, y, _labelColor);
                bonusX = DrawNumber((int)MathF.Round(entry.GuardBreakBonus * 100f), bonusX + HudRenderer.ScaleUi(2), y, _labelColor);
                DrawLabel("%", bonusX + HudRenderer.ScaleUi(2), y, _labelColor);
                DrawLabel(_guardBreakLabel, x + HudRenderer.MeasureTextWidth("+99% "), y, _labelColor);
                y += lineHeight;
            }
            else if (entry.DreadGainMultiplier < 1f)
            {
                int bonusX = DrawLabel("-", x, y, _labelColor);
                bonusX = DrawNumber((int)MathF.Round((1f - entry.DreadGainMultiplier) * 100f), bonusX + HudRenderer.ScaleUi(2), y, _labelColor);
                DrawLabel("%", bonusX + HudRenderer.ScaleUi(2), y, _labelColor);
                DrawLabel(_dreadLabel, x + HudRenderer.MeasureTextWidth("-99% "), y, _labelColor);
                y += lineHeight;
            }
        }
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
        _backstabLabel = _localization.Get("hud.bestiary.backstab");
        _guardBreakLabel = _localization.Get("hud.bestiary.guardBreak");
        _dreadLabel = _localization.Get("hud.bestiary.dread");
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
