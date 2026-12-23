using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class RunTelemetryTests : IDisposable
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly RunTelemetry _telemetry;
    private readonly List<CampaignVictoryEvent> _victories = new();
    private readonly List<BossDefeatedEvent> _bossDeaths = new();

    public RunTelemetryTests()
    {
        _telemetry = new RunTelemetry(_entities, _events);
        _events.Subscribe<CampaignVictoryEvent>(_victories.Add);
        _events.Subscribe<BossDefeatedEvent>(_bossDeaths.Add);
    }

    public void Dispose()
    {
        _telemetry.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new RunTelemetry(null!, _events));
        Assert.Throws<ArgumentNullException>(() => new RunTelemetry(_entities, null!));
    }

    [Fact]
    public void CountsNonPlayerDeathsOnce()
    {
        int player = CreatePlayer();
        int enemy = CreateEnemy("DireWolf");
        int boss = CreateEnemy("TheMireSovereign", isBoss: true);

        _events.Publish(new EntityDiedEvent(enemy, player));
        _events.Publish(new EntityDiedEvent(enemy, player));
        _events.Publish(new EntityDiedEvent(boss, player));
        _events.Publish(new EntityDiedEvent(player, enemy));

        Assert.Equal(2, _telemetry.EnemiesSlain);
        Assert.False(_telemetry.HasVictory);
        Assert.Empty(_victories);
        BossDefeatedEvent defeated = Assert.Single(_bossDeaths);
        Assert.Equal(boss, defeated.BossEntityId);
        Assert.Equal(player, defeated.KillerId);
    }

    [Fact]
    public void IgnoresDeadOrUnknownEntities()
    {
        int dead = CreateEnemy("DireWolf");
        _entities.DestroyEntity(dead);

        _events.Publish(new EntityDiedEvent(dead, EntityManager.InvalidEntity));
        _events.Publish(new EntityDiedEvent(EntityManager.InvalidEntity, EntityManager.InvalidEntity));

        Assert.Equal(0, _telemetry.EnemiesSlain);
        Assert.False(_telemetry.HasVictory);
        Assert.Empty(_victories);
    }

    [Fact]
    public void CountsOnlyParriedDefenses()
    {
        _events.Publish(new HitDefendedEvent(1, 2, DefenseOutcome.Parried));
        _events.Publish(new HitDefendedEvent(1, 3, DefenseOutcome.Blocked));
        _events.Publish(new HitDefendedEvent(1, 4, DefenseOutcome.Evaded));
        _events.Publish(new HitDefendedEvent(1, 5, DefenseOutcome.Guarded));
        _events.Publish(new HitDefendedEvent(1, 6, DefenseOutcome.None));
        _events.Publish(new HitDefendedEvent(1, 7, DefenseOutcome.Parried));

        Assert.Equal(2, _telemetry.ParriesLanded);
    }

    [Fact]
    public void PlayTimeAdvancesOnlyByFinitePositiveSteps()
    {
        _telemetry.Update(0.5f);
        _telemetry.Update(float.NaN);
        _telemetry.Update(float.PositiveInfinity);
        _telemetry.Update(-1f);
        _telemetry.Update(0f);

        Assert.Equal(0.5f, _telemetry.PlayTimeSeconds, 5);
    }

    [Fact]
    public void BossDeathPublishesBossDefeatedAndNotVictoryOnce()
    {
        int player = CreatePlayer();
        int enemy = CreateEnemy("MireGhoul");
        int boss = CreateEnemy("TheMireSovereign", isBoss: true);
        _events.Publish(new HitDefendedEvent(player, enemy, DefenseOutcome.Parried));
        _telemetry.Update(12.25f);
        _telemetry.NewGamePlusCycle = 2;

        _events.Publish(new EntityDiedEvent(enemy, player));
        _events.Publish(new EntityDiedEvent(boss, player));
        _events.Publish(new EntityDiedEvent(boss, player));

        Assert.False(_telemetry.HasVictory);
        Assert.Empty(_victories);
        BossDefeatedEvent defeated = Assert.Single(_bossDeaths);
        Assert.Equal(boss, defeated.BossEntityId);
        Assert.Equal(player, defeated.KillerId);
    }

    [Fact]
    public void HeartOfTheMireCompletionPublishesVictoryOnceWithTheRunCounters()
    {
        int player = CreatePlayer();
        int enemy = CreateEnemy("MireGhoul");
        int boss = CreateEnemy("TheMireSovereign", isBoss: true);
        _events.Publish(new HitDefendedEvent(player, enemy, DefenseOutcome.Parried));
        _telemetry.Update(12.25f);
        _telemetry.NewGamePlusCycle = 2;
        _events.Publish(new EntityDiedEvent(enemy, player));
        _events.Publish(new EntityDiedEvent(boss, player));

        _events.Publish(new QuestCompletedEvent(player, "BreakTheBandits", branchConfirmed: true));
        Assert.False(_telemetry.HasVictory);
        Assert.Empty(_victories);

        // A branch quest handed in without a confirmed branch does not end the campaign.
        _events.Publish(new QuestCompletedEvent(player, "heartofthemire"));
        Assert.False(_telemetry.HasVictory);
        Assert.Empty(_victories);

        _events.Publish(new QuestCompletedEvent(player, "heartofthemire", branchConfirmed: true));
        _events.Publish(new QuestCompletedEvent(player, "HeartOfTheMire", branchConfirmed: true));
        _telemetry.PublishVictory();

        CampaignVictoryEvent victory = Assert.Single(_victories);
        Assert.Equal(2, victory.NewGamePlusCycle);
        Assert.Equal(2, victory.EnemiesSlain);
        Assert.Equal(1, victory.ParriesLanded);
        Assert.Equal(12.25f, victory.PlayTimeSeconds, 3);
        Assert.True(_telemetry.HasVictory);
    }

    [Fact]
    public void ResetRunClearsCountersAndAllowsVictoryAgain()
    {
        int player = CreatePlayer();
        _events.Publish(new HitDefendedEvent(player, player, DefenseOutcome.Parried));
        _events.Publish(new QuestCompletedEvent(player, "HeartOfTheMire", branchConfirmed: true));
        _telemetry.Update(3f);
        Assert.Single(_victories);

        _telemetry.ResetRun();

        Assert.Equal(0, _telemetry.EnemiesSlain);
        Assert.Equal(0, _telemetry.ParriesLanded);
        Assert.Equal(0f, _telemetry.PlayTimeSeconds);
        Assert.False(_telemetry.HasVictory);

        _telemetry.PublishVictory();
        Assert.Equal(2, _victories.Count);
        Assert.Equal(0, _victories[1].EnemiesSlain);
    }

    [Fact]
    public void RestoreClampsNegativeCountersAndReplacesTheRunState()
    {
        _telemetry.Restore(enemiesSlain: -5, parriesLanded: 3, playTimeSeconds: 7.5f);

        Assert.Equal(0, _telemetry.EnemiesSlain);
        Assert.Equal(3, _telemetry.ParriesLanded);
        Assert.Equal(7.5f, _telemetry.PlayTimeSeconds, 3);
        Assert.False(_telemetry.HasVictory);

        _telemetry.Restore(4, -2, float.NaN);

        Assert.Equal(4, _telemetry.EnemiesSlain);
        Assert.Equal(0, _telemetry.ParriesLanded);
        Assert.Equal(0f, _telemetry.PlayTimeSeconds);
    }

    [Fact]
    public void TracksCombatResourcesProgressAndZoneTime()
    {
        int player = CreatePlayer();
        int enemy = CreateEnemy("DireWolf");
        InventoryComponent inventory = new() { Gold = 0 };
        _entities.AddComponent(player, inventory);
        ref StatsComponent stats = ref _entities.GetPool<StatsComponent>().Get(player);
        stats.LanternFuel = 100f;

        _telemetry.Update(1f);

        _events.Publish(new DamageDealtEvent(player, enemy, 12.5f, false, Microsoft.Xna.Framework.Vector2.Zero));
        _events.Publish(new DamageDealtEvent(enemy, player, 4f, false, Microsoft.Xna.Framework.Vector2.Zero));
        _events.Publish(new ConsumableUsedEvent(player, "HealingDraught", 15f));
        _events.Publish(new QuestAcceptedEvent(player, "HuntTheDireWolves"));
        _events.Publish(new QuestCompletedEvent(player, "BreakTheBandits", branchConfirmed: true));

        inventory.Gold = 75;
        stats.LanternFuel = 80f;
        stats.CurrentDread = 70f;
        _telemetry.Update(1f);

        inventory.Gold = 25;
        stats.LanternFuel = 100f;
        _telemetry.Update(1f);

        stats.LanternFuel = 90f;
        _telemetry.Update(1f);

        _events.Publish(new ZoneChangedEvent("CursedWoods", "ambient_woods"));
        _telemetry.Update(10f);
        _events.Publish(new ZoneChangedEvent("AshSwamp", "ambient_swamp"));
        _telemetry.Update(5f);

        Assert.Equal(12.5f, _telemetry.DamageDealt, 3);
        Assert.Equal(4f, _telemetry.DamageTaken, 3);
        Assert.Equal(1, _telemetry.ItemUses);
        Assert.Equal(15f, _telemetry.HealingDone, 3);
        Assert.Equal(1, _telemetry.QuestsAccepted);
        Assert.Equal(1, _telemetry.QuestsCompleted);
        Assert.Equal(1, _telemetry.QuestBranchesResolved);
        Assert.Equal(75, _telemetry.GoldEarned);
        Assert.Equal(50, _telemetry.GoldSpent);
        Assert.Equal(30f, _telemetry.LanternFuelConsumed, 3);
        Assert.Equal(70f, _telemetry.HighestDread, 3);
        Assert.Equal(10f, _telemetry.GetZoneTime("CursedWoods"), 3);
        Assert.Equal(5f, _telemetry.GetZoneTime("AshSwamp"), 3);
    }

    [Fact]
    public void CountsDeathsAndBossAttempts()
    {
        int player = CreatePlayer();
        int boss = CreateEnemy("TheMireSovereign", isBoss: true);
        _entities.GetPool<StatsComponent>().Get(boss).CurrentHealth = 100f;
        _entities.AddComponent(player, new InventoryComponent());

        _events.Publish(new PlayerDiedEvent(player, 5, 10, Microsoft.Xna.Framework.Vector2.Zero));
        Assert.Equal(1, _telemetry.Deaths);
        Assert.Equal(1, _telemetry.BossAttempts);

        _events.Publish(new EntityDiedEvent(boss, player));
        Assert.Equal(2, _telemetry.BossAttempts);
    }

    [Fact]
    public void VictoryEventCarriesTheSliceSummary()
    {
        int player = CreatePlayer();
        int enemy = CreateEnemy("MireGhoul");
        _events.Publish(new DamageDealtEvent(enemy, player, 33f, false, Microsoft.Xna.Framework.Vector2.Zero));
        _events.Publish(new PlayerDiedEvent(player, 0, 0, Microsoft.Xna.Framework.Vector2.Zero));
        _events.Publish(new ZoneChangedEvent("AshSwamp", "ambient_swamp"));
        _telemetry.Update(65f);
        _events.Publish(new QuestCompletedEvent(player, "HeartOfTheMire", branchConfirmed: true));

        CampaignVictoryEvent victory = Assert.Single(_victories);
        Assert.Equal(1, victory.Deaths);
        Assert.Equal(33f, victory.DamageTaken, 3);
        Assert.Equal(1, victory.QuestBranches);
        Assert.Contains("AshSwamp 01:05", victory.ZoneTimeSummary);
    }

    [Fact]
    public void RestoreAndResetHandleTheExtendedCounters()
    {
        Dictionary<string, float> zoneTimes = new() { ["CursedWoods"] = 42f };
        _telemetry.Restore(2, 1, 10f, 120f, 30f, 20f, 3, 12.5f, 1, 2, 3, 4, 1, 60, 25, 88f, zoneTimes);

        Assert.Equal(120f, _telemetry.DamageDealt, 3);
        Assert.Equal(30f, _telemetry.DamageTaken, 3);
        Assert.Equal(20f, _telemetry.HealingDone, 3);
        Assert.Equal(3, _telemetry.ItemUses);
        Assert.Equal(12.5f, _telemetry.LanternFuelConsumed, 3);
        Assert.Equal(1, _telemetry.Deaths);
        Assert.Equal(2, _telemetry.BossAttempts);
        Assert.Equal(3, _telemetry.QuestsAccepted);
        Assert.Equal(4, _telemetry.QuestsCompleted);
        Assert.Equal(1, _telemetry.QuestBranchesResolved);
        Assert.Equal(60, _telemetry.GoldEarned);
        Assert.Equal(25, _telemetry.GoldSpent);
        Assert.Equal(88f, _telemetry.HighestDread, 3);
        Assert.Equal(42f, _telemetry.GetZoneTime("CursedWoods"), 3);

        _telemetry.ResetRun();

        Assert.Equal(0f, _telemetry.DamageDealt, 3);
        Assert.Equal(0, _telemetry.Deaths);
        Assert.Equal(0, _telemetry.QuestBranchesResolved);
        Assert.Equal(0f, _telemetry.GetZoneTime("CursedWoods"), 3);
        Assert.Equal(0, _telemetry.TrackedZoneCount);
    }

    [Fact]
    public void DisposeUnsubscribesFromTheBus()
    {
        int player = CreatePlayer();
        _telemetry.Dispose();

        _events.Publish(new HitDefendedEvent(player, 0, DefenseOutcome.Parried));
        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));
        _events.Publish(new DamageDealtEvent(player, 0, 10f, false, Microsoft.Xna.Framework.Vector2.Zero));
        _events.Publish(new ConsumableUsedEvent(player, "HealingDraught", 10f));
        _events.Publish(new QuestAcceptedEvent(player, "HuntTheDireWolves"));
        _events.Publish(new PlayerDiedEvent(player, 0, 0, Microsoft.Xna.Framework.Vector2.Zero));

        Assert.Equal(0, _telemetry.ParriesLanded);
        Assert.Equal(0, _telemetry.EnemiesSlain);
        Assert.Equal(0f, _telemetry.DamageDealt, 3);
        Assert.Equal(0, _telemetry.ItemUses);
        Assert.Equal(0, _telemetry.QuestsAccepted);
        Assert.Equal(0, _telemetry.Deaths);
    }

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock));
        return player;
    }

    private int CreateEnemy(string classId, bool isBoss = false)
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new StatsComponent(classId, DefensiveStyle.ParryBlock));

        if (isBoss)
        {
            _entities.AddComponent(enemy, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));
        }

        return enemy;
    }
}
