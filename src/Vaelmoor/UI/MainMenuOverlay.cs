using System.Globalization;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>Main menu entries in display order (T8.6).</summary>
public enum MainMenuOption
{
    Continue = 0,
    NewPilgrimage = 1,
    AshenPilgrimage = 2,
    Settings = 3,
    Quit = 4,
}

/// <summary>Screen currently shown by <see cref="MainMenuOverlay"/>.</summary>
public enum MainMenuScreen
{
    Main = 0,
    ClassSelect = 1,
    Settings = 2,
}

/// <summary>Decision returned by <see cref="MainMenuOverlay.Update"/> to the game router.</summary>
public enum MainMenuCommand
{
    None = 0,
    Continue = 1,
    StartNewRun = 2,
    StartAshenPilgrimage = 3,
    Quit = 4,
}

/// <summary>
/// Dark-fantasy main menu (T8.6): title crest over the live VaelmoorCamp campfire scene, Continue with a
/// pre-formatted save summary, New Pilgrimage with class-selection cards, the NG+ Ashen Pilgrimage entry, the shared
/// settings panel and Quit. Keyboard, mouse and gamepad navigation share one selection model. Every visible string is
/// cached on construction or a real language/save change, so Update and Draw never format or concatenate strings.
/// </summary>
public sealed class MainMenuOverlay : IDisposable
{
    /// <summary>Number of top-level menu entries.</summary>
    public const int OptionCount = 5;

    /// <summary>Number of class-selection cards.</summary>
    public const int ClassCount = GameStateManager.ClassCount;

    /// <summary>Repeat delay while a navigation axis stays pushed.</summary>
    public const float RepeatDelay = 0.25f;

    /// <summary>Axis magnitude below which navigation does not move.</summary>
    public const float DeadZone = 0.5f;

    private const int PanelPadding = 16;
    private const int BorderThickness = 2;

    private static readonly string[] _classIds = { "Vanguard", "Stalker", "WitchHunter" };

    private static readonly string[] _fallbackAffinities = { "Sword, Shield", "Dagger", "Bow, Crossbow" };

    private static readonly (int Strength, int Dexterity, int Vitality, int Endurance, DefensiveStyle Style)[] _fallbackClassStats =
    {
        (16, 8, 16, 12, DefensiveStyle.ParryBlock),
        (9, 17, 10, 14, DefensiveStyle.Shadowstep),
        (12, 13, 12, 13, DefensiveStyle.SnapShotDodge),
    };

    private static readonly Color _veilColor = new(8, 6, 12, 138);
    private static readonly Color _panelColor = new(14, 12, 20, 232);
    private static readonly Color _crestColor = new(24, 18, 22, 245);
    private static readonly Color _panelBorderColor = new(128, 102, 74);
    private static readonly Color _crestBorderColor = new(214, 170, 106);
    private static readonly Color _selectionColor = new(72, 54, 50, 230);
    private static readonly Color _titleColor = new(244, 214, 148);
    private static readonly Color _subtitleColor = new(166, 146, 124);
    private static readonly Color _labelColor = new(238, 228, 208);
    private static readonly Color _disabledColor = new(112, 104, 108);
    private static readonly Color _hintColor = new(158, 148, 140);
    private static readonly Color _summaryColor = new(196, 176, 138);
    private static readonly Color _cardColor = new(20, 16, 24, 236);
    private static readonly Color _cardSelectedColor = new(38, 28, 30, 244);
    private static readonly Color _cardBorderColor = new(94, 82, 92);
    private static readonly Color _cardSelectedBorderColor = new(238, 206, 144);

    private readonly LocalizationService? _localization;
    private readonly GraphicsDevice? _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly SaveService? _saveService;
    private readonly SettingsService? _settingsService;
    private readonly IReadOnlyDictionary<string, ClassDefinition>? _classes;
    private readonly SettingsPanel _settingsPanel;
    private readonly SpriteBatch? _spriteBatch;
    private readonly Texture2D? _pixel;

    private readonly string[] _optionLabels = new string[OptionCount];
    private readonly string[] _classNameLabels = new string[ClassCount];
    private readonly string[] _classOffenseLines = new string[ClassCount];
    private readonly string[] _classDefenseLines = new string[ClassCount];
    private readonly string[] _classAffinityLines = new string[ClassCount];
    private readonly string[] _classStyleLines = new string[ClassCount];
    private readonly string[] _classKeyLabels = { "1", "2", "3" };
    private readonly int[] _classStrength = new int[ClassCount];
    private readonly int[] _classDexterity = new int[ClassCount];
    private readonly int[] _classVitality = new int[ClassCount];
    private readonly int[] _classEndurance = new int[ClassCount];
    private readonly DefensiveStyle[] _classStyles = new DefensiveStyle[ClassCount];

    private string _titleLabel = "VAELMOOR";
    private string _subtitleLabel = "A PLIGHT OF ASH AND EMBER";
    private string _continueEmptyLabel = "No pilgrimage recorded";
    private string _ashenLockedLabel = "Complete the campaign to unlock";
    private string _hintLabel = "W/S: NAVIGATE   ENTER / A: SELECT   ESC / B: BACK";
    private string _classTitleLabel = "CHOOSE YOUR PATH";
    private string _classHintLabel = "A/D: SELECT   ENTER / A: BEGIN   ESC / B: BACK";
    private string _continueSummaryTemplate = "{0}  LV {1}  NG+ {2}  {3}";
    private const string DefaultStatsOffenseTemplate = "STR {0}  DEX {1}";
    private const string DefaultStatsDefenseTemplate = "VIT {0}  END {1}";

    private string _classStatsOffenseTemplate = DefaultStatsOffenseTemplate;
    private string _classStatsDefenseTemplate = DefaultStatsDefenseTemplate;
    private string _classAffinityTemplate = "Weapons: {0}";
    private string _classStyleTemplate = "Defense: {0}";
    private string _continueSummary = string.Empty;

    private PlayerClass _savedClass = PlayerClass.Vanguard;
    private int _savedLevel = 1;
    private int _savedCycle;
    private string _savedZoneId = string.Empty;
    private bool _hasSavedSummary;
    private int _selectedOption;
    private int _selectedClass;
    private float _selectionRepeatTimer;
    private float _classRepeatTimer;
    private bool _disposed;

    public MainMenuOverlay(
        LocalizationService? localization = null,
        GraphicsDevice? graphicsDevice = null,
        ViewportManager? viewportManager = null,
        SaveService? saveService = null,
        SettingsService? settingsService = null,
        IReadOnlyDictionary<string, ClassDefinition>? classes = null)
    {
        _localization = localization;
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _saveService = saveService;
        _settingsService = settingsService;
        _classes = classes;
        _settingsPanel = new SettingsPanel(settingsService, localization);

        ResolveClassDefinitions();
        RefreshLabels();
        RefreshSaveState();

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

    /// <summary>Active screen of the main menu flow.</summary>
    public MainMenuScreen Screen { get; private set; } = MainMenuScreen.Main;

    /// <summary>Selected top-level option.</summary>
    public MainMenuOption SelectedOption => (MainMenuOption)_selectedOption;

    /// <summary>Selected top-level option index.</summary>
    public int SelectedIndex => _selectedOption;

    /// <summary>Class highlighted on the class-selection cards.</summary>
    public PlayerClass SelectedClass => (PlayerClass)(_selectedClass + 1);

    /// <summary>True when a valid save slot exists, enabling Continue.</summary>
    public bool CanContinue { get; private set; }

    /// <summary>True once the campaign was completed, unlocking Ashen Pilgrimage (NG+).</summary>
    public bool HasCompletedCampaign { get; private set; }

    /// <summary>Shared settings panel opened from the main menu.</summary>
    public SettingsPanel SettingsPanel => _settingsPanel;

    /// <summary>Pre-formatted continue summary line; empty when no save is available.</summary>
    public string ContinueSummary => _continueSummary;

    /// <summary>Reads the save slot and refreshes the cached Continue summary and Ashen Pilgrimage unlock.</summary>
    public void RefreshSaveState()
    {
        _hasSavedSummary = false;
        CanContinue = false;
        HasCompletedCampaign = _saveService?.HasCompletedCampaign ?? false;

        if (_saveService is not null && _saveService.HasSave)
        {
            SaveData? data = _saveService.Load();
            HasCompletedCampaign = _saveService.HasCompletedCampaign || (data?.HasCompletedCampaign ?? false);

            if (data is not null && TryParseClass(data.ClassId, out PlayerClass savedClass))
            {
                _savedClass = savedClass;
                _savedLevel = Math.Max(data.Level, 1);
                _savedCycle = Math.Max(data.NewGamePlusCycle, 0);
                _savedZoneId = string.IsNullOrWhiteSpace(data.LastCampfireZoneId)
                    ? "VaelmoorCamp"
                    : data.LastCampfireZoneId;
                _hasSavedSummary = true;
                CanContinue = true;
            }
        }

        RefreshContinueSummary();
        EnsureSelectionEnabled();
    }

    /// <summary>Sets the Continue summary explicitly; useful in tests and by custom hosts.</summary>
    public void SetSaveSummary(bool canContinue, PlayerClass savedClass, int level, int newGamePlusCycle, string? zoneId)
    {
        CanContinue = canContinue;
        _hasSavedSummary = canContinue;
        _savedClass = savedClass;
        _savedLevel = Math.Max(level, 1);
        _savedCycle = Math.Max(newGamePlusCycle, 0);
        _savedZoneId = string.IsNullOrWhiteSpace(zoneId) ? "VaelmoorCamp" : zoneId;
        RefreshContinueSummary();
        EnsureSelectionEnabled();
    }

    /// <summary>Unlocks or locks Ashen Pilgrimage (NG+) explicitly.</summary>
    public void SetHasCompletedCampaign(bool unlocked)
    {
        HasCompletedCampaign = unlocked;
        EnsureSelectionEnabled();
    }

    /// <summary>True when the option can currently be activated.</summary>
    public bool IsOptionEnabled(MainMenuOption option)
    {
        return option switch
        {
            MainMenuOption.Continue => CanContinue,
            MainMenuOption.AshenPilgrimage => HasCompletedCampaign,
            _ => option >= MainMenuOption.Continue && option <= MainMenuOption.Quit,
        };
    }

    /// <summary>True when the option at <paramref name="index"/> can currently be activated.</summary>
    public bool IsOptionEnabled(int index)
    {
        return index >= 0 && index < OptionCount && IsOptionEnabled((MainMenuOption)index);
    }

    /// <summary>Returns to the main screen and resets the selection.</summary>
    public void ResetToMain()
    {
        _settingsPanel.Close();
        Screen = MainMenuScreen.Main;
        _pendingClickCommand = MainMenuCommand.None;
        _selectionRepeatTimer = 0f;
        _classRepeatTimer = 0f;
        _selectedOption = 0;
        EnsureSelectionEnabled();
    }

    /// <summary>Opens the shared settings panel directly.</summary>
    public void OpenSettings()
    {
        _pendingClickCommand = MainMenuCommand.None;
        Screen = MainMenuScreen.Settings;
        _settingsPanel.Open();
    }

    /// <summary>Opens the class-selection cards. Returns to the main screen on back.</summary>
    public void OpenClassSelect()
    {
        _pendingClickCommand = MainMenuCommand.None;
        Screen = MainMenuScreen.ClassSelect;
        _selectedClass = Math.Clamp((int)SelectedClass - 1, 0, ClassCount - 1);
        _classRepeatTimer = 0f;
    }

    /// <summary>Highlights one class card (0..ClassCount-1).</summary>
    public void SetSelectedClass(PlayerClass playerClass)
    {
        int index = (int)playerClass - 1;
        _selectedClass = Math.Clamp(index, 0, ClassCount - 1);
    }

    /// <summary>
    /// Drives the menu. Returns a command when the player activated a top-level action, started a class card or
    /// switched to the Ashen Pilgrimage; sub-screen changes are handled internally.
    /// </summary>
    public MainMenuCommand Update(float dt, InputService input, ViewportManager? viewportManager = null, GraphicsDevice? graphicsDevice = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        ViewportManager? effectiveViewport = viewportManager ?? _viewportManager;
        GraphicsDevice? effectiveGraphics = graphicsDevice ?? _graphicsDevice;
        float step = MathF.Max(dt, 0f);

        if (Screen == MainMenuScreen.Settings)
        {
            if (_settingsPanel.Update(step, input, effectiveViewport, effectiveGraphics))
            {
                _settingsPanel.Close();
                Screen = MainMenuScreen.Main;
                _selectionRepeatTimer = 0f;
            }

            return MainMenuCommand.None;
        }

        if (Screen == MainMenuScreen.ClassSelect)
        {
            return UpdateClassSelect(step, input, effectiveViewport, effectiveGraphics);
        }

        int vertical = ReadRepeat(input.MoveDirection.Y, step, ref _selectionRepeatTimer);

        if (vertical != 0)
        {
            MoveSelection(vertical);
        }

        if (input.IsConfirmPressed)
        {
            return ActivateSelected();
        }

        HandleMainMouse(input, effectiveViewport, effectiveGraphics);
        MainMenuCommand command = _pendingClickCommand;
        _pendingClickCommand = MainMenuCommand.None;
        return command;
    }

    /// <summary>Draws the active screen into the game's render target.</summary>
    public void Draw()
    {
        if (_spriteBatch is null || _pixel is null)
        {
            return;
        }

        OverlayLayout.ResolveViewport(_graphicsDevice, _viewportManager, out Point viewport, out float scale);
        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
        _spriteBatch!.Draw(_pixel, HudRenderer.GetFullScreenRect(viewport), _veilColor);

        if (Screen == MainMenuScreen.Settings)
        {
            _settingsPanel.Draw(_spriteBatch, _pixel, viewport);
        }
        else if (Screen == MainMenuScreen.ClassSelect)
        {
            DrawClassSelect(viewport);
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

    private MainMenuCommand UpdateClassSelect(float step, InputService input, ViewportManager? viewportManager, GraphicsDevice? graphicsDevice)
    {
        int pick = input.ClassSelectionPressed;

        if (pick != 0 && GameStateManager.IsValidClass(pick))
        {
            _selectedClass = pick - 1;
            return MainMenuCommand.StartNewRun;
        }

        int horizontal = ReadRepeat(input.MoveDirection.X, step, ref _classRepeatTimer);

        if (horizontal != 0)
        {
            _selectedClass = (_selectedClass + horizontal + ClassCount) % ClassCount;
        }

        if (input.IsConfirmPressed)
        {
            return MainMenuCommand.StartNewRun;
        }

        if (input.IsBackPressed)
        {
            Screen = MainMenuScreen.Main;
            _selectionRepeatTimer = 0f;
            return MainMenuCommand.None;
        }

        HandleClassMouse(input, viewportManager, graphicsDevice);
        MainMenuCommand command = _pendingClickCommand;
        _pendingClickCommand = MainMenuCommand.None;
        return command;
    }

    private MainMenuCommand ActivateSelected()
    {
        MainMenuOption option = SelectedOption;

        if (!IsOptionEnabled(option))
        {
            return MainMenuCommand.None;
        }

        switch (option)
        {
            case MainMenuOption.Continue:
                return MainMenuCommand.Continue;

            case MainMenuOption.NewPilgrimage:
                OpenClassSelect();
                return MainMenuCommand.None;

            case MainMenuOption.AshenPilgrimage:
                return MainMenuCommand.StartAshenPilgrimage;

            case MainMenuOption.Settings:
                OpenSettings();
                return MainMenuCommand.None;

            case MainMenuOption.Quit:
                return MainMenuCommand.Quit;

            default:
                return MainMenuCommand.None;
        }
    }

    private void MoveSelection(int delta)
    {
        for (int step = 0; step < OptionCount; step++)
        {
            _selectedOption = (_selectedOption + delta + OptionCount) % OptionCount;

            if (IsOptionEnabled(_selectedOption))
            {
                return;
            }
        }
    }

    private void EnsureSelectionEnabled()
    {
        if (IsOptionEnabled(_selectedOption))
        {
            return;
        }

        for (int i = 0; i < OptionCount; i++)
        {
            if (IsOptionEnabled(i))
            {
                _selectedOption = i;
                return;
            }
        }
    }

    private void HandleMainMouse(InputService input, ViewportManager? viewportManager, GraphicsDevice? graphicsDevice)
    {
        if (!input.IsMouseMoved && !input.IsLeftMousePressed)
        {
            return;
        }

        OverlayLayout.ResolveViewport(graphicsDevice, viewportManager, out Point viewport, out float scale);
        Rectangle panel = GetMainPanelRect(viewport);
        Vector2 mouse = OverlayLayout.ScreenToLayout(input, viewportManager, graphicsDevice, scale);

        if (!OverlayLayout.Contains(panel, mouse))
        {
            return;
        }

        for (int i = 0; i < OptionCount; i++)
        {
            Rectangle row = GetOptionRect(panel, i);

            if (!OverlayLayout.Contains(row, mouse))
            {
                continue;
            }

            if (IsOptionEnabled(i))
            {
                if (_selectedOption != i)
                {
                    _selectedOption = i;
                    _selectionRepeatTimer = 0f;
                }

                if (input.IsLeftMousePressed)
                {
                    _pendingClickCommand = ActivateSelected();
                }
            }

            return;
        }
    }

    private MainMenuCommand _pendingClickCommand;

    private void HandleClassMouse(InputService input, ViewportManager? viewportManager, GraphicsDevice? graphicsDevice)
    {
        if ((!input.IsMouseMoved && !input.IsLeftMousePressed) || _pendingClickCommand != MainMenuCommand.None)
        {
            return;
        }

        OverlayLayout.ResolveViewport(graphicsDevice, viewportManager, out Point viewport, out float scale);
        Vector2 mouse = OverlayLayout.ScreenToLayout(input, viewportManager, graphicsDevice, scale);

        for (int i = 0; i < ClassCount; i++)
        {
            Rectangle card = GetClassCardRect(viewport, i);

            if (!OverlayLayout.Contains(card, mouse))
            {
                continue;
            }

            if (_selectedClass != i)
            {
                _selectedClass = i;
                _classRepeatTimer = 0f;
            }
            else if (input.IsLeftMousePressed)
            {
                _pendingClickCommand = MainMenuCommand.StartNewRun;
            }

            return;
        }
    }

    private void DrawMain(Point viewport)
    {
        DrawTitleCrest(viewport);

        Rectangle panel = GetMainPanelRect(viewport);
        _spriteBatch!.Draw(_pixel!, panel, _panelColor);
        DrawBorder(panel, _panelBorderColor);

        int x = panel.X + PanelPadding;
        int y = panel.Y + PanelPadding;

        for (int i = 0; i < OptionCount; i++)
        {
            Rectangle row = GetOptionRect(panel, i);
            bool enabled = IsOptionEnabled(i);

            if (i == _selectedOption)
            {
                _spriteBatch!.Draw(
                    _pixel!,
                    new Rectangle(row.X - HudRenderer.ScaleUi(2), row.Y - HudRenderer.ScaleUi(1), row.Width + HudRenderer.ScaleUi(4), row.Height - HudRenderer.ScaleUi(2)),
                    _selectionColor);
            }

            Color labelColor = !enabled ? _disabledColor : i == _selectedOption ? _titleColor : _labelColor;
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _optionLabels[i], x, row.Y, labelColor);

            if (i == (int)MainMenuOption.Continue)
            {
                string summary = CanContinue && _hasSavedSummary ? _continueSummary : _continueEmptyLabel;
                HudRenderer.DrawOverlayText(
                    _spriteBatch,
                    _pixel!,
                    summary,
                    x + HudRenderer.ScaleUi(14),
                    row.Y + HudRenderer.LineHeight,
                    CanContinue && _hasSavedSummary ? _summaryColor : _disabledColor);
            }
            else if (i == (int)MainMenuOption.AshenPilgrimage && !HasCompletedCampaign)
            {
                HudRenderer.DrawOverlayText(
                    _spriteBatch,
                    _pixel!,
                    _ashenLockedLabel,
                    x + HudRenderer.ScaleUi(14),
                    row.Y + HudRenderer.LineHeight,
                    _disabledColor);
            }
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

    private void DrawTitleCrest(Point viewport)
    {
        Rectangle crest = GetCrestRect(viewport);
        _spriteBatch!.Draw(_pixel!, crest, _crestColor);
        DrawBorder(crest, _crestBorderColor);

        // Small pixel diamond above the title, built from rectangles so no art asset is required.
        int diamond = HudRenderer.ScaleUi(7);
        int centerX = crest.X + (crest.Width / 2);
        int diamondY = crest.Y - diamond;
        _spriteBatch!.Draw(_pixel!, new Rectangle(centerX - diamond, diamondY, diamond * 2, diamond), _crestBorderColor);
        _spriteBatch!.Draw(_pixel!, new Rectangle(centerX - (diamond / 2), diamondY - (diamond / 2), diamond, diamond * 2), _crestBorderColor);

        int titleWidth = HudRenderer.MeasureTextWidth(_titleLabel);
        int titleX = crest.X + ((crest.Width - titleWidth) / 2);
        int titleY = crest.Y + ((crest.Height - HudRenderer.LineHeight) / 2);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _titleLabel, titleX, titleY, _titleColor);

        int subtitleWidth = HudRenderer.MeasureTextWidth(_subtitleLabel);
        HudRenderer.DrawOverlayText(
            _spriteBatch,
            _pixel!,
            _subtitleLabel,
            (viewport.X - subtitleWidth) / 2,
            crest.Bottom + HudRenderer.ScaleUi(8),
            _subtitleColor);
    }

    private void DrawClassSelect(Point viewport)
    {
        int titleWidth = HudRenderer.MeasureTextWidth(_classTitleLabel);
        HudRenderer.DrawOverlayText(
            _spriteBatch!,
            _pixel!,
            _classTitleLabel,
            (viewport.X - titleWidth) / 2,
            HudRenderer.ScaleUi(32),
            _titleColor);

        for (int i = 0; i < ClassCount; i++)
        {
            Rectangle card = GetClassCardRect(viewport, i);
            bool selected = i == _selectedClass;
            _spriteBatch!.Draw(_pixel!, card, selected ? _cardSelectedColor : _cardColor);
            DrawBorder(card, selected ? _cardSelectedBorderColor : _cardBorderColor);

            int x = card.X + PanelPadding;
            int y = card.Y + PanelPadding;
            Color nameColor = selected ? _titleColor : _labelColor;

            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classNameLabels[i], x, y, nameColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(8);
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classOffenseLines[i], x, y, _labelColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(1);
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classDefenseLines[i], x, y, _labelColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(4);
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classAffinityLines[i], x, y, _summaryColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(2);
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _classStyleLines[i], x, y, _summaryColor);
            y = card.Bottom - PanelPadding - HudRenderer.LineHeight;
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _classKeyLabels[i], x, y, selected ? _titleColor : _hintColor);
        }

        int hintWidth = HudRenderer.MeasureTextWidth(_classHintLabel);
        HudRenderer.DrawOverlayText(
            _spriteBatch!,
            _pixel!,
            _classHintLabel,
            (viewport.X - hintWidth) / 2,
            viewport.Y - HudRenderer.ScaleUi(40),
            _hintColor);
    }

    private static Rectangle GetCrestRect(Point viewport)
    {
        int width = HudRenderer.ScaleUi(260);
        int height = HudRenderer.ScaleUi(58);
        return new Rectangle((viewport.X - width) / 2, viewport.Y / 8, width, height);
    }

    private Rectangle GetMainPanelRect(Point viewport)
    {
        int widest = HudRenderer.MeasureTextWidth(_hintLabel);

        for (int i = 0; i < OptionCount; i++)
        {
            widest = Math.Max(widest, HudRenderer.MeasureTextWidth(_optionLabels[i]));
        }

        widest = Math.Max(widest, HudRenderer.MeasureTextWidth(_continueSummary) + HudRenderer.ScaleUi(14));
        widest = Math.Max(widest, HudRenderer.MeasureTextWidth(_continueEmptyLabel) + HudRenderer.ScaleUi(14));
        widest = Math.Max(widest, HudRenderer.MeasureTextWidth(_ashenLockedLabel) + HudRenderer.ScaleUi(14));
        int width = Math.Max(HudRenderer.ScaleUi(400), widest + (PanelPadding * 2));
        width = Math.Min(width, Math.Max(HudRenderer.ScaleUi(200), viewport.X - HudRenderer.ScaleUi(16)));
        int height = (PanelPadding * 2) + GetMainRowsHeight() + HudRenderer.ScaleUi(10) + HudRenderer.LineHeight;
        int top = Math.Max(HudRenderer.ScaleUi(180), (viewport.Y - height) / 2 + HudRenderer.ScaleUi(28));
        return new Rectangle((viewport.X - width) / 2, top, width, height);
    }

    private static int GetMainRowsHeight()
    {
        int height = 0;

        for (int i = 0; i < OptionCount; i++)
        {
            height += GetOptionHeight(i);
        }

        return height;
    }

    private static int GetOptionHeight(int index)
    {
        return index == (int)MainMenuOption.Continue || index == (int)MainMenuOption.AshenPilgrimage
            ? HudRenderer.LineHeight * 2
            : HudRenderer.LineHeight + HudRenderer.ScaleUi(5);
    }

    private static Rectangle GetOptionRect(Rectangle panel, int index)
    {
        int y = panel.Y + PanelPadding;

        for (int i = 0; i < index; i++)
        {
            y += GetOptionHeight(i);
        }

        int height = GetOptionHeight(index);
        return new Rectangle(panel.X + PanelPadding, y, panel.Width - (PanelPadding * 2), height);
    }

    private static Rectangle GetClassCardRect(Point viewport, int index)
    {
        int cardWidth = HudRenderer.ScaleUi(305);
        int cardHeight = HudRenderer.ScaleUi(228);
        int gap = HudRenderer.ScaleUi(14);
        int totalWidth = (cardWidth * ClassCount) + (gap * (ClassCount - 1));
        int left = (viewport.X - totalWidth) / 2;
        int top = HudRenderer.ScaleUi(86);
        return new Rectangle(left + (index * (cardWidth + gap)), top, cardWidth, cardHeight);
    }

    private void ResolveClassDefinitions()
    {
        for (int i = 0; i < ClassCount; i++)
        {
            ClassDefinition? definition = null;
            _classes?.TryGetValue(_classIds[i], out definition);

            if (definition is null)
            {
                _classStrength[i] = _fallbackClassStats[i].Strength;
                _classDexterity[i] = _fallbackClassStats[i].Dexterity;
                _classVitality[i] = _fallbackClassStats[i].Vitality;
                _classEndurance[i] = _fallbackClassStats[i].Endurance;
                _classStyles[i] = _fallbackClassStats[i].Style;
            }
            else
            {
                _classStrength[i] = definition.Strength;
                _classDexterity[i] = definition.Dexterity;
                _classVitality[i] = definition.Vitality;
                _classEndurance[i] = definition.Endurance;
                _classStyles[i] = definition.DefensiveStyle;
            }
        }
    }

    private void RefreshLabels()
    {
        if (_localization is null)
        {
            for (int i = 0; i < OptionCount; i++)
            {
                _optionLabels[i] = ((MainMenuOption)i).ToString();
            }

            for (int i = 0; i < ClassCount; i++)
            {
                _classNameLabels[i] = _classIds[i];
            }

            BuildClassLines();
            return;
        }

        _titleLabel = _localization.Get("game.title");
        _subtitleLabel = _localization.Get("menu.subtitle");
        _optionLabels[(int)MainMenuOption.Continue] = _localization.Get("menu.continue");
        _optionLabels[(int)MainMenuOption.NewPilgrimage] = _localization.Get("menu.newPilgrimage");
        _optionLabels[(int)MainMenuOption.AshenPilgrimage] = _localization.Get("menu.ashenPilgrimage");
        _optionLabels[(int)MainMenuOption.Settings] = _localization.Get("menu.settings");
        _optionLabels[(int)MainMenuOption.Quit] = _localization.Get("menu.quit");
        _continueEmptyLabel = _localization.Get("menu.continueUnavailable");
        _ashenLockedLabel = _localization.Get("menu.ashenLocked");
        _hintLabel = _localization.Get("menu.controlsHint");
        _classTitleLabel = _localization.Get("menu.classSelect.title");
        _classHintLabel = _localization.Get("menu.classSelect.hint");
        _continueSummaryTemplate = _localization.Get("menu.continueSummary");
        _classStatsOffenseTemplate = _localization.Get("menu.classSelect.statsOffense");
        _classStatsDefenseTemplate = _localization.Get("menu.classSelect.statsDefense");
        _classAffinityTemplate = _localization.Get("menu.classSelect.affinity");
        _classStyleTemplate = _localization.Get("menu.classSelect.style");

        _classNameLabels[0] = _localization.Get("class.vanguard.name");
        _classNameLabels[1] = _localization.Get("class.stalker.name");
        _classNameLabels[2] = _localization.Get("class.witchHunter.name");

        BuildClassLines();
        RefreshContinueSummary();
    }

    private void BuildClassLines()
    {
        for (int i = 0; i < ClassCount; i++)
        {
            _classOffenseLines[i] = string.Format(
                CultureInfo.InvariantCulture,
                _classStatsOffenseTemplate,
                _classStrength[i],
                _classDexterity[i]);
            _classDefenseLines[i] = string.Format(
                CultureInfo.InvariantCulture,
                _classStatsDefenseTemplate,
                _classVitality[i],
                _classEndurance[i]);

            string affinity = _fallbackAffinities[i];

            if (_classes is not null && _classes.TryGetValue(_classIds[i], out ClassDefinition? definition)
                && definition.WeaponAffinities.Count > 0)
            {
                affinity = string.Join(", ", definition.WeaponAffinities);
            }

            _classAffinityLines[i] = string.Format(CultureInfo.InvariantCulture, _classAffinityTemplate, affinity);
            _classStyleLines[i] = string.Format(
                CultureInfo.InvariantCulture,
                _classStyleTemplate,
                GetDefensiveStyleLabel(_classStyles[i]));
        }
    }

    private string GetDefensiveStyleLabel(DefensiveStyle style)
    {
        if (_localization is null)
        {
            return style.ToString();
        }

        return style switch
        {
            DefensiveStyle.ParryBlock => _localization.Get("class.style.parryBlock"),
            DefensiveStyle.Shadowstep => _localization.Get("class.style.shadowstep"),
            DefensiveStyle.SnapShotDodge => _localization.Get("class.style.snapShotDodge"),
            _ => style.ToString(),
        };
    }

    private void RefreshContinueSummary()
    {
        if (!_hasSavedSummary)
        {
            _continueSummary = _continueEmptyLabel;
            return;
        }

        string className = _localization?.Get(GetClassLocalizationKey(_savedClass)) ?? _savedClass.ToString();
        string zoneName = GetZoneLabel(_savedZoneId);
        _continueSummary = string.Format(
            CultureInfo.InvariantCulture,
            _continueSummaryTemplate,
            className,
            _savedLevel,
            _savedCycle,
            zoneName);
    }

    private string GetZoneLabel(string zoneId)
    {
        if (_localization is null)
        {
            return zoneId;
        }

        return zoneId switch
        {
            "VaelmoorCamp" => _localization.Get("zone.VaelmoorCamp"),
            "CursedWoods" => _localization.Get("zone.CursedWoods"),
            "AshSwamp" => _localization.Get("zone.AshSwamp"),
            _ => zoneId,
        };
    }

    private static string GetClassLocalizationKey(PlayerClass playerClass)
    {
        return playerClass switch
        {
            PlayerClass.Stalker => "class.stalker.name",
            PlayerClass.WitchHunter => "class.witchHunter.name",
            _ => "class.vanguard.name",
        };
    }

    private static bool TryParseClass(string? classId, out PlayerClass playerClass)
    {
        if (Enum.TryParse(classId, ignoreCase: true, out playerClass) && Enum.IsDefined(playerClass))
        {
            return true;
        }

        playerClass = PlayerClass.Vanguard;
        return false;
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
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Left, box.Bottom - BorderThickness, box.Width, BorderThickness), color);
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Left, box.Top, BorderThickness, box.Height), color);
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Right - BorderThickness, box.Top, BorderThickness, box.Height), color);
    }
}
