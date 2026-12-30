using System.Diagnostics;
using System.Text.Json;

using Vaelmoor.Components;

namespace Vaelmoor.Services;

/// <summary>Lifecycle of one quest (T4.3). Interaction drives the first and last step; events drive the middle one.</summary>
public enum QuestState
{
    /// <summary>The quest is known to an NPC but was not accepted yet.</summary>
    Available,

    /// <summary>The player accepted the quest and objectives still need progress.</summary>
    InProgress,

    /// <summary>Every objective reached its required count; the quest waits to be handed in at its NPC.</summary>
    ReadyToTurnIn,

    /// <summary>The player handed the quest in and received the rewards.</summary>
    Completed,

    /// <summary>The quest waits behind a prerequisite quest that is not completed yet (T6.5).</summary>
    Locked,
}

/// <summary>Kind of counter a quest objective tracks.</summary>
public enum QuestObjectiveType
{
    /// <summary>Counts <see cref="EnemyArchetype"/> kills of the player, for example <c>Beast</c>.</summary>
    KillArchetype,

    /// <summary>Counts items collected by the player through <see cref="ItemCollectedEvent"/>, for example <c>GraveMoss</c>.</summary>
    CollectItem,

    /// <summary>Counts kills of one enemy definition id, for example <c>CultistAcolyte</c> (T6.5).</summary>
    KillEnemy,
}

/// <summary>One counter of a quest, loaded from <c>Data/Quests/quests.json</c>. Pure data.</summary>
public sealed class QuestObjectiveDefinition
{
    public QuestObjectiveType Type { get; init; }

    /// <summary>Archetype name for <see cref="QuestObjectiveType.KillArchetype"/> or item id for <see cref="QuestObjectiveType.CollectItem"/>.</summary>
    public string TargetId { get; init; } = string.Empty;

    /// <summary>Number of matching events needed before the objective is complete; always positive.</summary>
    public int RequiredCount { get; init; } = 1;
}

/// <summary>Rewards granted once when the quest is handed in. Pure data.</summary>
public sealed class QuestRewardDefinition
{
    /// <summary>Experience added to the player through <see cref="Systems.ProgressionSystem.AwardExperience"/>; never negative.</summary>
    public int XP { get; init; }

    /// <summary>Item ids added to the player inventory on turn-in; empty means no item reward.</summary>
    public IReadOnlyList<string> ItemIds { get; init; } = Array.Empty<string>();

    /// <summary>Gold granted on turn-in (T8.2).</summary>
    public int Gold { get; init; }
}

/// <summary>Permanent mechanical consequences of a quest branch, loaded from <c>quests.json</c> (T8.2). Pure data.</summary>
public sealed class QuestBranchModifiers
{
    /// <summary>Skill points granted when this branch is chosen.</summary>
    public int SkillPoints { get; init; }

    /// <summary>Multiplier applied to camp upgrade costs; 1.0 means no discount.</summary>
    public float CampUpgradeCostMultiplier { get; init; } = 1f;

    /// <summary>Multiplier applied to all damage dealt by the player; 1.0 means no change.</summary>
    public float AllDamageMultiplier { get; init; } = 1f;

    /// <summary>Flat bonus added to the player's maximum (and current) health.</summary>
    public float MaxHealthBonus { get; init; }

    /// <summary>Permanent minimum value of the player's Dread.</summary>
    public float MinDreadFloor { get; init; }

    /// <summary>Multiplier applied to Dread accumulation; 1.0 means no change.</summary>
    public float DreadAccumulationMultiplier { get; init; } = 1f;

    /// <summary>Multiplier applied to lantern fuel efficiency; 1.0 means no change.</summary>
    public float LanternFuelEfficiencyMultiplier { get; init; } = 1f;
}

/// <summary>One branching resolution of a quest (T8.2). Pure data.</summary>
public class QuestBranchDefinition
{
    /// <summary>Stable id of the branch, for example <c>A</c>.</summary>
    public string BranchId { get; init; } = string.Empty;

    /// <summary>Localization key of the branch title.</summary>
    public string TitleKey { get; init; } = string.Empty;

    /// <summary>Localization key of the choice prompt shown to the player.</summary>
    public string ChoicePromptKey { get; init; } = string.Empty;

    /// <summary>NPC that resolves this branch, for example <c>Quartermaster</c>.</summary>
    public string TargetNpcId { get; init; } = string.Empty;

    /// <summary>Rewards granted when this branch is chosen.</summary>
    public QuestRewardDefinition Rewards { get; init; } = new();

    /// <summary>World flags set when this branch is chosen.</summary>
    public IReadOnlyList<string> WorldFlagSet { get; init; } = Array.Empty<string>();

    /// <summary>Permanent mechanical consequences applied to the resolving player.</summary>
    public QuestBranchModifiers Modifiers { get; init; } = new();
}

/// <summary>
/// Immutable definition of one quest, loaded from <c>Data/Quests/quests.json</c>. Values are pure data;
/// <see cref="QuestService"/> owns the runtime state and <see cref="Systems.InteractionSystem"/> drives the
/// dialogue transitions.
/// </summary>
public sealed class QuestDefinition
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Localization key of the quest title, for example <c>quest.huntTheDireWolves.title</c>.</summary>
    public string TitleKey { get; init; } = string.Empty;

    /// <summary>Localization key of the quest description.</summary>
    public string DescriptionKey { get; init; } = string.Empty;

    /// <summary>Localization key of the NPC intro pitch shown before acceptance (T10.8).</summary>
    public string IntroDialogueKey { get; init; } = string.Empty;

    /// <summary>Localization key of the in-progress reminder dialogue (T10.8).</summary>
    public string InProgressDialogueKey { get; init; } = string.Empty;

    /// <summary>Localization key of the turn-in reaction dialogue (T10.8).</summary>
    public string TurnInDialogueKey { get; init; } = string.Empty;

    /// <summary>Localization key of the idle rumor/lore chatter when the NPC has no quest to offer (T10.8).</summary>
    public string IdleChatterKey { get; init; } = string.Empty;

    /// <summary>Objectives that must all be complete before the quest can be handed in; never empty.</summary>
    public IReadOnlyList<QuestObjectiveDefinition> Objectives { get; init; } = Array.Empty<QuestObjectiveDefinition>();

    public QuestRewardDefinition Rewards { get; init; } = new();

    /// <summary>Optional branching resolutions of this quest (T8.2). Empty means the quest uses its linear rewards.</summary>
    public IReadOnlyList<QuestBranchDefinition> Branches { get; init; } = Array.Empty<QuestBranchDefinition>();

    /// <summary>Enemy definition id of a wounded enemy that can be spared by interacting; empty means none (T8.2).</summary>
    public string SpareEnemyId { get; init; } = string.Empty;

    /// <summary>Fraction of maximum health at or below which the spare target counts as wounded, for example 0.25 (T8.2).</summary>
    public float SpareHealthThreshold { get; init; }

    /// <summary>Item id granted when the spare target is spared; empty means no item (T8.2).</summary>
    public string SpareRewardItemId { get; init; } = string.Empty;

    /// <summary>Quest id that must be completed before this one unlocks; empty means always available (T6.5).</summary>
    public string PrerequisiteQuestId { get; init; } = string.Empty;

    /// <summary>True when handing this quest in completes the campaign (T6.5).</summary>
    public bool CompletesCampaign { get; init; }
}

/// <summary>
/// Runtime progress of one accepted quest. The definition is shared, while the per-objective counters are
/// allocated once when the quest is accepted, so event handling never allocates.
/// </summary>
public sealed class ActiveQuest
{
    private readonly int[] _progress;

    internal ActiveQuest(QuestDefinition definition)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _progress = new int[definition.Objectives.Count];
        State = QuestState.InProgress;
    }

    public QuestDefinition Definition { get; }

    public QuestState State { get; internal set; }

    /// <summary>Current counter of every objective, parallel to <see cref="QuestDefinition.Objectives"/>.</summary>
    public ReadOnlySpan<int> ObjectiveProgress => _progress;

    /// <summary>True when every objective reached its required count.</summary>
    public bool AreObjectivesComplete
    {
        get
        {
            IReadOnlyList<QuestObjectiveDefinition> objectives = Definition.Objectives;

            for (int i = 0; i < objectives.Count; i++)
            {
                if (_progress[i] < objectives[i].RequiredCount)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Counter of the objective at <paramref name="index"/>, or zero when the index is out of range.</summary>
    public int GetObjectiveProgress(int index)
    {
        return (uint)index < (uint)_progress.Length ? _progress[index] : 0;
    }

    /// <summary>Adds progress, clamped to the required count so a counter never overshoots.</summary>
    internal void AddProgress(int index, int amount)
    {
        if (amount <= 0 || (uint)index >= (uint)_progress.Length)
        {
            return;
        }

        int required = Definition.Objectives[index].RequiredCount;
        long updated = (long)_progress[index] + amount;
        _progress[index] = (int)Math.Min(updated, required);
    }
}

/// <summary>
/// Tracks accepted and completed quests (T4.3).
/// <para>
/// The service owns the <see cref="QuestState"/> machine: <see cref="AcceptQuest"/> moves
/// <see cref="QuestState.Available"/> quests to <see cref="QuestState.InProgress"/>, the event handlers advance
/// the objective counters of every active quest and switch it to <see cref="QuestState.ReadyToTurnIn"/> once all
/// objectives are met, and <see cref="TryTurnIn"/> moves it to <see cref="QuestState.Completed"/>.
/// </para>
/// <para>
/// Objective progress is entirely event-driven: <see cref="EntityDiedEvent"/> counts player kills by
/// <see cref="EnemyDefinition.Archetype"/> and <see cref="ItemCollectedEvent"/> counts picked-up items (T3.5).
/// A counted death marks the entity with <see cref="QuestKillTrackedComponent"/>, so a death published by
/// several combat systems is counted once and a recycled entity id still starts clean. The handlers only iterate
/// the active quest list and the sparse-set pools, so steady-state frames allocate nothing.
/// </para>
/// </summary>
public sealed class QuestService : IDisposable
{
    private const string BossDefeatedWorldFlag = "mire_sovereign_defeated";
    private const string BossQuestItemId = "SwampHeart";

    private readonly EntityManager _entities;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, QuestDefinition> _quests;
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<QuestKillTrackedComponent> _killTracked;
    private readonly ComponentPool<QuestSpareTrackedComponent> _spareTracked;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<SkillComponent> _skills;
    private readonly ComponentPool<TrainingEnemyComponent> _trainingEnemies;

    // Archetype names are built once, so counting a death never calls the allocating Enum.ToString().
    private static readonly Dictionary<EnemyArchetype, string> _archetypeNames = CreateArchetypeNames();

    private readonly List<ActiveQuest> _activeQuests = new();
    private readonly HashSet<string> _completedQuestIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _worldFlags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _resolvedBranches = new(StringComparer.OrdinalIgnoreCase);

    // Quest chain indexes built once in the constructor (T6.5 audit fix). GetNextQuestId and IsCampaignComplete then
    // read plain arrays, so no iteration over a Dictionary enumerator happens on the Interaction Update path.
    private readonly QuestDefinition[] _campaignQuests;
    private readonly Dictionary<string, string> _nextQuestByPrerequisite = new(StringComparer.OrdinalIgnoreCase);

    public QuestService(
        EntityManager entities,
        EventBus events,
        IReadOnlyDictionary<string, QuestDefinition> quests,
        IReadOnlyDictionary<string, EnemyDefinition> enemies)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(enemies);

        _entities = entities;
        _events = events;
        _quests = quests;
        _enemies = enemies;

        _stats = entities.GetPool<StatsComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _killTracked = entities.GetPool<QuestKillTrackedComponent>();
        _spareTracked = entities.GetPool<QuestSpareTrackedComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _skills = entities.GetPool<SkillComponent>();
        _trainingEnemies = entities.GetPool<TrainingEnemyComponent>();

        // Chain indexes are built once here. The quest book is loaded before construction and never changes after it.
        List<QuestDefinition> campaignQuests = new();

        foreach (KeyValuePair<string, QuestDefinition> pair in quests)
        {
            QuestDefinition definition = pair.Value;

            if (definition.CompletesCampaign)
            {
                campaignQuests.Add(definition);
            }

            if (!string.IsNullOrWhiteSpace(definition.PrerequisiteQuestId)
                && !_nextQuestByPrerequisite.ContainsKey(definition.PrerequisiteQuestId))
            {
                _nextQuestByPrerequisite.Add(definition.PrerequisiteQuestId, definition.Id);
            }
        }

        _campaignQuests = campaignQuests.ToArray();

        _events.Subscribe<EntityDiedEvent>(OnEntityDied);
        _events.Subscribe<ItemCollectedEvent>(OnItemCollected);
        _events.Subscribe<BossDefeatedEvent>(OnBossDefeated);
    }

    /// <summary>Accepted quests in the order they were taken. Read-only to callers.</summary>
    public IReadOnlyList<ActiveQuest> ActiveQuests => _activeQuests;

    /// <summary>Ids of every handed-in quest, compared case-insensitively.</summary>
    public IReadOnlyCollection<string> CompletedQuestIds => _completedQuestIds;

    /// <summary>Permanent world flags set by branching quest resolutions (T8.2).</summary>
    public HashSet<string> WorldFlags => _worldFlags;

    /// <summary>True once a quest flagged <see cref="QuestDefinition.CompletesCampaign"/> was handed in (T6.5).</summary>
    public bool IsCampaignComplete
    {
        get
        {
            for (int i = 0; i < _campaignQuests.Length; i++)
            {
                QuestDefinition quest = _campaignQuests[i];

                if (!_completedQuestIds.Contains(quest.Id))
                {
                    continue;
                }

                if (quest.Branches.Count > 0 && !_resolvedBranches.ContainsKey(quest.Id))
                {
                    continue;
                }

                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// True once every quest flagged <see cref="QuestDefinition.CompletesCampaign"/> was handed in (T19.3), so the
    /// victory screen waits for the campaign finale instead of the first campaign quest.
    /// </summary>
    public bool IsCampaignFinaleComplete
    {
        get
        {
            if (_campaignQuests.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < _campaignQuests.Length; i++)
            {
                QuestDefinition quest = _campaignQuests[i];

                if (!_completedQuestIds.Contains(quest.Id))
                {
                    return false;
                }

                if (quest.Branches.Count > 0 && !_resolvedBranches.ContainsKey(quest.Id))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Number of quest definitions known to the service.</summary>
    public int QuestCount => _quests.Count;

    /// <summary>Every quest definition known to the service, for the field journal (T11.5).</summary>
    public IReadOnlyDictionary<string, QuestDefinition> Definitions => _quests;

    /// <summary>
    /// State of a quest. Unknown or blank ids report <see cref="QuestState.Available"/>, so a broken NPC entry can
    /// never crash the interaction and <see cref="AcceptQuest"/> simply refuses it.
    /// </summary>
    public QuestState GetState(string questId)
    {
        ActiveQuest? active = FindActiveQuest(questId);

        if (active is not null)
        {
            return active.State;
        }

        if (!string.IsNullOrWhiteSpace(questId) && _completedQuestIds.Contains(questId))
        {
            return QuestState.Completed;
        }

        if (!string.IsNullOrWhiteSpace(questId)
            && _quests.TryGetValue(questId, out QuestDefinition? definition)
            && !string.IsNullOrWhiteSpace(definition.PrerequisiteQuestId)
            && !_completedQuestIds.Contains(definition.PrerequisiteQuestId))
        {
            return QuestState.Locked;
        }

        return QuestState.Available;
    }

    /// <summary>
    /// Id of the quest whose prerequisite is <paramref name="questId"/> and that is currently available, or an empty
    /// string when the chain ends here (T6.5). Used by NPCs to offer the next quest of their chain.
    /// </summary>
    public string GetNextQuestId(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return string.Empty;
        }

        if (_nextQuestByPrerequisite.TryGetValue(questId, out string? nextQuestId)
            && !_completedQuestIds.Contains(nextQuestId)
            && FindActiveQuest(nextQuestId) is null)
        {
            return nextQuestId;
        }

        return string.Empty;
    }

    /// <summary>
    /// Definition of <paramref name="questId"/>, or <see langword="false"/> when the id is blank or unknown (T10.8).
    /// </summary>
    public bool TryGetDefinition(string questId, out QuestDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(questId) || !_quests.TryGetValue(questId, out QuestDefinition? found))
        {
            return false;
        }

        definition = found;
        return true;
    }

    /// <summary>
    /// Quest id that follows <paramref name="questId"/> in its chain regardless of completion state, or an empty string
    /// when the chain ends here (T10.8). Used to pick the final quest's idle chatter.
    /// </summary>
    public string GetFollowingQuestId(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return string.Empty;
        }

        return _nextQuestByPrerequisite.TryGetValue(questId, out string? nextQuestId) ? nextQuestId : string.Empty;
    }

    /// <summary>Accepted quest of <paramref name="questId"/>, or <see langword="null"/> when it is not active.</summary>
    public ActiveQuest? FindActiveQuest(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return null;
        }

        for (int i = 0; i < _activeQuests.Count; i++)
        {
            if (string.Equals(_activeQuests[i].Definition.Id, questId, StringComparison.OrdinalIgnoreCase))
            {
                return _activeQuests[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Moves an <see cref="QuestState.Available"/> quest to <see cref="QuestState.InProgress"/> with empty
    /// counters. Returns <see langword="false"/> when the id is blank, unknown, already active or completed.
    /// </summary>
    public bool AcceptQuest(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId)
            || !_quests.TryGetValue(questId, out QuestDefinition? definition)
            || _completedQuestIds.Contains(definition.Id)
            || FindActiveQuest(definition.Id) is not null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(definition.PrerequisiteQuestId)
            && !_completedQuestIds.Contains(definition.PrerequisiteQuestId))
        {
            return false;
        }

        ActiveQuest accepted = new(definition);
        _activeQuests.Add(accepted);

        // Items picked up before the quest was accepted (or left behind by an already defeated boss) still count,
        // so the acceptance order can never lose or duplicate the boss quest item (T11.6).
        SyncCollectObjectivesFromInventory(accepted);
        return true;
    }

    /// <summary>
    /// Hands an active, fully progressed quest in. Moves it to <see cref="QuestState.Completed"/>, records its id
    /// and returns its definition so the caller can grant the rewards. Returns <see langword="false"/> when the
    /// quest is unknown, not active or still missing objective progress.
    /// </summary>
    public bool TryTurnIn(string questId, out QuestDefinition definition)
    {
        definition = null!;
        ActiveQuest? active = FindActiveQuest(questId);

        if (active is null || active.State != QuestState.ReadyToTurnIn)
        {
            return false;
        }

        // A campaign quest with branches completes only through an explicit branch resolution (T11.6).
        if (active.Definition.CompletesCampaign && active.Definition.Branches.Count > 0)
        {
            return false;
        }

        _activeQuests.Remove(active);
        _completedQuestIds.Add(active.Definition.Id);
        definition = active.Definition;
        return true;
    }

    /// <summary>
    /// Restores one accepted quest from a save file (T5.3): its state becomes <see cref="QuestState.InProgress"/>, or
    /// <see cref="QuestState.ReadyToTurnIn"/> when the saved counters already meet every requirement. Counters are
    /// clamped to the required count and missing entries load as zero. Returns <see langword="false"/> for an unknown
    /// or blank id, a completed quest or a quest that is already active.
    /// </summary>
    public bool RestoreQuest(string questId, ReadOnlySpan<int> objectiveProgress)
    {
        if (string.IsNullOrWhiteSpace(questId)
            || !_quests.TryGetValue(questId, out QuestDefinition? definition)
            || _completedQuestIds.Contains(definition.Id)
            || FindActiveQuest(definition.Id) is not null)
        {
            return false;
        }

        ActiveQuest quest = new(definition);
        IReadOnlyList<QuestObjectiveDefinition> objectives = definition.Objectives;

        for (int i = 0; i < objectives.Count; i++)
        {
            int progress = i < objectiveProgress.Length ? objectiveProgress[i] : 0;

            if (progress > 0)
            {
                quest.AddProgress(i, progress);
            }
        }

        if (quest.AreObjectivesComplete)
        {
            quest.State = QuestState.ReadyToTurnIn;
        }

        _activeQuests.Add(quest);
        return true;
    }

    /// <summary>
    /// Restores one handed-in quest from a save file (T5.3). Returns <see langword="false"/> for a blank or unknown id,
    /// or when the quest is already recorded as completed.
    /// </summary>
    public bool RestoreCompletedQuest(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId) || !_quests.ContainsKey(questId))
        {
            return false;
        }

        return _completedQuestIds.Add(questId);
    }

    /// <summary>True when a permanent world flag is set (T8.2).</summary>
    public bool HasWorldFlag(string flag)
    {
        return !string.IsNullOrWhiteSpace(flag) && _worldFlags.Contains(flag.Trim());
    }

    /// <summary>Sets a permanent world flag (T8.2).</summary>
    public void SetWorldFlag(string flag)
    {
        if (!string.IsNullOrWhiteSpace(flag))
        {
            _worldFlags.Add(flag.Trim());
        }
    }

    /// <summary>Replaces the world flags from a save snapshot (T8.2).</summary>
    public void RestoreWorldFlags(IEnumerable<string>? flags)
    {
        _worldFlags.Clear();

        if (flags is null)
        {
            return;
        }

        foreach (string flag in flags)
        {
            if (!string.IsNullOrWhiteSpace(flag))
            {
                _worldFlags.Add(flag.Trim());
            }
        }
    }

    /// <summary>Resolved branch ids keyed by quest id, for saving (T8.2).</summary>
    public IReadOnlyDictionary<string, string> ResolvedBranches => _resolvedBranches;

    /// <summary>Replaces the resolved branch ids from a save snapshot (T8.2).</summary>
    public void RestoreResolvedBranches(IReadOnlyDictionary<string, string>? branches)
    {
        _resolvedBranches.Clear();

        if (branches is null)
        {
            return;
        }

        foreach (KeyValuePair<string, string> pair in branches)
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                _resolvedBranches[pair.Key.Trim()] = pair.Value.Trim();
            }
        }
    }

    /// <summary>
    /// Spares a wounded quest target (T8.2): when an active quest names the enemy definition as
    /// <see cref="QuestDefinition.SpareEnemyId"/> and the enemy is alive at or below
    /// <see cref="QuestDefinition.SpareHealthThreshold"/> of its maximum health, the spare reward item is added to the
    /// player's inventory once and the enemy is marked with <see cref="QuestSpareTrackedComponent"/>.
    /// </summary>
    public bool TrySpareEnemy(int playerId, int enemyId)
    {
        if (!_entities.IsAlive(playerId)
            || !_entities.IsAlive(enemyId)
            || playerId == enemyId
            || _spareTracked.Contains(enemyId)
            || !_stats.TryGet(enemyId, out StatsComponent enemyStats)
            || enemyStats.CurrentHealth <= 0f
            || !_inventories.TryGet(playerId, out InventoryComponent inventory))
        {
            return false;
        }

        for (int i = 0; i < _activeQuests.Count; i++)
        {
            ActiveQuest quest = _activeQuests[i];
            QuestDefinition definition = quest.Definition;

            if (string.IsNullOrWhiteSpace(definition.SpareEnemyId)
                || string.IsNullOrWhiteSpace(definition.SpareRewardItemId)
                || !string.Equals(definition.SpareEnemyId, enemyStats.ClassId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            float threshold = definition.SpareHealthThreshold;

            if (threshold <= 0f
                || threshold > 1f
                || enemyStats.MaxHealth <= 0f
                || enemyStats.CurrentHealth > enemyStats.MaxHealth * threshold)
            {
                continue;
            }

            if (!AddInventoryItem(inventory, definition.SpareRewardItemId, 1))
            {
                return false;
            }

            _spareTracked.Add(enemyId, default);
            return true;
        }

        return false;
    }

    private static bool AddInventoryItem(InventoryComponent inventory, string itemId, int quantity)
    {
        if (inventory.Items.Count >= inventory.MaxSlots && !HasItem(inventory, itemId))
        {
            return false;
        }

        List<InventorySlot> items = inventory.Items;

        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                items[i] = new InventorySlot(items[i].ItemId, items[i].Quantity + quantity);
                return true;
            }
        }

        items.Add(new InventorySlot(itemId, quantity));
        return true;
    }

    private static bool HasItem(InventoryComponent inventory, string itemId)
    {
        for (int i = 0; i < inventory.Items.Count; i++)
        {
            if (string.Equals(inventory.Items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Branch id chosen for a quest, or an empty string when none was chosen yet (T8.2).</summary>
    public string GetResolvedBranch(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return string.Empty;
        }

        return _resolvedBranches.TryGetValue(questId, out string? branchId) ? branchId : string.Empty;
    }

    /// <summary>True when a quest already had one of its branches resolved (T8.2).</summary>
    public bool IsBranchResolved(string questId)
    {
        return !string.IsNullOrWhiteSpace(questId) && _resolvedBranches.ContainsKey(questId);
    }

    /// <summary>Resolves a branch without a player context. Sets its world flags and marks the quest completed.</summary>
    public bool TryResolveBranch(string questId, string branchId)
    {
        return TryResolveBranch(questId, branchId, out _, out _);
    }

    /// <summary>Resolves a branch without a player context and returns the quest definition.</summary>
    public bool TryResolveBranch(string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(questId, branchId, out definition, out _);
    }

    /// <summary>Resolves a branch without a player context and returns the quest and branch definitions.</summary>
    public bool TryResolveBranch(string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(EntityManager.InvalidEntity, questId, branchId, out definition, out branch, applyPlayerEffects: false);
    }

    /// <summary>Resolves a branch for a player and applies its permanent stat/Dread modifiers.</summary>
    public bool TryResolveBranch(int playerId, string questId, string branchId)
    {
        return TryResolveBranch(playerId, questId, branchId, out _, out _);
    }

    /// <summary>Resolves a branch for a player, applies its modifiers and returns the quest definition.</summary>
    public bool TryResolveBranch(int playerId, string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition, out _);
    }

    /// <summary>Resolves a branch for a player, applies its modifiers and returns the quest and branch definitions.</summary>
    public bool TryResolveBranch(int playerId, string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition, out branch, applyPlayerEffects: true);
    }

    private bool TryResolveBranch(
        int playerId,
        string questId,
        string branchId,
        out QuestDefinition definition,
        out QuestBranchDefinition branch,
        bool applyPlayerEffects)
    {
        definition = null!;
        branch = null!;

        if (string.IsNullOrWhiteSpace(questId) || string.IsNullOrWhiteSpace(branchId))
        {
            return false;
        }

        if (!_quests.TryGetValue(questId, out QuestDefinition? quest))
        {
            return false;
        }

        int branchIndex = ResolveBranchIndex(quest, branchId);

        if (branchIndex < 0)
        {
            return false;
        }

        QuestBranchDefinition chosen = quest.Branches[branchIndex];
        ActiveQuest? active = FindActiveQuest(quest.Id);

        if (active is null || active.State != QuestState.ReadyToTurnIn)
        {
            return false;
        }

        if (_resolvedBranches.ContainsKey(quest.Id))
        {
            return false;
        }

        _resolvedBranches[quest.Id] = chosen.BranchId;

        foreach (string flag in chosen.WorldFlagSet)
        {
            if (!string.IsNullOrWhiteSpace(flag))
            {
                _worldFlags.Add(flag.Trim());
            }
        }

        _activeQuests.Remove(active);
        _completedQuestIds.Add(active.Definition.Id);
        definition = active.Definition;
        branch = chosen;

        if (applyPlayerEffects && playerId != EntityManager.InvalidEntity)
        {
            ApplyBranchPlayerEffects(playerId, quest.Id, chosen, branchIndex);
        }

        return true;
    }

    /// <summary>Aliases that match the generic turn-in wording used elsewhere.</summary>
    public bool TryTurnInBranch(string questId, string branchId)
    {
        return TryResolveBranch(questId, branchId);
    }

    public bool TryTurnInBranch(string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(questId, branchId, out definition);
    }

    public bool TryTurnInBranch(string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(questId, branchId, out definition, out branch);
    }

    public bool TryTurnInBranch(int playerId, string questId, string branchId)
    {
        return TryResolveBranch(playerId, questId, branchId);
    }

    public bool TryTurnInBranch(int playerId, string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition);
    }

    public bool TryTurnInBranch(int playerId, string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition, out branch);
    }

    public bool TryCompleteBranch(string questId, string branchId)
    {
        return TryResolveBranch(questId, branchId);
    }

    public bool TryCompleteBranch(string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(questId, branchId, out definition);
    }

    public bool TryCompleteBranch(string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(questId, branchId, out definition, out branch);
    }

    public bool TryCompleteBranch(int playerId, string questId, string branchId)
    {
        return TryResolveBranch(playerId, questId, branchId);
    }

    public bool TryCompleteBranch(int playerId, string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition);
    }

    public bool TryCompleteBranch(int playerId, string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition, out branch);
    }

    public bool TryChooseBranch(string questId, string branchId)
    {
        return TryResolveBranch(questId, branchId);
    }

    public bool TryChooseBranch(string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(questId, branchId, out definition);
    }

    public bool TryChooseBranch(string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(questId, branchId, out definition, out branch);
    }

    public bool TryChooseBranch(int playerId, string questId, string branchId)
    {
        return TryResolveBranch(playerId, questId, branchId);
    }

    public bool TryChooseBranch(int playerId, string questId, string branchId, out QuestDefinition definition)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition);
    }

    public bool TryChooseBranch(int playerId, string questId, string branchId, out QuestDefinition definition, out QuestBranchDefinition branch)
    {
        return TryResolveBranch(playerId, questId, branchId, out definition, out branch);
    }

    private static int ResolveBranchIndex(QuestDefinition quest, string branchId)
    {
        IReadOnlyList<QuestBranchDefinition> branches = quest.Branches;

        for (int i = 0; i < branches.Count; i++)
        {
            if (string.Equals(branches[i].BranchId, branchId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void ApplyBranchPlayerEffects(int playerId, string questId, QuestBranchDefinition branch, int branchIndex)
    {
        if (!_entities.IsAlive(playerId))
        {
            return;
        }

        QuestBranchModifiers modifiers = branch.Modifiers;

        if (branch.Rewards.Gold > 0 && _inventories.TryGet(playerId, out InventoryComponent inventory))
        {
            inventory.Gold = Math.Max(inventory.Gold + branch.Rewards.Gold, 0);
        }

        if (modifiers.SkillPoints != 0 && _skills.TryGet(playerId, out SkillComponent skills))
        {
            skills.UnspentSkillPoints = Math.Max(skills.UnspentSkillPoints + modifiers.SkillPoints, 0);
        }

        if (modifiers.CampUpgradeCostMultiplier > 0f && modifiers.CampUpgradeCostMultiplier != 1f)
        {
            CampUpgradeCostMultiplier = modifiers.CampUpgradeCostMultiplier;
        }

        if (!_stats.TryGet(playerId, out _))
        {
            return;
        }

        ref StatsComponent stats = ref _stats.Get(playerId);

        if (modifiers.AllDamageMultiplier > 0f && modifiers.AllDamageMultiplier != 1f)
        {
            stats.AllDamageMultiplier = MathF.Max(stats.AllDamageMultiplier, 1f) * modifiers.AllDamageMultiplier;
        }

        if (modifiers.MaxHealthBonus > 0f)
        {
            stats.MaxHealth = MathF.Max(0f, stats.MaxHealth + modifiers.MaxHealthBonus);
            stats.CurrentHealth = MathF.Min(stats.CurrentHealth + modifiers.MaxHealthBonus, stats.MaxHealth);
        }

        if (modifiers.MinDreadFloor > 0f)
        {
            stats.MinDreadFloor = MathF.Max(stats.MinDreadFloor, modifiers.MinDreadFloor);
            stats.CurrentDread = MathF.Max(stats.CurrentDread, stats.MinDreadFloor);
        }

        if (modifiers.DreadAccumulationMultiplier > 0f && modifiers.DreadAccumulationMultiplier != 1f)
        {
            stats.DreadAccumulationMultiplier = MathF.Max(stats.DreadAccumulationMultiplier, 1f) * modifiers.DreadAccumulationMultiplier;
        }

        if (modifiers.LanternFuelEfficiencyMultiplier > 0f && modifiers.LanternFuelEfficiencyMultiplier != 1f)
        {
            stats.LanternFuelEfficiencyMultiplier = MathF.Max(stats.LanternFuelEfficiencyMultiplier, 1f) * modifiers.LanternFuelEfficiencyMultiplier;
        }
    }

    /// <summary>Camp upgrade cost multiplier; 1.0 by default, 0.8 after the Warden trusts the player (T8.2).</summary>
    public float CampUpgradeCostMultiplier { get; private set; } = 1f;

    /// <summary>Restores the camp upgrade cost multiplier from a save snapshot; non-positive values restore 1.0 (T8.2).</summary>
    public void RestoreCampUpgradeCostMultiplier(float multiplier)
    {
        CampUpgradeCostMultiplier = multiplier > 0f && float.IsFinite(multiplier) ? multiplier : 1f;
    }

    /// <summary>
    /// Clears every quest, world flag and branch consequence so a save snapshot or a new Ashen Pilgrimage cycle
    /// starts from a clean world (T8.5).
    /// </summary>
    public void ResetProgress()
    {
        _activeQuests.Clear();
        _completedQuestIds.Clear();
        _worldFlags.Clear();
        _resolvedBranches.Clear();
        CampUpgradeCostMultiplier = 1f;
    }

    /// <summary>Removes both event subscriptions. The bus keeps no reference to the service afterwards.</summary>
    public void Dispose()
    {
        _events.Unsubscribe<EntityDiedEvent>(OnEntityDied);
        _events.Unsubscribe<ItemCollectedEvent>(OnItemCollected);
        _events.Unsubscribe<BossDefeatedEvent>(OnBossDefeated);
        _activeQuests.Clear();
        _completedQuestIds.Clear();
        _worldFlags.Clear();
        _resolvedBranches.Clear();
    }

    /// <summary>
    /// Marks the boss of the campaign as defeated without ending the campaign (T11.6) and records a per-boss
    /// <c>boss_defeated.&lt;EnemyId&gt;</c> world flag for the Trial of Ash and future reactivity (T21.3).
    /// </summary>
    private void OnBossDefeated(BossDefeatedEvent evt)
    {
        _worldFlags.Add(BossDefeatedWorldFlag);

        // Spawned enemies keep their enemy id in ClassId, so the flag is stable across saves.
        if (_stats.TryGet(evt.BossEntityId, out StatsComponent stats) && !string.IsNullOrWhiteSpace(stats.ClassId))
        {
            _worldFlags.Add(TrialOfAshService.BossDefeatedFlag(stats.ClassId));
        }
    }

    /// <summary>
    /// Seeds <see cref="QuestObjectiveType.CollectItem"/> objectives from the player's current inventory and recovers
    /// the boss quest item once when the boss is already defeated (T11.6).
    /// </summary>
    private void SyncCollectObjectivesFromInventory(ActiveQuest quest)
    {
        IReadOnlyList<QuestObjectiveDefinition> objectives = quest.Definition.Objectives;

        if (objectives.Count == 0)
        {
            return;
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int p = 0; p < players.Length; p++)
        {
            int player = players[p];

            if (!_inventories.TryGet(player, out InventoryComponent inventory))
            {
                continue;
            }

            for (int j = 0; j < objectives.Count; j++)
            {
                QuestObjectiveDefinition objective = objectives[j];

                if (objective.Type != QuestObjectiveType.CollectItem)
                {
                    continue;
                }

                int count = CountInventoryItem(inventory, objective.TargetId);

                if (count == 0
                    && _worldFlags.Contains(BossDefeatedWorldFlag)
                    && string.Equals(objective.TargetId, BossQuestItemId, StringComparison.OrdinalIgnoreCase)
                    && AddInventoryItem(inventory, objective.TargetId, 1))
                {
                    count = 1;
                }

                if (count > 0)
                {
                    quest.AddProgress(j, count);
                }
            }

            break;
        }

        if (quest.AreObjectivesComplete)
        {
            quest.State = QuestState.ReadyToTurnIn;
        }
    }

    private static int CountInventoryItem(InventoryComponent inventory, string itemId)
    {
        int total = 0;

        for (int i = 0; i < inventory.Items.Count; i++)
        {
            if (string.Equals(inventory.Items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                total += inventory.Items[i].Quantity;
            }
        }

        return total;
    }

    /// <summary>Counts one player kill against matching <see cref="QuestObjectiveType.KillArchetype"/> objectives.</summary>
    private void OnEntityDied(EntityDiedEvent evt)
    {
        int dead = evt.EntityId;
        int killer = evt.KillerId;

        if (dead == killer
            || !_entities.IsAlive(dead)
            || !_entities.IsAlive(killer)
            || !_players.Contains(killer)
            || _trainingEnemies.Contains(dead)
            || _killTracked.Contains(dead))
        {
            return;
        }

        if (!_stats.TryGet(dead, out StatsComponent deadStats)
            || !_enemies.TryGetValue(deadStats.ClassId, out EnemyDefinition? definition))
        {
            return;
        }

        bool matchedArchetype = AdvanceObjectives(QuestObjectiveType.KillArchetype, GetArchetypeName(definition.Archetype), 1);
        bool matchedEnemy = AdvanceObjectives(QuestObjectiveType.KillEnemy, definition.Id, 1);

        if (matchedArchetype || matchedEnemy)
        {
            _killTracked.Add(dead, default);
        }
    }

    /// <summary>Builds the archetype name lookup once, outside the update path.</summary>
    private static Dictionary<EnemyArchetype, string> CreateArchetypeNames()
    {
        EnemyArchetype[] archetypes = Enum.GetValues<EnemyArchetype>();
        Dictionary<EnemyArchetype, string> names = new(archetypes.Length);

        for (int i = 0; i < archetypes.Length; i++)
        {
            names[archetypes[i]] = archetypes[i].ToString();
        }

        return names;
    }

    /// <summary>Data name of an archetype, for example <c>Beast</c>, without allocating per death.</summary>
    private static string GetArchetypeName(EnemyArchetype archetype)
    {
        return _archetypeNames.TryGetValue(archetype, out string? name) ? name : string.Empty;
    }

    /// <summary>Counts a pickup against matching <see cref="QuestObjectiveType.CollectItem"/> objectives.</summary>
    private void OnItemCollected(ItemCollectedEvent evt)
    {
        AdvanceObjectives(QuestObjectiveType.CollectItem, evt.ItemId, evt.Quantity);
    }

    /// <summary>
    /// Adds progress to every matching objective and promotes quests that just became ready. Returns
    /// <see langword="true"/> when at least one objective matched, so a death is only marked once it was counted.
    /// </summary>
    private bool AdvanceObjectives(QuestObjectiveType type, string targetId, int amount)
    {
        if (amount <= 0 || string.IsNullOrWhiteSpace(targetId))
        {
            return false;
        }

        bool matched = false;

        for (int i = 0; i < _activeQuests.Count; i++)
        {
            ActiveQuest quest = _activeQuests[i];

            if (quest.State != QuestState.InProgress)
            {
                continue;
            }

            IReadOnlyList<QuestObjectiveDefinition> objectives = quest.Definition.Objectives;

            for (int j = 0; j < objectives.Count; j++)
            {
                QuestObjectiveDefinition objective = objectives[j];

                if (objective.Type != type
                    || !string.Equals(objective.TargetId, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                quest.AddProgress(j, amount);
                matched = true;
            }

            if (quest.AreObjectivesComplete)
            {
                quest.State = QuestState.ReadyToTurnIn;
            }
        }

        return matched;
    }
}

/// <summary>
/// Loads the data-driven quest book from <c>Data/Quests/quests.json</c>. A missing file, invalid JSON or
/// malformed entry is reported through the warning sink and skipped; loading never throws because of user data
/// (AGENTS.md fallback rule).
/// </summary>
public static class QuestLoader
{
    public const string QuestsFileName = "quests.json";

    private const string QuestsFolderName = "Quests";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the shipped quests from <c>{AppContext.BaseDirectory}/Data/Quests/quests.json</c>.</summary>
    public static IReadOnlyDictionary<string, QuestDefinition> LoadQuests(Action<string>? warningSink = null)
    {
        return LoadQuests(Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, QuestsFolderName), warningSink);
    }

    /// <summary>
    /// Loads every valid quest from <c>{questsDirectory}/quests.json</c>, keyed by <see cref="QuestDefinition.Id"/>
    /// using a case-insensitive comparer. Invalid entries are skipped with a warning.
    /// </summary>
    public static IReadOnlyDictionary<string, QuestDefinition> LoadQuests(string questsDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(questsDirectory);

        Action<string> warn = warningSink ?? DefaultWarningSink;
        Dictionary<string, QuestDefinition> quests = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(questsDirectory, QuestsFileName);

        if (!File.Exists(path))
        {
            warn($"Quest data file not found: {path}");
            return quests;
        }

        QuestFileDto? file = ReadQuestFile(path, warn, out bool readFailed);

        if (readFailed)
        {
            return quests;
        }

        if (file?.Quests is null)
        {
            warn(file is null
                ? $"Quest data file is empty or null: {path}"
                : $"Quest data file has no 'quests' array: {path}");

            return quests;
        }

        for (int i = 0; i < file.Quests.Length; i++)
        {
            QuestDefinitionDto? dto = file.Quests[i];

            if (dto is null)
            {
                warn($"Skipping null quest entry at index {i} in {path}.");
                continue;
            }

            if (!TryCreateDefinition(dto, i, path, warn, out QuestDefinition definition))
            {
                continue;
            }

            if (!quests.TryAdd(definition.Id, definition))
            {
                warn($"Skipping duplicate quest '{definition.Id}' in {path}; the first definition wins.");
            }
        }

        return quests;
    }

    private static QuestFileDto? ReadQuestFile(string path, Action<string> warn, out bool readFailed)
    {
        readFailed = false;

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<QuestFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Quest data file has invalid JSON ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (IOException exception)
        {
            warn($"Quest data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Quest data file could not be read ({path}): {exception.Message}");
            readFailed = true;
            return null;
        }
    }

    private static bool TryCreateDefinition(
        QuestDefinitionDto dto,
        int index,
        string path,
        Action<string> warn,
        out QuestDefinition definition)
    {
        definition = null!;

        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            warn($"Skipping quest entry at index {index} in {path}: missing 'id'.");
            return false;
        }

        string id = dto.Id.Trim();

        if (string.IsNullOrWhiteSpace(dto.TitleKey))
        {
            warn($"Skipping quest '{id}' in {path}: missing 'titleKey'.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.DescriptionKey))
        {
            warn($"Skipping quest '{id}' in {path}: missing 'descriptionKey'.");
            return false;
        }

        if (!TryCreateObjectives(dto.Objectives, id, path, warn, out QuestObjectiveDefinition[] objectives))
        {
            return false;
        }

        if (!TryCreateRewards(dto.Rewards, id, path, warn, out QuestRewardDefinition rewards))
        {
            return false;
        }

        if (!TryCreateBranches(dto.Branches, id, path, warn, out QuestBranchDefinition[] branches))
        {
            return false;
        }

        definition = new QuestDefinition
        {
            Id = id,
            TitleKey = dto.TitleKey.Trim(),
            DescriptionKey = dto.DescriptionKey.Trim(),
            IntroDialogueKey = dto.IntroDialogueKey?.Trim() ?? string.Empty,
            InProgressDialogueKey = dto.InProgressDialogueKey?.Trim() ?? string.Empty,
            TurnInDialogueKey = dto.TurnInDialogueKey?.Trim() ?? string.Empty,
            IdleChatterKey = dto.IdleChatterKey?.Trim() ?? string.Empty,
            Objectives = objectives,
            Rewards = rewards,
            Branches = branches,
            SpareEnemyId = dto.SpareEnemyId?.Trim() ?? string.Empty,
            SpareHealthThreshold = dto.SpareHealthThreshold ?? 0f,
            SpareRewardItemId = dto.SpareRewardItemId?.Trim() ?? string.Empty,
            PrerequisiteQuestId = dto.PrerequisiteQuestId?.Trim() ?? string.Empty,
            CompletesCampaign = dto.CompletesCampaign,
        };

        return true;
    }

    private static bool TryCreateObjectives(
        QuestObjectiveDto?[]? dtos,
        string questId,
        string path,
        Action<string> warn,
        out QuestObjectiveDefinition[] objectives)
    {
        objectives = Array.Empty<QuestObjectiveDefinition>();

        if (dtos is null || dtos.Length == 0)
        {
            warn($"Skipping quest '{questId}' in {path}: it has no objectives.");
            return false;
        }

        QuestObjectiveDefinition[] created = new QuestObjectiveDefinition[dtos.Length];

        for (int i = 0; i < dtos.Length; i++)
        {
            QuestObjectiveDto? dto = dtos[i];

            if (dto is null)
            {
                warn($"Skipping quest '{questId}' in {path}: objective at index {i} is null.");
                return false;
            }

            if (!Enum.TryParse(dto.Type, ignoreCase: true, out QuestObjectiveType type) || !Enum.IsDefined(type))
            {
                warn($"Skipping quest '{questId}' in {path}: unknown objective type '{dto.Type}'.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(dto.TargetId))
            {
                warn($"Skipping quest '{questId}' in {path}: objective at index {i} is missing 'targetId'.");
                return false;
            }

            if (dto.RequiredCount < 1)
            {
                warn($"Skipping quest '{questId}' in {path}: objective '{dto.TargetId}' needs a positive 'requiredCount'.");
                return false;
            }

            created[i] = new QuestObjectiveDefinition
            {
                Type = type,
                TargetId = dto.TargetId.Trim(),
                RequiredCount = dto.RequiredCount,
            };
        }

        objectives = created;
        return true;
    }

    private static bool TryCreateRewards(
        QuestRewardDto? dto,
        string questId,
        string path,
        Action<string> warn,
        out QuestRewardDefinition rewards)
    {
        rewards = new QuestRewardDefinition();

        if (dto is null)
        {
            return true;
        }

        if (dto.XP < 0)
        {
            warn($"Skipping quest '{questId}' in {path}: 'xp' cannot be negative.");
            return false;
        }

        if (dto.Gold < 0)
        {
            warn($"Skipping quest '{questId}' in {path}: 'gold' cannot be negative.");
            return false;
        }

        string?[]? itemDtos = dto.ItemIds;
        List<string> itemIds = new(itemDtos?.Length ?? 0);

        if (itemDtos is not null)
        {
            for (int i = 0; i < itemDtos.Length; i++)
            {
                string? itemId = itemDtos[i];

                if (string.IsNullOrWhiteSpace(itemId))
                {
                    warn($"Ignoring blank reward item at index {i} of quest '{questId}' in {path}.");
                    continue;
                }

                itemIds.Add(itemId.Trim());
            }
        }

        rewards = new QuestRewardDefinition
        {
            XP = dto.XP,
            ItemIds = itemIds,
            Gold = dto.Gold,
        };

        return true;
    }

    private static QuestBranchModifiers CreateModifiers(QuestBranchModifiersDto? dto)
    {
        if (dto is null)
        {
            return new QuestBranchModifiers();
        }

        return new QuestBranchModifiers
        {
            SkillPoints = dto.SkillPoints ?? 0,
            CampUpgradeCostMultiplier = dto.CampUpgradeCostMultiplier is > 0f ? dto.CampUpgradeCostMultiplier.Value : 1f,
            AllDamageMultiplier = dto.AllDamageMultiplier is > 0f ? dto.AllDamageMultiplier.Value : 1f,
            MaxHealthBonus = dto.MaxHealthBonus ?? 0f,
            MinDreadFloor = dto.MinDreadFloor ?? 0f,
            DreadAccumulationMultiplier = dto.DreadAccumulationMultiplier is > 0f ? dto.DreadAccumulationMultiplier.Value : 1f,
            LanternFuelEfficiencyMultiplier = dto.LanternFuelEfficiencyMultiplier is > 0f ? dto.LanternFuelEfficiencyMultiplier.Value : 1f,
        };
    }

    private static bool TryCreateBranches(
        QuestBranchDto?[]? dtos,
        string questId,
        string path,
        Action<string> warn,
        out QuestBranchDefinition[] branches)
    {
        branches = Array.Empty<QuestBranchDefinition>();

        if (dtos is null)
        {
            return true;
        }

        List<QuestBranchDefinition> created = new(dtos.Length);

        for (int i = 0; i < dtos.Length; i++)
        {
            QuestBranchDto? dto = dtos[i];

            if (dto is null)
            {
                warn($"Skipping null branch at index {i} of quest '{questId}' in {path}.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(dto.BranchId))
            {
                warn($"Skipping branch at index {i} of quest '{questId}' in {path}: missing 'branchId'.");
                continue;
            }

            if (!TryCreateRewards(dto.Rewards, questId, path, warn, out QuestRewardDefinition rewards))
            {
                warn($"Skipping branch '{dto.BranchId}' of quest '{questId}' in {path}: invalid rewards.");
                continue;
            }

            string[] worldFlags = Array.Empty<string>();

            if (dto.WorldFlagSet is not null)
            {
                List<string> flags = new(dto.WorldFlagSet.Length);

                for (int j = 0; j < dto.WorldFlagSet.Length; j++)
                {
                    string? flag = dto.WorldFlagSet[j];

                    if (!string.IsNullOrWhiteSpace(flag))
                    {
                        flags.Add(flag.Trim());
                    }
                }

                worldFlags = flags.ToArray();
            }

            created.Add(new QuestBranchDefinition
            {
                BranchId = dto.BranchId.Trim(),
                TitleKey = dto.TitleKey?.Trim() ?? string.Empty,
                ChoicePromptKey = dto.ChoicePromptKey?.Trim() ?? string.Empty,
                TargetNpcId = dto.TargetNpcId?.Trim() ?? string.Empty,
                Rewards = rewards,
                WorldFlagSet = worldFlags,
                Modifiers = CreateModifiers(dto.Modifiers),
            });
        }

        branches = created.ToArray();
        return true;
    }

    private static void DefaultWarningSink(string message)
    {
        Debug.WriteLine("[QuestLoader] " + message);
    }

    private sealed class QuestFileDto
    {
        public QuestDefinitionDto?[]? Quests { get; set; }
    }

    private sealed class QuestDefinitionDto
    {
        public string? Id { get; set; }

        public string? TitleKey { get; set; }

        public string? DescriptionKey { get; set; }

        public string? IntroDialogueKey { get; set; }

        public string? InProgressDialogueKey { get; set; }

        public string? TurnInDialogueKey { get; set; }

        public string? IdleChatterKey { get; set; }

        public QuestObjectiveDto?[]? Objectives { get; set; }

        public QuestRewardDto? Rewards { get; set; }

        public QuestBranchDto?[]? Branches { get; set; }

        public string? PrerequisiteQuestId { get; set; }

        public string? SpareEnemyId { get; set; }

        public float? SpareHealthThreshold { get; set; }

        public string? SpareRewardItemId { get; set; }

        public bool CompletesCampaign { get; set; }
    }

    private sealed class QuestBranchDto
    {
        public string? BranchId { get; set; }

        public string? TitleKey { get; set; }

        public string? ChoicePromptKey { get; set; }

        public string? TargetNpcId { get; set; }

        public QuestRewardDto? Rewards { get; set; }

        public string?[]? WorldFlagSet { get; set; }

        public QuestBranchModifiersDto? Modifiers { get; set; }
    }

    private sealed class QuestBranchModifiersDto
    {
        public int? SkillPoints { get; set; }

        public float? CampUpgradeCostMultiplier { get; set; }

        public float? AllDamageMultiplier { get; set; }

        public float? MaxHealthBonus { get; set; }

        public float? MinDreadFloor { get; set; }

        public float? DreadAccumulationMultiplier { get; set; }

        public float? LanternFuelEfficiencyMultiplier { get; set; }
    }

    private sealed class QuestObjectiveDto
    {
        public string? Type { get; set; }

        public string? TargetId { get; set; }

        public int RequiredCount { get; set; } = 1;
    }

    private sealed class QuestRewardDto
    {
        public int XP { get; set; }

        public string?[]? ItemIds { get; set; }

        public int Gold { get; set; }
    }
}
