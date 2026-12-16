using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class BestiaryAndRelicTests : IDisposable
{
    private const float FrameTime = 1f / 60f;
    private const float BaseSpeed = 200f;
    private const string Compass = "ShatteredNavigatorsCompass";
    private const string IronBrand = "ExecutionersIronBrand";

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeInputSource _source = new();
    private readonly InputService _input;

    public BestiaryAndRelicTests()
    {
        _input = new InputService(_source);
    }

    public void Dispose()
    {
    }

    [Fact]
    public void KnowledgeIncrementsAndUnlocksTiers()
    {
        BestiaryService bestiary = new(_entities, _events);
        bestiary.AwardKnowledge("DireWolf", 1);
        Assert.Equal(1, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(1, bestiary.GetTier("DireWolf"));

        bestiary.AwardKnowledge("DireWolf", 4);
        Assert.Equal(5, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(2, bestiary.GetTier("DireWolf"));

        bestiary.AwardKnowledge("DireWolf", 7);
        Assert.Equal(12, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(3, bestiary.GetTier("DireWolf"));
        Assert.True(bestiary.IsTierUnlocked("DireWolf", 3));
    }

    [Fact]
    public void EnemyDeathAwardsBestiaryKnowledgeThroughTheEventBusAndIgnoresPlayers()
    {
        using BestiaryService bestiary = new(_entities, _events);

        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new TransformComponent(Vector2.Zero));
        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock));
        _events.Publish(new EntityDiedEvent(enemy, EntityManager.InvalidEntity));

        Assert.Equal(1, bestiary.GetKnowledge("DireWolf"));

        int player = CreatePlayer();
        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.Equal(0, bestiary.GetKnowledge("Vanguard"));
    }

    [Fact]
    public void CorpseClueAndLoreAltarInspectionAwardsThreeKnowledgeAndPublishesBanner()
    {
        using BestiaryService bestiary = new(_entities, _events);
        WorldPropSystem system = new(_entities, _events, _input, bestiary);
        List<WorldPropMessageEvent> messages = new();
        _events.Subscribe<WorldPropMessageEvent>(messages.Add);

        int player = CreatePlayer();
        int clue = CreateInspectionProp(WorldPropKind.CorpseClue, new Vector2(30f, 0f), "DireWolf");
        int altar = CreateInspectionProp(WorldPropKind.LoreAltar, new Vector2(30f, 0f), "Cultist");

        Step(system, Keys.E);

        Assert.Equal(BestiaryService.CorpseClueKnowledgeAward, bestiary.GetKnowledge("DireWolf"));
        Assert.Equal(BestiaryService.Tier1Threshold, bestiary.GetTier("DireWolf"));
        Assert.True(_entities.GetPool<WorldPropComponent>().Get(clue).IsTriggered);
        Assert.Equal(clue, system.LastInspectedProp);
        Assert.Equal("DireWolf", system.LastInspectedArchetype);
        Assert.Equal(WorldPropMessageKind.LoreDiscovered, system.LastMessageKind);
        Assert.Equal(WorldPropMessageKind.LoreDiscovered, Assert.Single(messages).Kind);

        Step(system, Keys.None);
        Step(system, Keys.E);

        Assert.Equal(BestiaryService.CorpseClueKnowledgeAward, bestiary.GetKnowledge("Cultist"));
        Assert.True(_entities.GetPool<WorldPropComponent>().Get(altar).IsTriggered);
        Assert.Equal(altar, system.LastInspectedProp);
        Assert.Equal(2, messages.Count);
    }

    [Fact]
    public void InspectedCorpseClueCannotBeInspectedTwice()
    {
        using BestiaryService bestiary = new(_entities, _events);
        WorldPropSystem system = new(_entities, _events, _input, bestiary);
        CreatePlayer();
        CreateInspectionProp(WorldPropKind.CorpseClue, new Vector2(30f, 0f), "DireWolf");

        Step(system, Keys.E);
        Step(system, Keys.None);
        Step(system, Keys.E);

        Assert.Equal(BestiaryService.CorpseClueKnowledgeAward, bestiary.GetKnowledge("DireWolf"));
    }

    [Fact]
    public void RelicEquipAndUnequipStayRestrictedToSafeZonesOrCampfires()
    {
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        int darkPlayer = CreatePlayerWithZone(ZoneKind.Dark);
        Assert.False(inventoryService.EquipRelic(darkPlayer, Compass));
        Assert.False(inventoryService.UnequipRelic(darkPlayer));

        int safePlayer = CreatePlayerWithZone(ZoneKind.Safe);
        Assert.True(inventoryService.EquipRelic(safePlayer, Compass));
        Assert.Equal(Compass, _entities.GetPool<InventoryComponent>().Get(safePlayer).EquippedRelicId);
        Assert.True(inventoryService.UnequipRelic(safePlayer));
        Assert.Equal(string.Empty, _entities.GetPool<InventoryComponent>().Get(safePlayer).EquippedRelicId);

        int wanderer = CreatePlayerWithZone(ZoneKind.Dark);
        Assert.False(inventoryService.EquipRelic(wanderer, Compass));
        int campfire = _entities.CreateEntity();
        _entities.AddComponent(campfire, new TransformComponent(new Vector2(40f, 0f)));
        _entities.AddComponent(campfire, new CampfireComponent("Camp", "Test") { InteractRange = 72f });
        Assert.True(inventoryService.EquipRelic(wanderer, Compass));
    }

    [Fact]
    public void BestiaryKnowledgeAndEquippedRelicPersistThroughSaveData()
    {
        using BestiaryService bestiary = new(_entities, _events);
        bestiary.AwardKnowledge("DireWolf", 5);

        int player = CreatePlayer();
        _entities.GetPool<InventoryComponent>().Get(player).EquippedRelicId = Compass;

        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-best-" + Guid.NewGuid().ToString("N"));
        InventoryService inventoryService = new(_entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
        SaveService save = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: bestiary);

        try
        {
            Assert.True(save.Save(player));
            SaveData data = save.Load()!;
            Assert.Equal(5, data.BestiaryKnowledge["DireWolf"]);
            Assert.Equal(Compass, data.EquippedRelicId);

            using BestiaryService restoredBestiary = new(_entities, _events);
            SaveService restoredSave = new(_entities, new QuestService(_entities, _events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>()), inventoryService, directory, bestiary: restoredBestiary);
            int target = CreatePlayer();
            Assert.True(restoredSave.Apply(target, data));
            Assert.Equal(5, restoredBestiary.GetKnowledge("DireWolf"));
            Assert.Equal(Compass, _entities.GetPool<InventoryComponent>().Get(target).EquippedRelicId);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void ShatteredCompassDisablesGuardButPreservesBackstep()
    {
        Assert.True(RelicCatalog.TryGet(null, Compass, out RelicDefinition compass));
        Assert.False(compass.CanBlock);
        Assert.False(compass.CanParry);

        int guarded = CreateRelicPlayer(Compass);
        _entities.AddComponent(guarded, new DefenseComponent(DefensiveStyle.ParryBlock) { GuardCapable = true });
        ref ActionStateComponent guardState = ref _entities.GetPool<ActionStateComponent>().Get(guarded);
        guardState.CurrentState = ActionState.Blocking;
        DefenseSystem defense = new(_entities, _events, _input);
        defense.Update(FrameTime);

        DefenseComponent defenseState = _entities.GetPool<DefenseComponent>().Get(guarded);
        Assert.False(defenseState.IsGuarding);
        Assert.False(defenseState.IsBlocking);
        Assert.False(defenseState.BlockHeld);

        int runner = CreateRelicPlayer(Compass);
        ActionStateSystem actions = new(_entities, _input, _events);
        Step(actions, Keys.Space);

        ActionStateComponent state = _entities.GetPool<ActionStateComponent>().Get(runner);
        Assert.Equal(ActionState.Backstep, state.CurrentState);
        float expectedCost = ActionStateSystem.BackstepStaminaCost * compass.BackstepStaminaCostMultiplier;
        Assert.Equal(100f - expectedCost, _entities.GetPool<StatsComponent>().Get(runner).CurrentStamina, 3);
    }

    [Fact]
    public void EquippedRelicsApplyTheirMultipliersFromRelicsJson()
    {
        Assert.True(RelicCatalog.TryGet(null, IronBrand, out RelicDefinition brand));
        Assert.True(RelicCatalog.TryGet(null, Compass, out RelicDefinition compass));

        int attacker = CreateRelicPlayer(IronBrand);
        ActionStateSystem actions = new(_entities, _input, _events);
        Step(actions, Keys.J);

        ActionStateComponent state = _entities.GetPool<ActionStateComponent>().Get(attacker);
        Assert.Equal(ActionStateSystem.AttackWindupDuration * brand.WindupDurationMultiplier, state.WindupDuration, 4);

        int runner = CreateRelicPlayer(Compass);
        MovementSystem movement = new(_entities, _input);
        Step(movement, Keys.W);

        Vector2 velocity = _entities.GetPool<VelocityComponent>().Get(runner).Velocity;
        Assert.Equal(-BaseSpeed * compass.MovementSpeedMultiplier, velocity.Y, 3);
    }

    [Fact]
    public void ShatteredCompassRevealsBearTrapsInUnlitDarkness()
    {
        WorldPropSystem system = new(_entities, _events, _input);
        int trap = CreateInspectionProp(WorldPropKind.BearTrap, new Vector2(400f, 0f), string.Empty);
        _entities.AddComponent(trap, new SpriteComponent("prop_bear_trap"));
        int player = CreatePlayer();
        _entities.AddComponent(player, new StealthComponent());

        system.Update(0f);
        Assert.Equal(31, _entities.GetPool<SpriteComponent>().Get(trap).Tint.A);

        _entities.GetPool<InventoryComponent>().Get(player).EquippedRelicId = Compass;
        system.Update(0f);
        Assert.Equal(255, _entities.GetPool<SpriteComponent>().Get(trap).Tint.A);
    }

    [Fact]
    public void EliteEnemiesGetHalfMoreHealthAndAnEliteTint()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock)
        {
            MaxHealth = 40f,
            CurrentHealth = 40f,
        });
        _entities.AddComponent(enemy, new SpriteComponent("enemy_direwolf"));

        DataLoader.MakeElite(_entities, enemy);

        StatsComponent stats = _entities.GetPool<StatsComponent>().Get(enemy);
        Assert.True(stats.IsElite);
        Assert.Equal(40f * DataLoader.EliteHealthMultiplier, stats.MaxHealth, 3);
        Assert.Equal(stats.MaxHealth, stats.CurrentHealth, 3);
        Assert.Equal(DataLoader.EliteTint, _entities.GetPool<SpriteComponent>().Get(enemy).Tint);
    }

    [Fact]
    public void BestiaryOverlayTogglesOnTheBKeyAndCyclesEntries()
    {
        using BestiaryService bestiary = new(_entities, _events);
        BestiaryOverlay overlay = new(bestiary);
        Assert.True(overlay.ArchetypeIds.Count > 1);

        _source.Keyboard = new KeyboardState(Keys.B);
        _input.Update();
        overlay.Update(FrameTime, _input);
        Assert.True(overlay.IsOpen);
        Assert.Equal(0, overlay.SelectedIndex);

        _source.Keyboard = new KeyboardState(Keys.S);
        _input.Update();
        overlay.Update(FrameTime, _input);
        Assert.Equal(1, overlay.SelectedIndex);

        _source.Keyboard = new KeyboardState();
        _input.Update();
        overlay.Update(FrameTime, _input);
        _source.Keyboard = new KeyboardState(Keys.B);
        _input.Update();
        overlay.Update(FrameTime, _input);
        Assert.False(overlay.IsOpen);
    }

    private void Step(ActionStateSystem system, Keys keys)
    {
        _source.Keyboard = keys == Keys.None ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();
        system.Update(FrameTime);
    }

    private void Step(MovementSystem system, Keys keys)
    {
        _source.Keyboard = keys == Keys.None ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();
        system.Update(FrameTime);
    }

    private void Step(WorldPropSystem system, Keys keys)
    {
        _source.Keyboard = keys == Keys.None ? new KeyboardState() : new KeyboardState(keys);
        _input.Update();
        system.Update(0f);
    }

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });
        _entities.AddComponent(player, new InventoryComponent());
        _entities.AddComponent(player, new EquipmentComponent());
        _entities.AddComponent(player, new SkillComponent());
        return player;
    }

    private int CreateRelicPlayer(string relicId)
    {
        int player = CreatePlayer();
        _entities.GetPool<InventoryComponent>().Get(player).EquippedRelicId = relicId;
        _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(player, new VelocityComponent(BaseSpeed));
        return player;
    }

    private int CreatePlayerWithZone(ZoneKind kind)
    {
        int player = CreatePlayer();
        _entities.AddComponent(player, new ZoneComponent("Test", kind, "g", "w", "a"));
        return player;
    }

    private int CreateInspectionProp(WorldPropKind kind, Vector2 position, string archetypeId)
    {
        int prop = _entities.CreateEntity();
        _entities.AddComponent(prop, new TransformComponent(position));
        _entities.AddComponent(prop, new WorldPropComponent
        {
            Kind = kind,
            EffectRadius = 72f,
            ArchetypeId = archetypeId,
        });
        return prop;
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
