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
/// Sanity band of the Dread meter (T6.4). <see cref="Systems.StealthSystem"/> derives it from
/// <see cref="StatsComponent.CurrentDread"/> and applies the matching stamina and damage penalties.
/// </summary>
public enum DreadThreshold
{
    /// <summary><c>0..49</c> Dread: no penalty.</summary>
    Composed,

    /// <summary><c>50..79</c> Dread: stamina regeneration is reduced by 25%.</summary>
    Rattled,

    /// <summary><c>80..100</c> Dread: stamina regeneration is halved and incoming damage rises by 15%.</summary>
    Terrified,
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

    /// <summary>Lantern oil capacity of one flask, in fuel units (T6.4).</summary>
    public const float MaxLanternFuel = 100f;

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

    /// <summary>True for an elite enemy: +50% health, rim tint and a guaranteed cursed relic drop (T8.4).</summary>
    public bool IsElite;

    public float CurrentStamina;

    public float MaxStamina;

    /// <summary>Stamina restored per second while not spending it.</summary>
    public float StaminaRegenRate;

    /// <summary>Current Dread in the <c>0..MaxDread</c> range. The Lantern lowers it.</summary>
    public float CurrentDread;

    /// <summary>
    /// Multiplier applied to <see cref="StaminaRegenRate"/>. <see cref="Systems.StealthSystem"/> derives it from the
    /// Dread threshold of the player (T6.4); everyone else keeps the default <c>1.0</c>.
    /// </summary>
    public float StaminaRegenMultiplier;

    /// <summary>
    /// Current lantern oil in the <c>0..MaxLanternFuel</c> range (T6.4). A lit lantern burns it down; a campfire
    /// refills the flask.
    /// </summary>
    public float LanternFuel;

    /// <summary>
    /// Melee damage multiplier granted by a temporary buff such as a Whetstone (T6.4); <c>1.0</c> when unbuffed.
    /// </summary>
    public float MeleeDamageMultiplier;

    /// <summary>Seconds left of the temporary melee damage buff; zero when unbuffed.</summary>
    public float MeleeDamageBuffRemaining;

    /// <summary>
    /// Damage multiplier against <see cref="Faction.HostileMonster"/> targets from a Silver Bolt (T7.5);
    /// <c>1.0</c> when no bolt is loaded.
    /// </summary>
    public float MonsterDamageMultiplier;

    /// <summary>Seconds left of the Silver Bolt monster damage bonus; zero when unloaded (T7.5).</summary>
    public float MonsterDamageBuffRemaining;

    /// <summary>Seconds left of the Fire Oil coating on the equipped weapon; zero when uncoated (T7.5).</summary>
    public float WeaponIgniteRemaining;

    /// <summary>Burn damage per second applied by a Fire Oil coated weapon (T7.5).</summary>
    public float WeaponIgniteDamagePerSecond;

    /// <summary>Seconds one Fire Oil hit keeps its target burning (T7.5).</summary>
    public float WeaponIgniteBurnDuration;

    /// <summary>True while a lit lantern exposes this entity's weakness, so incoming attacks deal bonus damage (T3.4).</summary>
    public bool IsLanternExposed;

    /// <summary>True while the entity burns from a Fire Oil hit; burning creatures also count as exposed (T7.5).</summary>
    public bool IsIgnited;

    /// <summary>Multiplier applied to Dread gained in dark zones; 1.0 by default, 0.75 after purifying the Swamp Heart (T8.2).</summary>
    public float DreadAccumulationMultiplier;

    /// <summary>Lantern fuel efficiency multiplier; 1.0 by default, 1.35 after the Lantern of Dawn relic (T8.2).</summary>
    public float LanternFuelEfficiencyMultiplier;

    /// <summary>Global damage multiplier; 1.0 by default, 1.15 after consuming the Swamp Heart (T8.2).</summary>
    public float AllDamageMultiplier;

    /// <summary>Minimum value <see cref="CurrentDread"/> can fall to; 0 by default, 35 after consuming the Swamp Heart (T8.2).</summary>
    public float MinDreadFloor;

    /// <summary>Experience awarded for killing this enemy; zero falls back to the enemy definition (T8.5).</summary>
    public int XPReward;

    /// <summary>Multiplier applied to coin drops from this enemy (T8.5); 1.0 by default.</summary>
    public float GoldDropMultiplier;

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
        LanternFuel = MaxLanternFuel;
        MeleeDamageMultiplier = 1f;
        MeleeDamageBuffRemaining = 0f;
        MonsterDamageMultiplier = 1f;
        MonsterDamageBuffRemaining = 0f;
        WeaponIgniteRemaining = 0f;
        WeaponIgniteDamagePerSecond = 0f;
        WeaponIgniteBurnDuration = 0f;
        IsLanternExposed = false;
        IsIgnited = false;
        DreadAccumulationMultiplier = 1f;
        LanternFuelEfficiencyMultiplier = 1f;
        AllDamageMultiplier = 1f;
        MinDreadFloor = 0f;
        XPReward = 0;
        GoldDropMultiplier = 1f;
    }
}
