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
    public void UiConstantsAndAnchoringScaleCrisplyTo1080p()
    {
        Assert.Equal(1.5f, HudRenderer.UiScale, 3);
        Assert.Equal(1920, HudRenderer.VirtualWidth);
        Assert.Equal(1080, HudRenderer.VirtualHeight);
        Assert.Equal(300, HudRenderer.BarWidth);
        Assert.Equal(3, HudRenderer.TextScale);
        Assert.Equal(300, HudRenderer.ScaleUi(200));

        Assert.Equal(1f, HudRenderer.GetViewportScale(1920, 1080), 3);
        Assert.Equal(new Point(1920, 1080), HudRenderer.GetVirtualViewportSize(1920, 1080));
        Assert.Equal(new Rectangle(1920 - 24 - 510, 24, 510, 100), HudRenderer.AnchorTopRight(1920, 510, 100, 24));
        Assert.Equal(new Rectangle((1920 - 690) / 2, (1080 - 400) / 2, 690, 400), HudRenderer.AnchorCenter(1920, 1080, 690, 400));
    }

    [Fact]
    public void ViewportScaleClampsAndNeverDividesByZero()
    {
        Assert.Equal(0.5f, HudRenderer.GetViewportScale(960, 540), 3);
        Assert.Equal(2f, HudRenderer.GetViewportScale(3840, 2160), 3);
        Assert.Equal(HudRenderer.UiScale, HudRenderer.GetViewportScale(2880, 1620), 3);
        Assert.Equal(1f, HudRenderer.GetViewportScale(1920, 1080), 3);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1920, 1080)]
    [InlineData(1920, 0)]
    [InlineData(100, 100)]
    public void ViewportScaleIsSafeForDegenerateSizes(int width, int height)
    {
        float scale = HudRenderer.GetViewportScale(width, height);

        Assert.True(scale > 0f);
        Point virtualSize = HudRenderer.GetVirtualViewportSize(width, height);
        Assert.True(virtualSize.X >= 1 && virtualSize.Y >= 1);
    }

    [Fact]
    public void VirtualViewportUsesTheSmallestDimension()
    {
        Assert.Equal(new Point(1920, 1080), HudRenderer.GetVirtualViewportSize(1920, 1080));
        // 720p scales back up to the same 1920x1080 virtual canvas at uniform 2/3 scale.
        Assert.Equal(new Point(1920, 1080), HudRenderer.GetVirtualViewportSize(1280, 720));
        Assert.Equal(new Point(1920, 1080), HudRenderer.GetVirtualViewportSize(3840, 2160));
        // Ultrawide keeps its extra width: the height dimension drives the scale.
        Assert.Equal(new Point(2560, 1080), HudRenderer.GetVirtualViewportSize(2560, 1080));
    }

    [Fact]
    public void ScaleUiHandlesZeroAndNegativeInput()
    {
        Assert.Equal(0, HudRenderer.ScaleUi(0));
        Assert.Equal(-15, HudRenderer.ScaleUi(-10));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ScaleUiRejectsNonFiniteScale(float scale)
    {
        Assert.Equal(0, HudRenderer.ScaleUi(200, scale));
    }

    [Fact]
    public void FullScreenRectCoversTheViewport()
    {
        var rect = HudRenderer.GetFullScreenRect(new Point(1920, 1080));
        Assert.Equal(new Rectangle(0, 0, 1920, 1080), rect);
        Assert.Equal(new Rectangle(0, 0, 0, 0), HudRenderer.GetFullScreenRect(default));
        Assert.Equal(new Rectangle(0, 0, 0, 0), HudRenderer.GetFullScreenRect(new Point(-5, 1080)));
    }

    [Fact]
    public void OddViewportAnchorsCenterWithoutOverflow()
    {
        Rectangle centered = HudRenderer.AnchorCenter(1001, 601, 690, 400);
        Assert.Equal(new Rectangle((1001 - 690) / 2, (601 - 400) / 2, 690, 400), centered);
        Assert.True(centered.Right <= 1001 && centered.Bottom <= 601);

        Rectangle topRight = HudRenderer.AnchorTopRight(1001, 510, 100, 24);
        Assert.Equal(new Rectangle(1001 - 24 - 510, 24, 510, 100), topRight);
    }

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

    [Fact]
    public void RomanNumeralsCoverAshenPilgrimageCyclesAndEdgeCases()
    {
        Assert.Equal("0", HudRenderer.GetRomanNumeral(0));
        Assert.Equal("0", HudRenderer.GetRomanNumeral(-4));
        Assert.Equal("I", HudRenderer.GetRomanNumeral(1));
        Assert.Equal("II", HudRenderer.GetRomanNumeral(2));
        Assert.Equal("III", HudRenderer.GetRomanNumeral(3));
        Assert.Equal("IV", HudRenderer.GetRomanNumeral(4));
        Assert.Equal("IX", HudRenderer.GetRomanNumeral(9));
        Assert.Equal("XIV", HudRenderer.GetRomanNumeral(14));
        Assert.Equal("MCMLXXXVII", HudRenderer.GetRomanNumeral(1987));
        Assert.Equal("MMMCMXCIX", HudRenderer.GetRomanNumeral(3999));
        Assert.Equal("4000", HudRenderer.GetRomanNumeral(4000));
        Assert.Equal("10000", HudRenderer.GetRomanNumeral(10000));
    }

    [Fact]
    public void VictoryActionsStartNewGamePlusAndReturnToMenu()
    {
        Assert.Equal(2, HudRenderer.VictoryActionCount);
        Assert.Equal(0, HudRenderer.VictoryActionNewGamePlus);
        Assert.Equal(1, HudRenderer.VictoryActionReturnToMenu);
        Assert.NotEqual(HudRenderer.VictoryActionNewGamePlus, HudRenderer.VictoryActionReturnToMenu);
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
            "ui.victory.title",
            "ui.victory.cycle",
            "ui.victory.enemiesSlain",
            "ui.victory.parriesLanded",
            "ui.victory.time",
            "ui.victory.deaths",
            "ui.victory.damageTaken",
            "ui.victory.zoneTimes",
            "ui.victory.questBranches",
            "ui.victory.worldFlags",
            "ui.victory.action.newGamePlus",
            "ui.victory.action.returnToMenu",
        ];

        foreach (string key in keys)
        {
            Assert.NotEqual(key, localization.Get(key));
        }
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1728, 1080)]
    public void TutorialPromptAndControlLegendNeverIntersect(int width, int height)
    {
        Point viewport = new(width, height);
        Rectangle hint = HudRenderer.GetTutorialPromptBounds(viewport, 900, 150);
        Rectangle legend = HudRenderer.GetControlLegendBounds(viewport, 320, 220);

        Assert.Equal(HudRenderer.TutorialPromptY, hint.Y);
        Assert.False(hint.Intersects(legend));

        Rectangle shifted = HudRenderer.GetControlLegendBounds(viewport, 320, 220, 180);
        Assert.False(hint.Intersects(shifted));
        Assert.True(shifted.Bottom < legend.Bottom);
        Assert.True(shifted.Y >= hint.Bottom || shifted.X >= hint.Right);
    }

    [Fact]
    public void WrapTextKeepsLinesWithinMaxWidthWithoutAllocations()
    {
        const string text = "Dezerterzy napadają na trakt handlowy każdej nocy, a straż obozu nie może ich powstrzymać bez pomocy.";
        Span<TextLineSlice> lines = stackalloc TextLineSlice[64];
        UiTextLayout.WrapText(text, 360f, 1f, lines);

        long before = GC.GetAllocatedBytesForCurrentThread();
        int count = 0;

        for (int pass = 0; pass < 100; pass++)
        {
            count = UiTextLayout.WrapText(text, 360f, 1f, lines);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(count > 1);
        Assert.True(count <= lines.Length);

        for (int i = 0; i < count; i++)
        {
            Assert.InRange(UiTextLayout.MeasureLineWidth(lines[i]), 0, 360);
        }
    }

    [Fact]
    public void ScrollOffsetIsClampedAndScissorStaysInsideTheViewport()
    {
        Assert.Equal(0, UiTextLayout.MaxScrollOffset(100, 200));
        Assert.Equal(50, UiTextLayout.MaxScrollOffset(250, 200));
        Assert.Equal(50, UiTextLayout.ClampScroll(999, 250, 200));
        Assert.Equal(0, UiTextLayout.ClampScroll(-5, 250, 200));

        Rectangle scissor = UiTextLayout.GetScissorRectangle(new Rectangle(100, 100, 400, 300), 1.15f, new Point(1500, 1080));
        Assert.True(scissor.Left >= 0 && scissor.Top >= 0);
        Assert.True(scissor.Right <= 1500 && scissor.Bottom <= 1080);
        Assert.Equal(Rectangle.Empty, UiTextLayout.GetScissorRectangle(Rectangle.Empty, 1f, new Point(1920, 1080)));
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void LongestBestiaryAndJournalStringsWrapInsideTheirPanels(string language)
    {
        LocalizationService localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Localization"),
            language,
            _ => { });
        int bestiaryWidth = BestiaryOverlay.GetDetailPaneWidth(BestiaryOverlay.PanelWidth);
        int journalWidth = JournalOverlay.GetDetailPaneWidth(JournalOverlay.PanelWidth);
        Assert.True(bestiaryWidth > 0);
        Assert.True(journalWidth > 0);

        string[] bestiaryKeys =
        [
            "bestiary.direWolf.lore", "bestiary.direWolf.light",
            "bestiary.cursedStag.lore", "bestiary.cursedStag.light",
            "bestiary.cultistAcolyte.lore", "bestiary.cultistAcolyte.light",
            "bestiary.deserterBandit.lore", "bestiary.deserterBandit.light",
            "bestiary.mireGhoul.lore", "bestiary.mireGhoul.light",
            "bestiary.swampLurker.lore", "bestiary.swampLurker.light",
            "bestiary.mireSovereign.lore", "bestiary.mireSovereign.light",
            "bestiary.cryptWarden.lore", "bestiary.cryptWarden.light",
        ];
        string[] journalKeys =
        [
            "quest.huntTheDireWolves.description",
            "quest.breakTheBandits.description",
            "quest.gatherGraveMoss.description",
            "quest.purgeTheAshSwamp.description",
            "quest.cutOffTheCult.description",
            "quest.heartOfTheMire.description",
            "world.flag.quartermaster_loyal",
            "world.flag.heart_purified",
        ];

        Span<TextLineSlice> lines = stackalloc TextLineSlice[64];
        AssertAllWrappedWithin(bestiaryKeys, localization, bestiaryWidth, lines);
        AssertAllWrappedWithin(journalKeys, localization, journalWidth, lines);
    }

    private static void AssertAllWrappedWithin(string[] keys, LocalizationService localization, int maxWidth, Span<TextLineSlice> lines)
    {
        for (int k = 0; k < keys.Length; k++)
        {
            string text = localization.Get(keys[k]);
            Assert.NotEqual(keys[k], text);
            int count = UiTextLayout.WrapText(text, maxWidth, 1f, lines);
            Assert.True(count >= 1);
            Assert.True(count <= lines.Length);

            for (int i = 0; i < count; i++)
            {
                Assert.InRange(UiTextLayout.MeasureLineWidth(lines[i]), 0, maxWidth);
            }
        }
    }

    [Fact]
    public void ZoneCardShowsOncePerRunAndResetsOnNewRun()
    {
        IntroCardDirector cards = new();

        Assert.True(cards.TryShowZone("AshSwamp", "Ash Swamp", "subtitle"));
        Assert.Equal(IntroCardKind.Zone, cards.Kind);
        Assert.True(cards.HasSeenZone("AshSwamp"));
        Assert.False(cards.TryShowZone("AshSwamp", "Ash Swamp", "subtitle"));
        Assert.False(cards.TryShowZone("", "x", "y"));

        cards.ResetRun();
        Assert.False(cards.HasSeenZone("AshSwamp"));
        Assert.False(cards.IsVisible);
        Assert.True(cards.TryShowZone("AshSwamp", "Ash Swamp", "subtitle"));
    }

    [Fact]
    public void BossCardShowsOncePerRunAndResetsOnNewRun()
    {
        IntroCardDirector cards = new();

        Assert.True(cards.TryShowBoss("boss.mire_sovereign.name", "The Mire Sovereign", "epithet"));
        Assert.Equal(IntroCardKind.Boss, cards.Kind);
        Assert.True(cards.IsBossCard);
        Assert.False(cards.TryShowBoss("boss.mire_sovereign.name", "The Mire Sovereign", "epithet"));

        cards.ResetRun();
        Assert.True(cards.TryShowBoss("boss.mire_sovereign.name", "The Mire Sovereign", "epithet"));
    }

    [Fact]
    public void ConfirmSkipsCardImmediatelyWithoutLockingInput()
    {
        IntroCardDirector cards = new();
        cards.TryShowZone("CursedWoods", "Cursed Woods", "subtitle");

        cards.Update(0.1f, skipPressed: false);
        Assert.True(cards.IsVisible);

        cards.Update(0.1f, skipPressed: true);
        Assert.False(cards.IsVisible);
        Assert.Equal(IntroCardKind.None, cards.Kind);

        // The same confirm press never re-opens the card and the seen flag still holds.
        cards.Update(0.1f, skipPressed: false);
        Assert.False(cards.IsVisible);
        Assert.False(cards.TryShowZone("CursedWoods", "Cursed Woods", "subtitle"));
    }

    [Fact]
    public void CardFadesInAndOutAndDismissesAtTheEnd()
    {
        IntroCardDirector cards = new();
        cards.TryShowBoss("boss.crypt_warden.name", "Crypt Warden", "epithet");

        Assert.Equal(0f, cards.Alpha, 3);
        cards.Update(IntroCardDirector.FadeInDuration, skipPressed: false);
        Assert.Equal(1f, cards.Alpha, 3);

        cards.Update(IntroCardDirector.BossCardDuration, skipPressed: false);
        Assert.False(cards.IsVisible);
        Assert.Equal(0f, cards.Alpha, 3);
        Assert.Equal(0f, IntroCardDirector.ComputeAlpha(1f, 1f, 0.2f, 0.2f), 3);
    }

    [Fact]
    public void WithAlphaScalesAndClampsOpacity()
    {
        Color baseColor = new(226, 222, 232, 200);

        Assert.Equal(100, HudRenderer.WithAlpha(baseColor, 0.5f).A);
        Assert.Equal(0, HudRenderer.WithAlpha(baseColor, -1f).A);
        Assert.Equal(200, HudRenderer.WithAlpha(baseColor, 2f).A);
        Assert.Equal(baseColor.R, HudRenderer.WithAlpha(baseColor, 0.5f).R);
    }

    [Fact]
    public void BossEpithetKeyDerivesFromNameKey()
    {
        Assert.Equal("boss.mire_sovereign.epithet", IntroCardDirector.GetBossEpithetKey("boss.mire_sovereign.name"));
        Assert.Equal("boss.custom.epithet", IntroCardDirector.GetBossEpithetKey("boss.custom"));
        Assert.Equal(string.Empty, IntroCardDirector.GetBossEpithetKey(string.Empty));
    }

    [Fact]
    public void IntroCardFramePathDoesNotAllocate()
    {
        IntroCardDirector cards = new();
        cards.TryShowZone("AshSwamp", "Ash Swamp", "subtitle");
        float elapsed = 0f;
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int pass = 0; pass < 200; pass++)
        {
            elapsed += cards.Alpha;
            cards.Update(1f / 60f, skipPressed: false);
        }

        Assert.True(cards.IsVisible);

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.True(elapsed >= 0f);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public void ZoneAndBossCardTextsAreAuthoredInBothLanguages(string language)
    {
        LocalizationService localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Localization"),
            language,
            _ => { });
        string[] zoneIds =
        [
            "VaelmoorCamp", "CursedWoods", "AshSwamp", "SunkenCatacombs",
            "CharredAbbey", "BlackmireBastion", "TrialArena",
        ];
        string[] bossNameKeys =
        [
            "boss.mire_sovereign.name", "boss.crypt_warden.name",
            "boss.ashen_inquisitor.name", "boss.void_shepherd.name",
        ];

        foreach (string zoneId in zoneIds)
        {
            string title = localization.Get(IntroCardDirector.GetZoneTitleKey(zoneId));
            string subtitle = localization.Get(IntroCardDirector.GetZoneSubtitleKey(zoneId));
            Assert.NotEqual(IntroCardDirector.GetZoneTitleKey(zoneId), title);
            Assert.NotEqual(IntroCardDirector.GetZoneSubtitleKey(zoneId), subtitle);
            Assert.True(subtitle.Length >= 24, zoneId);
        }

        foreach (string nameKey in bossNameKeys)
        {
            string epithetKey = IntroCardDirector.GetBossEpithetKey(nameKey);
            string epithet = localization.Get(epithetKey);
            Assert.NotEqual(epithetKey, epithet);
            Assert.True(epithet.Length >= 24, nameKey);
        }
    }

    [Fact]
    public void ZoneAndBossCardTextsDifferBetweenLanguages()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");
        LocalizationService en = LocalizationService.Load(root, "en", _ => { });
        LocalizationService pl = LocalizationService.Load(root, "pl", _ => { });
        string[] keys =
        [
            "zone.VaelmoorCamp.subtitle", "zone.CursedWoods.subtitle", "zone.AshSwamp.subtitle",
            "zone.SunkenCatacombs.subtitle", "zone.CharredAbbey.subtitle", "zone.BlackmireBastion.subtitle",
            "zone.TrialArena.subtitle", "boss.mire_sovereign.epithet", "boss.crypt_warden.epithet",
            "boss.ashen_inquisitor.epithet", "boss.void_shepherd.epithet",
        ];

        foreach (string key in keys)
        {
            Assert.NotEqual(en.Get(key), pl.Get(key));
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
