using System.Globalization;
using System.Text;

using Vaelmoor.Components;
using Vaelmoor.Models;

namespace Vaelmoor.Services;

/// <summary>
/// Tracks the per-run telemetry counters of the current campaign (T8.5, T11.7): enemies slain, parries landed,
/// play time, damage dealt and taken, healing, item uses, lantern fuel consumed, deaths, boss attempts, zone times,
/// quests accepted and completed, quest branches resolved, gold earned and spent and the highest Dread reached.
/// Boss death publishes <see cref="BossDefeatedEvent"/> only (T11.6); <see cref="CampaignVictoryEvent"/> is
/// published once when a quest flagged <c>completesCampaign</c> is handed in with a confirmed branch, so the HUD and
/// the save service react through the event bus (AGENTS.md event-driven rule).
/// <para>
/// Runs as a system so play time, zone time, gold, lantern fuel and Dread advance with the world clock. The death
/// handler reuses one ledger list and the update loop reuses its record lists, so steady-state frames allocate
/// nothing.
/// </para>
/// </summary>
public sealed class RunTelemetry : ISystem, IDisposable
{
    private const int InitialCountedCapacity = 8;

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<BossComponent> _bosses;
    private readonly QuestService? _quests;
    private readonly List<int> _countedDeaths = new(InitialCountedCapacity);
    private readonly List<ZoneTimeRecord> _zoneTimes = new(4);
    private readonly List<EnemyKillCount> _killsByEnemy = new(4);
    private readonly List<PlayerResourceRecord> _resources = new(1);
    private string _currentZoneId = string.Empty;
    private int _currentZoneIndex = -1;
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
        _inventories = entities.GetPool<InventoryComponent>();
        _bosses = entities.GetPool<BossComponent>();

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        _events.Subscribe<HitDefendedEvent>(OnHitDefended);
        _events.Subscribe<QuestCompletedEvent>(OnQuestCompleted);
        _events.Subscribe<QuestAcceptedEvent>(OnQuestAccepted);
        _events.Subscribe<PlayerDiedEvent>(OnPlayerDied);
        _events.Subscribe<DamageDealtEvent>(OnDamageDealt);
        _events.Subscribe<ConsumableUsedEvent>(OnConsumableUsed);
        _events.Subscribe<ZoneChangedEvent>(OnZoneChanged);
    }

    /// <summary>Number of non-player entities slain during this run.</summary>
    public int EnemiesSlain { get; private set; }

    /// <summary>Number of parries landed by the player during this run.</summary>
    public int ParriesLanded { get; private set; }

    /// <summary>Play time of this run in seconds.</summary>
    public float PlayTimeSeconds { get; private set; }

    /// <summary>Damage dealt by the player during this run.</summary>
    public float DamageDealt { get; private set; }

    /// <summary>Damage taken by the player during this run.</summary>
    public float DamageTaken { get; private set; }

    /// <summary>Health restored by consumables during this run.</summary>
    public float HealingDone { get; private set; }

    /// <summary>Consumables used during this run.</summary>
    public int ItemUses { get; private set; }

    /// <summary>Lantern fuel burned during this run.</summary>
    public float LanternFuelConsumed { get; private set; }

    /// <summary>Player deaths during this run.</summary>
    public int Deaths { get; private set; }

    /// <summary>Boss fight attempts during this run.</summary>
    public int BossAttempts { get; private set; }

    /// <summary>Quests accepted during this run.</summary>
    public int QuestsAccepted { get; private set; }

    /// <summary>Quests completed during this run.</summary>
    public int QuestsCompleted { get; private set; }

    /// <summary>Quest branches resolved during this run.</summary>
    public int QuestBranchesResolved { get; private set; }

    /// <summary>Gold earned during this run.</summary>
    public int GoldEarned { get; private set; }

    /// <summary>Gold spent during this run.</summary>
    public int GoldSpent { get; private set; }

    /// <summary>Highest Dread reached by the player during this run.</summary>
    public float HighestDread { get; private set; }

    /// <summary>Zone ids seen during this run, in visit order.</summary>
    public int TrackedZoneCount => _zoneTimes.Count;

    /// <summary>Last zone id visited during this run, or empty when no zone was entered (T26.5).</summary>
    public string ZoneReached => _zoneTimes.Count > 0 ? _zoneTimes[_zoneTimes.Count - 1].ZoneId : string.Empty;

    /// <summary>Kills grouped by enemy archetype id for this run (T26.5).</summary>
    public IReadOnlyList<EnemyKillCount> KillsByEnemy => _killsByEnemy;

    /// <summary>Current Ashen Pilgrimage cycle; zero for the first run.</summary>
    public int NewGamePlusCycle { get; set; }

    /// <summary>True once <see cref="CampaignVictoryEvent"/> was published for this run.</summary>
    public bool HasVictory => _victoryPublished;

    /// <summary>Seconds spent in <paramref name="zoneId"/> during this run; zero when the zone was not visited.</summary>
    public float GetZoneTime(string zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return 0f;
        }

        for (int i = 0; i < _zoneTimes.Count; i++)
        {
            if (string.Equals(_zoneTimes[i].ZoneId, zoneId, StringComparison.OrdinalIgnoreCase))
            {
                return _zoneTimes[i].Seconds;
            }
        }

        return 0f;
    }

    /// <summary>Copies the per-zone seconds into <paramref name="destination"/> for a save snapshot (T11.7).</summary>
    public void CopyZoneTimes(IDictionary<string, float> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();

        for (int i = 0; i < _zoneTimes.Count; i++)
        {
            destination[_zoneTimes[i].ZoneId] = _zoneTimes[i].Seconds;
        }
    }

    /// <summary>Advances play time, zone time, gold, lantern fuel and Dread, and forgets counted deaths that cleanup destroyed.</summary>
    public void Update(float dt)
    {
        bool validDt = float.IsFinite(dt) && dt > 0f;

        if (validDt)
        {
            PlayTimeSeconds += dt;

            if (_currentZoneIndex >= 0 && _currentZoneIndex < _zoneTimes.Count)
            {
                _zoneTimes[_currentZoneIndex].Seconds += dt;
            }
        }

        SyncPlayerResources();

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
        DamageDealt = 0f;
        DamageTaken = 0f;
        HealingDone = 0f;
        ItemUses = 0;
        LanternFuelConsumed = 0f;
        Deaths = 0;
        BossAttempts = 0;
        QuestsAccepted = 0;
        QuestsCompleted = 0;
        QuestBranchesResolved = 0;
        GoldEarned = 0;
        GoldSpent = 0;
        HighestDread = 0f;
        _zoneTimes.Clear();
        _killsByEnemy.Clear();
        _resources.Clear();
        _currentZoneId = string.Empty;
        _currentZoneIndex = -1;
        _victoryPublished = false;
        _countedDeaths.Clear();
    }

    /// <summary>Restores the counters from a save snapshot. Omitted arguments default to zero.</summary>
    public void Restore(
        int enemiesSlain,
        int parriesLanded,
        float playTimeSeconds,
        float damageDealt = 0f,
        float damageTaken = 0f,
        float healingDone = 0f,
        int itemUses = 0,
        float lanternFuelConsumed = 0f,
        int deaths = 0,
        int bossAttempts = 0,
        int questsAccepted = 0,
        int questsCompleted = 0,
        int questBranchesResolved = 0,
        int goldEarned = 0,
        int goldSpent = 0,
        float highestDread = 0f,
        IReadOnlyDictionary<string, float>? zoneTimeSeconds = null)
    {
        EnemiesSlain = Math.Max(enemiesSlain, 0);
        ParriesLanded = Math.Max(parriesLanded, 0);
        PlayTimeSeconds = SanitizeNonNegative(playTimeSeconds);
        DamageDealt = SanitizeNonNegative(damageDealt);
        DamageTaken = SanitizeNonNegative(damageTaken);
        HealingDone = SanitizeNonNegative(healingDone);
        ItemUses = Math.Max(itemUses, 0);
        LanternFuelConsumed = SanitizeNonNegative(lanternFuelConsumed);
        Deaths = Math.Max(deaths, 0);
        BossAttempts = Math.Max(bossAttempts, 0);
        QuestsAccepted = Math.Max(questsAccepted, 0);
        QuestsCompleted = Math.Max(questsCompleted, 0);
        QuestBranchesResolved = Math.Max(questBranchesResolved, 0);
        GoldEarned = Math.Max(goldEarned, 0);
        GoldSpent = Math.Max(goldSpent, 0);
        HighestDread = Math.Clamp(SanitizeNonNegative(highestDread), 0f, StatsComponent.MaxDread);

        _zoneTimes.Clear();
        _currentZoneIndex = -1;

        if (zoneTimeSeconds is not null)
        {
            foreach (KeyValuePair<string, float> pair in zoneTimeSeconds)
            {
                if (string.IsNullOrWhiteSpace(pair.Key))
                {
                    continue;
                }

                _zoneTimes.Add(new ZoneTimeRecord(pair.Key, SanitizeNonNegative(pair.Value)));
            }
        }

        _killsByEnemy.Clear();
        _resources.Clear();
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
        int branches = _quests is not null
            ? Math.Max(_quests.ResolvedBranches.Count, QuestBranchesResolved)
            : QuestBranchesResolved;

        _events.Publish(new CampaignVictoryEvent(
            NewGamePlusCycle,
            EnemiesSlain,
            ParriesLanded,
            PlayTimeSeconds,
            Deaths,
            DamageTaken,
            branches,
            BuildZoneTimeSummary()));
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
        _events.Unsubscribe<QuestAcceptedEvent>(OnQuestAccepted);
        _events.Unsubscribe<PlayerDiedEvent>(OnPlayerDied);
        _events.Unsubscribe<DamageDealtEvent>(OnDamageDealt);
        _events.Unsubscribe<ConsumableUsedEvent>(OnConsumableUsed);
        _events.Unsubscribe<ZoneChangedEvent>(OnZoneChanged);
        _countedDeaths.Clear();
        _zoneTimes.Clear();
        _killsByEnemy.Clear();
        _resources.Clear();
    }

    private static float SanitizeNonNegative(float value)
    {
        return float.IsFinite(value) && value > 0f ? value : 0f;
    }

    private void SyncPlayerResources()
    {
        ReadOnlySpan<int> players = _players.Entities;

        for (int i = _resources.Count - 1; i >= 0; i--)
        {
            if (!_entities.IsAlive(_resources[i].EntityId))
            {
                _resources.RemoveAt(i);
            }
        }

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_stats.Contains(player))
            {
                continue;
            }

            PlayerResourceRecord? record = FindResource(player);

            if (record is null)
            {
                _resources.Add(new PlayerResourceRecord(player));
                record = _resources[_resources.Count - 1];
            }

            ref readonly StatsComponent stats = ref _stats.Get(player);
            float dread = SanitizeNonNegative(stats.CurrentDread);

            if (dread > HighestDread)
            {
                HighestDread = Math.Clamp(dread, 0f, StatsComponent.MaxDread);
            }

            float fuel = SanitizeNonNegative(stats.LanternFuel);

            if (record.Initialized && fuel < record.LanternFuel)
            {
                LanternFuelConsumed += record.LanternFuel - fuel;
            }

            record.LanternFuel = fuel;

            int gold = _inventories.TryGet(player, out InventoryComponent inventory) ? Math.Max(inventory.Gold, 0) : 0;

            if (record.Initialized)
            {
                int delta = gold - record.Gold;

                if (delta > 0)
                {
                    GoldEarned = AddClamped(GoldEarned, delta);
                }
                else if (delta < 0)
                {
                    GoldSpent = AddClamped(GoldSpent, -delta);
                }
            }

            record.Gold = gold;
            record.Initialized = true;
        }
    }

    private PlayerResourceRecord? FindResource(int player)
    {
        for (int i = 0; i < _resources.Count; i++)
        {
            if (_resources[i].EntityId == player)
            {
                return _resources[i];
            }
        }

        return null;
    }

    private static int AddClamped(int total, int delta)
    {
        return delta > int.MaxValue - total ? int.MaxValue : total + delta;
    }

    private string BuildZoneTimeSummary()
    {
        if (_zoneTimes.Count == 0)
        {
            return string.Empty;
        }

        StringBuilder builder = new();

        for (int i = 0; i < _zoneTimes.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            ZoneTimeRecord record = _zoneTimes[i];
            int total = (int)MathF.Floor(MathF.Max(record.Seconds, 0f));
            builder.Append(record.ZoneId);
            builder.Append(' ');
            builder.Append((total / 60).ToString("00", CultureInfo.InvariantCulture));
            builder.Append(':');
            builder.Append((total % 60).ToString("00", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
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
        string enemyId = _stats.TryGet(dead, out StatsComponent deadStats) && !string.IsNullOrWhiteSpace(deadStats.ClassId)
            ? deadStats.ClassId
            : "Unknown";
        RecordKill(enemyId);

        if (_bosses.Contains(dead))
        {
            BossAttempts++;
            // Boss death is only a world event (T11.6); the campaign ends through the quest turn-in path.
            _events.Publish(new BossDefeatedEvent(dead, evt.KillerId));
        }
    }

    private void RecordKill(string enemyId)
    {
        for (int i = 0; i < _killsByEnemy.Count; i++)
        {
            if (string.Equals(_killsByEnemy[i].EnemyId, enemyId, StringComparison.OrdinalIgnoreCase))
            {
                _killsByEnemy[i].Count++;
                return;
            }
        }

        _killsByEnemy.Add(new EnemyKillCount(enemyId) { Count = 1 });
    }

    private void OnHitDefended(HitDefendedEvent evt)
    {
        if (evt.Outcome == DefenseOutcome.Parried)
        {
            ParriesLanded++;
        }
    }

    private void OnDamageDealt(DamageDealtEvent evt)
    {
        if (!float.IsFinite(evt.Amount) || evt.Amount <= 0f)
        {
            return;
        }

        if (_players.Contains(evt.TargetId))
        {
            DamageTaken += evt.Amount;
        }
        else if (_players.Contains(evt.SourceId))
        {
            DamageDealt += evt.Amount;
        }
    }

    private void OnConsumableUsed(ConsumableUsedEvent evt)
    {
        ItemUses++;

        if (float.IsFinite(evt.HealthRestored) && evt.HealthRestored > 0f)
        {
            HealingDone += evt.HealthRestored;
        }
    }

    private void OnPlayerDied(PlayerDiedEvent evt)
    {
        Deaths++;

        if (HasLivingBoss())
        {
            BossAttempts++;
        }
    }

    private void OnQuestAccepted(QuestAcceptedEvent evt)
    {
        QuestsAccepted++;
    }

    private void OnZoneChanged(ZoneChangedEvent evt)
    {
        string zoneId = evt.ZoneId;

        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return;
        }

        _currentZoneId = zoneId;

        for (int i = 0; i < _zoneTimes.Count; i++)
        {
            if (string.Equals(_zoneTimes[i].ZoneId, zoneId, StringComparison.OrdinalIgnoreCase))
            {
                _currentZoneIndex = i;
                return;
            }
        }

        _zoneTimes.Add(new ZoneTimeRecord(zoneId, 0f));
        _currentZoneIndex = _zoneTimes.Count - 1;
    }

    private bool HasLivingBoss()
    {
        ReadOnlySpan<int> bosses = _bosses.Entities;

        for (int i = 0; i < bosses.Length; i++)
        {
            if (_entities.IsAlive(bosses[i]) && (!_stats.Contains(bosses[i]) || _stats.Get(bosses[i]).CurrentHealth > 0f))
            {
                return true;
            }
        }

        return false;
    }

    private void OnQuestCompleted(QuestCompletedEvent evt)
    {
        QuestsCompleted++;

        if (evt.BranchConfirmed)
        {
            QuestBranchesResolved++;
        }

        // The victory screen waits for every campaign quest, so the finale ending is chosen first (T19.3).
        if (_quests is not null)
        {
            if (_quests.IsCampaignFinaleComplete)
            {
                PublishVictory();
            }

            return;
        }

        bool completesCampaign = string.Equals(evt.QuestId, "HeartOfTheMire", StringComparison.OrdinalIgnoreCase);
        bool requiresBranch = true;

        if (completesCampaign && (!requiresBranch || evt.BranchConfirmed))
        {
            PublishVictory();
        }
    }

    private sealed class ZoneTimeRecord
    {
        public ZoneTimeRecord(string zoneId, float seconds)
        {
            ZoneId = zoneId;
            Seconds = seconds;
        }

        public string ZoneId { get; }

        public float Seconds { get; set; }
    }

    private sealed class PlayerResourceRecord
    {
        public PlayerResourceRecord(int entityId)
        {
            EntityId = entityId;
        }

        public int EntityId { get; }

        public int Gold { get; set; }

        public float LanternFuel { get; set; }

        public bool Initialized { get; set; }
    }
}
