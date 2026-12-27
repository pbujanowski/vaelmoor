using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

namespace Vaelmoor.UI;

/// <summary>Tab shown by the field journal overlay (T11.5).</summary>
public enum JournalTab
{
    Quests = 0,
    Map = 1,
    Lore = 2,
}

/// <summary>Kind of one marker on the journal zone map (T11.5).</summary>
public enum JournalMapMarkerKind
{
    Player = 0,
    Campfire = 1,
    Npc = 2,
    Portal = 3,
    EntryPoint = 4,
    Boss = 5,
    Shortcut = 6,
    Prop = 7,
}

/// <summary>One map marker in tile coordinates of the decoded zone layout (T11.5).</summary>
public readonly struct JournalMapMarker
{
    public JournalMapMarker(int tileX, int tileY, JournalMapMarkerKind kind)
    {
        TileX = tileX;
        TileY = tileY;
        Kind = kind;
    }

    public int TileX { get; }

    public int TileY { get; }

    public JournalMapMarkerKind Kind { get; }
}

/// <summary>
/// Field journal overlay (T11.5): a quest log tab and a cached zone map tab. Opening freezes the world through the
/// same input-lock path as the other overlays; M / Left Stick toggles it and Back closes it. Every quest detail line
/// and map snapshot is cached on open, tab switch, language switch or zone change, so Update and Draw do not build
/// strings or allocate. Without a graphics device the overlay stays headless for tests.
/// </summary>
public sealed class JournalOverlay : IDisposable
{
    public const int PanelWidth = 900;
    public const int PanelPadding = 16;
    public const int BorderThickness = 2;
    public const int TabCount = 3;
    public const int QuestListWidth = 300;
    public const int DetailGap = 18;
    private const int MarkerCount = 8;

    private static readonly Color _veilColor = new(0, 0, 0, 160);
    private static readonly Color _panelColor = new(14, 12, 20, 242);
    private static readonly Color _panelBorderColor = new(124, 102, 78);
    private static readonly Color _selectionColor = new(70, 54, 54, 230);
    private static readonly Color _titleColor = new(240, 214, 156);
    private static readonly Color _labelColor = new(232, 224, 208);
    private static readonly Color _hintColor = new(158, 148, 140);
    private static readonly Color _wallColor = new(44, 40, 52);
    private static readonly Color _floorCampColor = new(74, 82, 58);
    private static readonly Color _floorForestColor = new(50, 74, 54);
    private static readonly Color _floorMireColor = new(58, 68, 58);
    private static readonly Color[] _markerColors =
    {
        new(255, 232, 150), // player
        new(255, 152, 70),  // campfire
        new(122, 206, 232), // npc
        new(184, 140, 240), // portal
        new(150, 146, 162), // entry
        new(230, 76, 76),   // boss
        new(120, 220, 150), // shortcut
        new(210, 180, 255), // prop
    };

    private readonly QuestService? _quests;
    private readonly LocalizationService? _localization;
    private readonly ZoneDefinition[] _zoneArray;
    private readonly ZoneTransitionService? _transitions;
    private readonly WorldPropSystem? _props;
    private readonly BestiaryService? _bestiary;
    private readonly VowRunState? _vows;
    private readonly ZoneEcologyService? _ecology;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly ComponentPool<TransformComponent>? _transforms;
    private readonly ComponentPool<PlayerTagComponent>? _players;
    private readonly GraphicsDevice? _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly SpriteBatch? _spriteBatch;
    private readonly Texture2D? _pixel;
    private readonly Dictionary<string, MapSnapshot> _mapCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly string[] _tabLabels = new string[TabCount];
    private readonly string[] _legendLabels = new string[MarkerCount];
    private string _titleLabel = string.Empty;
    private string _hintLabel = string.Empty;
    private string _questsEmptyLabel = string.Empty;
    private string _questNoneLabel = string.Empty;
    private string _giverLabel = string.Empty;
    private string _objectiveLabel = string.Empty;
    private string _rewardLabel = string.Empty;
    private string _prerequisiteLabel = string.Empty;
    private string _chainLabel = string.Empty;
    private string _choiceLabel = string.Empty;
    private string _flagsLabel = string.Empty;
    private string _rewardXpLabel = string.Empty;
    private string _rewardGoldLabel = string.Empty;
    private string _rewardItemsLabel = string.Empty;
    private string _mapEmptyLabel = string.Empty;
    private string _mapLegendLabel = string.Empty;
    private string _loreEmptyLabel = string.Empty;

    private string[] _questIds = Array.Empty<string>();
    private string[] _questTitles = Array.Empty<string>();
    private string[] _questStateLabels = Array.Empty<string>();
    private string[][] _questDetailLines = Array.Empty<string[]>();
    private MapSnapshot? _currentMap;
    private string _builtZoneId = string.Empty;
    private bool _builtEcologyShift;

    private string[] _loreKeys = Array.Empty<string>();
    private string[] _loreTitles = Array.Empty<string>();
    private string[] _loreBodies = Array.Empty<string>();
    private int _loreSelectedIndex;
    private int _selectedIndex;
    private int _scrollOffset;
    private MenuNavigationHelper _navigation;
    private bool _disposed;

    public JournalOverlay(
        QuestService? quests = null,
        LocalizationService? localization = null,
        IReadOnlyDictionary<string, ZoneDefinition>? zones = null,
        ZoneTransitionService? transitions = null,
        WorldPropSystem? props = null,
        BestiaryService? bestiary = null,
        IReadOnlyDictionary<string, ItemDefinition>? items = null,
        EntityManager? entities = null,
        GraphicsDevice? graphicsDevice = null,
        ViewportManager? viewportManager = null,
        VowRunState? vows = null,
        ZoneEcologyService? ecology = null)
    {
        _quests = quests;
        _localization = localization;
        _transitions = transitions;
        _props = props;
        _bestiary = bestiary;
        _vows = vows;
        _ecology = ecology;
        _items = items;
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _transforms = entities?.GetPool<TransformComponent>();
        _players = entities?.GetPool<PlayerTagComponent>();

        List<ZoneDefinition> zoneList = new();

        if (zones is not null)
        {
            foreach (KeyValuePair<string, ZoneDefinition> pair in zones)
            {
                zoneList.Add(pair.Value);
            }
        }

        _zoneArray = zoneList.ToArray();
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

    /// <summary>True while the journal overlay is shown.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Tab currently shown.</summary>
    public JournalTab ActiveTab { get; private set; } = JournalTab.Quests;

    /// <summary>Number of quest rows in the quest tab.</summary>
    public int QuestCount => _questIds.Length;

    /// <summary>Number of discovered lore notes in the lore tab.</summary>
    public int LoreCount => _loreKeys.Length;

    /// <summary>Selected lore note key, or an empty string when there are none.</summary>
    public string SelectedLoreKey => _loreKeys.Length == 0 ? string.Empty : _loreKeys[Math.Clamp(_loreSelectedIndex, 0, _loreKeys.Length - 1)];

    /// <summary>Cached localized title of the selected lore note.</summary>
    public string SelectedLoreTitle => _loreTitles.Length == 0 ? string.Empty : _loreTitles[Math.Clamp(_loreSelectedIndex, 0, _loreTitles.Length - 1)];

    /// <summary>Cached localized body of the selected lore note.</summary>
    public string SelectedLoreBody => _loreBodies.Length == 0 ? string.Empty : _loreBodies[Math.Clamp(_loreSelectedIndex, 0, _loreBodies.Length - 1)];

    /// <summary>Selected quest row index.</summary>
    public int SelectedIndex => _questIds.Length == 0 ? 0 : Math.Clamp(_selectedIndex, 0, _questIds.Length - 1);

    /// <summary>Current pixel scroll offset of the quest detail pane (T14.5).</summary>
    public int ScrollOffset => _scrollOffset;

    /// <summary>Largest valid pixel scroll offset of the quest detail pane, updated on draw (T14.5).</summary>
    public int MaxScrollOffset { get; private set; }

    /// <summary>Width of the wrapped quest detail pane for a panel of <paramref name="panelWidth"/> layout units.</summary>
    public static int GetDetailPaneWidth(int panelWidth)
    {
        return Math.Max(1, panelWidth - (PanelPadding * 2) - QuestListWidth - HudRenderer.ScaleUi(12));
    }

    /// <summary>Scrolls the quest detail pane by <paramref name="deltaLines"/> lines (T14.5).</summary>
    public void ScrollLines(int deltaLines)
    {
        _scrollOffset = Math.Max(0, _scrollOffset + (deltaLines * HudRenderer.LineHeight));
    }

    /// <summary>Selected quest id, or an empty string when there are no quests.</summary>
    public string SelectedQuestId => _questIds.Length == 0 ? string.Empty : _questIds[SelectedIndex];

    /// <summary>Cached localized title of the selected quest.</summary>
    public string SelectedQuestTitle => _questTitles.Length == 0 ? string.Empty : _questTitles[SelectedIndex];

    /// <summary>Cached localized state of the selected quest.</summary>
    public string SelectedQuestStateLabel => _questStateLabels.Length == 0 ? string.Empty : _questStateLabels[SelectedIndex];

    /// <summary>Cached detail lines of the selected quest.</summary>
    public IReadOnlyList<string> SelectedQuestDetailLines =>
        _questDetailLines.Length == 0 ? Array.Empty<string>() : _questDetailLines[SelectedIndex];

    /// <summary>True when the map snapshot of the active zone is built.</summary>
    public bool HasMap => _currentMap is not null;

    /// <summary>Width in tiles of the cached map, or zero when no map is built.</summary>
    public int MapWidth => _currentMap?.Layout.Width ?? 0;

    /// <summary>Height in tiles of the cached map, or zero when no map is built.</summary>
    public int MapHeight => _currentMap?.Layout.Height ?? 0;

    /// <summary>Number of markers of the cached map.</summary>
    public int MapMarkerCount => _currentMap?.Markers.Length ?? 0;

    /// <summary>Zone id of the cached map, or an empty string when no map is built.</summary>
    public string MapZoneId => _currentMap?.ZoneId ?? string.Empty;

    /// <summary>Localized zone name of the cached map.</summary>
    public string MapZoneName => _currentMap?.ZoneName ?? string.Empty;

    /// <summary>Localized ecology omen shown on the cached map when a zone shift is active (T23.1).</summary>
    public string MapOmenText => _currentMap?.OmenText ?? string.Empty;

    /// <summary>Localization key of the readable quest state label.</summary>
    public static string GetStateLocalizationKey(QuestState state)
    {
        return state switch
        {
            QuestState.InProgress => "hud.quest.state.inProgress",
            QuestState.ReadyToTurnIn => "hud.quest.state.ready",
            QuestState.Completed => "hud.quest.state.completed",
            QuestState.Locked => "hud.quest.state.locked",
            _ => "hud.quest.state.available",
        };
    }

    /// <summary>Opens the journal, resets selection and rebuilds the cached quest rows and map.</summary>
    public void Open()
    {
        IsOpen = true;
        ActiveTab = JournalTab.Quests;
        _selectedIndex = 0;
        _scrollOffset = 0;
        MaxScrollOffset = 0;
        _navigation.Reset();
        _mapCache.Clear();
        _builtZoneId = string.Empty;
        _builtEcologyShift = false;
        _currentMap = null;
        RebuildQuestCache();
        RebuildLoreCache();

        if (ActiveTab == JournalTab.Map)
        {
            EnsureMapSnapshot();
        }
    }

    /// <summary>Closes the journal and releases the reserved navigation timers.</summary>
    public void Close()
    {
        IsOpen = false;
        _navigation.Reset();
    }

    /// <summary>Opens the journal when closed and closes it when open.</summary>
    public void Toggle()
    {
        if (IsOpen)
        {
            Close();
        }
        else
        {
            Open();
        }
    }

    /// <summary>Selects a quest row by id; returns false when the id is not in the journal.</summary>
    public bool SelectQuest(string questId)
    {
        for (int i = 0; i < _questIds.Length; i++)
        {
            if (string.Equals(_questIds[i], questId, StringComparison.OrdinalIgnoreCase))
            {
                _selectedIndex = i;
                return true;
            }
        }

        return false;
    }

    /// <summary>Switches to a specific tab and refreshes its cache.</summary>
    public void SetTab(JournalTab tab)
    {
        if (ActiveTab == tab)
        {
            return;
        }

        ActiveTab = tab;
        _scrollOffset = 0;
        MaxScrollOffset = 0;
        _navigation.ResetVertical();

        if (tab == JournalTab.Map)
        {
            EnsureMapSnapshot();
        }

        if (tab == JournalTab.Lore)
        {
            RebuildLoreCache();
        }
    }

    /// <summary>Drives the journal toggle, back-close, tab switching and quest selection.</summary>
    public void Update(float dt, InputService input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.IsJournalPressed)
        {
            Toggle();
        }

        if (!IsOpen)
        {
            return;
        }

        if (input.IsBackPressed)
        {
            Close();
            return;
        }

        float step = MathF.Max(dt, 0f);
        int horizontal = _navigation.ReadHorizontal(input.MoveDirection.X, step);

        if (horizontal != 0)
        {
            SetTab((JournalTab)((((int)ActiveTab + (horizontal > 0 ? 1 : -1)) + TabCount) % TabCount));
        }

        if (ActiveTab == JournalTab.Quests)
        {
            if (input.IsScrollUpPressed)
            {
                ScrollLines(-1);
            }

            if (input.IsScrollDownPressed)
            {
                ScrollLines(1);
            }

            int vertical = _navigation.ReadVertical(input.MoveDirection.Y, step);

            if (_questIds.Length > 0 && vertical != 0)
            {
                _selectedIndex = (_selectedIndex + vertical + _questIds.Length) % _questIds.Length;
                _scrollOffset = 0;
            }
        }
        else if (ActiveTab == JournalTab.Lore)
        {
            if (input.IsScrollUpPressed)
            {
                ScrollLines(-1);
            }

            if (input.IsScrollDownPressed)
            {
                ScrollLines(1);
            }

            int vertical = _navigation.ReadVertical(input.MoveDirection.Y, step);

            if (_loreKeys.Length > 0 && vertical != 0)
            {
                _loreSelectedIndex = (_loreSelectedIndex + vertical + _loreKeys.Length) % _loreKeys.Length;
                _scrollOffset = 0;
            }
        }
        else
        {
            _navigation.ResetVertical();
            EnsureMapSnapshotIfZoneChanged();
        }
    }

    /// <summary>Builds the map snapshot of the active zone when it is not built yet (also used by headless tests).</summary>
    public void EnsureMapSnapshot()
    {
        if (_transitions?.ActiveZone is null)
        {
            _currentMap = null;
            return;
        }

        string zoneId = _transitions.ActiveZoneId;
        bool shiftActive = _ecology?.IsShiftActive(zoneId) == true;
        string cacheKey = shiftActive ? zoneId + "|shift" : zoneId + "|baseline";

        if (_mapCache.TryGetValue(cacheKey, out MapSnapshot? cached))
        {
            _currentMap = cached;
            _builtZoneId = zoneId;
            _builtEcologyShift = shiftActive;
            return;
        }

        MapSnapshot snapshot = BuildMapSnapshot(_transitions.ActiveZone, _transitions.ActiveLayout, shiftActive);
        _mapCache[cacheKey] = snapshot;
        _currentMap = snapshot;
        _builtZoneId = zoneId;
        _builtEcologyShift = shiftActive;
    }

    /// <summary>Marker of the cached map by index, clamped to the valid range.</summary>
    public JournalMapMarker GetMapMarker(int index)
    {
        if (_currentMap is null || _currentMap.Markers.Length == 0)
        {
            return default;
        }

        return _currentMap.Markers[Math.Clamp(index, 0, _currentMap.Markers.Length - 1)];
    }

    /// <summary>Draws the overlay when open and a graphics device exists.</summary>
    public void Draw()
    {
        if (!IsOpen || _spriteBatch is null || _pixel is null)
        {
            return;
        }

        OverlayLayout.ResolveViewport(_graphicsDevice, _viewportManager, out Point viewport, out float scale);
        Point viewportPixels = new(
            Math.Max(1, (int)MathF.Round(viewport.X * scale)),
            Math.Max(1, (int)MathF.Round(viewport.Y * scale)));
        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        int lineHeight = HudRenderer.LineHeight;
        int panelHeight = Math.Min(viewport.Y - (PanelPadding * 2), 680);
        int panelWidth = Math.Min(PanelWidth, viewport.X - (PanelPadding * 2));
        Rectangle panel = HudRenderer.AnchorCenter(viewport.X, viewport.Y, panelWidth, panelHeight);

        _spriteBatch.Begin(
            samplerState: SamplerState.PointClamp,
            rasterizerState: UiTextLayout.ScissorRasterizerState,
            transformMatrix: transform);

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        }

        _spriteBatch.Draw(_pixel, HudRenderer.GetFullScreenRect(viewport), _veilColor);
        _spriteBatch.Draw(_pixel, panel, _panelColor);
        DrawBorder(panel);

        int x = panel.X + PanelPadding;
        int y = panel.Y + PanelPadding;
        HudRenderer.DrawOverlayText(_spriteBatch, _pixel, _titleLabel, x, y, _titleColor);
        y += lineHeight + HudRenderer.ScaleUi(2);
        DrawTabs(x, y, lineHeight);
        y += lineHeight + HudRenderer.ScaleUi(6);

        if (ActiveTab == JournalTab.Quests)
        {
            DrawQuests(panel, x, y, lineHeight, scale, viewportPixels);
        }
        else if (ActiveTab == JournalTab.Lore)
        {
            DrawLore(panel, x, y, lineHeight, scale, viewportPixels);
        }
        else
        {
            DrawMap(panel, x, y, lineHeight);
        }

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        }

        HudRenderer.DrawOverlayText(
            _spriteBatch,
            _pixel,
            _hintLabel,
            panel.X + PanelPadding,
            panel.Bottom - PanelPadding - lineHeight,
            _hintColor);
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

        _spriteBatch?.Dispose();
        _pixel?.Dispose();
    }

    private void DrawTabs(int x, int y, int lineHeight)
    {
        int tabWidth = (PanelWidth - (PanelPadding * 2)) / TabCount;

        for (int i = 0; i < TabCount; i++)
        {
            Rectangle row = new(x + (i * tabWidth), y - HudRenderer.ScaleUi(1), tabWidth - HudRenderer.ScaleUi(4), lineHeight);
            bool selected = i == (int)ActiveTab;

            if (selected)
            {
                _spriteBatch!.Draw(_pixel!, row, _selectionColor);
            }

            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _tabLabels[i], row.X + HudRenderer.ScaleUi(4), y, selected ? _titleColor : _hintColor);
        }
    }

    private void DrawQuests(Rectangle panel, int x, int y, int lineHeight, float scale, Point viewportPixels)
    {
        int bottom = panel.Bottom - PanelPadding - lineHeight - HudRenderer.ScaleUi(6);

        if (_questIds.Length == 0)
        {
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _questsEmptyLabel, x, y, _hintColor);
            return;
        }

        int detailX = x + QuestListWidth + HudRenderer.ScaleUi(12);
        int visibleRows = Math.Max(1, (bottom - y) / lineHeight);
        int firstRow = Math.Max(0, Math.Min(SelectedIndex, _questIds.Length - visibleRows));
        Rectangle listClip = new(
            x - HudRenderer.ScaleUi(2),
            y - HudRenderer.ScaleUi(1),
            Math.Max(1, detailX - HudRenderer.ScaleUi(6) - (x - HudRenderer.ScaleUi(2))),
            Math.Max(1, bottom - (y - HudRenderer.ScaleUi(1))));

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = UiTextLayout.GetScissorRectangle(listClip, scale, viewportPixels);
        }

        for (int i = 0; i < visibleRows && firstRow + i < _questIds.Length; i++)
        {
            int index = firstRow + i;
            int rowY = y + (i * lineHeight);

            if (index == SelectedIndex)
            {
                _spriteBatch!.Draw(_pixel!, new Rectangle(x - HudRenderer.ScaleUi(2), rowY - HudRenderer.ScaleUi(1), QuestListWidth, lineHeight), _selectionColor);
            }

            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _questTitles[index], x, rowY, index == SelectedIndex ? _titleColor : _labelColor);
        }

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        }

        int detailY = y;
        int detailWidth = Math.Max(1, panel.Right - PanelPadding - detailX);
        Rectangle detail = new(detailX, detailY, detailWidth, Math.Max(1, bottom - detailY));

        if (_questDetailLines.Length == 0)
        {
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _questNoneLabel, detailX, detailY, _hintColor);
            return;
        }

        string[] lines = _questDetailLines[SelectedIndex];
        int contentHeight = 0;

        for (int i = 0; i < lines.Length; i++)
        {
            contentHeight += CountWrapped(lines[i], detailWidth) * lineHeight;
        }

        MaxScrollOffset = UiTextLayout.MaxScrollOffset(contentHeight, detail.Height);
        _scrollOffset = UiTextLayout.ClampScroll(_scrollOffset, contentHeight, detail.Height);

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = UiTextLayout.GetScissorRectangle(detail, scale, viewportPixels);
        }

        int drawY = detailY - _scrollOffset;
        Span<TextLineSlice> slices = stackalloc TextLineSlice[64];

        for (int i = 0; i < lines.Length; i++)
        {
            int count = UiTextLayout.WrapText(lines[i], detailWidth, 1f, slices);
            int stored = Math.Min(count, slices.Length);
            Color color = i == 0 ? _titleColor : _labelColor;

            for (int j = 0; j < stored; j++)
            {
                if (drawY + lineHeight > detailY && drawY < bottom)
                {
                    TextLineSlice slice = slices[j];
                    HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, lines[i], slice.Start, slice.Length, detailX, drawY, color);
                }

                drawY += lineHeight;
            }

            if (count > stored)
            {
                drawY += (count - stored) * lineHeight;
            }

            if (drawY - _scrollOffset >= detailY + contentHeight + lineHeight)
            {
                break;
            }
        }

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        }
    }

    private static int CountWrapped(string? text, int width)
    {
        return string.IsNullOrEmpty(text) ? 0 : UiTextLayout.WrapText(text, width, 1f, Span<TextLineSlice>.Empty);
    }

    private void DrawMap(Rectangle panel, int x, int y, int lineHeight)
    {
        int bottom = panel.Bottom - PanelPadding - lineHeight - HudRenderer.ScaleUi(6);

        if (_currentMap is null || _currentMap.Layout.IsEmpty)
        {
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _mapEmptyLabel, x, y, _hintColor);
            return;
        }

        ZoneMapLayout layout = _currentMap.Layout;
        int legendHeight = lineHeight * 2;
        bool hasOmen = !string.IsNullOrWhiteSpace(_currentMap.OmenText);
        int omenHeight = hasOmen ? lineHeight * 2 : 0;
        int mapTop = y + lineHeight;
        int mapHeight = Math.Max(1, bottom - mapTop - legendHeight - omenHeight - HudRenderer.ScaleUi(4));
        int mapWidth = panel.Width - (PanelPadding * 2);
        int cell = Math.Max(1, Math.Min(mapWidth / Math.Max(layout.Width, 1), mapHeight / Math.Max(layout.Height, 1)));
        int drawWidth = layout.Width * cell;
        int drawHeight = layout.Height * cell;
        int mapX = x + ((mapWidth - drawWidth) / 2);
        int mapY = mapTop + ((mapHeight - drawHeight) / 2);

        HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _currentMap.ZoneName, x, y, _titleColor);

        if (hasOmen)
        {
            UiTextLayout.DrawWrapped(
                _spriteBatch!,
                _pixel!,
                _currentMap.OmenText,
                x,
                mapTop + mapHeight + HudRenderer.ScaleUi(2),
                mapWidth,
                lineHeight,
                2,
                0,
                _labelColor);
        }
        ReadOnlySpan<ZoneTile> tiles = layout.Tiles;

        for (int tileY = 0; tileY < layout.Height; tileY++)
        {
            for (int tileX = 0; tileX < layout.Width; tileX++)
            {
                ZoneTile tile = tiles[(tileY * layout.Width) + tileX];

                if (tile == ZoneTile.Empty)
                {
                    continue;
                }

                _spriteBatch!.Draw(
                    _pixel!,
                    new Rectangle(mapX + (tileX * cell), mapY + (tileY * cell), cell, cell),
                    tile == ZoneTile.Wall ? _wallColor : _currentMap.FloorColor);
            }
        }

        int markerSize = Math.Max(3, Math.Min(cell, HudRenderer.ScaleUi(6)));

        for (int i = 0; i < _currentMap.Markers.Length; i++)
        {
            JournalMapMarker marker = _currentMap.Markers[i];
            int size = marker.Kind == JournalMapMarkerKind.Player ? markerSize + 2 : markerSize;
            int markerX = mapX + (marker.TileX * cell) + (cell / 2) - (size / 2);
            int markerY = mapY + (marker.TileY * cell) + (cell / 2) - (size / 2);
            _spriteBatch!.Draw(_pixel!, new Rectangle(markerX, markerY, size, size), _markerColors[(int)marker.Kind]);
        }

        int legendY = bottom - legendHeight + HudRenderer.ScaleUi(2);
        HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _mapLegendLabel, x, legendY, _hintColor);
        int columnWidth = mapWidth / 4;
        int legendStartY = legendY + lineHeight;

        for (int i = 0; i < MarkerCount; i++)
        {
            int column = i % 4;
            int row = i / 4;
            int itemX = x + (column * columnWidth);
            int itemY = legendStartY + (row * lineHeight);
            _spriteBatch!.Draw(_pixel!, new Rectangle(itemX, itemY + HudRenderer.ScaleUi(3), HudRenderer.ScaleUi(6), HudRenderer.ScaleUi(6)), _markerColors[i]);
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _legendLabels[i], itemX + HudRenderer.ScaleUi(10), itemY, _labelColor);
        }
    }

    private void DrawLore(Rectangle panel, int x, int y, int lineHeight, float scale, Point viewportPixels)
    {
        int bottom = panel.Bottom - PanelPadding - lineHeight - HudRenderer.ScaleUi(6);

        if (_loreKeys.Length == 0)
        {
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _loreEmptyLabel, x, y, _hintColor);
            return;
        }

        int detailX = x + QuestListWidth + HudRenderer.ScaleUi(12);
        int visibleRows = Math.Max(1, (bottom - y) / lineHeight);
        int firstRow = Math.Max(0, Math.Min(_loreSelectedIndex, _loreKeys.Length - visibleRows));
        Rectangle listClip = new(
            x - HudRenderer.ScaleUi(2),
            y - HudRenderer.ScaleUi(1),
            Math.Max(1, detailX - HudRenderer.ScaleUi(6) - (x - HudRenderer.ScaleUi(2))),
            Math.Max(1, bottom - (y - HudRenderer.ScaleUi(1))));

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = UiTextLayout.GetScissorRectangle(listClip, scale, viewportPixels);
        }

        for (int i = 0; i < visibleRows && firstRow + i < _loreKeys.Length; i++)
        {
            int index = firstRow + i;
            int rowY = y + (i * lineHeight);

            if (index == _loreSelectedIndex)
            {
                _spriteBatch!.Draw(_pixel!, new Rectangle(x - HudRenderer.ScaleUi(2), rowY - HudRenderer.ScaleUi(1), QuestListWidth, lineHeight), _selectionColor);
            }

            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _loreTitles[index], x, rowY, index == _loreSelectedIndex ? _titleColor : _labelColor);
        }

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        }

        int detailY = y;
        int detailWidth = Math.Max(1, panel.Right - PanelPadding - detailX);
        Rectangle detail = new(detailX, detailY, detailWidth, Math.Max(1, bottom - detailY));

        string title = _loreTitles.Length == 0 ? string.Empty : _loreTitles[Math.Clamp(_loreSelectedIndex, 0, _loreTitles.Length - 1)];
        string body = _loreBodies.Length == 0 ? string.Empty : _loreBodies[Math.Clamp(_loreSelectedIndex, 0, _loreBodies.Length - 1)];

        if (string.IsNullOrEmpty(body))
        {
            HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, _loreEmptyLabel, detailX, detailY, _hintColor);
            return;
        }

        int contentHeight = CountWrapped(title, detailWidth) * lineHeight + CountWrapped(body, detailWidth) * lineHeight;
        MaxScrollOffset = UiTextLayout.MaxScrollOffset(contentHeight, detail.Height);
        _scrollOffset = UiTextLayout.ClampScroll(_scrollOffset, contentHeight, detail.Height);

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = UiTextLayout.GetScissorRectangle(detail, scale, viewportPixels);
        }

        int drawY = detailY - _scrollOffset;
        Span<TextLineSlice> slices = stackalloc TextLineSlice[64];

        for (int pass = 0; pass < 2; pass++)
        {
            string text = pass == 0 ? title : body;
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            int count = UiTextLayout.WrapText(text, detailWidth, 1f, slices);
            int stored = Math.Min(count, slices.Length);
            Color color = pass == 0 ? _titleColor : _labelColor;

            for (int j = 0; j < stored; j++)
            {
                if (drawY + lineHeight > detailY && drawY < bottom)
                {
                    TextLineSlice slice = slices[j];
                    HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, text, slice.Start, slice.Length, detailX, drawY, color);
                }

                drawY += lineHeight;
            }

            if (count > stored)
            {
                drawY += (count - stored) * lineHeight;
            }
        }

        if (_graphicsDevice is not null)
        {
            _graphicsDevice.ScissorRectangle = new Rectangle(0, 0, viewportPixels.X, viewportPixels.Y);
        }
    }

    private void EnsureMapSnapshotIfZoneChanged()
    {
        string zoneId = _transitions?.ActiveZoneId ?? string.Empty;
        bool shiftActive = _ecology?.IsShiftActive(zoneId) == true;

        if (!string.Equals(zoneId, _builtZoneId, StringComparison.OrdinalIgnoreCase)
            || shiftActive != _builtEcologyShift
            || _currentMap is null)
        {
            EnsureMapSnapshot();
        }
    }

    private void RebuildLoreCache()
    {
        List<string> keys = new();
        List<string> titles = new();
        List<string> bodies = new();

        // Active Run Vows are listed in the existing Lore layout: name as title and the authored flavor as body (T22.1).
        if (_vows is not null)
        {
            IReadOnlyList<string> activeVows = _vows.ActiveVowIds;

            for (int i = 0; i < activeVows.Count; i++)
            {
                if (!VowCatalog.TryGet(null, activeVows[i], out VowDefinition vow))
                {
                    continue;
                }

                string vowKey = "vow." + vow.Id;

                if (keys.Contains(vowKey, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                keys.Add(vowKey);
                titles.Add(Resolve(vow.NameKey));
                bodies.Add(Resolve(vow.FlavorKey));
            }
        }

        // Global bestiary completion unlocks the authored closing epilogue in the Lore tab (T22.4).
        if (_bestiary is not null && _bestiary.IsEpilogueUnlocked && !keys.Contains("bestiary.epilogue", StringComparer.OrdinalIgnoreCase))
        {
            keys.Add("bestiary.epilogue");
            titles.Add(Resolve(_bestiary.EpilogueTitleKey));
            bodies.Add(Resolve(_bestiary.EpilogueTextKey));
        }

        for (int i = 0; i < _zoneArray.Length; i++)
        {
            ZoneDefinition zone = _zoneArray[i];

            for (int j = 0; j < zone.Props.Count; j++)
            {
                ZonePropDefinition prop = zone.Props[j];

                if (prop.Kind != WorldPropKind.LoreTablet || string.IsNullOrWhiteSpace(prop.LoreKey))
                {
                    continue;
                }

                if (!IsLoreDiscovered(prop))
                {
                    continue;
                }

                if (!keys.Contains(prop.LoreKey, StringComparer.OrdinalIgnoreCase))
                {
                    keys.Add(prop.LoreKey);
                    titles.Add(Resolve(prop.LoreKey + ".title"));
                    bodies.Add(Resolve(prop.LoreKey + ".body"));
                }
            }
        }

        _loreKeys = keys.Count == 0 ? Array.Empty<string>() : keys.ToArray();
        _loreTitles = titles.Count == 0 ? Array.Empty<string>() : titles.ToArray();
        _loreBodies = bodies.Count == 0 ? Array.Empty<string>() : bodies.ToArray();
        _loreSelectedIndex = keys.Count == 0 ? 0 : Math.Clamp(_loreSelectedIndex, 0, keys.Count - 1);
    }

    private bool IsLoreDiscovered(ZonePropDefinition prop)
    {
        if (_bestiary is not null && !string.IsNullOrWhiteSpace(prop.LoreKey))
        {
            return _bestiary.GetKnowledgePoints(prop.LoreKey) > 0;
        }

        return false;
    }

    private void RebuildQuestCache()
    {
        if (_quests is null)
        {
            _questIds = Array.Empty<string>();
            _questTitles = Array.Empty<string>();
            _questStateLabels = Array.Empty<string>();
            _questDetailLines = Array.Empty<string[]>();
            return;
        }

        IReadOnlyDictionary<string, QuestDefinition> definitions = _quests.Definitions;
        int count = definitions.Count;
        string[] ids = new string[count];
        string[] titles = new string[count];
        string[] states = new string[count];
        string[][] details = new string[count][];
        int index = 0;

        foreach (KeyValuePair<string, QuestDefinition> pair in definitions)
        {
            QuestDefinition definition = pair.Value;
            ids[index] = definition.Id;
            titles[index] = Resolve(definition.TitleKey);
            QuestState state = _quests.GetState(definition.Id);
            states[index] = Resolve(GetStateLocalizationKey(state));
            details[index] = BuildQuestDetails(definition, state);
            index++;
        }

        _questIds = ids;
        _questTitles = titles;
        _questStateLabels = states;
        _questDetailLines = details;
        _selectedIndex = count == 0 ? 0 : Math.Clamp(_selectedIndex, 0, count - 1);
    }

    private string[] BuildQuestDetails(QuestDefinition definition, QuestState state)
    {
        List<string> lines = new();
        lines.Add(Resolve(definition.TitleKey));
        string giverKey = FindGiverNameKey(definition.Id);
        lines.Add(giverKey.Length > 0 ? _giverLabel + " " + Resolve(giverKey) : _giverLabel);
        lines.Add(Resolve(GetStateLocalizationKey(state)));

        for (int i = 0; i < definition.Objectives.Count; i++)
        {
            QuestObjectiveDefinition objective = definition.Objectives[i];
            int progress = GetProgress(definition.Id, i, objective.RequiredCount, state);
            lines.Add(_objectiveLabel + " " + GetObjectiveName(objective.TargetId) + " " + progress + "/" + objective.RequiredCount);
        }

        lines.Add(BuildRewardsLine(definition.Rewards));

        if (!string.IsNullOrWhiteSpace(definition.PrerequisiteQuestId))
        {
            lines.Add(_prerequisiteLabel + " " + GetQuestTitle(definition.PrerequisiteQuestId));
            lines.Add(_chainLabel + " " + BuildChainLine(definition.Id));
        }

        if (_quests is not null)
        {
            string resolvedBranchId = _quests.GetResolvedBranch(definition.Id);

            if (!string.IsNullOrWhiteSpace(resolvedBranchId))
            {
                for (int i = 0; i < definition.Branches.Count; i++)
                {
                    QuestBranchDefinition branch = definition.Branches[i];

                    if (!string.Equals(branch.BranchId, resolvedBranchId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    lines.Add(_choiceLabel + " " + Resolve(branch.TitleKey));
                    lines.Add(BuildRewardsLine(branch.Rewards));

                    for (int flagIndex = 0; flagIndex < branch.WorldFlagSet.Count; flagIndex++)
                    {
                        lines.Add(_flagsLabel + " " + ResolveWorldFlag(branch.WorldFlagSet[flagIndex]));
                    }

                    break;
                }
            }
        }

        return lines.ToArray();
    }

    private int GetProgress(string questId, int objectiveIndex, int requiredCount, QuestState state)
    {
        if (state == QuestState.Completed)
        {
            return requiredCount;
        }

        ActiveQuest? active = _quests?.FindActiveQuest(questId);
        return active?.GetObjectiveProgress(objectiveIndex) ?? 0;
    }

    private string BuildRewardsLine(QuestRewardDefinition rewards)
    {
        string line = _rewardLabel + " " + _rewardXpLabel + " " + rewards.XP;

        if (rewards.Gold > 0)
        {
            line += "  " + _rewardGoldLabel + " " + rewards.Gold;
        }

        if (rewards.ItemIds.Count > 0)
        {
            line += "  " + _rewardItemsLabel + " ";

            for (int i = 0; i < rewards.ItemIds.Count; i++)
            {
                if (i > 0)
                {
                    line += ", ";
                }

                line += GetItemName(rewards.ItemIds[i]);
            }
        }

        return line;
    }

    private string BuildChainLine(string questId)
    {
        List<string> chain = new();
        string currentId = questId;

        for (int depth = 0; depth < 16 && !string.IsNullOrWhiteSpace(currentId); depth++)
        {
            chain.Add(GetQuestTitle(currentId));

            if (_quests is null || !_quests.TryGetDefinition(currentId, out QuestDefinition definition))
            {
                break;
            }

            currentId = definition.PrerequisiteQuestId;
        }

        chain.Reverse();
        return string.Join(" > ", chain);
    }

    private string GetQuestTitle(string questId)
    {
        if (_quests is not null && _quests.TryGetDefinition(questId, out QuestDefinition definition))
        {
            return Resolve(definition.TitleKey);
        }

        return questId;
    }

    private string GetObjectiveName(string targetId)
    {
        string key = HudRenderer.GetObjectiveTargetKey(targetId);

        if (key.Length > 0)
        {
            return Resolve(key);
        }

        if (_items is not null && _items.TryGetValue(targetId, out ItemDefinition? item) && item is not null)
        {
            return Resolve(item.NameKey);
        }

        return targetId;
    }

    private string GetItemName(string itemId)
    {
        if (_items is not null && _items.TryGetValue(itemId, out ItemDefinition? item) && item is not null)
        {
            return Resolve(item.NameKey);
        }

        return itemId;
    }

    private string FindGiverNameKey(string questId)
    {
        for (int zoneIndex = 0; zoneIndex < _zoneArray.Length; zoneIndex++)
        {
            IReadOnlyList<ZoneNpcDefinition> npcs = _zoneArray[zoneIndex].Npcs;

            for (int npcIndex = 0; npcIndex < npcs.Count; npcIndex++)
            {
                ZoneNpcDefinition npc = npcs[npcIndex];

                if (string.IsNullOrWhiteSpace(npc.QuestId))
                {
                    continue;
                }

                string chainId = npc.QuestId;

                for (int depth = 0; depth < 16 && !string.IsNullOrWhiteSpace(chainId); depth++)
                {
                    if (string.Equals(chainId, questId, StringComparison.OrdinalIgnoreCase))
                    {
                        return npc.NameKey;
                    }

                    chainId = _quests?.GetFollowingQuestId(chainId) ?? string.Empty;
                }
            }
        }

        return string.Empty;
    }

    private MapSnapshot BuildMapSnapshot(ZoneDefinition zone, ZoneMapLayout layout, bool shiftActive)
    {
        List<JournalMapMarker> markers = new();

        if (_transforms is not null && _players is not null && layout.TileSize > 0)
        {
            ReadOnlySpan<int> players = _players.Entities;

            for (int i = 0; i < players.Length; i++)
            {
                if (_transforms.TryGet(players[i], out TransformComponent transform))
                {
                    Vector2 position = transform.Position;
                    markers.Add(new JournalMapMarker(
                        (int)MathF.Floor(position.X / layout.TileSize),
                        (int)MathF.Floor(position.Y / layout.TileSize),
                        JournalMapMarkerKind.Player));
                    break;
                }
            }
        }

        for (int i = 0; i < zone.Campfires.Count; i++)
        {
            ZoneCampfireDefinition campfire = zone.Campfires[i];
            markers.Add(new JournalMapMarker(campfire.TileX, campfire.TileY, JournalMapMarkerKind.Campfire));
        }

        for (int i = 0; i < zone.Npcs.Count; i++)
        {
            ZoneNpcDefinition npc = zone.Npcs[i];
            markers.Add(new JournalMapMarker(npc.TileX, npc.TileY, JournalMapMarkerKind.Npc));
        }

        for (int i = 0; i < zone.Portals.Count; i++)
        {
            ZonePortalDefinition portal = zone.Portals[i];
            markers.Add(new JournalMapMarker(portal.TileX, portal.TileY, JournalMapMarkerKind.Portal));
        }

        foreach (KeyValuePair<string, Point> entry in zone.EntryPoints)
        {
            markers.Add(new JournalMapMarker(entry.Value.X, entry.Value.Y, JournalMapMarkerKind.EntryPoint));
        }

        if (!string.IsNullOrWhiteSpace(zone.BossEnemyId))
        {
            if (layout.TryGetFirstSpawn(ZoneSpawnKind.Enemy, out ZoneSpawnPoint bossSpawn))
            {
                markers.Add(new JournalMapMarker(bossSpawn.PixelX, bossSpawn.PixelY, JournalMapMarkerKind.Boss));
            }
            else
            {
                markers.Add(new JournalMapMarker(layout.Width / 2, layout.Height / 2, JournalMapMarkerKind.Boss));
            }
        }

        for (int i = 0; i < zone.Props.Count; i++)
        {
            ZonePropDefinition prop = zone.Props[i];

            if (!IsPropDiscovered(prop))
            {
                continue;
            }

            JournalMapMarkerKind kind = prop.Kind == WorldPropKind.OneWayGate
                ? JournalMapMarkerKind.Shortcut
                : JournalMapMarkerKind.Prop;
            markers.Add(new JournalMapMarker(prop.TileX, prop.TileY, kind));
        }

        string zoneNameKey = "zone." + zone.Id;
        string omenText = shiftActive
            && zone.Ecology is not null
            && !string.IsNullOrWhiteSpace(zone.Ecology.Shift.OmenKey)
                ? Resolve(zone.Ecology.Shift.OmenKey)
                : string.Empty;

        return new MapSnapshot(
            zone.Id,
            Resolve(zoneNameKey),
            layout,
            GetFloorColor(zone),
            markers.ToArray(),
            omenText);
    }

    private bool IsPropDiscovered(ZonePropDefinition prop)
    {
        if (prop.Kind == WorldPropKind.OneWayGate)
        {
            return _props is not null && _props.IsShortcutUnlocked(prop.ShortcutId);
        }

        if (prop.Kind == WorldPropKind.CorpseClue || prop.Kind == WorldPropKind.LoreAltar)
        {
            return _bestiary is not null
                && !string.IsNullOrWhiteSpace(prop.ArchetypeId)
                && _bestiary.GetKnowledgePoints(prop.ArchetypeId) > 0;
        }

        return false;
    }

    private static Color GetFloorColor(ZoneDefinition zone)
    {
        for (int i = 0; i < zone.BiomeTags.Count; i++)
        {
            string tag = zone.BiomeTags[i];

            if (string.Equals(tag, "Mire", StringComparison.OrdinalIgnoreCase))
            {
                return _floorMireColor;
            }

            if (string.Equals(tag, "Forest", StringComparison.OrdinalIgnoreCase))
            {
                return _floorForestColor;
            }
        }

        return _floorCampColor;
    }

    private string Resolve(string key)
    {
        if (_localization is null || string.IsNullOrWhiteSpace(key))
        {
            return key ?? string.Empty;
        }

        return _localization.Get(key);
    }

    private string ResolveWorldFlag(string flag)
    {
        if (string.IsNullOrWhiteSpace(flag))
        {
            return string.Empty;
        }

        if (string.Equals(flag, "quartermaster_loyal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(flag, "warden_trusted", StringComparison.OrdinalIgnoreCase)
            || string.Equals(flag, "heart_purified", StringComparison.OrdinalIgnoreCase)
            || string.Equals(flag, "heart_consumed", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve("world.flag." + flag);
        }

        return flag;
    }

    private void RefreshLabels()
    {
        _tabLabels[(int)JournalTab.Quests] = Resolve("journal.tab.quests");
        _tabLabels[(int)JournalTab.Map] = Resolve("journal.tab.map");
        _tabLabels[(int)JournalTab.Lore] = Resolve("journal.tab.lore");
        _titleLabel = Resolve("journal.title");
        _hintLabel = Resolve("journal.hint");
        _questsEmptyLabel = Resolve("journal.quests.empty");
        _questNoneLabel = Resolve("journal.quest.none");
        _giverLabel = Resolve("hud.quest.giver");
        _objectiveLabel = Resolve("hud.quest.objective");
        _rewardLabel = Resolve("hud.quest.rewards");
        _prerequisiteLabel = Resolve("hud.quest.prerequisite");
        _chainLabel = Resolve("hud.quest.chain");
        _choiceLabel = Resolve("hud.quest.branch");
        _flagsLabel = Resolve("hud.quest.flags");
        _rewardXpLabel = Resolve("journal.reward.xp");
        _rewardGoldLabel = Resolve("journal.reward.gold");
        _rewardItemsLabel = Resolve("journal.reward.items");
        _mapEmptyLabel = Resolve("journal.map.empty");
        _mapLegendLabel = Resolve("journal.map.legend");
        _loreEmptyLabel = Resolve("journal.lore.empty");
        _legendLabels[(int)JournalMapMarkerKind.Player] = Resolve("journal.map.player");
        _legendLabels[(int)JournalMapMarkerKind.Campfire] = Resolve("journal.map.campfire");
        _legendLabels[(int)JournalMapMarkerKind.Npc] = Resolve("journal.map.npc");
        _legendLabels[(int)JournalMapMarkerKind.Portal] = Resolve("journal.map.portal");
        _legendLabels[(int)JournalMapMarkerKind.EntryPoint] = Resolve("journal.map.entry");
        _legendLabels[(int)JournalMapMarkerKind.Boss] = Resolve("journal.map.boss");
        _legendLabels[(int)JournalMapMarkerKind.Shortcut] = Resolve("journal.map.shortcut");
        _legendLabels[(int)JournalMapMarkerKind.Prop] = Resolve("journal.map.prop");

        if (_quests is not null)
        {
            RebuildQuestCache();
        }

        RebuildLoreCache();
    }

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshLabels();

        if (IsOpen)
        {
            _mapCache.Clear();
            _builtZoneId = string.Empty;
            _builtEcologyShift = false;
            _currentMap = null;

            if (ActiveTab == JournalTab.Map)
            {
                EnsureMapSnapshot();
            }

            if (ActiveTab == JournalTab.Lore)
            {
                RebuildLoreCache();
            }
        }
    }

    private void DrawBorder(Rectangle box)
    {
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Left, box.Top, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Bottom - BorderThickness, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Top, BorderThickness, box.Height), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Right - BorderThickness, box.Top, BorderThickness, box.Height), _panelBorderColor);
    }

    private sealed class MapSnapshot
    {
        public MapSnapshot(
            string zoneId,
            string zoneName,
            ZoneMapLayout layout,
            Color floorColor,
            JournalMapMarker[] markers,
            string omenText)
        {
            ZoneId = zoneId;
            ZoneName = zoneName;
            Layout = layout;
            FloorColor = floorColor;
            Markers = markers;
            OmenText = omenText;
        }

        public string ZoneId { get; }

        public string ZoneName { get; }

        public ZoneMapLayout Layout { get; }

        public Color FloorColor { get; }

        public JournalMapMarker[] Markers { get; }

        public string OmenText { get; }
    }
}
