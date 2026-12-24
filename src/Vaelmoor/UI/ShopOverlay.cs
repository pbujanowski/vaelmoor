using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

namespace Vaelmoor.UI;

/// <summary>
/// Keyboard and gamepad navigable shop overlay (T7.5, T14.3). Opens from the merchant's [Trade &amp; Forge] dialogue
/// option and drives buy, sell and forge actions through <see cref="ShopService"/>. Quest conversations live in
/// <see cref="DialogueOverlay"/>. All player-facing text comes from <see cref="LocalizationService"/>; the overlay owns
/// no gameplay logic of its own (AGENTS.md data-driven and event-driven rules).
/// </summary>
public sealed class ShopOverlay : IDisposable
{
    /// <summary>Section of the shop overlay (T14.3: trading and forging only).</summary>
    public enum Tab
    {
        TradeForge = 0,
    }

    private const int MaxVisibleRows = 8;
    private static readonly int _panelWidth = HudRenderer.ScaleUi(560);
    private static readonly int _panelPadding = HudRenderer.ScaleUi(12);
    private const int BorderThickness = 2;

    private static readonly Color _panelColor = new(12, 10, 18, 230);
    private static readonly Color _panelBorderColor = new(120, 112, 136);
    private static readonly Color _selectionColor = new(64, 56, 84, 230);
    private static readonly Color _labelColor = new(226, 222, 232);
    private static readonly Color _hintColor = new(160, 156, 170);
    private static readonly Color _shortfallColor = new(220, 20, 60);

    private readonly EntityManager? _entities;
    private readonly GraphicsDevice? _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly LocalizationService? _localization;
    private readonly ShopService? _shopService;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly InventoryService? _inventoryService;
    private readonly EventBus? _events;
    private readonly InputService? _input;
    private readonly Func<string, Texture2D?>? _getTexture;
    private MenuNavigationHelper _navigation;

    private readonly SpriteBatch? _spriteBatch;
    private readonly Texture2D? _pixel;

    private string _goldLabel = string.Empty;
    private string _tradeHintLabel = string.Empty;
    private string _forgeForgeLabel = string.Empty;

    /// <summary>Whether the overlay is currently shown.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Active section of the open overlay.</summary>
    public Tab ActiveTab { get; private set; } = Tab.TradeForge;

    /// <summary>Shop currently being browsed; empty when the overlay is closed.</summary>
    public string CurrentShopId { get; private set; } = string.Empty;

    /// <summary>Selected stock row inside the Trade/Forge tab.</summary>
    public int SelectedStockIndex { get; private set; }

    public ShopOverlay(
        EntityManager? entities = null,
        GraphicsDevice? graphicsDevice = null,
        LocalizationService? localization = null,
        ShopService? shopService = null,
        IReadOnlyDictionary<string, ItemDefinition>? items = null,
        InventoryService? inventoryService = null,
        EventBus? events = null,
        InputService? input = null,
        ViewportManager? viewportManager = null,
        Func<string, Texture2D?>? getTexture = null)
    {
        _entities = entities;
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _localization = localization;
        _shopService = shopService;
        _items = items;
        _inventoryService = inventoryService;
        _events = events;
        _input = input;
        _getTexture = getTexture;

        RefreshLabels();

        if (localization is not null)
        {
            localization.Changed += OnLocalizationChanged;
        }

        if (graphicsDevice is not null)
        {
            _spriteBatch = new SpriteBatch(graphicsDevice);
            _pixel = new Texture2D(graphicsDevice, 1, 1);
            _pixel.SetData(new[] { Color.White });
        }
    }

    /// <summary>Opens the overlay for the shop hosted by <paramref name="npcId"/>; does nothing when no shop exists.</summary>
    public bool OpenForNpc(string? npcId)
    {
        if (_shopService is null || string.IsNullOrWhiteSpace(npcId))
        {
            return false;
        }

        string shopId = _shopService.FindShopIdForNpc(npcId);

        if (string.IsNullOrWhiteSpace(shopId))
        {
            return false;
        }

        CurrentShopId = shopId;
        IsOpen = true;
        ActiveTab = Tab.TradeForge;
        SelectedStockIndex = 0;
        _navigation.Reset();
        return true;
    }

    /// <summary>Opens the overlay directly for a shop id; returns false when the shop is unknown.</summary>
    public bool Open(string? shopId)
    {
        if (_shopService is null || string.IsNullOrWhiteSpace(shopId) || !_shopService.TryGetShop(shopId, out _))
        {
            return false;
        }

        CurrentShopId = shopId;
        IsOpen = true;
        ActiveTab = Tab.TradeForge;
        SelectedStockIndex = 0;
        _navigation.Reset();
        return true;
    }

    /// <summary>Closes the overlay and clears its selection.</summary>
    public void Close()
    {
        IsOpen = false;
        CurrentShopId = string.Empty;
        SelectedStockIndex = 0;
        _navigation.Reset();
    }

    /// <summary>Advances the stock selection by <paramref name="delta"/> within the current shop's stock.</summary>
    public void MoveSelection(int delta)
    {
        if (!IsOpen || _shopService is null || !_shopService.TryGetShop(CurrentShopId, out ShopDefinition shop))
        {
            return;
        }

        int count = shop.Stock.Count;

        if (count <= 0)
        {
            SelectedStockIndex = 0;
            return;
        }

        SelectedStockIndex = ((SelectedStockIndex + delta) % count + count) % count;
    }

    /// <summary>
    /// Per-frame update: selection movement, buy/sell/forge commands and closing (T14.3).
    /// Esc / GamePad B (back) or C / Right Stick (crouch) closes the overlay back to gameplay.
    /// </summary>
    public void Update(float dt)
    {
        if (!IsOpen || _input is null)
        {
            return;
        }

        if (_input.IsBackPressed || _input.IsPausePressed || _input.IsCrouchPressed)
        {
            Close();
            return;
        }

        float step = MathF.Max(dt, 0f);
        int vertical = _navigation.ReadVertical(_input.MoveDirection.Y, step);

        if (vertical != 0)
        {
            MoveSelection(vertical);
        }

        if (_input.IsInteractPressed)
        {
            TryPrimaryAction();
        }
        else if (_input.IsAttackPressed)
        {
            TrySellSelected();
        }
        else if (_input.IsDodgePressed)
        {
            TryForge();
        }
    }

    /// <summary>Runs the primary action of the selected stock row: buy in Trade/Forge.</summary>
    public bool TryPrimaryAction()
    {
        if (!IsOpen || ActiveTab != Tab.TradeForge || _shopService is null || !_shopService.TryGetShop(CurrentShopId, out ShopDefinition shop))
        {
            return false;
        }

        if (SelectedStockIndex < 0 || SelectedStockIndex >= shop.Stock.Count)
        {
            return false;
        }

        int player = FindPlayer();

        if (player < 0)
        {
            return false;
        }

        return _shopService.TryBuyItem(player, CurrentShopId, shop.Stock[SelectedStockIndex].ItemId);
    }

    /// <summary>Sells one unit of the selected stock item when the shop buys it back.</summary>
    public bool TrySellSelected()
    {
        if (!IsOpen || ActiveTab != Tab.TradeForge || _shopService is null || !_shopService.TryGetShop(CurrentShopId, out ShopDefinition shop))
        {
            return false;
        }

        if (SelectedStockIndex < 0 || SelectedStockIndex >= shop.Stock.Count)
        {
            return false;
        }

        int player = FindPlayer();

        if (player < 0)
        {
            return false;
        }

        return _shopService.TrySellItem(player, shop.Stock[SelectedStockIndex].ItemId, 1);
    }

    /// <summary>Forges the equipped weapon one level when the Trade/Forge tab is open.</summary>
    public bool TryForge()
    {
        if (!IsOpen || ActiveTab != Tab.TradeForge)
        {
            return false;
        }

        int player = FindPlayer();

        if (player < 0 || _shopService is null)
        {
            return false;
        }

        return _shopService.TryUpgradeEquippedWeapon(player);
    }

    /// <summary>Draws the overlay; a no-op when closed or when no graphics device is available.</summary>
    public void Draw()
    {
        if (!IsOpen || _spriteBatch is null || _pixel is null || _graphicsDevice is null)
        {
            return;
        }

        if (_shopService is null || !_shopService.TryGetShop(CurrentShopId, out ShopDefinition shop))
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

        int stockCount = shop.Stock.Count;
        int visibleRows = Math.Min(stockCount, MaxVisibleRows);
        int bodyRows = Math.Max(visibleRows, 1);
        int lineHeight = HudRenderer.LineHeight;
        int panelHeight = (_panelPadding * 3) + (lineHeight * (bodyRows + 6));
        Rectangle panel = HudRenderer.AnchorCenter(viewport.X, viewport.Y, _panelWidth, panelHeight);

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
        _spriteBatch.Draw(_pixel, panel, _panelColor);
        DrawBorder(panel);

        int x = panel.X + _panelPadding;
        int y = panel.Y + _panelPadding;

        DrawLabel(_localization?.Get(shop.NameKey), x, y, _labelColor);
        y += lineHeight;
        int goldX = DrawLabel(_goldLabel, x, y, _hintColor);
        HudRenderer.DrawOverlayNumber(_spriteBatch, _pixel, GetPlayerGold(), goldX + HudRenderer.ScaleUi(4), y, _labelColor);
        y += lineHeight;
        int firstRow = HudRenderer.GetFirstVisibleRow(SelectedStockIndex, stockCount, MaxVisibleRows);

        for (int i = 0; i < visibleRows; i++)
        {
            int index = firstRow + i;
            ShopStockEntry entry = shop.Stock[index];

            if (index == SelectedStockIndex)
            {
                _spriteBatch.Draw(
                    _pixel,
                    new Rectangle(x - HudRenderer.ScaleUi(2), y - HudRenderer.ScaleUi(1), _panelWidth - (_panelPadding * 2) + HudRenderer.ScaleUi(4), lineHeight),
                    _selectionColor);
            }

            string name = GetItemLabel(entry.ItemId);
            int iconSize = HudRenderer.ScaleUi(16);
            Rectangle iconRect = new(x, y - HudRenderer.ScaleUi(1), iconSize, iconSize);
            DrawItemIcon(entry.ItemId, iconRect);
            int rowX = DrawLabel(name, iconRect.Right + HudRenderer.ScaleUi(6), y, _labelColor);
            rowX = DrawLabel(_goldLabel, rowX + HudRenderer.ScaleUi(8), y, _hintColor);
            rowX = HudRenderer.DrawOverlayNumber(_spriteBatch, _pixel, entry.BuyPrice, rowX + HudRenderer.ScaleUi(3), y, _labelColor);
            rowX = DrawLabel("/", rowX + HudRenderer.ScaleUi(6), y, _hintColor);
            HudRenderer.DrawOverlayNumber(_spriteBatch, _pixel, entry.SellPrice, rowX + HudRenderer.ScaleUi(3), y, _labelColor);
            y += lineHeight;
        }

        if (stockCount == 0)
        {
            y += lineHeight;
        }

        // Selected item stats.
        if (SelectedStockIndex >= 0 && SelectedStockIndex < stockCount
            && _items is not null
            && _items.TryGetValue(shop.Stock[SelectedStockIndex].ItemId, out ItemDefinition? selectedItem))
        {
            y += HudRenderer.ScaleUi(2);
            int statX = x;

            if (selectedItem.Damage > 0f)
            {
                statX = DrawLabel("DMG", statX, y, _hintColor);
                statX = HudRenderer.DrawOverlayNumber(_spriteBatch, _pixel, (int)MathF.Round(selectedItem.Damage), statX + HudRenderer.ScaleUi(4), y, _labelColor);
                statX += HudRenderer.ScaleUi(10);
            }

            if (selectedItem.Defense > 0f)
            {
                statX = DrawLabel("DEF", statX, y, _hintColor);
                statX = HudRenderer.DrawOverlayNumber(_spriteBatch, _pixel, (int)MathF.Round(selectedItem.Defense), statX + HudRenderer.ScaleUi(4), y, _labelColor);
            }

            y += lineHeight;
        }

        // Forge recipe of the equipped weapon and its material requirements.
        DrawForgeInfo(x, panel.Right - _panelPadding, ref y, lineHeight);
        DrawLabel(_tradeHintLabel, x, y, _hintColor);

        _spriteBatch.End();
    }

    private void DrawForgeInfo(int x, int right, ref int y, int lineHeight)
    {
        int player = FindPlayer();

        if (_shopService is null || !_shopService.TryGetNextUpgrade(player, out UpgradeRecipe recipe, out int currentLevel, out string weaponItemId))
        {
            return;
        }

        // Pre-cache the weapon's current vs. next-tier attack power so the forge panel shows the upgrade delta.
        float currentDamage = 0f;
        float nextDamage = 0f;

        if (_items is not null && _items.TryGetValue(weaponItemId, out ItemDefinition? weaponDefinition))
        {
            currentDamage = MathF.Max(weaponDefinition.Damage, 0f)
                + _shopService.Upgrades.GetDamageBonus(weaponItemId, currentLevel);
            nextDamage = currentDamage + MathF.Max(recipe.DamageBonus, 0f);
        }

        bool goldShortfall = false;

        if (player >= 0 && _entities is not null)
        {
            try
            {
                if (_entities.GetPool<InventoryComponent>().TryGet(player, out InventoryComponent inventory))
                {
                    goldShortfall = inventory.Gold < recipe.GoldCost;
                }
            }
            catch
            {
                goldShortfall = false;
            }
        }

        int rowX = DrawLabel(_forgeForgeLabel, x, y, _hintColor);
        rowX = DrawLabel(GetItemLabel(weaponItemId), rowX + HudRenderer.ScaleUi(4), y, _labelColor);
        rowX = DrawLabel("+", rowX + HudRenderer.ScaleUi(4), y, _hintColor);
        rowX = HudRenderer.DrawOverlayNumber(_spriteBatch!, _pixel!, currentLevel + 1, rowX + HudRenderer.ScaleUi(2), y, _labelColor);
        rowX = DrawLabel("/", rowX + HudRenderer.ScaleUi(6), y, _hintColor);
        rowX = DrawLabel(_goldLabel, rowX + HudRenderer.ScaleUi(3), y, _hintColor);
        Color goldColor = goldShortfall ? _shortfallColor : _labelColor;
        HudRenderer.DrawOverlayNumber(_spriteBatch!, _pixel!, recipe.GoldCost, rowX + HudRenderer.ScaleUi(3), y, goldColor);
        y += lineHeight;

        // Current vs. next-tier attack power preview.
        if (currentDamage > 0f || nextDamage > 0f)
        {
            int dmgX = DrawLabel("DMG", x + HudRenderer.ScaleUi(8), y, _hintColor);
            dmgX = HudRenderer.DrawOverlayNumber(_spriteBatch!, _pixel!, (int)MathF.Round(currentDamage), dmgX + HudRenderer.ScaleUi(4), y, _labelColor);
            dmgX = DrawLabel("->", dmgX + HudRenderer.ScaleUi(4), y, _hintColor);
            HudRenderer.DrawOverlayNumber(_spriteBatch!, _pixel!, (int)MathF.Round(nextDamage), dmgX + HudRenderer.ScaleUi(4), y, _labelColor);
            y += lineHeight;
        }

        for (int i = 0; i < recipe.Materials.Count; i++)
        {
            MaterialRequirement material = recipe.Materials[i];
            int owned = _shopService.CountItem(player, material.ItemId);
            bool materialShortfall = owned < material.Quantity;
            Color materialColor = materialShortfall ? _shortfallColor : _hintColor;
            int materialX = DrawLabel(GetItemLabel(material.ItemId), x + HudRenderer.ScaleUi(8), y, materialColor);
            Color countColor = materialShortfall ? _shortfallColor : _labelColor;
            materialX = HudRenderer.DrawOverlayNumber(_spriteBatch!, _pixel!, owned, materialX + HudRenderer.ScaleUi(4), y, countColor);
            materialX = DrawLabel("/", materialX + HudRenderer.ScaleUi(3), y, _hintColor);
            HudRenderer.DrawOverlayNumber(_spriteBatch!, _pixel!, material.Quantity, materialX + HudRenderer.ScaleUi(3), y, countColor);
            y += lineHeight;
        }

        y += HudRenderer.ScaleUi(2);
    }

    private int DrawLabel(string? text, int x, int y, Color color)
    {
        return HudRenderer.DrawOverlayText(_spriteBatch!, _pixel!, text, x, y, color);
    }

    private int DrawLabel(string? text, int x, int right, int y, Color color, bool alignRight)
    {
        ArgumentNullException.ThrowIfNull(_spriteBatch);
        ArgumentNullException.ThrowIfNull(_pixel);

        if (alignRight)
        {
            x = right - HudRenderer.MeasureTextWidth(text);
        }

        return HudRenderer.DrawOverlayText(_spriteBatch, _pixel, text, x, y, color);
    }

    private void DrawItemIcon(string itemId, Rectangle destination)
    {
        string iconKey = EquipmentVisualRules.ResolveIconTextureKey(itemId);
        Texture2D? texture = _getTexture is not null && iconKey.Length > 0 ? _getTexture(iconKey) : null;

        if (texture is not null)
        {
            _spriteBatch!.Draw(texture, destination, Color.White);
            DrawBorder(destination);
            return;
        }

        _spriteBatch!.Draw(_pixel!, destination, _hintColor);
        DrawBorder(destination);
    }

    private void DrawBorder(Rectangle box)
    {
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Left, box.Top, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Bottom - BorderThickness, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Top, BorderThickness, box.Height), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Right - BorderThickness, box.Top, BorderThickness, box.Height), _panelBorderColor);
    }

    private string GetItemLabel(string itemId)
    {
        if (_items is not null && _items.TryGetValue(itemId, out ItemDefinition? item) && _localization is not null)
        {
            return _localization.Get(item.NameKey);
        }

        return itemId;
    }

    private int GetPlayerGold()
    {
        int player = FindPlayer();
        return player >= 0 && _entities is not null
            && _entities.GetPool<InventoryComponent>().TryGet(player, out InventoryComponent inventory)
            ? inventory.Gold
            : 0;
    }

    private void RefreshLabels()
    {
        if (_localization is null)
        {
            return;
        }

        _goldLabel = _localization.Get("shop.gold");
        _tradeHintLabel = _localization.Get("shop.hint.trade");
        _forgeForgeLabel = _localization.Get("shop.forge.label");
    }

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshLabels();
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

    private int FindPlayer()
    {
        if (_entities is null)
        {
            return -1;
        }

        ComponentPool<PlayerTagComponent>? players = null;

        try
        {
            players = _entities.GetPool<PlayerTagComponent>();
        }
        catch
        {
            return -1;
        }

        if (players is null)
        {
            return -1;
        }

        ReadOnlySpan<int> entities = players.Entities;
        return entities.Length > 0 ? entities[0] : -1;
    }
}
