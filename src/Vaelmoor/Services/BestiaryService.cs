using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Tracks bestiary knowledge points per enemy archetype and unlocks the three knowledge tiers (T8.4).
/// Kills are counted from <see cref="EntityDiedEvent"/>, corpse clues and lore altars through
/// <see cref="Inspect"/>, so the service owns no direct reference to combat or world-prop systems.
/// </summary>
public sealed class BestiaryService : IDisposable
{
    public const int Tier1Threshold = 1;
    public const int Tier2Threshold = 5;
    public const int Tier3Threshold = 12;

    public const int CorpseClueKnowledgeAward = 3;

    private readonly EntityManager _entities;
    private readonly EventBus? _events;
    private readonly IReadOnlyDictionary<string, BestiaryDefinition> _bestiary;
    private readonly Dictionary<string, int> _knowledge;
    private bool _disposed;

    public BestiaryService(EntityManager entities, EventBus? events = null)
        : this(entities, events, LoadBestiarySafe())
    {
    }

    public BestiaryService(
        EntityManager entities,
        IReadOnlyDictionary<string, BestiaryDefinition> bestiary)
        : this(entities, null, bestiary)
    {
    }

    public BestiaryService(
        EntityManager entities,
        EventBus? events,
        IReadOnlyDictionary<string, BestiaryDefinition> bestiary)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(bestiary);

        _entities = entities;
        _events = events;
        _bestiary = bestiary;
        _knowledge = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (_events is not null)
        {
            _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        }
    }

    /// <summary>Knowledge points captured per archetype id; live view of the tracked values.</summary>
    public IReadOnlyDictionary<string, int> Knowledge => _knowledge;

    public IReadOnlyDictionary<string, BestiaryDefinition> Bestiary => _bestiary;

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
        if (!_entities.IsAlive(entityId) || _entities.GetPool<PlayerTagComponent>().Contains(entityId))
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

    private static IReadOnlyDictionary<string, BestiaryDefinition> LoadBestiarySafe()
    {
        try
        {
            return BestiaryLoader.LoadBestiary();
        }
        catch
        {
            return new Dictionary<string, BestiaryDefinition>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
