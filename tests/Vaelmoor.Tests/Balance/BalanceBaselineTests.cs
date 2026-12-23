using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Tests.Services;

using Xunit;
using Xunit.Abstractions;

namespace Vaelmoor.Tests.Balance;

/// <summary>
/// Deterministic balance baseline for the Phase 11 vertical slice (T11.7). Every number is derived from the shipped
/// JSON data files through their real loaders, never hardcoded twice.
/// </summary>
public sealed class BalanceBaselineTests
{
    private const float PlayerAttackCycle = 0.2f + 0.12f + 0.35f;

    private static readonly (string ClassId, string WeaponId, float DamageScale)[] _classLoadouts =
    {
        ("Vanguard", "RustyBlade", 1f),
        ("Stalker", "StalkerDagger", 1f),
        ("WitchHunter", "WitchHunterCrossbow", 1f),
    };

    private readonly ITestOutputHelper _output;

    public BalanceBaselineTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void DirectRouteLevelAtBossIsInTargetRange()
    {
        ShippedData data = ShippedData.Instance;

        // Direct route: GatherGraveMoss opens AshSwamp and the boss; the boss drops the SwampHeart. Only the
        // forced objective kills and the campaign-turn-in XP are counted before the boss fight.
        int questXp = data.Quests["GatherGraveMoss"].Rewards.XP;
        int preBossKillsXp = data.Enemies["DireWolf"].XPReward + data.Enemies["MireGhoul"].XPReward;
        int level = LevelForXp(questXp + preBossKillsXp, data.Classes["Vanguard"].NextLevelXP, data.Skills.Leveling);

        _output.WriteLine($"Direct route XP before boss: {questXp + preBossKillsXp}, Vanguard level at boss: {level}");
        Assert.InRange(level, 2, 4);
    }

    [Fact]
    public void CompletionistLevelAtBossIsInTargetRange()
    {
        ShippedData data = ShippedData.Instance;

        int questXp = 0;

        foreach (QuestDefinition quest in data.Quests.Values)
        {
            questXp += quest.Rewards.XP;

            foreach (QuestBranchDefinition branch in quest.Branches)
            {
                questXp += branch.Rewards.XP;
            }
        }

        int objectiveKillsXp = (3 * data.Enemies["DireWolf"].XPReward)
            + (3 * data.Enemies["DeserterBandit"].XPReward)
            + (3 * data.Enemies["CultistAcolyte"].XPReward)
            + (5 * data.Enemies["MireGhoul"].XPReward)
            + data.Enemies["TheMireSovereign"].XPReward;

        // Representative optional kills across CursedWoods and AshSwamp before the final turn-in.
        int optionalKillsXp = (10 * data.Enemies["DireWolf"].XPReward)
            + (4 * data.Enemies["DeserterBandit"].XPReward)
            + (3 * data.Enemies["CursedStag"].XPReward)
            + (3 * data.Enemies["SwampLurker"].XPReward)
            + (2 * data.Enemies["CultistAcolyte"].XPReward);

        int total = questXp + objectiveKillsXp + optionalKillsXp;
        int level = LevelForXp(total, data.Classes["Vanguard"].NextLevelXP, data.Skills.Leveling);

        _output.WriteLine($"Completionist XP before boss: {total} (quests {questXp}, kills {objectiveKillsXp + optionalKillsXp}), level at boss: {level}");
        Assert.InRange(level, 6, 9);
        Assert.InRange(total, 2500, 6000);
    }

    [Fact]
    public void ExpectedHitsToKillAndDurationsPerEnemyRoleAreInTargetRanges()
    {
        ShippedData data = ShippedData.Instance;
        float hitDamage = CalculateMeleeDamage(data, "Vanguard", "RustyBlade", 1);
        Dictionary<EnemyRole, (int Min, int Max)> hitRanges = new()
        {
            [EnemyRole.PackFlanker] = (2, 5),
            [EnemyRole.Duelist] = (2, 6),
            [EnemyRole.Skirmisher] = (2, 5),
            [EnemyRole.Bruiser] = (3, 8),
            [EnemyRole.Charger] = (2, 6),
            [EnemyRole.Caster] = (2, 5),
            [EnemyRole.Ambusher] = (4, 10),
            [EnemyRole.Boss] = (12, 30),
        };

        foreach (EnemyDefinition enemy in data.Enemies.Values)
        {
            int hits = (int)MathF.Ceiling(enemy.MaxHealth / hitDamage);
            float ttk = hits * PlayerAttackCycle;
            _output.WriteLine($"{enemy.Id} ({enemy.Role}): {enemy.MaxHealth} HP / {hitDamage:0.##} dmg = {hits} hits, TTK {ttk:0.0}s");

            Assert.True(hitRanges.ContainsKey(enemy.Role), $"No target range for role {enemy.Role}.");
            (int min, int max) = hitRanges[enemy.Role];
            Assert.InRange(hits, min, max);

            if (enemy.Role == EnemyRole.Boss)
            {
                Assert.InRange(ttk, 8f, 30f);
            }
            else
            {
                Assert.InRange(ttk, 1f, 8f);
            }

            float enemySwing = enemy.WindupDuration + enemy.ActiveDuration + enemy.RecoveryDuration;
            Assert.InRange(enemySwing, 0.8f, 2.6f);
        }
    }

    [Theory]
    [InlineData("Vanguard", "RustyBlade", 1)]
    [InlineData("Stalker", "StalkerDagger", 1)]
    [InlineData("WitchHunter", "WitchHunterCrossbow", 1)]
    public void BossTtkPerClassIsInTargetRange(string classId, string weaponId, int upgradeLevel)
    {
        ShippedData data = ShippedData.Instance;
        EnemyDefinition boss = data.Enemies["TheMireSovereign"];
        float damage = classId == "WitchHunter"
            ? data.Items[weaponId].Damage + data.Upgrades.GetDamageBonus(weaponId, upgradeLevel)
            : CalculateMeleeDamage(data, classId, weaponId, upgradeLevel);
        int hits = (int)MathF.Ceiling(boss.MaxHealth / damage);
        float ttk = hits * PlayerAttackCycle;

        _output.WriteLine($"Boss TTK {classId} + {weaponId}+{upgradeLevel}: {damage:0.##} dmg, {hits} hits, {ttk:0.0}s");
        Assert.InRange(hits, 10, 40);
        Assert.InRange(ttk, 8f, 40f);
    }

    [Fact]
    public void WeaponUpgradesAreAffordableAlongTheSlice()
    {
        ShippedData data = ShippedData.Instance;

        foreach ((string classId, string weaponId, _) in _classLoadouts)
        {
            int cumulative = 0;

            for (int level = 1; level <= 3; level++)
            {
                Assert.True(data.Upgrades.TryGetRecipe(weaponId, level, out UpgradeRecipe recipe), $"Missing upgrade {weaponId}+{level}.");
                cumulative += recipe.GoldCost;
            }

            int startingGold = data.Classes[classId].StartingGold;

            // Level 1 upgrade is affordable from the starting purse alone.
            Assert.True(data.Upgrades.TryGetRecipe(weaponId, 1, out UpgradeRecipe first));
            Assert.True(startingGold >= first.GoldCost, $"{classId} cannot afford the first upgrade at start.");

            // The full +3 forge needs slice earnings beyond the starting purse, but stays reachable.
            Assert.True(cumulative > startingGold, $"{weaponId}+3 is trivially bought at start.");
            Assert.InRange(cumulative, 250, 600);
            _output.WriteLine($"{classId}: {weaponId}+3 total gold {cumulative}, starting gold {startingGold}");
        }

        int directGold = data.Classes["Vanguard"].StartingGold + GuaranteedGold(data, "TheMireSovereign");
        Assert.True(directGold >= 170, "Direct route gold must afford the first two upgrade steps.");

        int completionistGold = data.Classes["Vanguard"].StartingGold
            + data.Quests["BreakTheBandits"].Branches[0].Rewards.Gold
            + (3 * GuaranteedGold(data, "DireWolf"))
            + (3 * GuaranteedGold(data, "DeserterBandit"))
            + (3 * GuaranteedGold(data, "CultistAcolyte"))
            + (5 * GuaranteedGold(data, "MireGhoul"))
            + (3 * GuaranteedGold(data, "SwampLurker"))
            + GuaranteedGold(data, "TheMireSovereign");
        _output.WriteLine($"Guaranteed gold: direct {directGold}, completionist {completionistGold}");
        Assert.True(completionistGold >= 410, "Completionist gold must afford the full +3 forge.");
    }

    [Fact]
    public void FixedTelemetryScenarioRecordsReferenceValues()
    {
        EntityManager entities = new();
        EventBus events = new();
        RunTelemetry telemetry = new(entities, events);
        List<CampaignVictoryEvent> victories = new();
        events.Subscribe<CampaignVictoryEvent>(victories.Add);

        int player = entities.CreateEntity();
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock));
        InventoryComponent inventory = new() { Gold = 120 };
        entities.AddComponent(player, inventory);
        ref StatsComponent stats = ref entities.GetPool<StatsComponent>().Get(player);
        stats.LanternFuel = 100f;

        int wolf = entities.CreateEntity();
        entities.AddComponent(wolf, new StatsComponent("DireWolf", DefensiveStyle.ParryBlock));
        int boss = entities.CreateEntity();
        entities.AddComponent(boss, new StatsComponent("TheMireSovereign", DefensiveStyle.ParryBlock));
        entities.AddComponent(boss, new BossComponent("boss.mire_sovereign.name", 1, 0.5f));

        telemetry.Update(0.016f);
        events.Publish(new QuestAcceptedEvent(player, "GatherGraveMoss"));
        events.Publish(new ZoneChangedEvent("VaelmoorCamp", "ambient_camp"));
        telemetry.Update(120f);
        events.Publish(new ZoneChangedEvent("CursedWoods", "ambient_woods"));
        telemetry.Update(600f);
        events.Publish(new DamageDealtEvent(player, wolf, 63f, false, default));
        events.Publish(new EntityDiedEvent(wolf, player));
        events.Publish(new DamageDealtEvent(player, boss, 420f, false, default));
        events.Publish(new DamageDealtEvent(boss, player, 48f, false, default));
        events.Publish(new EntityDiedEvent(boss, player));
        events.Publish(new ConsumableUsedEvent(player, "HealingDraught", 40f));
        stats.LanternFuel = 55f;
        stats.CurrentDread = 62f;
        telemetry.Update(1f);
        inventory.Gold = 180;
        telemetry.Update(0.016f);
        events.Publish(new QuestCompletedEvent(player, "HeartOfTheMire", branchConfirmed: true));

        CampaignVictoryEvent victory = Assert.Single(victories);
        _output.WriteLine($"Telemetry scenario: enemies={victory.EnemiesSlain}, deaths={victory.Deaths}, damageTaken={victory.DamageTaken}, branches={victory.QuestBranches}, time={victory.PlayTimeSeconds}, zones=[{victory.ZoneTimeSummary}]");
        _output.WriteLine($"Extended counters: damageDealt={telemetry.DamageDealt}, healing={telemetry.HealingDone}, itemUses={telemetry.ItemUses}, lanternFuel={telemetry.LanternFuelConsumed}, goldEarned={telemetry.GoldEarned}, maxDread={telemetry.HighestDread}, quests={telemetry.QuestsAccepted}/{telemetry.QuestsCompleted}");

        Assert.Equal(2, victory.EnemiesSlain);
        Assert.Equal(48f, victory.DamageTaken, 3);
        Assert.Equal(1, victory.QuestBranches);
        Assert.Contains("CursedWoods 10:", victory.ZoneTimeSummary);
        Assert.Equal(483f, telemetry.DamageDealt, 3);
        Assert.Equal(40f, telemetry.HealingDone, 3);
        Assert.Equal(1, telemetry.ItemUses);
        Assert.Equal(45f, telemetry.LanternFuelConsumed, 3);
        Assert.Equal(60, telemetry.GoldEarned);
        Assert.Equal(62f, telemetry.HighestDread, 3);
        Assert.Equal(1, telemetry.QuestsAccepted);
        Assert.Equal(1, telemetry.QuestsCompleted);
        telemetry.Dispose();
    }

    private static float CalculateMeleeDamage(ShippedData data, string classId, string weaponId, int upgradeLevel)
    {
        ClassDefinition cls = data.Classes[classId];
        ItemDefinition weapon = data.Items[weaponId];
        CombatConfig combat = data.Combat;
        float damage = combat.Melee.DefaultBaseDamage
            + weapon.Damage
            + data.Upgrades.GetDamageBonus(weaponId, upgradeLevel)
            + (cls.Strength * combat.Melee.DefaultStrengthDamageScale)
            + (cls.Dexterity * combat.Melee.DefaultDexterityDamageScale);
        return MathF.Max(damage, combat.Melee.MinimumLandedDamage);
    }

    private static int GuaranteedGold(ShippedData data, string enemyId)
    {
        EnemyDefinition enemy = data.Enemies[enemyId];
        DropTableDefinition table = data.DropTables[enemy.DropTableId];
        int gold = 0;

        foreach (DropEntry drop in table.Drops)
        {
            if (string.Equals(drop.ItemId, "Gold", StringComparison.OrdinalIgnoreCase) && drop.Chance >= 1f)
            {
                gold += drop.MinQuantity;
            }
        }

        return gold;
    }

    private static int LevelForXp(int totalXp, int baseNextLevelXp, LevelingDefinition leveling)
    {
        int level = 1;
        int next = baseNextLevelXp;
        int remaining = totalXp;

        while (level < leveling.MaxLevel && remaining >= next)
        {
            remaining -= next;
            level++;
            next = Math.Max((int)MathF.Ceiling(next * leveling.NextLevelXpMultiplier), next + 1);
        }

        return level;
    }

    private sealed class ShippedData
    {
        public static ShippedData Instance { get; } = Load();

        public required IReadOnlyDictionary<string, ClassDefinition> Classes { get; init; }

        public required IReadOnlyDictionary<string, EnemyDefinition> Enemies { get; init; }

        public required IReadOnlyDictionary<string, ItemDefinition> Items { get; init; }

        public required IReadOnlyDictionary<string, DropTableDefinition> DropTables { get; init; }

        public required IReadOnlyDictionary<string, QuestDefinition> Quests { get; init; }

        public required UpgradeCatalog Upgrades { get; init; }

        public required SkillCatalog Skills { get; init; }

        public required CombatConfig Combat { get; init; }

        private static ShippedData Load()
        {
            List<string> warnings = new();
            ShippedData data = new()
            {
                Classes = DataLoader.LoadClasses(warnings.Add),
                Enemies = DataLoader.LoadEnemies(warnings.Add),
                Items = ItemLoader.LoadItems(warnings.Add),
                DropTables = DropTableLoader.LoadDropTables(warnings.Add),
                Quests = QuestLoader.LoadQuests(warnings.Add),
                Upgrades = UpgradeCatalog.Load(warnings.Add),
                Skills = SkillLoader.LoadSkills(warnings.Add),
                Combat = DataLoader.LoadCombatConfig(warnings.Add),
            };

            Assert.Empty(warnings);
            return data;
        }
    }
}
