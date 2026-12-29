using System.Diagnostics;
using System.Text.Json;

using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>
/// Immutable definition of one rigid player class, loaded from <c>Data/Classes/classes.json</c>.
/// The loader validates entries so a single broken class never prevents the others from loading.
/// </summary>
public sealed class ClassDefinition
{
    public string Id { get; init; } = string.Empty;

    public DefensiveStyle DefensiveStyle { get; init; }

    /// <summary>Fixed weapon types this class is proficient with (for example Sword, Shield, Dagger, Bow).</summary>
    public IReadOnlyList<string> WeaponAffinities { get; init; } = Array.Empty<string>();

    public int Strength { get; init; }

    public int Dexterity { get; init; }

    public int Vitality { get; init; }

    public int Endurance { get; init; }

    public float MaxHealth { get; init; }

    public float MaxStamina { get; init; }

    public float StaminaRegenRate { get; init; }

    public int NextLevelXP { get; init; }

    /// <summary>Coins the class starts with, so the Quartermaster can be used from the first hour (T7.5).</summary>
    public int StartingGold { get; init; }
}

/// <summary>
/// Species family of an enemy. It decides the combat faction and therefore who fights whom.
/// </summary>
public enum EnemyArchetype
{
    /// <summary>Wildlife such as dire wolves.</summary>
    Beast,

    /// <summary>Humanoid raiders such as bandits.</summary>
    Human,

    /// <summary>Unnatural creatures such as mire ghouls.</summary>
    Monster,
}

/// <summary>
/// Immutable definition of one enemy archetype, loaded from <c>Data/Enemies/enemies.json</c>.
/// Values are pure data; the AI and combat systems decide how to use them.
/// </summary>
public sealed class EnemyDefinition
{
    public string Id { get; init; } = string.Empty;

    public EnemyArchetype Archetype { get; init; }

    /// <summary>Combat faction derived from <see cref="Archetype"/> by the loader.</summary>
    public Faction Faction { get; init; }

    public int Level { get; init; }

    public float MaxHealth { get; init; }

    public int Strength { get; init; }

    public int Dexterity { get; init; }

    public int Vitality { get; init; }

    public int Endurance { get; init; }

    /// <summary>Chase speed in pixels per second.</summary>
    public float MoveSpeed { get; init; }

    /// <summary>Distance in pixels at which the enemy notices a hostile target.</summary>
    public float AggroRange { get; init; }

    /// <summary>Distance in pixels at which the enemy may start an attack.</summary>
    public float AttackRange { get; init; }

    /// <summary>Telegraph length of every attack, in seconds.</summary>
    public float WindupDuration { get; init; }

    /// <summary>Damage window of every attack, in seconds.</summary>
    public float ActiveDuration { get; init; }

    /// <summary>Cooldown after every attack, in seconds.</summary>
    public float RecoveryDuration { get; init; }

    /// <summary>Experience awarded when the player kills this enemy.</summary>
    public int XPReward { get; init; }

    /// <summary>Identifier of the drop table rolled on death (T3.5).</summary>
    public string DropTableId { get; init; } = string.Empty;

    /// <summary>Biomes this enemy can spawn in.</summary>
    public IReadOnlyList<string> BiomeTags { get; init; } = Array.Empty<string>();

    /// <summary>Dread added to a target hit by this enemy's projectile; <c>0</c> means no Dread (T6.5).</summary>
    public float ProjectileDread { get; init; }

    /// <summary>Role identifier string from the data file (T11.3).</summary>
    public string RoleId { get; init; } = string.Empty;

    /// <summary>Combat role that drives spacing, guard and charge behavior (T11.3).</summary>
    public EnemyRole Role { get; init; } = EnemyRole.Duelist;

    /// <summary>Attack rhythm of the role (T11.3).</summary>
    public EnemyAttackPattern AttackPattern { get; init; } = EnemyAttackPattern.SingleStrike;

    /// <summary>Pack, territorial or solo behavior (T11.3).</summary>
    public EnemyGroupBehavior GroupBehavior { get; init; } = EnemyGroupBehavior.Solo;

    /// <summary>Distance in pixels the role tries to hold from its target (T11.3).</summary>
    public float PreferredRange { get; init; }

    /// <summary>Distance in pixels below which a ranged role backs away (T11.3).</summary>
    public float RetreatRange { get; init; }

    /// <summary>Chance in the <c>0..1</c> range that the role raises its guard when eligible (T11.3).</summary>
    public float GuardProbability { get; init; } = 1f;

    /// <summary>Number of swings in one attack pattern (T11.3).</summary>
    public int ComboHits { get; init; } = 1;

    /// <summary>Windup multiplier of follow-up swings in a combo or volley (T11.3).</summary>
    public float ComboWindupScale { get; init; } = 1f;

    /// <summary>Recovery multiplier of follow-up swings in a combo or volley (T11.3).</summary>
    public float ComboRecoveryScale { get; init; } = 1f;

    /// <summary>True when a lit lantern enrages this enemy: faster and more frequent lunges (T19.1).</summary>
    public bool EnragesInLanternLight { get; init; }
}

/// <summary>
/// Ashen Pilgrimage (New Game Plus) scaling rules, loaded from <c>Data/Progression/new_game_plus.json</c> (T8.5).
/// Every per-cycle value is added to a <c>1.0</c> base, so cycle 1 with <c>0.35</c> scales health by <c>1.35x</c>.
/// </summary>
public sealed class NewGamePlusConfig
{
    public int MaxTrackedCycle { get; init; } = 7;

    public float EnemyHealthMultiplierPerCycle { get; init; } = 0.35f;

    public float EnemyDamageMultiplierPerCycle { get; init; } = 0.25f;

    public float EnemyXpMultiplierPerCycle { get; init; } = 0.40f;

    public float EnemyGoldMultiplierPerCycle { get; init; } = 0.50f;

    public float DreadGainMultiplierPerCycle { get; init; } = 0.15f;

    /// <summary>Fallback rules used when the data file is missing or broken (AGENTS.md fallback rule).</summary>
    public static NewGamePlusConfig Default { get; } = new();

    /// <summary>Clamps a cycle into <c>0..MaxTrackedCycle</c>, so cycles above the cap use the cap multipliers.</summary>
    public int ClampCycle(int cycle)
    {
        return Math.Clamp(cycle, 0, Math.Max(MaxTrackedCycle, 0));
    }

    public float GetEnemyHealthMultiplier(int cycle)
    {
        return Scale(EnemyHealthMultiplierPerCycle, cycle);
    }

    public float GetEnemyDamageMultiplier(int cycle)
    {
        return Scale(EnemyDamageMultiplierPerCycle, cycle);
    }

    public float GetEnemyXpMultiplier(int cycle)
    {
        return Scale(EnemyXpMultiplierPerCycle, cycle);
    }

    public float GetEnemyGoldMultiplier(int cycle)
    {
        return Scale(EnemyGoldMultiplierPerCycle, cycle);
    }

    public float GetDreadGainMultiplier(int cycle)
    {
        return Scale(DreadGainMultiplierPerCycle, cycle);
    }

    private float Scale(float perCycle, int cycle)
    {
        float step = float.IsFinite(perCycle) ? MathF.Max(perCycle, 0f) : 0f;
        return 1f + (step * ClampCycle(cycle));
    }
}

/// <summary>
/// Loads data-driven game definitions. A missing file, invalid JSON or malformed entry is reported through
/// the warning sink and skipped; loading never throws because of user data (AGENTS.md fallback rule).
/// </summary>
public static partial class DataLoader
{
    public const string ProgressionFolderName = "Progression";

    public const string NewGamePlusFileName = "new_game_plus.json";

    public const string DataDirectoryName = "Data";

    public const string ClassesFileName = "classes.json";

    public const string EnemiesFileName = "enemies.json";

    /// <summary>Placeholder maximum stamina of an enemy, so a swing can pay its stamina cost.</summary>
    public const float EnemyMaxStamina = 100f;

    /// <summary>Placeholder stamina regeneration of an enemy per second.</summary>
    public const float EnemyStaminaRegenRate = 10f;

    /// <summary>Collider width of an enemy body in pixels.</summary>
    public const int EnemyColliderWidth = 32;

    /// <summary>Collider height of an enemy body in pixels.</summary>
    public const int EnemyColliderHeight = 24;

    /// <summary>Weapon overlay of an intelligent humanoid enemy (T7.1b).</summary>
    public const string HumanoidWeaponTextureKey = "wpn_sword";

    /// <summary>Shield overlay of an intelligent humanoid enemy (T7.1b).</summary>
    public const string HumanoidShieldTextureKey = "shd_iron";

    /// <summary>An enemy with a longer attack range than this fights at range and gets a ranged weapon.</summary>
    public const float RangedEnemyRangeThreshold = 100f;

    /// <summary>Weapon type handed to a ranged enemy.</summary>
    public const string EnemyRangedWeaponType = "Bow";

    /// <summary>Prefix of every enemy sprite key, for example <c>enemy/direwolf</c>.</summary>
    public const string EnemyTextureKeyPrefix = "enemy/";

    private const string ClassesFolderName = "Classes";

    private static NewGamePlusConfig? _newGamePlusDefaults;

    /// <summary>
    /// Shipped Ashen Pilgrimage rules, loaded once from <c>Data/Progression/new_game_plus.json</c>. The loader
    /// falls back to <see cref="NewGamePlusConfig.Default"/> when the file is missing or broken (T8.5).
    /// </summary>
    public static NewGamePlusConfig NewGamePlusDefaults => _newGamePlusDefaults ??= LoadNewGamePlusConfig();

    private const string EnemiesFolderName = "Enemies";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped classes from <c>{AppContext.BaseDirectory}/Data/Classes/classes.json</c>.</summary>
    public static IReadOnlyDictionary<string, ClassDefinition> LoadClasses(Action<string>? warningSink = null)
    {
        return LoadClasses(Path.Combine(AppContext.BaseDirectory, DataDirectoryName, ClassesFolderName), warningSink);
    }

    /// <summary>
    /// Loads all valid classes from <c>{classesDirectory}/classes.json</c>, keyed by <see cref="ClassDefinition.Id"/>
    /// using a case-insensitive comparer. Invalid entries are skipped with a warning.
    /// </summary>
    public static IReadOnlyDictionary<string, ClassDefinition> LoadClasses(string classesDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(classesDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, ClassDefinition> classes = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(classesDirectory, ClassesFileName);

        if (!File.Exists(path))
        {
            warn($"Class data file not found: {path}");
            return classes;
        }

        ClassFileDto? file = ReadClassFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return classes;
        }

        if (file?.Classes is null)
        {
            warn(file is null
                ? $"Class data file is empty or null: {path}"
                : $"Class data file has no 'classes' array: {path}");

            return classes;
        }

        for (int i = 0; i < file.Classes.Length; i++)
        {
            ClassDefinitionDto? dto = file.Classes[i];

            if (dto is null)
            {
                warn($"Skipping null class entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateDefinition(dto, i, path, warn, out ClassDefinition definition))
            {
                continue;
            }

            if (!classes.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate class '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return classes;
    }

    /// <summary>
    /// Builds a level-1 component with full health and stamina, zero XP and zero Dread from a class definition.
    /// </summary>
    public static StatsComponent CreateStats(ClassDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return new StatsComponent(definition.Id, definition.DefensiveStyle)
        {
            Level = 1,
            CurrentXP = 0,
            NextLevelXP = definition.NextLevelXP,
            Strength = definition.Strength,
            Dexterity = definition.Dexterity,
            Vitality = definition.Vitality,
            Endurance = definition.Endurance,
            CurrentHealth = definition.MaxHealth,
            MaxHealth = definition.MaxHealth,
            CurrentStamina = definition.MaxStamina,
            MaxStamina = definition.MaxStamina,
            StaminaRegenRate = definition.StaminaRegenRate,
            CurrentDread = 0f,
        };
    }

    /// <summary>Loads the shipped enemies from <c>{AppContext.BaseDirectory}/Data/Enemies/enemies.json</c>.</summary>
    public static IReadOnlyDictionary<string, EnemyDefinition> LoadEnemies(Action<string>? warningSink = null)
    {
        return LoadEnemies(Path.Combine(AppContext.BaseDirectory, DataDirectoryName, EnemiesFolderName), warningSink);
    }

    /// <summary>
    /// Loads all valid enemies from <c>{enemiesDirectory}/enemies.json</c>, keyed by <see cref="EnemyDefinition.Id"/>
    /// using a case-insensitive comparer. Invalid entries are skipped with a warning.
    /// </summary>
    public static IReadOnlyDictionary<string, EnemyDefinition> LoadEnemies(string enemiesDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(enemiesDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, EnemyDefinition> enemies = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(enemiesDirectory, EnemiesFileName);

        if (!File.Exists(path))
        {
            warn($"Enemy data file not found: {path}");
            return enemies;
        }

        EnemyFileDto? file = ReadEnemyFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return enemies;
        }

        if (file?.Enemies is null)
        {
            warn(file is null
                ? $"Enemy data file is empty or null: {path}"
                : $"Enemy data file has no 'enemies' array: {path}");

            return enemies;
        }

        for (int i = 0; i < file.Enemies.Length; i++)
        {
            EnemyDefinitionDto? dto = file.Enemies[i];

            if (dto is null)
            {
                warn($"Skipping null enemy entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateEnemyDefinition(dto, i, path, warn, out EnemyDefinition definition))
            {
                continue;
            }

            if (!enemies.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate enemy '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return enemies;
    }

    /// <summary>Builds a patrolling <see cref="AIComponent"/> from an enemy definition at its spawn point.</summary>
    public static AIComponent CreateAIComponent(EnemyDefinition definition, Vector2 spawnOrigin)
    {
        ArgumentNullException.ThrowIfNull(definition);

        AIComponent ai = new(definition.Archetype.ToString(), spawnOrigin, definition.AggroRange, definition.AttackRange)
        {
            RoleId = definition.RoleId ?? string.Empty,
            Role = definition.Role,
            AttackPattern = definition.AttackPattern,
            GroupBehavior = definition.GroupBehavior,
            PreferredRange = definition.PreferredRange > 0f ? definition.PreferredRange : definition.AttackRange,
            RetreatRange = MathF.Max(definition.RetreatRange, 0f),
            GuardProbability = Math.Clamp(definition.GuardProbability, 0f, 1f),
            ComboHits = Math.Max(definition.ComboHits, 1),
            ComboWindupScale = definition.ComboWindupScale > 0f ? definition.ComboWindupScale : 1f,
            ComboRecoveryScale = definition.ComboRecoveryScale > 0f ? definition.ComboRecoveryScale : 1f,
            BaseWindupDuration = definition.WindupDuration,
            BaseActiveDuration = definition.ActiveDuration,
            BaseRecoveryDuration = definition.RecoveryDuration,
            EnragesInLanternLight = definition.EnragesInLanternLight,
        };

        return ai;
    }

    /// <summary>Loads the shipped Ashen Pilgrimage rules from <c>{AppContext.BaseDirectory}/Data/Progression/new_game_plus.json</c>.</summary>
    public static NewGamePlusConfig LoadNewGamePlusConfig(Action<string>? warningSink = null)
    {
        return LoadNewGamePlusConfig(Path.Combine(AppContext.BaseDirectory, DataDirectoryName, ProgressionFolderName), warningSink);
    }

    /// <summary>
    /// Loads <c>new_game_plus.json</c> from <paramref name="progressionDirectory"/>. A missing or malformed file is
    /// reported through the warning sink and <see cref="NewGamePlusConfig.Default"/> is returned.
    /// </summary>
    public static NewGamePlusConfig LoadNewGamePlusConfig(string progressionDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(progressionDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        string path = Path.Combine(progressionDirectory, NewGamePlusFileName);

        if (!File.Exists(path))
        {
            warn($"New Game Plus data file not found: {path}");
            return NewGamePlusConfig.Default;
        }

        try
        {
            string json = File.ReadAllText(path);
            NewGamePlusDto? dto = JsonSerializer.Deserialize<NewGamePlusDto>(json, _jsonOptions);

            if (dto is null)
            {
                warn($"New Game Plus data file is empty or null: {path}");
                return NewGamePlusConfig.Default;
            }

            return new NewGamePlusConfig
            {
                MaxTrackedCycle = Math.Max(dto.MaxTrackedCycle, 0),
                EnemyHealthMultiplierPerCycle = NonNegative(dto.EnemyHealthMultiplierPerCycle),
                EnemyDamageMultiplierPerCycle = NonNegative(dto.EnemyDamageMultiplierPerCycle),
                EnemyXpMultiplierPerCycle = NonNegative(dto.EnemyXpMultiplierPerCycle),
                EnemyGoldMultiplierPerCycle = NonNegative(dto.EnemyGoldMultiplierPerCycle),
                DreadGainMultiplierPerCycle = NonNegative(dto.DreadGainMultiplierPerCycle),
            };
        }
        catch (JsonException exception)
        {
            warn($"New Game Plus data file has invalid JSON ({path}): {exception.Message}");
            return NewGamePlusConfig.Default;
        }
        catch (IOException exception)
        {
            warn($"New Game Plus data file could not be read ({path}): {exception.Message}");
            return NewGamePlusConfig.Default;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"New Game Plus data file could not be read ({path}): {exception.Message}");
            return NewGamePlusConfig.Default;
        }
    }

    /// <summary>
    /// Builds the runtime stats of an enemy from its definition: full health, the archetype attributes and the
    /// placeholder stamina every entity needs to pay for a swing. <paramref name="newGamePlusCycle"/> scales health,
    /// attributes and the XP reward through <paramref name="newGamePlus"/> (T8.5).
    /// </summary>
    public static StatsComponent CreateEnemyStats(
        EnemyDefinition definition,
        int newGamePlusCycle = 0,
        NewGamePlusConfig? newGamePlus = null,
        VowEffects vowEffects = default)
    {
        ArgumentNullException.ThrowIfNull(definition);

        NewGamePlusConfig config = newGamePlus ?? NewGamePlusDefaults;
        float healthMultiplier = config.GetEnemyHealthMultiplier(newGamePlusCycle);
        float damageMultiplier = config.GetEnemyDamageMultiplier(newGamePlusCycle);
        float vowDamage = vowEffects.EnemyDamageMultiplier > 0f ? vowEffects.EnemyDamageMultiplier : 1f;
        float vowXp = vowEffects.EnemyXpMultiplier > 0f ? vowEffects.EnemyXpMultiplier : 1f;
        float vowGold = vowEffects.PlayerGoldMultiplier > 0f ? vowEffects.PlayerGoldMultiplier : 1f;
        float vowBossGold = vowEffects.BossGoldMultiplier > 0f ? vowEffects.BossGoldMultiplier : 1f;
        float bossGold = IsBossEnemyId(definition.Id) ? vowBossGold : 1f;
        float maxHealth = MathF.Max(definition.MaxHealth * healthMultiplier, 0f);

        return new StatsComponent(definition.Id, DefensiveStyle.ParryBlock)
        {
            Level = definition.Level,
            NextLevelXP = 0,
            Strength = definition.Strength,
            Dexterity = definition.Dexterity,
            Vitality = definition.Vitality,
            Endurance = definition.Endurance,
            CurrentHealth = maxHealth,
            MaxHealth = maxHealth,
            CurrentStamina = EnemyMaxStamina,
            MaxStamina = EnemyMaxStamina,
            StaminaRegenRate = EnemyStaminaRegenRate,
            CurrentDread = 0f,
            XPReward = ScaleEnemyInt(ScaleEnemyInt(definition.XPReward, config.GetEnemyXpMultiplier(newGamePlusCycle)), vowXp),
            GoldDropMultiplier = config.GetEnemyGoldMultiplier(newGamePlusCycle) * vowGold * bossGold,
            AllDamageMultiplier = damageMultiplier * vowDamage,
        };
    }

    /// <summary>True for the four boss enemy ids that receive a <see cref="Components.BossComponent"/> and boss gold.</summary>
    public static bool IsBossEnemyId(string? enemyId)
    {
        string id = (enemyId ?? string.Empty).Trim();
        return string.Equals(id, "TheMireSovereign", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "CryptWarden", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "AshenInquisitor", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "VoidShepherd", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Sprite key of an enemy, for example <c>enemy/direwolf</c>; the renderer falls back to a greybox.</summary>
    public static string GetEnemyTextureKey(string enemyId)
    {
        if (string.Equals((enemyId ?? string.Empty).Trim(), "TheMireSovereign", StringComparison.OrdinalIgnoreCase))
        {
            return "boss_mire_sovereign";
        }

        if (string.Equals((enemyId ?? string.Empty).Trim(), "CryptWarden", StringComparison.OrdinalIgnoreCase))
        {
            return "boss_crypt_warden";
        }

        if (string.Equals((enemyId ?? string.Empty).Trim(), "AshenInquisitor", StringComparison.OrdinalIgnoreCase))
        {
            return "boss_ashen_inquisitor";
        }

        if (string.Equals((enemyId ?? string.Empty).Trim(), "VoidShepherd", StringComparison.OrdinalIgnoreCase))
        {
            return "boss_void_shepherd";
        }

        return EnemyTextureKeyPrefix + (enemyId ?? string.Empty).Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Spawns one fully wired enemy entity from its definition: transform, velocity, faction, AI, stats,
    /// action state with the definition's swing timings, collider and sprite. The enemy starts unaware and gets a
    /// <see cref="DetectionComponent"/> whose ranges are derived from its aggro range (T3.4). An enemy that fights
    /// at range (attack range above <see cref="RangedEnemyRangeThreshold"/>, such as <c>BanditArcher</c>) also gets a
    /// <see cref="RangedWeaponComponent"/> sized to that range. Returns the new entity id.
    /// </summary>
    public static int SpawnEnemy(
        EntityManager entities,
        EnemyDefinition definition,
        Vector2 position,
        int newGamePlusCycle = 0,
        NewGamePlusConfig? newGamePlus = null,
        VowEffects vowEffects = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(definition);

        NewGamePlusConfig config = newGamePlus ?? NewGamePlusDefaults;
        StatsComponent enemyStats = CreateEnemyStats(definition, newGamePlusCycle, config, vowEffects);
        int enemy = entities.CreateEntity();

        entities.AddComponent(enemy, new TransformComponent(position));
        entities.AddComponent(enemy, new VelocityComponent(definition.MoveSpeed));
        entities.AddComponent(enemy, new FactionComponent(definition.Faction, isUnaware: true));
        entities.AddComponent(enemy, CreateAIComponent(definition, position));
        entities.AddComponent(enemy, new DetectionComponent(definition.AggroRange));
        entities.AddComponent(enemy, enemyStats);
        entities.AddComponent(enemy, new ActionStateComponent(ActionPhase.None)
        {
            WindupDuration = definition.WindupDuration,
            ActiveDuration = definition.ActiveDuration,
            RecoveryDuration = definition.RecoveryDuration,
        });
        int colliderWidth = EnemyColliderWidth;
        int colliderHeight = EnemyColliderHeight;

        if (string.Equals(definition.Id, "TheMireSovereign", StringComparison.OrdinalIgnoreCase)
            || string.Equals(definition.Id, "CryptWarden", StringComparison.OrdinalIgnoreCase)
            || string.Equals(definition.Id, "AshenInquisitor", StringComparison.OrdinalIgnoreCase)
            || string.Equals(definition.Id, "VoidShepherd", StringComparison.OrdinalIgnoreCase))
        {
            colliderWidth = 48;
            colliderHeight = 40;
        }

        entities.AddComponent(enemy, new ColliderComponent(colliderWidth, colliderHeight, isSolid: false));
        entities.AddComponent(enemy, new SpriteComponent(GetEnemyTextureKey(definition.Id)));
        entities.AddComponent(enemy, new SpriteAnimationComponent(AnimationClip.Idle));

        // Intelligent humanoids (Cultist, Deserter Bandit, archers) fight with the Gothic directional guard and a
        // detached weapon/shield layer; beasts stay unguarded. A role with guardProbability above zero (for
        // example the SwampLurker ambusher) also gets the guard component (T7.1b, T11.3).
        if (definition.Archetype == EnemyArchetype.Human || definition.GuardProbability > 0f)
        {
            entities.AddComponent(enemy, new DefenseComponent(DefensiveStyle.ParryBlock) { GuardCapable = true });
        }

        if (definition.Archetype == EnemyArchetype.Human)
        {
            entities.AddComponent(enemy, new VisualTransformComponent(HumanoidWeaponTextureKey, HumanoidShieldTextureKey));
        }

        if (definition.AttackRange > RangedEnemyRangeThreshold)
        {
            float dreadMultiplier = config.GetDreadGainMultiplier(newGamePlusCycle);
            entities.AddComponent(enemy, new RangedWeaponComponent(
                EnemyRangedWeaponType,
                MathF.Max(enemyStats.Strength, 1f),
                RangedWeaponComponent.DefaultProjectileSpeed,
                definition.AttackRange,
                1f,
                0f,
                MathF.Max(definition.ProjectileDread, 0f) * dreadMultiplier));
        }

        if (string.Equals(definition.Id, "TheMireSovereign", StringComparison.OrdinalIgnoreCase))
        {
            entities.AddComponent(enemy, new BossComponent("boss.mire_sovereign.name"));
        }
        else if (string.Equals(definition.Id, "CryptWarden", StringComparison.OrdinalIgnoreCase))
        {
            entities.AddComponent(enemy, new BossComponent("boss.crypt_warden.name"));
        }
        else if (string.Equals(definition.Id, "AshenInquisitor", StringComparison.OrdinalIgnoreCase))
        {
            entities.AddComponent(enemy, new BossComponent("boss.ashen_inquisitor.name"));
        }
        else if (string.Equals(definition.Id, "VoidShepherd", StringComparison.OrdinalIgnoreCase))
        {
            entities.AddComponent(enemy, new BossComponent("boss.void_shepherd.name"));
        }

        return enemy;
    }

    /// <summary>Maximum health multiplier of an elite enemy (T8.4).</summary>
    public const float EliteHealthMultiplier = 1.5f;

    /// <summary>Sprite tint of an elite enemy with a golden rim (T8.4).</summary>
    public static readonly Color EliteTint = new(255, 214, 120);

    /// <summary>Marks a spawned enemy as an elite: +50% health, elite flag and golden rim tint (T8.4).
    /// An optional authored affix (T26.1) applies its stat and timing modifiers once at spawn.</summary>
    public static void MakeElite(EntityManager entities, int enemyId, EliteAffixDefinition? affix = null)
    {
        ArgumentNullException.ThrowIfNull(entities);

        ComponentPool<StatsComponent> stats = entities.GetPool<StatsComponent>();

        if (!stats.Contains(enemyId))
        {
            return;
        }

        ref StatsComponent enemyStats = ref stats.Get(enemyId);
        enemyStats.IsElite = true;
        enemyStats.MaxHealth *= EliteHealthMultiplier;
        enemyStats.CurrentHealth = enemyStats.MaxHealth;

        ComponentPool<SpriteComponent> sprites = entities.GetPool<SpriteComponent>();

        if (sprites.Contains(enemyId))
        {
            sprites.Get(enemyId).Tint = EliteTint;
        }

        if (affix is not null)
        {
            ApplyEliteAffix(entities, enemyId, affix);
        }
    }

    /// <summary>Applies one authored affix to an already-flagged elite; bosses and non-elites keep none.</summary>
    private static void ApplyEliteAffix(EntityManager entities, int enemyId, EliteAffixDefinition affix)
    {
        ComponentPool<AIComponent> ais = entities.GetPool<AIComponent>();

        if (ais.Contains(enemyId) && ais.Get(enemyId).Role == EnemyRole.Boss)
        {
            return;
        }

        if (entities.GetPool<BossComponent>().Contains(enemyId))
        {
            return;
        }

        ComponentPool<StatsComponent> stats = entities.GetPool<StatsComponent>();

        if (!stats.Contains(enemyId))
        {
            return;
        }

        ref StatsComponent enemyStats = ref stats.Get(enemyId);
        enemyStats.MaxHealth *= affix.HealthMultiplier;
        enemyStats.CurrentHealth = enemyStats.MaxHealth;
        enemyStats.AllDamageMultiplier *= affix.DamageMultiplier;

        if (ais.Contains(enemyId))
        {
            ref AIComponent ai = ref ais.Get(enemyId);
            ai.BaseWindupDuration *= affix.WindupMultiplier;
            ai.BaseRecoveryDuration *= affix.RecoveryMultiplier;
            ai.ComboHits = Math.Max(1, ai.ComboHits + affix.BonusComboHits);
        }

        ComponentPool<VelocityComponent> velocities = entities.GetPool<VelocityComponent>();

        if (velocities.Contains(enemyId))
        {
            velocities.Get(enemyId).BaseSpeed *= affix.MoveSpeedMultiplier;
        }

        ComponentPool<SpriteComponent> sprites = entities.GetPool<SpriteComponent>();

        if (sprites.Contains(enemyId))
        {
            sprites.Get(enemyId).Tint = affix.Tint;
        }

        entities.AddComponent(enemyId, new EliteAffixComponent
        {
            AffixId = affix.Id,
            NameKey = affix.NameKey,
            Tint = affix.Tint,
            LeechPercent = affix.LeechPercent,
            LeechCap = affix.LeechCap,
        });
    }

    /// <summary>Maps an enemy archetype to its combat faction.</summary>
    public static Faction GetFaction(EnemyArchetype archetype)
    {
        return archetype switch
        {
            EnemyArchetype.Beast => Faction.HostileBeast,
            EnemyArchetype.Human => Faction.HostileBandit,
            EnemyArchetype.Monster => Faction.HostileMonster,
            _ => Faction.NeutralNPC,
        };
    }

    private static ClassFileDto? ReadClassFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<ClassFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Class data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Class data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Class data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreateDefinition(
        ClassDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out ClassDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping class entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        if (!Enum.TryParse(dto.DefensiveStyle, ignoreCase: true, out DefensiveStyle defensiveStyle)
            || !Enum.IsDefined(defensiveStyle))
        {
            warn($"Skipping class '{dto.Id}' in {path}: unknown defensive style '{dto.DefensiveStyle}'.");
            return false;
        }

        if (dto.MaxHealth <= 0f || dto.MaxStamina <= 0f || dto.StaminaRegenRate < 0f)
        {
            warn($"Skipping class '{dto.Id}' in {path}: maxHealth and maxStamina must be positive and staminaRegenRate cannot be negative.");
            return false;
        }

        if (dto.NextLevelXP <= 0)
        {
            warn($"Skipping class '{dto.Id}' in {path}: 'nextLevelXP' must be positive.");
            return false;
        }

        if (dto.StartingGold < 0)
        {
            warn($"Skipping class '{dto.Id}' in {path}: 'startingGold' cannot be negative.");
            return false;
        }

        string[] weaponAffinities = CopyWeaponAffinities(dto.WeaponAffinities);

        definition = new ClassDefinition
        {
            Id = dto.Id.Trim(),
            DefensiveStyle = defensiveStyle,
            WeaponAffinities = weaponAffinities,
            Strength = dto.Strength,
            Dexterity = dto.Dexterity,
            Vitality = dto.Vitality,
            Endurance = dto.Endurance,
            MaxHealth = dto.MaxHealth,
            MaxStamina = dto.MaxStamina,
            StaminaRegenRate = dto.StaminaRegenRate,
            NextLevelXP = dto.NextLevelXP,
            StartingGold = dto.StartingGold,
        };

        return true;
    }

    private static EnemyFileDto? ReadEnemyFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<EnemyFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Enemy data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Enemy data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Enemy data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreateEnemyDefinition(
        EnemyDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out EnemyDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping enemy entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        string id = dto.Id.Trim();

        if (!Enum.TryParse(dto.Archetype, ignoreCase: true, out EnemyArchetype archetype)
            || !Enum.IsDefined(archetype))
        {
            warn($"Skipping enemy '{id}' in {path}: unknown archetype '{dto.Archetype}'.");
            return false;
        }

        if (dto.MaxHealth <= 0f || dto.MoveSpeed <= 0f)
        {
            warn($"Skipping enemy '{id}' in {path}: 'maxHealth' and 'moveSpeed' must be positive.");
            return false;
        }

        if (dto.AggroRange <= 0f || dto.AttackRange <= 0f || dto.AttackRange > dto.AggroRange)
        {
            warn($"Skipping enemy '{id}' in {path}: 'attackRange' must be positive and not larger than 'aggroRange'.");
            return false;
        }

        if (dto.WindupDuration <= 0f || dto.ActiveDuration <= 0f || dto.RecoveryDuration <= 0f)
        {
            warn($"Skipping enemy '{id}' in {path}: attack phase durations must be positive.");
            return false;
        }

        if (dto.XPReward < 0)
        {
            warn($"Skipping enemy '{id}' in {path}: 'xpReward' cannot be negative.");
            return false;
        }

        if (dto.ProjectileDread < 0f)
        {
            warn($"Skipping enemy '{id}' in {path}: 'projectileDread' cannot be negative.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.DropTableId))
        {
            warn($"Skipping enemy '{id}' in {path}: missing 'dropTableId'.");
            return false;
        }

        string roleText = !string.IsNullOrWhiteSpace(dto.Role) ? dto.Role.Trim() : (dto.BehaviorId ?? string.Empty).Trim();
        EnemyRole role;

        if (roleText.Length == 0)
        {
            // Legacy entries without a role keep their old behavior: ranged enemies kite, melee enemies duel.
            role = dto.AttackRange > RangedEnemyRangeThreshold ? EnemyRole.Skirmisher : EnemyRole.Duelist;
            roleText = role.ToString();
        }
        else if (!Enum.TryParse(roleText, ignoreCase: true, out role) || !Enum.IsDefined(role))
        {
            warn($"Skipping enemy '{id}' in {path}: unknown role '{roleText}'.");
            return false;
        }

        EnemyAttackPattern attackPattern = EnemyAttackPattern.SingleStrike;

        if (!string.IsNullOrWhiteSpace(dto.AttackPattern)
            && (!Enum.TryParse(dto.AttackPattern.Trim(), ignoreCase: true, out attackPattern) || !Enum.IsDefined(attackPattern)))
        {
            warn($"Skipping enemy '{id}' in {path}: unknown attackPattern '{dto.AttackPattern}'.");
            return false;
        }

        EnemyGroupBehavior groupBehavior = EnemyGroupBehavior.Solo;

        if (!string.IsNullOrWhiteSpace(dto.GroupBehavior)
            && (!Enum.TryParse(dto.GroupBehavior.Trim(), ignoreCase: true, out groupBehavior) || !Enum.IsDefined(groupBehavior)))
        {
            warn($"Skipping enemy '{id}' in {path}: unknown groupBehavior '{dto.GroupBehavior}'.");
            return false;
        }

        float preferredRange = dto.PreferredRange ?? dto.AttackRange;
        float retreatRange = dto.RetreatRange ?? 0f;
        float guardProbability = dto.GuardProbability ?? (archetype == EnemyArchetype.Human ? 1f : 0f);
        int comboHits = dto.ComboHits ?? 1;
        float comboWindupScale = dto.ComboWindupScale ?? 1f;
        float comboRecoveryScale = dto.ComboRecoveryScale ?? 1f;

        if (!float.IsFinite(preferredRange) || preferredRange < 0f || preferredRange > dto.AggroRange)
        {
            warn($"Skipping enemy '{id}' in {path}: 'preferredRange' must be between 0 and 'aggroRange'.");
            return false;
        }

        if (!float.IsFinite(retreatRange) || retreatRange < 0f || retreatRange > dto.AttackRange)
        {
            warn($"Skipping enemy '{id}' in {path}: 'retreatRange' must be between 0 and 'attackRange'.");
            return false;
        }

        if (!float.IsFinite(guardProbability) || guardProbability < 0f || guardProbability > 1f)
        {
            warn($"Skipping enemy '{id}' in {path}: 'guardProbability' must be between 0 and 1.");
            return false;
        }

        if (comboHits < 1)
        {
            warn($"Skipping enemy '{id}' in {path}: 'comboHits' must be at least 1.");
            return false;
        }

        if (!float.IsFinite(comboWindupScale) || comboWindupScale <= 0f || !float.IsFinite(comboRecoveryScale) || comboRecoveryScale <= 0f)
        {
            warn($"Skipping enemy '{id}' in {path}: combo timing scales must be positive.");
            return false;
        }

        definition = new EnemyDefinition
        {
            Id = id,
            Archetype = archetype,
            Faction = GetFaction(archetype),
            Level = dto.Level,
            MaxHealth = dto.MaxHealth,
            Strength = dto.Strength,
            Dexterity = dto.Dexterity,
            Vitality = dto.Vitality,
            Endurance = dto.Endurance,
            MoveSpeed = dto.MoveSpeed,
            AggroRange = dto.AggroRange,
            AttackRange = dto.AttackRange,
            WindupDuration = dto.WindupDuration,
            ActiveDuration = dto.ActiveDuration,
            RecoveryDuration = dto.RecoveryDuration,
            XPReward = dto.XPReward,
            DropTableId = dto.DropTableId.Trim(),
            BiomeTags = CopyBiomeTags(dto.BiomeTags),
            ProjectileDread = dto.ProjectileDread,
            RoleId = roleText,
            Role = role,
            AttackPattern = attackPattern,
            GroupBehavior = groupBehavior,
            PreferredRange = preferredRange,
            RetreatRange = retreatRange,
            GuardProbability = guardProbability,
            ComboHits = comboHits,
            ComboWindupScale = comboWindupScale,
            ComboRecoveryScale = comboRecoveryScale,
            EnragesInLanternLight = dto.EnragesInLanternLight,
        };

        return true;
    }

    private static int ScaleEnemyInt(int value, float multiplier)
    {
        if (value <= 0 || !float.IsFinite(multiplier) || multiplier <= 0f)
        {
            return value;
        }

        return (int)MathF.Round(value * multiplier, MidpointRounding.AwayFromZero);
    }

    private static float NonNegative(float value)
    {
        return float.IsFinite(value) && value > 0f ? value : 0f;
    }

    private static string[] CopyBiomeTags(string[]? source)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<string>();
        }

        string[] copy = new string[source.Length];

        for (int i = 0; i < source.Length; i++)
        {
            copy[i] = source[i] ?? string.Empty;
        }

        return copy;
    }

    private static string[] CopyWeaponAffinities(string[]? source)
    {
        if (source is null || source.Length == 0)
        {
            return Array.Empty<string>();
        }

        string[] copy = new string[source.Length];

        for (int i = 0; i < source.Length; i++)
        {
            copy[i] = source[i] ?? string.Empty;
        }

        return copy;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[DataLoader] " + message);
    }

    private sealed class NewGamePlusDto
    {
        public int MaxTrackedCycle { get; set; } = 7;

        public float EnemyHealthMultiplierPerCycle { get; set; } = 0.35f;

        public float EnemyDamageMultiplierPerCycle { get; set; } = 0.25f;

        public float EnemyXpMultiplierPerCycle { get; set; } = 0.40f;

        public float EnemyGoldMultiplierPerCycle { get; set; } = 0.50f;

        public float DreadGainMultiplierPerCycle { get; set; } = 0.15f;
    }

    private sealed class ClassFileDto
    {
        public ClassDefinitionDto?[]? Classes { get; set; }
    }

    private sealed class EnemyFileDto
    {
        public EnemyDefinitionDto?[]? Enemies { get; set; }
    }

    private sealed class EnemyDefinitionDto
    {
        public string? Id { get; set; }

        public string? Archetype { get; set; }

        public int Level { get; set; }

        public float MaxHealth { get; set; }

        public int Strength { get; set; }

        public int Dexterity { get; set; }

        public int Vitality { get; set; }

        public int Endurance { get; set; }

        public float MoveSpeed { get; set; }

        public float AggroRange { get; set; }

        public float AttackRange { get; set; }

        public float WindupDuration { get; set; }

        public float ActiveDuration { get; set; }

        public float RecoveryDuration { get; set; }

        public int XPReward { get; set; }

        public string? DropTableId { get; set; }

        public string[]? BiomeTags { get; set; }

        public float ProjectileDread { get; set; }

        public string? Role { get; set; }

        public string? BehaviorId { get; set; }

        public string? AttackPattern { get; set; }

        public string? GroupBehavior { get; set; }

        public float? PreferredRange { get; set; }

        public float? RetreatRange { get; set; }

        public float? GuardProbability { get; set; }

        public int? ComboHits { get; set; }

        public float? ComboWindupScale { get; set; }

        public float? ComboRecoveryScale { get; set; }

        public bool EnragesInLanternLight { get; set; }
    }

    private sealed class ClassDefinitionDto
    {
        public string? Id { get; set; }

        public string? DefensiveStyle { get; set; }

        public string[]? WeaponAffinities { get; set; }

        public int Strength { get; set; }

        public int Dexterity { get; set; }

        public int Vitality { get; set; }

        public int Endurance { get; set; }

        public float MaxHealth { get; set; }

        public float MaxStamina { get; set; }

        public float StaminaRegenRate { get; set; }

        public int NextLevelXP { get; set; }

        public int StartingGold { get; set; }
    }
}
