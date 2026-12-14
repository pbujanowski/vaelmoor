using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.UI;

public sealed class HudRendererTests
{
    [Fact]
    public void BarFractionIsTheRatioInsideThePool()
    {
        Assert.Equal(0.5f, HudRenderer.GetBarFraction(50f, 100f), 3);
    }

    [Theory]
    [InlineData(-10f, 100f)]
    [InlineData(150f, 100f)]
    [InlineData(0f, 0f)]
    [InlineData(50f, -5f)]
    [InlineData(float.NaN, 100f)]
    [InlineData(50f, float.PositiveInfinity)]
    public void BarFractionIsClampedAndSafe(float current, float max)
    {
        float fraction = HudRenderer.GetBarFraction(current, max);

        Assert.InRange(fraction, 0f, 1f);
    }

    [Fact]
    public void EmptyPoolDrawsAnEmptyBar()
    {
        Assert.Equal(0f, HudRenderer.GetBarFraction(10f, 0f), 3);
    }

    [Fact]
    public void FullPoolFillsTheBar()
    {
        Rectangle bar = new(10, 20, 200, 14);

        Rectangle fill = HudRenderer.GetBarFill(bar, 1f);

        Assert.Equal(bar, fill);
    }

    [Fact]
    public void HalfPoolFillsHalfTheBarFromTheLeftEdge()
    {
        Rectangle bar = new(10, 20, 200, 14);

        Rectangle fill = HudRenderer.GetBarFill(bar, 0.5f);

        Assert.Equal(new Rectangle(10, 20, 100, 14), fill);
    }

    [Theory]
    [InlineData(-1f, 0)]
    [InlineData(2f, 200)]
    [InlineData(float.NaN, 0)]
    public void BarFillClampsTheFraction(float fraction, int expectedWidth)
    {
        Rectangle bar = new(0, 0, 200, 14);

        Assert.Equal(expectedWidth, HudRenderer.GetBarFill(bar, fraction).Width);
    }

    [Fact]
    public void SelectionWrapsAtBothEnds()
    {
        Assert.Equal(0, HudRenderer.WrapSelection(2, 3, 1));
        Assert.Equal(2, HudRenderer.WrapSelection(0, 3, -1));
    }

    [Fact]
    public void SelectionOfAnEmptyListStaysAtZero()
    {
        Assert.Equal(0, HudRenderer.WrapSelection(4, 0, 1));
        Assert.Equal(0, HudRenderer.WrapSelection(-4, 0, -1));
    }

    [Fact]
    public void SelectionWithoutDeltaOnlyClamps()
    {
        Assert.Equal(2, HudRenderer.WrapSelection(9, 3, 0));
        Assert.Equal(0, HudRenderer.WrapSelection(-1, 3, 0));
    }

    [Theory]
    [InlineData(5, 3, 2)]
    [InlineData(-5, 3, 0)]
    [InlineData(1, 0, 0)]
    public void ClampSelectionFitsTheList(int current, int count, int expected)
    {
        Assert.Equal(expected, HudRenderer.ClampSelection(current, count));
    }

    [Fact]
    public void FirstVisibleRowFollowsTheSelection()
    {
        Assert.Equal(0, HudRenderer.GetFirstVisibleRow(0, 12, 8));
        Assert.Equal(0, HudRenderer.GetFirstVisibleRow(5, 12, 8));
        Assert.Equal(1, HudRenderer.GetFirstVisibleRow(8, 12, 8));
        Assert.Equal(4, HudRenderer.GetFirstVisibleRow(11, 12, 8));
    }

    [Fact]
    public void FirstVisibleRowOfAShortListIsZero()
    {
        Assert.Equal(0, HudRenderer.GetFirstVisibleRow(2, 3, 8));
        Assert.Equal(0, HudRenderer.GetFirstVisibleRow(2, 0, 8));
    }

    [Theory]
    [InlineData("Vanguard", "class.vanguard.name")]
    [InlineData("Stalker", "class.stalker.name")]
    [InlineData("WitchHunter", "class.witchHunter.name")]
    public void ClassIdsMapToLocalizationKeys(string classId, string expectedKey)
    {
        Assert.Equal(expectedKey, HudRenderer.GetClassLocalizationKey(classId));
    }

    [Fact]
    public void UnknownClassIdHasNoLocalizationKey()
    {
        Assert.Equal(string.Empty, HudRenderer.GetClassLocalizationKey("Bard"));
        Assert.Equal(string.Empty, HudRenderer.GetClassLocalizationKey(null));
    }

    [Theory]
    [InlineData("Beast", "quest.target.beast")]
    [InlineData("Human", "quest.target.human")]
    [InlineData("Monster", "quest.target.monster")]
    public void ObjectiveTargetMapsToLocalizationKeys(string targetId, string expectedKey)
    {
        Assert.Equal(expectedKey, HudRenderer.GetObjectiveTargetKey(targetId));
    }

    [Fact]
    public void UnknownObjectiveTargetHasNoLocalizationKey()
    {
        Assert.Equal(string.Empty, HudRenderer.GetObjectiveTargetKey("GraveMoss"));
        Assert.Equal(string.Empty, HudRenderer.GetObjectiveTargetKey(string.Empty));
    }

    [Fact]
    public void LanternIndicatorIsWarmWhileLitAndDimWhileUnlit()
    {
        Color lit = HudRenderer.GetLanternColor(isLanternLit: true);
        Color unlit = HudRenderer.GetLanternColor(isLanternLit: false);

        Assert.NotEqual(lit, unlit);
        Assert.True(lit.R > unlit.R);
        Assert.Equal(255, lit.A);
    }

    [Fact]
    public void TextWidthGrowsWithEveryGlyph()
    {
        int empty = HudRenderer.MeasureTextWidth(string.Empty);
        int one = HudRenderer.MeasureTextWidth("A");
        int three = HudRenderer.MeasureTextWidth("ABC");

        Assert.Equal(0, empty);
        Assert.Equal(HudRenderer.GlyphWidth * HudRenderer.TextScale, one);
        Assert.Equal((3 * HudRenderer.GlyphAdvance) - (HudRenderer.GlyphSpacing * HudRenderer.TextScale), three);
    }

    [Fact]
    public void EquippingAWeaponChangesTheMainHand()
    {
        EntityManager entities = new();
        int player = CreateInventoryPlayer(entities, new InventorySlot("RustyBlade", 1));
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["RustyBlade"] = new ItemDefinition { Id = "RustyBlade", NameKey = "item.rustyBlade.name", Type = ItemType.Weapon, WeaponType = WeaponType.Sword },
        };
        InventoryService service = new(entities, items);

        bool applied = HudRenderer.TryUseOrEquip(service, player, "RustyBlade", items);

        Assert.True(applied);
        Assert.Equal("RustyBlade", entities.GetPool<EquipmentComponent>().Get(player).MainHandItemId);
    }

    [Fact]
    public void UsingAConsumableRestoresHealthAndConsumesOneItem()
    {
        EntityManager entities = new();
        int player = CreateInventoryPlayer(entities, new InventorySlot("HealingDraught", 2));
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["HealingDraught"] = new ItemDefinition { Id = "HealingDraught", NameKey = "item.healingDraught.name", Type = ItemType.Consumable, RestoreHealth = 20f },
        };
        InventoryService service = new(entities, items);

        bool applied = HudRenderer.TryUseOrEquip(service, player, "HealingDraught", items);

        InventoryComponent inventory = entities.GetPool<InventoryComponent>().Get(player);
        Assert.True(applied);
        Assert.Equal(70f, entities.GetPool<StatsComponent>().Get(player).CurrentHealth, 3);
        Assert.Equal(1, inventory.Items[0].Quantity);
    }

    [Fact]
    public void QuestItemsAreNeverEquippedOrUsed()
    {
        EntityManager entities = new();
        int player = CreateInventoryPlayer(entities, new InventorySlot("GraveMoss", 1));
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase)
        {
            ["GraveMoss"] = new ItemDefinition { Id = "GraveMoss", NameKey = "item.graveMoss.name", Type = ItemType.QuestItem },
        };
        InventoryService service = new(entities, items);

        bool applied = HudRenderer.TryUseOrEquip(service, player, "GraveMoss", items);

        Assert.False(applied);
        Assert.Equal(string.Empty, entities.GetPool<EquipmentComponent>().Get(player).MainHandItemId);
        Assert.Equal(1, entities.GetPool<InventoryComponent>().Get(player).Items[0].Quantity);
    }

    [Theory]
    [InlineData("")]
    [InlineData("UnknownItem")]
    public void UnknownOrBlankItemIdsAreIgnored(string itemId)
    {
        EntityManager entities = new();
        int player = CreateInventoryPlayer(entities, new InventorySlot("RustyBlade", 1));
        Dictionary<string, ItemDefinition> items = new(StringComparer.OrdinalIgnoreCase);
        InventoryService service = new(entities, items);

        Assert.False(HudRenderer.TryUseOrEquip(service, player, itemId, items));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public void HudKeysExistInTheShippedLocalization(string language)
    {
        LocalizationService localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Localization"),
            language,
            _ => { });

        string[] keys =
        [
            "hud.health",
            "hud.stamina",
            "hud.dread",
            "hud.lantern",
            "hud.level",
            "hud.quest.header",
            "hud.quest.none",
            "hud.inventory.title",
            "hud.inventory.empty",
            "hud.inventory.hint",
            "hud.inventory.close",
            "class.vanguard.name",
            "class.stalker.name",
            "class.witchHunter.name",
            "quest.target.beast",
            "quest.target.human",
            "quest.target.monster",
        ];

        foreach (string key in keys)
        {
            Assert.NotEqual(key, localization.Get(key));
        }
    }

    private static int CreateInventoryPlayer(EntityManager entities, InventorySlot slot)
    {
        int player = entities.CreateEntity();

        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 1,
            CurrentHealth = 50f,
            MaxHealth = 100f,
            CurrentStamina = 40f,
            MaxStamina = 100f,
        });
        entities.AddComponent(player, new EquipmentComponent());

        InventoryComponent inventory = new();
        inventory.Items.Add(slot);
        entities.AddComponent(player, inventory);

        return player;
    }
}
