using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Services;

/// <summary>
/// Weapon archetypes (T26.2): per-weapon timing, reach and arc overrides resolved through
/// <see cref="WeaponArchetype"/>, with the combat tuning as fallback.
/// </summary>
public sealed class WeaponArchetypeTests
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly IReadOnlyDictionary<string, ItemDefinition> _items = ItemLoader.LoadItems();

    [Fact]
    public void WeaponsWithoutOverridesResolveToTheCombatTuningDefaults()
    {
        CombatTuningConfig tuning = CombatTuningConfig.Default;
        WeaponTiming timing = WeaponArchetype.Resolve(_items["RustyBlade"], tuning);

        Assert.Equal(0f, _items["RustyBlade"].Windup);
        Assert.Equal(tuning.Action.AttackWindupDuration, timing.Windup, 4);
        Assert.Equal(tuning.Action.AttackActiveDuration, timing.Active, 4);
        Assert.Equal(tuning.Action.AttackRecoveryDuration, timing.Recovery, 4);
        Assert.Equal(tuning.Melee.DefaultWeaponRange, timing.Reach, 4);
        Assert.Equal(tuning.Melee.ConeDotThreshold, timing.ArcDot, 4);
        Assert.Equal(WeaponArchetype.Resolve(null, tuning).ArcDot, timing.ArcDot, 4);
    }

    [Fact]
    public void ShippedOverridesLoadPerWeaponAndFillTheMissingValuesFromTheTuning()
    {
        ItemDefinition dagger = _items["StalkerDagger"];
        ItemDefinition crossbow = _items["WitchHunterCrossbow"];
        ItemDefinition halberd = _items["WatchmanHalberd"];

        Assert.Equal(0.14f, dagger.Windup, 4);
        Assert.Equal(0.1f, dagger.Active, 4);
        Assert.Equal(0.24f, dagger.Recovery, 4);
        Assert.Equal(46f, dagger.Reach, 4);
        Assert.Equal(35f, dagger.Arc, 4);

        // The crossbow and the great weapon override timings; the great weapon also overrides reach and arc.
        Assert.Equal(0.26f, crossbow.Windup, 4);
        Assert.Equal(78f, halberd.Reach, 4);
        Assert.Equal(75f, halberd.Arc, 4);
        Assert.Equal(0f, crossbow.Arc);
    }

    [Fact]
    public void EachFamilyDiffersFromTheSwordBaselineInItsOwnWay()
    {
        WeaponTiming sword = WeaponArchetype.Resolve(_items["RustyBlade"], CombatTuningConfig.Default);
        WeaponTiming dagger = WeaponArchetype.Resolve(_items["StalkerDagger"], CombatTuningConfig.Default);
        WeaponTiming greatWeapon = WeaponArchetype.Resolve(_items["WatchmanHalberd"], CombatTuningConfig.Default);
        WeaponTiming bow = WeaponArchetype.Resolve(_items["HunterLongbow"], CombatTuningConfig.Default);
        WeaponTiming crossbow = WeaponArchetype.Resolve(_items["WitchHunterCrossbow"], CombatTuningConfig.Default);

        // Dagger: quickest cycle, shortest reach, narrowest arc.
        Assert.True(dagger.CycleSeconds < sword.CycleSeconds);
        Assert.True(dagger.Reach < sword.Reach);
        Assert.True(dagger.ArcDot > sword.ArcDot);

        // Great weapon: slowest cycle, longest reach, widest arc.
        Assert.True(greatWeapon.CycleSeconds > crossbow.CycleSeconds);
        Assert.True(greatWeapon.Reach > sword.Reach);
        Assert.True(greatWeapon.ArcDot < sword.ArcDot);

        // Ranged pair: the bow shoots sooner and lighter than the crossbow.
        Assert.True(bow.CycleSeconds < crossbow.CycleSeconds);
    }

    [Fact]
    public void RecoveryMultiplierScalesTheOverrideAndTheFallback()
    {
        ItemDefinition repeater = _items["BlessedRepeater"];
        ItemDefinition scoped = new() { Recovery = 0.4f, RecoveryMultiplier = 0.5f, Windup = 0.3f, Arc = 90f };
        WeaponTiming fallbackScaled = WeaponArchetype.Resolve(new ItemDefinition { RecoveryMultiplier = 0.5f });

        Assert.Equal(0.38f * 0.7f, WeaponArchetype.Resolve(repeater).Recovery, 4);
        Assert.Equal(0.2f, WeaponArchetype.Resolve(scoped).Recovery, 4);
        Assert.Equal(CombatTuningConfig.Default.Action.AttackRecoveryDuration * 0.5f, fallbackScaled.Recovery, 4);
        Assert.Equal(MathF.Cos(90f * (MathF.PI / 180f)), WeaponArchetype.Resolve(scoped).ArcDot, 4);
    }

    [Fact]
    public void LoaderSkipsNegativeTimingsAndOutOfRangeArcs()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-t262-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            File.WriteAllText(Path.Combine(directory, ItemLoader.ItemsFileName), """
            {
              "items": [
                { "id": "BadArc", "nameKey": "a", "descriptionKey": "a", "type": "Weapon", "weaponType": "Sword", "damage": 1, "arc": 200 },
                { "id": "BadTiming", "nameKey": "b", "descriptionKey": "b", "type": "Weapon", "weaponType": "Sword", "damage": 1, "windup": -0.1 },
                { "id": "Good", "nameKey": "c", "descriptionKey": "c", "type": "Weapon", "weaponType": "Dagger", "damage": 1, "windup": 0.1, "arc": 30 }
              ]
            }
            """);

            List<string> warnings = new();
            IReadOnlyDictionary<string, ItemDefinition> items = ItemLoader.LoadItems(directory, warnings.Add);

            Assert.DoesNotContain("BadArc", items.Keys);
            Assert.DoesNotContain("BadTiming", items.Keys);
            Assert.Equal(0.1f, items["Good"].Windup, 4);
            Assert.Equal(30f, items["Good"].Arc, 4);
            Assert.Equal(2, warnings.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void PlayerAttackUsesTheEquippedWeaponTimings()
    {
        FakeInputSource source = new();
        InputService input = new(source);
        ActionStateSystem system = new(_entities, input, items: _items);
        int player = CreatePlayer(new EquipmentComponent { MainHandItemId = "StalkerDagger" });

        source.Keyboard = new KeyboardState(Keys.J);
        input.Update();
        system.Update(FrameTime);

        ActionStateComponent state = _entities.GetPool<ActionStateComponent>().Get(player);
        Assert.Equal(ActionState.Attacking, state.CurrentState);
        Assert.Equal(0.14f, state.WindupDuration, 4);
        Assert.Equal(0.1f, state.ActiveDuration, 4);
        Assert.Equal(0.24f, state.RecoveryDuration, 4);
    }

    [Fact]
    public void PlayerAttackWithoutWeaponCatalogueKeepsTheTuningTimings()
    {
        FakeInputSource source = new();
        InputService input = new(source);
        ActionStateSystem system = new(_entities, input);
        int player = CreatePlayer(new EquipmentComponent { MainHandItemId = "StalkerDagger" });

        source.Keyboard = new KeyboardState(Keys.J);
        input.Update();
        system.Update(FrameTime);

        ActionStateComponent state = _entities.GetPool<ActionStateComponent>().Get(player);
        Assert.Equal(ActionStateSystem.AttackWindupDuration, state.WindupDuration, 4);
        Assert.Equal(ActionStateSystem.AttackRecoveryDuration, state.RecoveryDuration, 4);
    }

    [Fact]
    public void NarrowDaggerArcMissesATargetTheSwordSweepHits()
    {
        // 45 degrees off the facing at 42 px: inside both reaches, outside the dagger arc, inside the sword arc.
        Vector2 targetOffset = new(30f, 30f);

        Assert.Empty(HitWithWeapon("StalkerDagger", targetOffset));
        Assert.Single(HitWithWeapon("RustyBlade", targetOffset));
    }

    [Fact]
    public void WideGreatWeaponArcHitsBeyondTheSwordCone()
    {
        // 70 degrees off the facing at 70 px: inside the halberd reach and arc, outside the sword arc.
        Vector2 targetOffset = new(24f, 65.8f);

        Assert.Single(HitWithWeapon("WatchmanHalberd", targetOffset));
        Assert.Empty(HitWithWeapon("RustyBlade", targetOffset));
    }

    private List<DamageDealtEvent> HitWithWeapon(string weaponId, Vector2 targetOffset)
    {
        EntityManager entities = new();
        EventBus events = new();
        List<DamageDealtEvent> hits = new();
        events.Subscribe<DamageDealtEvent>(hits.Add);
        MeleeCombatSystem system = new(entities, events, items: _items);

        int attacker = entities.CreateEntity();
        entities.AddComponent(attacker, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        entities.AddComponent(attacker, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(attacker, new VelocityComponent(100f));
        entities.AddComponent(attacker, new FactionComponent(Faction.Player));
        entities.AddComponent(attacker, new PlayerTagComponent());
        entities.AddComponent(attacker, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock) { CurrentHealth = 100f, MaxHealth = 100f });
        entities.AddComponent(attacker, new EquipmentComponent { MainHandItemId = weaponId });
        ref ActionStateComponent action = ref entities.GetPool<ActionStateComponent>().Get(attacker);
        action.CurrentState = ActionState.Attacking;
        action.CurrentPhase = ActionPhase.Active;

        int target = entities.CreateEntity();
        entities.AddComponent(target, new TransformComponent(targetOffset, Vector2.UnitX));
        entities.AddComponent(target, new ActionStateComponent(ActionPhase.None));
        entities.AddComponent(target, new FactionComponent(Faction.HostileBeast));
        entities.AddComponent(target, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock) { CurrentHealth = 100f, MaxHealth = 100f });

        system.Update(FrameTime);
        return hits;
    }

    private int CreatePlayer(EquipmentComponent equipment)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new PlayerTagComponent());
        _entities.AddComponent(entity, new TransformComponent(Vector2.Zero, Vector2.UnitX));
        _entities.AddComponent(entity, new ActionStateComponent(ActionPhase.None));
        _entities.AddComponent(entity, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });
        _entities.AddComponent(entity, equipment);
        return entity;
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot { Keyboard = Keyboard, Mouse = Mouse, GamePad = GamePad };
        }
    }
}
