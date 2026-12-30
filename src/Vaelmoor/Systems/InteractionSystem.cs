using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.UI;

namespace Vaelmoor.Systems;

/// <summary>
/// NPC interaction and quest conversations (T4.3, T10.8).
/// <para>
/// When the player presses the interact key, the system looks for the nearest <see cref="NPCComponent"/> that is
/// inside its own <see cref="NPCComponent.InteractRange"/> and in front of the player's
/// <see cref="TransformComponent.FacingDirection"/> (8-directional aiming, no mouse). Talking to an NPC opens a
/// <see cref="DialogueOverlay"/> conversation: available quests show the intro pitch with accept/decline choices,
/// active quests show the in-progress reminder, ready quests show the turn-in reaction (or branch picker), and NPCs
/// with nothing to offer speak idle rumors. The quest state only changes after the player confirms a choice.
/// </para>
/// <para>
/// Rewards are data-driven: XP goes through the public <see cref="ProgressionSystem.AwardExperience"/> entry point
/// and item ids are stacked into the player's <see cref="InventoryComponent"/>, capped by
/// <see cref="ItemDefinition.MaxStack"/> when an item catalogue is supplied (T6.4). The update only iterates the
/// sparse-set pools and rewards are granted on a confirmed key press, so resting frames allocate nothing.
/// </para>
/// </summary>
public sealed class InteractionSystem : ISystem
{
    /// <summary>Minimum dot between the player's facing and the direction to the NPC; <c>0.5</c> is the frontal 120° cone.</summary>
    public const float FacingDotThreshold = 0.5f;

    /// <summary>Maximum follow-up steps when an NPC walks its quest chain (T6.5).</summary>
    public const int MaxChainSteps = 16;

    public const string GenericIdleChatterKey = "dialogue.idle.generic";

    /// <summary>Localization key of the tier-5 capstone prompt header (T22.3).</summary>
    public const string SkillBranchTitleKey = "skill.branch.title";

    /// <summary>Localization key of the tier-5 capstone prompt rule line (T22.3).</summary>
    public const string SkillBranchPromptKey = "skill.branch.prompt";

    private static readonly DialogueOption[] _introOptions =
    {
        new(DialogueOverlay.AcceptOptionId, DialogueOverlay.AcceptLabelKey),
        new(DialogueOverlay.DeclineOptionId, DialogueOverlay.DeclineLabelKey),
    };

    private static readonly DialogueOption[] _confirmOptions =
    {
        new(DialogueOverlay.ConfirmOptionId, DialogueOverlay.ConfirmLabelKey),
        new(DialogueOverlay.LeaveOptionId, DialogueOverlay.LeaveLabelKey),
    };

    private static readonly DialogueOption[] _leaveOptions =
    {
        new(DialogueOverlay.LeaveOptionId, DialogueOverlay.LeaveLabelKey),
    };

    private static readonly DialogueOption[] _trialOptions =
    {
        new(TrialOfAshService.BeginOptionId, TrialOfAshService.BeginLabelKey),
        new(DialogueOverlay.LeaveOptionId, DialogueOverlay.LeaveLabelKey),
    };

    private static readonly DialogueOption[] _trainingOptions =
    {
        new(CampTrainingService.DuelOptionId, CampTrainingService.DuelLabelKey),
        new(CampTrainingService.SwarmOptionId, CampTrainingService.SwarmLabelKey),
        new(DialogueOverlay.LeaveOptionId, DialogueOverlay.LeaveLabelKey),
    };

    private static readonly DialogueOption[] _tradeOnlyOptions =
    {
        new(DialogueOverlay.TradeOptionId, DialogueOverlay.TradeLabelKey),
    };

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<NPCComponent> _npcs;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly ComponentPool<InventoryComponent> _inventories;
    private readonly ComponentPool<WorldPropComponent> _props;
    private readonly InputService _input;
    private readonly QuestService _quests;
    private readonly ProgressionSystem _progression;
    private readonly EventBus _events;
    private readonly IReadOnlyDictionary<string, ItemDefinition>? _items;
    private readonly DialogueOverlay _dialogue;
    private readonly TrialOfAshService? _trial;
    private readonly CampTrainingService? _training;
    private readonly ShrineService? _shrines;
    private int _dialoguePlayer = EntityManager.InvalidEntity;
    private int _dialogueNpc = EntityManager.InvalidEntity;
    private bool _dialogueBrazier;
    private bool _dialogueTraining;
    private bool _dialogueSkillBranch;
    private bool _dialogueShrine;
    private string _dialogueShrineId = string.Empty;

    public InteractionSystem(
        EntityManager entities,
        EventBus events,
        InputService input,
        QuestService quests,
        ProgressionSystem progression,
        IReadOnlyDictionary<string, ItemDefinition>? items = null,
        DialogueOverlay? dialogue = null,
        TrialOfAshService? trial = null,
        ShrineService? shrines = null,
        CampTrainingService? training = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(progression);

        _events = events;
        _input = input;
        _quests = quests;
        _progression = progression;
        _items = items;
        _dialogue = dialogue ?? new DialogueOverlay();
        _trial = trial;
        _training = training;
        _shrines = shrines;

        _transforms = entities.GetPool<TransformComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _npcs = entities.GetPool<NPCComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _inventories = entities.GetPool<InventoryComponent>();
        _props = entities.GetPool<WorldPropComponent>();
    }

    /// <summary>NPC entity the player talked to on the last interact press; <see cref="EntityManager.InvalidEntity"/> when none.</summary>
    public int LastInteractedNpc { get; private set; } = EntityManager.InvalidEntity;

    /// <summary>Quest id that changed state on the last confirmed dialogue; empty when nothing changed.</summary>
    public string LastTransitionedQuestId { get; private set; } = string.Empty;

    /// <summary>State the quest moved to on the last confirmed dialogue; only meaningful when <see cref="LastTransitionedQuestId"/> is set.</summary>
    public QuestState LastTransitionState { get; private set; }

    /// <summary>Shop id requested through the [Trade] dialogue option (T14.3).</summary>
    public string LastRequestedShopId { get; private set; } = string.Empty;

    /// <summary>True when the open conversation belongs to a Trial of Ash brazier (T21.3).</summary>
    public bool IsTrialDialogueOpen => _dialogueBrazier;

    /// <summary>True when the open conversation belongs to the camp training Sparring Post (T26.6).</summary>
    public bool IsTrainingDialogueOpen => _dialogueTraining;

    /// <summary>True when the open conversation is the tier-5 either/or capstone choice prompt (T22.3).</summary>
    public bool IsSkillBranchDialogueOpen => _dialogueSkillBranch;

    /// <summary>True when the open conversation belongs to a wayside shrine (T26.4).</summary>
    public bool IsShrineDialogueOpen => _dialogueShrine;

    /// <summary>Dialogue overlay currently driven by the interaction system (T10.8).</summary>
    public DialogueOverlay Dialogue => _dialogue;

    /// <summary>
    /// Acts on the edge-triggered interact press. While a conversation is open, movement navigates its options and
    /// interact confirms the highlighted one; otherwise the first living player that faces an NPC in range opens
    /// that NPC's conversation.
    /// </summary>
    public void Update(float dt)
    {
        if (_dialogue.IsVisible)
        {
            if (_input.IsBackPressed)
            {
                _dialogue.Hide();
                _dialoguePlayer = EntityManager.InvalidEntity;
                _dialogueNpc = EntityManager.InvalidEntity;
                _dialogueBrazier = false;
                _dialogueTraining = false;
                _dialogueSkillBranch = false;
                _dialogueShrine = false;
                _dialogueShrineId = string.Empty;
                return;
            }

            _dialogue.Update(dt, _input);

            if (_input.IsInteractPressed)
            {
                ConfirmDialogue();
            }

            return;
        }

        if (!_input.IsInteractPressed)
        {
            return;
        }

        ReadOnlySpan<int> players = _players.Entities;

        for (int i = 0; i < players.Length; i++)
        {
            int player = players[i];

            if (!_transforms.Contains(player) || IsDead(player))
            {
                continue;
            }

            TransformComponent transform = _transforms.Get(player);

            if (TryFindNpc(transform.Position, transform.FacingDirection, out int npc))
            {
                OpenDialogue(player, npc);
                return;
            }

            if (_shrines is not null && TryFindShrine(transform.Position, out int shrineProp))
            {
                OpenShrineDialogue(player, shrineProp);
                return;
            }

            if (_trial is not null && TryFindTrialBrazier(transform.Position, out _))
            {
                OpenTrialDialogue(player);
                return;
            }

            if (_training is not null && TryFindTrainingPost(transform.Position, out _))
            {
                OpenTrainingDialogue(player);
                return;
            }
        }
    }

    /// <summary>
    /// Confirms the highlighted dialogue option and applies its result. Quest acceptance and turn-in only happen
    /// here, after the player explicitly confirmed the choice. Returns true when the quest state changed.
    /// </summary>
    public bool ConfirmDialogue()
    {
        if (!_dialogue.IsVisible)
        {
            return false;
        }

        DialogueKind kind = _dialogue.Kind;
        string questId = _dialogue.QuestId;
        int player = _dialoguePlayer;

        if (!_dialogue.Confirm())
        {
            return false;
        }

        string optionId = _dialogue.ConfirmedOptionId;
        string branchId = _dialogue.ConfirmedBranchId;
        int npcEntity = _dialogueNpc;
        bool changed = false;

        if (_dialogueSkillBranch)
        {
            bool chosen = !string.IsNullOrWhiteSpace(branchId)
                && _progression.ChooseSkillBranch(player, branchId);
            _dialogue.Hide();
            _dialoguePlayer = EntityManager.InvalidEntity;
            _dialogueNpc = EntityManager.InvalidEntity;
            _dialogueBrazier = false;
            _dialogueTraining = false;
            _dialogueSkillBranch = false;
            return chosen;
        }

        if (_dialogueTraining)
        {
            // Training only starts a reward-suppressed practice wave; the quest book stays untouched (T26.6).
            bool started = _training is not null && _training.TryStart(player, optionId);
            HideTrainingDialogue();
            return started;
        }

        if (_dialogueBrazier)
        {
            // The brazier only starts the practice run; the quest book stays untouched (T21.3).
            bool started = string.Equals(optionId, TrialOfAshService.BeginOptionId, StringComparison.OrdinalIgnoreCase)
                && _trial is not null
                && _trial.TryStart(player);
            _dialogue.Hide();
            _dialoguePlayer = EntityManager.InvalidEntity;
            _dialogueNpc = EntityManager.InvalidEntity;
            _dialogueBrazier = false;
            return started;
        }

        if (_dialogueShrine)
        {
            // Leave always closes; a bargain that cannot be paid keeps the shrine prompt open for another choice.
            if (string.Equals(optionId, DialogueOverlay.LeaveOptionId, StringComparison.OrdinalIgnoreCase))
            {
                HideShrineDialogue();
                return false;
            }

            bool used = _shrines is not null && _shrines.TryUse(player, _dialogueShrineId, optionId);

            if (!used)
            {
                ShowShrineDialogue();
                return false;
            }

            HideShrineDialogue();
            return true;
        }

        if (string.Equals(optionId, DialogueOverlay.TradeOptionId, StringComparison.OrdinalIgnoreCase)
            && TryRequestShop(player, npcEntity))
        {
            _dialogue.Hide();
            _dialoguePlayer = EntityManager.InvalidEntity;
            _dialogueNpc = EntityManager.InvalidEntity;
            return false;
        }

        switch (kind)
        {
            case DialogueKind.Intro:
                if (string.Equals(optionId, DialogueOverlay.AcceptOptionId, StringComparison.OrdinalIgnoreCase)
                    && _quests.AcceptQuest(questId))
                {
                    RecordTransition(questId, QuestState.InProgress);
                    _events.Publish(new QuestAcceptedEvent(player, questId));
                    changed = true;
                }

                break;

            case DialogueKind.ReadyToTurnIn:
            case DialogueKind.BranchChoice:
                if (!string.IsNullOrWhiteSpace(branchId))
                {
                    if (_quests.TryResolveBranch(player, questId, branchId, out QuestDefinition branchDefinition, out QuestBranchDefinition branch))
                    {
                        RecordTransition(branchDefinition.Id, QuestState.Completed);
                        GrantRewards(player, branch.Rewards);

                        // The auto-save (T5.3) and other side effects hear about the hand-in through the bus.
                        _events.Publish(new QuestCompletedEvent(player, branchDefinition.Id, branchConfirmed: true));
                        changed = true;
                    }
                }
                else if (string.Equals(optionId, DialogueOverlay.ConfirmOptionId, StringComparison.OrdinalIgnoreCase)
                    && _quests.TryTurnIn(questId, out QuestDefinition definition))
                {
                    RecordTransition(definition.Id, QuestState.Completed);
                    GrantRewards(player, definition.Rewards);

                    // The auto-save (T5.3) and other side effects hear about the hand-in through the bus.
                    _events.Publish(new QuestCompletedEvent(player, definition.Id));
                    changed = true;
                }

                break;

            default:
                // InProgress, IdleChatter and declined Intro only close the conversation.
                break;
        }

        _dialogue.Hide();
        _dialoguePlayer = EntityManager.InvalidEntity;
        _dialogueNpc = EntityManager.InvalidEntity;
        _dialogueBrazier = false;
        _dialogueTraining = false;
        _dialogueSkillBranch = false;
        return changed;
    }

    /// <summary>
    /// Offers the class tier-5 either/or capstone choice through the existing branch choice prompt (T22.3). Each
    /// option maps to one skill of the group; confirming unlocks the chosen skill via
    /// <see cref="ProgressionSystem.ChooseSkillBranch"/> and locks the sibling for the run.
    /// </summary>
    public bool ShowSkillBranchPrompt(int player, SkillExclusiveGroup group)
    {
        if (group is null || group.Options.Count != 2 || !_stats.Contains(player) || IsDead(player))
        {
            return false;
        }

        LastInteractedNpc = EntityManager.InvalidEntity;
        LastTransitionedQuestId = string.Empty;
        LastRequestedShopId = string.Empty;
        _dialoguePlayer = player;
        _dialogueNpc = EntityManager.InvalidEntity;
        _dialogueBrazier = false;
        _dialogueTraining = false;
        _dialogueSkillBranch = true;

        QuestBranchDefinition[] choices =
        {
            CreateSkillChoice(group.Options[0]),
            CreateSkillChoice(group.Options[1]),
        };

        _dialogue.ShowBranchDialogue(
            string.Empty,
            SkillBranchTitleKey,
            string.Empty,
            string.Empty,
            string.Empty,
            SkillBranchPromptKey,
            choices);
        return true;
    }

    private static QuestBranchDefinition CreateSkillChoice(SkillDefinition skill)
    {
        return new QuestBranchDefinition
        {
            BranchId = skill.Id,
            TitleKey = string.IsNullOrWhiteSpace(skill.ChoiceKey) ? skill.NameKey : skill.ChoiceKey,
            ChoicePromptKey = skill.DescriptionKey,
        };
    }

    /// <summary>
    /// Opens the Ashen Brazier conversation (T21.3): title, authored flavor line and the [Begin the Trial] choice,
    /// or the locked line until at least one authored boss was defeated in this save.
    /// </summary>
    private void OpenTrialDialogue(int player)
    {
        bool unlocked = _trial is not null && _trial.HasAvailableBosses;
        LastInteractedNpc = EntityManager.InvalidEntity;
        LastTransitionedQuestId = string.Empty;
        LastRequestedShopId = string.Empty;
        _dialoguePlayer = player;
        _dialogueNpc = EntityManager.InvalidEntity;
        _dialogueBrazier = true;
        _dialogueTraining = false;
        _dialogueSkillBranch = false;

        _dialogue.ShowDialogue(
            DialogueKind.IdleChatter,
            TrialOfAshService.BrazierId,
            TrialOfAshService.BrazierNameKey,
            TrialOfAshService.BrazierPortraitKey,
            string.Empty,
            unlocked ? TrialOfAshService.BrazierFlavourKey : TrialOfAshService.BrazierLockedKey,
            unlocked ? _trialOptions : _leaveOptions);
    }

    /// <summary>Nearest wayside shrine inside its own interaction radius (T26.4).</summary>
    private bool TryFindShrine(Vector2 playerPosition, out int nearestProp)
    {
        nearestProp = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int prop = props[i];

            if (!_transforms.Contains(prop) || _props.Get(prop).Kind != WorldPropKind.Shrine)
            {
                continue;
            }

            float distanceSquared = (_transforms.Get(prop).Position - playerPosition).LengthSquared();
            float range = MathF.Max(_props.Get(prop).EffectRadius, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestProp = prop;
        }

        return nearestProp != EntityManager.InvalidEntity;
    }

    /// <summary>Opens the conversation of a wayside shrine, or its exhausted line when already used (T26.4).</summary>
    private void OpenShrineDialogue(int player, int propEntity)
    {
        string shrineId = _props.Get(propEntity).PropId;

        if (_shrines is null || !_shrines.TryGetShrine(shrineId, out ShrineDefinition shrine))
        {
            return;
        }

        LastInteractedNpc = EntityManager.InvalidEntity;
        LastTransitionedQuestId = string.Empty;
        LastRequestedShopId = string.Empty;
        _dialoguePlayer = player;
        _dialogueNpc = EntityManager.InvalidEntity;
        _dialogueBrazier = false;
        _dialogueTraining = false;
        _dialogueSkillBranch = false;
        _dialogueShrine = true;
        _dialogueShrineId = shrine.Id;
        ShowShrineDialogue();
    }

    private void ShowShrineDialogue()
    {
        if (_shrines is null || !_shrines.TryGetShrine(_dialogueShrineId, out ShrineDefinition shrine))
        {
            HideShrineDialogue();
            return;
        }

        bool completed = _shrines.IsCompleted(shrine.Id);
        IReadOnlyList<ShrineOptionDefinition> offers = shrine.Options;
        DialogueOption[] options = new DialogueOption[completed ? 1 : offers.Count + 1];
        int index = 0;

        if (!completed)
        {
            for (int i = 0; i < offers.Count; i++)
            {
                options[index++] = new DialogueOption(offers[i].Id, offers[i].LabelKey);
            }
        }

        options[index] = new DialogueOption(DialogueOverlay.LeaveOptionId, DialogueOverlay.LeaveLabelKey);
        _dialogue.ShowDialogue(
            DialogueKind.IdleChatter,
            shrine.Id,
            shrine.TitleKey,
            ShrineService.PortraitKey,
            string.Empty,
            completed ? ShrineService.ExhaustedFlavorKey : shrine.FlavorKey,
            options);
    }

    private void HideShrineDialogue()
    {
        _dialogue.Hide();
        _dialoguePlayer = EntityManager.InvalidEntity;
        _dialogueNpc = EntityManager.InvalidEntity;
        _dialogueBrazier = false;
        _dialogueTraining = false;
        _dialogueSkillBranch = false;
        _dialogueShrine = false;
        _dialogueShrineId = string.Empty;
    }

    /// <summary>Nearest Sparring Post inside its own interaction radius (T26.6).</summary>
    private bool TryFindTrainingPost(Vector2 playerPosition, out int nearestProp)
    {
        nearestProp = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int prop = props[i];

            if (!_transforms.Contains(prop) || _props.Get(prop).Kind != WorldPropKind.TrainingPost)
            {
                continue;
            }

            float distanceSquared = (_transforms.Get(prop).Position - playerPosition).LengthSquared();
            float range = MathF.Max(_props.Get(prop).EffectRadius, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestProp = prop;
        }

        return nearestProp != EntityManager.InvalidEntity;
    }

    /// <summary>
    /// Opens the Sparring Post conversation (T26.6): title, authored flavor line and the two wave choices plus
    /// leave. Confirming a wave starts reward-suppressed training; leave closes without spawning anything.
    /// </summary>
    private void OpenTrainingDialogue(int player)
    {
        LastInteractedNpc = EntityManager.InvalidEntity;
        LastTransitionedQuestId = string.Empty;
        LastRequestedShopId = string.Empty;
        _dialoguePlayer = player;
        _dialogueNpc = EntityManager.InvalidEntity;
        _dialogueBrazier = false;
        _dialogueTraining = true;
        _dialogueSkillBranch = false;
        _dialogueShrine = false;
        _dialogueShrineId = string.Empty;

        _dialogue.ShowDialogue(
            DialogueKind.IdleChatter,
            CampTrainingService.PropId,
            CampTrainingService.TitleKey,
            CampTrainingService.PortraitKey,
            string.Empty,
            CampTrainingService.FlavourKey,
            _trainingOptions);
    }

    private void HideTrainingDialogue()
    {
        _dialogue.Hide();
        _dialoguePlayer = EntityManager.InvalidEntity;
        _dialogueNpc = EntityManager.InvalidEntity;
        _dialogueBrazier = false;
        _dialogueTraining = false;
        _dialogueSkillBranch = false;
        _dialogueShrine = false;
        _dialogueShrineId = string.Empty;
    }

    /// <summary>Nearest Ashen Brazier inside its own interaction radius.</summary>
    private bool TryFindTrialBrazier(Vector2 playerPosition, out int nearestProp)
    {
        nearestProp = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        ReadOnlySpan<int> props = _props.Entities;

        for (int i = 0; i < props.Length; i++)
        {
            int prop = props[i];

            if (!_transforms.Contains(prop) || _props.Get(prop).Kind != WorldPropKind.TrialBrazier)
            {
                continue;
            }

            float distanceSquared = (_transforms.Get(prop).Position - playerPosition).LengthSquared();
            float range = MathF.Max(_props.Get(prop).EffectRadius, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestProp = prop;
        }

        return nearestProp != EntityManager.InvalidEntity;
    }

    /// <summary>Publishes the shop request when the NPC hosts a shop (T14.3).</summary>
    private bool TryRequestShop(int player, int npcEntity)
    {
        if (!_npcs.TryGet(npcEntity, out NPCComponent npc) || string.IsNullOrWhiteSpace(npc.ShopId))
        {
            return false;
        }

        LastRequestedShopId = npc.ShopId;
        _events.Publish(new ShopOpenRequestedEvent(player, npc.NpcId, npc.ShopId));
        return true;
    }

    /// <summary>Opens the conversation matching the NPC's current quest state (T10.8).</summary>
    private void OpenDialogue(int player, int npcEntity)
    {
        NPCComponent npc = _npcs.Get(npcEntity);
        LastInteractedNpc = npcEntity;
        LastTransitionedQuestId = string.Empty;
        LastRequestedShopId = string.Empty;
        _dialoguePlayer = player;
        _dialogueNpc = npcEntity;
        _dialogueBrazier = false;
        _dialogueTraining = false;
        _dialogueSkillBranch = false;

        // The game listens for this event to open the shop overlay of a merchant NPC (T7.5).
        _events.Publish(new NpcInteractedEvent(player, npcEntity, npc.NpcId));

        string portraitKey = npc.NpcId;

        if (string.IsNullOrWhiteSpace(npc.QuestId))
        {
            ShowIdle(npc, string.Empty, ResolveNpcIdleKey(npc, string.Empty), portraitKey);
            return;
        }

        string questId = ResolveOfferedQuest(npc.QuestId);

        switch (_quests.GetState(questId))
        {
            case QuestState.Available:
                if (_quests.TryGetDefinition(questId, out QuestDefinition available))
                {
                    _dialogue.ShowDialogue(
                        DialogueKind.Intro,
                        npc.NpcId,
                        npc.NameKey,
                        portraitKey,
                        questId,
                        available.IntroDialogueKey,
                        WithMerchantOption(npc, _introOptions));
                }
                else
                {
                    ShowIdle(npc, questId, ResolveNpcIdleKey(npc, string.Empty), portraitKey);
                }

                break;

            case QuestState.InProgress:
                ShowInProgress(npc, questId, portraitKey);
                break;

            case QuestState.ReadyToTurnIn:
                ShowTurnIn(npc, questId, portraitKey);
                break;

            default:
                ShowIdle(npc, questId, ResolveNpcIdleKey(npc, npc.QuestId), portraitKey);
                break;
        }
    }

    private void ShowInProgress(NPCComponent npc, string questId, string portraitKey)
    {
        ActiveQuest? active = _quests.FindActiveQuest(questId);

        if (active is null)
        {
            ShowIdle(npc, questId, ResolveNpcIdleKey(npc, npc.QuestId), portraitKey);
            return;
        }

        string objectiveTarget = string.Empty;
        int current = 0;
        int required = 0;

        if (active.Definition.Objectives.Count > 0)
        {
            QuestObjectiveDefinition objective = active.Definition.Objectives[0];
            objectiveTarget = objective.TargetId;
            required = objective.RequiredCount;
            current = active.GetObjectiveProgress(0);
        }

        _dialogue.ShowDialogue(
            DialogueKind.InProgress,
            npc.NpcId,
            npc.NameKey,
            portraitKey,
            questId,
            active.Definition.InProgressDialogueKey,
            WithMerchantOption(npc, _leaveOptions),
            objectiveTarget,
            current,
            required);
    }

    private void ShowTurnIn(NPCComponent npc, string questId, string portraitKey)
    {
        if (!_quests.TryGetDefinition(questId, out QuestDefinition definition))
        {
            ShowIdle(npc, questId, ResolveNpcIdleKey(npc, string.Empty), portraitKey);
            return;
        }

        List<QuestBranchDefinition>? matchingBranches = null;
        IReadOnlyList<QuestBranchDefinition> branches = definition.Branches;

        for (int i = 0; i < branches.Count; i++)
        {
            QuestBranchDefinition branch = branches[i];

            if (string.Equals(branch.TargetNpcId, npc.NpcId, StringComparison.OrdinalIgnoreCase))
            {
                matchingBranches ??= new List<QuestBranchDefinition>(branches.Count);
                matchingBranches.Add(branch);
            }
        }

        if (matchingBranches is { Count: > 0 })
        {
            IReadOnlyList<DialogueOption> branchOptions = string.IsNullOrWhiteSpace(npc.ShopId)
                ? Array.Empty<DialogueOption>()
                : _tradeOnlyOptions;
            _dialogue.ShowBranchDialogue(
                npc.NpcId,
                npc.NameKey,
                portraitKey,
                questId,
                definition.TurnInDialogueKey,
                matchingBranches[0].ChoicePromptKey,
                matchingBranches.ToArray(),
                branchOptions);
            return;
        }

        _dialogue.ShowDialogue(
            DialogueKind.ReadyToTurnIn,
            npc.NpcId,
            npc.NameKey,
            portraitKey,
            questId,
            definition.TurnInDialogueKey,
            WithMerchantOption(npc, _confirmOptions));
    }

    private void ShowIdle(NPCComponent npc, string questId, string idleKey, string portraitKey)
    {
        _dialogue.ShowDialogue(
            DialogueKind.IdleChatter,
            npc.NpcId,
            npc.NameKey,
            portraitKey,
            questId,
            string.IsNullOrWhiteSpace(idleKey) ? GenericIdleChatterKey : idleKey,
            WithMerchantOption(npc, _leaveOptions));
    }

    /// <summary>Appends the merchant [Trade] option when the NPC hosts a shop (T14.3).</summary>
    private static DialogueOption[] WithMerchantOption(NPCComponent npc, DialogueOption[] baseOptions)
    {
        if (string.IsNullOrWhiteSpace(npc.ShopId))
        {
            return baseOptions;
        }

        DialogueOption[] options = new DialogueOption[baseOptions.Length + 1];
        Array.Copy(baseOptions, options, baseOptions.Length);
        options[baseOptions.Length] = new DialogueOption(DialogueOverlay.TradeOptionId, DialogueOverlay.TradeLabelKey);
        return options;
    }

    /// <summary>
    /// Idle rumor of the NPC: a flag-gated authored variant when its world flag is set (T23.2), then quest idle
    /// chatter when available, then the NPC's own idle key (T14.3).
    /// </summary>
    private string ResolveNpcIdleKey(NPCComponent npc, string questId)
    {
        NpcFlagDialogueVariant[]? variants = npc.FlagDialogueVariants;

        if (variants is not null)
        {
            for (int i = 0; i < variants.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(variants[i].DialogueKey)
                    && _quests.HasWorldFlag(variants[i].Flag))
                {
                    return variants[i].DialogueKey;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(questId))
        {
            string questIdleKey = ResolveIdleChatterKey(questId);

            if (!string.IsNullOrWhiteSpace(questIdleKey))
            {
                return questIdleKey;
            }
        }

        return string.IsNullOrWhiteSpace(npc.IdleChatterKey) ? GenericIdleChatterKey : npc.IdleChatterKey;
    }

    /// <summary>
    /// Quest the NPC offers now: its own quest until it is completed, then each follow-up quest that names it as
    /// the prerequisite (T6.5). The loop is bounded, so a cyclic quest chain cannot spin forever.
    /// </summary>
    private string ResolveOfferedQuest(string firstQuestId)
    {
        string questId = firstQuestId;

        for (int i = 0; i < MaxChainSteps; i++)
        {
            if (_quests.GetState(questId) != QuestState.Completed)
            {
                break;
            }

            string next = _quests.GetNextQuestId(questId);

            if (string.IsNullOrEmpty(next) || string.Equals(next, questId, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            questId = next;
        }

        return questId;
    }

    /// <summary>Idle chatter key of the last quest in the NPC's chain (T10.8).</summary>
    private string ResolveIdleChatterKey(string firstQuestId)
    {
        string questId = firstQuestId;

        for (int i = 0; i < MaxChainSteps; i++)
        {
            string next = _quests.GetFollowingQuestId(questId);

            if (string.IsNullOrEmpty(next) || string.Equals(next, questId, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            questId = next;
        }

        return _quests.TryGetDefinition(questId, out QuestDefinition definition)
            ? definition.IdleChatterKey
            : string.Empty;
    }

    private void RecordTransition(string questId, QuestState state)
    {
        LastTransitionedQuestId = questId;
        LastTransitionState = state;
    }

    /// <summary>
    /// Nearest NPC inside its interact range and in the frontal cone. A player standing exactly on the NPC may
    /// always interact, because there is no direction to check.
    /// </summary>
    private bool TryFindNpc(Vector2 playerPosition, Vector2 facingDirection, out int nearestNpc)
    {
        nearestNpc = EntityManager.InvalidEntity;
        float nearestDistanceSquared = float.MaxValue;
        Vector2 facing = NormalizeOrZero(facingDirection);
        ReadOnlySpan<int> npcs = _npcs.Entities;

        for (int i = 0; i < npcs.Length; i++)
        {
            int npc = npcs[i];

            if (!_transforms.Contains(npc))
            {
                continue;
            }

            Vector2 delta = _transforms.Get(npc).Position - playerPosition;
            float distanceSquared = delta.LengthSquared();
            float range = MathF.Max(_npcs.Get(npc).InteractRange, 0f);

            if (distanceSquared > range * range || distanceSquared >= nearestDistanceSquared)
            {
                continue;
            }

            if (distanceSquared > 0f
                && (facing.LengthSquared() <= 0f || Vector2.Dot(Vector2.Normalize(delta), facing) < FacingDotThreshold))
            {
                continue;
            }

            nearestDistanceSquared = distanceSquared;
            nearestNpc = npc;
        }

        return nearestNpc != EntityManager.InvalidEntity;
    }

    /// <summary>Applies the XP and item rewards of the handed-in quest to the player.</summary>
    private void GrantRewards(int player, QuestRewardDefinition rewards)
    {
        if (rewards.XP > 0)
        {
            // The progression system subscribes to this event, so the interaction system holds no reference to it.
            _events.Publish(new ExperienceRequestedEvent(player, rewards.XP));
        }

        IReadOnlyList<string> itemIds = rewards.ItemIds;

        for (int i = 0; i < itemIds.Count; i++)
        {
            AddItem(player, itemIds[i]);
        }
    }

    /// <summary>
    /// Stacks one reward item into an existing slot or appends a new one when the inventory has room. The data-driven
    /// <see cref="ItemDefinition.MaxStack"/> is enforced like the loot pickup (T6.4): a reward that would exceed the
    /// limit is skipped, so a stack never grows past its cap.
    /// </summary>
    private void AddItem(int player, string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || !_inventories.TryGet(player, out InventoryComponent inventory))
        {
            return;
        }

        List<InventorySlot> items = inventory.Items;
        int maxStack = GetMaxStack(itemId);

        for (int i = 0; i < items.Count; i++)
        {
            if (!string.Equals(items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (maxStack > 0 && items[i].Quantity + 1 > maxStack)
            {
                return;
            }

            items[i] = new InventorySlot(items[i].ItemId, items[i].Quantity + 1);
            return;
        }

        if (items.Count >= inventory.MaxSlots || (maxStack > 0 && 1 > maxStack))
        {
            return;
        }

        items.Add(new InventorySlot(itemId, 1));
    }

    /// <summary>Maximum stack of an item; <c>0</c> (unlimited) when there is no item catalogue or entry.</summary>
    private int GetMaxStack(string itemId)
    {
        return _items is not null && _items.TryGetValue(itemId, out ItemDefinition? item)
            ? Math.Max(item.MaxStack, 0)
            : 0;
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private static Vector2 NormalizeOrZero(Vector2 direction)
    {
        return direction.LengthSquared() > 0f ? Vector2.Normalize(direction) : Vector2.Zero;
    }
}
