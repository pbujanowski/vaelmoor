namespace Vaelmoor.Components;

/// <summary>
/// Rigid defensive identity of a class. The defense system reads it to pick the class mechanic (T2.4).
/// </summary>
public enum DefensiveStyle
{
    /// <summary>Vanguard: block and parry frontal attacks.</summary>
    ParryBlock,

    /// <summary>Stalker: dash behind an attacker with invulnerability frames.</summary>
    Shadowstep,

    /// <summary>WitchHunter: directional dodge that fires an automatic crossbow bolt.</summary>
    SnapShotDodge,
}

/// <summary>
/// Persistent attributes and runtime combat pools of an entity. Pure data: systems mutate it, the
/// component itself contains no gameplay rules. Values are populated from <c>Data/Classes/classes.json</c>
/// through <see cref="Services.DataLoader.CreateStats"/>.
/// </summary>
public struct StatsComponent
{
    /// <summary>Dread is always clamped to this inclusive range: <c>0..MaxDread</c>.</summary>
    public const float MaxDread = 100f;

    /// <summary>Data-driven class identifier, for example <c>Vanguard</c>.</summary>
    public string ClassId;

    /// <summary>Rigid defensive mechanic of the class.</summary>
    public DefensiveStyle DefensiveStyle;

    public int Level;

    public int CurrentXP;

    public int NextLevelXP;

    public int Strength;

    public int Dexterity;

    public int Vitality;

    public int Endurance;

    public float CurrentHealth;

    public float MaxHealth;

    public float CurrentStamina;

    public float MaxStamina;

    /// <summary>Stamina restored per second while not spending it.</summary>
    public float StaminaRegenRate;

    /// <summary>Current Dread in the <c>0..MaxDread</c> range. The Lantern lowers it.</summary>
    public float CurrentDread;

    /// <summary>
    /// Multiplier applied to <see cref="StaminaRegenRate"/>. <see cref="Systems.StealthSystem"/> lowers it while
    /// the player is at maximum Dread (T3.4); everyone else keeps the default <c>1.0</c>.
    /// </summary>
    public float StaminaRegenMultiplier;

    /// <summary>
    /// True while a lit lantern exposes this entity's weakness, so incoming attacks deal bonus damage (T3.4).
    /// Written by <see cref="Systems.StealthSystem"/> for monsters near the lamp and read by the combat systems.
    /// </summary>
    public bool IsLanternExposed;

    public StatsComponent(string classId, DefensiveStyle defensiveStyle)
    {
        ClassId = classId ?? string.Empty;
        DefensiveStyle = defensiveStyle;
        Level = 1;
        CurrentXP = 0;
        NextLevelXP = 0;
        Strength = 0;
        Dexterity = 0;
        Vitality = 0;
        Endurance = 0;
        CurrentHealth = 0f;
        MaxHealth = 0f;
        CurrentStamina = 0f;
        MaxStamina = 0f;
        StaminaRegenRate = 0f;
        CurrentDread = 0f;
        StaminaRegenMultiplier = 1f;
        IsLanternExposed = false;
    }
}
