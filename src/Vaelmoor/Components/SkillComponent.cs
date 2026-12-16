namespace Vaelmoor.Components;

/// <summary>
/// Attribute that an unspent progression point can raise (T4.2). The four attributes are the same values that
/// <c>Data/Classes/classes.json</c> seeds on level 1.
/// </summary>
public enum AttributeType
{
    Strength,

    Dexterity,

    Vitality,

    Endurance,
}

/// <summary>
/// Progression state of an entity (T4.2). Pure data: <see cref="Systems.ProgressionSystem"/> grants the points,
/// spends them and applies the resulting stat and skill bonuses.
/// <para>
/// <see cref="UnlockedSkills"/> maps a skill id from <c>Data/Classes/skills.json</c> to its current rank. A missing
/// key means rank zero, so the dictionary only stores skills the entity actually learned.
/// </para>
/// </summary>
public sealed class SkillComponent
{
    /// <summary>Points the player may spend on <see cref="AttributeType"/> through the progression system.</summary>
    public int UnspentAttributePoints;

    /// <summary>Points the player may spend to raise a class skill rank.</summary>
    public int UnspentSkillPoints;

    /// <summary>Current rank per unlocked skill id; an absent id has rank zero.</summary>
    public Dictionary<string, int> UnlockedSkills;

    /// <summary>Current rank of a skill, or zero when it was never unlocked. Pure data lookup; no side effects.</summary>
    public int GetRank(string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId) || UnlockedSkills is null)
        {
            return 0;
        }

        return UnlockedSkills.TryGetValue(skillId, out int rank) ? rank : 0;
    }

    public SkillComponent()
        : this(0, 0)
    {
    }

    public SkillComponent(int unspentAttributePoints, int unspentSkillPoints)
    {
        UnspentAttributePoints = Math.Max(unspentAttributePoints, 0);
        UnspentSkillPoints = Math.Max(unspentSkillPoints, 0);
        UnlockedSkills = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }
}
