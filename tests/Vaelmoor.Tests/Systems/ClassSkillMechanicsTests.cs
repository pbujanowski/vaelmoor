using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class ClassSkillMechanicsTests
{
    private const float FrameTime = 1f / 60f;

    private static readonly Vector2 _right = new(1f, 0f);
    private static readonly Vector2 _left = new(-1f, 0f);

    [Fact]
    public void ShieldBashDamagesStaggeredAttackerOnParry()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        DefenseSystem defense = new(entities, events, input);
        MeleeCombatSystem melee = new(entities, events);

        int attacker = CreateParryEntity(entities, Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int defender = CreateParryEntity(entities, new Vector2(40f, 0f), Faction.Player, _left, DefensiveStyle.ParryBlock);
        entities.AddComponent(defender, new SkillComponent());
        entities.GetPool<SkillComponent>().Get(defender).UnlockedSkills["ShieldBash"] = 1;

        source.Keyboard = new KeyboardState(new[] { InputService.BlockKey });
        input.Update();
        defense.Update(FrameTime);

        StartAttack(entities, attacker);

        melee.Update(FrameTime);
        defense.Update(FrameTime);

        Assert.Equal(100f - 15f, entities.GetPool<StatsComponent>().Get(attacker).CurrentHealth, 3);
    }

    [Fact]
    public void ShadowVeilClearsEnemyAwarenessWhenUnlit()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        DefenseSystem defense = new(entities, events, input);

        int attacker = CreateParryEntity(entities, Vector2.Zero, Faction.HostileBeast, _right, DefensiveStyle.ParryBlock);
        int stalker = CreateParryEntity(entities, new Vector2(60f, 0f), Faction.Player, _left, DefensiveStyle.Shadowstep);
        entities.AddComponent(stalker, new SkillComponent());
        entities.GetPool<SkillComponent>().Get(stalker).UnlockedSkills["ShadowVeil"] = 1;
        entities.GetPool<StealthComponent>().Get(stalker).IsLanternLit = false;

        int enemy = entities.CreateEntity();
        entities.AddComponent(enemy, new TransformComponent(new Vector2(100f, 0f), _left));
        entities.AddComponent(enemy, new DetectionComponent());
        entities.GetPool<DetectionComponent>().Get(enemy).AwarenessMeter = 50f;
        entities.AddComponent(enemy, new FactionComponent(Faction.HostileBeast));
        entities.AddComponent(enemy, new AIComponent());

        StartAttack(entities, attacker);
        StartDodge(entities, stalker);

        source.Keyboard = new KeyboardState(new[] { InputService.DodgeKey });
        input.Update();
        defense.Update(FrameTime);

        Assert.Equal(0f, entities.GetPool<DetectionComponent>().Get(enemy).AwarenessMeter, 3);
    }

    [Fact]
    public void LanternFlareCreatesLightAndDamagesMonster()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input);

        int player = CreatePlayer(entities);
        entities.AddComponent(player, new SkillComponent());
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["LanternFlare"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;

        int monster = entities.CreateEntity();
        entities.AddComponent(monster, new TransformComponent(entities.GetPool<TransformComponent>().Get(player).Position + new Vector2(10f, 0f)));
        entities.AddComponent(monster, new FactionComponent(Faction.HostileMonster));
        entities.AddComponent(monster, new StatsComponent("Monster", DefensiveStyle.ParryBlock) { CurrentHealth = 100f, MaxHealth = 100f });

        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(1f);

        Assert.False(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);
        Assert.True(entities.GetPool<ThrownLanternComponent>().Count > 0);
        Assert.True(entities.GetPool<StatsComponent>().Get(monster).CurrentHealth < 100f);
    }

    [Fact]
    public void LanternFlareRecallRestoresPersonalLantern()
    {
        EntityManager entities = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input);

        int player = CreatePlayer(entities);
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["LanternFlare"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;

        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(0.1f);
        Assert.False(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);

        source.Keyboard = new KeyboardState();
        input.Update();
        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(0.1f);

        Assert.True(entities.GetPool<StealthComponent>().Get(player).IsLanternLit);
        Assert.Equal(0, entities.GetPool<ThrownLanternComponent>().Count);
    }

    [Fact]
    public void LanternFlareDamagesMonsterOnlyOnceOnDeath()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input, events: events);
        int deathEvents = 0;
        events.Subscribe<EntityDiedEvent>(_ => deathEvents++);

        int player = CreatePlayer(entities);
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["LanternFlare"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = true;

        int monster = entities.CreateEntity();
        entities.AddComponent(monster, new TransformComponent(new Vector2(10f, 0f)));
        entities.AddComponent(monster, new FactionComponent(Faction.HostileMonster));
        entities.AddComponent(monster, new StatsComponent("Monster", DefensiveStyle.ParryBlock) { CurrentHealth = 1f, MaxHealth = 1f });

        source.Keyboard = new KeyboardState(new[] { InputService.AbilityKey });
        input.Update();
        stealth.Update(1f);
        stealth.Update(1f);

        Assert.Equal(1, deathEvents);
    }

    [Fact]
    public void NightEyesSlowsDreadGainInDarkZone()
    {
        EntityManager entities = new();
        FakeInputSource source = new();
        InputService input = new(source);
        StealthSystem stealth = new(entities, input);

        int player = CreatePlayer(entities);
        entities.GetPool<SkillComponent>().Get(player).UnlockedSkills["NightEyes"] = 1;
        entities.GetPool<StealthComponent>().Get(player).IsLanternLit = false;
        entities.AddComponent(player, new ZoneComponent("CursedWoods", ZoneKind.Dark, "ground", "wall", "ambient"));

        stealth.Update(1f);

        Assert.Equal(StealthSystem.DreadRisePerSecond * StealthSystem.NightEyesDreadGainMultiplier, entities.GetPool<StatsComponent>().Get(player).CurrentDread, 3);
    }

    [Fact]
    public void ShippedCapstonesFormOneTierFivePairPerClass()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();

        Assert.Equal(3, catalog.ExclusiveGroups.Count);

        foreach (SkillExclusiveGroup group in catalog.ExclusiveGroups)
        {
            Assert.Equal(5, group.Tier);
            Assert.Equal(2, group.Options.Count);
            Assert.False(string.IsNullOrWhiteSpace(group.ClassId));

            for (int i = 0; i < group.Options.Count; i++)
            {
                SkillDefinition option = group.Options[i];
                Assert.Equal(group.GroupId, option.ExclusiveGroup, ignoreCase: true);
                Assert.Equal(group.ClassId, option.ClassId, ignoreCase: true);
                Assert.Equal(5, option.Tier);
                Assert.Equal(1, option.MaxRank);
                Assert.False(option.IsActive);
                Assert.NotEmpty(option.Modifiers);
            }
        }

        Assert.Contains(catalog.ExclusiveGroups, group => group.ClassId == "Vanguard");
        Assert.Contains(catalog.ExclusiveGroups, group => group.ClassId == "Stalker");
        Assert.Contains(catalog.ExclusiveGroups, group => group.ClassId == "WitchHunter");
    }

    [Fact]
    public void CapstoneIsRefusedBelowTierFiveAndOfferedAtTheMilestone()
    {
        EntityManager entities = new();
        EventBus events = new();
        SkillCatalog catalog = SkillLoader.LoadSkills();
        using ProgressionSystem progression = new(entities, events, new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase), catalog);
        SkillExclusiveGroup vanguard = FindGroup(catalog, "Vanguard");
        string optionId = vanguard.Options[0].Id;
        int player = CreateBranchPlayer(entities, "Vanguard", level: 4);

        Assert.False(progression.ChooseSkillBranch(player, optionId));
        Assert.False(progression.TryGetPendingSkillBranch(player, out _));

        Assert.True(progression.AwardExperience(player, 100));
        Assert.Equal(5, entities.GetPool<StatsComponent>().Get(player).Level);
        Assert.True(progression.TryGetPendingSkillBranch(player, out SkillExclusiveGroup pending));
        Assert.Equal(vanguard.GroupId, pending.GroupId);
        Assert.True(progression.ChooseSkillBranch(player, optionId));
        Assert.Equal(1, progression.GetSkillRank(player, optionId));
        Assert.False(progression.TryGetPendingSkillBranch(player, out _));
    }

    [Fact]
    public void EveryCapstoneBranchIsFunctionalAndLocksItsSiblingForEveryClass()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();

        foreach (SkillExclusiveGroup group in catalog.ExclusiveGroups)
        {
            for (int optionIndex = 0; optionIndex < group.Options.Count; optionIndex++)
            {
                SkillDefinition chosen = group.Options[optionIndex];
                SkillDefinition sibling = group.Options[1 - optionIndex];
                EntityManager entities = new();
                EventBus events = new();
                using ProgressionSystem progression = new(entities, events, new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase), catalog);
                int player = CreateBranchPlayer(entities, group.ClassId, level: 5, skillPoints: 1);

                Assert.True(progression.ChooseSkillBranch(player, chosen.Id));
                Assert.Equal(1, progression.GetSkillRank(player, chosen.Id));
                Assert.Equal(0, progression.GetSkillRank(player, sibling.Id));
                Assert.Equal(1, entities.GetPool<SkillComponent>().Get(player).UnspentSkillPoints);
                AssertCapstoneModifiersApplied(entities, player, chosen);

                Assert.False(progression.ChooseSkillBranch(player, sibling.Id));
                Assert.Equal(0, progression.GetSkillRank(player, sibling.Id));
                Assert.False(progression.TryGetPendingSkillBranch(player, out _));
                Assert.False(progression.UnlockSkill(player, sibling.Id));
                Assert.False(progression.UnlockSkill(player, chosen.Id));
                Assert.Equal(0, progression.GetSkillRank(player, sibling.Id));
            }
        }
    }

    [Fact]
    public void CapstoneChoicePersistsThroughSaveAndLoadAndUnchosenStaysLocked()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-capstone-" + Guid.NewGuid().ToString("N"));

        try
        {
            EntityManager entities = new();
            EventBus events = new();
            Dictionary<string, EnemyDefinition> enemies = new(StringComparer.OrdinalIgnoreCase);
            SkillCatalog catalog = SkillLoader.LoadSkills();
            using ProgressionSystem progression = new(entities, events, enemies, catalog);
            using QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase), enemies);
            InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase));
            SaveService save = new(entities, quests, inventory, directory);
            SkillExclusiveGroup stalker = FindGroup(catalog, "Stalker");
            SkillDefinition chosen = stalker.Options[0];
            SkillDefinition sibling = stalker.Options[1];
            int source = CreateBranchPlayer(entities, "Stalker", level: 5);
            Assert.True(progression.ChooseSkillBranch(source, chosen.Id));

            Assert.True(save.Save(source, "VaelmoorCamp"));
            SaveData data = Assert.IsType<SaveData>(save.Load());
            Assert.Equal(1, data.UnlockedSkills[chosen.Id]);
            Assert.False(data.UnlockedSkills.ContainsKey(sibling.Id));

            int target = CreateBranchPlayer(entities, "Stalker", level: 1);
            Assert.True(save.Apply(target, data));
            Assert.Equal(1, progression.GetSkillRank(target, chosen.Id));
            Assert.False(progression.ChooseSkillBranch(target, sibling.Id));
            Assert.False(progression.TryGetPendingSkillBranch(target, out _));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void CapstonePromptReusesTheChoiceDialogueAndConfirmsTheSelectedSkill()
    {
        EntityManager entities = new();
        EventBus events = new();
        FakeInputSource source = new();
        InputService input = new(source);
        Dictionary<string, EnemyDefinition> enemies = new(StringComparer.OrdinalIgnoreCase);
        SkillCatalog catalog = SkillLoader.LoadSkills();
        using ProgressionSystem progression = new(entities, events, enemies, catalog);
        using QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase), enemies);
        InteractionSystem interaction = new(entities, events, input, quests, progression);
        SkillExclusiveGroup group = FindGroup(catalog, "WitchHunter");
        int player = CreateBranchPlayer(entities, "WitchHunter", level: 5);

        Assert.True(progression.TryGetPendingSkillBranch(player, out SkillExclusiveGroup pending));
        Assert.True(interaction.ShowSkillBranchPrompt(player, pending));
        Assert.True(interaction.Dialogue.IsVisible);
        Assert.Equal(Vaelmoor.UI.DialogueKind.BranchChoice, interaction.Dialogue.Kind);
        Assert.Equal(2, interaction.Dialogue.Choices.Count);
        Assert.Equal(group.Options[0].Id, interaction.Dialogue.Choices[0].BranchId);
        Assert.Equal(group.Options[0].ChoiceKey, interaction.Dialogue.Choices[0].TitleKey);
        Assert.Equal(InteractionSystem.SkillBranchPromptKey, interaction.Dialogue.PromptKey);
        Assert.Equal(InteractionSystem.SkillBranchTitleKey, interaction.Dialogue.NpcNameKey);

        Assert.True(interaction.ConfirmDialogue());
        Assert.False(interaction.Dialogue.IsVisible);
        Assert.Equal(1, progression.GetSkillRank(player, group.Options[0].Id));
        Assert.False(progression.TryGetPendingSkillBranch(player, out _));
    }

    [Fact]
    public void CapstoneProseIsLocalizedInEnglishAndPolishWithAuthoredSentences()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();
        string directory = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");

        using JsonDocument english = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "en.json")));
        using JsonDocument polish = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "pl.json")));

        AssertProse(english.RootElement, polish.RootElement, InteractionSystem.SkillBranchTitleKey, minLength: 3);
        AssertProse(english.RootElement, polish.RootElement, InteractionSystem.SkillBranchPromptKey);

        foreach (SkillDefinition skill in catalog.Skills.Values)
        {
            if (string.IsNullOrEmpty(skill.ExclusiveGroup))
            {
                continue;
            }

            string enName = AssertProse(english.RootElement, polish.RootElement, skill.NameKey, minLength: 3);
            AssertProse(english.RootElement, polish.RootElement, skill.DescriptionKey);
            AssertProse(english.RootElement, polish.RootElement, skill.ChoiceKey);
            Assert.NotEqual(enName, polish.RootElement.GetProperty(skill.NameKey).GetString());
        }
    }

    [Fact]
    public void CapstoneOfferLeavesLevelingPlacementMathUnchanged()
    {
        SkillCatalog catalog = SkillLoader.LoadSkills();
        LevelingDefinition leveling = catalog.Leveling;

        Assert.Equal(2, leveling.AttributePointsPerLevel);
        Assert.Equal(1, leveling.SkillPointsPerLevel);
        Assert.Equal(8f, leveling.HealthPerLevel);
        Assert.Equal(5f, leveling.StaminaPerLevel);
        Assert.Equal(30, leveling.MaxLevel);
        Assert.Equal(1.5f, leveling.NextLevelXpMultiplier);

        foreach (SkillDefinition skill in catalog.Skills.Values)
        {
            if (string.IsNullOrEmpty(skill.ExclusiveGroup))
            {
                Assert.Equal(1, skill.Tier);
            }
        }

        EntityManager entities = new();
        EventBus events = new();
        using ProgressionSystem progression = new(entities, events, new Dictionary<string, EnemyDefinition>(StringComparer.OrdinalIgnoreCase), catalog);
        int player = CreateBranchPlayer(entities, "Vanguard", level: 1, nextLevelXp: 100);

        Assert.True(progression.AwardExperience(player, 813));

        StatsComponent stats = entities.GetPool<StatsComponent>().Get(player);
        SkillComponent skills = entities.GetPool<SkillComponent>().Get(player);
        Assert.Equal(5, stats.Level);
        Assert.Equal(0, stats.CurrentXP);
        Assert.Equal(507, stats.NextLevelXP);
        Assert.Equal(8, skills.UnspentAttributePoints);
        Assert.Equal(4, skills.UnspentSkillPoints);
        Assert.Equal(132f, stats.MaxHealth, 3);
        Assert.Equal(120f, stats.MaxStamina, 3);

        Assert.True(progression.TryGetPendingSkillBranch(player, out SkillExclusiveGroup pending));
        Assert.True(progression.ChooseSkillBranch(player, pending.Options[0].Id));
        Assert.Equal(4, skills.UnspentSkillPoints);
    }

    private static SkillExclusiveGroup FindGroup(SkillCatalog catalog, string classId)
    {
        for (int i = 0; i < catalog.ExclusiveGroups.Count; i++)
        {
            if (string.Equals(catalog.ExclusiveGroups[i].ClassId, classId, StringComparison.OrdinalIgnoreCase))
            {
                return catalog.ExclusiveGroups[i];
            }
        }

        throw new InvalidOperationException("No exclusive group for " + classId);
    }

    private static void AssertCapstoneModifiersApplied(EntityManager entities, int player, SkillDefinition definition)
    {
        StatsComponent stats = entities.GetPool<StatsComponent>().Get(player);
        float baseSpeed = entities.GetPool<VelocityComponent>().Get(player).BaseSpeed;

        foreach (SkillModifierDefinition modifier in definition.Modifiers)
        {
            switch (modifier.Stat)
            {
                case SkillStat.Strength:
                    Assert.Equal(5f + modifier.ValuePerRank, stats.Strength, 3);
                    break;
                case SkillStat.Dexterity:
                    Assert.Equal(5f + modifier.ValuePerRank, stats.Dexterity, 3);
                    break;
                case SkillStat.MaxHealth:
                    Assert.Equal(100f + modifier.ValuePerRank, stats.MaxHealth, 3);
                    break;
                case SkillStat.MaxStamina:
                    Assert.Equal(100f + modifier.ValuePerRank, stats.MaxStamina, 3);
                    break;
                case SkillStat.StaminaRegenRate:
                    Assert.Equal(10f + modifier.ValuePerRank, stats.StaminaRegenRate, 3);
                    break;
                case SkillStat.MoveSpeedPercent:
                    Assert.Equal(180f * (1f + modifier.ValuePerRank), baseSpeed, 3);
                    break;
                default:
                    throw new InvalidOperationException("Unexpected capstone modifier " + modifier.Stat);
            }
        }
    }

    private static string AssertProse(JsonElement english, JsonElement polish, string key, int minLength = 20)
    {
        Assert.True(english.TryGetProperty(key, out JsonElement enValue), $"Missing key '{key}' in en.json.");
        Assert.True(polish.TryGetProperty(key, out JsonElement plValue), $"Missing key '{key}' in pl.json.");
        string en = enValue.GetString() ?? string.Empty;
        string pl = plValue.GetString() ?? string.Empty;
        Assert.False(string.IsNullOrWhiteSpace(en));
        Assert.False(string.IsNullOrWhiteSpace(pl));
        Assert.True(en.Length >= minLength, $"Prose for '{key}' is too short in en.json.");
        Assert.True(pl.Length >= minLength, $"Prose for '{key}' is too short in pl.json.");
        return en;
    }

    private static int CreateBranchPlayer(EntityManager entities, string classId, int level, int skillPoints = 0, int nextLevelXp = 100)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new VelocityComponent(180f));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent(classId, DefensiveStyle.ParryBlock)
        {
            Level = level,
            NextLevelXP = nextLevelXp,
            Strength = 5,
            Dexterity = 5,
            Vitality = 5,
            Endurance = 5,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            StaminaRegenRate = 10f,
        });
        entities.AddComponent(player, new SkillComponent(0, skillPoints));
        entities.AddComponent(player, new InventoryComponent());
        entities.AddComponent(player, new EquipmentComponent());
        return player;
    }

    private static int CreateParryEntity(EntityManager entities, Vector2 position, Faction faction, Vector2 facing, DefensiveStyle style)
    {
        int entity = entities.CreateEntity();
        entities.AddComponent(entity, new TransformComponent(position, facing));
        entities.AddComponent(entity, new ActionStateComponent(ActionState.Blocking, ActionPhase.None));
        entities.AddComponent(entity, new VelocityComponent(100f));
        entities.AddComponent(entity, new StatsComponent(style.ToString(), style) { CurrentHealth = 100f, MaxHealth = 100f, CurrentStamina = 100f, MaxStamina = 100f });
        entities.AddComponent(entity, new FactionComponent(faction));
        entities.AddComponent(entity, new DefenseComponent(style));
        entities.AddComponent(entity, new StealthComponent());
        if (faction == Faction.Player)
        {
            entities.AddComponent(entity, new PlayerTagComponent());
        }
        return entity;
    }

    private static void SettleBlock(EntityManager entities, InputService input, FakeInputSource source, DefenseSystem defense)
    {
        source.Keyboard = new KeyboardState(new[] { InputService.BlockKey });
        input.Update();
        defense.Update(FrameTime);
        defense.Update(DefenseSystem.ParryWindow + 0.01f);
    }

    private static void StartAttack(EntityManager entities, int entity)
    {
        ref ActionStateComponent state = ref entities.GetPool<ActionStateComponent>().Get(entity);
        state.CurrentState = ActionState.Attacking;
        state.CurrentPhase = ActionPhase.Active;
        state.HasHitThisSwing = false;
    }

    private static void StartDodge(EntityManager entities, int entity)
    {
        ref ActionStateComponent state = ref entities.GetPool<ActionStateComponent>().Get(entity);
        state.CurrentState = ActionState.Dodging;
        state.CurrentPhase = ActionPhase.Windup;
        state.PhaseTimer = ActionStateSystem.DodgeWindupDuration;
    }

    private static int CreatePlayer(EntityManager entities)
    {
        int player = entities.CreateEntity();
        entities.AddComponent(player, new TransformComponent(Vector2.Zero));
        entities.AddComponent(player, new VelocityComponent(100f));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("WitchHunter", DefensiveStyle.SnapShotDodge) { CurrentHealth = 100f, MaxHealth = 100f, CurrentStamina = 100f, MaxStamina = 100f, LanternFuel = 100f });
        entities.AddComponent(player, new DefenseComponent(DefensiveStyle.SnapShotDodge) { GuardCapable = true });
        entities.AddComponent(player, new StealthComponent(true));
        entities.AddComponent(player, new SkillComponent());
        return player;
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }
        public MouseState Mouse { get; set; }
        public GamePadState GamePad { get; set; }
        public InputSnapshot Poll() => new InputSnapshot { Keyboard = Keyboard, Mouse = Mouse, GamePad = GamePad };
    }
}
