using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.Integration;

/// <summary>
/// V4 audit suite for Phase 14–15: multi-slot saves, unified NPC/merchant conversations, UI layout and text
/// wrapping, equipped loadout presentation, and multi-frame sprite-sheet animation on a zero-allocation world loop.
/// Runs fully headless without a GraphicsDevice.
/// </summary>
#pragma warning disable CA1707 // Type name follows the V4 task spec.
public sealed class Phase14_15AuditTests
#pragma warning restore CA1707
{
    private const float FrameTime = 0.016f;
    private static readonly int[] _viewportSizes = { 1920, 1728 };

    [Fact]
    public void MultiSlotSaveLifecycleCreatesSwitchesOverwritesDeletesAndReloads()
    {
        string directory = CreateTempDirectory();
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(
            entities,
            events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase));
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));

        try
        {
            using SaveService save = new(entities, quests, inventory, directory);
            int player = CreateSavePlayer(entities, level: 2, currentXp: 10);

            save.PlayerName = "Aria";
            string slotA = SaveService.CreateNewSlotId();
            save.ActiveSlotId = slotA;
            Assert.True(save.Save(player, "CursedWoods"));

            save.PlayerName = "Borin";
            string slotB = SaveService.CreateNewSlotId();
            save.ActiveSlotId = slotB;
            ref StatsComponent stats = ref entities.GetPool<StatsComponent>().Get(player);
            stats.Level = 5;
            stats.CurrentXP = 200;
            Assert.True(save.Save(player, "AshSwamp"));

            Assert.True(File.Exists(Path.Combine(directory, $"save_{slotA}.json")));
            Assert.True(File.Exists(Path.Combine(directory, $"save_{slotB}.json")));
            Assert.Equal(slotB, save.ActiveSlotId);

            IReadOnlyList<SaveSlotSummary> slots = save.ListSaves();
            Assert.Equal(2, slots.Count);
            SaveSlotSummary summaryA = Assert.Single(slots, slot => slot.SlotId == slotA);
            Assert.Equal("Aria", summaryA.PlayerName);
            Assert.Equal(2, summaryA.Level);
            Assert.Equal("CursedWoods", summaryA.LastCampfireZoneId);
            SaveSlotSummary summaryB = Assert.Single(slots, slot => slot.SlotId == slotB);
            Assert.Equal("Borin", summaryB.PlayerName);
            Assert.Equal(5, summaryB.Level);
            Assert.Equal("AshSwamp", summaryB.LastCampfireZoneId);

            // Switching the active slot loads that slot's state.
            save.ActiveSlotId = string.Empty;
            SaveData loadedA = Assert.IsType<SaveData>(save.LoadSlot(slotA));
            Assert.Equal(slotA, save.ActiveSlotId);
            Assert.Equal("Aria", loadedA.PlayerName);
            Assert.Equal(2, loadedA.Level);
            Assert.Equal("CursedWoods", loadedA.LastCampfireZoneId);

            // Saving again overwrites the active slot instead of creating a third slot.
            loadedA.Level = 9;
            loadedA.LastCampfireZoneId = "VaelmoorCamp";
            Assert.True(save.Save(loadedA));
            Assert.Equal(slotA, save.ActiveSlotId);
            Assert.Equal(2, save.ListSaves().Count);
            Assert.Equal(9, Assert.Single(save.ListSaves(), slot => slot.SlotId == slotA).Level);

            // Deleting one slot removes only that file and clears it when active.
            Assert.True(save.DeleteSlot(slotB));
            Assert.False(save.DeleteSlot(slotB));
            Assert.False(save.DeleteSlot("missing_slot"));
            Assert.False(File.Exists(Path.Combine(directory, $"save_{slotB}.json")));
            Assert.Single(save.ListSaves());

            // A fresh service reloads the remaining slot from disk.
            using SaveService reloaded = new(entities, quests, inventory, directory);
            SaveSlotSummary remaining = Assert.Single(reloaded.ListSaves());
            Assert.Equal(slotA, remaining.SlotId);
            SaveData persisted = Assert.IsType<SaveData>(reloaded.LoadSlot(slotA));
            Assert.Equal(slotA, reloaded.ActiveSlotId);
            Assert.Equal("Aria", persisted.PlayerName);
            Assert.Equal(9, persisted.Level);
            Assert.Equal("VaelmoorCamp", persisted.LastCampfireZoneId);
        }
        finally
        {
            quests.Dispose();
            DeleteTempDirectory(directory);
        }
    }

    [Fact]
    public void LegacySingleSlotSaveMigratesToAGuidSlotOnStartup()
    {
        string directory = CreateTempDirectory();
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(
            entities,
            events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase));
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));

        try
        {
            Directory.CreateDirectory(directory);
            string legacyPath = Path.Combine(directory, SaveService.LegacySaveFileName);
            File.WriteAllText(legacyPath, "{ \"version\": 2, \"classId\": \"Vanguard\", \"level\": 4, \"playerName\": \"Old\" }");

            using SaveService save = new(entities, quests, inventory, directory);

            Assert.False(File.Exists(legacyPath));
            SaveSlotSummary migrated = Assert.Single(save.ListSaves());
            Assert.False(string.IsNullOrWhiteSpace(migrated.SlotId));
            Assert.True(File.Exists(Path.Combine(directory, $"save_{migrated.SlotId}.json")));
            SaveData data = Assert.IsType<SaveData>(save.LoadSlot(migrated.SlotId));
            Assert.Equal("Old", data.PlayerName);
            Assert.Equal(4, data.Level);
        }
        finally
        {
            quests.Dispose();
            DeleteTempDirectory(directory);
        }
    }

    [Fact]
    public void QuartermasterConversationAcceptsQuestAndOpensTradeAndForgeShop()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(warnings.Add);
        IReadOnlyDictionary<string, QuestDefinition> questDefinitions = QuestLoader.LoadQuests(warnings.Add);
        IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(warnings.Add);
        IReadOnlyDictionary<string, ShopDefinition> shops = ShopService.LoadShops(warnings.Add);
        SkillCatalog skills = SkillLoader.LoadSkills(warnings.Add);
        UpgradeCatalog upgrades = UpgradeCatalog.Load(warnings.Add);
        Assert.Empty(warnings);

        using QuestService quests = new(entities, events, questDefinitions, enemies);
        using ProgressionSystem progression = new(entities, events, enemies, skills);
        InventoryService inventory = new(entities, items, upgrades, RelicCatalog.Default, events);
        ShopService shopService = new(entities, events, shops, items, upgrades);
        InteractionSystem interaction = new(entities, events, input, quests, progression, items);
        using ShopOverlay overlay = new(
            entities: entities,
            shopService: shopService,
            items: items,
            inventoryService: inventory,
            events: events,
            input: input);

        ShopOpenRequestedEvent? shopRequest = null;
        events.Subscribe<ShopOpenRequestedEvent>(evt =>
        {
            shopRequest = evt;
            overlay.Open(evt.ShopId);
        });

        int player = CreateNpcTestPlayer(entities, gold: 200);
        int npc = CreateNpc(entities, new Vector2(30f, 0f), "Quartermaster", "BreakTheBandits", "quartermaster_shop");

        // The first interact opens the conversation; nothing is auto-accepted.
        PressInteract(source, input, interaction);
        Assert.Equal(npc, interaction.LastInteractedNpc);
        Assert.True(interaction.Dialogue.IsVisible);
        Assert.Equal(DialogueKind.Intro, interaction.Dialogue.Kind);
        Assert.Equal("Quartermaster", interaction.Dialogue.NpcId);
        Assert.Equal("BreakTheBandits", interaction.Dialogue.QuestId);
        Assert.Equal(QuestState.Available, quests.GetState("BreakTheBandits"));
        Assert.Empty(quests.ActiveQuests);
        Assert.Contains(interaction.Dialogue.Options, option => option.OptionId == DialogueOverlay.TradeOptionId);

        // Confirming [Accept Quest] accepts the quest.
        Assert.True(interaction.ConfirmDialogue());
        Assert.Equal(QuestState.InProgress, quests.GetState("BreakTheBandits"));
        Assert.False(interaction.Dialogue.IsVisible);

        // Talking again shows the in-progress chatter with the merchant [Trade & Forge] option.
        PressInteract(source, input, interaction);
        Assert.Equal(DialogueKind.InProgress, interaction.Dialogue.Kind);
        int tradeIndex = FindOption(interaction.Dialogue.Options, DialogueOverlay.TradeOptionId);
        Assert.True(tradeIndex >= 0);
        Assert.True(interaction.Dialogue.Select(tradeIndex));
        Assert.False(interaction.ConfirmDialogue());

        Assert.NotNull(shopRequest);
        Assert.Equal("Quartermaster", shopRequest!.Value.NpcId);
        Assert.Equal("quartermaster_shop", shopRequest.Value.ShopId);
        Assert.Equal("quartermaster_shop", interaction.LastRequestedShopId);
        Assert.False(interaction.Dialogue.IsVisible);

        // The merchant trade overlay has only the Trade/Forge tab and buys/sells through the real shop data.
        Assert.Single(Enum.GetValues<ShopOverlay.Tab>());
        Assert.Equal(ShopOverlay.Tab.TradeForge, overlay.ActiveTab);
        Assert.True(overlay.IsOpen);
        Assert.Equal("quartermaster_shop", overlay.CurrentShopId);

        InventoryComponent playerInventory = entities.GetPool<InventoryComponent>().Get(player);
        int goldBefore = playerInventory.Gold;
        int draughtsBefore = CountItem(playerInventory, "HealingDraught");
        Assert.True(overlay.TryPrimaryAction());
        Assert.Equal(goldBefore - 35, playerInventory.Gold);
        Assert.Equal(draughtsBefore + 1, CountItem(playerInventory, "HealingDraught"));

        Assert.True(overlay.TrySellSelected());
        Assert.Equal(goldBefore - 35 + 15, playerInventory.Gold);
        Assert.Equal(draughtsBefore, CountItem(playerInventory, "HealingDraught"));
    }

    [Fact]
    public void TutorialHintAndControlLegendNeverOverlapAndPolishTextWrapsWithoutAllocating()
    {
        foreach (int width in _viewportSizes)
        {
            Point viewport = new(width, 1080);
            Rectangle hintRect = HudRenderer.GetTutorialPromptBounds(viewport, 900, 150);
            Rectangle legendRect = HudRenderer.GetControlLegendBounds(viewport, 320, 220);
            Rectangle legendWithBannerRect = HudRenderer.GetControlLegendBounds(viewport, 320, 220, 180);

            Assert.False(hintRect.Intersects(legendRect));
            Assert.False(hintRect.Intersects(legendWithBannerRect));
            Assert.True(hintRect.Right <= width && legendRect.Bottom <= 1080);
            Assert.True(legendWithBannerRect.Y >= hintRect.Bottom || legendWithBannerRect.X >= hintRect.Right);
        }

        const string polishText =
            "Dezerterzy napadają na trakt każdej nocy, a straż obozu nie może ich powstrzymać bez pomocy. "
            + "Wędrowiec żąda zapłaty za każdą przysługę — źdźbło trawy, łuk i ćwiek nie wystarczą.";

        Span<TextLineSlice> lines = stackalloc TextLineSlice[64];
        int warmup = UiTextLayout.WrapText(polishText, 360f, 1f, lines);
        Assert.True(warmup > 1);
        Assert.True(warmup <= lines.Length);

        long before = GC.GetAllocatedBytesForCurrentThread();
        int count = 0;

        for (int pass = 0; pass < 100; pass++)
        {
            count = UiTextLayout.WrapText(polishText, 360f, 1f, lines);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(warmup, count);

        for (int i = 0; i < count; i++)
        {
            TextLineSlice line = lines[i];
            Assert.True(line.Length > 0);
            Assert.InRange(UiTextLayout.MeasureLineWidth(line), 0, 360);
            Assert.InRange(line.Start, 0, polishText.Length - line.Length);
            Assert.InRange(line.Start + line.Length, 0, polishText.Length);
        }

        // Scroll clamping keeps a long Polish entry inside its panel viewport.
        Assert.Equal(0, UiTextLayout.ClampScroll(-10, 120, 200));
        Assert.Equal(80, UiTextLayout.ClampScroll(999, 280, 200));
    }

    [Fact]
    public void EquippedLoadoutHelpersExposeAllSlotsEquippedTagsAndLanternStates()
    {
        EquipmentComponent equipment = new()
        {
            MainHandItemId = "RustyBlade",
            OffHandItemId = "Lantern",
            ArmorItemId = "RaggedCloak",
        };
        InventoryComponent inventory = new() { EquippedRelicId = "MireheartRelic" };

        Assert.Equal(HudRenderer.EquipSlot.MainHand, HudRenderer.ResolveEquippedSlot(equipment, inventory, "RustyBlade"));
        Assert.Equal(HudRenderer.EquipSlot.OffHand, HudRenderer.ResolveEquippedSlot(equipment, inventory, "Lantern"));
        Assert.Equal(HudRenderer.EquipSlot.Armor, HudRenderer.ResolveEquippedSlot(equipment, inventory, "RaggedCloak"));
        Assert.Equal(HudRenderer.EquipSlot.Relic, HudRenderer.ResolveEquippedSlot(equipment, inventory, "MireheartRelic"));
        Assert.Equal(HudRenderer.EquipSlot.None, HudRenderer.ResolveEquippedSlot(equipment, inventory, "HealingDraught"));
        Assert.True(HudRenderer.IsEquipped(equipment, inventory, "RustyBlade"));
        Assert.False(HudRenderer.IsEquipped(equipment, inventory, "HealingDraught"));
        Assert.Equal("RustyBlade", HudRenderer.GetMainHandItemId(equipment));
        Assert.Equal("Lantern", HudRenderer.GetOffHandItemId(equipment));
        Assert.Equal("RaggedCloak", HudRenderer.GetArmorItemId(equipment));
        Assert.Equal("MireheartRelic", HudRenderer.GetEquippedRelicId(inventory));

        Assert.True(HudRenderer.IsEquippedTag(HudRenderer.EquippedTagEn));
        Assert.True(HudRenderer.IsEquippedTag(HudRenderer.EquippedTagPl));
        Assert.Equal("[E]", HudRenderer.EquippedTagEn);
        Assert.Equal("[ZAŁ.]", HudRenderer.EquippedTagPl);
        Assert.False(HudRenderer.IsEquippedTag("HealingDraught"));

        StealthComponent stealth = new() { IsLanternLit = true };
        Assert.Equal(HudRenderer.LanternGearState.EquippedLit, HudRenderer.GetLanternState(equipment, stealth));
        stealth.IsLanternLit = false;
        Assert.Equal(HudRenderer.LanternGearState.EquippedUnlit, HudRenderer.GetLanternState(equipment, stealth));
        equipment.OffHandItemId = "IronShield";
        Assert.Equal(HudRenderer.LanternGearState.NotEquipped, HudRenderer.GetLanternState(equipment, stealth));
    }

    [Fact]
    public void PlayerSpriteSheetAdvancesIdleWalkWindupStrikeStaggerWithoutTiltOrAllocations()
    {
        EntityManager entities = new();
        EventBus events = new();
        World world = new(entities, events);
        world.AddSystem(new AnimationSystem(entities, events));

        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new ActionStateComponent(ActionState.Idle, ActionPhase.None));
        entities.AddComponent(player, new VelocityComponent(Vector2.Zero, 100f));
        entities.AddComponent(player, new SpriteComponent("player/vanguard"));
        entities.AddComponent(player, new SpriteAnimationComponent(AnimationClip.Idle));
        entities.AddComponent(player, new VisualTransformComponent("wpn_sword"));

        ComponentPool<ActionStateComponent> actions = entities.GetPool<ActionStateComponent>();
        ComponentPool<SpriteAnimationComponent> animations = entities.GetPool<SpriteAnimationComponent>();
        ComponentPool<VisualTransformComponent> visuals = entities.GetPool<VisualTransformComponent>();

        // Idle: frame 0, no tilt.
        world.Update(FrameTime);
        Assert.Equal(AnimationClip.Idle, animations.Get(player).Clip);
        Assert.Equal(PlayerSpriteSheetRules.IdleFrame, animations.Get(player).FrameIndex);
        Assert.Equal(0f, visuals.Get(player).RotationRadians);

        // Walk: cycles through the four walk frames, still without any rotation.
        actions.Get(player).CurrentState = ActionState.Moving;
        entities.GetPool<VelocityComponent>().Get(player).Velocity = new Vector2(100f, 0f);
        HashSet<int> walkFrames = new();
        int previousFrame = -1;
        int advanceCount = 0;

        for (int i = 0; i < 60; i++)
        {
            world.Update(FrameTime);
            SpriteAnimationComponent animation = animations.Get(player);
            Assert.Equal(AnimationClip.Walk, animation.Clip);
            Assert.InRange(animation.FrameIndex, PlayerSpriteSheetRules.WalkFirstFrame, PlayerSpriteSheetRules.WalkFirstFrame + PlayerSpriteSheetRules.WalkFrameCount - 1);
            Assert.Equal(0f, visuals.Get(player).RotationRadians);
            walkFrames.Add(animation.FrameIndex);
            if (previousFrame >= 0 && previousFrame != animation.FrameIndex)
            {
                advanceCount++;
            }

            previousFrame = animation.FrameIndex;
        }

        Assert.True(walkFrames.Count >= 2, "The walk animation never advanced between frames.");
        Assert.True(advanceCount >= 2, "The walk animation did not cycle over time.");

        // Windup: authored windup cell.
        actions.Get(player).CurrentState = ActionState.Attacking;
        actions.Get(player).CurrentPhase = ActionPhase.Windup;
        world.Update(FrameTime);
        Assert.Equal(AnimationClip.Windup, animations.Get(player).Clip);
        Assert.Equal(PlayerSpriteSheetRules.WindupFrame, animations.Get(player).FrameIndex);
        Assert.Equal(0f, visuals.Get(player).RotationRadians);

        // Strike: active attack cell.
        actions.Get(player).CurrentPhase = ActionPhase.Active;
        world.Update(FrameTime);
        Assert.Equal(AnimationClip.Attack, animations.Get(player).Clip);
        Assert.Equal(PlayerSpriteSheetRules.StrikeFrame, animations.Get(player).FrameIndex);
        Assert.Equal(0f, visuals.Get(player).RotationRadians);

        // Stagger: hit-reaction cell.
        actions.Get(player).CurrentState = ActionState.Staggered;
        actions.Get(player).CurrentPhase = ActionPhase.None;
        world.Update(FrameTime);
        Assert.Equal(AnimationClip.Stagger, animations.Get(player).Clip);
        Assert.Equal(PlayerSpriteSheetRules.StaggerFrame, animations.Get(player).FrameIndex);
        Assert.Equal(0f, visuals.Get(player).RotationRadians);

        // Return to Walk and warm up reusable buffers before measuring steady-state allocations.
        actions.Get(player).CurrentState = ActionState.Moving;
        actions.Get(player).CurrentPhase = ActionPhase.None;
        entities.GetPool<VelocityComponent>().Get(player).Velocity = new Vector2(100f, 0f);

        for (int i = 0; i < 30; i++)
        {
            world.Update(FrameTime);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 120; i++)
        {
            world.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.Equal(0f, visuals.Get(player).RotationRadians);
    }

    private static int CreateSavePlayer(EntityManager entities, int level, int currentXp)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = level,
            CurrentXP = currentXp,
            NextLevelXP = 1_000,
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });
        entities.AddComponent(player, new SkillComponent());
        entities.AddComponent(player, new InventoryComponent());
        return player;
    }

    private static int CreateNpcTestPlayer(EntityManager entities, int gold)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 1,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });
        entities.AddComponent(player, new SkillComponent());
        entities.AddComponent(player, new InventoryComponent { Gold = gold });
        entities.AddComponent(player, new EquipmentComponent());
        return player;
    }

    private static int CreateNpc(EntityManager entities, Vector2 position, string npcId, string questId, string shopId)
    {
        int npc = entities.CreateEntity();
        entities.AddComponent(npc, new TransformComponent(position));
        entities.AddComponent(npc, new NPCComponent(
            npcId,
            "npc." + npcId.ToLowerInvariant() + ".name",
            questId,
            NPCComponent.DefaultInteractRange,
            "npc." + npcId.ToLowerInvariant() + ".greeting",
            shopId));
        return npc;
    }

    private static int CountItem(InventoryComponent inventory, string itemId)
    {
        int count = 0;

        for (int i = 0; i < inventory.Items.Count; i++)
        {
            if (string.Equals(inventory.Items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                count += inventory.Items[i].Quantity;
            }
        }

        return count;
    }

    private static int FindOption(IReadOnlyList<DialogueOption> options, string optionId)
    {
        for (int i = 0; i < options.Count; i++)
        {
            if (string.Equals(options[i].OptionId, optionId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static void PressInteract(FakeInputSource source, InputService input, InteractionSystem interaction)
    {
        source.Keyboard = new KeyboardState(Keys.E);
        input.Update();
        interaction.Update(0f);
        source.Keyboard = new KeyboardState();
        input.Update();
    }

    private static string CreateTempDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-phase14-15-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteTempDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }
}
