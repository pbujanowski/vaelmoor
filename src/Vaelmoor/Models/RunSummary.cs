using Vaelmoor.Services;

namespace Vaelmoor.Models;

/// <summary>Number of kills of one enemy archetype during a run (T26.5).</summary>
public sealed class EnemyKillCount
{
    public EnemyKillCount(string enemyId)
    {
        EnemyId = string.IsNullOrWhiteSpace(enemyId) ? "Unknown" : enemyId.Trim();
    }

    /// <summary>Enemy archetype id, for example <c>DireWolf</c>.</summary>
    public string EnemyId { get; }

    public int Count { get; set; }
}

/// <summary>
/// Short post-run summary built only from <see cref="RunTelemetry"/> state (T26.5). Pure data: it snapshots the
/// counters, active vows, cycle and last zone so the death and victory screens can show them after the run.
/// </summary>
public sealed class RunSummary
{
    public const string DeathClosingKeyPrefix = "ui.runSummary.death.closing";
    public const string VictoryClosingKeyPrefix = "ui.runSummary.victory.closing";

    public string ClassId { get; init; } = string.Empty;

    public string SlotId { get; init; } = string.Empty;

    public bool IsVictory { get; init; }

    public float PlayTimeSeconds { get; init; }

    public int EnemiesSlain { get; init; }

    public float DamageDealt { get; init; }

    public float DamageTaken { get; init; }

    public int GoldEarned { get; init; }

    public int NewGamePlusCycle { get; init; }

    public string ZoneReached { get; init; } = string.Empty;

    public IReadOnlyList<string> ActiveVows { get; init; } = Array.Empty<string>();

    public IReadOnlyList<EnemyKillCount> KillsByEnemy { get; init; } = Array.Empty<EnemyKillCount>();

    /// <summary>True when the run started at least one Ashen Pilgrimage cycle.</summary>
    public bool HasNewGamePlus => NewGamePlusCycle > 0;

    /// <summary>True when at least one Run Vow was active.</summary>
    public bool HasActiveVows => ActiveVows.Count > 0;

    /// <summary>Localization key of the authored closing line for this outcome, vow and cycle state (T26.5).</summary>
    public string ClosingLineKey
    {
        get
        {
            string prefix = IsVictory ? VictoryClosingKeyPrefix : DeathClosingKeyPrefix;

            if (HasActiveVows && HasNewGamePlus)
            {
                return prefix + ".vowNgPlus";
            }

            if (HasActiveVows)
            {
                return prefix + ".vow";
            }

            return HasNewGamePlus ? prefix + ".ngPlus" : prefix;
        }
    }

    /// <summary>Snapshots the counters of <paramref name="telemetry"/> into a new summary (T26.5).</summary>
    public static RunSummary FromTelemetry(
        RunTelemetry telemetry,
        string classId,
        string slotId,
        bool isVictory,
        IReadOnlyList<string>? activeVows = null)
    {
        ArgumentNullException.ThrowIfNull(telemetry);

        List<string> vows = new();

        if (activeVows is not null)
        {
            for (int i = 0; i < activeVows.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(activeVows[i]))
                {
                    vows.Add(activeVows[i]);
                }
            }
        }

        IReadOnlyList<EnemyKillCount> sourceKills = telemetry.KillsByEnemy;
        List<EnemyKillCount> kills = new(sourceKills.Count);

        for (int i = 0; i < sourceKills.Count; i++)
        {
            if (sourceKills[i].Count > 0)
            {
                kills.Add(new EnemyKillCount(sourceKills[i].EnemyId) { Count = sourceKills[i].Count });
            }
        }

        return new RunSummary
        {
            ClassId = classId ?? string.Empty,
            SlotId = slotId ?? string.Empty,
            IsVictory = isVictory,
            PlayTimeSeconds = telemetry.PlayTimeSeconds,
            EnemiesSlain = telemetry.EnemiesSlain,
            DamageDealt = telemetry.DamageDealt,
            DamageTaken = telemetry.DamageTaken,
            GoldEarned = telemetry.GoldEarned,
            NewGamePlusCycle = Math.Max(telemetry.NewGamePlusCycle, 0),
            ZoneReached = telemetry.ZoneReached,
            ActiveVows = vows,
            KillsByEnemy = kills,
        };
    }
}
