using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class ClassSkillMechanicsTests
{
    private const float FrameTime = 1f / 60f;

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _left = new(-1f, 0f);

    [Fact]
    public void ShieldBashDamagesStaggeredAttackerOnParry()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        DefenseSystem defense = new(entities, events, input);
        MeleeCombatSystem melee = new(entities, events);

        int attacker = CreateParryEntity(entities, Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateParryEntity(entities, new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);
        entities.AddComponent(defender, new SkillComponent());
        entities.GetPool<SkillComponent>().Get(defender).UnlockedSkills["ShieldBash"] = 1;

        source.Keyboard = new KeyboardState(new[] { InputService.BlockKey });
        input.Update();
        defense.Update(FrameTime);

        StartAttack(entities, attacker);

        melee.Update(FrameTime);
        defense.Update(FrameTime);

        Assert.Equal(100f - 15f, entities.GetPool<StatsComponent>().Get(attacker).CurrentHealth, 3);
    }

    [Fact]
    public void ShadowVeilClearsEnemyAwarenessWhenUnlit()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        DefenseSystem defense = new(entities, events, input);

        int attacker = CreateParryEntity(entities, Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateParryEntity(entities, new Vector2(60f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        entities.AddComponent(stalker, new SkillComponent());
        entities.GetPool<SkillComponent>().Get(stalker).UnlockedSkills["ShadowVeil"] = 1;
        entities.GetPool<StealthComponent>().Get(stalker).IsLanternLit = false;

        int enemy = entities.CreateEntity();
        entities.AddComponent(enemy, new TransformComponent(new Vector2(100f, 0f), _left));
        entities.AddComponent(enemy, new DetectionComponent());
        entities.GetPool<DetectionComponent>().Get(enemy).AwarenessMeter = 50f;
        entities.AddComponent(enemy, new FactionComponent(Faction.HostileBeast));
        entities.AddComponent(enemy, new AIComponent());

        StartAttack(entities, attacker);
        StartDodge(entities, stalker);

        source.Keyboard = new KeyboardState(new[] { InputService.DodgeKey });
        input.Update();
        defense.Update(FrameTime);

        Assert.Equal(0f, entities.GetPool<DetectionComponent>().Get(enemy).AwarenessMeter, 3);
    }

    [Fact]
    public void LanternFlareCreatesLightAndDamagesMonster()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input);

        int player = CreatePlayer(entities);
        entities.AddComponent(player, new SkillComponent());
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["LanternFlare"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;

        int monster = entities.CreateEntity();
        entities.AddComponent(monster, new TransformComponent(entities.GetPool<TransformComponent>().Get(player).Position + new Vector2(10f, 0f)));
        entities.AddComponent(monster, new FactionComponent(Faction.HostileMonster));
        entities.AddComponent(monster, new StatsComponent("Monster", DefensiveStyle.ParryBlock) { CurrentHealth = 100f, MaxHealth = 100f });

        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(1f);

        Assert.False(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);
        Assert.True(entities.GetPool<ThrownLanternComponent>().Count > 0);
        Assert.True(entities.GetPool<StatsComponent>().Get(monster).CurrentHealth < 100f);
    }

    [Fact]
    public void LanternFlareRecallRestoresPersonalLantern()
    {
        EntityManager entities = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input);

        int player = CreatePlayer(entities);
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["LanternFlare"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;

        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(0.1f);
        Assert.False(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);

        source.Keyboard = new KeyboardState();
        input.Update();
        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(0.1f);

        Assert.True(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);
        Assert.Equal(0, entities.GetPool<ThrownLanternComponent>().Count);
    }

    [Fact]
    public void LanternFlareDamagesMonsterOnlyOnceOnDeath()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input, events: events);
        int deathEvents = 0;
        events.Subscribe<EntityDiedEvent>(_ => deathEvents++);

        int player = CreatePlayer(entities);
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["LanternFlare"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;

        int monster = entities.CreateEntity();
        entities.AddComponent(monster, new TransformComponent(new Vector2(10f, 0f)));
        entities.AddComponent(monster, new FactionComponent(Faction.HostileMonster));
        entities.AddComponent(monster, new StatsComponent("Monster", DefensiveStyle.ParryBlock) { CurrentHealth = 1f, MaxHealth = 1f });

        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(1f);
        stealth.Update(1f);

        Assert.Equal(1, deathEvents);
    }

    [Fact]
    public void NightEyesSlowsDreadGainInDarkZone()
    {
        EntityManager entities = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input);

        int player = CreatePlayer(entities);
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["NightEyes"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = false;
        entities.AddComponent(player, new ZoneComponent("CursedWoods", ZoneKind.Dark, "ground", "wall", "ambient"));

        stealth.Update(1f);

        Assert.Equal(StealthSystem.DreadRisePerSecond * StealthSystem.NightEyesDreadGainMultiplier, entities.GetPool<StatsComponent>().Get(player).CurrentDread, 3);
    }

    private static int CreateParryEntity(EntityManager entities, Vector2 position, Faction faction, Vector2 facing, DefensiveStyle style)
    {
        int entity = entities.CreateEntity();
        entities.AddComponent(entity, new TransformComponent(position, facing));
        entities.AddComponent(entity, new ActionStateComponent(ActionState.Blocking, ActionPhase.None));
        entities.AddComponent(entity, new VelocityComponent(100f));
        entities.AddComponent(entity, new StatsComponent(style.ToString(), style) { CurrentHealth = 100f, MaxHealth = 100f, CurrentStamina = 100f, MaxStamina = 100f });
        entities.AddComponent(entity, new FactionComponent(faction));
        entities.AddComponent(entity, new DefenseComponent(style));
        entities.AddComponent(entity, new StealthComponent());
        if (faction == Faction.Player)
        {
            entities.AddComponent(entity, new PlayerTagComponent());
        }
        return entity;
    }

    private static void SettleBlock(EntityManager entities, InputService input, FakeInputSource source, DefenseSystem defense)
    {
        source.Keyboard = new KeyboardState(new[] { InputService.BlockKey });
        input.Update();
        defense.Update(FrameTime);
        defense.Update(DefenseSystem.ParryWindow + 0.01f);
    }

    private static void StartAttack(EntityManager entities, int entity)
    {
        ref ActionStateComponent state = ref entities.GetPool<ActionStateComponent>().Get(entity);
        state.CurrentState = ActionState.Attacking;
        state.CurrentPhase = ActionPhase.Active;
        state.HasHitThisSwing = false;
    }

    private static void StartDodge(EntityManager entities, int entity)
    {
        ref ActionStateComponent state = ref entities.GetPool<ActionStateComponent>().Get(entity);
        state.CurrentState = ActionState.Dodging;
        state.CurrentPhase = ActionPhase.Windup;
        state.PhaseTimer = ActionStateSystem.DodgeWindupDuration;
    }

    private static int CreatePlayer(EntityManager entities)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new VelocityComponent(100f));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("WitchHunter", DefensiveStyle.SnapShotDodge) { CurrentHealth = 100f, MaxHealth = 100f, CurrentStamina = 100f, MaxStamina = 100f, LanternFuel = 100f });
        entities.AddComponent(player, new DefenseComponent(DefensiveStyle.SnapShotDodge) { GuardCapable = true });
        entities.AddComponent(player, new StealthComponent(true));
        entities.AddComponent(player, new SkillComponent());
        return player;
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }
        public MouseState Mouse { get; set; }
        public GamePadState GamePad { get; set; }
        public InputSnapshot Poll() => new InputSnapshot { Keyboard = Keyboard, Mouse = Mouse, GamePad = GamePad };
    }
}
