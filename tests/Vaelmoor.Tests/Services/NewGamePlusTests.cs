using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class NewGamePlusTests : IDisposable
{
    private readonly string _directory;

    public NewGamePlusTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-ngplus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ShippedConfigMatchesTheAshenPilgrimageSpecification()
    {
        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig();

        Assert.Equal(7, config.MaxTrackedCycle);
        Assert.Equal(0.35f, config.EnemyHealthMultiplierPerCycle, 3);
        Assert.Equal(0.25f, config.EnemyDamageMultiplierPerCycle, 3);
        Assert.Equal(0.40f, config.EnemyXpMultiplierPerCycle, 3);
        Assert.Equal(0.50f, config.EnemyGoldMultiplierPerCycle, 3);
        Assert.Equal(0.15f, config.DreadGainMultiplierPerCycle, 3);
    }

    [Fact]
    public void DefaultsAreTheShippedValues()
    {
        NewGamePlusConfig config = DataLoader.NewGamePlusDefaults;

        Assert.Equal(7, config.MaxTrackedCycle);
        Assert.Equal(0.35f, config.GetEnemyHealthMultiplier(1) - 1f, 3);
        Assert.Equal(0.25f, config.GetEnemyDamageMultiplier(1) - 1f, 3);
        Assert.Equal(0.40f, config.GetEnemyXpMultiplier(1) - 1f, 3);
        Assert.Equal(0.50f, config.GetEnemyGoldMultiplier(1) - 1f, 3);
        Assert.Equal(0.15f, config.GetDreadGainMultiplier(1) - 1f, 3);
    }

    [Fact]
    public void MissingFileFallsBackToDefaultsWithAWarning()
    {
        List<string> warnings = new();

        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig(Path.Combine(_directory, "missing"), warnings.Add);

        Assert.Same(NewGamePlusConfig.Default, config);
        Assert.Single(warnings);
        Assert.Contains("not found", warnings[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidJsonFallsBackToDefaultsWithAWarning()
    {
        File.WriteAllText(Path.Combine(_directory, DataLoader.NewGamePlusFileName), "{ not json");
        List<string> warnings = new();

        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig(_directory, warnings.Add);

        Assert.Same(NewGamePlusConfig.Default, config);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingFieldsUseTheDocumentedDefaults()
    {
        File.WriteAllText(Path.Combine(_directory, DataLoader.NewGamePlusFileName), "{}");

        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig(_directory);

        Assert.Equal(7, config.MaxTrackedCycle);
        Assert.Equal(0.35f, config.EnemyHealthMultiplierPerCycle, 3);
        Assert.Equal(0.25f, config.EnemyDamageMultiplierPerCycle, 3);
        Assert.Equal(0.40f, config.EnemyXpMultiplierPerCycle, 3);
        Assert.Equal(0.50f, config.EnemyGoldMultiplierPerCycle, 3);
        Assert.Equal(0.15f, config.DreadGainMultiplierPerCycle, 3);
    }

    [Fact]
    public void NegativeValuesAreClampedToZero()
    {
        File.WriteAllText(
            Path.Combine(_directory, DataLoader.NewGamePlusFileName),
            """
            {
              "maxTrackedCycle": -4,
              "enemyHealthMultiplierPerCycle": -0.5,
              "enemyDamageMultiplierPerCycle": 0.25,
              "enemyXpMultiplierPerCycle": -1,
              "enemyGoldMultiplierPerCycle": 0,
              "dreadGainMultiplierPerCycle": 0.15
            }
            """);

        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig(_directory);

        Assert.Equal(0, config.MaxTrackedCycle);
        Assert.Equal(0f, config.EnemyHealthMultiplierPerCycle);
        Assert.Equal(0.25f, config.EnemyDamageMultiplierPerCycle, 3);
        Assert.Equal(0f, config.EnemyXpMultiplierPerCycle);
        Assert.Equal(0f, config.EnemyGoldMultiplierPerCycle);
        Assert.Equal(1f, config.GetEnemyHealthMultiplier(5), 5);
        Assert.Equal(1f, config.GetEnemyDamageMultiplier(5), 5);
        Assert.Equal(0, config.ClampCycle(5));
    }

    [Fact]
    public void MultipliersScaleLinearlyAndClampAtTheMaximumTrackedCycle()
    {
        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig();

        Assert.Equal(1f, config.GetEnemyHealthMultiplier(0), 5);
        Assert.Equal(1f, config.GetEnemyDamageMultiplier(0), 5);
        Assert.Equal(1f, config.GetEnemyXpMultiplier(0), 5);
        Assert.Equal(1f, config.GetEnemyGoldMultiplier(0), 5);
        Assert.Equal(1f, config.GetDreadGainMultiplier(0), 5);

        Assert.Equal(1.35f, config.GetEnemyHealthMultiplier(1), 5);
        Assert.Equal(1.25f, config.GetEnemyDamageMultiplier(1), 5);
        Assert.Equal(1.40f, config.GetEnemyXpMultiplier(1), 5);
        Assert.Equal(1.50f, config.GetEnemyGoldMultiplier(1), 5);
        Assert.Equal(1.15f, config.GetDreadGainMultiplier(1), 5);

        Assert.Equal(1f + (0.35f * 7), config.GetEnemyHealthMultiplier(7), 5);
        Assert.Equal(config.GetEnemyHealthMultiplier(7), config.GetEnemyHealthMultiplier(8), 5);
        Assert.Equal(config.GetEnemyDamageMultiplier(7), config.GetEnemyDamageMultiplier(100), 5);
        Assert.Equal(config.GetEnemyXpMultiplier(7), config.GetEnemyXpMultiplier(99), 5);
        Assert.Equal(config.GetEnemyGoldMultiplier(7), config.GetEnemyGoldMultiplier(50), 5);
        Assert.Equal(config.GetDreadGainMultiplier(7), config.GetDreadGainMultiplier(12), 5);

        Assert.Equal(1f, config.GetEnemyHealthMultiplier(-3), 5);
        Assert.Equal(config.GetEnemyGoldMultiplier(7), config.GetEnemyGoldMultiplier(int.MaxValue), 5);
    }

    [Fact]
    public void SpawnEnemyAppliesHealthDamageXpAndGoldScaling()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        EnemyDefinition wolf = enemies["DireWolf"];
        EntityManager entities = new();
        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig();

        int baseWolf = DataLoader.SpawnEnemy(entities, wolf, Vector2.Zero, newGamePlus: config);
        StatsComponent baseStats = entities.GetPool<StatsComponent>().Get(baseWolf);

        Assert.Equal(60f, baseStats.MaxHealth, 3);
        Assert.Equal(60f, baseStats.CurrentHealth, 3);
        Assert.Equal(8, baseStats.Strength);
        Assert.Equal(12, baseStats.Dexterity);
        Assert.Equal(25, baseStats.XPReward);
        Assert.Equal(1f, baseStats.GoldDropMultiplier, 3);
        Assert.Equal(1f, baseStats.AllDamageMultiplier, 3);

        int cycleOneWolf = DataLoader.SpawnEnemy(entities, wolf, Vector2.Zero, 1, config);
        StatsComponent cycleOne = entities.GetPool<StatsComponent>().Get(cycleOneWolf);

        Assert.Equal(81f, cycleOne.MaxHealth, 3);
        Assert.Equal(81f, cycleOne.CurrentHealth, 3);
        Assert.Equal(8, cycleOne.Strength);
        Assert.Equal(12, cycleOne.Dexterity);
        Assert.Equal(1.25f, cycleOne.AllDamageMultiplier, 3);
        Assert.Equal(35, cycleOne.XPReward);
        Assert.Equal(1.50f, cycleOne.GoldDropMultiplier, 3);

        int cycleSevenWolf = DataLoader.SpawnEnemy(entities, wolf, Vector2.Zero, 7, config);
        int cycleEightWolf = DataLoader.SpawnEnemy(entities, wolf, Vector2.Zero, 8, config);
        StatsComponent cycleSeven = entities.GetPool<StatsComponent>().Get(cycleSevenWolf);
        StatsComponent cycleEight = entities.GetPool<StatsComponent>().Get(cycleEightWolf);

        Assert.Equal(60f * (1f + (0.35f * 7)), cycleSeven.MaxHealth, 3);
        Assert.Equal(cycleSeven.MaxHealth, cycleEight.MaxHealth, 3);
        Assert.Equal(cycleSeven.AllDamageMultiplier, cycleEight.AllDamageMultiplier, 3);
        Assert.Equal(1f + (0.25f * 7), cycleSeven.AllDamageMultiplier, 3);
        Assert.Equal(cycleSeven.XPReward, cycleEight.XPReward);
        Assert.Equal(cycleSeven.GoldDropMultiplier, cycleEight.GoldDropMultiplier, 3);
    }

    [Fact]
    public void SpawnEnemyScalesProjectileDreadForRangedEnemies()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        EnemyDefinition cultist = enemies["CultistAcolyte"];
        EntityManager entities = new();
        NewGamePlusConfig config = DataLoader.LoadNewGamePlusConfig();

        int baseCultist = DataLoader.SpawnEnemy(entities, cultist, Vector2.Zero, newGamePlus: config);
        int cycleOneCultist = DataLoader.SpawnEnemy(entities, cultist, Vector2.Zero, 1, config);

        Assert.True(entities.HasComponent<RangedWeaponComponent>(baseCultist));
        RangedWeaponComponent baseWeapon = entities.GetPool<RangedWeaponComponent>().Get(baseCultist);
        RangedWeaponComponent cycleOneWeapon = entities.GetPool<RangedWeaponComponent>().Get(cycleOneCultist);

        Assert.Equal(cultist.ProjectileDread, baseWeapon.DreadOnHit, 3);
        Assert.Equal(cultist.ProjectileDread * (1f + 0.15f), cycleOneWeapon.DreadOnHit, 3);
        // Shots keep their base damage; the NG+ damage multiplier is applied to the owner's stats when the
        // projectile hits (ProjectileSystem), so the weapon itself does not scale twice.
        Assert.Equal(baseWeapon.Damage, cycleOneWeapon.Damage, 3);
        StatsComponent baseStats = entities.GetPool<StatsComponent>().Get(baseCultist);
        StatsComponent cycleOneStats = entities.GetPool<StatsComponent>().Get(cycleOneCultist);
        Assert.Equal(1f, baseStats.AllDamageMultiplier, 3);
        Assert.Equal(1.25f, cycleOneStats.AllDamageMultiplier, 3);
    }

    [Fact]
    public void CreateEnemyStatsScalesTheRewardHookOfTheGivenCycle()
    {
        EnemyDefinition wolf = new()
        {
            Id = "DireWolf",
            MaxHealth = 100f,
            Strength = 10,
            Dexterity = 10,
            XPReward = 40,
        };
        NewGamePlusConfig config = new()
        {
            MaxTrackedCycle = 2,
            EnemyHealthMultiplierPerCycle = 0.5f,
            EnemyDamageMultiplierPerCycle = 0.25f,
            EnemyXpMultiplierPerCycle = 0.25f,
            EnemyGoldMultiplierPerCycle = 0.5f,
        };

        StatsComponent stats = DataLoader.CreateEnemyStats(wolf, 2, config);

        Assert.Equal(200f, stats.MaxHealth, 3);
        Assert.Equal(200f, stats.CurrentHealth, 3);
        Assert.Equal(10, stats.Strength);
        Assert.Equal(10, stats.Dexterity);
        Assert.Equal(1.5f, stats.AllDamageMultiplier, 3);
        Assert.Equal(60, stats.XPReward);
        Assert.Equal(2f, stats.GoldDropMultiplier, 3);
    }
}
