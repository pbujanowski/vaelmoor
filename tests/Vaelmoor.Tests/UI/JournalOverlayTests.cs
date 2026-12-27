using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.UI;

public sealed class JournalOverlayTests
{
    private static readonly string[] _gateAShortcut = { "GateA" };
    [Fact]
    public void JournalKeyAndGamePadButtonToggleThroughInputService()
    {
        FakeInputSource source = new();
        InputService input = new(source);

        source.Keyboard = new KeyboardState(InputService.JournalKey);
        input.Update();
        Assert.True(input.IsJournalPressed);

        input.Update();
        Assert.False(input.IsJournalPressed);

        source.Keyboard = new KeyboardState();
        source.GamePad = GamePad(buttons: InputService.JournalButton);
        input.Update();
        Assert.True(input.IsJournalPressed);
    }

    [Fact]
    public void OpenClosePausesWorldAndRestoresGameplayInput()
    {
        FakeInputSource source = new();
        InputService input = new(source);
        JournalOverlay journal = new();
        bool worldUpdated = false;

        source.Keyboard = new KeyboardState(InputService.JournalKey);
        input.Update();
        journal.Update(0f, input);
        worldUpdated = !(journal.IsOpen || input.IsJournalPressed);

        Assert.True(journal.IsOpen);
        Assert.False(worldUpdated);

        source.Keyboard = new KeyboardState();
        input.Update();
        journal.Update(0f, input);
        worldUpdated = !journal.IsOpen;

        Assert.True(journal.IsOpen);
        Assert.False(worldUpdated);

        source.Keyboard = new KeyboardState(Keys.Escape);
        input.Update();
        journal.Update(0f, input);

        Assert.False(journal.IsOpen);

        source.Keyboard = new KeyboardState(Keys.J);
        input.Update();

        Assert.True(input.IsAttackPressed);
    }

    [Fact]
    public void GamePadButtonOpensAndBackClosesTheJournal()
    {
        FakeInputSource source = new();
        InputService input = new(source);
        JournalOverlay journal = new();

        source.GamePad = GamePad(buttons: InputService.JournalButton);
        input.Update();
        journal.Update(0f, input);
        Assert.True(journal.IsOpen);

        source.GamePad = default;
        input.Update();
        journal.Update(0f, input);
        Assert.True(journal.IsOpen);

        source.GamePad = GamePad(buttons: Buttons.B);
        input.Update();
        journal.Update(0f, input);
        Assert.False(journal.IsOpen);
    }

    [Fact]
    public void TabsSwitchWithKeyboardAndGamePadAxes()
    {
        FakeInputSource source = new();
        InputService input = new(source);
        JournalOverlay journal = new();
        journal.Open();
        Assert.Equal(JournalTab.Quests, journal.ActiveTab);

        source.Keyboard = new KeyboardState(Keys.D);
        input.Update();
        journal.Update(0.1f, input);
        Assert.Equal(JournalTab.Map, journal.ActiveTab);

        source.Keyboard = new KeyboardState();
        input.Update();
        journal.Update(0f, input);
        Assert.Equal(JournalTab.Map, journal.ActiveTab);

        source.GamePad = GamePad(thumb: new Vector2(-1f, 0f));
        input.Update();
        journal.Update(0.1f, input);
        Assert.Equal(JournalTab.Quests, journal.ActiveTab);
    }

    [Fact]
    public void MapMarkersMatchDecodedLayoutAndHideUndiscoveredSecrets()
    {
        EntityManager entities = new();
        EventBus events = new();
        ZoneMapLayout layout = CreateLayout();
        ZoneDefinition zone = CreateZone();
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase) { [zone.Id] = zone };
        ZoneTransitionService transitions = new(entities, events, zones, new Dictionary<string, EnemyDefinition>(), _ => layout, _ => { });
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        Assert.True(transitions.LoadZone(zone.Id, "default", player));
        entities.GetPool<TransformComponent>().Get(player).Position = new Vector2((3.5f) * layout.TileSize, (4.5f) * layout.TileSize);

        WorldPropSystem worldProps = new(entities, events);
        worldProps.RestoreUnlockedShortcuts(_gateAShortcut);
        LocalizationService localization = CreateLocalization();
        JournalOverlay journal = new(
            quests: null,
            localization: localization,
            zones: zones,
            transitions: transitions,
            props: worldProps,
            bestiary: null,
            items: null,
            entities: entities);

        journal.Open();
        journal.SetTab(JournalTab.Map);

        Assert.True(journal.HasMap);
        Assert.Equal(layout.Width, journal.MapWidth);
        Assert.Equal(layout.Height, journal.MapHeight);
        Assert.Equal("Test Zone", journal.MapZoneName);
        Assert.Equal("TestZone", journal.MapZoneId, ignoreCase: true);
        AssertContainsMarker(journal, JournalMapMarkerKind.Player, 3, 4);
        AssertContainsMarker(journal, JournalMapMarkerKind.Campfire, 2, 2);
        AssertContainsMarker(journal, JournalMapMarkerKind.Npc, 3, 2);
        AssertContainsMarker(journal, JournalMapMarkerKind.Portal, 5, 2);
        AssertContainsMarker(journal, JournalMapMarkerKind.EntryPoint, 1, 1);
        AssertContainsMarker(journal, JournalMapMarkerKind.Boss, 7, 4);
        AssertContainsMarker(journal, JournalMapMarkerKind.Shortcut, 4, 4);
        AssertDoesNotContainMarker(journal, 5, 4);
        AssertDoesNotContainMarker(journal, 6, 4);
        Assert.Equal(7, journal.MapMarkerCount);
    }

    [Fact]
    public void MapOmenAppearsOnlyWhileTheZoneEcologyShiftIsActive()
    {
        EntityManager entities = new();
        EventBus events = new();
        ZoneMapLayout layout = CreateLayout();
        ZoneDefinition baseZone = CreateZone();
        ZoneDefinition zone = new()
        {
            Id = baseZone.Id,
            Kind = baseZone.Kind,
            MapPath = baseZone.MapPath,
            GroundTextureKey = baseZone.GroundTextureKey,
            WallTextureKey = baseZone.WallTextureKey,
            AmbientAudioKey = baseZone.AmbientAudioKey,
            BiomeTags = baseZone.BiomeTags,
            BossEnemyId = baseZone.BossEnemyId,
            EntryPoints = baseZone.EntryPoints,
            Campfires = baseZone.Campfires,
            Npcs = baseZone.Npcs,
            Portals = baseZone.Portals,
            Props = baseZone.Props,
            Ecology = new ZoneEcologyDefinition
            {
                BaselineDominantFaction = EnemyArchetype.Human,
                Shift = new ZoneEcologyShiftDefinition
                {
                    DominantFaction = EnemyArchetype.Beast,
                    SpawnTableDelta = new Dictionary<EnemyArchetype, int> { [EnemyArchetype.Beast] = 20 },
                    OmenKey = "ecology.testZone.omen",
                    TransitionRule = new ZoneEcologyTransitionRule
                    {
                        Kind = ZoneEcologyTransitionKind.RunSeedRoll,
                        ChancePercent = 100,
                    },
                },
            },
        };
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase) { [zone.Id] = zone };
        ZoneEcologyService ecology = new(entities, zones, events);
        ZoneTransitionService transitions = new(entities, events, zones, new Dictionary<string, EnemyDefinition>(), _ => layout, _ => { }, ecology: ecology);
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        Assert.True(transitions.LoadZone(zone.Id, "default", player));

        LocalizationService localization = new(new Dictionary<string, string>
        {
            ["zone.TestZone"] = "Test Zone",
            ["ecology.testZone.omen"] = "The pack has crossed the treeline and the camp smells of wet fur.",
        });
        JournalOverlay journal = new(
            quests: null,
            localization: localization,
            zones: zones,
            transitions: transitions,
            props: null,
            bestiary: null,
            items: null,
            entities: entities,
            ecology: ecology);

        journal.Open();
        journal.SetTab(JournalTab.Map);
        Assert.Equal("The pack has crossed the treeline and the camp smells of wet fur.", journal.MapOmenText);

        ecology.SetShiftActive(zone.Id, active: false);
        journal.Open();
        journal.SetTab(JournalTab.Map);
        Assert.Equal(string.Empty, journal.MapOmenText);
        ecology.Dispose();
    }

    [Fact]
    public void QuestTabShowsLockedChainsAndResolvedBranchOutcome()
    {
        EntityManager entities = new();
        EventBus events = new();
        Dictionary<string, QuestDefinition> quests = new(StringComparer.OrdinalIgnoreCase)
        {
            ["TestQuest"] = new QuestDefinition
            {
                Id = "TestQuest",
                TitleKey = "quest.one.title",
                Objectives = new[]
                {
                    new QuestObjectiveDefinition { Type = QuestObjectiveType.KillArchetype, TargetId = "Beast", RequiredCount = 2 },
                },
                Rewards = new QuestRewardDefinition { XP = 50 },
                Branches = new[]
                {
                    new QuestBranchDefinition
                    {
                        BranchId = "A",
                        TitleKey = "branch.purify.title",
                        TargetNpcId = "npc",
                        Rewards = new QuestRewardDefinition { XP = 60, Gold = 10 },
                        WorldFlagSet = new[] { "heart_purified" },
                    },
                },
            },
            ["NextQuest"] = new QuestDefinition
            {
                Id = "NextQuest",
                TitleKey = "quest.two.title",
                PrerequisiteQuestId = "TestQuest",
                Objectives = new[]
                {
                    new QuestObjectiveDefinition { Type = QuestObjectiveType.CollectItem, TargetId = "Moss", RequiredCount = 1 },
                },
                Rewards = new QuestRewardDefinition { XP = 20 },
            },
            ["LockedQuest"] = new QuestDefinition
            {
                Id = "LockedQuest",
                TitleKey = "quest.three.title",
                PrerequisiteQuestId = "NextQuest",
                Objectives = new[]
                {
                    new QuestObjectiveDefinition { Type = QuestObjectiveType.KillEnemy, TargetId = "Cultist", RequiredCount = 1 },
                },
                Rewards = new QuestRewardDefinition { XP = 30 },
            },
        };
        QuestService questService = new(entities, events, quests, new Dictionary<string, EnemyDefinition>());
        Assert.True(questService.RestoreQuest("TestQuest", new[] { 2 }));
        Assert.True(questService.TryResolveBranch("TestQuest", "A"));
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase) { ["TestZone"] = CreateZone() };
        JournalOverlay journal = new(quests: questService, localization: CreateLocalization(), zones: zones);

        journal.Open();

        Assert.Equal(3, journal.QuestCount);
        Assert.True(journal.SelectQuest("TestQuest"));
        string details = string.Join("\n", journal.SelectedQuestDetailLines);
        Assert.Contains("Test Quest One", details);
        Assert.Contains("Giver:", details);
        Assert.Contains("Npc Test", details);
        Assert.Contains("Purify the heart", details);
        Assert.Contains("Mire cleansed", details);
        Assert.Contains("2/2", details);

        Assert.True(journal.SelectQuest("LockedQuest"));
        Assert.Equal("Locked", journal.SelectedQuestStateLabel);
        details = string.Join("\n", journal.SelectedQuestDetailLines);
        Assert.Contains("Requires: Next Quest", details);
        Assert.Contains("Chain:", details);
        Assert.Contains("Test Quest One", details);
    }

    [Fact]
    public void SealedPortalPublishesLocalizedLockReason()
    {
        EntityManager entities = new();
        EventBus events = new();
        ZoneMapLayout layout = CreateLayout();
        ZoneDefinition zone = CreateZone(prerequisiteQuestId: "TestQuest");
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase)
        {
            [zone.Id] = zone,
            ["OtherZone"] = new ZoneDefinition { Id = "OtherZone", Kind = ZoneKind.Safe },
        };
        Dictionary<string, QuestDefinition> quests = new(StringComparer.OrdinalIgnoreCase)
        {
            ["TestQuest"] = new QuestDefinition
            {
                Id = "TestQuest",
                TitleKey = "quest.one.title",
                Objectives = new[]
                {
                    new QuestObjectiveDefinition { Type = QuestObjectiveType.KillArchetype, TargetId = "Beast", RequiredCount = 1 },
                },
            },
        };
        QuestService questService = new(entities, events, quests, new Dictionary<string, EnemyDefinition>());
        ZoneTransitionService transitions = new(entities, events, zones, new Dictionary<string, EnemyDefinition>(), _ => layout, _ => { });
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new ColliderComponent(32, 32, isSolid: false));
        entities.AddComponent(player, new PlayerTagComponent());
        Assert.True(transitions.LoadZone(zone.Id, "default", player));
        entities.GetPool<TransformComponent>().Get(player).Position = new Vector2((5.5f) * layout.TileSize, (2.5f) * layout.TileSize);
        List<WorldPropMessageEvent> messages = new();
        events.Subscribe<WorldPropMessageEvent>(messages.Add);
        ZoneTransitionSystem system = new(entities, transitions, null, null, events, questService);

        system.Update(0f);
        system.Update(0f);

        Assert.Equal(0, system.TransitionCount);
        Assert.Single(messages);
        Assert.Equal(WorldPropMessageKind.PortalLocked, messages[0].Kind);
        Assert.Equal(FloatingTextSystem.PortalLockedLocalizationKey, FloatingTextSystem.GetLocalizationKey(FloatingTextKind.PortalLocked));
    }

    [Fact]
    public void SteadyStateUpdateAndDrawAllocateNothing()
    {
        EntityManager entities = new();
        EventBus events = new();
        ZoneMapLayout layout = CreateLayout();
        ZoneDefinition zone = CreateZone();
        Dictionary<string, ZoneDefinition> zones = new(StringComparer.OrdinalIgnoreCase) { [zone.Id] = zone };
        ZoneTransitionService transitions = new(entities, events, zones, new Dictionary<string, EnemyDefinition>(), _ => layout, _ => { });
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new PlayerTagComponent());
        Assert.True(transitions.LoadZone(zone.Id, "default", player));
        Dictionary<string, QuestDefinition> quests = new(StringComparer.OrdinalIgnoreCase)
        {
            ["TestQuest"] = new QuestDefinition
            {
                Id = "TestQuest",
                TitleKey = "quest.one.title",
                Objectives = new[]
                {
                    new QuestObjectiveDefinition { Type = QuestObjectiveType.KillArchetype, TargetId = "Beast", RequiredCount = 1 },
                },
            },
        };
        QuestService questService = new(entities, events, quests, new Dictionary<string, EnemyDefinition>());
        JournalOverlay journal = new(
            questService,
            CreateLocalization(),
            zones,
            transitions,
            props: null,
            bestiary: null,
            items: null,
            entities: entities);
        FakeInputSource source = new();
        InputService input = new(source);
        input.Update();
        journal.Open();
        journal.SetTab(JournalTab.Map);
        journal.Update(0f, input);
        journal.Draw();

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            journal.Update(0.016f, input);
            journal.Draw();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    private static void AssertContainsMarker(JournalOverlay journal, JournalMapMarkerKind kind, int tileX, int tileY)
    {
        for (int i = 0; i < journal.MapMarkerCount; i++)
        {
            JournalMapMarker marker = journal.GetMapMarker(i);

            if (marker.Kind == kind && marker.TileX == tileX && marker.TileY == tileY)
            {
                return;
            }
        }

        Assert.Fail($"Missing map marker {kind} at ({tileX}, {tileY}).");
    }

    private static void AssertDoesNotContainMarker(JournalOverlay journal, int tileX, int tileY)
    {
        for (int i = 0; i < journal.MapMarkerCount; i++)
        {
            JournalMapMarker marker = journal.GetMapMarker(i);

            if (marker.TileX == tileX && marker.TileY == tileY)
            {
                Assert.Fail($"Unexpected map marker {marker.Kind} at ({tileX}, {tileY}).");
            }
        }
    }

    private static ZoneMapLayout CreateLayout()
    {
        const int width = 8;
        const int height = 6;
        Color[] pixels = new Color[width * height];
        Array.Fill(pixels, Color.LimeGreen);
        pixels[0] = Color.Black;
        pixels[(4 * width) + 7] = Color.Red;
        return ZoneLoaderService.ParseLayout(pixels, width, height, 64);
    }

    private static ZoneDefinition CreateZone(string prerequisiteQuestId = "")
    {
        return new ZoneDefinition
        {
            Id = "TestZone",
            Kind = ZoneKind.Dark,
            BiomeTags = new[] { "Forest" },
            BossEnemyId = "BossX",
            EntryPoints = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase)
            {
                ["default"] = new Point(1, 1),
            },
            Campfires = new[] { new ZoneCampfireDefinition("fire", 2, 2) },
            Npcs = new[] { new ZoneNpcDefinition("npc", "npc.test.name", "TestQuest", 3, 2) },
            Portals = new[] { new ZonePortalDefinition(5, 2, "OtherZone", "from_test", false, prerequisiteQuestId) },
            Props = new[]
            {
                new ZonePropDefinition(WorldPropKind.OneWayGate, 4, 4, "GateA"),
                new ZonePropDefinition(WorldPropKind.OneWayGate, 5, 4, "GateB"),
                new ZonePropDefinition(WorldPropKind.CorpseClue, 6, 4, archetypeId: "Wolf"),
            },
        };
    }

    private static LocalizationService CreateLocalization()
    {
        return new LocalizationService(new Dictionary<string, string>
        {
            ["zone.TestZone"] = "Test Zone",
            ["npc.test.name"] = "Npc Test",
            ["quest.one.title"] = "Test Quest One",
            ["quest.two.title"] = "Next Quest",
            ["quest.three.title"] = "Locked Quest",
            ["branch.purify.title"] = "Purify the heart",
            ["world.flag.heart_purified"] = "Mire cleansed",
            ["hud.quest.state.inProgress"] = "In progress",
            ["hud.quest.state.ready"] = "Ready to turn in",
            ["hud.quest.state.completed"] = "Completed",
            ["hud.quest.state.locked"] = "Locked",
            ["hud.quest.state.available"] = "Available",
            ["hud.quest.giver"] = "Giver:",
            ["hud.quest.objective"] = "Objective:",
            ["hud.quest.rewards"] = "Rewards:",
            ["hud.quest.prerequisite"] = "Requires:",
            ["hud.quest.chain"] = "Chain:",
            ["hud.quest.branch"] = "Choice:",
            ["hud.quest.flags"] = "World flags:",
        });
    }

    private static GamePadState GamePad(Vector2 thumb = default, Buttons buttons = Buttons.None)
    {
        return new GamePadState(
            new GamePadThumbSticks(thumb, Vector2.Zero),
            new GamePadTriggers(),
            new GamePadButtons(buttons),
            new GamePadDPad());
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
