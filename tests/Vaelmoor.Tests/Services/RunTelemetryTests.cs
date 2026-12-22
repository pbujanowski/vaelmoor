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
    public void DisposeUnsubscribesFromTheBus()
    {
        int player = CreatePlayer();
        _telemetry.Dispose();

        _events.Publish(new HitDefendedEvent(player, 0, DefenseOutcome.Parried));
        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));

        Assert.Equal(0, _telemetry.ParriesLanded);
        Assert.Equal(0, _telemetry.EnemiesSlain);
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
