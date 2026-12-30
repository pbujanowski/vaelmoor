using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>
/// Owns the active authored ecology shift of every zone (T23.1).
/// <para>
/// Shifts are evaluated only when a zone loads, never per frame. The service listens to
/// <see cref="EntityDiedEvent"/> to count faction kills, reads the existing per-boss
/// <c>boss_defeated.&lt;EnemyId&gt;</c> world flags for clear-zone rules and derives run-seed rolls from a stable hash of
/// the zone id and run seed, so the same run always chooses the same ecology. Active states are copied to and from
/// <see cref="Models.SaveData"/> by <see cref="SaveService"/> and cleared on a new run.
/// </para>
/// </summary>
public sealed class ZoneEcologyService : IDisposable
{
    private readonly EntityManager? _entities;
    private readonly IReadOnlyDictionary<string, ZoneDefinition> _zones;
    private readonly QuestService? _quests;
    private readonly EventBus? _events;
    private readonly HashSet<string> _shiftedZones = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<EnemyArchetype, int> _factionKills = new();
    private bool _disposed;

    public ZoneEcologyService(
        EntityManager? entities,
        IReadOnlyDictionary<string, ZoneDefinition> zones,
        EventBus? events = null,
        QuestService? quests = null)
    {
        ArgumentNullException.ThrowIfNull(zones);

        _entities = entities;
        _zones = zones;
        _events = events;
        _quests = quests;

        if (_events is not null)
        {
            _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        }
    }

    /// <summary>Deterministic run seed used by <see cref="ZoneEcologyTransitionKind.RunSeedRoll"/> rules.</summary>
    public int RunSeed { get; set; }

    /// <summary>True when the authored ecology shift of <paramref name="zoneId"/> is active.</summary>
    public bool IsShiftActive(string? zoneId)
    {
        return !string.IsNullOrWhiteSpace(zoneId) && _shiftedZones.Contains(zoneId.Trim());
    }

    /// <summary>Faction kills counted during the current run for an enemy archetype.</summary>
    public int GetFactionKills(EnemyArchetype faction)
    {
        return _factionKills.TryGetValue(faction, out int count) ? count : 0;
    }

    /// <summary>Records one kill of an enemy archetype for the current run.</summary>
    public void RecordFactionKill(EnemyArchetype faction)
    {
        _factionKills.TryGetValue(faction, out int count);
        _factionKills[faction] = count + 1;
    }

    /// <summary>
    /// Evaluates the transition rule of <paramref name="zoneId"/> and activates its shift when the rule is met.
    /// Already active shifts stay active; unknown zones and zones without ecology are ignored.
    /// </summary>
    public void EvaluateZone(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return;
        }

        if (!_zones.TryGetValue(zoneId, out ZoneDefinition? zone))
        {
            return;
        }

        EvaluateZone(zone);
    }

    /// <summary>Evaluates the transition rule of <paramref name="zone"/> and activates its shift when met.</summary>
    public void EvaluateZone(ZoneDefinition zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (zone.Ecology is null || _shiftedZones.Contains(zone.Id))
        {
            return;
        }

        if (!IsTransitionMet(zone, zone.Ecology.Shift.TransitionRule))
        {
            return;
        }

        _shiftedZones.Add(zone.Id);
    }

    /// <summary>Forces the shift of <paramref name="zoneId"/> on or off (used by tests and save restore).</summary>
    public void SetShiftActive(string? zoneId, bool active)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return;
        }

        string key = zoneId.Trim();

        if (!active)
        {
            _shiftedZones.Remove(key);
            return;
        }

        if (_zones.TryGetValue(key, out ZoneDefinition? zone) && zone.Ecology is not null)
        {
            _shiftedZones.Add(zone.Id);
        }
    }

    /// <summary>Stable 0..99 roll of one zone for a run seed.</summary>
    public static int GetRunSeedRoll(string zoneId, int runSeed)
    {
        string key = zoneId ?? string.Empty;
        uint hash = 2166136261u;

        for (int i = 0; i < key.Length; i++)
        {
            char c = char.ToLowerInvariant(key[i]);
            hash ^= c;
            hash *= 16777619u;
        }

        hash ^= unchecked((uint)runSeed);
        hash *= 16777619u;
        hash ^= hash >> 16;
        hash *= 0x7FEB352Du;
        hash ^= hash >> 15;
        return (int)(hash % 100u);
    }

    /// <summary>Copies the active state of every zone with ecology into a save snapshot.</summary>
    public void CaptureStates(Dictionary<string, string> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();

        foreach (KeyValuePair<string, ZoneDefinition> pair in _zones)
        {
            if (pair.Value?.Ecology is null)
            {
                continue;
            }

            destination[pair.Key] = _shiftedZones.Contains(pair.Key) ? "shift" : "baseline";
        }
    }

    /// <summary>
    /// Restores active states from a save snapshot. Unknown zones, zones without ecology and unknown state
    /// values are ignored safely.
    /// </summary>
    public void RestoreStates(IReadOnlyDictionary<string, string>? states, int runSeed)
    {
        _shiftedZones.Clear();
        _factionKills.Clear();
        RunSeed = runSeed;

        if (states is null)
        {
            return;
        }

        foreach (KeyValuePair<string, string> pair in states)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
            {
                continue;
            }

            string zoneId = pair.Key.Trim();

            if (!_zones.TryGetValue(zoneId, out ZoneDefinition? zone) || zone.Ecology is null)
            {
                continue;
            }

            string state = pair.Value.Trim();

            if (string.Equals(state, "shift", StringComparison.OrdinalIgnoreCase))
            {
                _shiftedZones.Add(zone.Id);
            }
            else if (string.Equals(state, "baseline", StringComparison.OrdinalIgnoreCase))
            {
                _shiftedZones.Remove(zone.Id);
            }
        }
    }

    /// <summary>Clears active shifts and kill counters for a new run.</summary>
    public void ResetRun(int runSeed = 0)
    {
        _shiftedZones.Clear();
        _factionKills.Clear();
        RunSeed = runSeed;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_events is not null)
        {
            _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        }
    }

    private bool IsTransitionMet(ZoneDefinition zone, ZoneEcologyTransitionRule rule)
    {
        switch (rule.Kind)
        {
            case ZoneEcologyTransitionKind.KillFaction:
                return rule.Faction is EnemyArchetype faction
                    && rule.Count > 0
                    && GetFactionKills(faction) >= rule.Count;

            case ZoneEcologyTransitionKind.ClearZone:
                return !string.IsNullOrWhiteSpace(zone.BossEnemyId)
                    && _quests is not null
                    && _quests.HasWorldFlag(TrialOfAshService.BossDefeatedFlag(zone.BossEnemyId));

            case ZoneEcologyTransitionKind.RunSeedRoll:
                return GetRunSeedRoll(zone.Id, RunSeed) < Math.Clamp(rule.ChancePercent, 0, 100);

            default:
                return false;
        }
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        if (_disposed || _entities is null || !_entities.IsAlive(evt.EntityId))
        {
            return;
        }

        if (_entities.GetPool<PlayerTagComponent>().Contains(evt.EntityId)
            || _entities.GetPool<TrainingEnemyComponent>().Contains(evt.EntityId))
        {
            return;
        }

        if (!_entities.GetPool<FactionComponent>().TryGet(evt.EntityId, out FactionComponent faction))
        {
            return;
        }

        switch (faction.Faction)
        {
            case Faction.HostileBeast:
                RecordFactionKill(EnemyArchetype.Beast);
                break;

            case Faction.HostileBandit:
                RecordFactionKill(EnemyArchetype.Human);
                break;

            case Faction.HostileMonster:
                RecordFactionKill(EnemyArchetype.Monster);
                break;
        }
    }
}
