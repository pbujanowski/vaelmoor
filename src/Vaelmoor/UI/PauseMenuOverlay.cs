using System.Globalization;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>Pause menu entries in display order (T8.6).</summary>
public enum PauseMenuOption
{
    Resume = 0,
    Controls = 1,
    Settings = 2,
    SaveQuit = 3,
}

/// <summary>Decision returned by <see cref="PauseMenuOverlay.Update"/> to the game router.</summary>
public enum PauseMenuCommand
{
    None = 0,
    Resume = 1,
    SaveAndQuit = 2,
}

/// <summary>
/// Functional pause menu (T8.6): a last-saved indicator warning the player before quitting, Resume, a full
/// keyboard/gamepad controls reference, the shared settings panel and Save &amp; Quit to Menu. The world is frozen by
/// the state router while this overlay is active. Keyboard, mouse and gamepad navigation share one selection model;
/// every label is cached, so Update and Draw never format strings.
/// </summary>
public sealed class PauseMenuOverlay : IDisposable
{
    /// <summary>Number of top-level pause entries.</summary>
    public const int OptionCount = 4;

    /// <summary>Number of rows in the controls reference.</summary>
    public const int ControlRowCount = 13;

    /// <summary>Repeat delay while a navigation axis stays pushed.</summary>
    public const float RepeatDelay = 0.25f;

    /// <summary>Axis magnitude below which navigation does not move.</summary>
    public const float DeadZone = 0.5f;

    private const int PanelPadding = 16;
    private const int BorderThickness = 2;
    private const int RowGap = 5;

    private static readonly string[] _controlKeys =
    {
        "controls.move",
        "controls.attack",
        "controls.block",
        "controls.dodge",
        "controls.interact",
        "controls.inventory",
        "controls.bestiary",
        "controls.crouch",
        "controls.lantern",
        "controls.ability",
        "controls.pause",
        "controls.legend",
        "controls.debug",
    };

    private static readonly Color _veilColor = new(0, 0, 0, 160);
    private static readonly Color _panelColor = new(14, 12, 20, 242);
    private static readonly Color _panelBorderColor = new(124, 102, 78);
    private static readonly Color _selectionColor = new(70, 54, 54, 230);
    private static readonly Color _titleColor = new(240, 214, 156);
    private static readonly Color _labelColor = new(232, 224, 208);
    private static readonly Color _hintColor = new(158, 148, 140);
    private static readonly Color _savedColor = new(198, 176, 136);

    private readonly LocalizationService? _localization;
    private readonly GraphicsDevice? _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly SettingsPanel _settingsPanel;
    private readonly SpriteBatch? _spriteBatch;
    private readonly Texture2D? _pixel;

    private readonly string[] _optionLabels = new string[OptionCount];
    private readonly string[] _controlLines = new string[ControlRowCount];

    private string _titleLabel = "PAUSED";
    private string _hintLabel = "W/S: NAVIGATE   ENTER / A: SELECT   ESC / START: RESUME";
    private string _lastSavedTemplate = "Last rested at {0}";
    private string _lastSavedUnknownLabel = "No rest recorded yet";
    private string _lastSavedLabel = string.Empty;
    private string _lastRestZoneId = "VaelmoorCamp";
    private string _controlsTitleLabel = "CONTROLS REFERENCE";
    private string _controlsHintLabel = "ESC / B: BACK";

    private int _selectedOption;
    private float _selectionRepeatTimer;
    private bool _disposed;

    public PauseMenuOverlay(
        LocalizationService? localization = null,
        GraphicsDevice? graphicsDevice = null,
        ViewportManager? viewportManager = null,
        SettingsService? settingsService = null)
    {
        _localization = localization;
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _settingsPanel = new SettingsPanel(settingsService, localization);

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

    /// <summary>Selected top-level option.</summary>
    public PauseMenuOption SelectedOption => (PauseMenuOption)_selectedOption;

    /// <summary>Selected top-level option index.</summary>
    public int SelectedIndex => _selectedOption;

    /// <summary>True while the controls reference sub-screen is open.</summary>
    public bool IsControlsOpen { get; private set; }

    /// <summary>True while the shared settings panel is open.</summary>
    public bool IsSettingsOpen { get; private set; }

    /// <summary>True while a sub-screen owns input, so the pause toggle must not resume the game.</summary>
    public bool IsSubPanelOpen => IsControlsOpen || IsSettingsOpen;

    /// <summary>Cached last-saved indicator line, for example <c>Last rested at Vaelmoor Camp</c>.</summary>
    public string LastSavedIndicator => _lastSavedLabel;

    /// <summary>Shared settings panel opened from the pause menu.</summary>
    public SettingsPanel SettingsPanel => _settingsPanel;

    /// <summary>Resets the overlay to its main screen when the game enters the paused state.</summary>
    public void Open()
    {
        IsControlsOpen = false;
        IsSettingsOpen = false;
        _settingsPanel.Close();
        _selectedOption = 0;
        _selectionRepeatTimer = 0f;
    }

    /// <summary>Updates the zone shown by the last-saved indicator (the last rested campfire zone).</summary>
    public void SetLastRestZone(string? zoneId)
    {
        _lastRestZoneId = string.IsNullOrWhiteSpace(zoneId) ? string.Empty : zoneId;
        RefreshLastSavedLabel();
    }

    /// <summary>Drives the pause menu; returns Resume or SaveAndQuit when the player activates one.</summary>
    public PauseMenuCommand Update(float dt, InputService input, ViewportManager? viewportManager = null, GraphicsDevice? graphicsDevice = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        ViewportManager? effectiveViewport = viewportManager ?? _viewportManager;
        GraphicsDevice? effectiveGraphics = graphicsDevice ?? _graphicsDevice;
        float step = MathF.Max(dt, 0f);

        if (IsSettingsOpen)
        {
            if (_settingsPanel.Update(step, input, effectiveViewport, effectiveGraphics))
            {
                _settingsPanel.Close();
                IsSettingsOpen = false;
                _selectionRepeatTimer = 0f;
            }

            return PauseMenuCommand.None;
        }

        if (IsControlsOpen)
        {
            if (input.IsBackPressed || input.IsPausePressed)
            {
                IsControlsOpen = false;
                _selectionRepeatTimer = 0f;
            }

            return PauseMenuCommand.None;
        }

        int vertical = ReadRepeat(input.MoveDirection.Y, step, ref _selectionRepeatTimer);

        if (vertical != 0)
        {
            _selectedOption = (_selectedOption + vertical + OptionCount) % OptionCount;
        }

        if (input.IsConfirmPressed)
        {
            return ActivateSelected();
        }

        if (input.IsBackPressed || input.IsPausePressed)
        {
            return PauseMenuCommand.Resume;
        }

        return HandleMouse(input, effectiveViewport, effectiveGraphics);
    }

    /// <summary>Draws the active pause screen into the game's render target.</summary>
    public void Draw()
    {
        if (_spriteBatch is null || _pixel is null)
        {
            return;
        }

        OverlayLayout.ResolveViewport(_graphicsDevice, _viewportManager, out Point viewport, out float scale);
        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
        _spriteBatch.Draw(_pixel, HudRenderer.GetFullScreenRect(viewport), _veilColor);

        if (IsSettingsOpen)
        {
            _settingsPanel.Draw(_spriteBatch, _pixel, viewport);
        }
        else if (IsControlsOpen)
        {
            DrawControls(viewport);
        }
        else
        {
            DrawMain(viewport);
        }

        _spriteBatch.End();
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

        _settingsPanel.Dispose();
        _spriteBatch?.Dispose();
        _pixel?.Dispose();
    }

    private PauseMenuCommand ActivateSelected()
    {
        switch (SelectedOption)
        {
            case PauseMenuOption.Resume:
                return PauseMenuCommand.Resume;

            case PauseMenuOption.Controls:
                IsControlsOpen = true;
                _selectionRepeatTimer = 0f;
                return PauseMenuCommand.None;

            case PauseMenuOption.Settings:
                IsSettingsOpen = true;
                _settingsPanel.Open();
                _selectionRepeatTimer = 0f;
                return PauseMenuCommand.None;

            case PauseMenuOption.SaveQuit:
                return PauseMenuCommand.SaveAndQuit;

            default:
                return PauseMenuCommand.None;
        }
    }

    private PauseMenuCommand HandleMouse(InputService input, ViewportManager? viewportManager, GraphicsDevice? graphicsDevice)
    {
        if (!input.IsMouseMoved && !input.IsLeftMousePressed)
        {
            return PauseMenuCommand.None;
        }

        OverlayLayout.ResolveViewport(graphicsDevice, viewportManager, out Point viewport, out float scale);
        Rectangle panel = GetMainPanelRect(viewport);
        Vector2 mouse = OverlayLayout.ScreenToLayout(input, viewportManager, graphicsDevice, scale);

        if (!OverlayLayout.Contains(panel, mouse))
        {
            return PauseMenuCommand.None;
        }

        for (int i = 0; i < OptionCount; i++)
        {
            Rectangle row = GetOptionRect(panel, i);

            if (!OverlayLayout.Contains(row, mouse))
            {
                continue;
            }

            _selectedOption = i;
            _selectionRepeatTimer = 0f;

            if (input.IsLeftMousePressed)
            {
                return ActivateSelected();
            }

            return PauseMenuCommand.None;
        }

        return PauseMenuCommand.None;
    }

    private void DrawMain(Point viewport)
    {
        Rectangle panel = GetMainPanelRect(viewport);
        _spriteBatch!.Draw(_pixel!, panel, _panelColor);
        DrawBorder(panel, _panelBorderColor);

        int y = panel.Y + PanelPadding;
        int titleWidth = HudRenderer.MeasureTextWidth(_titleLabel);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _titleLabel, panel.X + ((panel.Width - titleWidth) / 2), y, _titleColor);
        y += HudRenderer.LineHeight + HudRenderer.ScaleUi(2);

        int savedWidth = HudRenderer.MeasureTextWidth(_lastSavedLabel);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _lastSavedLabel, panel.X + ((panel.Width - savedWidth) / 2), y, _savedColor);
        y += HudRenderer.LineHeight + HudRenderer.ScaleUi(10);

        for (int i = 0; i < OptionCount; i++)
        {
            Rectangle row = GetOptionRect(panel, i);

            if (i == _selectedOption)
            {
                _spriteBatch.Draw(
                    _pixel!,
                    new Rectangle(row.X - HudRenderer.ScaleUi(2), row.Y - HudRenderer.ScaleUi(1), row.Width + HudRenderer.ScaleUi(4), HudRenderer.LineHeight),
                    _selectionColor);
            }

            int labelWidth = HudRenderer.MeasureTextWidth(_optionLabels[i]);
            HudRenderer.DrawOverlayText(
                _spriteBatch,
                _pixel!,
                _optionLabels[i],
                panel.X + ((panel.Width - labelWidth) / 2),
                row.Y,
                i == _selectedOption ? _titleColor : _labelColor);
        }

        int hintWidth = HudRenderer.MeasureTextWidth(_hintLabel);
        HudRenderer.DrawOverlayText(
            _spriteBatch,
            _pixel!,
            _hintLabel,
            panel.X + ((panel.Width - hintWidth) / 2),
            panel.Bottom - PanelPadding - HudRenderer.LineHeight,
            _hintColor);
    }

    private void DrawControls(Point viewport)
    {
        Rectangle panel = GetControlsPanelRect(viewport);
        _spriteBatch!.Draw(_pixel!, panel, _panelColor);
        DrawBorder(panel, _panelBorderColor);

        int y = panel.Y + PanelPadding;
        int titleWidth = HudRenderer.MeasureTextWidth(_controlsTitleLabel);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _controlsTitleLabel, panel.X + ((panel.Width - titleWidth) / 2), y, _titleColor);
        y += HudRenderer.LineHeight + HudRenderer.ScaleUi(8);

        int x = panel.X + PanelPadding;

        for (int i = 0; i < ControlRowCount; i++)
        {
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _controlLines[i], x, y, _labelColor);
            y += HudRenderer.LineHeight;
        }

        int hintWidth = HudRenderer.MeasureTextWidth(_controlsHintLabel);
        HudRenderer.DrawOverlayText(
            _spriteBatch,
            _pixel!,
            _controlsHintLabel,
            panel.X + ((panel.Width - hintWidth) / 2),
            panel.Bottom - PanelPadding - HudRenderer.LineHeight,
            _hintColor);
    }

    private Rectangle GetMainPanelRect(Point viewport)
    {
        int width = Math.Max(HudRenderer.ScaleUi(380), HudRenderer.MeasureTextWidth(_hintLabel) + (PanelPadding * 2));
        int height = (PanelPadding * 2) + (HudRenderer.LineHeight * 2) + HudRenderer.ScaleUi(12)
            + (OptionCount * (HudRenderer.LineHeight + RowGap)) + HudRenderer.ScaleUi(8) + HudRenderer.LineHeight;
        return HudRenderer.AnchorCenter(viewport.X, viewport.Y, width, height);
    }

    private static Rectangle GetOptionRect(Rectangle panel, int index)
    {
        int top = panel.Y + PanelPadding + (HudRenderer.LineHeight * 2) + HudRenderer.ScaleUi(12)
            + (index * (HudRenderer.LineHeight + RowGap));
        return new Rectangle(panel.X + PanelPadding, top, panel.Width - (PanelPadding * 2), HudRenderer.LineHeight);
    }

    private Rectangle GetControlsPanelRect(Point viewport)
    {
        int widest = 0;

        for (int i = 0; i < ControlRowCount; i++)
        {
            widest = Math.Max(widest, HudRenderer.MeasureTextWidth(_controlLines[i]));
        }

        int width = Math.Max(HudRenderer.ScaleUi(520), widest + (PanelPadding * 2));
        int height = (PanelPadding * 2) + (HudRenderer.LineHeight * (ControlRowCount + 3));
        return HudRenderer.AnchorCenter(viewport.X, viewport.Y, width, height);
    }

    private void RefreshLabels()
    {
        if (_localization is null)
        {
            for (int i = 0; i < OptionCount; i++)
            {
                _optionLabels[i] = ((PauseMenuOption)i).ToString();
            }

            for (int i = 0; i < ControlRowCount; i++)
            {
                _controlLines[i] = _controlKeys[i];
            }

            RefreshLastSavedLabel();
            return;
        }

        _titleLabel = _localization.Get("pause.title");
        _optionLabels[(int)PauseMenuOption.Resume] = _localization.Get("menu.resume");
        _optionLabels[(int)PauseMenuOption.Controls] = _localization.Get("pause.controls");
        _optionLabels[(int)PauseMenuOption.Settings] = _localization.Get("pause.settings");
        _optionLabels[(int)PauseMenuOption.SaveQuit] = _localization.Get("pause.saveQuit");
        _hintLabel = _localization.Get("pause.hint");
        _lastSavedTemplate = _localization.Get("pause.lastSaved");
        _lastSavedUnknownLabel = _localization.Get("pause.lastSavedUnknown");
        _controlsTitleLabel = _localization.Get("controls.title");
        _controlsHintLabel = _localization.Get("controls.hint");

        for (int i = 0; i < ControlRowCount; i++)
        {
            _controlLines[i] = _localization.Get(_controlKeys[i]);
        }

        RefreshLastSavedLabel();
    }

    private void RefreshLastSavedLabel()
    {
        if (string.IsNullOrWhiteSpace(_lastRestZoneId))
        {
            _lastSavedLabel = _lastSavedUnknownLabel;
            return;
        }

        string zoneLabel = _lastRestZoneId;

        if (_localization is not null)
        {
            zoneLabel = _lastRestZoneId switch
            {
                "VaelmoorCamp" => _localization.Get("zone.VaelmoorCamp"),
                "CursedWoods" => _localization.Get("zone.CursedWoods"),
                "AshSwamp" => _localization.Get("zone.AshSwamp"),
                _ => _lastRestZoneId,
            };
        }

        _lastSavedLabel = string.Format(CultureInfo.InvariantCulture, _lastSavedTemplate, zoneLabel);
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

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshLabels();
    }

    private void DrawBorder(Rectangle box, Color color)
    {
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Left, box.Top, box.Width, BorderThickness), color);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Bottom - BorderThickness, box.Width, BorderThickness), color);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Top, BorderThickness, box.Height), color);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Right - BorderThickness, box.Top, BorderThickness, box.Height), color);
    }
}
