using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Integration;

/// <summary>
/// V3 end-to-end gameplay audit: boots the real data, services and deterministic system pipeline headless
/// (no GraphicsDevice), injects player input through InputService and advances the real World frame-by-frame.
/// Covers classes and Gothic combat, Lantern/Dread/hallucinations, zone transitions and world props,
/// economy/forging/relics, branching quests and the boss victory, and the death/campfire loop.
/// </summary>
public sealed class EndToEndAuditTests
{
    private const float FrameTime = 1f / 60f;
    private const string StartZoneId = "VaelmoorCamp";
    private const string WoodsZoneId = "CursedWoods";
    private const string SwampZoneId = "AshSwamp";
    private static readonly Vector2 _arena = new(400f, 800f);
    private static readonly string[] _woodsEncounter = { "DireWolf", "DireWolf", "DeserterBandit", "BanditArcher", "CultistAcolyte" };
    private static readonly string[] _swampEncounter = { "MireGhoul", "SwampLurker", "CultistAcolyte", "DireWolf" };

    [Fact]
    public void HeadlessBootInstantiatesWorldAndServicesWithoutGraphicsDevice()
    {
        using AuditWorld world = new();

        Assert.True(world.Assets.IsHeadless);
        Assert.Null(world.Assets.GetTexture("player/vanguard"));
        Assert.Contains(world.Warnings, warning => warning.Contains("no texture", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(world.Inventory);
        Assert.NotNull(world.Quests);
        Assert.NotNull(world.Shop);
        Assert.NotNull(world.Bestiary);
        Assert.NotNull(world.ZoneTransitions);
        Assert.NotNull(world.Save);
        Assert.True(world.Entities.IsAlive(world.Player));
        Assert.True(world.World.Systems.Count > 0);
        Assert.Equal(StartZoneId, world.ZoneTransitions.ActiveZoneId);
    }

    [Fact]
    public void MixedRoleEncounterInDarkZonesAllocatesNothingAndNeverDeadlocks()
    {
        AssertMixedZoneEncounter(WoodsZoneId, _woodsEncounter);
        AssertMixedZoneEncounter(SwampZoneId, _swampEncounter);
    }

    private static void AssertMixedZoneEncounter(string zoneId, string[] enemyIds)
    {
        using AuditWorld world = new(PlayerClass.Vanguard, zoneId);
        // Headless run has no sound device; audio cues are not part of the gameplay system hot path.
        world.DisableAudio();

        // Clear the authored zone props so the mixed encounter runs on an open arena around the player.
        List<int> solids = new();
        ReadOnlySpan<int> colliders = world.Entities.GetPool<ColliderComponent>().Entities;

        for (int i = 0; i < colliders.Length; i++)
        {
            if (world.Entities.GetPool<ColliderComponent>().Get(colliders[i]).IsSolid)
            {
                solids.Add(colliders[i]);
            }
        }

        for (int i = 0; i < solids.Count; i++)
        {
            world.Entities.DestroyEntity(solids[i]);
        }

        Vector2 center = world.PlayerPosition;

        ref StatsComponent playerStats = ref world.Entities.GetPool<StatsComponent>().Get(world.Player);
        playerStats.MaxHealth = 1_000_000f;
        playerStats.CurrentHealth = 1_000_000f;
        playerStats.MaxStamina = 1_000_000f;
        playerStats.CurrentStamina = 1_000_000f;
        playerStats.LanternFuel = 1_000f;
        // A lit lantern keeps Dread at zero, so phantom stalkers do not spawn during the allocation measurement.
        world.Entities.GetPool<StealthComponent>().Get(world.Player).IsLanternLit = true;

        IReadOnlyDictionary<string, EnemyDefinition> definitions = DataLoader.LoadEnemies();
        List<int> enemies = new();

        for (int i = 0; i < enemyIds.Length; i++)
        {
            float angle = (MathF.PI * 2f * i) / enemyIds.Length;
            // Inside the unlit darkness vision radius of every role (aggro 180 * 0.6 visibility = 108).
            Vector2 position = center + (new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 95f);
            int enemy = DataLoader.SpawnEnemy(world.Entities, definitions[enemyIds[i]], position, 0);
            enemies.Add(enemy);
            ref StatsComponent stats = ref world.Entities.GetPool<StatsComponent>().Get(enemy);
            stats.MaxHealth = 100_000f;
            stats.CurrentHealth = 100_000f;
            ref DetectionComponent detection = ref world.Entities.GetPool<DetectionComponent>().Get(enemy);
            detection.AwarenessMeter = DetectionComponent.MaxAwareness;
            // Keep every role on one faction so the encounter focuses the player instead of brawling itself.
            ref FactionComponent faction = ref world.Entities.GetPool<FactionComponent>().Get(enemy);
            faction.Faction = Faction.HostileBeast;
            faction.IsUnaware = false;
            world.Entities.GetPool<AIComponent>().Get(enemy).DecisionTimer = 0f;
            world.Entities.GetPool<TransformComponent>().Get(enemy).FacingDirection = Vector2.Normalize(center - position);
        }

        bool[] attacked = new bool[enemies.Count];
        int[] retreatFrames = new int[enemies.Count];

        for (int frame = 0; frame < 1800; frame++)
        {
            world.World.Update(FrameTime);
            TrackRoleStates(world, enemies, attacked, retreatFrames);
        }

        for (int i = 0; i < enemies.Count; i++)
        {
            Assert.True(world.Entities.IsAlive(enemies[i]), $"Enemy {i} died during the encounter warm-up.");
            Assert.True(attacked[i], $"Enemy '{enemyIds[i]}' in {zoneId} never attacked; it likely deadlocked in chase/retreat.");
            Assert.True(retreatFrames[i] < 400, $"Enemy '{enemyIds[i]}' in {zoneId} stayed in retreat for {retreatFrames[i]} frames.");
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int frame = 0; frame < 120; frame++)
        {
            world.World.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    private static void TrackRoleStates(AuditWorld world, List<int> enemies, bool[] attacked, int[] retreatFrames)
    {
        for (int i = 0; i < enemies.Count; i++)
        {
            if (!world.Entities.TryGetComponent(enemies[i], out AIComponent ai))
            {
                continue;
            }

            ActionStateComponent action = world.Entities.GetPool<ActionStateComponent>().Get(enemies[i]);

            if (action.CurrentState == ActionState.Attacking
                && action.CurrentPhase is ActionPhase.Windup or ActionPhase.Active)
            {
                attacked[i] = true;
            }

            if (ai.State == AIState.Retreat)
            {
                retreatFrames[i]++;
            }
            else
            {
                retreatFrames[i] = 0;
            }
        }
    }

    [Fact]
    public void ClassLoadoutAndCombatFlowRespectsPhasesGuardsAndParry()
    {
        // Every class spawns its data-driven stats, starting gear and can damage a DeserterBandit.
        AssertClassDealsDamage(PlayerClass.Vanguard, expectedDamage: 28f);
        AssertClassDealsDamage(PlayerClass.Stalker, expectedDamage: 27.75f);
        AssertClassDealsDamage(PlayerClass.WitchHunter, expectedDamage: null);

        using AuditWorld world = new(PlayerClass.Vanguard);
        world.SetPlayerTransform(_arena, Vector2.UnitX);

        // Windup -> Active -> Recovery with one hit per swing.
        int bandit = world.SpawnFrozenEnemy("DeserterBandit", _arena + new Vector2(40f, 0f), -Vector2.UnitX, guardCapable: false);
        float startHealth = world.HealthOf(bandit);

        world.PressKey(Keys.J);
        Assert.Equal(ActionState.Attacking, world.ActionOf(world.Player).CurrentState);
        Assert.Equal(ActionPhase.Windup, world.ActionOf(world.Player).CurrentPhase);
        Assert.Equal(startHealth, world.HealthOf(bandit), 3);

        world.AdvanceUntil(() => world.ActionOf(world.Player).CurrentPhase == ActionPhase.Active, 2f);
        Assert.Equal(startHealth - 28f, world.HealthOf(bandit), 3);

        // Additional active frames do not hit again.
        world.Frame();
        world.Frame();
        Assert.Equal(startHealth - 28f, world.HealthOf(bandit), 3);

        world.AdvanceUntil(() => world.ActionOf(world.Player).CurrentPhase == ActionPhase.Recovery, 1f);
        Assert.Equal(ActionState.Attacking, world.ActionOf(world.Player).CurrentState);
        Assert.Equal(startHealth - 28f, world.HealthOf(bandit), 3);
        world.WaitForPlayerIdle();
        world.DestroyEntity(bandit);

        // Directional guard clank and guard break after two frontal hits.
        world.SetPlayerTransform(_arena, Vector2.UnitX);
        int guarded = world.SpawnFrozenEnemy("DeserterBandit", _arena + new Vector2(40f, 0f), -Vector2.UnitX, guardCapable: true);
        world.Frame();
        Assert.True(world.DefenseOf(guarded).IsGuarding);
        int clanksBefore = world.Clanks.Count;

        world.AttackUntilActive();
        world.WaitForPlayerIdle();
        Assert.Equal(clanksBefore + 1, world.Clanks.Count);
        Assert.Equal(85f - (28f * MeleeCombatSystem.GuardDamageMultiplier), world.HealthOf(guarded), 3);
        Assert.True(world.DefenseOf(guarded).GuardBreakMeter > 0f);

        world.SetPlayerTransform(_arena, Vector2.UnitX);
        world.Entities.GetPool<TransformComponent>().Get(guarded).Position = _arena + new Vector2(40f, 0f);
        world.Entities.GetPool<TransformComponent>().Get(guarded).FacingDirection = -Vector2.UnitX;
        ref VelocityComponent guardedVelocity = ref world.Entities.GetPool<VelocityComponent>().Get(guarded);
        guardedVelocity.Velocity = Vector2.Zero;
        world.Frame();
        world.AttackUntilActive();
        world.WaitForPlayerIdle();
        Assert.Equal(clanksBefore + 2, world.Clanks.Count);
        Assert.Equal(85f - (2f * 28f * MeleeCombatSystem.GuardDamageMultiplier), world.HealthOf(guarded), 3);
        Assert.Equal(ActionState.Staggered, world.ActionOf(guarded).CurrentState);
        Assert.Equal(0f, world.DefenseOf(guarded).GuardBreakMeter, 3);
        world.DestroyEntity(guarded);

        // Timed parry staggers the attacker and leaves the player untouched.
        world.SetPlayerTransform(_arena, Vector2.UnitX);
        int attacker = world.SpawnFrozenEnemy("DeserterBandit", _arena + new Vector2(40f, 0f), -Vector2.UnitX, guardCapable: false);
        world.HoldKeys(Keys.K);
        world.Frame();
        Assert.True(world.DefenseOf(world.Player).IsBlocking);

        ref ActionStateComponent enemyAction = ref world.Entities.GetPool<ActionStateComponent>().Get(attacker);
        enemyAction.CurrentState = ActionState.Attacking;
        enemyAction.CurrentPhase = ActionPhase.Windup;
        enemyAction.WindupDuration = 0.02f;
        enemyAction.PhaseTimer = 0.02f;
        enemyAction.ActiveDuration = 0.12f;
        enemyAction.HasHitThisSwing = false;

        float healthBefore = world.HealthOf(world.Player);
        world.Frame();
        world.Frame();

        Assert.Equal(healthBefore, world.HealthOf(world.Player), 3);
        Assert.Equal(ActionState.Staggered, world.ActionOf(attacker).CurrentState);
        Assert.InRange(world.ActionOf(attacker).PhaseTimer, DefenseSystem.ParryStaggerDuration - 0.01f, DefenseSystem.ParryStaggerDuration + 0.01f);
        Assert.Equal(1, world.Telemetry.ParriesLanded);
        world.ReleaseKeys();
        world.Frame();
    }

    [Fact]
    public void LanternDreadAndHallucinationsFollowTheDarknessRules()
    {
        using AuditWorld world = new(PlayerClass.Stalker, SwampZoneId);
        world.SetPlayerTransform(new Vector2(800f, 600f), Vector2.UnitX);

        Assert.False(world.StealthOf(world.Player).IsLanternLit);
        Assert.Equal("Lantern", world.EquipmentOf(world.Player).OffHandItemId);

        // Unlit lantern in a dark zone raises Dread to 50 (Rattled) and 80 (Terrified).
        world.AdvanceUntil(() => world.StatsOf(world.Player).CurrentDread >= 50f, 20f);
        Assert.Equal(DreadThreshold.Rattled, StealthSystem.GetDreadThreshold(world.StatsOf(world.Player).CurrentDread));
        Assert.Equal(StealthSystem.RattledStaminaRegenMultiplier, world.StatsOf(world.Player).StaminaRegenMultiplier, 3);

        world.AdvanceUntil(() => world.StatsOf(world.Player).CurrentDread >= 80f, 15f);
        Assert.Equal(DreadThreshold.Terrified, StealthSystem.GetDreadThreshold(world.StatsOf(world.Player).CurrentDread));
        Assert.Equal(StealthSystem.TerrifiedStaminaRegenMultiplier, world.StatsOf(world.Player).StaminaRegenMultiplier, 3);
        Assert.Equal(StealthSystem.TerrifiedIncomingDamageMultiplier, StealthSystem.GetIncomingDamageMultiplier(world.StatsOf(world.Player).CurrentDread), 3);

        // Terrified Dread scales real incoming melee damage by +15%.
        int bandit = world.SpawnFrozenEnemy("DeserterBandit", world.PlayerPosition + new Vector2(40f, 0f), -Vector2.UnitX, guardCapable: false);
        ref ActionStateComponent banditAction = ref world.Entities.GetPool<ActionStateComponent>().Get(bandit);
        banditAction.CurrentState = ActionState.Attacking;
        banditAction.CurrentPhase = ActionPhase.Active;
        banditAction.ActiveDuration = 0.12f;
        banditAction.PhaseTimer = 0.1f;
        banditAction.HasHitThisSwing = false;
        float healthBefore = world.HealthOf(world.Player);
        world.Frame();
        float rawDamage = 10f + (11f * 0.5f) + (9f * 0.25f);
        float expectedDamage = (rawDamage - 2f) * StealthSystem.TerrifiedIncomingDamageMultiplier;
        Assert.Equal(healthBefore - expectedDamage, world.HealthOf(world.Player), 3);
        world.DestroyEntity(bandit);

        // Terrified Dread in a dark zone spawns a PhantomComponent stalker.
        world.AdvanceUntil(() => world.Entities.GetPool<PhantomComponent>().Entities.Length > 0, 30f);
        ReadOnlySpan<int> phantoms = world.Entities.GetPool<PhantomComponent>().Entities;
        Assert.True(phantoms.Length > 0);
        int phantom = phantoms[0];
        float fuelBeforeLighting = world.StatsOf(world.Player).LanternFuel;

        // Lighting the lantern drains fuel and dissolves a stalker inside the light radius.
        world.PressKey(Keys.F);
        Assert.True(world.StealthOf(world.Player).IsLanternLit);
        world.Entities.GetPool<TransformComponent>().Get(phantom).Position = world.PlayerPosition + new Vector2(100f, 0f);
        world.Frame();
        Assert.True(world.Entities.GetPool<PhantomComponent>().Get(phantom).IsDissolving);

        world.Advance(1.3f);
        Assert.False(world.Entities.IsAlive(phantom));
        Assert.True(world.Entities.GetPool<PhantomComponent>().Entities.Length == 0);
        Assert.True(world.StatsOf(world.Player).LanternFuel < fuelBeforeLighting - 0.5f);
        Assert.True(world.StatsOf(world.Player).CurrentDread >= 80f, "The lantern must still be lit while Dread stays in Terrified.");

        // Lit lantern exposes a HostileMonster and adds +25% melee damage for a Stalker.
        world.SetPlayerTransform(world.PlayerPosition, Vector2.UnitX);
        int monster = world.SpawnFrozenEnemy("MireGhoul", world.PlayerPosition + new Vector2(40f, 0f), -Vector2.UnitX, guardCapable: false);
        world.Frame();
        Assert.True(world.StatsOf(monster).IsLanternExposed);
        Assert.Equal(120f, world.HealthOf(monster), 3);
        world.AttackUntilActive();
        float stalkerRaw = 10f + 9f + (9f * 0.5f) + (17f * 0.25f);
        Assert.Equal(120f - (stalkerRaw * StealthSystem.LanternDamageMultiplier), world.HealthOf(monster), 3);
    }

    [Fact]
    public void ZoneTransitionsPortalsAndWorldPropsWorkTogether()
    {
        using AuditWorld world = new(PlayerClass.Stalker, StartZoneId);
        int player = world.Player;

        // Walk through the VaelmoorCamp -> CursedWoods portal with real movement input.
        int campPortal = world.FindPortal(WoodsZoneId);
        Assert.NotEqual(EntityManager.InvalidEntity, campPortal);
        Vector2 portalPosition = world.PositionOf(campPortal);
        world.SetPlayerTransform(portalPosition - new Vector2(80f, 0f), Vector2.UnitX);
        world.HoldKeys(Keys.D);
        world.AdvanceUntil(() => world.ZoneTransitions.ActiveZoneId == WoodsZoneId, 3f);
        world.ReleaseKeys();
        world.Frame();

        Assert.Equal(WoodsZoneId, world.ZoneTransitions.ActiveZoneId);
        Assert.True(world.Entities.IsAlive(player));
        ReadOnlySpan<int> taggedPlayers = world.Entities.GetPool<PlayerTagComponent>().Entities;
        Assert.Equal(1, taggedPlayers.Length);
        Assert.Equal(player, taggedPlayers[0]);
        Assert.Equal(WoodsZoneId, world.ZoneOf(player).ZoneId);
        Assert.Equal("Stalker", world.StatsOf(player).ClassId);
        Assert.True(world.CountItem(player, "Lantern") >= 1);

        // Cooldown, then finish the MossWitch chain so the CursedWoods -> AshSwamp portal unlocks (T11.6).
        world.Advance(0.6f);
        Assert.True(world.Quests.AcceptQuest("GatherGraveMoss"));
        world.Events.Publish(new ItemCollectedEvent(player, "GraveMoss", 2));
        Assert.True(world.Quests.TryTurnIn("GatherGraveMoss", out _));
        int woodsPortal = world.FindPortal(SwampZoneId);
        Assert.NotEqual(EntityManager.InvalidEntity, woodsPortal);
        portalPosition = world.PositionOf(woodsPortal);
        world.SetPlayerTransform(portalPosition - new Vector2(80f, 0f), Vector2.UnitX);
        world.HoldKeys(Keys.D);
        world.AdvanceUntil(() => world.ZoneTransitions.ActiveZoneId == SwampZoneId, 3f);
        world.ReleaseKeys();
        world.Frame();

        Assert.Equal(SwampZoneId, world.ZoneTransitions.ActiveZoneId);
        Assert.True(world.Entities.IsAlive(player));
        ReadOnlySpan<int> taggedAfterSwamp = world.Entities.GetPool<PlayerTagComponent>().Entities;
        Assert.Equal(1, taggedAfterSwamp.Length);
        Assert.Equal(player, taggedAfterSwamp[0]);
        Assert.Equal(SwampZoneId, world.ZoneOf(player).ZoneId);
        Assert.Equal("Stalker", world.StatsOf(player).ClassId);
        Assert.True(world.CountItem(player, "Lantern") >= 1);

        // OneWayGate opens only from the valid side.
        int gate = world.FindProp(WorldPropKind.OneWayGate, "AshSwampGate");
        Assert.NotEqual(EntityManager.InvalidEntity, gate);
        Vector2 gatePosition = world.PositionOf(gate);

        world.SetPlayerTransform(gatePosition - new Vector2(45f, 0f), Vector2.UnitX);
        world.PressKey(Keys.E);
        Assert.False(world.PropOf(gate).IsOpen);
        Assert.True(world.ColliderOf(gate).IsSolid);
        Assert.Contains(world.PropMessages, message => message.Kind == WorldPropMessageKind.GateLocked);

        world.SetPlayerTransform(gatePosition + new Vector2(45f, 0f), -Vector2.UnitX);
        world.PressKey(Keys.E);
        Assert.True(world.PropOf(gate).IsOpen);
        Assert.False(world.ColliderOf(gate).IsSolid);
        Assert.True(world.WorldProps.IsShortcutUnlocked("AshSwampGate"));

        // BearTrap damages and staggers the player.
        world.SetPlayerTransform(new Vector2(800f, 600f), Vector2.UnitX);
        int trap = world.CreateProp(WorldPropKind.BearTrap, new Vector2(800f, 600f), "test_trap", Vector2.Zero, 24f, requiresLight: true, solid: false);
        float healthBeforeTrap = world.HealthOf(player);
        world.Frame();
        Assert.True(world.PropOf(trap).IsTriggered);
        Assert.Equal(healthBeforeTrap - WorldPropSystem.BearTrapDamage, world.HealthOf(player), 3);
        Assert.Equal(ActionState.Staggered, world.ActionOf(player).CurrentState);
        Assert.True(world.Entities.GetPool<PoisonComponent>().TryGet(player, out _));

        // OilBarrel detonates when struck by a lit-lantern player swing.
        ref ActionStateComponent action = ref world.Entities.GetPool<ActionStateComponent>().Get(player);
        action.CurrentState = ActionState.Idle;
        action.CurrentPhase = ActionPhase.None;
        action.PhaseTimer = 0f;
        world.Entities.RemoveComponent<PoisonComponent>(player);
        world.SetPlayerTransform(new Vector2(800f, 600f), Vector2.UnitX);
        world.PressKey(Keys.F);
        Assert.True(world.StealthOf(player).IsLanternLit);

        int barrel = world.CreateProp(WorldPropKind.OilBarrel, new Vector2(840f, 600f), "test_barrel", Vector2.Zero, WorldPropSystem.OilExplosionRadius, requiresLight: false, solid: true);
        world.AttackUntilActive();

        Assert.False(world.Entities.IsAlive(barrel));
        Assert.True(world.Entities.GetPool<BurningOilComponent>().Entities.Length >= 1);
    }

    [Fact]
    public void EconomyForgingAndCursedRelicsChangeCombatOutcomes()
    {
        using AuditWorld world = new(PlayerClass.Vanguard);
        world.SetPlayerTransform(_arena, Vector2.UnitX);

        // Baseline melee damage against a frozen bandit.
        int firstBandit = world.SpawnFrozenEnemy("DeserterBandit", _arena + new Vector2(40f, 0f), -Vector2.UnitX, guardCapable: false);
        float firstHealth = world.HealthOf(firstBandit);
        world.AttackUntilActive();
        float damageBeforeUpgrade = firstHealth - world.HealthOf(firstBandit);
        world.WaitForPlayerIdle();
        world.DestroyEntity(firstBandit);

        // Killing a DireWolf drops gold which the nearby player picks up.
        int goldBeforeKill = world.GoldOf(world.Player);
        world.KillEnemy("DireWolf", world.PlayerPosition + new Vector2(10f, 0f));
        world.Frame();
        Assert.True(world.GoldOf(world.Player) > goldBeforeKill);

        // Quartermaster buys and sells items.
        int goldBeforeSell = world.GoldOf(world.Player);
        int draughtsBefore = world.CountItem(world.Player, "HealingDraught");
        Assert.True(world.Shop.TrySellItem(world.Player, "HealingDraught", 1));
        Assert.Equal(goldBeforeSell + 15, world.GoldOf(world.Player));
        Assert.Equal(draughtsBefore - 1, world.CountItem(world.Player, "HealingDraught"));

        goldBeforeSell = world.GoldOf(world.Player);
        Assert.True(world.Shop.TryBuyItem(world.Player, "quartermaster_shop", "HealingDraught"));
        Assert.Equal(goldBeforeSell - 35, world.GoldOf(world.Player));
        Assert.Equal(draughtsBefore, world.CountItem(world.Player, "HealingDraught"));

        // Forging raises UpgradeLevel, consumes materials and adds actual damage.
        world.AddItemToInventory("CorruptedIron", 2);
        Assert.True(world.Shop.TryUpgradeEquippedWeapon(world.Player));
        Assert.Equal(1, world.EquipmentOf(world.Player).MainHandUpgradeLevel);
        Assert.Equal(4f, world.EquipmentOf(world.Player).MainHandDamageBonus, 3);
        Assert.Equal(0, world.CountItem(world.Player, "CorruptedIron"));
        Assert.Contains(world.InventoryOf(world.Player).Items, slot => slot.ItemId == "RustyBlade" && slot.UpgradeLevel == 1);

        int secondBandit = world.SpawnFrozenEnemy("DeserterBandit", world.PlayerPosition + new Vector2(40f, 0f), -Vector2.UnitX, guardCapable: false);
        world.SetPlayerTransform(world.PlayerPosition, Vector2.UnitX);
        float secondHealth = world.HealthOf(secondBandit);
        world.AttackUntilActive();
        float damageAfterUpgrade = secondHealth - world.HealthOf(secondBandit);
        Assert.Equal(4f, damageAfterUpgrade - damageBeforeUpgrade, 3);
        world.WaitForPlayerIdle();
        world.DestroyEntity(secondBandit);

        // Equipping a cursed relic at the campfire disables blocking but preserves Backstep.
        using AuditWorld campWorld = new(PlayerClass.Vanguard, StartZoneId);
        int campfire = campWorld.FindCampfire();
        Assert.NotEqual(EntityManager.InvalidEntity, campfire);
        Vector2 campfirePosition = campWorld.PositionOf(campfire);
        campWorld.SetPlayerTransform(campfirePosition + new Vector2(30f, 0f), Vector2.UnitX);

        Assert.True(campWorld.Inventory.TryEquipRelic(campWorld.Player, "ShatteredNavigatorsCompass"));
        Assert.Equal("ShatteredNavigatorsCompass", campWorld.InventoryOf(campWorld.Player).EquippedRelicId);

        campWorld.HoldKeys(Keys.K);
        campWorld.Frame();
        campWorld.Frame();
        Assert.False(campWorld.DefenseOf(campWorld.Player).IsBlocking);
        Assert.False(campWorld.DefenseOf(campWorld.Player).IsGuarding);
        campWorld.ReleaseKeys();
        campWorld.Frame();

        Vector2 beforeHop = campWorld.PlayerPosition;
        Vector2 facing = campWorld.Entities.GetPool<TransformComponent>().Get(campWorld.Player).FacingDirection;
        campWorld.PressKey(Keys.Space);
        Assert.Equal(ActionState.Backstep, campWorld.ActionOf(campWorld.Player).CurrentState);
        for (int i = 0; i < 10 && campWorld.PlayerPosition == beforeHop; i++)
        {
            campWorld.Frame();
        }

        Vector2 hop = campWorld.PlayerPosition - beforeHop;
        Assert.Equal(ActionStateSystem.BackstepDistance, hop.Length(), 2);
        Assert.True(Vector2.Dot(hop, facing) < 0f, "Backstep must hop away from the facing direction.");
    }

    [Fact]
    public void BranchingQuestsSetExclusiveFlagsAndBossVictoryDropsTheSwampHeart()
    {
        // BreakTheBandits can be accepted at the Quartermaster and completed with either branch flag.
        AssertBanditsBranch("A", "quartermaster_loyal", "warden_trusted");
        AssertBanditsBranch("B", "warden_trusted", "quartermaster_loyal");

        // Boss world: phase 1 -> phase 2 Abyssal Carapace -> lantern weak point -> SwampHeart -> branch victory + NG+ unlock.
        using AuditWorld world = new(PlayerClass.Stalker, StartZoneId, bossSpawn: true);
        Assert.True(world.Quests.AcceptQuest("GatherGraveMoss"));
        world.Events.Publish(new ItemCollectedEvent(world.Player, "GraveMoss", 2));
        Assert.True(world.Quests.TryTurnIn("GatherGraveMoss", out _));
        Assert.True(world.Quests.AcceptQuest("HeartOfTheMire"));
        Assert.True(world.ZoneTransitions.LoadZone(SwampZoneId, "from_woods", world.Player));
        int boss = world.FindBoss();
        Assert.NotEqual(EntityManager.InvalidEntity, boss);
        world.FreezeEntity(boss);
        world.SetFactionAware(boss);

        ref BossComponent bossData = ref world.Entities.GetPool<BossComponent>().Get(boss);
        Assert.Equal(1, bossData.CurrentPhase);
        Assert.Equal(450f, world.StatsOf(boss).MaxHealth, 3);

        world.StatsOfBossSetHealth(boss, 200f);
        world.Frame();
        bossData = ref world.Entities.GetPool<BossComponent>().Get(boss);
        Assert.Equal(2, bossData.CurrentPhase);
        Assert.False(bossData.IsWeakPointExposed);
        Assert.Equal(BossSystem.AbyssalCarapaceDamageMultiplier, BossSystem.GetDamageMultiplier(in bossData), 3);

        // A lit lantern inside the light radius exposes the weak point after one second of exposure.
        Vector2 bossPosition = world.PositionOf(boss);
        world.SetPlayerTransform(bossPosition - new Vector2(200f, 0f), Vector2.UnitX);
        world.PressKey(Keys.F);
        Assert.True(world.StealthOf(world.Player).IsLanternLit);
        world.AdvanceUntil(() =>
        {
            BossComponent current = world.Entities.GetPool<BossComponent>().Get(boss);
            return current.IsWeakPointExposed;
        }, 2f, out _);
        bossData = ref world.Entities.GetPool<BossComponent>().Get(boss);
        Assert.True(bossData.IsWeakPointExposed);
        Assert.Equal(BossSystem.LanternWeaknessMultiplier, BossSystem.GetDamageMultiplier(in bossData), 3);

        // Defeat the boss with a real swing; it drops SwampHeart but victory waits for the branch turn-in.
        world.Entities.RemoveComponent<VelocityComponent>(boss);
        world.StatsOfBossSetHealth(boss, 1f);
        bossPosition = world.PositionOf(boss);
        world.SetPlayerTransform(bossPosition - new Vector2(30f, 0f), Vector2.UnitX);
        world.PressKey(Keys.F);
        Assert.False(world.StealthOf(world.Player).IsLanternLit);

        world.AttackUntilActive();
        Assert.Empty(world.Victories);
        Assert.False(world.Save.HasCompletedCampaign);

        int drop = world.FindDrop("SwampHeart");
        Assert.NotEqual(EntityManager.InvalidEntity, drop);
        world.SetPlayerTransform(world.PositionOf(drop), Vector2.UnitX);
        world.Frame();
        Assert.True(world.CountItem(world.Player, "SwampHeart") >= 1);
        Assert.Equal(QuestState.ReadyToTurnIn, world.Quests.GetState("HeartOfTheMire"));

        Assert.True(world.Quests.TryResolveBranch(world.Player, "HeartOfTheMire", "A"));
        world.Events.Publish(new QuestCompletedEvent(world.Player, "HeartOfTheMire", branchConfirmed: true));
        world.Events.Publish(new QuestCompletedEvent(world.Player, "HeartOfTheMire", branchConfirmed: true));
        Assert.Single(world.Victories);
        Assert.True(world.Save.HasCompletedCampaign);
        Assert.Equal(0, world.Victories[0].NewGamePlusCycle);

        SaveData next = Assert.IsType<SaveData>(world.Save.CreateNewGamePlusSave(world.Player));
        Assert.Equal(1, next.NewGamePlusCycle);
        Assert.True(next.HasCompletedCampaign);
    }

    [Fact]
    public void DeathDeductsXpResetsDreadAndRespawnsAtTheLastCampfire()
    {
        using AuditWorld world = new(PlayerClass.Vanguard, StartZoneId);
        int campfire = world.FindCampfire();
        Assert.NotEqual(EntityManager.InvalidEntity, campfire);
        Vector2 campfirePosition = world.PositionOf(campfire);

        world.SetPlayerTransform(campfirePosition, Vector2.UnitX);
        world.PressKey(Keys.E);
        Assert.Equal(campfire, world.Death.RespawnCampfire);
        Assert.Equal(campfirePosition, world.Death.RespawnPoint);

        world.SetPlayerTransform(new Vector2(900f, 600f), Vector2.UnitX);
        ref StatsComponent stats = ref world.Entities.GetPool<StatsComponent>().Get(world.Player);
        stats.CurrentXP = 137;
        stats.CurrentDread = 70f;
        stats.CurrentHealth = 0f;

        world.Events.Publish(new EntityDiedEvent(world.Player, EntityManager.InvalidEntity));
        Assert.True(world.Death.IsPlayerDead);
        Assert.Equal(34, world.Death.LastLostXp);
        Assert.Equal(103, stats.CurrentXP);
        Assert.Equal(0f, stats.CurrentDread, 3);

        world.Frame();
        Assert.True(world.Entities.IsAlive(world.Player));

        world.PressKey(Keys.R);
        Assert.False(world.Death.IsPlayerDead);
        Assert.True(world.Entities.IsAlive(world.Player));
        Assert.Equal(campfire, world.Death.RespawnCampfire);
        Assert.Equal(campfirePosition, world.PlayerPosition);
        Assert.Equal(stats.MaxHealth, stats.CurrentHealth, 3);
        Assert.Equal(stats.MaxStamina, stats.CurrentStamina, 3);
        Assert.Equal(0f, stats.CurrentDread, 3);
    }

    private static void AssertClassDealsDamage(PlayerClass playerClass, float? expectedDamage)
    {
        using AuditWorld world = new(playerClass);
        world.SetPlayerTransform(_arena, Vector2.UnitX);

        StatsComponent stats = world.StatsOf(world.Player);
        ClassDefinition definition = world.Classes[playerClass.ToString()];
        Assert.Equal(definition.Strength, stats.Strength);
        Assert.Equal(definition.Dexterity, stats.Dexterity);
        Assert.Equal(definition.MaxHealth, stats.MaxHealth, 3);
        Assert.Equal(definition.MaxStamina, stats.MaxStamina, 3);
        Assert.Equal(definition.StartingGold, world.GoldOf(world.Player));

        EquipmentComponent equipment = world.EquipmentOf(world.Player);
        switch (playerClass)
        {
            case PlayerClass.Vanguard:
                Assert.Equal("RustyBlade", equipment.MainHandItemId);
                Assert.Equal("IronShield", equipment.OffHandItemId);
                Assert.Equal("RaggedCloak", equipment.ArmorItemId);
                break;

            case PlayerClass.Stalker:
                Assert.Equal("StalkerDagger", equipment.MainHandItemId);
                Assert.Equal("Lantern", equipment.OffHandItemId);
                Assert.Equal("RaggedCloak", equipment.ArmorItemId);
                break;

            case PlayerClass.WitchHunter:
                Assert.Equal("WitchHunterCrossbow", equipment.MainHandItemId);
                Assert.Equal(string.Empty, equipment.OffHandItemId);
                Assert.Equal("RaggedCloak", equipment.ArmorItemId);
                Assert.True(world.Entities.GetPool<RangedWeaponComponent>().TryGet(world.Player, out RangedWeaponComponent ranged));
                Assert.Equal("Crossbow", ranged.WeaponType);
                break;
        }

        Assert.True(world.CountItem(world.Player, "Lantern") >= 1);

        Vector2 offset = playerClass == PlayerClass.WitchHunter ? new Vector2(100f, 0f) : new Vector2(40f, 0f);
        int bandit = world.SpawnFrozenEnemy("DeserterBandit", _arena + offset, -Vector2.UnitX, guardCapable: false);
        float startHealth = world.HealthOf(bandit);

        world.AttackUntilActive();
        if (playerClass == PlayerClass.WitchHunter)
        {
            world.AdvanceUntil(() => world.HealthOf(bandit) < startHealth, 2f);
        }

        float damage = startHealth - world.HealthOf(bandit);
        Assert.True(damage > 0f, $"{playerClass} must deal damage to a DeserterBandit.");
        if (expectedDamage is float expected)
        {
            Assert.Equal(expected, damage, 3);
        }
    }

    private static void AssertBanditsBranch(string branchId, string chosenFlag, string rejectedFlag)
    {
        using AuditWorld world = new(PlayerClass.Vanguard, StartZoneId);
        int quartermaster = world.FindNpc("Quartermaster");
        Assert.NotEqual(EntityManager.InvalidEntity, quartermaster);
        Vector2 npcPosition = world.PositionOf(quartermaster);
        world.SetPlayerTransform(npcPosition + new Vector2(40f, 0f), -Vector2.UnitX);
        // First interact opens the intro dialogue; the second confirms [Accept Quest] (T10.8).
        world.PressKey(Keys.E);
        world.PressKey(Keys.E);
        Assert.Equal(QuestState.InProgress, world.Quests.GetState("BreakTheBandits"));

        for (int i = 0; i < 3; i++)
        {
            world.KillEnemy("DeserterBandit", new Vector2(120f, 120f));
        }

        world.Frame();
        Assert.Equal(QuestState.ReadyToTurnIn, world.Quests.GetState("BreakTheBandits"));
        int skillPointsBefore = world.Entities.GetPool<SkillComponent>().Get(world.Player).UnspentSkillPoints;

        Assert.True(world.Quests.TryResolveBranch(world.Player, "BreakTheBandits", branchId));
        Assert.Equal(QuestState.Completed, world.Quests.GetState("BreakTheBandits"));
        Assert.True(world.Quests.HasWorldFlag(chosenFlag));
        Assert.False(world.Quests.HasWorldFlag(rejectedFlag));
        Assert.False(world.Quests.TryResolveBranch(world.Player, "BreakTheBandits", branchId == "A" ? "B" : "A"));
        Assert.False(world.Quests.HasWorldFlag(rejectedFlag));

        if (branchId == "B")
        {
            Assert.Equal(0.8f, world.Quests.CampUpgradeCostMultiplier, 3);
            Assert.Equal(skillPointsBefore + 2, world.Entities.GetPool<SkillComponent>().Get(world.Player).UnspentSkillPoints);
        }
    }

    private sealed class AuditWorld : IDisposable
    {
        private const float PlayerSpeed = 180f;
        private const int PlayerColliderWidth = 28;
        private const int PlayerColliderHeight = 22;
        private const string DefaultEntryTag = "default";
        private static readonly string[] _classPickerKeys = { "player/vanguard", "player/stalker", "player/witchhunter" };

        private readonly string _saveDirectory;
        private readonly EntityManager _entities = new();
        private readonly EventBus _events = new();
        private readonly World _world;
        private readonly ScriptedInputSource _source = new();
        private readonly InputService _input;
        private readonly Camera2D _camera = new(1920, 1080);
        private readonly List<string> _warnings = new();
        private readonly List<CampaignVictoryEvent> _victories = new();
        private readonly List<GuardClankEvent> _clanks = new();
        private readonly List<WorldPropMessageEvent> _propMessages = new();
        private readonly IReadOnlyDictionary<string, ClassDefinition> _classes;
        private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
        private readonly IReadOnlyDictionary<string, ZoneDefinition> _zones;
        private readonly IReadOnlyDictionary<string, DropTableDefinition> _dropTables;
        private readonly IReadOnlyDictionary<string, QuestDefinition> _questDefinitions;
        private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
        private readonly IReadOnlyDictionary<string, ShopDefinition> _shops;
        private readonly UpgradeCatalog _upgrades;
        private readonly SkillCatalog _skills;
        private readonly AssetManager _assets;
        private readonly AudioService _audio;
        private readonly BestiaryService _bestiary;
        private readonly InventoryService _inventory;
        private readonly QuestService _quests;
        private readonly ShopService _shop;
        private readonly WorldPropSystem _worldProps;
        private readonly LootSystem _loot;
        private readonly ProgressionSystem _progression;
        private readonly RunTelemetry _telemetry;
        private readonly SaveService _save;
        private readonly CampfireSystem _campfire;
        private readonly ZoneTransitionService _zoneTransitions;
        private readonly PlayerDeathSystem _death;
        private readonly GameplayPipelineResult _pipeline;

        public AuditWorld(PlayerClass playerClass = PlayerClass.Vanguard, string startZone = StartZoneId, bool bossSpawn = false)
        {
            _saveDirectory = Path.Combine(Path.GetTempPath(), "vaelmoor-e2e-audit-" + Guid.NewGuid().ToString("N"));
            _world = new World(_entities, _events);
            _input = new InputService(_source, _events);

            _classes = DataLoader.LoadClasses(_warnings.Add);
            _enemies = DataLoader.LoadEnemies(_warnings.Add);
            _zones = ZoneLoaderService.LoadZones(_warnings.Add);
            _dropTables = DropTableLoader.LoadDropTables(_warnings.Add);
            _questDefinitions = QuestLoader.LoadQuests(_warnings.Add);
            _skills = SkillLoader.LoadSkills(_warnings.Add);
            _items = ItemLoader.LoadItems(_warnings.Add);
            _shops = ShopService.LoadShops(_warnings.Add);
            _upgrades = UpgradeCatalog.Load(_warnings.Add);

            AssetManifest manifest = AssetManifest.LoadFromDirectory(
                Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, AssetManifest.AssetsFolderName),
                _warnings.Add);
            _assets = new AssetManager(manifest, AssetManager.GetDefaultRawContentDirectory(), graphicsDevice: null, warningSink: _warnings.Add);

            _quests = new QuestService(_entities, _events, _questDefinitions, _enemies);
            ZoneMapLayout layout = CreateFloorLayout(bossSpawn);
            _zoneTransitions = new ZoneTransitionService(
                _entities,
                _events,
                _zones,
                _enemies,
                _ => layout,
                _warnings.Add,
                _quests);

            if (!_zoneTransitions.LoadZone(startZone, DefaultEntryTag, EntityManager.InvalidEntity))
            {
                throw new InvalidOperationException($"The shipped zone '{startZone}' could not be loaded.");
            }

            _bestiary = new BestiaryService(_entities, _events);
            _inventory = new InventoryService(_entities, _items, _upgrades, RelicCatalog.Default);
            _shop = new ShopService(_entities, _events, _shops, _items, _upgrades);
            _worldProps = new WorldPropSystem(_entities, _events, _input, _bestiary);
            _loot = new LootSystem(_entities, _events, _enemies, _dropTables, _input, new Random(1337), _items);
            _progression = new ProgressionSystem(_entities, _events, _enemies, _skills);
            _telemetry = new RunTelemetry(_entities, _events, _quests);
            _save = new SaveService(
                _entities,
                _quests,
                _inventory,
                _saveDirectory,
                _warnings.Add,
                _worldProps,
                _bestiary,
                _telemetry,
                _events);
            _campfire = new CampfireSystem(_entities, _events, _input);
            _death = new PlayerDeathSystem(_entities, _events, _input);

            _events.Subscribe<CampaignVictoryEvent>(_victories.Add);
            _events.Subscribe<GuardClankEvent>(_clanks.Add);
            _events.Subscribe<WorldPropMessageEvent>(_propMessages.Add);

            _pipeline = GameplaySystemPipeline.Register(
                _world,
                _input,
                _camera,
                _items,
                _enemies,
                _dropTables,
                _skills,
                _bestiary,
                _quests,
                _progression,
                _worldProps,
                _loot,
                _telemetry,
                _campfire,
                _zoneTransitions,
                _death);

            _audio = new AudioService(_entities, _events, new SoundEffectOutput(_assets, _warnings.Add));
            _audio.SetZone(_zoneTransitions.ActiveZone?.AmbientAudioKey);

            Player = CreatePlayer(_zoneTransitions.SpawnPoint, playerClass);
            _death.SetFallbackRespawnPoint(_zoneTransitions.SpawnPoint);
            _camera.SnapTo(_zoneTransitions.SpawnPoint);
        }

        public EntityManager Entities => _entities;

        public EventBus Events => _events;

        public World World => _world;

        public InputService Input => _input;

        public Camera2D Camera => _camera;

        public int Player { get; }

        public IReadOnlyDictionary<string, ClassDefinition> Classes => _classes;

        public AssetManager Assets => _assets;

        public BestiaryService Bestiary => _bestiary;

        public InventoryService Inventory => _inventory;

        public QuestService Quests => _quests;

        public ShopService Shop => _shop;

        public WorldPropSystem WorldProps => _worldProps;

        public RunTelemetry Telemetry => _telemetry;

        public SaveService Save => _save;

        public ZoneTransitionService ZoneTransitions => _zoneTransitions;

        public PlayerDeathSystem Death => _death;

        public List<string> Warnings => _warnings;

        public List<CampaignVictoryEvent> Victories => _victories;

        public List<GuardClankEvent> Clanks => _clanks;

        public List<WorldPropMessageEvent> PropMessages => _propMessages;

        public Vector2 PlayerPosition => _entities.GetPool<TransformComponent>().Get(Player).Position;

        public void DisableAudio()
        {
            _audio.Dispose();
        }

        public StatsComponent StatsOf(int entity) => _entities.GetPool<StatsComponent>().Get(entity);

        public void StatsOfBossSetHealth(int boss, float health)
        {
            _entities.GetPool<StatsComponent>().Get(boss).CurrentHealth = health;
        }

        public StealthComponent StealthOf(int entity) => _entities.GetPool<StealthComponent>().Get(entity);

        public EquipmentComponent EquipmentOf(int entity) => _entities.GetPool<EquipmentComponent>().Get(entity);

        public InventoryComponent InventoryOf(int entity) => _entities.GetPool<InventoryComponent>().Get(entity);

        public DefenseComponent DefenseOf(int entity) => _entities.GetPool<DefenseComponent>().Get(entity);

        public ActionStateComponent ActionOf(int entity) => _entities.GetPool<ActionStateComponent>().Get(entity);

        public ZoneComponent ZoneOf(int entity) => _entities.GetPool<ZoneComponent>().Get(entity);

        public WorldPropComponent PropOf(int entity) => _entities.GetPool<WorldPropComponent>().Get(entity);

        public ColliderComponent ColliderOf(int entity) => _entities.GetPool<ColliderComponent>().Get(entity);

        public Vector2 PositionOf(int entity) => _entities.GetPool<TransformComponent>().Get(entity).Position;

        public float HealthOf(int entity) => _entities.GetPool<StatsComponent>().Get(entity).CurrentHealth;

        public int GoldOf(int entity) => _entities.GetPool<InventoryComponent>().Get(entity).Gold;

        public void SetPlayerTransform(Vector2 position, Vector2 facing)
        {
            ref TransformComponent transform = ref _entities.GetPool<TransformComponent>().Get(Player);
            transform.Position = position;
            transform.FacingDirection = facing;
        }

        public void Frame(float dt = FrameTime)
        {
            _input.Update();
            _world.Update(dt);
        }

        public void Advance(float seconds)
        {
            int frames = Math.Max(1, (int)MathF.Ceiling(seconds / FrameTime));

            for (int i = 0; i < frames; i++)
            {
                Frame();
            }
        }

        public void AdvanceUntil(Func<bool> condition, float maxSeconds)
        {
            AdvanceUntil(condition, maxSeconds, out _);
        }

        public void AdvanceUntil(Func<bool> condition, float maxSeconds, out bool reached)
        {
            int frames = Math.Max(1, (int)MathF.Ceiling(maxSeconds / FrameTime));

            for (int i = 0; i < frames; i++)
            {
                if (condition())
                {
                    reached = true;
                    return;
                }

                Frame();
            }

            reached = condition();
            Assert.True(reached, "The expected gameplay condition was not reached in time.");
        }

        public void PressKey(Keys key, float dt = FrameTime)
        {
            _source.SetKeys(key);
            Frame(dt);
            _source.Clear();
            Frame(dt);
        }

        public void HoldKeys(params Keys[] keys)
        {
            _source.SetKeys(keys);
        }

        public void ReleaseKeys()
        {
            _source.Clear();
        }

        public void AttackUntilActive()
        {
            PressKey(Keys.J);

            for (int i = 0; i < 240; i++)
            {
                ActionStateComponent action = _entities.GetPool<ActionStateComponent>().Get(Player);

                if (action.CurrentState == ActionState.Attacking && action.CurrentPhase == ActionPhase.Active)
                {
                    return;
                }

                Frame();
            }

            throw new InvalidOperationException("The player attack never reached the active phase.");
        }

        public void WaitForPlayerIdle()
        {
            for (int i = 0; i < 300; i++)
            {
                ActionStateComponent action = _entities.GetPool<ActionStateComponent>().Get(Player);

                if (action.CurrentState == ActionState.Idle && action.CurrentPhase == ActionPhase.None)
                {
                    return;
                }

                Frame();
            }

            throw new InvalidOperationException("The player action never returned to idle.");
        }

        public int SpawnFrozenEnemy(string enemyId, Vector2 position, Vector2 facing, bool guardCapable)
        {
            EnemyDefinition definition = _enemies[enemyId];
            int enemy = DataLoader.SpawnEnemy(_entities, definition, position, 0);
            FreezeEntity(enemy);
            SetFactionAware(enemy);

            ref TransformComponent transform = ref _entities.GetPool<TransformComponent>().Get(enemy);
            transform.FacingDirection = facing;

            if (_entities.GetPool<DefenseComponent>().TryGet(enemy, out DefenseComponent _))
            {
                ref DefenseComponent defense = ref _entities.GetPool<DefenseComponent>().Get(enemy);
                defense.GuardCapable = guardCapable;
                defense.WantsGuard = guardCapable;
                defense.IsGuarding = false;
                defense.GuardBreakMeter = 0f;
            }

            return enemy;
        }

        public void FreezeEntity(int entity)
        {
            if (_entities.HasComponent<AIComponent>(entity))
            {
                _entities.RemoveComponent<AIComponent>(entity);
            }

            if (_entities.GetPool<VelocityComponent>().TryGet(entity, out VelocityComponent _))
            {
                ref VelocityComponent velocity = ref _entities.GetPool<VelocityComponent>().Get(entity);
                velocity.Velocity = Vector2.Zero;
                velocity.BaseSpeed = 0f;
            }
        }

        public void SetFactionAware(int entity)
        {
            if (_entities.GetPool<FactionComponent>().TryGet(entity, out FactionComponent _))
            {
                _entities.GetPool<FactionComponent>().Get(entity).IsUnaware = false;
            }
        }

        public void KillEnemy(string enemyId, Vector2 position)
        {
            int enemy = DataLoader.SpawnEnemy(_entities, _enemies[enemyId], position, 0);
            _entities.GetPool<StatsComponent>().Get(enemy).CurrentHealth = 0f;
            _events.Publish(new EntityDiedEvent(enemy, Player));
        }

        public void DestroyEntity(int entity)
        {
            _entities.DestroyEntity(entity);
        }

        public void AddItemToInventory(string itemId, int quantity)
        {
            InventoryComponent inventory = _entities.GetPool<InventoryComponent>().Get(Player);

            for (int i = 0; i < inventory.Items.Count; i++)
            {
                if (string.Equals(inventory.Items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    inventory.Items[i] = new InventorySlot(itemId, inventory.Items[i].Quantity + quantity, inventory.Items[i].UpgradeLevel);
                    return;
                }
            }

            inventory.Items.Add(new InventorySlot(itemId, quantity));
        }

        public int CountItem(int entity, string itemId)
        {
            if (!_entities.GetPool<InventoryComponent>().TryGet(entity, out InventoryComponent inventory))
            {
                return 0;
            }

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

        public int FindNpc(string npcId)
        {
            ComponentPool<NPCComponent> npcs = _entities.GetPool<NPCComponent>();
            ReadOnlySpan<int> entities = npcs.Entities;

            for (int i = 0; i < entities.Length; i++)
            {
                if (string.Equals(npcs.Get(entities[i]).NpcId, npcId, StringComparison.OrdinalIgnoreCase))
                {
                    return entities[i];
                }
            }

            return EntityManager.InvalidEntity;
        }

        public int FindCampfire()
        {
            ComponentPool<CampfireComponent> campfires = _entities.GetPool<CampfireComponent>();
            ReadOnlySpan<int> entities = campfires.Entities;
            return entities.Length > 0 ? entities[0] : EntityManager.InvalidEntity;
        }

        public int FindPortal(string targetZoneId)
        {
            ComponentPool<ZonePortalComponent> portals = _entities.GetPool<ZonePortalComponent>();
            ReadOnlySpan<int> entities = portals.Entities;

            for (int i = 0; i < entities.Length; i++)
            {
                if (string.Equals(portals.Get(entities[i]).TargetZoneId, targetZoneId, StringComparison.OrdinalIgnoreCase))
                {
                    return entities[i];
                }
            }

            return EntityManager.InvalidEntity;
        }

        public int FindProp(WorldPropKind kind, string propId)
        {
            ComponentPool<WorldPropComponent> props = _entities.GetPool<WorldPropComponent>();
            ReadOnlySpan<int> entities = props.Entities;

            for (int i = 0; i < entities.Length; i++)
            {
                WorldPropComponent prop = props.Get(entities[i]);

                if (prop.Kind == kind && string.Equals(prop.PropId, propId, StringComparison.OrdinalIgnoreCase))
                {
                    return entities[i];
                }
            }

            return EntityManager.InvalidEntity;
        }

        public int FindDrop(string itemId)
        {
            ComponentPool<WorldDropComponent> drops = _entities.GetPool<WorldDropComponent>();
            ReadOnlySpan<int> entities = drops.Entities;

            for (int i = 0; i < entities.Length; i++)
            {
                if (string.Equals(drops.Get(entities[i]).ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    return entities[i];
                }
            }

            return EntityManager.InvalidEntity;
        }

        public int FindBoss()
        {
            ComponentPool<BossComponent> bosses = _entities.GetPool<BossComponent>();
            return bosses.Entities.Length > 0 ? bosses.Entities[0] : EntityManager.InvalidEntity;
        }

        public int CreateProp(
            WorldPropKind kind,
            Vector2 position,
            string propId,
            Vector2 lockedSide,
            float effectRadius,
            bool requiresLight,
            bool solid)
        {
            int entity = _entities.CreateEntity();
            _entities.AddComponent(entity, new TransformComponent(position));
            _entities.AddComponent(entity, new ColliderComponent(
                kind == WorldPropKind.OilBarrel ? 32 : 28,
                kind == WorldPropKind.OilBarrel ? 32 : 28,
                isSolid: solid));
            _entities.AddComponent(entity, new SpriteComponent("prop_" + kind.ToString().ToLowerInvariant()));
            _entities.AddComponent(entity, new WorldPropComponent
            {
                Kind = kind,
                EffectRadius = effectRadius,
                RequiresLightToSpot = requiresLight,
                PropId = propId,
                LockedSide = lockedSide,
            });

            return entity;
        }

        public void Dispose()
        {
            _pipeline.FloatingText.Dispose();
            _pipeline.Cleanup.Dispose();
            _death.Dispose();
            _quests.Dispose();
            _bestiary.Dispose();
            _loot.Dispose();
            _progression.Dispose();
            _telemetry.Dispose();
            _save.Dispose();
            _audio.Dispose();
            _assets.Dispose();

            if (Directory.Exists(_saveDirectory))
            {
                Directory.Delete(_saveDirectory, recursive: true);
            }
        }

        private static ZoneMapLayout CreateFloorLayout(bool bossSpawn)
        {
            const int width = 40;
            const int height = 20;
            Color[] pixels = new Color[width * height];
            Array.Fill(pixels, new Color(52, 124, 52));

            if (bossSpawn)
            {
                pixels[(10 * width) + 30] = new Color(220, 32, 32);
            }

            return ZoneLoaderService.ParseLayout(pixels, width, height);
        }

        private int CreatePlayer(Vector2 position, PlayerClass playerClass)
        {
            int player = _entities.CreateEntity();
            string classId = playerClass.ToString();
            StatsComponent stats = DataLoader.CreateStats(_classes[classId]);

            _entities.AddComponent(player, new TransformComponent(position));
            _entities.AddComponent(player, new VelocityComponent(PlayerSpeed));
            _entities.AddComponent(player, new PlayerTagComponent());
            _entities.AddComponent(player, new FactionComponent(Faction.Player));
            _entities.AddComponent(player, new ColliderComponent(
                new Rectangle(0, 0, PlayerColliderWidth, PlayerColliderHeight),
                Vector2.Zero,
                isSolid: false));
            _entities.AddComponent(player, new SpriteComponent(_classPickerKeys[(int)playerClass - 1], SpriteComponent.DefaultFrameSize, Color.White));
            _entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
            _entities.AddComponent(player, new SpriteAnimationComponent(AnimationClip.Idle));
            _entities.AddComponent(player, stats);
            _entities.AddComponent(player, new DefenseComponent(stats.DefensiveStyle) { GuardCapable = true });
            _entities.AddComponent(player, new VisualTransformComponent(GetClassWeaponTextureKey(playerClass), GetClassShieldTextureKey(playerClass)));
            _entities.AddComponent(player, new StealthComponent());
            _entities.AddComponent(player, new HallucinationComponent((uint)player ^ HallucinationComponent.DefaultSeed));
            _entities.AddComponent(player, new InventoryComponent { Gold = Math.Max(_classes[classId].StartingGold, 0) });
            _entities.AddComponent(player, new EquipmentComponent());
            _entities.AddComponent(player, new SkillComponent());

            if (_zoneTransitions.ActiveZone is ZoneDefinition activeZone)
            {
                _entities.AddComponent(player, ZoneLoaderService.CreateZoneComponent(activeZone));
            }

            if (stats.DefensiveStyle == DefensiveStyle.SnapShotDodge)
            {
                _entities.AddComponent(player, new RangedWeaponComponent(ProjectileSystem.BowWeaponType));
            }

            ApplyStartingLoadout(player, playerClass);
            return player;
        }

        private static string GetClassWeaponTextureKey(PlayerClass playerClass)
        {
            return playerClass switch
            {
                PlayerClass.Stalker => "wpn_dagger",
                PlayerClass.WitchHunter => "wpn_crossbow",
                _ => "wpn_sword",
            };
        }

        private static string GetClassShieldTextureKey(PlayerClass playerClass)
        {
            return playerClass == PlayerClass.Vanguard ? "shd_iron" : string.Empty;
        }

        private void ApplyStartingLoadout(int player, PlayerClass playerClass)
        {
            switch (playerClass)
            {
                case PlayerClass.Vanguard:
                    GiveStartingItems(player, "RustyBlade", 1);
                    GiveStartingItems(player, "IronShield", 1);
                    GiveStartingItems(player, "RaggedCloak", 1);
                    GiveStartingItems(player, "Lantern", 1);
                    GiveStartingItems(player, "HealingDraught", 2);
                    EquipStartingItem(player, "RustyBlade");
                    EquipStartingItem(player, "IronShield");
                    EquipStartingItem(player, "RaggedCloak");
                    break;

                case PlayerClass.Stalker:
                    GiveStartingItems(player, "StalkerDagger", 1);
                    GiveStartingItems(player, "RaggedCloak", 1);
                    GiveStartingItems(player, "Lantern", 1);
                    GiveStartingItems(player, "StaminaTonic", 2);
                    EquipStartingItem(player, "StalkerDagger");
                    EquipStartingItem(player, "RaggedCloak");
                    EquipStartingItem(player, "Lantern");
                    break;

                case PlayerClass.WitchHunter:
                    GiveStartingItems(player, "WitchHunterCrossbow", 1);
                    GiveStartingItems(player, "HunterLongbow", 1);
                    GiveStartingItems(player, "RaggedCloak", 1);
                    GiveStartingItems(player, "Lantern", 1);
                    GiveStartingItems(player, "HealingDraught", 2);
                    EquipStartingItem(player, "WitchHunterCrossbow");
                    EquipStartingItem(player, "Lantern");
                    EquipStartingItem(player, "RaggedCloak");
                    break;
            }
        }

        private void GiveStartingItems(int player, string itemId, int quantity)
        {
            if (quantity <= 0 || !_items.ContainsKey(itemId) || !_entities.GetPool<InventoryComponent>().TryGet(player, out InventoryComponent inventory))
            {
                return;
            }

            for (int i = 0; i < inventory.Items.Count; i++)
            {
                if (string.Equals(inventory.Items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    inventory.Items[i] = new InventorySlot(itemId, inventory.Items[i].Quantity + quantity, inventory.Items[i].UpgradeLevel);
                    return;
                }
            }

            if (inventory.Items.Count < inventory.MaxSlots)
            {
                inventory.Items.Add(new InventorySlot(itemId, quantity));
            }
        }

        private void EquipStartingItem(int player, string itemId)
        {
            if (!_inventory.EquipItem(player, itemId))
            {
                _warnings.Add($"Starting item '{itemId}' could not be equipped; the loadout keeps the slot empty.");
            }
        }

        private sealed class ScriptedInputSource : IInputSource
        {
            private readonly List<Keys> _keys = new();

            public void SetKeys(params Keys[] keys)
            {
                _keys.Clear();
                _keys.AddRange(keys);
            }

            public void Clear()
            {
                _keys.Clear();
            }

            public InputSnapshot Poll()
            {
                KeyboardState keyboard = _keys.Count == 0 ? new KeyboardState() : new KeyboardState(_keys.ToArray());
                return new InputSnapshot
                {
                    Keyboard = keyboard,
                    Mouse = default,
                    GamePad = default,
                };
            }
        }
    }
}
