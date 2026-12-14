using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class QuestServiceTests : IDisposable
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly Dictionary<string, EnemyDefinition> _enemies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, QuestDefinition> _quests = new(StringComparer.OrdinalIgnoreCase);
    private readonly QuestService _service;

    public QuestServiceTests()
    {
        _enemies["DireWolf"] = Enemy("DireWolf", EnemyArchetype.Beast);
        _enemies["Bandit"] = Enemy("Bandit", EnemyArchetype.Human);
        _enemies["Ghoul"] = Enemy("Ghoul", EnemyArchetype.Monster);

        _quests["Hunt"] = Quest("Hunt",
            Objective(QuestObjectiveType.KillArchetype, "Beast", 2));
        _quests["Gather"] = Quest("Gather",
            Objective(QuestObjectiveType.CollectItem, "GraveMoss", 3));
        _quests["Mixed"] = Quest("Mixed",
            Objective(QuestObjectiveType.KillArchetype, "Human", 1),
            Objective(QuestObjectiveType.CollectItem, "BanditCoin", 2));

        _service = new QuestService(_entities, _events, _quests, _enemies);
    }

    public void Dispose()
    {
        _service.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new QuestService(null!, _events, _quests, _enemies));
        Assert.Throws<ArgumentNullException>(() => new QuestService(_entities, null!, _quests, _enemies));
        Assert.Throws<ArgumentNullException>(() => new QuestService(_entities, _events, null!, _enemies));
        Assert.Throws<ArgumentNullException>(() => new QuestService(_entities, _events, _quests, null!));
    }

    [Fact]
    public void KnownQuestStartsAvailableWithEmptyCounters()
    {
        Assert.Equal(QuestState.Available, _service.GetState("Hunt"));
        Assert.Empty(_service.ActiveQuests);
        Assert.Empty(_service.CompletedQuestIds);
        Assert.Equal(3, _service.QuestCount);
    }

    [Fact]
    public void UnknownOrBlankQuestReportsAvailable()
    {
        Assert.Equal(QuestState.Available, _service.GetState("Missing"));
        Assert.Equal(QuestState.Available, _service.GetState(string.Empty));
        Assert.Equal(QuestState.Available, _service.GetState(null!));
    }

    [Fact]
    public void AcceptQuestMovesItToInProgress()
    {
        Assert.True(_service.AcceptQuest("Hunt"));

        ActiveQuest quest = Assert.Single(_service.ActiveQuests);
        Assert.Equal("Hunt", quest.Definition.Id);
        Assert.Equal(QuestState.InProgress, quest.State);
        Assert.Equal(0, quest.GetObjectiveProgress(0));
        Assert.Equal(QuestState.InProgress, _service.GetState("Hunt"));
    }

    [Fact]
    public void AcceptQuestIsCaseInsensitiveAndRejectsDuplicates()
    {
        Assert.True(_service.AcceptQuest("hUnT"));
        Assert.False(_service.AcceptQuest("HUNT"));
        Assert.Single(_service.ActiveQuests);
    }

    [Fact]
    public void AcceptQuestRejectsUnknownAndBlankIds()
    {
        Assert.False(_service.AcceptQuest("Missing"));
        Assert.False(_service.AcceptQuest(string.Empty));
        Assert.False(_service.AcceptQuest(null!));
        Assert.Empty(_service.ActiveQuests);
    }

    [Fact]
    public void PlayerKillsAdvanceMatchingActiveObjectives()
    {
        int player = CreatePlayer();
        int wolf = CreateEnemy("DireWolf");
        int bandit = CreateEnemy("Bandit");

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(wolf, player));
        _events.Publish(new EntityDiedEvent(bandit, player));

        ActiveQuest quest = Assert.Single(_service.ActiveQuests);
        Assert.Equal(1, quest.GetObjectiveProgress(0));
        Assert.Equal(QuestState.InProgress, quest.State);
    }

    [Fact]
    public void KillingTheRequiredCountMakesTheQuestReadyToTurnIn()
    {
        int player = CreatePlayer();
        int firstWolf = CreateEnemy("DireWolf");
        int secondWolf = CreateEnemy("DireWolf");

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(firstWolf, player));
        _events.Publish(new EntityDiedEvent(secondWolf, player));

        ActiveQuest quest = Assert.Single(_service.ActiveQuests);
        Assert.Equal(2, quest.GetObjectiveProgress(0));
        Assert.Equal(QuestState.ReadyToTurnIn, quest.State);
        Assert.Equal(QuestState.ReadyToTurnIn, _service.GetState("Hunt"));
    }

    [Fact]
    public void KillsOnlyCountWhileTheQuestIsActive()
    {
        int player = CreatePlayer();
        int wolf = CreateEnemy("DireWolf");

        _events.Publish(new EntityDiedEvent(wolf, player));

        Assert.True(_service.AcceptQuest("Hunt"));
        Assert.Equal(0, _service.ActiveQuests[0].GetObjectiveProgress(0));
    }

    [Fact]
    public void KillsByNonPlayersOrOfPlayersAreIgnored()
    {
        int player = CreatePlayer();
        int bandit = CreateEnemy("Bandit");
        int wolf = CreateEnemy("DireWolf");

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(wolf, bandit));
        _events.Publish(new EntityDiedEvent(player, bandit));

        Assert.Equal(0, _service.ActiveQuests[0].GetObjectiveProgress(0));
    }

    [Fact]
    public void UnknownDeadEntitiesAreIgnored()
    {
        int player = CreatePlayer();
        int unknown = CreateEnemy("Smith");

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(unknown, player));

        Assert.Equal(0, _service.ActiveQuests[0].GetObjectiveProgress(0));
    }

    [Fact]
    public void DuplicateDeathEventCountsOneKill()
    {
        int player = CreatePlayer();
        int wolf = CreateEnemy("DireWolf");

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(wolf, player));
        _events.Publish(new EntityDiedEvent(wolf, player));

        Assert.Equal(1, _service.ActiveQuests[0].GetObjectiveProgress(0));
    }

    [Fact]
    public void DestroyedDeathIsForgottenSoAReusedIdCountsAgain()
    {
        int player = CreatePlayer();
        int wolf = CreateEnemy("DireWolf");

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(wolf, player));
        _entities.DestroyEntity(wolf);

        int secondWolf = CreateEnemy("DireWolf");
        Assert.Equal(wolf, secondWolf);

        _events.Publish(new EntityDiedEvent(secondWolf, player));

        Assert.Equal(2, _service.ActiveQuests[0].GetObjectiveProgress(0));
        Assert.Equal(QuestState.ReadyToTurnIn, _service.ActiveQuests[0].State);
    }

    [Fact]
    public void CollectedItemsAdvanceTheCollectObjectiveAndClampAtTheRequirement()
    {
        int player = CreatePlayer();

        Assert.True(_service.AcceptQuest("Gather"));
        _events.Publish(new ItemCollectedEvent(player, "GraveMoss", 2));

        Assert.Equal(2, _service.ActiveQuests[0].GetObjectiveProgress(0));
        Assert.Equal(QuestState.InProgress, _service.ActiveQuests[0].State);

        _events.Publish(new ItemCollectedEvent(player, "graveMoss", 10));

        Assert.Equal(3, _service.ActiveQuests[0].GetObjectiveProgress(0));
        Assert.Equal(QuestState.ReadyToTurnIn, _service.ActiveQuests[0].State);
    }

    [Fact]
    public void WrongItemsAndEmptyPickupsDoNotAdvance()
    {
        int player = CreatePlayer();

        Assert.True(_service.AcceptQuest("Gather"));
        _events.Publish(new ItemCollectedEvent(player, "BeastHide", 5));
        _events.Publish(new ItemCollectedEvent(player, "GraveMoss", 0));

        Assert.Equal(0, _service.ActiveQuests[0].GetObjectiveProgress(0));
    }

    [Fact]
    public void QuestWithSeveralObjectivesNeedsAllOfThem()
    {
        int player = CreatePlayer();
        int bandit = CreateEnemy("Bandit");

        Assert.True(_service.AcceptQuest("Mixed"));
        _events.Publish(new EntityDiedEvent(bandit, player));
        Assert.Equal(QuestState.InProgress, _service.ActiveQuests[0].State);

        _events.Publish(new ItemCollectedEvent(player, "BanditCoin", 2));

        Assert.Equal(QuestState.ReadyToTurnIn, _service.ActiveQuests[0].State);
        Assert.Equal(1, _service.ActiveQuests[0].GetObjectiveProgress(0));
        Assert.Equal(2, _service.ActiveQuests[0].GetObjectiveProgress(1));
    }

    [Fact]
    public void TurnInCompletesTheQuestAndReturnsItsRewards()
    {
        int player = CreatePlayer();
        int wolf = CreateEnemy("DireWolf");
        int secondWolf = CreateEnemy("DireWolf");

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(wolf, player));
        _events.Publish(new EntityDiedEvent(secondWolf, player));

        Assert.True(_service.TryTurnIn("hunt", out QuestDefinition quest));

        Assert.Equal("Hunt", quest.Id);
        Assert.Equal(QuestState.Completed, _service.GetState("Hunt"));
        Assert.Empty(_service.ActiveQuests);
        Assert.Contains("Hunt", _service.CompletedQuestIds);
        Assert.Single(_service.CompletedQuestIds);
    }

    [Fact]
    public void TurnInRejectsUnfinishedUnknownAndRepeatedHandIns()
    {
        int player = CreatePlayer();

        Assert.False(_service.TryTurnIn("Hunt", out _));

        Assert.True(_service.AcceptQuest("Hunt"));
        Assert.False(_service.TryTurnIn("Hunt", out _));

        int wolf = CreateEnemy("DireWolf");
        int secondWolf = CreateEnemy("DireWolf");
        _events.Publish(new EntityDiedEvent(wolf, player));
        _events.Publish(new EntityDiedEvent(secondWolf, player));

        Assert.True(_service.TryTurnIn("Hunt", out _));
        Assert.False(_service.TryTurnIn("Hunt", out _));
        Assert.False(_service.TryTurnIn("Missing", out _));
    }

    [Fact]
    public void CompletedQuestCannotBeAcceptedAgain()
    {
        int player = CreatePlayer();

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));
        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));
        Assert.True(_service.TryTurnIn("Hunt", out _));

        Assert.False(_service.AcceptQuest("Hunt"));
        Assert.Equal(QuestState.Completed, _service.GetState("Hunt"));
    }

    [Fact]
    public void EventsAfterTurnInDoNotChangeCompletedQuest()
    {
        int player = CreatePlayer();

        Assert.True(_service.AcceptQuest("Hunt"));
        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));
        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));
        Assert.True(_service.TryTurnIn("Hunt", out _));

        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));

        Assert.Equal(QuestState.Completed, _service.GetState("Hunt"));
        Assert.Empty(_service.ActiveQuests);
    }

    [Fact]
    public void FindActiveQuestReturnsTheTrackedQuest()
    {
        Assert.Null(_service.FindActiveQuest("Hunt"));
        Assert.Null(_service.FindActiveQuest(string.Empty));

        Assert.True(_service.AcceptQuest("Hunt"));

        ActiveQuest? active = _service.FindActiveQuest("hunt");
        Assert.NotNull(active);
        Assert.Equal("Hunt", active.Definition.Id);
    }

    [Fact]
    public void ObjectiveProgressIndexOutOfRangeReturnsZero()
    {
        Assert.True(_service.AcceptQuest("Hunt"));

        ActiveQuest quest = _service.ActiveQuests[0];
        Assert.Equal(0, quest.GetObjectiveProgress(-1));
        Assert.Equal(0, quest.GetObjectiveProgress(5));
        Assert.Single(quest.Definition.Objectives);
        Assert.Single(quest.ObjectiveProgress.ToArray());
    }

    [Fact]
    public void RestoreQuestStoresProgressAndClampsItToTheRequirement()
    {
        Assert.True(_service.RestoreQuest("Hunt", new[] { 99 }));

        Assert.Equal(QuestState.ReadyToTurnIn, _service.GetState("Hunt"));
        Assert.Equal(2, _service.FindActiveQuest("Hunt")!.GetObjectiveProgress(0));
    }

    [Fact]
    public void RestoreQuestTreatsMissingCountersAsZero()
    {
        Assert.True(_service.RestoreQuest("Mixed", ReadOnlySpan<int>.Empty));

        ActiveQuest quest = Assert.Single(_service.ActiveQuests);
        Assert.Equal(QuestState.InProgress, _service.GetState("Mixed"));
        Assert.Equal(0, quest.GetObjectiveProgress(0));
        Assert.Equal(0, quest.GetObjectiveProgress(1));

        Assert.True(_service.RestoreQuest("Hunt", new[] { 1 }));

        Assert.Equal(QuestState.InProgress, _service.GetState("Hunt"));
        Assert.Equal(1, _service.FindActiveQuest("Hunt")!.GetObjectiveProgress(0));
    }

    [Fact]
    public void RestoreQuestRejectsBlankUnknownCompletedAndActiveQuests()
    {
        Assert.False(_service.RestoreQuest(string.Empty, new[] { 1 }));
        Assert.False(_service.RestoreQuest("Missing", new[] { 1 }));

        Assert.True(_service.RestoreCompletedQuest("Gather"));
        Assert.False(_service.RestoreQuest("Gather", new[] { 1 }));

        Assert.True(_service.RestoreQuest("Hunt", new[] { 1 }));
        Assert.False(_service.RestoreQuest("Hunt", new[] { 1 }));
        Assert.Single(_service.ActiveQuests);
    }

    [Fact]
    public void RestoreCompletedQuestRecordsTheQuestOnce()
    {
        Assert.False(_service.RestoreCompletedQuest(string.Empty));
        Assert.False(_service.RestoreCompletedQuest("Missing"));

        Assert.True(_service.RestoreCompletedQuest("hunt"));
        Assert.False(_service.RestoreCompletedQuest("Hunt"));

        Assert.Equal(QuestState.Completed, _service.GetState("Hunt"));
        Assert.Single(_service.CompletedQuestIds);
        Assert.False(_service.AcceptQuest("Hunt"));
    }

    [Fact]
    public void DisposeUnsubscribesFromBothEvents()
    {
        int player = CreatePlayer();

        Assert.True(_service.AcceptQuest("Hunt"));
        _service.Dispose();

        Assert.Equal(0, _events.SubscriberCount<EntityDiedEvent>());
        Assert.Equal(0, _events.SubscriberCount<ItemCollectedEvent>());

        _events.Publish(new EntityDiedEvent(CreateEnemy("DireWolf"), player));

        Assert.Empty(_service.ActiveQuests);
    }

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
        });

        return player;
    }

    private int CreateEnemy(string classId)
    {
        int enemy = _entities.CreateEntity();

        _entities.AddComponent(enemy, new StatsComponent(classId, DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 100f,
        });

        return enemy;
    }

    private static EnemyDefinition Enemy(string id, EnemyArchetype archetype)
    {
        return new EnemyDefinition
        {
            Id = id,
            Archetype = archetype,
            XPReward = 0,
        };
    }

    private static QuestDefinition Quest(string id, params QuestObjectiveDefinition[] objectives)
    {
        return new QuestDefinition
        {
            Id = id,
            TitleKey = "quest." + id + ".title",
            DescriptionKey = "quest." + id + ".description",
            Objectives = objectives,
            Rewards = new QuestRewardDefinition
            {
                XP = 100,
                ItemIds = new[] { "WolfFang" },
            },
        };
    }

    private static QuestObjectiveDefinition Objective(QuestObjectiveType type, string targetId, int requiredCount)
    {
        return new QuestObjectiveDefinition
        {
            Type = type,
            TargetId = targetId,
            RequiredCount = requiredCount,
        };
    }
}
