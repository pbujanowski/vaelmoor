using System.Diagnostics;
using System.Text.Json;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Systems;

namespace Vaelmoor.Services;

/// <summary>
/// Saves and loads one player slot with <c>System.Text.Json</c> (T5.3).
/// <para>
/// The file lives at <c>save_slot_1.json</c> inside
/// <c>Environment.SpecialFolder.LocalApplicationData/Vaelmoor/</c>. <see cref="Capture"/> turns the live ECS state of a
/// player into a <see cref="SaveData"/> (class, level and experience, attributes, skill ranks, inventory, equipment,
/// active and completed quests, last campfire zone, vitals), and <see cref="Apply"/> copies such a snapshot back onto
/// a player entity. Inventory and equipment go through <see cref="InventoryService"/>, so the class and hand rules are
/// checked once on load as well.
/// </para>
/// <para>
/// A missing, unreadable or malformed file never throws: it is reported through the warning sink and
/// <see cref="Load"/> returns <see langword="null"/> (AGENTS.md fallback rule). Saving is not part of the update loop,
/// so the helper lists here may allocate.
/// </para>
/// </summary>
public sealed class SaveService : IDisposable
{
    /// <summary>Item id of the retired health catalyst migrated to gold on load (T23.6).</summary>
    public const string LegacyBloodChaliceItemId = "BloodChalice";

    /// <summary>Gold paid per owned copy of the retired BloodChalice on old-save migration (T23.6).</summary>
    public const int LegacyBloodChaliceGoldConversion = 60;

    /// <summary>Legacy file name of the single save slot, used for migration (T14.2).</summary>
    public const string SaveFileName = "save_slot_1.json";

    /// <summary>Legacy file name of the single save slot, used for migration (T14.2).</summary>
    public const string LegacySaveFileName = "save_slot_1.json";

    /// <summary>Folder inside the local application data directory that holds the Vaelmoor saves (T14.2).</summary>
    public const string ApplicationFolderName = "Vaelmoor";

    /// <summary>Subfolder inside the application folder that holds the save slots (T14.2).</summary>
    public const string SavesFolderName = "Saves";

    /// <summary>Aliases for hosts and tests that expect the saves subfolder under different names (T14.2).</summary>
    public const string SavesDirectoryName = SavesFolderName;
    public const string SaveFolderName = SavesFolderName;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly EntityManager _entities;
    private readonly QuestService _quests;
    private readonly InventoryService _inventoryService;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<EquipmentComponent> _equipment;
    private readonly ComponentPool<PlayerProfileComponent> _profiles;
    private readonly ComponentPool<SpriteComponent> _sprites;
    private readonly WorldPropSystem? _worldProps;
    private readonly BestiaryService? _bestiary;
    private readonly RunTelemetry? _telemetry;
    private readonly EventBus? _events;
    private readonly ZoneEcologyService? _ecology;
    private readonly ShrineService? _shrines;
    private readonly Action<string> _warn;
    private bool _disposed;

    /// <summary>
    /// Creates the service. <paramref name="saveDirectory"/> defaults to the local application data folder; a test or
    /// another host may point it at a temporary directory instead.
    /// </summary>
    public SaveService(
        EntityManager entities,
        QuestService quests,
        InventoryService inventoryService,
        string? saveDirectory = null,
        Action<string>? warningSink = null,
        WorldPropSystem? worldProps = null,
        BestiaryService? bestiary = null,
        RunTelemetry? telemetry = null,
        EventBus? events = null,
        ZoneEcologyService? ecology = null,
        ShrineService? shrines = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(inventoryService);

        _entities = entities;
        _quests = quests;
        _inventoryService = inventoryService;
        _stats = entities.GetPool<StatsComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _equipment = entities.GetPool<EquipmentComponent>();
        _profiles = entities.GetPool<PlayerProfileComponent>();
        _sprites = entities.GetPool<SpriteComponent>();
        _worldProps = worldProps;
        _bestiary = bestiary;
        _telemetry = telemetry;
        _events = events;
        _ecology = ecology;
        _shrines = shrines;
        _warn = warningSink ?? DefaultWarningSink;

        SaveDirectory = string.IsNullOrWhiteSpace(saveDirectory)
            ? GetDefaultSaveDirectory()
            : saveDirectory;

        MigrateLegacySaves();

        if (_events is not null)
        {
            _events.Subscribe<CampaignVictoryEvent>(OnCampaignVictory);
        }
    }

    /// <summary>Ashen Pilgrimage cycle stored in the next snapshot (T8.5); zero for the first run.</summary>
    public int NewGamePlusCycle { get; set; }

    /// <summary>Ids of the Run Vows active in the run being captured or restored (T22.1).</summary>
    public List<string> ActiveVowIds { get; set; } = new();

    /// <summary>Ashen Pilgrimage ascension tier stored in the next snapshot (T22.1); zero for a normal run.</summary>
    public int AscensionTier { get; set; }

    /// <summary>Chosen character name of the active or next run (T10.7).</summary>
    public string PlayerName { get; set; } = PlayerProfileRules.NamePresets[0];

    /// <summary>Chosen character gender of the active or next run (T10.7).</summary>
    public CharacterGender PlayerGender { get; set; } = CharacterGender.Male;

    /// <summary>Chosen appearance variant in the 0..2 range (T10.7).</summary>
    public int AppearanceVariant { get; set; }

    /// <summary>True once the campaign was completed at least once; persisted across saves (T8.5).</summary>
    public bool HasCompletedCampaign { get; private set; }

    /// <summary>First-run hint step stored in the next snapshot (T11.4); 0 for a fresh run.</summary>
    public int OnboardingStep { get; set; }

    /// <summary>True once the first-run opening sequence was finished or skipped (T24.1).</summary>
    public bool IntroSeen { get; set; }


    /// <summary>Identifier of the save slot that is currently being played (T14.2).</summary>
    public string ActiveSlotId { get; set; } = string.Empty;

    /// <summary>Personal records of this slot keyed by class id (T26.5), loaded with the slot and written on save.</summary>
    public Dictionary<string, PersonalRecordSaveData> PersonalRecords { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Directory that holds the save files.</summary>
    public string SaveDirectory { get; }

    /// <summary>Full path of <c>save_slot_1.json</c>.</summary>
    public string SaveFilePath => Path.Combine(SaveDirectory, SaveFileName);

    /// <summary>True when at least one save slot exists, so the main menu can offer <c>Continue</c>.</summary>
    public bool HasSave => ListSaves().Count > 0;

    /// <summary>Save directory under <see cref="Environment.SpecialFolder.LocalApplicationData"/>.</summary>
    public static string GetDefaultSaveDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ApplicationFolderName,
            SavesFolderName);
    }

    /// <summary>
    /// Snapshot of the player state, or <see langword="null"/> when the entity is missing its stats or skills
    /// component. <paramref name="lastCampfireZoneId"/> is stored as <see cref="SaveData.LastCampfireZoneId"/>.
    /// </summary>
    public SaveData? Capture(int playerId, string lastCampfireZoneId = "")
    {
        if (!_entities.IsAlive(playerId)
            || !_stats.TryGet(playerId, out StatsComponent stats)
            || !_skills.TryGet(playerId, out SkillComponent skills))
        {
            return null;
        }

        SaveData data = new()
        {
            Version = SaveData.CurrentVersion,
            ClassId = stats.ClassId ?? string.Empty,
            PlayerName = _profiles.TryGet(playerId, out PlayerProfileComponent profile) ? profile.PlayerName : PlayerName,
            Gender = _profiles.TryGet(playerId, out profile) ? profile.Gender : PlayerGender,
            AppearanceVariant = _profiles.TryGet(playerId, out profile) ? profile.AppearanceVariant : AppearanceVariant,
            Level = stats.Level,
            CurrentXP = stats.CurrentXP,
            NextLevelXP = stats.NextLevelXP,
            UnspentAttributePoints = skills.UnspentAttributePoints,
            UnspentSkillPoints = skills.UnspentSkillPoints,
            CurrentHealth = stats.CurrentHealth,
            MaxHealth = stats.MaxHealth,
            CurrentStamina = stats.CurrentStamina,
            MaxStamina = stats.MaxStamina,
            StaminaRegenRate = stats.StaminaRegenRate,
            CurrentDread = stats.CurrentDread,
            LanternFuel = stats.LanternFuel,
            LastCampfireZoneId = lastCampfireZoneId ?? string.Empty,
            Attributes = new AttributeSaveData
            {
                Strength = stats.Strength,
                Dexterity = stats.Dexterity,
                Vitality = stats.Vitality,
                Endurance = stats.Endurance,
            },
        };

        foreach (KeyValuePair<string, int> skill in skills.UnlockedSkills)
        {
            if (!string.IsNullOrWhiteSpace(skill.Key) && skill.Value > 0)
            {
                data.UnlockedSkills[skill.Key] = skill.Value;
            }
        }

        if (_inventories.TryGet(playerId, out InventoryComponent inventory))
        {
            data.Gold = Math.Max(inventory.Gold, 0);
            data.EquippedRelicId = inventory.EquippedRelicId ?? string.Empty;

            for (int i = 0; i < inventory.Items.Count; i++)
            {
                InventorySlot slot = inventory.Items[i];

                if (slot.Quantity > 0 && !string.IsNullOrWhiteSpace(slot.ItemId))
                {
                    data.InventoryItems.Add(new InventoryItemSaveData
                    {
                        ItemId = slot.ItemId,
                        Quantity = slot.Quantity,
                    });
                }
            }
        }

        if (_equipment.TryGet(playerId, out EquipmentComponent equipment))
        {
            data.EquippedItems = new EquipmentSaveData
            {
                MainHandItemId = equipment.MainHandItemId ?? string.Empty,
                OffHandItemId = equipment.OffHandItemId ?? string.Empty,
                ArmorItemId = equipment.ArmorItemId ?? string.Empty,
            };
        }

        IReadOnlyList<ActiveQuest> activeQuests = _quests.ActiveQuests;

        for (int i = 0; i < activeQuests.Count; i++)
        {
            ActiveQuest quest = activeQuests[i];
            ReadOnlySpan<int> progress = quest.ObjectiveProgress;

            data.ActiveQuests.Add(new ActiveQuestSaveData
            {
                QuestId = quest.Definition.Id,
                ObjectiveProgress = progress.ToArray(),
            });
        }

        foreach (string questId in _quests.CompletedQuestIds)
        {
            data.CompletedQuestIds.Add(questId);
        }

        _worldProps?.CopyUnlockedShortcuts(data.UnlockedShortcuts);
        _bestiary?.CaptureKnowledge(data.BestiaryKnowledge);
        _bestiary?.CaptureUnlockedBoons(data.UnlockedBestiaryBoonIds);
        data.BestiaryRewardsMigrated = true;

        foreach (string flag in _quests.WorldFlags)
        {
            data.WorldFlags.Add(flag);
        }

        _shrines?.CopyCompletedShrineIds(data.CompletedShrineIds);

        foreach (KeyValuePair<string, string> branch in _quests.ResolvedBranches)
        {
            data.ResolvedBranches[branch.Key] = branch.Value;
        }

        if (_ecology is not null)
        {
            _ecology.CaptureStates(data.ZoneEcologyStates);
            data.EcologyRunSeed = _ecology.RunSeed;
        }

        data.CampUpgradeCostMultiplier = _quests.CampUpgradeCostMultiplier;
        data.DreadAccumulationMultiplier = stats.DreadAccumulationMultiplier;
        data.LanternFuelEfficiencyMultiplier = stats.LanternFuelEfficiencyMultiplier;
        data.AllDamageMultiplier = stats.AllDamageMultiplier;
        data.MinDreadFloor = stats.MinDreadFloor;
        data.NewGamePlusCycle = Math.Max(NewGamePlusCycle, 0);
        data.AscensionTier = VowCatalog.ClampTier(AscensionTier);

        for (int i = 0; i < ActiveVowIds.Count; i++)
        {
            string vowId = ActiveVowIds[i];

            if (!string.IsNullOrWhiteSpace(vowId) && !data.ActiveVowIds.Contains(vowId, StringComparer.OrdinalIgnoreCase))
            {
                data.ActiveVowIds.Add(vowId.Trim());
            }
        }
        data.OnboardingStep = Math.Clamp(OnboardingStep, 0, Vaelmoor.UI.OnboardingDirector.CompletedStepIndex);
        data.IntroSeen = IntroSeen;
        data.HasCompletedCampaign = HasCompletedCampaign;

        if (_telemetry is not null)
        {
            data.EnemiesSlain = _telemetry.EnemiesSlain;
            data.ParriesLanded = _telemetry.ParriesLanded;
            data.PlayTimeSeconds = _telemetry.PlayTimeSeconds;
            data.DamageDealt = _telemetry.DamageDealt;
            data.DamageTaken = _telemetry.DamageTaken;
            data.HealingDone = _telemetry.HealingDone;
            data.ItemUses = _telemetry.ItemUses;
            data.LanternFuelConsumed = _telemetry.LanternFuelConsumed;
            data.Deaths = _telemetry.Deaths;
            data.BossAttempts = _telemetry.BossAttempts;
            data.QuestsAccepted = _telemetry.QuestsAccepted;
            data.QuestsCompleted = _telemetry.QuestsCompleted;
            data.GoldEarned = _telemetry.GoldEarned;
            data.GoldSpent = _telemetry.GoldSpent;
            data.HighestDread = _telemetry.HighestDread;
            data.QuestBranchesResolved = _telemetry.QuestBranchesResolved;
            _telemetry.CopyZoneTimes(data.ZoneTimeSeconds);
        }

        PersonalRecordRules.CopyTo(data.ClassRecords, PersonalRecords);
        return data;
    }

    /// <summary>
    /// Captures the player and writes the slot. Returns <see langword="false"/> when the player has no snapshot or the
    /// file cannot be written; the warning sink names the reason.
    /// </summary>
    public bool Save(int playerId, string lastCampfireZoneId = "")
    {
        SaveData? data = Capture(playerId, lastCampfireZoneId);

        if (data is null)
        {
            _warn($"Cannot save entity {playerId}: it has no stats or skills component.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(ActiveSlotId))
        {
            ActiveSlotId = CreateNewSlotId();
        }

        data.SlotId = ActiveSlotId;
        return Save(data);
    }

    /// <summary>
    /// Compares a finished run against the personal records of its class and writes the slot only when a record
    /// improved (T26.5). The best time is the lowest positive run time, most kills and highest NG+ cycle beat the
    /// stored values. Returns <see langword="false"/> when no record changed or the file could not be written.
    /// </summary>
    public bool RecordRunOutcome(
        int playerId,
        string classId,
        float timeSeconds,
        int kills,
        int newGamePlusCycle,
        out PersonalRecordUpdate update)
    {
        update = PersonalRecordRules.Update(PersonalRecords, classId, timeSeconds, kills, newGamePlusCycle);

        if (!update.AnyImproved)
        {
            return false;
        }

        SaveData? snapshot = !string.IsNullOrWhiteSpace(ActiveSlotId) ? LoadSlot(ActiveSlotId) : null;
        snapshot ??= Capture(playerId);

        if (snapshot is null)
        {
            return false;
        }

        snapshot.ClassRecords ??= new Dictionary<string, PersonalRecordSaveData>(StringComparer.OrdinalIgnoreCase);
        PersonalRecordRules.MergeInto(snapshot.ClassRecords, PersonalRecords);
        return Save(snapshot);
    }

    /// <summary>Writes a snapshot to the slot. Creates the save directory when it is missing.</summary>
    public bool Save(SaveData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (string.IsNullOrWhiteSpace(data.SlotId))
        {
            data.SlotId = string.IsNullOrWhiteSpace(ActiveSlotId) ? CreateNewSlotId() : ActiveSlotId;
        }

        data.SlotId = NormalizeSlotId(data.SlotId);
        data.LastSavedUtc = DateTime.UtcNow;
        ActiveSlotId = data.SlotId;

        string path = GetSlotPath(data.SlotId);

        try
        {
            Directory.CreateDirectory(SaveDirectory);
            string json = JsonSerializer.Serialize(data, _jsonOptions);
            File.WriteAllText(path, json);
            return true;
        }
        catch (JsonException exception)
        {
            _warn($"Save data could not be serialized ({path}): {exception.Message}");
            return false;
        }
        catch (IOException exception)
        {
            _warn($"Save file could not be written ({path}): {exception.Message}");
            return false;
        }
        catch (UnauthorizedAccessException exception)
        {
            _warn($"Save file could not be written ({path}): {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// Reads the slot. Returns <see langword="null"/> when the file is missing, has invalid JSON, is empty or comes
    /// from a newer format.
    /// </summary>
    public static string CreateNewSlotId()
    {
        return Guid.NewGuid().ToString("N");
    }

    public IReadOnlyList<SaveSlotSummary> ListSaves()
    {
        MigrateLegacySaves();

        List<SaveSlotSummary> result = new();

        if (!Directory.Exists(SaveDirectory))
        {
            return result;
        }

        foreach (string path in Directory.EnumerateFiles(SaveDirectory, "save_*.json"))
        {
            try
            {
                string json = File.ReadAllText(path);
                SaveData? data = JsonSerializer.Deserialize<SaveData>(json, _jsonOptions);

                if (data is null || data.Version > SaveData.CurrentVersion)
                {
                    continue;
                }

                string slotId = string.IsNullOrWhiteSpace(data.SlotId)
                    ? NormalizeSlotId(Path.GetFileNameWithoutExtension(path))
                    : NormalizeSlotId(data.SlotId);

                if (string.IsNullOrWhiteSpace(slotId))
                {
                    continue;
                }

                DateTime lastSaved = data.LastSavedUtc == default
                    ? File.GetLastWriteTimeUtc(path)
                    : data.LastSavedUtc;

                result.Add(new SaveSlotSummary
                {
                    SlotId = slotId,
                    PlayerName = data.PlayerName ?? string.Empty,
                    ClassId = data.ClassId ?? string.Empty,
                    Gender = data.Gender,
                    Level = Math.Max(data.Level, 1),
                    NewGamePlusCycle = Math.Max(data.NewGamePlusCycle, 0),
                    LastCampfireZoneId = data.LastCampfireZoneId ?? string.Empty,
                    PlayTimeSeconds = data.PlayTimeSeconds,
                    LastSavedUtc = lastSaved,
                });
            }
            catch (Exception exception)
            {
                _warn($"Save slot could not be read ({path}): {exception.Message}");
            }
        }

        result.Sort((left, right) => right.LastSavedUtc.CompareTo(left.LastSavedUtc));
        return result;
    }

    public SaveData? LoadSlot(string slotId)
    {
        MigrateLegacySaves();

        string id = NormalizeSlotId(slotId);

        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        string path = GetSlotPath(id);

        if (!File.Exists(path))
        {
            string direct = Path.Combine(SaveDirectory, slotId ?? string.Empty);

            if (File.Exists(direct))
            {
                path = direct;
                id = NormalizeSlotId(Path.GetFileNameWithoutExtension(direct));
            }
            else
            {
                return null;
            }
        }

        SaveData? data = LoadFromPath(path, setActive: true);

        if (data is not null)
        {
            if (string.IsNullOrWhiteSpace(data.SlotId))
            {
                data.SlotId = id;
            }
            else
            {
                data.SlotId = NormalizeSlotId(data.SlotId);
            }

            ActiveSlotId = string.IsNullOrWhiteSpace(data.SlotId) ? id : data.SlotId;
        }

        return data;
    }

    public void SaveSlot(SaveData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Save(data);
    }

    public bool DeleteSlot(string slotId)
    {
        string id = NormalizeSlotId(slotId);

        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        string path = GetSlotPath(id);

        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            File.Delete(path);
        }
        catch (IOException exception)
        {
            _warn($"Save slot could not be deleted ({path}): {exception.Message}");
            return false;
        }
        catch (UnauthorizedAccessException exception)
        {
            _warn($"Save slot could not be deleted ({path}): {exception.Message}");
            return false;
        }

        if (string.Equals(ActiveSlotId, id, StringComparison.OrdinalIgnoreCase))
        {
            ActiveSlotId = string.Empty;
        }

        return true;
    }

    private SaveData? LoadFromPath(string path, bool setActive)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        SaveData? data;

        try
        {
            string json = File.ReadAllText(path);
            data = JsonSerializer.Deserialize<SaveData>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            _warn($"Save file has invalid JSON ({path}): {exception.Message}");
            return null;
        }
        catch (IOException exception)
        {
            _warn($"Save file could not be read ({path}): {exception.Message}");
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            _warn($"Save file could not be read ({path}): {exception.Message}");
            return null;
        }

        if (data is null)
        {
            _warn($"Save file is empty or null: {path}");
            return null;
        }

        if (data.Version > SaveData.CurrentVersion)
        {
            _warn($"Save file version {data.Version} is newer than {SaveData.CurrentVersion}; it is not loaded.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(data.SlotId))
        {
            data.SlotId = NormalizeSlotId(Path.GetFileNameWithoutExtension(path));
        }
        else
        {
            data.SlotId = NormalizeSlotId(data.SlotId);
        }

        if (setActive && !string.IsNullOrWhiteSpace(data.SlotId))
        {
            ActiveSlotId = data.SlotId;
        }

        HasCompletedCampaign |= data.HasCompletedCampaign;
        return data;
    }

    private void MigrateLegacySaves()
    {
        foreach (string legacyPath in GetLegacyCandidatePaths())
        {
            if (!File.Exists(legacyPath))
            {
                continue;
            }

            try
            {
                string json = File.ReadAllText(legacyPath);
                SaveData? data = JsonSerializer.Deserialize<SaveData>(json, _jsonOptions);

                if (data is null)
                {
                    _warn($"Save file is empty or null: {legacyPath}");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(data.SlotId))
                {
                    data.SlotId = CreateNewSlotId();
                }
                else
                {
                    data.SlotId = NormalizeSlotId(data.SlotId);
                }

                if (data.LastSavedUtc == default)
                {
                    data.LastSavedUtc = File.GetLastWriteTimeUtc(legacyPath);
                }

                Directory.CreateDirectory(SaveDirectory);
                string newPath = GetSlotPath(data.SlotId);

                if (!File.Exists(newPath))
                {
                    string migratedJson = JsonSerializer.Serialize(data, _jsonOptions);
                    File.WriteAllText(newPath, migratedJson);
                }

                File.Delete(legacyPath);
            }
            catch (Exception exception)
            {
                _warn($"Legacy save could not be migrated ({legacyPath}): {exception.Message}");
            }
        }
    }

    private IEnumerable<string> GetLegacyCandidatePaths()
    {
        yield return Path.Combine(SaveDirectory, LegacySaveFileName);

        DirectoryInfo? parent = Directory.GetParent(SaveDirectory);

        if (parent is not null)
        {
            yield return Path.Combine(parent.FullName, LegacySaveFileName);
        }
    }

    private string GetSlotPath(string slotId)
    {
        return Path.Combine(SaveDirectory, $"save_{NormalizeSlotId(slotId)}.json");
    }

    private static string NormalizeSlotId(string slotId)
    {
        if (string.IsNullOrWhiteSpace(slotId))
        {
            return string.Empty;
        }

        string name = Path.GetFileName(slotId.Trim());

        if (name.StartsWith("save_", StringComparison.OrdinalIgnoreCase))
        {
            name = name.Substring(5);
        }

        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            name = name.Substring(0, name.Length - 5);
        }

        return name;
    }

    public SaveData? Load()
    {
        MigrateLegacySaves();

        if (!string.IsNullOrWhiteSpace(ActiveSlotId))
        {
            SaveData? active = LoadSlot(ActiveSlotId);
            if (active is not null)
            {
                return active;
            }
        }

        IReadOnlyList<SaveSlotSummary> saves = ListSaves();
        if (saves.Count > 0)
        {
            return LoadSlot(saves[0].SlotId);
        }

        foreach (string legacyPath in GetLegacyCandidatePaths())
        {
            if (File.Exists(legacyPath))
            {
                return LoadFromPath(legacyPath, setActive: false);
            }
        }

        return null;
    }

    /// <summary>Loads the slot and applies it to the player. Returns <see langword="false"/> when either step fails.</summary>
    public bool TryLoad(int playerId)
    {
        SaveData? data = Load();
        return data is not null && Apply(playerId, data);
    }

    /// <summary>
    /// Copies a snapshot onto a player entity: vitals, level, experience, attributes, skill ranks and unspent points,
    /// inventory, equipment and quest progress. The class id is not changed, because the player was already created
    /// from its class. Returns <see langword="false"/> when the entity is gone or has no stats.
    /// </summary>
    public bool Apply(int playerId, SaveData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (!_entities.IsAlive(playerId) || !_stats.Contains(playerId))
        {
            return false;
        }

        ApplyStats(playerId, data);
        ApplyProfile(playerId, data);
        ApplySkills(playerId, data);
        ApplyInventory(playerId, data);
        ApplyEquipment(playerId, data);
        _quests.ResetProgress();
        ApplyQuests(data);
        _quests.RestoreWorldFlags(data.WorldFlags);
        _quests.RestoreResolvedBranches(data.ResolvedBranches);
        _quests.RestoreCampUpgradeCostMultiplier(data.CampUpgradeCostMultiplier);
        _worldProps?.RestoreUnlockedShortcuts(data.UnlockedShortcuts);
        _shrines?.RestoreCompletedShrineIds(data.CompletedShrineIds);
        _bestiary?.RestoreKnowledge(data.BestiaryKnowledge);
        _ecology?.RestoreStates(data.ZoneEcologyStates, data.EcologyRunSeed);

        if (data.BestiaryRewardsMigrated)
        {
            _bestiary?.RestoreUnlockedBoons(data.UnlockedBestiaryBoonIds);
        }
        else
        {
            // Old saves had the retired per-archetype tier bonuses and no boons: migrate once without retroactive rewards.
            _bestiary?.RestoreUnlockedBoons(null);
            data.BestiaryRewardsMigrated = true;
        }

        if (!string.IsNullOrWhiteSpace(data.SlotId))
        {
            ActiveSlotId = NormalizeSlotId(data.SlotId);
        }
        NewGamePlusCycle = Math.Max(data.NewGamePlusCycle, 0);
        AscensionTier = VowCatalog.ClampTier(data.AscensionTier);
        ActiveVowIds = CopyVowIds(data.ActiveVowIds);
        PersonalRecordRules.CopyTo(PersonalRecords, data.ClassRecords);
        OnboardingStep = Math.Clamp(data.OnboardingStep, 0, Vaelmoor.UI.OnboardingDirector.CompletedStepIndex);

        // Saves that predate the opening flag but already moved past the first hint keep it from replaying (T24.1).
        IntroSeen = data.IntroSeen || OnboardingStep > 0;
        HasCompletedCampaign |= data.HasCompletedCampaign;

        if (_telemetry is not null)
        {
            _telemetry.NewGamePlusCycle = NewGamePlusCycle;
            _telemetry.Restore(
                data.EnemiesSlain,
                data.ParriesLanded,
                data.PlayTimeSeconds,
                data.DamageDealt,
                data.DamageTaken,
                data.HealingDone,
                data.ItemUses,
                data.LanternFuelConsumed,
                data.Deaths,
                data.BossAttempts,
                data.QuestsAccepted,
                data.QuestsCompleted,
                data.QuestBranchesResolved,
                data.GoldEarned,
                data.GoldSpent,
                data.HighestDread,
                data.ZoneTimeSeconds);
        }

        return true;
    }

    /// <summary>
    /// Builds and writes the save of the next Ashen Pilgrimage cycle (T8.5). The new run carries over the class,
    /// level, experience, attributes, skills, inventory (with forge upgrades), equipment, relic, gold and bestiary
    /// knowledge, while quests, world flags, shortcuts, Dread, lantern fuel and the campfire checkpoint reset.
    /// Returns <see langword="null"/> when the player has no snapshot.
    /// </summary>
    public SaveData? CreateNewGamePlusSave(int playerId, string lastCampfireZoneId = "VaelmoorCamp")
    {
        SaveData? current = Capture(playerId, lastCampfireZoneId);

        return current is null ? null : CreateNewGamePlusSave(current, lastCampfireZoneId);
    }

    /// <summary>
    /// Builds and writes the next Ashen Pilgrimage cycle from an already loaded snapshot, so the main menu can start
    /// an NG+ run without a live player entity (T8.6). Returns the new snapshot.
    /// </summary>
    public SaveData? CreateNewGamePlusSave(SaveData current, string lastCampfireZoneId = "VaelmoorCamp")
    {
        ArgumentNullException.ThrowIfNull(current);

        int nextCycle = Math.Max(current.NewGamePlusCycle, NewGamePlusCycle) + 1;
        int ascensionTier = VowCatalog.ClampTier(nextCycle);
        IReadOnlyList<string> ascensionVowIds = VowCatalog.GetVowIdsForTier(VowCatalog.Default, ascensionTier);
        float maxHealth = current.MaxHealth > 0f ? current.MaxHealth : 1f;
        float maxStamina = current.MaxStamina > 0f ? current.MaxStamina : 1f;

        SaveData next = new()
        {
            Version = SaveData.CurrentVersion,
            SlotId = string.IsNullOrWhiteSpace(current.SlotId) ? ActiveSlotId : NormalizeSlotId(current.SlotId),
            ClassId = current.ClassId,
            PlayerName = current.PlayerName,
            Gender = current.Gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male,
            AppearanceVariant = PlayerProfileRules.ClampVariant(current.AppearanceVariant),
            Level = current.Level,
            CurrentXP = current.CurrentXP,
            NextLevelXP = current.NextLevelXP,
            UnspentAttributePoints = current.UnspentAttributePoints,
            UnspentSkillPoints = current.UnspentSkillPoints,
            Attributes = current.Attributes,
            UnlockedSkills = current.UnlockedSkills,
            InventoryItems = current.InventoryItems,
            EquippedItems = current.EquippedItems,
            Gold = current.Gold,
            EquippedRelicId = current.EquippedRelicId,
            BestiaryKnowledge = current.BestiaryKnowledge,
            UnlockedBestiaryBoonIds = new List<string>(current.UnlockedBestiaryBoonIds ?? new List<string>()),
            BestiaryRewardsMigrated = true,
            NewGamePlusCycle = nextCycle,
            AscensionTier = ascensionTier,
            ActiveVowIds = CopyVowIds(ascensionVowIds),
            HasCompletedCampaign = true,
            IntroSeen = false,
            LastCampfireZoneId = string.IsNullOrWhiteSpace(lastCampfireZoneId) ? "VaelmoorCamp" : lastCampfireZoneId,
            CurrentHealth = maxHealth,
            MaxHealth = maxHealth,
            CurrentStamina = maxStamina,
            MaxStamina = maxStamina,
            StaminaRegenRate = current.StaminaRegenRate,
            CurrentDread = 0f,
            LanternFuel = StatsComponent.MaxLanternFuel,
            EnemiesSlain = 0,
            ParriesLanded = 0,
            PlayTimeSeconds = 0f,
            ZoneEcologyStates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            EcologyRunSeed = unchecked(current.EcologyRunSeed + 1),
        };

        PersonalRecordRules.CopyTo(next.ClassRecords, current.ClassRecords);
        PersonalRecordRules.MergeInto(next.ClassRecords, PersonalRecords);
        NewGamePlusCycle = nextCycle;
        AscensionTier = ascensionTier;
        ActiveVowIds = CopyVowIds(ascensionVowIds);
        HasCompletedCampaign = true;
        if (!string.IsNullOrWhiteSpace(next.SlotId))
        {
            ActiveSlotId = NormalizeSlotId(next.SlotId);
        }

        _telemetry?.ResetRun();

        if (_telemetry is not null)
        {
            _telemetry.NewGamePlusCycle = nextCycle;
        }

        Save(next);
        return next;
    }

    /// <summary>Clears the persisted onboarding progress and opening flag for a fresh New Game (T11.4, T24.1).</summary>
    public void ResetOnboarding()
    {
        OnboardingStep = 0;
        IntroSeen = false;
    }

    /// <summary>Removes the victory subscription. The event bus keeps no reference to the service afterwards.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _events?.Unsubscribe<CampaignVictoryEvent>(OnCampaignVictory);
    }

    private void OnCampaignVictory(CampaignVictoryEvent evt)
    {
        HasCompletedCampaign = true;
        NewGamePlusCycle = Math.Max(NewGamePlusCycle, evt.NewGamePlusCycle);
    }

    private void ApplyStats(int playerId, SaveData data)
    {
        ref StatsComponent stats = ref _stats.Get(playerId);

        stats.Level = Math.Max(data.Level, 1);
        stats.CurrentXP = Math.Max(data.CurrentXP, 0);
        stats.NextLevelXP = Math.Max(data.NextLevelXP, 0);

        AttributeSaveData attributes = data.Attributes ?? new AttributeSaveData();
        stats.Strength = Math.Max(attributes.Strength, 0);
        stats.Dexterity = Math.Max(attributes.Dexterity, 0);
        stats.Vitality = Math.Max(attributes.Vitality, 0);
        stats.Endurance = Math.Max(attributes.Endurance, 0);

        if (IsUsableStat(data.MaxHealth))
        {
            stats.MaxHealth = data.MaxHealth;
        }

        if (IsUsableStat(data.MaxStamina))
        {
            stats.MaxStamina = data.MaxStamina;
        }

        if (IsUsableStat(data.StaminaRegenRate))
        {
            stats.StaminaRegenRate = data.StaminaRegenRate;
        }

        if (data.DreadAccumulationMultiplier > 0f)
        {
            stats.DreadAccumulationMultiplier = data.DreadAccumulationMultiplier;
        }

        if (data.LanternFuelEfficiencyMultiplier > 0f)
        {
            stats.LanternFuelEfficiencyMultiplier = data.LanternFuelEfficiencyMultiplier;
        }

        if (data.AllDamageMultiplier > 0f)
        {
            stats.AllDamageMultiplier = data.AllDamageMultiplier;
        }

        stats.MinDreadFloor = Math.Max(data.MinDreadFloor, 0f);
        stats.CurrentHealth = ClampStat(data.CurrentHealth, stats.MaxHealth);
        stats.CurrentStamina = ClampStat(data.CurrentStamina, stats.MaxStamina);
        stats.CurrentDread = Math.Clamp(IsUsableStat(data.CurrentDread) ? data.CurrentDread : stats.MinDreadFloor, stats.MinDreadFloor, StatsComponent.MaxDread);
        stats.LanternFuel = Math.Clamp(
            float.IsFinite(data.LanternFuel) ? data.LanternFuel : StatsComponent.MaxLanternFuel,
            0f,
            StatsComponent.MaxLanternFuel);
    }

    private void ApplyProfile(int playerId, SaveData data)
    {
        string name = PlayerProfileRules.NormalizeName(data.PlayerName);
        CharacterGender gender = data.Gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
        int variant = PlayerProfileRules.ClampVariant(data.AppearanceVariant);

        PlayerName = name;
        PlayerGender = gender;
        AppearanceVariant = variant;

        if (_profiles.Contains(playerId))
        {
            ref PlayerProfileComponent profile = ref _profiles.Get(playerId);
            profile = new PlayerProfileComponent(name, gender, variant);
        }

        if (_sprites.Contains(playerId) && _stats.TryGet(playerId, out StatsComponent stats))
        {
            ref SpriteComponent sprite = ref _sprites.Get(playerId);
            sprite.TextureKey = PlayerProfileRules.GetSpriteBaseKey(stats.ClassId, gender, variant);
        }
    }

    private void ApplySkills(int playerId, SaveData data)
    {
        if (!_skills.TryGet(playerId, out SkillComponent skills))
        {
            return;
        }

        skills.UnspentAttributePoints = Math.Max(data.UnspentAttributePoints, 0);
        skills.UnspentSkillPoints = Math.Max(data.UnspentSkillPoints, 0);
        skills.UnlockedSkills.Clear();

        if (data.UnlockedSkills is null)
        {
            return;
        }

        foreach (KeyValuePair<string, int> skill in data.UnlockedSkills)
        {
            if (!string.IsNullOrWhiteSpace(skill.Key) && skill.Value > 0)
            {
                skills.UnlockedSkills[skill.Key] = skill.Value;
            }
        }
    }

    private void ApplyInventory(int playerId, SaveData data)
    {
        if (!_inventories.TryGet(playerId, out InventoryComponent inventory))
        {
            return;
        }

        inventory.Items.Clear();
        inventory.Gold = Math.Max(data.Gold, 0);
        inventory.EquippedRelicId = data.EquippedRelicId ?? string.Empty;

        if (data.InventoryItems is null)
        {
            return;
        }

        int legacyChaliceGold = 0;

        for (int i = 0; i < data.InventoryItems.Count && inventory.Items.Count < inventory.MaxSlots; i++)
        {
            InventoryItemSaveData? slot = data.InventoryItems[i];

            if (slot is null || slot.Quantity <= 0 || string.IsNullOrWhiteSpace(slot.ItemId))
            {
                continue;
            }

            if (string.Equals(slot.ItemId.Trim(), LegacyBloodChaliceItemId, StringComparison.OrdinalIgnoreCase))
            {
                // BloodChalice was retired in T23.6; convert every owned copy to gold so old saves stay whole.
                legacyChaliceGold += LegacyBloodChaliceGoldConversion * slot.Quantity;
                _warn($"Saved item '{slot.ItemId}' was retired; converted {slot.Quantity} copy to {LegacyBloodChaliceGoldConversion * slot.Quantity} gold.");
                continue;
            }

            inventory.Items.Add(new InventorySlot(slot.ItemId, slot.Quantity));
        }

        inventory.Gold += legacyChaliceGold;
    }

    private void ApplyEquipment(int playerId, SaveData data)
    {
        if (!_equipment.Contains(playerId))
        {
            return;
        }

        ref EquipmentComponent equipment = ref _equipment.Get(playerId);
        equipment = new EquipmentComponent();

        EquipmentSaveData saved = data.EquippedItems ?? new EquipmentSaveData();

        // The inventory is already restored, so equipping goes through the regular rules: ownership, class
        // restriction and the two-handed hand limit.
        string? offHandItemId = saved.OffHandItemId;

        if (string.Equals(offHandItemId?.Trim(), LegacyBloodChaliceItemId, StringComparison.OrdinalIgnoreCase))
        {
            // The retired BloodChalice falls back to a free off-hand slot.
            offHandItemId = string.Empty;
        }

        EquipSavedSlot(playerId, saved.ArmorItemId);
        EquipSavedSlot(playerId, saved.MainHandItemId);
        EquipSavedSlot(playerId, offHandItemId);
    }

    private void EquipSavedSlot(int playerId, string? itemId)
    {
        if (!string.IsNullOrWhiteSpace(itemId) && !_inventoryService.EquipItem(playerId, itemId))
        {
            _warn($"Saved item '{itemId}' could not be equipped for entity {playerId}; the slot stays empty.");
        }
    }

    private void ApplyQuests(SaveData data)
    {
        if (data.CompletedQuestIds is not null)
        {
            for (int i = 0; i < data.CompletedQuestIds.Count; i++)
            {
                _quests.RestoreCompletedQuest(data.CompletedQuestIds[i]);
            }
        }

        if (data.ActiveQuests is null)
        {
            return;
        }

        for (int i = 0; i < data.ActiveQuests.Count; i++)
        {
            ActiveQuestSaveData? quest = data.ActiveQuests[i];

            if (quest is null || string.IsNullOrWhiteSpace(quest.QuestId))
            {
                continue;
            }

            if (!_quests.RestoreQuest(quest.QuestId, quest.ObjectiveProgress))
            {
                _warn($"Saved quest '{quest.QuestId}' could not be restored; it is skipped.");
            }
        }
    }

    private static bool IsUsableStat(float value)
    {
        return float.IsFinite(value) && value > 0f;
    }

    private static List<string> CopyVowIds(IEnumerable<string>? source)
    {
        List<string> ids = new();

        if (source is null)
        {
            return ids;
        }

        foreach (string raw in source)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string id = raw.Trim();

            if (!ids.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private static float ClampStat(float value, float max)
    {
        if (!float.IsFinite(value) || !float.IsFinite(max))
        {
            return 0f;
        }

        return Math.Clamp(value, 0f, max);
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[SaveService] " + message);
    }
}
