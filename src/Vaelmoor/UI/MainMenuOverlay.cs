using System.Globalization;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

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
    SaveBrowser = 3,
    VowSelect = 4,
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
/// settings panel and Quit. Keyboard and gamepad navigation share one selection model. Every visible string is
/// cached on construction or a real language/save change, so Update and Draw never format or concatenate strings.
/// </summary>
public sealed class MainMenuOverlay : IDisposable
{
    /// <summary>Number of top-level menu entries.</summary>
    public const int OptionCount = 5;

    /// <summary>Number of class-selection cards.</summary>
    public const int ClassCount = GameStateManager.ClassCount;

    /// <summary>Repeat delay while a navigation axis stays pushed.</summary>
    public const float RepeatDelay = MenuNavigationHelper.InitialRepeatDelay;

    /// <summary>Axis magnitude below which navigation does not move.</summary>
    public const float DeadZone = MenuNavigationHelper.DeadZone;

    private const int PanelPadding = 16;
    private const int BorderThickness = 2;

    private static readonly string[] _classIds = { "Vanguard", "Stalker", "WitchHunter" };

    private static readonly string[] _appearanceClassKeys = { "vanguard", "stalker", "witchhunter" };

    private static readonly string[] _appearanceGenderKeys = { "male", "female" };

    private static readonly string[] _previewDirectionKeys = { "down", "up", "side" };

    private static readonly string[,,] _appearanceNameKeys = BuildAppearanceNameKeys();

    private static readonly string[] _fallbackAffinities = { string.Empty, string.Empty, string.Empty };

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
    private GraphicsDevice? _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly SaveService? _saveService;
    private readonly SettingsService? _settingsService;
    private readonly IReadOnlyDictionary<string, ClassDefinition>? _classes;
    private readonly VowDefinition[] _vowList;
    private readonly string[] _vowRowLabels;
    private readonly string[] _vowDescLabels;
    private readonly List<string> _selectedVowIds = new();
    private int _selectedVowIndex;
    private string _vowTitleLabel = string.Empty;
    private string _vowHintLabel = string.Empty;
    private string _vowBeginLabel = string.Empty;
    private string _vowOnLabel = string.Empty;
    private string _vowOffLabel = string.Empty;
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

    private string _titleLabel = string.Empty;
    private string _subtitleLabel = string.Empty;
    private string _continueEmptyLabel = string.Empty;
    private string _ashenLockedLabel = string.Empty;
    private string _hintLabel = string.Empty;
    private string _classTitleLabel = string.Empty;
    private string _classHintLabel = string.Empty;
    private string _continueSummaryTemplate = string.Empty;
    private string _classStatsOffenseTemplate = string.Empty;
    private string _classStatsDefenseTemplate = string.Empty;
    private string _classAffinityTemplate = string.Empty;
    private string _classStyleTemplate = string.Empty;
    private string _continueSummary = string.Empty;

    private PlayerClass _savedClass = PlayerClass.Vanguard;
    private int _savedLevel = 1;
    private int _savedCycle;
    private string _savedZoneId = string.Empty;
    private bool _hasSavedSummary;
    private int _selectedOption;
    private int _selectedClass;
    private CharacterGender _selectedGender = CharacterGender.Male;
    private int _selectedVariant;
    private int _creatorRow;
    private bool _nameEditing;
    private string _selectedName = PlayerProfileRules.NamePresets[0];
    private int _namePresetIndex;
    private string _creatorClassValue = string.Empty;
    private string _creatorGenderValue = string.Empty;
    private string _creatorAppearanceValue = string.Empty;
    private string _creatorAppearanceName = string.Empty;
    private string _creatorTitles = string.Empty;
    private readonly string[] _creatorRowLabels = { "Class", "Gender", "Appearance", "Name" };
    private string _genderMaleLabel = "Male";
    private string _genderFemaleLabel = "Female";
    private string _appearanceTemplate = "{0} ({1}/8)";
    private string _creatorHintLabel = string.Empty;
    private Texture2D? _previewTexture;
    private string _previewKey = string.Empty;
    private int _previewClassIndex = -1;
    private int _previewGenderIndex = -1;
    private int _previewVariant = -1;
    private string _previewDirection = "down";
    private string _previewDirectionApplied = string.Empty;
    private readonly string[] _previewDirectionLabels = { "Front", "Back", "Profile" };
    private string _previewDirectionLabel = "Front";
    private MenuNavigationHelper _navigation;
    private bool _disposed;

    private IReadOnlyList<SaveSlotSummary> _saveSlots = Array.Empty<SaveSlotSummary>();
    private readonly List<string> _saveSlotLabels = new();
    private int _selectedSaveSlot;
    private bool _saveBrowserDeleteConfirm;
    private bool _saveDeleteWasDown;

    public MainMenuOverlay(
        LocalizationService? localization = null,
        GraphicsDevice? graphicsDevice = null,
        ViewportManager? viewportManager = null,
        SaveService? saveService = null,
        SettingsService? settingsService = null,
        IReadOnlyDictionary<string, ClassDefinition>? classes = null,
        IReadOnlyDictionary<string, VowDefinition>? vows = null)
    {
        _localization = localization;
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _saveService = saveService;
        _settingsService = settingsService;
        _classes = classes;
        _vowList = VowCatalog.GetOrdered(vows);
        _vowRowLabels = new string[_vowList.Length];
        _vowDescLabels = new string[_vowList.Length];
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

    /// <summary>Gender chosen in the character creator (T10.7).</summary>
    public CharacterGender SelectedGender => _selectedGender;

    /// <summary>Appearance preset chosen in the creator, in the 1..8 range (T12.2).</summary>
    public int SelectedAppearanceVariant => _selectedVariant + 1;

    /// <summary>Localized name of the highlighted appearance preset (T12.2).</summary>
    public string SelectedAppearanceName => _creatorAppearanceName;

    /// <summary>Localized label of the preview direction (T12.2).</summary>
    public string PreviewDirectionLabel => _previewDirectionLabel;

    /// <summary>Character name chosen in the creator (T10.7).</summary>
    public string SelectedPlayerName => _selectedName;

    /// <summary>Sprite key currently used for the creator preview (T12.2).</summary>
    public string PreviewKey => _previewKey;

    /// <summary>Alias for the creator preview sprite key (T12.2).</summary>
    public string PreviewSpriteKey => _previewKey;

    /// <summary>Alias for the creator preview texture key (T12.2).</summary>
    public string PreviewTextureKey => _previewKey;

    /// <summary>Loaded preview texture, or null in headless mode (T12.2).</summary>
    public Texture2D? PreviewTexture => _previewTexture;

    /// <summary>Direction shown in the creator preview: down, up, or side (T12.2).</summary>
    public string PreviewDirection => _previewDirection;

    /// <summary>Alias for the preview direction (T12.2).</summary>
    public string SelectedPreviewDirection => _previewDirection;

    /// <summary>Numeric preview direction index: 0 down, 1 up, 2 side (T12.2).</summary>
    public int PreviewDirectionIndex => _previewDirection switch
    {
        "up" => 1,
        "side" => 2,
        _ => 0,
    };

    /// <summary>Cycles the preview direction (T12.2).</summary>
    public void CyclePreviewDirection(int direction = 1)
    {
        int index = Array.IndexOf(_previewDirectionKeys, _previewDirection);
        if (index < 0)
        {
            index = 0;
        }

        index = (index + direction + _previewDirectionKeys.Length) % _previewDirectionKeys.Length;
        _previewDirection = _previewDirectionKeys[index];
        UpdatePreviewDirectionLabel();
        RefreshCreatorValues();
        UpdatePreviewTexture();
    }

    /// <summary>Currently focused creator row: 0 class, 1 gender, 2 appearance, 3 name (T10.7).</summary>
    public int CreatorRow => _creatorRow;

    /// <summary>True while the name row accepts direct keyboard text entry (T10.7).</summary>
    public bool IsNameEditing => _nameEditing;

    /// <summary>True when a valid save slot exists, enabling Continue.</summary>
    public bool CanContinue { get; private set; }

    /// <summary>True once the campaign was completed, unlocking Ashen Pilgrimage (NG+).</summary>
    public bool HasCompletedCampaign { get; private set; }

    /// <summary>Shared settings panel opened from the main menu.</summary>
    public SettingsPanel SettingsPanel => _settingsPanel;

    /// <summary>Pre-formatted continue summary line; empty when no save is available.</summary>
    public string ContinueSummary => _continueSummary;

    /// <summary>Ids of the Run Vows toggled on in the vow selection screen (T22.1).</summary>
    public IReadOnlyList<string> SelectedVowIds
    {
        get
        {
            List<string> ids = new();

            for (int i = 0; i < _vowList.Length; i++)
            {
                if (IsVowSelected(_vowList[i].Id))
                {
                    ids.Add(_vowList[i].Id);
                }
            }

            return ids;
        }
    }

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
        _navigation.Reset();
        _selectedOption = 0;
        EnsureSelectionEnabled();
    }

    /// <summary>Opens the shared settings panel directly.</summary>
    public void OpenSettings()
    {
        Screen = MainMenuScreen.Settings;
        _settingsPanel.Open();
    }

    /// <summary>Opens the class-selection cards. Returns to the main screen on back.</summary>
    public void OpenClassSelect()
    {
        Screen = MainMenuScreen.ClassSelect;
        _selectedClass = Math.Clamp((int)SelectedClass - 1, 0, ClassCount - 1);
        _creatorRow = 0;
        _nameEditing = false;
        _navigation.ResetHorizontal();
        RefreshCreatorValues();
        UpdatePreviewTexture();
    }

    /// <summary>Sets the creator selections explicitly; useful in tests and by custom hosts (T10.7).</summary>
    public void SetCreatorProfile(CharacterGender gender, int appearanceVariant, string? playerName)
    {
        _selectedGender = gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
        _selectedVariant = PlayerProfileRules.ClampVariant(appearanceVariant - 1);
        _selectedName = PlayerProfileRules.NormalizeName(playerName);
        RefreshCreatorValues();
        UpdatePreviewTexture();
    }

    /// <summary>Highlights one class card (0..ClassCount-1).</summary>
    public void SetSelectedClass(PlayerClass playerClass)
    {
        int index = (int)playerClass - 1;
        _selectedClass = Math.Clamp(index, 0, ClassCount - 1);
        UpdatePreviewTexture();
    }

    /// <summary>
    /// Drives the menu. Returns a command when the player activated a top-level action, started a class card or
    /// switched to the Ashen Pilgrimage; sub-screen changes are handled internally.
    /// </summary>
    /// <summary>Opens the Run Vow selection screen with no vows toggled on (T22.1).</summary>
    public void OpenVowSelect()
    {
        Screen = MainMenuScreen.VowSelect;
        _selectedVowIndex = 0;
        _selectedVowIds.Clear();
        _navigation.Reset();
        RefreshVowLabels();
    }

    /// <summary>Sets the toggled vows explicitly; useful in tests and by custom hosts (T22.1).</summary>
    public void SetSelectedVows(IEnumerable<string>? vowIds)
    {
        _selectedVowIds.Clear();

        if (vowIds is not null)
        {
            foreach (string id in vowIds)
            {
                if (!IsVowSelected(id) && VowCatalog.TryGet(null, id, out VowDefinition definition))
                {
                    _selectedVowIds.Add(definition.Id);
                }
            }
        }

        RefreshVowLabels();
    }

    /// <summary>Currently highlighted row of the vow selection screen; the last row is the Begin action (T22.1).</summary>
    public int SelectedVowIndex => _selectedVowIndex;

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
                _navigation.Reset();
            }

            return MainMenuCommand.None;
        }

        if (Screen == MainMenuScreen.ClassSelect)
        {
            MainMenuCommand result = UpdateClassSelect(step, input);

            if (_graphicsDevice is null)
            {
                _graphicsDevice = effectiveGraphics;
            }

            UpdatePreviewTexture();
            return result;
        }

        if (Screen == MainMenuScreen.SaveBrowser)
        {
            return UpdateSaveBrowser(step, input);
        }

        if (Screen == MainMenuScreen.VowSelect)
        {
            return UpdateVowSelect(step, input);
        }

        int vertical = _navigation.ReadVertical(input.MoveDirection.Y, step);

        if (vertical != 0)
        {
            MoveSelection(vertical);
        }

        return input.IsConfirmPressed ? ActivateSelected() : MainMenuCommand.None;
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
        else if (Screen == MainMenuScreen.SaveBrowser)
        {
            DrawSaveBrowser(viewport);
        }
        else if (Screen == MainMenuScreen.VowSelect)
        {
            DrawVowSelect(viewport);
        }
        else
        {
            DrawMain(viewport);
        }

        _spriteBatch.End();
    }

    private MainMenuCommand UpdateVowSelect(float step, InputService input)
    {
        int rowCount = _vowList.Length + 1;
        int vertical = _navigation.ReadVertical(input.MoveDirection.Y, step);

        if (vertical != 0)
        {
            _selectedVowIndex = (_selectedVowIndex + vertical + rowCount) % rowCount;
        }

        if (input.IsConfirmPressed)
        {
            if (_selectedVowIndex >= _vowList.Length)
            {
                return MainMenuCommand.StartNewRun;
            }

            ToggleVow(_vowList[_selectedVowIndex].Id);
            RefreshVowLabels();
            return MainMenuCommand.None;
        }

        if (input.IsBackPressed)
        {
            Screen = MainMenuScreen.ClassSelect;
            _navigation.Reset();
        }

        return MainMenuCommand.None;
    }

    private void ToggleVow(string vowId)
    {
        for (int i = 0; i < _selectedVowIds.Count; i++)
        {
            if (string.Equals(_selectedVowIds[i], vowId, StringComparison.OrdinalIgnoreCase))
            {
                _selectedVowIds.RemoveAt(i);
                return;
            }
        }

        _selectedVowIds.Add(vowId);
    }

    private bool IsVowSelected(string vowId)
    {
        for (int i = 0; i < _selectedVowIds.Count; i++)
        {
            if (string.Equals(_selectedVowIds[i], vowId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void RefreshVowLabels()
    {
        if (_localization is null)
        {
            _vowTitleLabel = "menu.vowSelect.title";
            _vowHintLabel = "menu.vowSelect.hint";
            _vowBeginLabel = "menu.vowSelect.begin";
            _vowOnLabel = "menu.vowSelect.on";
            _vowOffLabel = "menu.vowSelect.off";
        }
        else
        {
            _vowTitleLabel = _localization.Get("menu.vowSelect.title");
            _vowHintLabel = _localization.Get("menu.vowSelect.hint");
            _vowBeginLabel = _localization.Get("menu.vowSelect.begin");
            _vowOnLabel = _localization.Get("menu.vowSelect.on");
            _vowOffLabel = _localization.Get("menu.vowSelect.off");
        }

        for (int i = 0; i < _vowList.Length; i++)
        {
            VowDefinition vow = _vowList[i];
            string name = _localization is null ? vow.Id : _localization.Get(vow.NameKey);
            _vowDescLabels[i] = _localization is null ? vow.DescKey : _localization.Get(vow.DescKey);
            string state = IsVowSelected(vow.Id) ? _vowOnLabel : _vowOffLabel;
            _vowRowLabels[i] = string.Concat(IsVowSelected(vow.Id) ? "[X] " : "[ ] ", name, "  -  ", state);
        }
    }

    private void DrawVowSelect(Point viewport)
    {
        int lineHeight = HudRenderer.LineHeight;
        int panelWidth = Math.Min(HudRenderer.ScaleUi(820), Math.Max(HudRenderer.ScaleUi(200), viewport.X - HudRenderer.ScaleUi(32)));
        int vowRowHeight = (lineHeight * 2) + HudRenderer.ScaleUi(6);
        int panelHeight = (PanelPadding * 2)
            + lineHeight
            + HudRenderer.ScaleUi(8)
            + (_vowList.Length * vowRowHeight)
            + lineHeight
            + HudRenderer.ScaleUi(8)
            + lineHeight;
        Rectangle panel = HudRenderer.AnchorCenter(viewport.X, viewport.Y, panelWidth, panelHeight);
        _spriteBatch!.Draw(_pixel!, panel, _panelColor);
        DrawBorder(panel, _panelBorderColor);

        int x = panel.X + PanelPadding;
        int y = panel.Y + PanelPadding;
        int titleWidth = HudRenderer.MeasureTextWidth(_vowTitleLabel);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _vowTitleLabel, panel.X + ((panel.Width - titleWidth) / 2), y, _titleColor);
        y += lineHeight + HudRenderer.ScaleUi(8);

        for (int i = 0; i < _vowList.Length; i++)
        {
            Rectangle row = new(x, y - HudRenderer.ScaleUi(2), panel.Width - (PanelPadding * 2), vowRowHeight - HudRenderer.ScaleUi(2));
            bool selected = i == _selectedVowIndex;

            if (selected)
            {
                _spriteBatch.Draw(_pixel!, row, _selectionColor);
            }

            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _vowRowLabels[i], x + HudRenderer.ScaleUi(4), y, selected ? _titleColor : _labelColor);
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _vowDescLabels[i], x + HudRenderer.ScaleUi(20), y + lineHeight, _summaryColor);
            y += vowRowHeight;
        }

        bool beginSelected = _selectedVowIndex >= _vowList.Length;
        Rectangle beginRow = new(x, y - HudRenderer.ScaleUi(2), panel.Width - (PanelPadding * 2), lineHeight);

        if (beginSelected)
        {
            _spriteBatch.Draw(_pixel!, beginRow, _selectionColor);
        }

        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _vowBeginLabel, x + HudRenderer.ScaleUi(4), y, beginSelected ? _titleColor : _labelColor);
        y += lineHeight + HudRenderer.ScaleUi(8);

        int hintWidth = HudRenderer.MeasureTextWidth(_vowHintLabel);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _vowHintLabel, panel.X + ((panel.Width - hintWidth) / 2), y, _hintColor);
    }

    private void DrawSaveBrowser(Point viewport)
    {
        Rectangle panel = new Rectangle(40, 40, viewport.X - 80, viewport.Y - 80);
        _spriteBatch!.Draw(_pixel!, panel, _panelColor);
        DrawBorder(panel, _panelBorderColor);

        int y = panel.Y + PanelPadding;
        string title = _localization?.Get("menu.saves.title") ?? string.Empty;
        int titleWidth = HudRenderer.MeasureTextWidth(title);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, title, panel.X + ((panel.Width - titleWidth) / 2), y, _titleColor);
        y += HudRenderer.LineHeight + HudRenderer.ScaleUi(8);

        if (_saveSlots.Count == 0)
        {
            string empty = _localization?.Get("menu.saves.empty") ?? string.Empty;
            int emptyWidth = HudRenderer.MeasureTextWidth(empty);
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, empty, panel.X + ((panel.Width - emptyWidth) / 2), y, _labelColor);
        }
        else
        {
            for (int i = 0; i < _saveSlotLabels.Count; i++)
            {
                Rectangle row = new Rectangle(panel.X + PanelPadding, y, panel.Width - (PanelPadding * 2), HudRenderer.LineHeight);

                if (i == _selectedSaveSlot)
                {
                    _spriteBatch.Draw(_pixel!, new Rectangle(row.X - HudRenderer.ScaleUi(2), row.Y - HudRenderer.ScaleUi(1), row.Width + HudRenderer.ScaleUi(4), HudRenderer.LineHeight), _selectionColor);
                }

                HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _saveSlotLabels[i], row.X, row.Y, i == _selectedSaveSlot ? _titleColor : _labelColor);
                y += HudRenderer.LineHeight + HudRenderer.ScaleUi(4);
            }
        }

        string hint = _saveBrowserDeleteConfirm
            ? (_localization?.Get("menu.saves.confirmDelete") ?? string.Empty)
            : "Enter/A Load  X/Delete Delete  Esc/B Back";
        int hintWidth = HudRenderer.MeasureTextWidth(hint);
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, hint, panel.X + ((panel.Width - hintWidth) / 2), panel.Bottom - PanelPadding - HudRenderer.LineHeight, _hintColor);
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
        _previewTexture?.Dispose();
        _previewTexture = null;
        _spriteBatch?.Dispose();
        _pixel?.Dispose();
    }

    private MainMenuCommand UpdateClassSelect(float step, InputService input)
    {
        if (_nameEditing)
        {
            UpdateNameEditing(input);
            return MainMenuCommand.None;
        }

        int pick = input.ClassSelectionPressed;

        if (pick != 0 && GameStateManager.IsValidClass(pick))
        {
            _selectedClass = pick - 1;
            _creatorRow = 0;
            RefreshCreatorValues();
        }

        if (input.IsAbilityPressed)
        {
            CyclePreviewDirection(1);
        }

        int vertical = _navigation.ReadVertical(input.MoveDirection.Y, step);

        if (vertical != 0)
        {
            _creatorRow = (_creatorRow + vertical + 4) % 4;
            _navigation.ResetHorizontal();
        }

        int horizontal = _navigation.ReadHorizontal(input.MoveDirection.X, step);

        if (horizontal != 0)
        {
            AdjustCreatorRow(horizontal);
        }

        if (input.IsConfirmPressed)
        {
            if (_creatorRow == 3)
            {
                _nameEditing = true;
                RefreshCreatorValues();
                return MainMenuCommand.None;
            }

            OpenVowSelect();
            return MainMenuCommand.None;
        }

        if (input.IsBackPressed)
        {
            Screen = MainMenuScreen.Main;
            _navigation.Reset();
        }

        return MainMenuCommand.None;
    }

    private void AdjustCreatorRow(int direction)
    {
        switch (_creatorRow)
        {
            case 0:
                _selectedClass = (_selectedClass + direction + ClassCount) % ClassCount;
                break;
            case 1:
                _selectedGender = _selectedGender == CharacterGender.Male ? CharacterGender.Female : CharacterGender.Male;
                break;
            case 2:
                _selectedVariant = (_selectedVariant + direction + PlayerProfileRules.AppearanceVariantCount) % PlayerProfileRules.AppearanceVariantCount;
                break;
            case 3:
                CycleNamePreset(direction);
                break;
        }

        RefreshCreatorValues();
    }

    private void CycleNamePreset(int direction)
    {
        int count = PlayerProfileRules.NamePresets.Count;
        _namePresetIndex = (_namePresetIndex + direction + count) % count;
        _selectedName = PlayerProfileRules.NamePresets[_namePresetIndex];
    }

    private void UpdateNameEditing(InputService input)
    {
        if (input.IsBackPressed)
        {
            _nameEditing = false;
            RefreshCreatorValues();
            return;
        }

        if (input.IsConfirmPressed)
        {
            _selectedName = PlayerProfileRules.NormalizeName(_selectedName);
            _nameEditing = false;
            RefreshCreatorValues();
            return;
        }

        bool changed = false;
        ReadOnlySpan<char> typed = input.TypedCharacters;

        if (typed.Length > 0 && _selectedName.Length < 20)
        {
            int room = 20 - _selectedName.Length;
            _selectedName += typed.Length <= room ? typed.ToString() : typed[..room].ToString();
            changed = true;
        }

        if (input.IsBackspacePressed && _selectedName.Length > 0)
        {
            _selectedName = _selectedName[..^1];
            changed = true;
        }

        if (changed)
        {
            RefreshCreatorValues();
        }
    }

    private void OpenSaveBrowser()
    {
        _saveSlots = _saveService is not null ? _saveService.ListSaves() : Array.Empty<SaveSlotSummary>();
        _saveSlotLabels.Clear();

        for (int i = 0; i < _saveSlots.Count; i++)
        {
            SaveSlotSummary slot = _saveSlots[i];
            string zoneLabel = string.IsNullOrWhiteSpace(slot.LastCampfireZoneId) ? "VaelmoorCamp" : slot.LastCampfireZoneId;
            _saveSlotLabels.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0}  {1}  LV {2}  {3}  {4:0}  NG+ {5}",
                string.IsNullOrWhiteSpace(slot.PlayerName) ? "?" : slot.PlayerName,
                slot.ClassId,
                Math.Max(slot.Level, 1),
                zoneLabel,
                slot.PlayTimeSeconds,
                Math.Max(slot.NewGamePlusCycle, 0)));
        }

        _selectedSaveSlot = 0;
        _saveBrowserDeleteConfirm = false;
        Screen = MainMenuScreen.SaveBrowser;
        _navigation.Reset();
    }

    private MainMenuCommand UpdateSaveBrowser(float step, InputService input)
    {
        if (_saveSlots.Count == 0)
        {
            if (input.IsBackPressed || input.IsConfirmPressed)
            {
                Screen = MainMenuScreen.Main;
                _navigation.Reset();
            }

            return MainMenuCommand.None;
        }

        if (_saveBrowserDeleteConfirm)
        {
            if (input.IsConfirmPressed)
            {
                if (_selectedSaveSlot >= 0 && _selectedSaveSlot < _saveSlots.Count)
                {
                    _saveService?.DeleteSlot(_saveSlots[_selectedSaveSlot].SlotId);
                }

                OpenSaveBrowser();
                return MainMenuCommand.None;
            }

            if (input.IsBackPressed)
            {
                _saveBrowserDeleteConfirm = false;
                _navigation.Reset();
            }

            return MainMenuCommand.None;
        }

        int vertical = _navigation.ReadVertical(input.MoveDirection.Y, step);

        if (vertical != 0)
        {
            _selectedSaveSlot = (_selectedSaveSlot + vertical + _saveSlots.Count) % _saveSlots.Count;
        }

        if (input.IsConfirmPressed)
        {
            if (_selectedSaveSlot >= 0 && _selectedSaveSlot < _saveSlots.Count)
            {
                if (_saveService is not null)
                {
                    _saveService.ActiveSlotId = _saveSlots[_selectedSaveSlot].SlotId;
                }

                Screen = MainMenuScreen.Main;
                _navigation.Reset();
                return MainMenuCommand.Continue;
            }
        }

        bool deletePressed = IsDeletePressed(input);

        if (deletePressed)
        {
            _saveBrowserDeleteConfirm = true;
            _navigation.Reset();
        }

        if (input.IsBackPressed)
        {
            Screen = MainMenuScreen.Main;
            _navigation.Reset();
        }

        return MainMenuCommand.None;
    }

    private bool IsDeletePressed(InputService input)
    {
        KeyboardState keyboard = Keyboard.GetState();
        bool down = keyboard.IsKeyDown(Keys.Delete) || keyboard.IsKeyDown(Keys.X);
        bool pressed = down && !_saveDeleteWasDown;
        _saveDeleteWasDown = down;
        return pressed;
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
                OpenSaveBrowser();
                return MainMenuCommand.None;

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
            HudRenderer.ScaleUi(24),
            _titleColor);

        for (int i = 0; i < ClassCount; i++)
        {
            Rectangle card = GetClassCardRect(viewport, i);
            bool selected = i == _selectedClass;
            _spriteBatch!.Draw(_pixel!, card, selected ? _cardSelectedColor : _cardColor);
            DrawBorder(card, selected && _creatorRow == 0 ? _cardSelectedBorderColor : _cardBorderColor);

            int x = card.X + PanelPadding;
            int y = card.Y + PanelPadding;
            Color nameColor = selected ? _titleColor : _labelColor;

            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classNameLabels[i], x, y, nameColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(4);
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classOffenseLines[i], x, y, _labelColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(1);
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classDefenseLines[i], x, y, _labelColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(2);
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _classAffinityLines[i], x, y, _summaryColor);
            y += HudRenderer.LineHeight + HudRenderer.ScaleUi(1);
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _classStyleLines[i], x, y, _summaryColor);
        }

        DrawCreatorPanel(viewport);

        int hintWidth = HudRenderer.MeasureTextWidth(_creatorHintLabel);
        HudRenderer.DrawOverlayText(
            _spriteBatch!,
            _pixel!,
            _creatorHintLabel,
            (viewport.X - hintWidth) / 2,
            viewport.Y - HudRenderer.ScaleUi(28),
            _hintColor);
    }

    private void DrawCreatorPanel(Point viewport)
    {
        Rectangle last = GetClassCardRect(viewport, ClassCount - 1);
        int width = HudRenderer.ScaleUi(305 * ClassCount + 14 * (ClassCount - 1));
        int left = last.Right - width;
        int top = last.Bottom + HudRenderer.ScaleUi(10);
        int previewSize = HudRenderer.ScaleUi(184);
        int panelHeight = Math.Max((PanelPadding * 2) + (HudRenderer.LineHeight * 5), previewSize + (PanelPadding * 2));
        Rectangle panel = new(left, top, width, panelHeight);
        _spriteBatch!.Draw(_pixel!, panel, _panelColor);
        DrawBorder(panel, _panelBorderColor);

        int x = panel.X + PanelPadding;
        int y = panel.Y + PanelPadding;

        for (int row = 0; row < 4; row++)
        {
            bool focused = row == _creatorRow;
            int rowY = y + (row * HudRenderer.LineHeight);
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, _creatorRowLabels[row], x, rowY, focused ? _titleColor : _summaryColor);
            string value = row switch
            {
                0 => _creatorClassValue,
                1 => _creatorGenderValue,
                2 => _creatorAppearanceValue,
                _ => _creatorTitles,
            };
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel!, value, x + HudRenderer.ScaleUi(120), rowY, focused ? _titleColor : _labelColor);
        }

        int previewX = panel.Right - PanelPadding - previewSize;
        int previewY = panel.Y + ((panel.Height - previewSize) / 2);
        Rectangle previewRect = new(previewX, previewY, previewSize, previewSize);
        _spriteBatch.Draw(_pixel!, previewRect, _cardColor);

        if (_previewTexture is not null)
        {
            _spriteBatch.Draw(_previewTexture, previewRect, Color.White);
        }
        else
        {
            int bodyWidth = previewSize / 2;
            int bodyHeight = previewSize * 3 / 4;
            Color tint = _selectedClass == 1 ? Color.ForestGreen : _selectedClass == 2 ? Color.IndianRed : Color.SlateGray;
            _spriteBatch.Draw(
                _pixel!,
                new Rectangle(
                    previewRect.X + ((previewSize - bodyWidth) / 2),
                    previewRect.Y + ((previewSize - bodyHeight) / 2),
                    bodyWidth,
                    bodyHeight),
                tint);
        }

        HudRenderer.DrawOverlayText(
            _spriteBatch,
            _pixel!,
            _previewDirectionLabel,
            previewRect.X + HudRenderer.ScaleUi(6),
            previewRect.Y + HudRenderer.ScaleUi(6),
            _summaryColor);
        DrawBorder(previewRect, _cardBorderColor);
    }

    private void UpdatePreviewTexture()
    {
        int classIndex = Math.Clamp(_selectedClass, 0, ClassCount - 1);
        int genderIndex = _selectedGender == CharacterGender.Female ? 1 : 0;

        if (_previewClassIndex == classIndex
            && _previewGenderIndex == genderIndex
            && _previewVariant == _selectedVariant
            && string.Equals(_previewDirectionApplied, _previewDirection, StringComparison.Ordinal))
        {
            return;
        }

        _previewClassIndex = classIndex;
        _previewGenderIndex = genderIndex;
        _previewVariant = _selectedVariant;
        _previewDirectionApplied = _previewDirection;

        string baseKey = PlayerProfileRules.GetSpriteBaseKey(_classIds[classIndex], _selectedGender, _selectedVariant);
        string key = string.Concat(baseKey, "_", _previewDirection);
        _previewKey = key;
        _previewTexture?.Dispose();
        _previewTexture = null;

        if (_graphicsDevice is null)
        {
            return;
        }

        string path = Path.Combine(AppContext.BaseDirectory, "Content", "Raw", "Sprites", key + ".png");

        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            _previewTexture = Texture2D.FromStream(_graphicsDevice, stream);
        }
        catch (Exception)
        {
            _previewTexture = null;
        }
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
            _creatorHintLabel = "W/S: ROW   A/D: CHANGE   ENTER / A: CONFIRM   ESC / B: BACK";
            RefreshCreatorValues();
            RefreshVowLabels();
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
        _creatorRowLabels[0] = _localization.Get("menu.creator.class");
        _creatorRowLabels[1] = _localization.Get("menu.creator.gender");
        _creatorRowLabels[2] = _localization.Get("menu.creator.appearance");
        _creatorRowLabels[3] = _localization.Get("menu.creator.name");
        _genderMaleLabel = _localization.Get("menu.creator.gender.male");
        _genderFemaleLabel = _localization.Get("menu.creator.gender.female");
        _appearanceTemplate = _localization.Get("menu.creator.appearanceValue");
        _previewDirectionLabels[0] = _localization.Get("menu.creator.preview.down");
        _previewDirectionLabels[1] = _localization.Get("menu.creator.preview.up");
        _previewDirectionLabels[2] = _localization.Get("menu.creator.preview.side");
        UpdatePreviewDirectionLabel();
        _creatorHintLabel = _localization.Get("menu.creator.hint");
        _continueSummaryTemplate = _localization.Get("menu.continueSummary");
        _classStatsOffenseTemplate = _localization.Get("menu.classSelect.statsOffense");
        _classStatsDefenseTemplate = _localization.Get("menu.classSelect.statsDefense");
        _classAffinityTemplate = _localization.Get("menu.classSelect.affinity");
        _classStyleTemplate = _localization.Get("menu.classSelect.style");

        _classNameLabels[0] = _localization.Get("class.vanguard.name");
        _classNameLabels[1] = _localization.Get("class.stalker.name");
        _classNameLabels[2] = _localization.Get("class.witchHunter.name");

        BuildClassLines();
        RefreshCreatorValues();
        RefreshVowLabels();
        RefreshContinueSummary();
    }

    private void RefreshCreatorValues()
    {
        _creatorClassValue = _classNameLabels[Math.Clamp(_selectedClass, 0, ClassCount - 1)];
        _creatorGenderValue = _selectedGender == CharacterGender.Female ? _genderFemaleLabel : _genderMaleLabel;
        _creatorAppearanceName = ResolveAppearanceName();
        _creatorAppearanceValue = string.Format(
            CultureInfo.InvariantCulture,
            _appearanceTemplate,
            _creatorAppearanceName,
            _selectedVariant + 1);
        _creatorTitles = _nameEditing ? _selectedName + "_" : _selectedName;
    }

    private string ResolveAppearanceName()
    {
        int classIndex = Math.Clamp(_selectedClass, 0, ClassCount - 1);
        int genderIndex = _selectedGender == CharacterGender.Female ? 1 : 0;
        int variant = Math.Clamp(_selectedVariant, 0, PlayerProfileRules.AppearanceVariantCount - 1);

        string key = _appearanceNameKeys[classIndex, genderIndex, variant];
        return _localization is not null ? _localization.Get(key) : key;
    }

    private void UpdatePreviewDirectionLabel()
    {
        int index = Array.IndexOf(_previewDirectionKeys, _previewDirection);

        if (index < 0)
        {
            index = 0;
        }

        _previewDirectionLabel = _previewDirectionLabels[index];
    }

    private static string[,,] BuildAppearanceNameKeys()
    {
        string[,,] keys = new string[_appearanceClassKeys.Length, _appearanceGenderKeys.Length, PlayerProfileRules.AppearanceVariantCount];

        for (int c = 0; c < _appearanceClassKeys.Length; c++)
        {
            for (int g = 0; g < _appearanceGenderKeys.Length; g++)
            {
                for (int v = 0; v < PlayerProfileRules.AppearanceVariantCount; v++)
                {
                    keys[c, g, v] = string.Concat(
                        "menu.creator.appearance.",
                        _appearanceClassKeys[c],
                        ".",
                        _appearanceGenderKeys[g],
                        ".",
                        (v + 1).ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        return keys;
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
            "SunkenCatacombs" => _localization.Get("zone.SunkenCatacombs"),
            "CharredAbbey" => _localization.Get("zone.CharredAbbey"),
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
