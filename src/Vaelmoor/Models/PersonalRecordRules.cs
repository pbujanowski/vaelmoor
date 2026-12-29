namespace Vaelmoor.Models;

/// <summary>Result of comparing one finished run against the stored records of a class (T26.5).</summary>
public readonly record struct PersonalRecordUpdate(
    bool NewBestTime,
    bool NewMostKills,
    bool NewHighestCycle,
    PersonalRecordSaveData? Record)
{
    /// <summary>True when at least one record improved and should be written to the save.</summary>
    public bool AnyImproved => NewBestTime || NewMostKills || NewHighestCycle;
}

/// <summary>
/// Pure personal record rules of one save slot and class (T26.5): faster time, more kills and a higher
/// Ashen Pilgrimage cycle replace the stored record; anything else leaves it untouched.
/// </summary>
public static class PersonalRecordRules
{
    public const string UnknownClassId = "Unknown";

    /// <summary>Updates the record of <paramref name="classId"/> only where the run improved it.</summary>
    public static PersonalRecordUpdate Update(
        Dictionary<string, PersonalRecordSaveData> records,
        string classId,
        float timeSeconds,
        int kills,
        int newGamePlusCycle)
    {
        ArgumentNullException.ThrowIfNull(records);

        string key = string.IsNullOrWhiteSpace(classId) ? UnknownClassId : classId.Trim();

        if (!records.TryGetValue(key, out PersonalRecordSaveData? record) || record is null)
        {
            record = new PersonalRecordSaveData { ClassId = key };
            records[key] = record;
        }

        if (string.IsNullOrWhiteSpace(record.ClassId))
        {
            record.ClassId = key;
        }

        float time = float.IsFinite(timeSeconds) && timeSeconds > 0f ? timeSeconds : 0f;
        int killCount = Math.Max(kills, 0);
        int cycle = Math.Max(newGamePlusCycle, 0);

        bool newBestTime = time > 0f && (record.BestTimeSeconds <= 0f || time < record.BestTimeSeconds);

        if (newBestTime)
        {
            record.BestTimeSeconds = time;
        }

        bool newMostKills = killCount > record.MostKills;

        if (newMostKills)
        {
            record.MostKills = killCount;
        }

        bool newHighestCycle = cycle > record.HighestNewGamePlusCycle;

        if (newHighestCycle)
        {
            record.HighestNewGamePlusCycle = cycle;
        }

        return new PersonalRecordUpdate(newBestTime, newMostKills, newHighestCycle, record);
    }

    /// <summary>Clears <paramref name="target"/> and copies sanitized records from <paramref name="source"/>.</summary>
    public static void CopyTo(
        Dictionary<string, PersonalRecordSaveData> target,
        IReadOnlyDictionary<string, PersonalRecordSaveData>? source)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Clear();

        if (source is null)
        {
            return;
        }

        foreach (KeyValuePair<string, PersonalRecordSaveData> pair in source)
        {
            MergeEntry(target, pair.Key, pair.Value);
        }
    }

    /// <summary>Merges sanitized records into <paramref name="target"/>; each field keeps its best value.</summary>
    public static void MergeInto(
        Dictionary<string, PersonalRecordSaveData> target,
        IReadOnlyDictionary<string, PersonalRecordSaveData>? source)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (source is null)
        {
            return;
        }

        foreach (KeyValuePair<string, PersonalRecordSaveData> pair in source)
        {
            MergeEntry(target, pair.Key, pair.Value);
        }
    }

    /// <summary>Returns the stored record of <paramref name="classId"/>, or <see langword="null"/> when none exists.</summary>
    public static PersonalRecordSaveData? Find(
        IReadOnlyDictionary<string, PersonalRecordSaveData>? records,
        string classId)
    {
        if (records is null || string.IsNullOrWhiteSpace(classId))
        {
            return null;
        }

        return records.TryGetValue(classId.Trim(), out PersonalRecordSaveData? record) ? record : null;
    }

    private static void MergeEntry(
        Dictionary<string, PersonalRecordSaveData> target,
        string key,
        PersonalRecordSaveData? source)
    {
        if (source is null || string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        string classKey = key.Trim();
        float time = float.IsFinite(source.BestTimeSeconds) && source.BestTimeSeconds > 0f ? source.BestTimeSeconds : 0f;
        int kills = Math.Max(source.MostKills, 0);
        int cycle = Math.Max(source.HighestNewGamePlusCycle, 0);

        if (!target.TryGetValue(classKey, out PersonalRecordSaveData? existing) || existing is null)
        {
            target[classKey] = new PersonalRecordSaveData
            {
                ClassId = classKey,
                BestTimeSeconds = time,
                MostKills = kills,
                HighestNewGamePlusCycle = cycle,
            };
            return;
        }

        if (time > 0f && (existing.BestTimeSeconds <= 0f || time < existing.BestTimeSeconds))
        {
            existing.BestTimeSeconds = time;
        }

        if (kills > existing.MostKills)
        {
            existing.MostKills = kills;
        }

        if (cycle > existing.HighestNewGamePlusCycle)
        {
            existing.HighestNewGamePlusCycle = cycle;
        }
    }
}
