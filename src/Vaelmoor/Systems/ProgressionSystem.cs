using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;

namespace Vaelmoor.Systems;

/// <summary>
/// Experience, leveling and class skill progression (T4.2).
/// <para>
/// Subscribes to <see cref="EntityDiedEvent"/>: when a player with a <see cref="SkillComponent"/> kills an enemy,
/// the enemy's <see cref="EnemyDefinition.XPReward"/> is added to the killer. Every full threshold raises the
/// level, grants attribute and skill points, grows the health and stamina pools from
/// <see cref="LevelingDefinition"/> and scales the next XP threshold. One death is rewarded at most once, even if
/// several combat systems publish the same event.
/// </para>
/// <para>
/// <see cref="SpendAttributePoint"/> raises one of the four attributes (Vitality and Endurance also grow the
/// matching pool), while <see cref="UnlockSkill"/> raises a rank from <c>skills.json</c> and applies that rank's
/// modifiers. The system never calls another system; XP rewards from quests use the public
/// <see cref="AwardExperience"/> entry point instead of publishing a fake death (AGENTS.md event-driven rule).
/// </para>
/// <para>
/// The death handler only iterates sparse-set pools and reuses its reward ledger, so combat frames do not allocate
/// in steady state. It runs in the same late slot as loot, after every combat system and before cleanup.
/// </para>
/// </summary>
public sealed class ProgressionSystem : ISystem, IDisposable
{
    private const int InitialRewardedCapacity = 8;

    private readonly EntityManager _entities;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<TrainingEnemyComponent> _trainingEnemies;
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
    private readonly SkillCatalog _catalog;
    private readonly EventBus _events;

    // Deaths that already paid XP. An id is forgotten once cleanup destroys the entity, so a reused id rewards again.
    private readonly List<int> _rewardedDeaths = new(InitialRewardedCapacity);

    public ProgressionSystem(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        SkillCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(catalog);

        _entities = entities;
        _events = events;
        _enemies = enemies;
        _catalog = catalog;

        _stats = entities.GetPool<StatsComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _trainingEnemies = entities.GetPool<TrainingEnemyComponent>();

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        _events.Subscribe<ExperienceRequestedEvent>(OnExperienceRequested);
    }

    /// <summary>The skill catalog and leveling rules the system applies.</summary>
    public SkillCatalog Catalog => _catalog;

    /// <summary>Number of deaths remembered by the reward ledger.</summary>
    public int RewardedDeathCount => _rewardedDeaths.Count;

    /// <summary>Forgets rewarded ids that cleanup destroyed, so recycled entity ids can reward XP again.</summary>
    public void Update(float dt)
    {
        for (int i = _rewardedDeaths.Count - 1; i >= 0; i--)
        {
            if (_entities.IsAlive(_rewardedDeaths[i]))
            {
                continue;
            }

            int last = _rewardedDeaths.Count - 1;
            _rewardedDeaths[i] = _rewardedDeaths[last];
            _rewardedDeaths.RemoveAt(last);
        }
    }

    /// <summary>Removes the death subscription. The event bus keeps no reference to the system afterwards.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _events.Unsubscribe<ExperienceRequestedEvent>(OnExperienceRequested);
        _rewardedDeaths.Clear();
    }

    private void OnExperienceRequested(ExperienceRequestedEvent evt)
    {
        AwardExperience(evt.EntityId, evt.Amount);
    }

    /// <summary>
    /// Adds experience to an entity that owns both <see cref="StatsComponent"/> and <see cref="SkillComponent"/>
    /// and resolves every threshold that the new total crosses. Returns <see langword="false"/> when the entity is
    /// missing, unknown or the amount is not positive.
    /// </summary>
    public bool AwardExperience(int entityId, int amount)
    {
        if (amount <= 0
            || !_entities.IsAlive(entityId)
            || !_stats.Contains(entityId)
            || !_skills.Contains(entityId))
        {
            return false;
        }

        ref StatsComponent stats = ref _stats.Get(entityId);
        ref SkillComponent skills = ref _skills.Get(entityId);

        long total = (long)stats.CurrentXP + amount;
        stats.CurrentXP = total > int.MaxValue ? int.MaxValue : (int)total;

        ResolveLevelUps(ref stats, ref skills);
        return true;
    }

    /// <summary>
    /// Spends one attribute point on Strength, Dexterity, Vitality or Endurance. Vitality raises maximum health and
    /// Endurance raises maximum stamina and stamina regeneration, using the data-driven leveling rules. Returns
    /// <see langword="false"/> when the entity is missing, has no points or the attribute is unknown.
    /// </summary>
    public bool SpendAttributePoint(int entityId, AttributeType attribute)
    {
        if (!_entities.IsAlive(entityId)
            || !_stats.Contains(entityId)
            || !_skills.Contains(entityId))
        {
            return false;
        }

        ref SkillComponent skills = ref _skills.Get(entityId);

        if (skills.UnspentAttributePoints <= 0 || !Enum.IsDefined(attribute))
        {
            return false;
        }

        ref StatsComponent stats = ref _stats.Get(entityId);
        LevelingDefinition leveling = _catalog.Leveling;

        switch (attribute)
        {
            case AttributeType.Strength:
                stats.Strength++;
                break;

            case AttributeType.Dexterity:
                stats.Dexterity++;
                break;

            case AttributeType.Vitality:
                stats.Vitality++;
                AddMaxHealth(ref stats, leveling.HealthPerAttributePoint);
                break;

            case AttributeType.Endurance:
                stats.Endurance++;
                AddMaxStamina(ref stats, leveling.StaminaPerAttributePoint);
                stats.StaminaRegenRate = MathF.Max(0f, stats.StaminaRegenRate + leveling.StaminaRegenPerEndurancePoint);
                break;

            default:
                return false;
        }

        skills.UnspentAttributePoints--;
        return true;
    }

    /// <summary>
    /// Spends one skill point to raise a skill of the entity's class by one rank and applies the rank's modifiers.
    /// Returns <see langword="false"/> when the entity is missing, the skill is unknown or belongs to another class,
    /// the skill is already at its maximum rank, or no skill point is available.
    /// </summary>
    public bool UnlockSkill(int entityId, string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId)
            || !_entities.IsAlive(entityId)
            || !_stats.Contains(entityId)
            || !_skills.Contains(entityId)
            || !_catalog.Skills.TryGetValue(skillId, out SkillDefinition? definition))
        {
            return false;
        }

        ref SkillComponent skills = ref _skills.Get(entityId);
        ref StatsComponent stats = ref _stats.Get(entityId);

        if (!IsAllowedForClass(in stats, definition))
        {
            return false;
        }

        if (stats.Level < definition.Tier)
        {
            return false;
        }

        // Exclusive capstones are chosen once through ChooseSkillBranch, never as a linear skill-point unlock (T22.3).
        if (!string.IsNullOrEmpty(definition.ExclusiveGroup))
        {
            return false;
        }

        if (skills.UnspentSkillPoints <= 0)
        {
            return false;
        }

        skills.UnlockedSkills.TryGetValue(definition.Id, out int rank);

        if (rank >= definition.MaxRank)
        {
            return false;
        }

        skills.UnlockedSkills[definition.Id] = rank + 1;
        skills.UnspentSkillPoints--;

        ApplySkillModifiers(entityId, ref stats, definition);
        return true;
    }

    /// <summary>
    /// Current rank of a skill for an entity, or zero when it was never unlocked, the id is blank or the entity has
    /// no <see cref="SkillComponent"/>. The component stays pure data, so the lookup lives here.
    /// </summary>
    public int GetSkillRank(int entityId, string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId) || !_skills.TryGet(entityId, out SkillComponent? skills))
        {
            return 0;
        }

        return skills.UnlockedSkills.TryGetValue(skillId, out int rank) ? rank : 0;
    }

    /// <summary>
    /// Pending either/or capstone group of the entity (T22.3): the class reached the group's tier and no option of
    /// the group is unlocked yet. Returns false when nothing is pending; groups are checked in a deterministic order.
    /// </summary>
    public bool TryGetPendingSkillBranch(int entityId, out SkillExclusiveGroup group)
    {
        group = null!;

        if (!_stats.TryGet(entityId, out StatsComponent stats) || !_skills.TryGet(entityId, out SkillComponent skills))
        {
            return false;
        }

        IReadOnlyList<SkillExclusiveGroup> groups = _catalog.ExclusiveGroups;

        for (int i = 0; i < groups.Count; i++)
        {
            SkillExclusiveGroup candidate = groups[i];

            if (!string.Equals(stats.ClassId, candidate.ClassId, StringComparison.OrdinalIgnoreCase)
                || stats.Level < candidate.Tier
                || HasUnlockedMember(skills, candidate))
            {
                continue;
            }

            group = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves an exclusive capstone choice at the tier milestone (T22.3): unlocks the chosen option at rank one for
    /// free, applies its modifiers and permanently locks the sibling option for this run. Returns false when the
    /// entity is missing, the skill is not an available exclusive option, the tier is not reached or the group was
    /// already decided.
    /// </summary>
    public bool ChooseSkillBranch(int entityId, string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId)
            || !_entities.IsAlive(entityId)
            || !_stats.Contains(entityId)
            || !_skills.Contains(entityId)
            || !_catalog.Skills.TryGetValue(skillId, out SkillDefinition? definition)
            || string.IsNullOrEmpty(definition.ExclusiveGroup))
        {
            return false;
        }

        ref SkillComponent skills = ref _skills.Get(entityId);
        ref StatsComponent stats = ref _stats.Get(entityId);

        if (!IsAllowedForClass(in stats, definition) || stats.Level < definition.Tier)
        {
            return false;
        }

        if (!TryFindExclusiveGroup(definition.ExclusiveGroup, out SkillExclusiveGroup? group)
            || !string.Equals(group.ClassId, stats.ClassId, StringComparison.OrdinalIgnoreCase)
            || HasUnlockedMember(skills, group))
        {
            return false;
        }

        skills.UnlockedSkills[definition.Id] = 1;
        ApplySkillModifiers(entityId, ref stats, definition);
        return true;
    }

    private bool TryFindExclusiveGroup(string groupId, out SkillExclusiveGroup group)
    {
        IReadOnlyList<SkillExclusiveGroup> groups = _catalog.ExclusiveGroups;

        for (int i = 0; i < groups.Count; i++)
        {
            if (string.Equals(groups[i].GroupId, groupId, StringComparison.OrdinalIgnoreCase))
            {
                group = groups[i];
                return true;
            }
        }

        group = null!;
        return false;
    }

    private static bool HasUnlockedMember(in SkillComponent skills, SkillExclusiveGroup group)
    {
        IReadOnlyList<SkillDefinition> options = group.Options;

        for (int i = 0; i < options.Count; i++)
        {
            if (skills.UnlockedSkills.TryGetValue(options[i].Id, out int rank) && rank > 0)
            {
                return true;
            }
        }

        return false;
    }

    private void OnEntityDied(EntityDiedEvent evt)
    {
        int dead = evt.EntityId;
        int killer = evt.KillerId;

        if (dead == killer
            || !_entities.IsAlive(dead)
            || !_entities.IsAlive(killer)
            || _players.Contains(dead)
            || !_skills.Contains(killer)
            || !_stats.Contains(killer))
        {
            return;
        }

        if (_trainingEnemies.Contains(dead)
            || _rewardedDeaths.Contains(dead)
            || !_stats.TryGet(dead, out StatsComponent deadStats)
            || !_enemies.TryGetValue(deadStats.ClassId, out EnemyDefinition? definition))
        {
            return;
        }

        _rewardedDeaths.Add(dead);
        int reward = deadStats.XPReward > 0 ? deadStats.XPReward : definition.XPReward;
        AwardExperience(killer, reward);
    }

    private void ResolveLevelUps(ref StatsComponent stats, ref SkillComponent skills)
    {
        LevelingDefinition leveling = _catalog.Leveling;

        while (stats.Level < leveling.MaxLevel
            && stats.NextLevelXP > 0
            && stats.CurrentXP >= stats.NextLevelXP)
        {
            stats.CurrentXP -= stats.NextLevelXP;
            stats.Level++;

            skills.UnspentAttributePoints += leveling.AttributePointsPerLevel;
            skills.UnspentSkillPoints += leveling.SkillPointsPerLevel;

            ApplyLevelGrowth(ref stats, leveling);
            stats.NextLevelXP = CalculateNextLevelXp(stats.NextLevelXP, leveling.NextLevelXpMultiplier);
        }
    }

    private static void ApplyLevelGrowth(ref StatsComponent stats, LevelingDefinition leveling)
    {
        AddMaxHealth(ref stats, leveling.HealthPerLevel);
        AddMaxStamina(ref stats, leveling.StaminaPerLevel);

        if (!leveling.HealOnLevelUp)
        {
            return;
        }

        stats.CurrentHealth = stats.MaxHealth;
        stats.CurrentStamina = stats.MaxStamina;
    }

    private static int CalculateNextLevelXp(int current, float multiplier)
    {
        if (current >= int.MaxValue)
        {
            return int.MaxValue;
        }

        float scaled = current * MathF.Max(multiplier, 1f);

        if (!float.IsFinite(scaled) || scaled >= int.MaxValue)
        {
            return int.MaxValue;
        }

        return Math.Max((int)MathF.Ceiling(scaled), current + 1);
    }

    private static bool IsAllowedForClass(in StatsComponent stats, SkillDefinition definition)
    {
        return string.IsNullOrEmpty(definition.ClassId)
            || string.Equals(stats.ClassId, definition.ClassId, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplySkillModifiers(int entityId, ref StatsComponent stats, SkillDefinition definition)
    {
        IReadOnlyList<SkillModifierDefinition> modifiers = definition.Modifiers;

        for (int i = 0; i < modifiers.Count; i++)
        {
            SkillModifierDefinition modifier = modifiers[i];
            ApplySkillModifier(entityId, ref stats, modifier.Stat, modifier.ValuePerRank);
        }
    }

    private void ApplySkillModifier(int entityId, ref StatsComponent stats, SkillStat stat, float value)
    {
        LevelingDefinition leveling = _catalog.Leveling;

        switch (stat)
        {
            case SkillStat.Strength:
                stats.Strength += ToAttributeGain(value);
                break;

            case SkillStat.Dexterity:
                stats.Dexterity += ToAttributeGain(value);
                break;

            case SkillStat.Vitality:
                int vitality = ToAttributeGain(value);
                stats.Vitality += vitality;
                AddMaxHealth(ref stats, vitality * leveling.HealthPerAttributePoint);
                break;

            case SkillStat.Endurance:
                int endurance = ToAttributeGain(value);
                stats.Endurance += endurance;
                AddMaxStamina(ref stats, endurance * leveling.StaminaPerAttributePoint);
                stats.StaminaRegenRate = MathF.Max(0f, stats.StaminaRegenRate + (endurance * leveling.StaminaRegenPerEndurancePoint));
                break;

            case SkillStat.MaxHealth:
                AddMaxHealth(ref stats, value);
                break;

            case SkillStat.MaxStamina:
                AddMaxStamina(ref stats, value);
                break;

            case SkillStat.StaminaRegenRate:
                stats.StaminaRegenRate = MathF.Max(0f, stats.StaminaRegenRate + value);
                break;

            case SkillStat.MoveSpeedPercent:
                ApplyMoveSpeedPercent(entityId, value);
                break;
        }
    }

    private void ApplyMoveSpeedPercent(int entityId, float value)
    {
        if (!_velocities.Contains(entityId))
        {
            return;
        }

        ref VelocityComponent velocity = ref _velocities.Get(entityId);
        velocity.BaseSpeed = MathF.Max(0f, velocity.BaseSpeed * (1f + value));
    }

    private static int ToAttributeGain(float value)
    {
        return (int)MathF.Round(value, MidpointRounding.AwayFromZero);
    }

    private static void AddMaxHealth(ref StatsComponent stats, float amount)
    {
        float previousMax = stats.MaxHealth;
        stats.MaxHealth = MathF.Max(0f, previousMax + amount);
        float gained = stats.MaxHealth - previousMax;

        stats.CurrentHealth = gained > 0f
            ? MathF.Min(stats.MaxHealth, stats.CurrentHealth + gained)
            : MathF.Min(stats.CurrentHealth, stats.MaxHealth);
    }

    private static void AddMaxStamina(ref StatsComponent stats, float amount)
    {
        float previousMax = stats.MaxStamina;
        stats.MaxStamina = MathF.Max(0f, previousMax + amount);
        float gained = stats.MaxStamina - previousMax;

        stats.CurrentStamina = gained > 0f
            ? MathF.Min(stats.MaxStamina, stats.CurrentStamina + gained)
            : MathF.Min(stats.CurrentStamina, stats.MaxStamina);
    }
}
