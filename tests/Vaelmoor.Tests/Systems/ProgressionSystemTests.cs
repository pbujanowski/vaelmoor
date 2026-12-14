using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class ProgressionSystemTests : IDisposable
{
    private const int WolfXp = 60;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly Dictionary<string, EnemyDefinition> _enemies = new(StringComparer.OrdinalIgnoreCase);
    private readonly SkillCatalog _catalog;
    private readonly ProgressionSystem _system;

    public ProgressionSystemTests()
    {
        _enemies["DireWolf"] = new EnemyDefinition
        {
            Id = "DireWolf",
            XPReward = WolfXp,
        };
        _enemies["NoReward"] = new EnemyDefinition
        {
            Id = "NoReward",
            XPReward = 0,
        };

        _catalog = new SkillCatalog(
            new Dictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                ["SwordMastery"] = Skill("SwordMastery", "Vanguard", SkillKind.Passive, maxRank: 5,
                    Modifier(SkillStat.Strength, 1f),
                    Modifier(SkillStat.MaxHealth, 4f)),
                ["Stealth"] = Skill("Stealth", "Stalker", SkillKind.Passive, maxRank: 3,
                    Modifier(SkillStat.Dexterity, 1f),
                    Modifier(SkillStat.MoveSpeedPercent, 0.1f)),
                ["CrossbowExpert"] = Skill("CrossbowExpert", "WitchHunter", SkillKind.Active, maxRank: 2,
                    activeAbilityId: "PiercingBolt",
                    Modifier(SkillStat.MaxStamina, 5f)),
                ["AnyClass"] = Skill("AnyClass", string.Empty, SkillKind.Passive, maxRank: 1,
                    Modifier(SkillStat.StaminaRegenRate, 1f)),
            },
            new LevelingDefinition
            {
                AttributePointsPerLevel = 2,
                SkillPointsPerLevel = 1,
                HealthPerLevel = 10f,
                StaminaPerLevel = 5f,
                HealthPerAttributePoint = 6f,
                StaminaPerAttributePoint = 4f,
                StaminaRegenPerEndurancePoint = 0.5f,
                NextLevelXpMultiplier = 2f,
                MaxLevel = 3,
                HealOnLevelUp = true,
            });

        _system = new ProgressionSystem(_entities, _events, _enemies, _catalog);
    }

    public void Dispose()
    {
        _system.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ProgressionSystem(null!, _events, _enemies, _catalog));
        Assert.Throws<ArgumentNullException>(() => new ProgressionSystem(_entities, null!, _enemies, _catalog));
        Assert.Throws<ArgumentNullException>(() => new ProgressionSystem(_entities, _events, null!, _catalog));
        Assert.Throws<ArgumentNullException>(() => new ProgressionSystem(_entities, _events, _enemies, null!));
    }

    [Fact]
    public void EnemyDeathAwardsExperienceToTheKiller()
    {
        int player = CreatePlayer("Vanguard");
        int enemy = CreateEnemy("DireWolf");

        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(WolfXp, GetStats(player).CurrentXP);
        Assert.Equal(1, _system.RewardedDeathCount);
    }

    [Fact]
    public void UnknownEnemyDoesNotAwardExperience()
    {
        int player = CreatePlayer("Vanguard");
        int enemy = CreateEnemy("UnknownBeast");

        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(0, GetStats(player).CurrentXP);
        Assert.Equal(0, _system.RewardedDeathCount);
    }

    [Fact]
    public void PlayerDeathDoesNotAwardExperience()
    {
        int killer = CreatePlayer("Vanguard");
        int deadPlayer = CreatePlayer("Stalker");

        _events.Publish(new EntityDiedEvent(deadPlayer, killer));

        Assert.Equal(0, GetStats(killer).CurrentXP);
    }

    [Fact]
    public void KillerWithoutSkillComponentDoesNotGainExperience()
    {
        int killer = CreateEntityWithStats("Vanguard");
        int enemy = CreateEnemy("DireWolf");

        _events.Publish(new EntityDiedEvent(enemy, killer));

        Assert.Equal(0, GetStats(killer).CurrentXP);
    }

    [Fact]
    public void DuplicateDeathEventPaysExperienceOnce()
    {
        int player = CreatePlayer("Vanguard");
        int enemy = CreateEnemy("DireWolf");

        _events.Publish(new EntityDiedEvent(enemy, player));
        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(WolfXp, GetStats(player).CurrentXP);
        Assert.Equal(1, _system.RewardedDeathCount);
    }

    [Fact]
    public void DestroyedDeathIsForgottenSoAReusedIdCanRewardAgain()
    {
        int player = CreatePlayer("Vanguard", nextLevelXp: 1_000);
        int enemy = CreateEnemy("DireWolf");

        _events.Publish(new EntityDiedEvent(enemy, player));
        _entities.DestroyEntity(enemy);
        _system.Update(0f);

        Assert.Equal(0, _system.RewardedDeathCount);

        int secondEnemy = CreateEnemy("DireWolf");
        _events.Publish(new EntityDiedEvent(secondEnemy, player));

        Assert.Equal(WolfXp * 2, GetStats(player).CurrentXP);
    }

    [Fact]
    public void ZeroRewardDeathStillCountsAsRewarded()
    {
        int player = CreatePlayer("Vanguard");
        int enemy = CreateEnemy("NoReward");

        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(0, GetStats(player).CurrentXP);
        Assert.Equal(1, _system.RewardedDeathCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void AwardExperienceRejectsNonPositiveAmounts(int amount)
    {
        int player = CreatePlayer("Vanguard");

        Assert.False(_system.AwardExperience(player, amount));
        Assert.Equal(0, GetStats(player).CurrentXP);
    }

    [Fact]
    public void AwardExperienceRejectsUnknownOrIncompleteEntities()
    {
        int incomplete = _entities.CreateEntity();
        _entities.AddComponent(incomplete, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock));

        Assert.False(_system.AwardExperience(EntityManager.InvalidEntity, 10));
        Assert.False(_system.AwardExperience(incomplete, 10));
    }

    [Fact]
    public void AwardExperienceReachesAThresholdAndLevelsUp()
    {
        int player = CreatePlayer("Vanguard");

        Assert.True(_system.AwardExperience(player, 100));

        StatsComponent stats = GetStats(player);
        SkillComponent skills = GetSkills(player);

        Assert.Equal(2, stats.Level);
        Assert.Equal(0, stats.CurrentXP);
        Assert.Equal(200, stats.NextLevelXP);
        Assert.Equal(2, skills.UnspentAttributePoints);
        Assert.Equal(1, skills.UnspentSkillPoints);
        Assert.Equal(110f, stats.MaxHealth);
        Assert.Equal(110f, stats.CurrentHealth);
        Assert.Equal(105f, stats.MaxStamina);
        Assert.Equal(105f, stats.CurrentStamina);
    }

    [Fact]
    public void AwardExperienceCanCrossSeveralThresholdsAtOnce()
    {
        int player = CreatePlayer("Vanguard");

        Assert.True(_system.AwardExperience(player, 300));

        StatsComponent stats = GetStats(player);
        SkillComponent skills = GetSkills(player);

        Assert.Equal(3, stats.Level);
        Assert.Equal(0, stats.CurrentXP);
        Assert.Equal(4, skills.UnspentAttributePoints);
        Assert.Equal(2, skills.UnspentSkillPoints);
        Assert.Equal(120f, stats.MaxHealth);
    }

    [Fact]
    public void MaximumLevelStopsFurtherLevelUps()
    {
        int player = CreatePlayer("Vanguard");

        Assert.True(_system.AwardExperience(player, 10_000));

        StatsComponent stats = GetStats(player);
        SkillComponent skills = GetSkills(player);

        Assert.Equal(3, stats.Level);
        Assert.Equal(9_700, stats.CurrentXP);
        Assert.Equal(4, skills.UnspentAttributePoints);
        Assert.Equal(2, skills.UnspentSkillPoints);
    }

    [Fact]
    public void AwardExperienceKeepsExperienceWhenNoThresholdIsSet()
    {
        int player = CreatePlayer("Vanguard", nextLevelXp: 0);

        Assert.True(_system.AwardExperience(player, 25));

        StatsComponent stats = GetStats(player);
        Assert.Equal(1, stats.Level);
        Assert.Equal(25, stats.CurrentXP);
        Assert.Equal(0, stats.NextLevelXP);
    }

    [Fact]
    public void SpendingStrengthRaisesTheAttributeOnly()
    {
        int player = CreatePlayer("Vanguard", attributePoints: 1);

        Assert.True(_system.SpendAttributePoint(player, AttributeType.Strength));

        StatsComponent stats = GetStats(player);
        Assert.Equal(0, GetSkills(player).UnspentAttributePoints);
        Assert.Equal(6, stats.Strength);
        Assert.Equal(100f, stats.MaxHealth);
    }

    [Fact]
    public void SpendingVitalityRaisesMaximumHealth()
    {
        int player = CreatePlayer("Vanguard", attributePoints: 1);

        Assert.True(_system.SpendAttributePoint(player, AttributeType.Vitality));

        StatsComponent stats = GetStats(player);
        Assert.Equal(6, stats.Vitality);
        Assert.Equal(106f, stats.MaxHealth);
        Assert.Equal(86f, stats.CurrentHealth);
    }

    [Fact]
    public void SpendingEnduranceRaisesStaminaAndRegeneration()
    {
        int player = CreatePlayer("Vanguard", attributePoints: 1);

        Assert.True(_system.SpendAttributePoint(player, AttributeType.Endurance));

        StatsComponent stats = GetStats(player);
        Assert.Equal(6, stats.Endurance);
        Assert.Equal(104f, stats.MaxStamina);
        Assert.Equal(54f, stats.CurrentStamina);
        Assert.Equal(10.5f, stats.StaminaRegenRate);
    }

    [Fact]
    public void SpendAttributePointFailsWithoutPointsOrWithAnUnknownAttribute()
    {
        int player = CreatePlayer("Vanguard");

        Assert.False(_system.SpendAttributePoint(player, AttributeType.Strength));
        Assert.False(_system.SpendAttributePoint(EntityManager.InvalidEntity, AttributeType.Strength));

        GetSkills(player).UnspentAttributePoints = 1;

        Assert.False(_system.SpendAttributePoint(player, (AttributeType)99));
        Assert.Equal(1, GetSkills(player).UnspentAttributePoints);
    }

    [Fact]
    public void UnlockSkillConsumesAPointAndAppliesItsModifiers()
    {
        int player = CreatePlayer("Vanguard", skillPoints: 1);

        Assert.True(_system.UnlockSkill(player, "SwordMastery"));

        StatsComponent stats = GetStats(player);
        SkillComponent skills = GetSkills(player);

        Assert.Equal(1, GetRank(player, "SwordMastery"));
        Assert.Equal(0, skills.UnspentSkillPoints);
        Assert.Equal(6, stats.Strength);
        Assert.Equal(104f, stats.MaxHealth);
        Assert.Equal(84f, stats.CurrentHealth);
    }

    [Fact]
    public void RepeatedRanksStackTheSameModifiers()
    {
        int player = CreatePlayer("Vanguard", skillPoints: 2);

        Assert.True(_system.UnlockSkill(player, "SwordMastery"));
        Assert.True(_system.UnlockSkill(player, "SwordMastery"));

        StatsComponent stats = GetStats(player);
        Assert.Equal(2, GetRank(player, "SwordMastery"));
        Assert.Equal(0, GetSkills(player).UnspentSkillPoints);
        Assert.Equal(7, stats.Strength);
        Assert.Equal(108f, stats.MaxHealth);
    }

    [Fact]
    public void UnlockSkillRejectsMaxRankWithoutSpendingAPoint()
    {
        int player = CreatePlayer("Vanguard", skillPoints: 1);
        GetSkills(player).UnlockedSkills["SwordMastery"] = 5;

        Assert.False(_system.UnlockSkill(player, "SwordMastery"));
        Assert.Equal(1, GetSkills(player).UnspentSkillPoints);
        Assert.Equal(5, GetRank(player, "SwordMastery"));
    }

    [Fact]
    public void UnlockSkillRejectsAnotherClassSkill()
    {
        int player = CreatePlayer("Vanguard", skillPoints: 1);

        Assert.False(_system.UnlockSkill(player, "Stealth"));
        Assert.Equal(0, GetRank(player, "Stealth"));
        Assert.Equal(1, GetSkills(player).UnspentSkillPoints);
    }

    [Fact]
    public void UnlockSkillRejectsUnknownSkillAndNoPoints()
    {
        int player = CreatePlayer("Vanguard", skillPoints: 1);

        Assert.False(_system.UnlockSkill(player, "Missing"));
        Assert.False(_system.UnlockSkill(player, string.Empty));

        Assert.True(_system.UnlockSkill(player, "SwordMastery"));
        Assert.False(_system.UnlockSkill(player, "SwordMastery"));
    }

    [Fact]
    public void SkillsWithoutAClassAreAvailableToEveryone()
    {
        int player = CreatePlayer("Stalker", skillPoints: 1);

        Assert.True(_system.UnlockSkill(player, "AnyClass"));

        Assert.Equal(11f, GetStats(player).StaminaRegenRate);
        Assert.Equal(0, GetSkills(player).UnspentSkillPoints);
    }

    [Fact]
    public void MoveSpeedModifierChangesTheBaseSpeed()
    {
        int player = CreatePlayer("Stalker", skillPoints: 1);

        Assert.True(_system.UnlockSkill(player, "Stealth"));

        Assert.Equal(198f, _entities.GetPool<VelocityComponent>().Get(player).BaseSpeed, 3);
    }

    [Fact]
    public void GetSkillRankReturnsZeroForUnknownEntities()
    {
        Assert.Equal(0, _system.GetSkillRank(EntityManager.InvalidEntity, "SwordMastery"));
    }

    [Fact]
    public void GetSkillRankReturnsTheUnlockedRankOrZeroForBlankIds()
    {
        int player = CreatePlayer("Vanguard", skillPoints: 1);
        Assert.True(_system.UnlockSkill(player, "SwordMastery"));

        Assert.Equal(1, _system.GetSkillRank(player, "SwordMastery"));
        Assert.Equal(1, _system.GetSkillRank(player, "sWoRdMaStErY"));
        Assert.Equal(0, _system.GetSkillRank(player, "Stealth"));
        Assert.Equal(0, _system.GetSkillRank(player, string.Empty));
        Assert.Equal(0, _system.GetSkillRank(player, " "));
        Assert.Equal(0, _system.GetSkillRank(player, null!));
    }

    [Fact]
    public void AwardExperienceSaturatesAtTheMaximumInsteadOfOverflowing()
    {
        int player = CreatePlayer("Vanguard", nextLevelXp: 0);

        Assert.True(_system.AwardExperience(player, int.MaxValue - 10));
        Assert.True(_system.AwardExperience(player, 100));

        Assert.Equal(int.MaxValue, GetStats(player).CurrentXP);
    }

    [Fact]
    public void DisposeUnsubscribesFromDeathEvents()
    {
        int player = CreatePlayer("Vanguard");
        int enemy = CreateEnemy("DireWolf");

        _system.Dispose();

        Assert.Equal(0, _events.SubscriberCount<EntityDiedEvent>());

        _events.Publish(new EntityDiedEvent(enemy, player));

        Assert.Equal(0, GetStats(player).CurrentXP);
    }

    private int CreatePlayer(
        string classId,
        int attributePoints = 0,
        int skillPoints = 0,
        int nextLevelXp = 100,
        float baseSpeed = 180f)
    {
        int player = _entities.CreateEntity();

        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent(classId, DefensiveStyle.ParryBlock)
        {
            Level = 1,
            CurrentXP = 0,
            NextLevelXP = nextLevelXp,
            Strength = 5,
            Dexterity = 5,
            Vitality = 5,
            Endurance = 5,
            CurrentHealth = 80f,
            MaxHealth = 100f,
            CurrentStamina = 50f,
            MaxStamina = 100f,
            StaminaRegenRate = 10f,
        });
        _entities.AddComponent(player, new SkillComponent(attributePoints, skillPoints));
        _entities.AddComponent(player, new VelocityComponent(baseSpeed));

        return player;
    }

    private int CreateEntityWithStats(string classId)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new StatsComponent(classId, DefensiveStyle.ParryBlock));
        return entity;
    }

    private int CreateEnemy(string classId)
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new StatsComponent(classId, DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 0f,
            MaxHealth = 100f,
        });
        return enemy;
    }

    private StatsComponent GetStats(int entity)
    {
        return _entities.GetPool<StatsComponent>().Get(entity);
    }

    private SkillComponent GetSkills(int entity)
    {
        return _entities.GetPool<SkillComponent>().Get(entity);
    }

    private int GetRank(int entity, string skillId)
    {
        return GetSkills(entity).UnlockedSkills.TryGetValue(skillId, out int rank) ? rank : 0;
    }

    private static SkillDefinition Skill(
        string id,
        string classId,
        SkillKind kind,
        int maxRank,
        params SkillModifierDefinition[] modifiers)
    {
        return Skill(id, classId, kind, maxRank, string.Empty, modifiers);
    }

    private static SkillDefinition Skill(
        string id,
        string classId,
        SkillKind kind,
        int maxRank,
        string activeAbilityId,
        params SkillModifierDefinition[] modifiers)
    {
        return new SkillDefinition
        {
            Id = id,
            NameKey = "skill." + id + ".name",
            DescriptionKey = "skill." + id + ".description",
            ClassId = classId,
            Kind = kind,
            MaxRank = maxRank,
            ActiveAbilityId = activeAbilityId,
            Modifiers = modifiers,
        };
    }

    private static SkillModifierDefinition Modifier(SkillStat stat, float valuePerRank)
    {
        return new SkillModifierDefinition
        {
            Stat = stat,
            ValuePerRank = valuePerRank,
        };
    }
}
