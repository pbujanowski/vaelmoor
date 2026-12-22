using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Tracks the per-run telemetry counters of the current campaign (T8.5): enemies slain, parries landed and play
/// time. Boss death publishes <see cref="BossDefeatedEvent"/> only (T11.6); <see cref="CampaignVictoryEvent"/> is
/// published once when a quest flagged <c>completesCampaign</c> is handed in with a confirmed branch, so the HUD and
/// the save service react through the event bus (AGENTS.md event-driven rule).
/// <para>
/// Runs as a system so the play-time counter advances with the world clock. The death handler reuses one ledger
/// list, so steady-state frames allocate nothing.
/// </para>
/// </summary>
public sealed class RunTelemetry : ISystem, IDisposable
{
    private const int InitialCountedCapacity = 8;

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<BossComponent> _bosses;
    private readonly QuestService? _quests;
    private readonly List<int> _countedDeaths = new(InitialCountedCapacity);
    private bool _victoryPublished;
    private bool _disposed;

    public RunTelemetry(EntityManager entities, EventBus events, QuestService? quests = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        _entities = entities;
        _events = events;
        _quests = quests;
        _players = entities.GetPool<PlayerTagComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _bosses = entities.GetPool<BossComponent>();

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        _events.Subscribe<HitDefendedEvent>(OnHitDefended);
        _events.Subscribe<QuestCompletedEvent>(OnQuestCompleted);
    }

    /// <summary>Number of non-player entities slain during this run.</summary>
    public int EnemiesSlain { get; private set; }

    /// <summary>Number of parries landed by the player during this run.</summary>
    public int ParriesLanded { get; private set; }

    /// <summary>Play time of this run in seconds.</summary>
    public float PlayTimeSeconds { get; private set; }

    /// <summary>Current Ashen Pilgrimage cycle; zero for the first run.</summary>
    public int NewGamePlusCycle { get; set; }

    /// <summary>True once <see cref="CampaignVictoryEvent"/> was published for this run.</summary>
    public bool HasVictory => _victoryPublished;

    /// <summary>Advances the play-time counter and forgets counted deaths that cleanup destroyed.</summary>
    public void Update(float dt)
    {
        if (float.IsFinite(dt) && dt > 0f)
        {
            PlayTimeSeconds += dt;
        }

        for (int i = _countedDeaths.Count - 1; i >= 0; i--)
        {
            if (_entities.IsAlive(_countedDeaths[i]))
            {
                continue;
            }

            int last = _countedDeaths.Count - 1;
            _countedDeaths[i] = _countedDeaths[last];
            _countedDeaths.RemoveAt(last);
        }
    }

    /// <summary>Clears the counters for a fresh run, for example when an Ashen Pilgrimage starts.</summary>
    public void ResetRun()
    {
        EnemiesSlain = 0;
        ParriesLanded = 0;
        PlayTimeSeconds = 0f;
        _victoryPublished = false;
        _countedDeaths.Clear();
    }

    /// <summary>Restores the counters from a save snapshot.</summary>
    public void Restore(int enemiesSlain, int parriesLanded, float playTimeSeconds)
    {
        EnemiesSlain = Math.Max(enemiesSlain, 0);
        ParriesLanded = Math.Max(parriesLanded, 0);
        PlayTimeSeconds = float.IsFinite(playTimeSeconds) && playTimeSeconds > 0f ? playTimeSeconds : 0f;
        _victoryPublished = false;
        _countedDeaths.Clear();
    }

    /// <summary>Publishes <see cref="CampaignVictoryEvent"/> once per run.</summary>
    public void PublishVictory()
    {
        if (_victoryPublished)
        {
            return;
        }

        _victoryPublished = true;
        _events.Publish(new CampaignVictoryEvent(NewGamePlusCycle, EnemiesSlain, ParriesLanded, PlayTimeSeconds));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _events.Unsubscribe<HitDefendedEvent>(OnHitDefended);
        _events.Unsubscribe<QuestCompletedEvent>(OnQuestCompleted);
        _countedDeaths.Clear();
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        int dead = evt.EntityId;

        if (!_entities.IsAlive(dead)
            || _players.Contains(dead)
            || !_stats.Contains(dead)
            || _countedDeaths.Contains(dead))
        {
            return;
        }

        _countedDeaths.Add(dead);
        EnemiesSlain++;

        if (_bosses.Contains(dead))
        {
            // Boss death is only a world event (T11.6); the campaign ends through the quest turn-in path.
            _events.Publish(new BossDefeatedEvent(dead, evt.KillerId));
        }
    }

    private void OnHitDefended(HitDefendedEvent evt)
    {
        if (evt.Outcome == DefenseOutcome.Parried)
        {
            ParriesLanded++;
        }
    }

    private void OnQuestCompleted(QuestCompletedEvent evt)
    {
        bool completesCampaign;
        bool requiresBranch;

        if (_quests is not null)
        {
            if (!_quests.TryGetDefinition(evt.QuestId, out QuestDefinition definition))
            {
                return;
            }

            completesCampaign = definition.CompletesCampaign;
            requiresBranch = definition.Branches.Count > 0;
        }
        else
        {
            completesCampaign = string.Equals(evt.QuestId, "HeartOfTheMire", StringComparison.OrdinalIgnoreCase);
            requiresBranch = true;
        }

        if (completesCampaign && (!requiresBranch || evt.BranchConfirmed))
        {
            PublishVictory();
        }
    }
}
