using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class EnemyDataLoaderTests : IDisposable
{
    private readonly string _directory;

    public EnemyDataLoaderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-enemies-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ShippedEnemiesCoverEveryArchetype()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.Equal(12, enemies.Count);
        Assert.Equal(EnemyArchetype.Monster, enemies["CryptWarden"].Archetype);
        Assert.Equal(EnemyArchetype.Monster, enemies["AshenInquisitor"].Archetype);
        Assert.Equal(EnemyArchetype.Monster, enemies["VoidShepherd"].Archetype);
        Assert.Equal(EnemyArchetype.Human, enemies["BoneShieldbearer"].Archetype);
        Assert.Equal(EnemyArchetype.Beast, enemies["DireWolf"].Archetype);
        Assert.Equal(EnemyArchetype.Human, enemies["DeserterBandit"].Archetype);
        Assert.Equal(EnemyArchetype.Human, enemies["BanditArcher"].Archetype);
        Assert.Equal(EnemyArchetype.Monster, enemies["MireGhoul"].Archetype);
        Assert.Equal(EnemyArchetype.Beast, enemies["CursedStag"].Archetype);
        Assert.Equal(EnemyArchetype.Human, enemies["CultistAcolyte"].Archetype);
        Assert.Equal(EnemyArchetype.Monster, enemies["SwampLurker"].Archetype);
        Assert.Equal(EnemyArchetype.Monster, enemies["TheMireSovereign"].Archetype);
    }

    [Fact]
    public void ShippedEnemiesHaveCompleteSchema()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        foreach (EnemyDefinition enemy in enemies.Values)
        {
            Assert.True(enemy.MaxHealth > 0f);
            Assert.True(enemy.MoveSpeed > 0f);
            Assert.True(enemy.AttackRange > 0f);
            Assert.InRange(enemy.AttackRange, 0f, enemy.AggroRange);
            Assert.True(enemy.WindupDuration > 0f);
            Assert.True(enemy.ActiveDuration > 0f);
            Assert.True(enemy.RecoveryDuration > 0f);
            Assert.True(enemy.XPReward > 0);
            Assert.False(string.IsNullOrWhiteSpace(enemy.DropTableId));
            Assert.NotEmpty(enemy.BiomeTags);
        }
    }

    [Fact]
    public void ArchetypeDecidesFaction()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.Equal(Faction.HostileBeast, enemies["DireWolf"].Faction);
        Assert.Equal(Faction.HostileBandit, enemies["DeserterBandit"].Faction);
        Assert.Equal(Faction.HostileBandit, enemies["BanditArcher"].Faction);
        Assert.Equal(Faction.HostileMonster, enemies["MireGhoul"].Faction);
    }

    [Fact]
    public void FactionForEveryArchetypeIsHostileToThePlayer()
    {
        foreach (EnemyArchetype archetype in Enum.GetValues<EnemyArchetype>())
        {
            Faction faction = DataLoader.GetFaction(archetype);

            Assert.NotEqual(Faction.Player, faction);
            Assert.True(new FactionComponent(Faction.Player).IsHostileTo(faction));
        }
    }

    [Fact]
    public void CreateAIComponentCopiesRangesAndSpawnOrigin()
    {
        EnemyDefinition wolf = DataLoader.LoadEnemies()["DireWolf"];
        Vector2 origin = new(64f, 96f);

        AIComponent ai = DataLoader.CreateAIComponent(wolf, origin);

        Assert.Equal("Beast", ai.ArchetypeId);
        Assert.Equal(AIState.Patrol, ai.State);
        Assert.Null(ai.TargetEntityId);
        Assert.Equal(origin, ai.SpawnOrigin);
        Assert.Equal(wolf.AggroRange, ai.AggroRange);
        Assert.Equal(wolf.AttackRange, ai.AttackRange);
        Assert.Equal(0f, ai.DecisionTimer);
    }

    [Fact]
    public void AshenInquisitorIsMarkedAsLanternEnraged()
    {
        EnemyDefinition inquisitor = DataLoader.LoadEnemies()["AshenInquisitor"];

        Assert.True(inquisitor.EnragesInLanternLight);
        AIComponent ai = DataLoader.CreateAIComponent(inquisitor, Vector2.Zero);
        Assert.True(ai.EnragesInLanternLight);
        Assert.Equal("boss_ashen_inquisitor", DataLoader.GetEnemyTextureKey("AshenInquisitor"));
    }

    [Fact]
    public void VoidShepherdMapsToItsBossSpriteAndBossComponent()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();
        EnemyDefinition shepherd = enemies["VoidShepherd"];

        Assert.Equal("boss_void_shepherd", DataLoader.GetEnemyTextureKey("VoidShepherd"));
        Assert.True(shepherd.MaxHealth > 0f);
        Assert.Contains("Bastion", shepherd.BiomeTags);

        EntityManager entities = new();
        int enemy = DataLoader.SpawnEnemy(entities, shepherd, Vector2.Zero);

        Assert.True(entities.GetPool<BossComponent>().TryGet(enemy, out BossComponent boss));
        Assert.Equal("boss.void_shepherd.name", boss.BossNameKey);
        Assert.Equal("boss_void_shepherd", entities.GetPool<SpriteComponent>().Get(enemy).TextureKey);
    }

    [Fact]
    public void CreateAIComponentRejectsNullDefinition()
    {
        Assert.Throws<ArgumentNullException>(() => DataLoader.CreateAIComponent(null!, Vector2.Zero));
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies();

        Assert.True(enemies.TryGetValue("direwolf", out EnemyDefinition? wolf));
        Assert.Equal("DireWolf", wolf.Id);
    }

    [Fact]
    public void LoadRejectsBlankDirectory()
    {
        Assert.Throws<ArgumentException>(() => DataLoader.LoadEnemies(" "));
    }

    [Fact]
    public void MissingFileReturnsEmptyMapAndWarns()
    {
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies =
            DataLoader.LoadEnemies(Path.Combine(_directory, "absent"), warnings.Add);

        Assert.Empty(enemies);
        Assert.Single(warnings);
        Assert.Contains(DataLoader.EnemiesFileName, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonReturnsEmptyMapAndWarns()
    {
        WriteEnemiesFile("{ not json");
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        Assert.Empty(enemies);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void MissingEnemiesArrayReturnsEmptyMapAndWarns()
    {
        WriteEnemiesFile("{}");
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        Assert.Empty(enemies);
        Assert.Single(warnings);
        Assert.Contains("'enemies'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NullEnemyEntryIsSkippedAndWarns()
    {
        WriteEnemiesFile(
            """
            {
              "enemies": [
                null,
                {
                  "id": "DireWolf",
                  "archetype": "Beast",
                  "maxHealth": 60,
                  "moveSpeed": 110,
                  "aggroRange": 220,
                  "attackRange": 42,
                  "windupDuration": 0.45,
                  "activeDuration": 0.15,
                  "recoveryDuration": 0.55,
                  "xpReward": 25,
                  "dropTableId": "DireWolfDrops"
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        Assert.Single(enemies);
        Assert.Single(warnings);
        Assert.Contains("null enemy entry", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateIdKeepsFirstDefinitionAndWarns()
    {
        WriteEnemiesFile(
            """
            {
              "enemies": [
                { "id": "DireWolf", "archetype": "Beast", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" },
                { "id": "DireWolf", "archetype": "Monster", "maxHealth": 999, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        Assert.Single(enemies);
        Assert.Equal(EnemyArchetype.Beast, enemies["DireWolf"].Archetype);
        Assert.Equal(60f, enemies["DireWolf"].MaxHealth);
        Assert.Single(warnings);
        Assert.Contains("duplicate enemy", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Moonwalk")]
    [InlineData("")]
    public void UnknownArchetypeSkipsOnlyThatEnemy(string archetype)
    {
        WriteEnemiesFile(
            $$"""
            {
              "enemies": [
                { "id": "Broken", "archetype": "{{archetype}}", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" },
                { "id": "DireWolf", "archetype": "Beast", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        Assert.Single(enemies);
        Assert.True(enemies.ContainsKey("DireWolf"));
        Assert.Single(warnings);
        Assert.Contains("unknown archetype", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 110, 220, 42, 0.45, 0.15, 0.55, 25)]      // zero health
    [InlineData(60, 0, 220, 42, 0.45, 0.15, 0.55, 25)]       // zero move speed
    [InlineData(60, 110, 0, 42, 0.45, 0.15, 0.55, 25)]       // zero aggro range
    [InlineData(60, 110, 220, 0, 0.45, 0.15, 0.55, 25)]      // zero attack range
    [InlineData(60, 110, 40, 80, 0.45, 0.15, 0.55, 25)]      // attack range beyond aggro
    [InlineData(60, 110, 220, 42, 0, 0.15, 0.55, 25)]        // zero windup
    [InlineData(60, 110, 220, 42, 0.45, 0, 0.55, 25)]        // zero active
    [InlineData(60, 110, 220, 42, 0.45, 0.15, 0, 25)]        // zero recovery
    [InlineData(60, 110, 220, 42, 0.45, 0.15, 0.55, -1)]     // negative XP
    public void InvalidValuesSkipEnemy(
        float maxHealth,
        float moveSpeed,
        float aggroRange,
        float attackRange,
        float windup,
        float active,
        float recovery,
        int xpReward)
    {
        WriteEnemiesFile(
            $$"""
            {
              "enemies": [
                {
                  "id": "Broken",
                  "archetype": "Beast",
                  "maxHealth": {{Invariant(maxHealth)}},
                  "moveSpeed": {{Invariant(moveSpeed)}},
                  "aggroRange": {{Invariant(aggroRange)}},
                  "attackRange": {{Invariant(attackRange)}},
                  "windupDuration": {{Invariant(windup)}},
                  "activeDuration": {{Invariant(active)}},
                  "recoveryDuration": {{Invariant(recovery)}},
                  "xpReward": {{xpReward}},
                  "dropTableId": "Loot"
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        Assert.Empty(enemies);
        Assert.Single(warnings);
        Assert.Contains("Skipping enemy 'Broken'", warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingDropTableSkipsEnemy(string dropTableId)
    {
        WriteEnemiesFile(
            $$"""
            {
              "enemies": [
                { "id": "Broken", "archetype": "Beast", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "{{dropTableId}}" }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        Assert.Empty(enemies);
        Assert.Single(warnings);
        Assert.Contains("missing 'dropTableId'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ValidDefinitionIsTrimmedAndCopiesBiomeTags()
    {
        WriteEnemiesFile(
            """
            {
              "enemies": [
                {
                  "id": "  MireGhoul  ",
                  "archetype": "monster",
                  "level": 4,
                  "maxHealth": 120,
                  "strength": 14,
                  "dexterity": 7,
                  "vitality": 14,
                  "endurance": 10,
                  "moveSpeed": 65,
                  "aggroRange": 180,
                  "attackRange": 46,
                  "windupDuration": 0.8,
                  "activeDuration": 0.2,
                  "recoveryDuration": 0.85,
                  "xpReward": 55,
                  "dropTableId": "  MireGhoulDrops  ",
                  "biomeTags": [ "Mire" ]
                }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, EnemyDefinition> enemies = DataLoader.LoadEnemies(_directory, warnings.Add);

        EnemyDefinition ghoul = Assert.Single(enemies).Value;
        Assert.Equal("MireGhoul", ghoul.Id);
        Assert.Equal(EnemyArchetype.Monster, ghoul.Archetype);
        Assert.Equal(Faction.HostileMonster, ghoul.Faction);
        Assert.Equal(4, ghoul.Level);
        Assert.Equal(120f, ghoul.MaxHealth);
        Assert.Equal(14, ghoul.Strength);
        Assert.Equal(7, ghoul.Dexterity);
        Assert.Equal(14, ghoul.Vitality);
        Assert.Equal(10, ghoul.Endurance);
        Assert.Equal(65f, ghoul.MoveSpeed);
        Assert.Equal(180f, ghoul.AggroRange);
        Assert.Equal(46f, ghoul.AttackRange);
        Assert.Equal(0.8f, ghoul.WindupDuration);
        Assert.Equal(0.2f, ghoul.ActiveDuration);
        Assert.Equal(0.85f, ghoul.RecoveryDuration);
        Assert.Equal(55, ghoul.XPReward);
        Assert.Equal("MireGhoulDrops", ghoul.DropTableId);
        Assert.Equal("Mire", Assert.Single(ghoul.BiomeTags));
        Assert.Empty(warnings);
    }

    [Fact]
    public void MissingBiomeTagsBecomesEmptyList()
    {
        WriteEnemiesFile(
            """
            {
              "enemies": [
                { "id": "DireWolf", "archetype": "Beast", "maxHealth": 60, "moveSpeed": 110, "aggroRange": 220, "attackRange": 42, "windupDuration": 0.45, "activeDuration": 0.15, "recoveryDuration": 0.55, "xpReward": 25, "dropTableId": "Loot" }
              ]
            }
            """);

        EnemyDefinition wolf = DataLoader.LoadEnemies(_directory)["DireWolf"];

        Assert.Empty(wolf.BiomeTags);
    }

    [Fact]
    public void SpawnEnemyAttachesEveryRuntimeComponent()
    {
        EnemyDefinition wolf = DataLoader.LoadEnemies()["DireWolf"];
        EntityManager entities = new();
        Vector2 position = new(300f, 260f);

        int enemy = DataLoader.SpawnEnemy(entities, wolf, position);

        Assert.True(entities.IsAlive(enemy));
        Assert.Equal(position, entities.GetPool<TransformComponent>().Get(enemy).Position);
        Assert.Equal(wolf.MoveSpeed, entities.GetPool<VelocityComponent>().Get(enemy).BaseSpeed);
        Assert.Equal(Faction.HostileBeast, entities.GetPool<FactionComponent>().Get(enemy).Faction);
        Assert.True(entities.GetPool<FactionComponent>().Get(enemy).IsUnaware);
        Assert.Equal(AIState.Patrol, entities.GetPool<AIComponent>().Get(enemy).State);
        Assert.Equal(wolf.MaxHealth, entities.GetPool<StatsComponent>().Get(enemy).MaxHealth);
        Assert.True(entities.HasComponent<ColliderComponent>(enemy));
        Assert.True(entities.HasComponent<SpriteComponent>(enemy));
        Assert.Equal(DataLoader.GetEnemyTextureKey("DireWolf"), entities.GetPool<SpriteComponent>().Get(enemy).TextureKey);
    }

    [Fact]
    public void SpawnEnemyDerivesDetectionRangesFromAggroRange()
    {
        EnemyDefinition wolf = DataLoader.LoadEnemies()["DireWolf"];
        EntityManager entities = new();

        int enemy = DataLoader.SpawnEnemy(entities, wolf, Vector2.Zero);
        DetectionComponent detection = entities.GetPool<DetectionComponent>().Get(enemy);

        Assert.Equal(wolf.AggroRange, detection.VisionRange);
        Assert.Equal(wolf.AggroRange * DataLoader.EnemyHearingRangeScale, detection.HearingRange, 3);
        Assert.Equal(DetectionComponent.DefaultVisionAngleDot, detection.VisionAngleDot);
        Assert.Equal(0f, detection.AwarenessMeter);
        Assert.Null(detection.SuspectedTargetId);
    }

    [Fact]
    public void SpawnEnemyCopiesTheSwingTimings()
    {
        EnemyDefinition ghoul = DataLoader.LoadEnemies()["MireGhoul"];
        EntityManager entities = new();

        int enemy = DataLoader.SpawnEnemy(entities, ghoul, Vector2.Zero);
        ActionStateComponent state = entities.GetPool<ActionStateComponent>().Get(enemy);

        Assert.Equal(ActionPhase.None, state.CurrentPhase);
        Assert.Equal(ghoul.WindupDuration, state.WindupDuration);
        Assert.Equal(ghoul.ActiveDuration, state.ActiveDuration);
        Assert.Equal(ghoul.RecoveryDuration, state.RecoveryDuration);
    }

    [Fact]
    public void SpawnEnemyGivesOnlyRangedEnemiesAWeapon()
    {
        IReadOnlyDictionary<string, EnemyDefinition> definitions = DataLoader.LoadEnemies();
        EntityManager entities = new();

        int archer = DataLoader.SpawnEnemy(entities, definitions["BanditArcher"], Vector2.Zero);
        int wolf = DataLoader.SpawnEnemy(entities, definitions["DireWolf"], Vector2.Zero);

        Assert.True(entities.HasComponent<RangedWeaponComponent>(archer));
        Assert.False(entities.HasComponent<RangedWeaponComponent>(wolf));
        Assert.Equal(definitions["BanditArcher"].AttackRange, entities.GetPool<RangedWeaponComponent>().Get(archer).MaxRange);
    }

    [Fact]
    public void SpawnEnemyRejectsNullArguments()
    {
        EnemyDefinition wolf = DataLoader.LoadEnemies()["DireWolf"];

        Assert.Throws<ArgumentNullException>(() => DataLoader.SpawnEnemy(null!, wolf, Vector2.Zero));
        Assert.Throws<ArgumentNullException>(() => DataLoader.SpawnEnemy(new EntityManager(), null!, Vector2.Zero));
    }

    private static string Invariant(float value)
    {
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private void WriteEnemiesFile(string json)
    {
        File.WriteAllText(Path.Combine(_directory, DataLoader.EnemiesFileName), json);
    }
}
