namespace Vaelmoor.Models;

/// <summary>
/// Persistent attribute block of the player (T5.3). Pure data: <see cref="Services.SaveService"/> copies it to and
/// from <see cref="Components.StatsComponent"/>.
/// </summary>
public sealed class AttributeSaveData
{
    public int Strength { get; set; }

    public int Dexterity { get; set; }

    public int Vitality { get; set; }

    public int Endurance { get; set; }
}

/// <summary>One saved inventory stack (T5.3).</summary>
public sealed class InventoryItemSaveData
{
    /// <summary>Identifier of the item, for example <c>HealingDraught</c>.</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>Number of items in the stack; a non-positive quantity is ignored on load.</summary>
    public int Quantity { get; set; }
}

/// <summary>Saved equipment slots (T5.3). An empty id means the slot was free.</summary>
public sealed class EquipmentSaveData
{
    public string MainHandItemId { get; set; } = string.Empty;

    public string OffHandItemId { get; set; } = string.Empty;

    public string ArmorItemId { get; set; } = string.Empty;
}

/// <summary>One saved accepted quest with its per-objective counters (T5.3).</summary>
public sealed class ActiveQuestSaveData
{
    /// <summary>Identifier of the quest, for example <c>HuntTheDireWolves</c>.</summary>
    public string QuestId { get; set; } = string.Empty;

    /// <summary>Counters parallel to the objectives of the quest definition; missing entries load as zero.</summary>
    public int[] ObjectiveProgress { get; set; } = Array.Empty<int>();
}

/// <summary>Best personal records of one class inside a save slot (T26.5).</summary>
public sealed class PersonalRecordSaveData
{
    /// <summary>Data-driven class id these records belong to, for example <c>Vanguard</c>.</summary>
    public string ClassId { get; set; } = string.Empty;

    /// <summary>Fastest completed or ended run in seconds; zero when no time was recorded.</summary>
    public float BestTimeSeconds { get; set; }

    /// <summary>Highest enemies slain in a single run.</summary>
    public int MostKills { get; set; }

    /// <summary>Highest Ashen Pilgrimage cycle reached.</summary>
    public int HighestNewGamePlusCycle { get; set; }
}

/// <summary>
/// Serializable save game of one player (T5.3). Pure data transfer object: it holds no gameplay rules and no
/// references to ECS entities, so <see cref="Services.SaveService"/> can write it with <c>System.Text.Json</c>.
/// </summary>
public sealed class SaveData
{
    /// <summary>Unique identifier of the save slot (T14.2); empty for legacy saves that are migrated on load.</summary>
    public string SlotId { get; set; } = string.Empty;

    /// <summary>UTC timestamp of the last successful save (T14.2).</summary>
    public DateTime LastSavedUtc { get; set; }

    /// <summary>Save format version written by this build (2 adds optional run summary counters, T11.7).</summary>
    public const int CurrentVersion = 2;

    /// <summary>Format version of the file; a newer file is refused instead of misread.</summary>
    public int Version { get; set; } = CurrentVersion;

    /// <summary>Data-driven class identifier, for example <c>Vanguard</c>.</summary>
    public string ClassId { get; set; } = string.Empty;

    /// <summary>Chosen character name (T10.7); old saves load it empty.</summary>
    public string PlayerName { get; set; } = string.Empty;

    /// <summary>Chosen character gender (T10.7); old saves load it as <see cref="CharacterGender.Male"/>.</summary>
    public CharacterGender Gender { get; set; } = CharacterGender.Male;

    /// <summary>Chosen appearance preset in the 0..7 range (T10.7, T12.2); old saves with 0..2 load as presets 1..3.</summary>
    public int AppearanceVariant { get; set; }

    public int Level { get; set; } = 1;

    public int CurrentXP { get; set; }

    /// <summary>Experience needed for the next level at the saved level.</summary>
    public int NextLevelXP { get; set; }

    /// <summary>Progression points the player has not spent yet.</summary>
    public int UnspentAttributePoints { get; set; }

    /// <summary>Skill points the player has not spent yet.</summary>
    public int UnspentSkillPoints { get; set; }

    public AttributeSaveData Attributes { get; set; } = new();

    /// <summary>Skill id to current rank; a missing skill has rank zero.</summary>
    public Dictionary<string, int> UnlockedSkills { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<InventoryItemSaveData> InventoryItems { get; set; } = new();

    public EquipmentSaveData EquippedItems { get; set; } = new();

    /// <summary>Coins carried by the player (T7.5); old saves load with an empty purse.</summary>
    public int Gold { get; set; }

    public List<ActiveQuestSaveData> ActiveQuests { get; set; } = new();

    /// <summary>Ids of every handed-in quest.</summary>
    public List<string> CompletedQuestIds { get; set; } = new();

    /// <summary>Ids of permanently unlocked one-way shortcut gates (T8.1); old saves load it as empty.</summary>
    public List<string> UnlockedShortcuts { get; set; } = new();

    /// <summary>Equipped cursed relic id (T8.4); empty when none.</summary>
    public string EquippedRelicId { get; set; } = string.Empty;

    /// <summary>Bestiary knowledge points keyed by archetype id (T8.4); old saves load it as empty.</summary>
    public Dictionary<string, int> BestiaryKnowledge { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Unlocked per-zone bestiary completion boon ids (T22.4); old saves load it as empty.</summary>
    public List<string> UnlockedBestiaryBoonIds { get; set; } = new();

    /// <summary>One-time migration flag for the consolidated bestiary reward track (T22.4); old saves load it as false.</summary>
    public bool BestiaryRewardsMigrated { get; set; }

    /// <summary>Permanent world flags set by branching quest resolutions (T8.2); old saves load it as empty.</summary>
    public HashSet<string> WorldFlags { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ids of the wayside shrines already used in this run (T26.4); old saves load it as empty.</summary>
    public List<string> CompletedShrineIds { get; set; } = new();

    /// <summary>Active authored ecology state per zone id, "baseline" or "shift" (T23.1); old saves load it as empty.</summary>
    public Dictionary<string, string> ZoneEcologyStates { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Deterministic run seed for zone ecology run-seed rolls (T23.1); old saves load it as zero.</summary>
    public int EcologyRunSeed { get; set; }

    /// <summary>Resolved branch ids keyed by quest id (T8.2); old saves load it as empty.</summary>
    public Dictionary<string, string> ResolvedBranches { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Camp upgrade cost multiplier (T8.2); 1.0 by default.</summary>
    public float CampUpgradeCostMultiplier { get; set; } = 1f;

    /// <summary>Permanent Dread accumulation multiplier (T8.2); 1.0 by default.</summary>
    public float DreadAccumulationMultiplier { get; set; } = 1f;

    /// <summary>Permanent lantern fuel efficiency multiplier (T8.2); 1.0 by default.</summary>
    public float LanternFuelEfficiencyMultiplier { get; set; } = 1f;

    /// <summary>Permanent all-damage multiplier (T8.2); 1.0 by default.</summary>
    public float AllDamageMultiplier { get; set; } = 1f;

    /// <summary>Permanent minimum Dread floor (T8.2); 0 by default.</summary>
    public float MinDreadFloor { get; set; }

    /// <summary>Zone of the campfire the player rested at last; empty when the player never rested.</summary>
    public string LastCampfireZoneId { get; set; } = string.Empty;

    public float CurrentHealth { get; set; }

    public float MaxHealth { get; set; }

    public float CurrentStamina { get; set; }

    public float MaxStamina { get; set; }

    public float StaminaRegenRate { get; set; }

    public float CurrentDread { get; set; }

    /// <summary>Lantern oil in the <c>0..StatsComponent.MaxLanternFuel</c> range (T6.4); old saves load with a full flask.</summary>
    public float LanternFuel { get; set; } = Vaelmoor.Components.StatsComponent.MaxLanternFuel;

    /// <summary>Ids of the Run Vows active in this run (T22.1); old saves load it as empty.</summary>
    public List<string> ActiveVowIds { get; set; } = new();

    /// <summary>Ashen Pilgrimage ascension tier of the run (T22.1); 0 for a normal run, 1..4 on NG+ cycles.</summary>
    public int AscensionTier { get; set; }

    /// <summary>Ashen Pilgrimage cycle of the run (T8.5); zero for the first run, incremented on every NG+ start.</summary>
    public int NewGamePlusCycle { get; set; }

    /// <summary>Global flag that the campaign was completed at least once (T8.5); unlocks the NG+ option.</summary>
    public bool HasCompletedCampaign { get; set; }

    /// <summary>Enemies slain during the run (T8.5).</summary>
    public int EnemiesSlain { get; set; }

    /// <summary>Parries landed during the run (T8.5).</summary>
    public int ParriesLanded { get; set; }

    /// <summary>Play time of the run in seconds (T8.5).</summary>
    public float PlayTimeSeconds { get; set; }

    /// <summary>Damage dealt by the player during the run (T11.7); old saves load it as zero.</summary>
    public float DamageDealt { get; set; }

    /// <summary>Damage taken by the player during the run (T11.7); old saves load it as zero.</summary>
    public float DamageTaken { get; set; }

    /// <summary>Health restored by consumables during the run (T11.7); old saves load it as zero.</summary>
    public float HealingDone { get; set; }

    /// <summary>Consumables used during the run (T11.7); old saves load it as zero.</summary>
    public int ItemUses { get; set; }

    /// <summary>Lantern fuel burned during the run (T11.7); old saves load it as zero.</summary>
    public float LanternFuelConsumed { get; set; }

    /// <summary>Player deaths during the run (T11.7); old saves load it as zero.</summary>
    public int Deaths { get; set; }

    /// <summary>Boss fight attempts during the run (T11.7); old saves load it as zero.</summary>
    public int BossAttempts { get; set; }

    /// <summary>Quests accepted during the run (T11.7); old saves load it as zero.</summary>
    public int QuestsAccepted { get; set; }

    /// <summary>Quests completed during the run (T11.7); old saves load it as zero.</summary>
    public int QuestsCompleted { get; set; }

    /// <summary>Gold earned during the run (T11.7); old saves load it as zero.</summary>
    public int GoldEarned { get; set; }

    /// <summary>Gold spent during the run (T11.7); old saves load it as zero.</summary>
    public int GoldSpent { get; set; }

    /// <summary>Highest Dread reached by the player during the run (T11.7); old saves load it as zero.</summary>
    public float HighestDread { get; set; }

    /// <summary>Quest branches resolved during the run (T11.7); old saves load it as zero.</summary>
    public int QuestBranchesResolved { get; set; }

    /// <summary>Seconds spent per zone id during the run (T11.7); old saves load it as empty.</summary>
    public Dictionary<string, float> ZoneTimeSeconds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>First-run hint step that was completed last (T11.4); 0 for a new game, 6 when all hints are done.</summary>
    public int OnboardingStep { get; set; }

    /// <summary>True once the first-run opening sequence was finished or skipped (T24.1); old saves load it as false.</summary>
    public bool IntroSeen { get; set; }

    /// <summary>Personal records keyed by class id inside this save slot (T26.5); old saves load it as empty.</summary>
    public Dictionary<string, PersonalRecordSaveData> ClassRecords { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}


/// <summary>Summary of one save slot shown by the save browser (T14.2).</summary>
public sealed class SaveSlotSummary
{
    public string SlotId { get; set; } = string.Empty;

    public string PlayerName { get; set; } = string.Empty;

    public string ClassId { get; set; } = string.Empty;

    public CharacterGender Gender { get; set; } = CharacterGender.Male;

    public int Level { get; set; } = 1;

    public int NewGamePlusCycle { get; set; }

    public string LastCampfireZoneId { get; set; } = string.Empty;

    public float PlayTimeSeconds { get; set; }

    public DateTime LastSavedUtc { get; set; }
}
