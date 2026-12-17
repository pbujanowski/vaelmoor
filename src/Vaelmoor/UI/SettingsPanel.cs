using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Models;
using Vaelmoor.Services;
using GameDisplayMode = Vaelmoor.Models.DisplayMode;

namespace Vaelmoor.UI;

/// <summary>
/// Shared settings panel (T8.6) used by both the main menu and the pause menu. Rows cover language, the three audio
/// channels, display mode, resolution, VSync, UI scale, darkness calibration and control-legend visibility. Every
/// adjustment writes immediately through <see cref="SettingsService"/>, so the live services and <c>settings.json</c>
/// stay in sync. All labels are cached on a language switch; <see cref="Update"/> and <see cref="Draw"/> allocate
/// nothing.
/// </summary>
public sealed class SettingsPanel : IDisposable
{
    /// <summary>Language row index.</summary>
    public const int LanguageRow = 0;

    /// <summary>Master volume row index.</summary>
    public const int MasterVolumeRow = 1;

    /// <summary>SFX volume row index.</summary>
    public const int SfxVolumeRow = 2;

    /// <summary>Ambient volume row index.</summary>
    public const int AmbientVolumeRow = 3;

    /// <summary>Display mode row index.</summary>
    public const int DisplayModeRow = 4;

    /// <summary>Resolution row index.</summary>
    public const int ResolutionRow = 5;

    /// <summary>VSync row index.</summary>
    public const int VSyncRow = 6;

    /// <summary>UI scale row index.</summary>
    public const int UiScaleRow = 7;

    /// <summary>Darkness calibration row index.</summary>
    public const int DarknessRow = 8;

    /// <summary>Control legend visibility row index.</summary>
    public const int ControlLegendRow = 9;

    /// <summary>Total number of settings rows.</summary>
    public const int RowCount = 10;

    /// <summary>Repeat delay while an axis stays pushed.</summary>
    public const float RepeatDelay = 0.25f;

    /// <summary>Axis magnitude below which navigation does not move.</summary>
    public const float DeadZone = 0.5f;

    private const int PanelPadding = 14;
    private const int BorderThickness = 2;
    private static readonly int _selectionHeight = HudRenderer.LineHeight;

    private static readonly Point[] _resolutions =
    {
        new(GameSettings.DefaultWidth, GameSettings.DefaultHeight),
        new(1600, 900),
        new(1280, 720),
        new(1280, 800),
    };

    private static readonly string[] _resolutionLabels = { "1920x1080", "1600x900", "1280x720", "1280x800" };

    private static readonly GameDisplayMode[] _displayModes =
    {
        GameDisplayMode.Windowed,
        GameDisplayMode.BorderlessFullscreen,
        GameDisplayMode.ExclusiveFullscreen,
    };

    private static readonly Color _panelColor = new(14, 12, 20, 242);
    private static readonly Color _panelBorderColor = new(120, 98, 76);
    private static readonly Color _selectionColor = new(64, 52, 52, 230);
    private static readonly Color _titleColor = new(238, 214, 158);
    private static readonly Color _labelColor = new(232, 224, 208);
    private static readonly Color _valueColor = new(206, 180, 132);
    private static readonly Color _hintColor = new(158, 148, 140);

    private readonly SettingsService? _settings;
    private readonly LocalizationService? _localization;
    private readonly string[] _rowLabels = new string[RowCount];
    private readonly string[] _displayModeLabels = new string[3];
    private readonly string[] _languageLabels = new string[2];

    private string _titleLabel = "SETTINGS";
    private string _onLabel = "On";
    private string _offLabel = "Off";
    private string _hintLabel = "W/S: SELECT   A/D: ADJUST   ESC / B: BACK";
    private float _selectionRepeatTimer;
    private float _adjustRepeatTimer;
    private bool _disposed;

    public SettingsPanel(SettingsService? settings, LocalizationService? localization = null)
    {
        _settings = settings;
        _localization = localization;
        RefreshLabels();

        if (_localization is not null)
        {
            _localization.Changed += OnLocalizationChanged;
        }
    }

    /// <summary>Whether the panel is currently visible and consumes input.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Selected row index in <c>0..RowCount-1</c>.</summary>
    public int SelectedIndex { get; private set; }

    /// <summary>Opens the panel on the first row.</summary>
    public void Open()
    {
        IsOpen = true;
        SelectedIndex = 0;
        _selectionRepeatTimer = 0f;
        _adjustRepeatTimer = 0f;
    }

    /// <summary>Closes the panel.</summary>
    public void Close()
    {
        IsOpen = false;
        _selectionRepeatTimer = 0f;
        _adjustRepeatTimer = 0f;
    }

    /// <summary>Moves the highlighted row, clamped into the valid range.</summary>
    public void SetSelectedIndex(int index)
    {
        SelectedIndex = Math.Clamp(index, 0, RowCount - 1);
    }

    /// <summary>
    /// Drives the panel. Returns <see langword="true"/> when the player requested to close it (Escape, GamePad B or
    /// Start); the owning overlay decides what closing means.
    /// </summary>
    public bool Update(float dt, InputService input, ViewportManager? viewportManager = null, GraphicsDevice? graphicsDevice = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!IsOpen)
        {
            return false;
        }

        float step = MathF.Max(dt, 0f);
        float vertical = input.MoveDirection.Y;
        float horizontal = input.MoveDirection.X;

        int verticalMove = ReadRepeat(vertical, step, ref _selectionRepeatTimer);

        if (verticalMove != 0)
        {
            SelectedIndex = (SelectedIndex + verticalMove + RowCount) % RowCount;
        }

        int horizontalMove = ReadRepeat(horizontal, step, ref _adjustRepeatTimer);

        if (horizontalMove != 0)
        {
            AdjustRow(SelectedIndex, horizontalMove);
        }

        if (input.IsConfirmPressed)
        {
            AdjustRow(SelectedIndex, 1);
        }

        HandleMouse(input, viewportManager, graphicsDevice);

        return input.IsBackPressed || input.IsPausePressed;
    }

    /// <summary>
    /// Changes one row through <see cref="SettingsService"/>. <paramref name="direction"/> is negative for left/decrease
    /// and positive for right/cycle/increase; toggles flip on any non-zero direction.
    /// </summary>
    public void AdjustRow(int row, int direction)
    {
        if (_settings is null || direction == 0 || row < 0 || row >= RowCount)
        {
            return;
        }

        GameSettings settings = _settings.Settings;

        switch (row)
        {
            case LanguageRow:
                _settings.SetLanguage(NextLanguage(settings.LanguageCode, direction));
                break;

            case MasterVolumeRow:
                _settings.SetMasterVolume(settings.MasterVolume + (direction * 0.1f));
                break;

            case SfxVolumeRow:
                _settings.SetSfxVolume(settings.SfxVolume + (direction * 0.1f));
                break;

            case AmbientVolumeRow:
                _settings.SetAmbientVolume(settings.AmbientVolume + (direction * 0.1f));
                break;

            case DisplayModeRow:
                _settings.SetDisplayMode(NextDisplayMode(settings.DisplayMode, direction));
                break;

            case ResolutionRow:
                Point nextResolution = NextResolution(settings.Resolution, direction);
                _settings.SetWindowResolution(nextResolution.X, nextResolution.Y);
                break;

            case VSyncRow:
                _settings.SetVSync(!settings.VSyncEnabled);
                break;

            case UiScaleRow:
                _settings.SetUiScaleMultiplier(MathF.Round((settings.UiScaleMultiplier + (direction * 0.05f)) * 20f) / 20f);
                break;

            case DarknessRow:
                _settings.SetDarknessBrightnessOffset(MathF.Round((settings.DarknessBrightnessOffset + (direction * 0.01f)) * 100f) / 100f);
                break;

            case ControlLegendRow:
                _settings.SetShowControlLegend(!settings.ShowControlLegend);
                break;
        }
    }

    /// <summary>Draws the panel into an already begun UI batch. Needs a graphics device to be useful.</summary>
    public void Draw(SpriteBatch spriteBatch, Texture2D pixel, Point viewport)
    {
        ArgumentNullException.ThrowIfNull(spriteBatch);
        ArgumentNullException.ThrowIfNull(pixel);

        if (!IsOpen)
        {
            return;
        }

        Rectangle panel = GetPanelRect(viewport);
        spriteBatch.Draw(pixel, panel, _panelColor);
        DrawBorder(spriteBatch, pixel, panel);

        int x = panel.X + PanelPadding;
        int y = panel.Y + PanelPadding;
        int titleWidth = HudRenderer.MeasureTextWidth(_titleLabel);
        HudRenderer.DrawOverlayText(spriteBatch, pixel, _titleLabel, panel.X + ((panel.Width - titleWidth) / 2), y, _titleColor);
        y += _selectionHeight + HudRenderer.ScaleUi(6);

        for (int i = 0; i < RowCount; i++)
        {
            Rectangle row = GetRowRect(panel, i);

            if (i == SelectedIndex)
            {
                spriteBatch.Draw(
                    pixel,
                    new Rectangle(row.X - HudRenderer.ScaleUi(2), row.Y - HudRenderer.ScaleUi(1), row.Width + HudRenderer.ScaleUi(4), _selectionHeight),
                    _selectionColor);
            }

            HudRenderer.DrawOverlayText(spriteBatch, pixel, _rowLabels[i], x, row.Y, i == SelectedIndex ? _titleColor : _labelColor);
            DrawRowValue(spriteBatch, pixel, row, i);
        }

        int hintWidth = HudRenderer.MeasureTextWidth(_hintLabel);
        HudRenderer.DrawOverlayText(
            spriteBatch,
            pixel,
            _hintLabel,
            panel.X + ((panel.Width - hintWidth) / 2),
            panel.Bottom - PanelPadding - _selectionHeight,
            _hintColor);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_localization is not null)
        {
            _localization.Changed -= OnLocalizationChanged;
        }
    }

    private void HandleMouse(InputService input, ViewportManager? viewportManager, GraphicsDevice? graphicsDevice)
    {
        if (!input.IsMouseMoved && !input.IsLeftMousePressed)
        {
            return;
        }

        OverlayLayout.ResolveViewport(graphicsDevice, viewportManager, out Point viewport, out float scale);
        Rectangle panel = GetPanelRect(viewport);
        Vector2 mouse = OverlayLayout.ScreenToLayout(input, viewportManager, graphicsDevice, scale);

        if (!OverlayLayout.Contains(panel, mouse))
        {
            return;
        }

        for (int i = 0; i < RowCount; i++)
        {
            Rectangle row = GetRowRect(panel, i);

            if (!OverlayLayout.Contains(row, mouse))
            {
                continue;
            }

            if (SelectedIndex == i && input.IsLeftMousePressed)
            {
                AdjustRow(i, mouse.X >= row.X + (row.Width / 2) ? 1 : -1);
            }

            SelectedIndex = i;
            _selectionRepeatTimer = 0f;
            _adjustRepeatTimer = 0f;
            return;
        }
    }

    private void DrawRowValue(SpriteBatch spriteBatch, Texture2D pixel, Rectangle row, int index)
    {
        if (_settings is null)
        {
            return;
        }

        GameSettings settings = _settings.Settings;
        int right = row.Right - HudRenderer.ScaleUi(4);
        int y = row.Y;

        switch (index)
        {
            case LanguageRow:
                DrawStringRight(spriteBatch, pixel, GetLanguageLabel(settings.LanguageCode), right, y, _valueColor);
                break;

            case MasterVolumeRow:
                DrawPercentRight(spriteBatch, pixel, (int)MathF.Round(settings.MasterVolume * 100f), right, y, false);
                break;

            case SfxVolumeRow:
                DrawPercentRight(spriteBatch, pixel, (int)MathF.Round(settings.SfxVolume * 100f), right, y, false);
                break;

            case AmbientVolumeRow:
                DrawPercentRight(spriteBatch, pixel, (int)MathF.Round(settings.AmbientVolume * 100f), right, y, false);
                break;

            case DisplayModeRow:
                DrawStringRight(spriteBatch, pixel, GetDisplayModeLabel(settings.DisplayMode), right, y, _valueColor);
                break;

            case ResolutionRow:
                DrawStringRight(spriteBatch, pixel, GetResolutionLabel(settings.Resolution), right, y, _valueColor);
                break;

            case VSyncRow:
                DrawStringRight(spriteBatch, pixel, settings.VSyncEnabled ? _onLabel : _offLabel, right, y, _valueColor);
                break;

            case UiScaleRow:
                DrawPercentRight(spriteBatch, pixel, (int)MathF.Round(settings.UiScaleMultiplier * 100f), right, y, false);
                break;

            case DarknessRow:
                DrawPercentRight(spriteBatch, pixel, (int)MathF.Round(settings.DarknessBrightnessOffset * 100f), right, y, true);
                break;

            case ControlLegendRow:
                DrawStringRight(spriteBatch, pixel, settings.ShowControlLegend ? _onLabel : _offLabel, right, y, _valueColor);
                break;
        }
    }

    private static void DrawStringRight(SpriteBatch spriteBatch, Texture2D pixel, string text, int right, int y, Color color)
    {
        int width = HudRenderer.MeasureTextWidth(text);
        HudRenderer.DrawOverlayText(spriteBatch, pixel, text, right - width, y, color);
    }

    private static void DrawPercentRight(SpriteBatch spriteBatch, Texture2D pixel, int value, int right, int y, bool signed)
    {
        int glyphAdvance = HudRenderer.GlyphAdvance;
        int percentWidth = HudRenderer.MeasureTextWidth("%");
        int digitCount = CountDigits(Math.Abs(value));
        int signWidth = signed ? glyphAdvance : 0;
        int width = signWidth + (digitCount * glyphAdvance) + percentWidth;
        int x = right - width;

        if (signed)
        {
            string sign = value < 0 ? "-" : "+";
            HudRenderer.DrawOverlayText(spriteBatch, pixel, sign, x, y, _valueColor);
            x += glyphAdvance;
        }

        x = HudRenderer.DrawOverlayNumber(spriteBatch, pixel, Math.Abs(value), x, y, _valueColor);
        HudRenderer.DrawOverlayText(spriteBatch, pixel, "%", x + HudRenderer.ScaleUi(1), y, _valueColor);
    }

    private static int CountDigits(int value)
    {
        int digits = 1;

        while (value >= 10)
        {
            value /= 10;
            digits++;
        }

        return digits;
    }

    private Rectangle GetPanelRect(Point viewport)
    {
        int panelWidth = Math.Max(HudRenderer.ScaleUi(560), HudRenderer.MeasureTextWidth(_hintLabel) + (PanelPadding * 2));
        int panelHeight = (PanelPadding * 2) + _selectionHeight + HudRenderer.ScaleUi(6)
            + (RowCount * _selectionHeight) + HudRenderer.ScaleUi(8) + _selectionHeight;
        return HudRenderer.AnchorCenter(viewport.X, viewport.Y, panelWidth, panelHeight);
    }

    private static Rectangle GetRowRect(Rectangle panel, int index)
    {
        int top = panel.Y + PanelPadding + _selectionHeight + HudRenderer.ScaleUi(6) + (index * _selectionHeight);
        return new Rectangle(panel.X + PanelPadding, top, panel.Width - (PanelPadding * 2), _selectionHeight);
    }

    private string GetLanguageLabel(string? code)
    {
        return string.Equals(code, "pl", StringComparison.OrdinalIgnoreCase) ? _languageLabels[1] : _languageLabels[0];
    }

    private string GetDisplayModeLabel(GameDisplayMode mode)
    {
        return mode switch
        {
            GameDisplayMode.BorderlessFullscreen => _displayModeLabels[1],
            GameDisplayMode.ExclusiveFullscreen => _displayModeLabels[2],
            _ => _displayModeLabels[0],
        };
    }

    private static string GetResolutionLabel(Point resolution)
    {
        for (int i = 0; i < _resolutions.Length; i++)
        {
            if (_resolutions[i] == resolution)
            {
                return _resolutionLabels[i];
            }
        }

        return _resolutionLabels[0];
    }

    private static string NextLanguage(string? current, int direction)
    {
        int index = string.Equals(current, "pl", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        index = (index + (direction > 0 ? 1 : -1) + GameSettings.SupportedLanguageCodes.Length) % GameSettings.SupportedLanguageCodes.Length;
        return GameSettings.SupportedLanguageCodes[index];
    }

    private static GameDisplayMode NextDisplayMode(GameDisplayMode current, int direction)
    {
        int index = 0;

        for (int i = 0; i < _displayModes.Length; i++)
        {
            if (_displayModes[i] == current)
            {
                index = i;
                break;
            }
        }

        index = (index + (direction > 0 ? 1 : -1) + _displayModes.Length) % _displayModes.Length;
        return _displayModes[index];
    }

    private static Point NextResolution(Point current, int direction)
    {
        int index = 0;

        for (int i = 0; i < _resolutions.Length; i++)
        {
            if (_resolutions[i] == current)
            {
                index = i;
                break;
            }
        }

        index = (index + (direction > 0 ? 1 : -1) + _resolutions.Length) % _resolutions.Length;
        return _resolutions[index];
    }

    private static int ReadRepeat(float axis, float dt, ref float timer)
    {
        if (MathF.Abs(axis) < DeadZone)
        {
            timer = 0f;
            return 0;
        }

        if (timer > 0f)
        {
            timer -= dt;

            if (timer > 0f)
            {
                return 0;
            }
        }

        timer = RepeatDelay;
        return axis > 0f ? 1 : -1;
    }

    private void RefreshLabels()
    {
        if (_localization is null)
        {
            return;
        }

        _titleLabel = _localization.Get("settings.title");
        _rowLabels[LanguageRow] = _localization.Get("settings.language");
        _rowLabels[MasterVolumeRow] = _localization.Get("settings.masterVolume");
        _rowLabels[SfxVolumeRow] = _localization.Get("settings.sfxVolume");
        _rowLabels[AmbientVolumeRow] = _localization.Get("settings.ambientVolume");
        _rowLabels[DisplayModeRow] = _localization.Get("settings.displayMode");
        _rowLabels[ResolutionRow] = _localization.Get("settings.resolution");
        _rowLabels[VSyncRow] = _localization.Get("settings.vsync");
        _rowLabels[UiScaleRow] = _localization.Get("settings.uiScale");
        _rowLabels[DarknessRow] = _localization.Get("settings.darkness");
        _rowLabels[ControlLegendRow] = _localization.Get("settings.controlLegend");
        _displayModeLabels[0] = _localization.Get("settings.display.windowed");
        _displayModeLabels[1] = _localization.Get("settings.display.borderless");
        _displayModeLabels[2] = _localization.Get("settings.display.exclusive");
        _languageLabels[0] = _localization.Get("settings.language.en");
        _languageLabels[1] = _localization.Get("settings.language.pl");
        _onLabel = _localization.Get("settings.on");
        _offLabel = _localization.Get("settings.off");
        _hintLabel = _localization.Get("settings.hint");
    }

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshLabels();
    }

    private static void DrawBorder(SpriteBatch spriteBatch, Texture2D pixel, Rectangle box)
    {
        spriteBatch.Draw(pixel, new Rectangle(box.Left, box.Top, box.Width, BorderThickness), _panelBorderColor);
        spriteBatch.Draw(pixel, new Rectangle(box.Left, box.Bottom - BorderThickness, box.Width, BorderThickness), _panelBorderColor);
        spriteBatch.Draw(pixel, new Rectangle(box.Left, box.Top, BorderThickness, box.Height), _panelBorderColor);
        spriteBatch.Draw(pixel, new Rectangle(box.Right - BorderThickness, box.Top, BorderThickness, box.Height), _panelBorderColor);
    }
}
