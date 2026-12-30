using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Tracks bestiary knowledge points per enemy archetype, unlocks the three knowledge tiers (T8.4) and the
/// consolidated per-zone completion boons plus the global epilogue (T22.4). Kills are counted from
/// <see cref="EntityDiedEvent"/>, corpse clues and lore altars through <see cref="Inspect"/>, so the service owns
/// no direct reference to combat or world-prop systems.
/// </summary>
public sealed class BestiaryService : IDisposable
{
    public const int Tier1Threshold = 1;
    public const int Tier2Threshold = 5;
    public const int Tier3Threshold = 12;
    public const int CompletionTier = 3;

    public const int CorpseClueKnowledgeAward = 3;

    private readonly EntityManager _entities;
    private readonly EventBus? _events;
    private readonly IReadOnlyDictionary<string, BestiaryDefinition> _bestiary;
    private readonly IReadOnlyList<BestiaryZoneRewardDefinition> _zoneRewards;
    private readonly Dictionary<string, BestiaryZoneRewardDefinition> _zoneRewardByZone;
    private readonly Dictionary<string, int> _knowledge;
    private readonly HashSet<string> _unlockedBoonIds;
    private bool _disposed;

    public BestiaryService(EntityManager entities, EventBus? events = null)
        : this(entities, events, LoadCatalogSafe())
    {
    }

    public BestiaryService(
        EntityManager entities,
        IReadOnlyDictionary<string, BestiaryDefinition> bestiary)
        : this(entities, null, WrapLegacyCatalog(bestiary))
    {
    }

    public BestiaryService(
        EntityManager entities,
        EventBus? events,
        IReadOnlyDictionary<string, BestiaryDefinition> bestiary)
        : this(entities, events, WrapLegacyCatalog(bestiary))
    {
    }

    public BestiaryService(
        EntityManager entities,
        EventBus? events,
        BestiaryCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(catalog.Entries);

        _entities = entities;
        _events = events;
        _bestiary = catalog.Entries;
        _zoneRewards = catalog.ZoneRewards;
        _zoneRewardByZone = new Dictionary<string, BestiaryZoneRewardDefinition>(StringComparer.OrdinalIgnoreCase);
        _knowledge = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _unlockedBoonIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < _zoneRewards.Count; i++)
        {
            BestiaryZoneRewardDefinition reward = _zoneRewards[i];

            if (!string.IsNullOrWhiteSpace(reward.ZoneId))
            {
                _zoneRewardByZone[reward.ZoneId.Trim()] = reward;
            }
        }

        EpilogueTitleKey = string.IsNullOrWhiteSpace(catalog.EpilogueTitleKey)
            ? BestiaryLoader.DefaultEpilogueTitleKey
            : catalog.EpilogueTitleKey.Trim();
        EpilogueTextKey = string.IsNullOrWhiteSpace(catalog.EpilogueTextKey)
            ? BestiaryLoader.DefaultEpilogueTextKey
            : catalog.EpilogueTextKey.Trim();

        if (_events is not null)
        {
            _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        }
    }

    /// <summary>Knowledge points captured per archetype id; live view of the tracked values.</summary>
    public IReadOnlyDictionary<string, int> Knowledge => _knowledge;

    public IReadOnlyDictionary<string, BestiaryDefinition> Bestiary => _bestiary;

    /// <summary>Ordered per-zone completion reward definitions from <c>bestiary.json</c>.</summary>
    public IReadOnlyList<BestiaryZoneRewardDefinition> ZoneRewards => _zoneRewards;

    /// <summary>Localization key of the global bestiary-completion epilogue title (T22.4).</summary>
    public string EpilogueTitleKey { get; }

    /// <summary>Localization key of the global bestiary-completion epilogue body (T22.4).</summary>
    public string EpilogueTextKey { get; }

    /// <summary>Number of zone boons unlocked in this save.</summary>
    public int UnlockedZoneRewardCount => _unlockedBoonIds.Count;

    /// <summary>True once every zone reward boon is unlocked (global bestiary completion, T22.4).</summary>
    public bool IsEpilogueUnlocked => _zoneRewards.Count > 0 && _unlockedBoonIds.Count >= _zoneRewards.Count;

    public int GetKnowledge(string archetypeId) => GetKnowledgePoints(archetypeId);

    public int GetKnowledgePoints(string archetypeId)
    {
        if (string.IsNullOrWhiteSpace(archetypeId))
        {
            return 0;
        }

        return _knowledge.TryGetValue(archetypeId.Trim(), out int value) ? value : 0;
    }

    public int GetTier(string archetypeId)
    {
        int points = GetKnowledgePoints(archetypeId);

        if (points >= Tier3Threshold)
        {
            return 3;
        }

        if (points >= Tier2Threshold)
        {
            return 2;
        }

        return points >= Tier1Threshold ? 1 : 0;
    }

    public bool IsTierUnlocked(string archetypeId, int tier)
    {
        return GetTier(archetypeId) >= tier;
    }

    public BestiaryDefinition? GetEntry(string archetypeId)
    {
        if (string.IsNullOrWhiteSpace(archetypeId))
        {
            return null;
        }

        _bestiary.TryGetValue(archetypeId.Trim(), out BestiaryDefinition? definition);
        return definition;
    }

    public bool TryGetZoneReward(string? zoneId, out BestiaryZoneRewardDefinition reward)
    {
        reward = null!;

        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return false;
        }

        return _zoneRewardByZone.TryGetValue(zoneId.Trim(), out reward!);
    }

    /// <summary>Returns the zone reward that uses the given archetype id as a completion requirement.</summary>
    public BestiaryZoneRewardDefinition? GetZoneRewardForArchetype(string? archetypeId)
    {
        if (string.IsNullOrWhiteSpace(archetypeId))
        {
            return null;
        }

        string key = archetypeId.Trim();

        for (int i = 0; i < _zoneRewards.Count; i++)
        {
            BestiaryZoneRewardDefinition reward = _zoneRewards[i];
            IReadOnlyList<string> ids = reward.ArchetypeIds;

            for (int j = 0; j < ids.Count; j++)
            {
                if (string.Equals(ids[j], key, StringComparison.OrdinalIgnoreCase))
                {
                    return reward;
                }
            }
        }

        return null;
    }

    public bool IsZoneRewardUnlocked(string? zoneId)
    {
        return TryGetZoneReward(zoneId, out BestiaryZoneRewardDefinition reward)
            && _unlockedBoonIds.Contains(reward.BoonId);
    }

    public bool IsBoonUnlocked(string? boonId)
    {
        return !string.IsNullOrWhiteSpace(boonId) && _unlockedBoonIds.Contains(boonId.Trim());
    }

    /// <summary>Number of archetypes of the zone that already reached full mastery (tier 3).</summary>
    public int GetZoneMasteredCount(string? zoneId)
    {
        if (!TryGetZoneReward(zoneId, out BestiaryZoneRewardDefinition reward))
        {
            return 0;
        }

        int mastered = 0;
        IReadOnlyList<string> ids = reward.ArchetypeIds;

        for (int i = 0; i < ids.Count; i++)
        {
            if (GetTier(ids[i]) >= CompletionTier)
            {
                mastered++;
            }
        }

        return mastered;
    }

    public int GetZoneArchetypeCount(string? zoneId)
    {
        return TryGetZoneReward(zoneId, out BestiaryZoneRewardDefinition reward) ? reward.ArchetypeIds.Count : 0;
    }

    public float GetZoneDryLanternDreadMultiplier(string? zoneId)
    {
        return TryGetActiveReward(zoneId, out BestiaryZoneRewardDefinition reward)
            ? reward.DryLanternDreadMultiplier
            : 1f;
    }

    public float GetZoneDreadRiseMultiplier(string? zoneId)
    {
        return TryGetActiveReward(zoneId, out BestiaryZoneRewardDefinition reward)
            ? reward.DreadRiseMultiplier
            : 1f;
    }

    public float GetZoneLanternFuelEfficiencyMultiplier(string? zoneId)
    {
        return TryGetActiveReward(zoneId, out BestiaryZoneRewardDefinition reward)
            ? reward.LanternFuelEfficiencyMultiplier
            : 1f;
    }

    public float GetZoneLanternDreadDecayMultiplier(string? zoneId)
    {
        return TryGetActiveReward(zoneId, out BestiaryZoneRewardDefinition reward)
            ? reward.LanternDreadDecayMultiplier
            : 1f;
    }

    public float GetZoneMonsterDamageMultiplier(string? zoneId)
    {
        return TryGetActiveReward(zoneId, out BestiaryZoneRewardDefinition reward)
            ? reward.MonsterDamageMultiplier
            : 1f;
    }

    public void AwardKnowledge(string archetypeId, int points)
    {
        AddKnowledge(archetypeId, points);
    }

    public void AddKnowledge(string archetypeId, int points)
    {
        if (string.IsNullOrWhiteSpace(archetypeId) || points <= 0)
        {
            return;
        }

        string key = archetypeId.Trim();
        _knowledge.TryGetValue(key, out int current);
        _knowledge[key] = current + points;
        EvaluateZoneRewards();
    }

    /// <summary>Records one kill of the given enemy id (the enemy id is also its bestiary id).</summary>
    public void RecordKill(string enemyId)
    {
        if (string.IsNullOrWhiteSpace(enemyId))
        {
            return;
        }

        AddKnowledge(enemyId, 1);
    }

    /// <summary>Records one kill of the entity when it carries an enemy <see cref="StatsComponent.ClassId"/>.</summary>
    public void RecordKill(int entityId)
    {
        if (!_entities.IsAlive(entityId)
            || _entities.GetPool<PlayerTagComponent>().Contains(entityId)
            || _entities.GetPool<TrainingEnemyComponent>().Contains(entityId))
        {
            return;
        }

        if (_entities.GetPool<StatsComponent>().TryGet(entityId, out StatsComponent stats)
            && !string.IsNullOrWhiteSpace(stats.ClassId))
        {
            RecordKill(stats.ClassId);
        }
    }

    /// <summary>Inspects a corpse clue or lore altar: awards the fixed clue knowledge to the linked archetype.</summary>
    public void Inspect(string archetypeId)
    {
        AwardKnowledge(archetypeId, CorpseClueKnowledgeAward);
    }

    public void RestoreKnowledge(IDictionary<string, int>? knowledge)
    {
        _knowledge.Clear();
        _unlockedBoonIds.Clear();

        if (knowledge is null)
        {
            return;
        }

        foreach (KeyValuePair<string, int> pair in knowledge)
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && pair.Value > 0)
            {
                _knowledge[pair.Key.Trim()] = pair.Value;
            }
        }
    }

    public void CaptureKnowledge(Dictionary<string, int> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        destination.Clear();

        foreach (KeyValuePair<string, int> pair in _knowledge)
        {
            destination[pair.Key] = pair.Value;
        }
    }

    /// <summary>Restores unlocked zone boon ids from a save; unknown or duplicate ids are ignored.</summary>
    public void RestoreUnlockedBoons(IReadOnlyList<string>? boonIds)
    {
        _unlockedBoonIds.Clear();

        if (boonIds is null)
        {
            return;
        }

        for (int i = 0; i < boonIds.Count; i++)
        {
            string boonId = boonIds[i];

            if (string.IsNullOrWhiteSpace(boonId))
            {
                continue;
            }

            BestiaryZoneRewardDefinition? canonical = FindRewardByBoonId(boonId);

            if (canonical is not null)
            {
                _unlockedBoonIds.Add(canonical.BoonId);
            }
        }
    }

    /// <summary>Writes unlocked boon ids in data order for a deterministic save snapshot.</summary>
    public void CaptureUnlockedBoons(List<string> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        destination.Clear();

        for (int i = 0; i < _zoneRewards.Count; i++)
        {
            BestiaryZoneRewardDefinition reward = _zoneRewards[i];

            if (_unlockedBoonIds.Contains(reward.BoonId))
            {
                destination.Add(reward.BoonId);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _events?.Unsubscribe<EntityDiedEvent>(OnEntityDied);
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        RecordKill(evt.EntityId);
    }

    private bool TryGetActiveReward(string? zoneId, out BestiaryZoneRewardDefinition reward)
    {
        if (TryGetZoneReward(zoneId, out reward) && _unlockedBoonIds.Contains(reward.BoonId))
        {
            return true;
        }

        reward = null!;
        return false;
    }

    private BestiaryZoneRewardDefinition? FindRewardByBoonId(string boonId)
    {
        string key = boonId.Trim();

        for (int i = 0; i < _zoneRewards.Count; i++)
        {
            if (string.Equals(_zoneRewards[i].BoonId, key, StringComparison.OrdinalIgnoreCase))
            {
                return _zoneRewards[i];
            }
        }

        return null;
    }

    private void EvaluateZoneRewards()
    {
        if (_zoneRewards.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _zoneRewards.Count; i++)
        {
            BestiaryZoneRewardDefinition reward = _zoneRewards[i];

            if (_unlockedBoonIds.Contains(reward.BoonId))
            {
                continue;
            }

            bool complete = true;
            IReadOnlyList<string> ids = reward.ArchetypeIds;

            for (int j = 0; j < ids.Count; j++)
            {
                if (GetTier(ids[j]) < CompletionTier)
                {
                    complete = false;
                    break;
                }
            }

            if (!complete)
            {
                continue;
            }

            _unlockedBoonIds.Add(reward.BoonId);
            bool allComplete = _unlockedBoonIds.Count >= _zoneRewards.Count;
            _events?.Publish(new BestiaryBoonUnlockedEvent(reward.ZoneId, reward.BoonId, allComplete));
        }
    }

    private static BestiaryCatalog WrapLegacyCatalog(IReadOnlyDictionary<string, BestiaryDefinition> bestiary)
    {
        ArgumentNullException.ThrowIfNull(bestiary);

        return new BestiaryCatalog
        {
            Entries = bestiary,
        };
    }

    private static BestiaryCatalog LoadCatalogSafe()
    {
        try
        {
            return BestiaryLoader.LoadCatalog();
        }
        catch
        {
            return new BestiaryCatalog();
        }
    }
}
