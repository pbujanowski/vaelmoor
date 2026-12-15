using System.Globalization;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

namespace Vaelmoor.UI;

/// <summary>
/// Minimal greybox HUD (T4.4). Draws the health, stamina and Dread bars, the lantern indicator, the level and
/// localized class name, the active quest tracker in the top-right corner and the interactive inventory overlay
/// that opens with Tab or I.
/// <para>
/// The HUD owns its <see cref="SpriteBatch"/> and one 1x1 pixel texture. Bars, panels and letters are drawn as
/// rectangles, so the HUD needs no font asset and never crashes when content is missing (AGENTS.md fallback rule).
/// All labels come from <see cref="LocalizationService"/>; every label is resolved in the constructor or from the
/// cached data definitions, so neither <see cref="Update"/> nor <see cref="Draw"/> builds strings.
/// </para>
/// <para>
/// The inventory overlay is simple text: the vertical move axis selects a row, and the interact key equips or uses
/// the selected item through <see cref="InventoryService"/>. Selection logic lives in static helpers so it is
/// unit-testable without a graphics device.
/// </para>
/// </summary>
public sealed class HudRenderer : IDisposable
{
    /// <summary>UI scale factor applied for the 1080p HD virtual viewport (T7.1).</summary>
    public const float UiScale = 1.5f;

    /// <summary>Reference virtual viewport width at 1080p.</summary>
    public const int VirtualWidth = Camera2D.VirtualWidth;

    /// <summary>Reference virtual viewport height at 1080p.</summary>
    public const int VirtualHeight = Camera2D.VirtualHeight;

    /// <summary>Width of every vitals bar in 1080p screen pixels (200 * 1.5).</summary>
    public const int BarWidth = 300;

    /// <summary>Height of every vitals bar in 1080p screen pixels (14 * 1.5).</summary>
    public const int BarHeight = 21;

    /// <summary>Height of the thin lantern fuel bar drawn under the Dread bar (T6.4, scaled 1.5x).</summary>
    public const int LanternFuelBarHeight = 8;

    /// <summary>Gap in pixels between the Dread bar and the lantern fuel bar (T6.4, scaled 1.5x).</summary>
    public const int LanternFuelBarGap = 3;

    /// <summary>Radians per second of the crimson Dread pulse at Rattled and Terrified (T6.4).</summary>
    public const float DreadPulseSpeed = 4f;

    /// <summary>Vertical gap between two vitals bars in 1080p screen pixels (8 * 1.5).</summary>
    public const int BarGap = 12;

    /// <summary>Distance of the HUD from the screen edges in 1080p screen pixels (16 * 1.5).</summary>
    public const int Margin = 24;

    /// <summary>Side length of the square lantern indicator in 1080p screen pixels (14 * 1.5).</summary>
    public const int LanternIconSize = 21;

    /// <summary>Width of the active quest tracker panel in 1080p screen pixels (340 * 1.5).</summary>
    public const int QuestPanelWidth = 510;

    /// <summary>Maximum number of active quests shown by the tracker.</summary>
    public const int MaxTrackedQuests = 2;

    /// <summary>Width of the inventory overlay panel in 1080p screen pixels (460 * 1.5).</summary>
    public const int InventoryPanelWidth = 690;

    /// <summary>Maximum number of inventory rows the overlay shows at once.</summary>
    public const int MaxVisibleInventoryRows = 8;

    /// <summary>Pixel scale of the built-in debug font at 1080p (2 * 1.5 = 3).</summary>
    public const int TextScale = 3;

    /// <summary>Width of one glyph cell in font pixels.</summary>
    public const int GlyphWidth = 5;

    /// <summary>Height of one glyph cell in font pixels.</summary>
    public const int GlyphHeight = 7;

    /// <summary>Horizontal gap between two glyph cells in font pixels.</summary>
    public const int GlyphSpacing = 1;

    /// <summary>Seconds the selection waits before it repeats while the vertical axis stays pushed.</summary>
    public const float SelectionRepeatDelay = 0.25f;

    /// <summary>Vertical axis magnitude below which the selection does not move.</summary>
    public const float SelectionDeadZone = 0.5f;

    private const int PanelPadding = 18;
    private const int BorderThickness = 2;

    private static readonly Color _healthColor = new(206, 58, 58);
    private static readonly Color _staminaColor = new(74, 198, 92);
    private static readonly Color _dreadColor = new(148, 78, 206);
    private static readonly Color _dreadRattledColor = new(206, 74, 72);
    private static readonly Color _dreadTerrifiedColor = new(240, 44, 36);
    private static readonly Color _lanternFuelColor = new(226, 158, 48);
    private static readonly Color _barTrackColor = new(24, 20, 30, 220);
    private static readonly Color _panelColor = new(12, 10, 18, 215);
    private static readonly Color _panelBorderColor = new(120, 112, 136);
    private static readonly Color _selectionColor = new(64, 56, 84, 230);
    private static readonly Color _labelColor = new(226, 222, 232);
    private static readonly Color _hintColor = new(160, 156, 170);
    private static readonly Color _lanternLitColor = new(252, 226, 112);
    private static readonly Color _lanternUnlitColor = new(78, 72, 88);
    private static readonly Color _gameOverVeilColor = new(0, 0, 0, 170);
    private static readonly Color _gameOverTitleColor = new(206, 58, 58);

    private static readonly Dictionary<char, string[]> _glyphs = CreateGlyphs();

    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StealthComponent> _stealth;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly LocalizationService _localization;
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
    private readonly InventoryService _inventoryService;
    private readonly QuestService _quests;
    private readonly GraphicsDevice _graphicsDevice;
    private readonly SpriteBatch _spriteBatch;
    private readonly Texture2D _pixel;

    private readonly string _healthLabel;
    private readonly string _staminaLabel;
    private readonly string _dreadLabel;
    private readonly string _lanternLabel;
    private readonly string _levelLabel;
    private readonly string _questHeaderLabel;
    private readonly string _questNoneLabel;
    private readonly string _inventoryTitleLabel;
    private readonly string _inventoryEmptyLabel;
    private readonly string _inventoryHintLabel;
    private readonly string _inventoryCloseLabel;
    private readonly string _gameOverTitleLabel;
    private readonly string _gameOverXpLostLabel;
    private readonly string _gameOverRespawnLabel;

    private float _selectionRepeatTimer;
    private float _elapsedSeconds;

    public HudRenderer(
        EntityManager entities,
        GraphicsDevice graphicsDevice,
        LocalizationService localization,
        IReadOnlyDictionary<string, ItemDefinition> items,
        InventoryService inventoryService,
        QuestService quests)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(inventoryService);
        ArgumentNullException.ThrowIfNull(quests);

        _stats = entities.GetPool<StatsComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _stealth = entities.GetPool<StealthComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _localization = localization;
        _items = items;
        _inventoryService = inventoryService;
        _quests = quests;

        _graphicsDevice = graphicsDevice;
        _spriteBatch = new SpriteBatch(graphicsDevice);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        _healthLabel = localization.Get("hud.health");
        _staminaLabel = localization.Get("hud.stamina");
        _dreadLabel = localization.Get("hud.dread");
        _lanternLabel = localization.Get("hud.lantern");
        _levelLabel = localization.Get("hud.level");
        _questHeaderLabel = localization.Get("hud.quest.header");
        _questNoneLabel = localization.Get("hud.quest.none");
        _inventoryTitleLabel = localization.Get("hud.inventory.title");
        _inventoryEmptyLabel = localization.Get("hud.inventory.empty");
        _inventoryHintLabel = localization.Get("hud.inventory.hint");
        _inventoryCloseLabel = localization.Get("hud.inventory.close");
        _gameOverTitleLabel = localization.Get("hud.gameOver.title");
        _gameOverXpLostLabel = localization.Get("hud.gameOver.xpLost");
        _gameOverRespawnLabel = localization.Get("hud.gameOver.respawn");
    }

    /// <summary>True while the interactive inventory overlay is shown.</summary>
    public bool IsInventoryOpen { get; private set; }

    /// <summary>Selected inventory row; always clamped to the current item count.</summary>
    public int SelectedInventorySlot { get; private set; }

    /// <summary>Height of one text line in 1080p screen pixels, including the gap to the next line.</summary>
    public static int LineHeight => (GlyphHeight * TextScale) + ScaleUi(4);

    /// <summary>Screen advance of one glyph cell, including its spacing.</summary>
    public static int GlyphAdvance => (GlyphWidth + GlyphSpacing) * TextScale;

    /// <summary>Scales a pre-1080p pixel value by <see cref="UiScale"/> (1.5x at 1080p); non-finite scales yield 0.</summary>
    public static int ScaleUi(int basePixels, float scale = UiScale)
    {
        return float.IsFinite(scale)
            ? (int)MathF.Round(basePixels * MathF.Max(scale, 0f))
            : 0;
    }

    /// <summary>
    /// Full-screen veil rectangle in virtual UI units. Covers the whole virtual canvas at any viewport, so a
    /// `1920x1080` canvas is fully veiled even when the window is resized to a pillarboxed aspect ratio.
    /// </summary>
    public static Rectangle GetFullScreenRect(Point virtualViewport)
    {
        // A degenerate axis collapses the veil to nothing instead of a half-covering strip.
        if (virtualViewport.X <= 0 || virtualViewport.Y <= 0)
        {
            return Rectangle.Empty;
        }

        return new Rectangle(0, 0, virtualViewport.X, virtualViewport.Y);
    }

    /// <summary>
    /// Responsive viewport scale factor relative to the <c>1920x1080</c> virtual reference. Returns <c>1.0</c> at
    /// native <c>1080p</c> so 1080p-scaled HUD widgets render pixel-for-pixel without resampling.
    /// </summary>
    public static float GetViewportScale(int viewportWidth, int viewportHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return 1f;
        }

        return Math.Clamp(
            MathF.Min(viewportWidth / (float)VirtualWidth, viewportHeight / (float)VirtualHeight),
            0.5f,
            2f);
    }

    /// <summary>Computes the virtual UI canvas size in 1080p-scaled units for the active viewport.</summary>
    public static Point GetVirtualViewportSize(int viewportWidth, int viewportHeight)
    {
        float scale = GetViewportScale(viewportWidth, viewportHeight);
        return new Point(
            Math.Max(1, (int)MathF.Round(viewportWidth / scale)),
            Math.Max(1, (int)MathF.Round(viewportHeight / scale)));
    }

    /// <summary>Anchors a panel rectangle to the top-right corner of the virtual viewport.</summary>
    public static Rectangle AnchorTopRight(int virtualWidth, int width, int height, int margin)
    {
        return new Rectangle(virtualWidth - margin - width, margin, width, height);
    }

    /// <summary>Anchors a panel rectangle to the geometric center of the virtual viewport.</summary>
    public static Rectangle AnchorCenter(int virtualWidth, int virtualHeight, int width, int height)
    {
        return new Rectangle((virtualWidth - width) / 2, (virtualHeight - height) / 2, width, height);
    }

    /// <summary>Squared pixel width of a text run drawn with the built-in debug font.</summary>
    public static int MeasureTextWidth(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        return (text.Length * GlyphAdvance) - (GlyphSpacing * TextScale);
    }

    /// <summary>
    /// Fill fraction of a bar, clamped to <c>0..1</c>. A non-positive or non-finite maximum, or a non-finite
    /// current value, yields an empty bar instead of a crash or a NaN rectangle.
    /// </summary>
    public static float GetBarFraction(float current, float max)
    {
        if (!float.IsFinite(current) || !float.IsFinite(max) || max <= 0f)
        {
            return 0f;
        }

        return Math.Clamp(current / max, 0f, 1f);
    }

    /// <summary>Clipped fill rectangle of a bar, anchored on its left edge.</summary>
    public static Rectangle GetBarFill(Rectangle bar, float fraction)
    {
        float clamped = float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;
        return new Rectangle(bar.X, bar.Y, (int)MathF.Round(bar.Width * clamped), bar.Height);
    }

    /// <summary>
    /// Moves a list selection by <paramref name="delta"/> and wraps it into <c>0..count-1</c>. An empty list always
    /// reports row zero, and a zero delta only clamps the current row.
    /// </summary>
    public static int WrapSelection(int current, int count, int delta)
    {
        if (count <= 0)
        {
            return 0;
        }

        if (delta == 0)
        {
            return Math.Clamp(current, 0, count - 1);
        }

        int wrapped = (current + delta) % count;
        return wrapped < 0 ? wrapped + count : wrapped;
    }

    /// <summary>Clamps a row index into <c>0..count-1</c>; an empty list reports row zero.</summary>
    public static int ClampSelection(int current, int count)
    {
        return count <= 0 ? 0 : Math.Clamp(current, 0, count - 1);
    }

    /// <summary>
    /// Localization key of a class display name, for example <c>class.vanguard.name</c>. An unknown or empty class
    /// id returns an empty key, so the caller can fall back to the raw id.
    /// </summary>
    public static string GetClassLocalizationKey(string? classId)
    {
        return classId switch
        {
            "Vanguard" => "class.vanguard.name",
            "Stalker" => "class.stalker.name",
            "WitchHunter" => "class.witchHunter.name",
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Localization key of a quest kill target, for example <c>quest.target.beast</c>. An unknown target id returns
    /// an empty key, so the caller falls back to the raw data id.
    /// </summary>
    public static string GetObjectiveTargetKey(string? targetId)
    {
        return targetId switch
        {
            "Beast" => "quest.target.beast",
            "Human" => "quest.target.human",
            "Monster" => "quest.target.monster",
            _ => string.Empty,
        };
    }

    /// <summary>Indicator color of the off-hand lantern: warm yellow while lit, dim grey while unlit.</summary>
    public static Color GetLanternColor(bool isLanternLit)
    {
        return isLanternLit ? _lanternLitColor : _lanternUnlitColor;
    }

    /// <summary>
    /// Color of the Dread bar (T6.4). Composed keeps the calm purple; Rattled and Terrified pulse toward crimson at
    /// <see cref="DreadPulseSpeed"/>, so <paramref name="timeSeconds"/> only shifts the phase of the pulse.
    /// </summary>
    public static Color GetDreadBarColor(DreadThreshold threshold, float timeSeconds)
    {
        if (threshold == DreadThreshold.Composed)
        {
            return _dreadColor;
        }

        Color danger = threshold == DreadThreshold.Terrified ? _dreadTerrifiedColor : _dreadRattledColor;
        float phase = float.IsFinite(timeSeconds) ? timeSeconds : 0f;
        float pulse = 0.5f + (0.5f * MathF.Sin(phase * DreadPulseSpeed * MathF.Tau));
        return Color.Lerp(_dreadColor, danger, pulse);
    }

    /// <summary>Turns the inventory overlay on or off; opening always starts on the first row.</summary>
    public void ToggleInventory()
    {
        IsInventoryOpen = !IsInventoryOpen;
        SelectedInventorySlot = 0;
        _selectionRepeatTimer = 0f;
    }

    /// <summary>
    /// Drives the HUD: the inventory toggle, the row selection with a repeat delay and the equip/use command.
    /// Gameplay keeps running underneath, so only the overlay reacts to these inputs.
    /// </summary>
    public void Update(float dt, InputService input)
    {
        ArgumentNullException.ThrowIfNull(input);

        _elapsedSeconds += MathF.Max(dt, 0f);

        if (input.IsInventoryPressed)
        {
            ToggleInventory();
        }

        if (!IsInventoryOpen)
        {
            return;
        }

        HandleSelection(MathF.Max(dt, 0f), input.MoveDirection.Y);

        if (input.IsInteractPressed)
        {
            TryUseSelectedItem();
        }
    }

    /// <summary>Moves the selection with the repeat delay while the vertical axis stays pushed.</summary>
    public void HandleSelection(float dt, float verticalAxis)
    {
        if (MathF.Abs(verticalAxis) < SelectionDeadZone)
        {
            _selectionRepeatTimer = 0f;
            return;
        }

        if (_selectionRepeatTimer > 0f)
        {
            _selectionRepeatTimer -= dt;

            if (_selectionRepeatTimer > 0f)
            {
                return;
            }
        }

        int count = GetSelectedInventory(out InventoryComponent? inventory) && inventory is not null
            ? inventory.Items.Count
            : 0;
        SelectedInventorySlot = WrapSelection(SelectedInventorySlot, count, verticalAxis > 0f ? 1 : -1);
        _selectionRepeatTimer = SelectionRepeatDelay;
    }

    /// <summary>
    /// Equips or uses the item in the selected row. Consumables are used, weapons, armor and off-hands are equipped,
    /// and quest items are ignored. Returns <see langword="true"/> when the action changed the player.
    /// </summary>
    public bool TryUseSelectedItem()
    {
        if (!IsInventoryOpen || !GetSelectedInventory(out InventoryComponent? inventory))
        {
            return false;
        }

        int player = FindPlayer();

        if (player < 0 || inventory is null || inventory.Items.Count == 0)
        {
            return false;
        }

        SelectedInventorySlot = ClampSelection(SelectedInventorySlot, inventory.Items.Count);
        InventorySlot slot = inventory.Items[SelectedInventorySlot];

        bool applied = TryUseOrEquip(_inventoryService, player, slot.ItemId, _items);

        // Using the last item of a stack removes the row, so the selection has to follow the shorter list.
        SelectedInventorySlot = ClampSelection(SelectedInventorySlot, inventory.Items.Count);
        return applied;
    }

    /// <summary>
    /// Applies one item command through the inventory service: consumables are used, equippable items are equipped,
    /// quest items and unknown ids are ignored. Static so the command is testable without a graphics device.
    /// </summary>
    public static bool TryUseOrEquip(
        InventoryService inventoryService,
        int entityId,
        string? itemId,
        IReadOnlyDictionary<string, ItemDefinition> items)
    {
        ArgumentNullException.ThrowIfNull(inventoryService);
        ArgumentNullException.ThrowIfNull(items);

        if (string.IsNullOrWhiteSpace(itemId) || !items.TryGetValue(itemId, out ItemDefinition? item))
        {
            return false;
        }

        return item.Type switch
        {
            ItemType.Consumable => inventoryService.UseConsumable(entityId, item.Id),
            ItemType.Weapon or ItemType.OffHand or ItemType.Armor => inventoryService.EquipItem(entityId, item.Id),
            _ => false,
        };
    }

    /// <summary>
    /// Main menu option under the class picker, for example <c>Continue</c> when a save slot exists (T5.3).
    /// </summary>
    public void DrawMenuOption(string label)
    {
        if (string.IsNullOrEmpty(label))
        {
            return;
        }

        BeginUiBatch(out Point viewport);

        int width = MeasureTextWidth(label) + (PanelPadding * 2);
        int height = LineHeight + (PanelPadding * 2);
        Rectangle panel = new(
            (viewport.X - width) / 2,
            (viewport.Y / 2) + ScaleUi(80),
            width,
            height);

        DrawPanel(panel);
        DrawText(label, panel.X + PanelPadding, panel.Y + PanelPadding, _labelColor);

        _spriteBatch.End();
    }

    /// <summary>Draws the whole HUD in screen space. Call once per frame while the world is visible.</summary>
    public void Draw()
    {
        BeginUiBatch(out Point viewport);

        int player = FindPlayer();

        if (player >= 0)
        {
            DrawVitals(player);
        }

        DrawQuestTracker(viewport.X);

        if (IsInventoryOpen)
        {
            DrawInventory(player, viewport);
        }

        _spriteBatch.End();
    }

    /// <summary>
    /// Death overlay (T5.2): a dark veil, the death title, the lost experience and the respawn hint. Drawn by the
    /// game on top of the world while <see cref="Systems.PlayerDeathSystem.IsPlayerDead"/> is true.
    /// </summary>
    public void DrawGameOver(int lostXp)
    {
        BeginUiBatch(out Point viewport);

        int widest = Math.Max(MeasureTextWidth(_gameOverTitleLabel), MeasureTextWidth(_gameOverRespawnLabel));
        int panelWidth = Math.Max(widest + (PanelPadding * 2), ScaleUi(260));
        int panelHeight = (PanelPadding * 2) + (LineHeight * 3) + ScaleUi(8);
        Rectangle panel = AnchorCenter(viewport.X, viewport.Y, panelWidth, panelHeight);

        _spriteBatch.Draw(_pixel, GetFullScreenRect(viewport), _gameOverVeilColor);
        DrawPanel(panel);

        int y = panel.Y + PanelPadding;
        DrawText(_gameOverTitleLabel, panel.X + ((panelWidth - MeasureTextWidth(_gameOverTitleLabel)) / 2), y, _gameOverTitleColor);

        y += LineHeight + ScaleUi(4);
        int x = DrawText(_gameOverXpLostLabel, panel.X + PanelPadding, y, _hintColor);
        DrawNumber(lostXp, x + ScaleUi(6), y, _labelColor);

        y += LineHeight;
        DrawText(_gameOverRespawnLabel, panel.X + ((panelWidth - MeasureTextWidth(_gameOverRespawnLabel)) / 2), y, _labelColor);

        _spriteBatch.End();
    }

    private void BeginUiBatch(out Point virtualViewport)
    {
        Viewport current = _graphicsDevice.Viewport;
        float scale = GetViewportScale(current.Width, current.Height);
        virtualViewport = GetVirtualViewportSize(current.Width, current.Height);
        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
    }

    public void Dispose()
    {
        _spriteBatch.Dispose();
        _pixel.Dispose();
    }

    /// <summary>Health, stamina and Dread bars plus the lantern indicator and the level/class line.</summary>
    private void DrawVitals(int player)
    {
        bool hasStats = _stats.TryGet(player, out StatsComponent stats);
        int labelOffsetX = ScaleUi(8);
        int labelOffsetY = -ScaleUi(1);

        int top = Margin;
        Rectangle healthBar = new(Margin, top, BarWidth, BarHeight);
        DrawBar(healthBar, hasStats ? GetBarFraction(stats.CurrentHealth, stats.MaxHealth) : 0f, _healthColor);
        DrawText(_healthLabel, healthBar.Right + labelOffsetX, top + labelOffsetY, _labelColor);

        int staminaTop = top + BarHeight + BarGap;
        Rectangle staminaBar = new(Margin, staminaTop, BarWidth, BarHeight);
        DrawBar(staminaBar, hasStats ? GetBarFraction(stats.CurrentStamina, stats.MaxStamina) : 0f, _staminaColor);
        DrawText(_staminaLabel, staminaBar.Right + labelOffsetX, staminaTop + labelOffsetY, _labelColor);

        int dreadTop = staminaTop + BarHeight + BarGap;
        Rectangle dreadBar = new(Margin, dreadTop, BarWidth, BarHeight);
        DreadThreshold threshold = hasStats ? StealthSystem.GetDreadThreshold(stats.CurrentDread) : DreadThreshold.Composed;
        DrawBar(dreadBar, hasStats ? GetBarFraction(stats.CurrentDread, StatsComponent.MaxDread) : 0f, GetDreadBarColor(threshold, _elapsedSeconds));
        DrawText(_dreadLabel, dreadBar.Right + labelOffsetX, dreadTop + labelOffsetY, _labelColor);

        // Thin amber oil gauge directly under the Dread bar (T6.4).
        int fuelTop = dreadTop + BarHeight + LanternFuelBarGap;
        Rectangle fuelBar = new(Margin, fuelTop, BarWidth, LanternFuelBarHeight);
        DrawBar(fuelBar, hasStats ? GetBarFraction(stats.LanternFuel, StatsComponent.MaxLanternFuel) : 0f, _lanternFuelColor);

        int lanternTop = fuelTop + LanternFuelBarHeight + BarGap;
        bool isLanternLit = _stealth.TryGet(player, out StealthComponent stealth) && stealth.IsLanternLit;
        Rectangle lanternIcon = new(Margin, lanternTop, LanternIconSize, LanternIconSize);
        _spriteBatch.Draw(_pixel, lanternIcon, GetLanternColor(isLanternLit));
        DrawBorder(lanternIcon, BorderThickness, _panelBorderColor);
        DrawText(_lanternLabel, lanternIcon.Right + labelOffsetX, lanternTop + labelOffsetY, _labelColor);

        // Level and localized class name sit under the bars.
        int levelTop = lanternTop + LanternIconSize + labelOffsetX;
        int x = Margin;
        x = DrawText(_levelLabel, x, levelTop, _hintColor);
        x = DrawNumber(hasStats ? stats.Level : 1, x + ScaleUi(6), levelTop, _labelColor);

        string classLabel = GetClassLabel(hasStats ? stats.ClassId : null);

        if (classLabel.Length > 0)
        {
            DrawText(classLabel, x + ScaleUi(12), levelTop, _labelColor);
        }
    }

    /// <summary>Active quest tracker panel in the top-right corner, with one line per objective.</summary>
    private void DrawQuestTracker(int virtualWidth)
    {
        IReadOnlyList<ActiveQuest> active = _quests.ActiveQuests;
        int questCount = Math.Min(active.Count, MaxTrackedQuests);
        int lineCount = 0;

        for (int i = 0; i < questCount; i++)
        {
            lineCount += 1 + active[i].Definition.Objectives.Count;
        }

        if (lineCount == 0)
        {
            lineCount = 1;
        }

        int panelHeight = (PanelPadding * 2) + (LineHeight * (lineCount + 1));
        Rectangle panel = AnchorTopRight(virtualWidth, QuestPanelWidth, panelHeight, Margin);

        DrawPanel(panel);
        DrawText(_questHeaderLabel, panel.X + PanelPadding, panel.Y + PanelPadding, _hintColor);

        int y = panel.Y + PanelPadding + LineHeight;

        if (questCount == 0)
        {
            DrawText(_questNoneLabel, panel.X + PanelPadding, y, _labelColor);
            return;
        }

        for (int i = 0; i < questCount; i++)
        {
            ActiveQuest quest = active[i];
            IReadOnlyList<QuestObjectiveDefinition> objectives = quest.Definition.Objectives;

            DrawText(_localization.Get(quest.Definition.TitleKey), panel.X + PanelPadding, y, _labelColor);
            y += LineHeight;

            for (int j = 0; j < objectives.Count; j++)
            {
                QuestObjectiveDefinition objective = objectives[j];
                int x = DrawText(GetObjectiveLabel(objective), panel.X + PanelPadding + ScaleUi(8), y, _hintColor);
                x = DrawNumber(quest.GetObjectiveProgress(j), x + ScaleUi(6), y, _labelColor);
                x = DrawGlyph('/', x + ScaleUi(4), y, _hintColor);
                DrawNumber(objective.RequiredCount, x + ScaleUi(4), y, _labelColor);
                y += LineHeight;
            }
        }
    }

    /// <summary>Text-only inventory overlay: item rows, a highlighted selection and the equip/use hints.</summary>
    private void DrawInventory(int player, Point virtualViewport)
    {
        InventoryComponent? inventory = null;
        bool hasInventory = player >= 0 && _inventories.TryGet(player, out inventory);
        int itemCount = hasInventory && inventory is not null ? inventory.Items.Count : 0;
        int visibleRows = Math.Min(itemCount, MaxVisibleInventoryRows);
        int bodyRows = Math.Max(visibleRows, 1);

        int panelHeight = (PanelPadding * 3) + (LineHeight * (bodyRows + 4));
        Rectangle panel = AnchorCenter(virtualViewport.X, virtualViewport.Y, InventoryPanelWidth, panelHeight);

        DrawPanel(panel);
        DrawText(_inventoryTitleLabel, panel.X + PanelPadding, panel.Y + PanelPadding, _labelColor);

        int y = panel.Y + PanelPadding + LineHeight + ScaleUi(4);

        if (!hasInventory || itemCount == 0)
        {
            DrawText(_inventoryEmptyLabel, panel.X + PanelPadding, y, _hintColor);
        }
        else
        {
            SelectedInventorySlot = ClampSelection(SelectedInventorySlot, itemCount);
            int firstRow = GetFirstVisibleRow(SelectedInventorySlot, itemCount, MaxVisibleInventoryRows);

            for (int i = 0; i < visibleRows; i++)
            {
                int index = firstRow + i;
                InventorySlot slot = inventory!.Items[index];
                Rectangle row = new(panel.X + PanelPadding, y - ScaleUi(2), InventoryPanelWidth - (PanelPadding * 2), LineHeight);

                if (index == SelectedInventorySlot)
                {
                    _spriteBatch.Draw(_pixel, row, _selectionColor);
                }

                int x = DrawText(GetItemLabel(slot.ItemId), panel.X + PanelPadding + ScaleUi(4), y, _labelColor);

                if (slot.Quantity > 1)
                {
                    x = DrawText("x", x + ScaleUi(8), y, _hintColor);
                    DrawNumber(slot.Quantity, x + ScaleUi(4), y, _labelColor);
                }

                y += LineHeight;
            }
        }

        y = panel.Bottom - PanelPadding - (LineHeight * 2);
        DrawText(_inventoryHintLabel, panel.X + PanelPadding, y, _hintColor);
        DrawText(_inventoryCloseLabel, panel.X + PanelPadding, y + LineHeight, _hintColor);
    }

    /// <summary>
    /// First row drawn when the selection is outside the visible window; keeps the selected row on screen.
    /// </summary>
    public static int GetFirstVisibleRow(int selected, int count, int visibleRows)
    {
        if (count <= visibleRows || visibleRows <= 0)
        {
            return 0;
        }

        int clampedSelected = ClampSelection(selected, count);
        return Math.Clamp(clampedSelected - visibleRows + 1, 0, count - visibleRows);
    }

    private string GetClassLabel(string? classId)
    {
        string key = GetClassLocalizationKey(classId);

        if (key.Length > 0)
        {
            return _localization.Get(key);
        }

        return classId ?? string.Empty;
    }

    private string GetObjectiveLabel(QuestObjectiveDefinition objective)
    {
        string key = GetObjectiveTargetKey(objective.TargetId);

        if (key.Length > 0)
        {
            return _localization.Get(key);
        }

        if (_items.TryGetValue(objective.TargetId, out ItemDefinition? item))
        {
            return _localization.Get(item.NameKey);
        }

        return objective.TargetId;
    }

    private string GetItemLabel(string itemId)
    {
        return _items.TryGetValue(itemId, out ItemDefinition? item)
            ? _localization.Get(item.NameKey)
            : itemId;
    }

    private bool GetSelectedInventory(out InventoryComponent? inventory)
    {
        inventory = null;
        int player = FindPlayer();

        return player >= 0 && _inventories.TryGet(player, out inventory);
    }

    /// <summary>First player entity, or <c>-1</c> when the run did not start yet.</summary>
    private int FindPlayer()
    {
        ReadOnlySpan<int> players = _players.Entities;
        return players.Length > 0 ? players[0] : -1;
    }

    private void DrawBar(Rectangle bar, float fraction, Color color)
    {
        _spriteBatch.Draw(_pixel, bar, _barTrackColor);
        _spriteBatch.Draw(_pixel, GetBarFill(bar, fraction), color);
        DrawBorder(bar, BorderThickness, _panelBorderColor);
    }

    private void DrawPanel(Rectangle panel)
    {
        _spriteBatch.Draw(_pixel, panel, _panelColor);
        DrawBorder(panel, BorderThickness, _panelBorderColor);
    }

    private void DrawBorder(Rectangle box, int thickness, Color color)
    {
        _spriteBatch.Draw(_pixel, new Rectangle(box.Left, box.Top, box.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(box.Left, box.Bottom - thickness, box.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(box.Left, box.Top, thickness, box.Height), color);
        _spriteBatch.Draw(_pixel, new Rectangle(box.Right - thickness, box.Top, thickness, box.Height), color);
    }

    /// <summary>Draws a text run and returns the x coordinate just past its last glyph.</summary>
    private int DrawText(string? text, int x, int y, Color color)
    {
        if (string.IsNullOrEmpty(text))
        {
            return x;
        }

        for (int i = 0; i < text.Length; i++)
        {
            DrawGlyph(text[i], x, y, color);
            x += GlyphAdvance;
        }

        return x - (GlyphSpacing * TextScale);
    }

    /// <summary>Draws a signed integer without allocating a string.</summary>
    private int DrawNumber(int value, int x, int y, Color color)
    {
        Span<char> digits = stackalloc char[12];

        if (!value.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture))
        {
            return x;
        }

        for (int i = 0; i < written; i++)
        {
            DrawGlyph(digits[i], x, y, color);
            x += GlyphAdvance;
        }

        return x - (GlyphSpacing * TextScale);
    }

    private int DrawGlyph(char glyph, int x, int y, Color color)
    {
        if (!_glyphs.TryGetValue(NormalizeGlyph(glyph), out string[]? rows))
        {
            return x;
        }

        for (int row = 0; row < GlyphHeight; row++)
        {
            string bits = rows[row];

            for (int column = 0; column < GlyphWidth; column++)
            {
                if (bits[column] != '#')
                {
                    continue;
                }

                _spriteBatch.Draw(
                    _pixel,
                    new Rectangle(x + (column * TextScale), y + (row * TextScale), TextScale, TextScale),
                    color);
            }
        }

        return x + GlyphAdvance;
    }

    /// <summary>
    /// Maps a character to the uppercase ASCII font cell. Lowercase letters share the uppercase glyph and Nordic
    /// diacritics fold to their base letter, so Polish localization draws correctly. Unknown characters become '?'.
    /// </summary>
    private static char NormalizeGlyph(char glyph)
    {
        char upper = char.ToUpperInvariant(glyph);

        return upper switch
        {
            'Ą' => 'A',
            'Ć' => 'C',
            'Ę' => 'E',
            'Ł' => 'L',
            'Ń' => 'N',
            'Ó' => 'O',
            'Ś' => 'S',
            'Ź' or 'Ż' => 'Z',
            _ => _glyphs.ContainsKey(upper) ? upper : '?',
        };
    }

    private static Dictionary<char, string[]> CreateGlyphs()
    {
        Dictionary<char, string[]> glyphs = new(64);
        Add(glyphs, ' ', ".....", ".....", ".....", ".....", ".....", ".....", ".....");
        Add(glyphs, 'A', ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
        Add(glyphs, 'B', "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
        Add(glyphs, 'C', ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###.");
        Add(glyphs, 'D', "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
        Add(glyphs, 'E', "#####", "#....", "#....", "####.", "#....", "#....", "#####");
        Add(glyphs, 'F', "#####", "#....", "#....", "####.", "#....", "#....", "#....");
        Add(glyphs, 'G', ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".####");
        Add(glyphs, 'H', "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
        Add(glyphs, 'I', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####");
        Add(glyphs, 'J', "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##..");
        Add(glyphs, 'K', "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#");
        Add(glyphs, 'L', "#....", "#....", "#....", "#....", "#....", "#....", "#####");
        Add(glyphs, 'M', "#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#");
        Add(glyphs, 'N', "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
        Add(glyphs, 'O', ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
        Add(glyphs, 'P', "####.", "#...#", "#...#", "####.", "#....", "#....", "#....");
        Add(glyphs, 'Q', ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#");
        Add(glyphs, 'R', "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
        Add(glyphs, 'S', ".####", "#....", "#....", ".###.", "....#", "....#", "####.");
        Add(glyphs, 'T', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
        Add(glyphs, 'U', "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
        Add(glyphs, 'V', "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..");
        Add(glyphs, 'W', "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#");
        Add(glyphs, 'X', "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#");
        Add(glyphs, 'Y', "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..");
        Add(glyphs, 'Z', "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####");
        Add(glyphs, '0', ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###.");
        Add(glyphs, '1', "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
        Add(glyphs, '2', ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####");
        Add(glyphs, '3', "####.", "....#", "....#", ".###.", "....#", "....#", "####.");
        Add(glyphs, '4', "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
        Add(glyphs, '5', "#####", "#....", "#....", "####.", "....#", "....#", "####.");
        Add(glyphs, '6', ".###.", "#....", "#....", "####.", "#...#", "#...#", ".###.");
        Add(glyphs, '7', "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#...");
        Add(glyphs, '8', ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###.");
        Add(glyphs, '9', ".###.", "#...#", "#...#", ".####", "....#", "....#", ".###.");
        Add(glyphs, '.', ".....", ".....", ".....", ".....", ".....", ".##..", ".##..");
        Add(glyphs, ',', ".....", ".....", ".....", ".....", ".##..", "..#..", ".#...");
        Add(glyphs, ':', ".....", ".##..", ".##..", ".....", ".##..", ".##..", ".....");
        Add(glyphs, '/', "....#", "...#.", "...#.", "..#..", ".#...", ".#...", "#....");
        Add(glyphs, '-', ".....", ".....", ".....", "#####", ".....", ".....", ".....");
        Add(glyphs, '+', ".....", "..#..", "..#..", "#####", "..#..", "..#..", ".....");
        Add(glyphs, '!', "..#..", "..#..", "..#..", "..#..", "..#..", ".....", "..#..");
        Add(glyphs, '?', ".###.", "#...#", "....#", "...#.", "..#..", ".....", "..#..");
        Add(glyphs, '\'', "..#..", "..#..", ".....", ".....", ".....", ".....", ".....");
        Add(glyphs, '(', "...#.", "..#..", ".#...", ".#...", ".#...", "..#..", "...#.");
        Add(glyphs, ')', ".#...", "..#..", "...#.", "...#.", "...#.", "..#..", ".#...");
        Add(glyphs, '%', "##..#", "##.#.", "...#.", "..#..", ".#...", ".#.##", "#..##");
        Add(glyphs, '*', ".....", "#.#.#", ".###.", "#####", ".###.", "#.#.#", ".....");
        Add(glyphs, '_', ".....", ".....", ".....", ".....", ".....", ".....", "#####");
        Add(glyphs, '=', ".....", ".....", "#####", ".....", "#####", ".....", ".....");
        Add(glyphs, '<', "...#.", "..#..", ".#...", "#....", ".#...", "..#..", "...#.");
        Add(glyphs, '>', ".#...", "..#..", "...#.", "....#", "...#.", "..#..", ".#...");
        return glyphs;
    }

    private static void Add(Dictionary<char, string[]> glyphs, char glyph, params string[] rows)
    {
        glyphs[glyph] = rows;
    }
}
