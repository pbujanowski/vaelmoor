using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>Kind of conversation currently shown by <see cref="DialogueOverlay"/> (T10.8).</summary>
public enum DialogueKind
{
    /// <summary>No conversation is open.</summary>
    Hidden,

    /// <summary>NPC intro pitch for an available quest, with accept and decline choices.</summary>
    Intro,

    /// <summary>Reminder while the accepted quest is still in progress, with a leave choice.</summary>
    InProgress,

    /// <summary>Ready to hand in; confirmation grants the rewards (or a branch picker is shown).</summary>
    ReadyToTurnIn,

    /// <summary>Rumor or lore chatter when the NPC has no quest to offer.</summary>
    IdleChatter,

    /// <summary>Branching quest resolution picker (T8.2 branch defs).</summary>
    BranchChoice,

    /// <summary>First-run opening beat shown through the shared dialogue panel (T24.1).</summary>
    Opening,
}

/// <summary>One selectable line of a dialogue prompt. Pure data (T10.8).</summary>
public readonly struct DialogueOption
{
    public DialogueOption(string optionId, string labelKey)
    {
        OptionId = optionId ?? string.Empty;
        LabelKey = labelKey ?? string.Empty;
    }

    /// <summary>Stable option id, for example <see cref="DialogueOverlay.AcceptOptionId"/>.</summary>
    public string OptionId { get; }

    /// <summary>Localization key of the button label.</summary>
    public string LabelKey { get; }
}

/// <summary>
/// Dialogue and branching choice prompt state (T8.2, T10.8). Pure UI state: the game drives it with a prompt key and a
/// list of branch choices, or the gameplay interaction system fills it with NPC context, dialogue text and options.
/// The selected choice is read back after confirmation.
/// </summary>
public sealed class DialogueOverlay
{
    /// <summary>Option id of the "[Accept Quest]" choice.</summary>
    public const string AcceptOptionId = "accept";

    /// <summary>Option id of the "[Decline]" choice.</summary>
    public const string DeclineOptionId = "decline";

    /// <summary>Option id of the turn-in confirmation choice.</summary>
    public const string ConfirmOptionId = "confirm";

    /// <summary>Option id of the "[Leave]" choice.</summary>
    public const string LeaveOptionId = "leave";

    /// <summary>Option id of the merchant "[Trade]" choice (T14.3).</summary>
    public const string TradeOptionId = "trade";

    public const string AcceptLabelKey = "dialogue.choice.accept";
    public const string DeclineLabelKey = "dialogue.choice.decline";
    public const string ConfirmLabelKey = "dialogue.choice.turnIn";
    public const string LeaveLabelKey = "dialogue.choice.leave";
    public const string TradeLabelKey = "dialogue.choice.trade";

    private IReadOnlyList<QuestBranchDefinition> _choices = Array.Empty<QuestBranchDefinition>();
    private IReadOnlyList<DialogueOption> _options = Array.Empty<DialogueOption>();
    private MenuNavigationHelper _navigation;

    /// <summary>True while a dialogue or choice prompt is on screen.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>Kind of conversation currently shown; <see cref="DialogueKind.Hidden"/> when none.</summary>
    public DialogueKind Kind { get; private set; } = DialogueKind.Hidden;

    /// <summary>Data id of the speaking NPC, for example <c>Warden</c>.</summary>
    public string NpcId { get; private set; } = string.Empty;

    /// <summary>Localization key of the speaking NPC's name.</summary>
    public string NpcNameKey { get; private set; } = string.Empty;

    /// <summary>Portrait or sprite key of the speaking NPC; renderers fall back to a greybox when missing.</summary>
    public string PortraitKey { get; private set; } = string.Empty;

    /// <summary>Quest id the conversation concerns; empty for idle chatter with no quest.</summary>
    public string QuestId { get; private set; } = string.Empty;

    /// <summary>Localization key of the spoken dialogue text.</summary>
    public string TextKey { get; private set; } = string.Empty;

    /// <summary>Localization key of the branch choice prompt text (T8.2).</summary>
    public string PromptKey { get; private set; } = string.Empty;

    /// <summary>Objective target id shown in the in-progress reminder, for example <c>Beast</c>.</summary>
    public string ObjectiveTargetId { get; private set; } = string.Empty;

    /// <summary>Current objective progress count for the in-progress reminder.</summary>
    public int ObjectiveCurrent { get; private set; }

    /// <summary>Required objective count for the in-progress reminder.</summary>
    public int ObjectiveRequired { get; private set; }

    /// <summary>Branch choices currently offered (branch prompt only).</summary>
    public IReadOnlyList<QuestBranchDefinition> Choices => _choices;

    /// <summary>Dialogue options currently offered (non-branch dialogues).</summary>
    public IReadOnlyList<DialogueOption> Options => _options;

    /// <summary>Index of the highlighted choice, or -1 when none.</summary>
    public int SelectedIndex { get; private set; } = -1;

    /// <summary>Branch id the player confirmed, or an empty string while undecided.</summary>
    public string ConfirmedBranchId { get; private set; } = string.Empty;

    /// <summary>Option id the player confirmed, or an empty string while undecided.</summary>
    public string ConfirmedOptionId { get; private set; } = string.Empty;

    private int OptionCount => Kind == DialogueKind.BranchChoice ? _choices.Count + _options.Count : _options.Count;

    /// <summary>
    /// Shows a quest conversation with full NPC context, dialogue text key and explicit options (T10.8).
    /// </summary>
    public void ShowDialogue(
        DialogueKind kind,
        string npcId,
        string npcNameKey,
        string portraitKey,
        string questId,
        string textKey,
        IReadOnlyList<DialogueOption>? options = null,
        string objectiveTargetId = "",
        int objectiveCurrent = 0,
        int objectiveRequired = 0,
        string promptKey = "")
    {
        Kind = kind;
        NpcId = npcId ?? string.Empty;
        NpcNameKey = npcNameKey ?? string.Empty;
        PortraitKey = portraitKey ?? string.Empty;
        QuestId = questId ?? string.Empty;
        TextKey = textKey ?? string.Empty;
        PromptKey = promptKey ?? string.Empty;
        ObjectiveTargetId = objectiveTargetId ?? string.Empty;
        ObjectiveCurrent = objectiveCurrent;
        ObjectiveRequired = objectiveRequired;
        _choices = Array.Empty<QuestBranchDefinition>();
        _options = options ?? Array.Empty<DialogueOption>();
        SelectedIndex = _options.Count > 0 ? 0 : -1;
        ConfirmedBranchId = string.Empty;
        ConfirmedOptionId = string.Empty;
        IsVisible = kind != DialogueKind.Hidden;
        _navigation.Reset();
    }

    /// <summary>
    /// Shows a branching turn-in choice with NPC context and the quest's turn-in dialogue key (T10.8). Extra action
    /// options, such as a merchant's [Trade], are listed after the branch choices (T14.3).
    /// </summary>
    public void ShowBranchDialogue(
        string npcId,
        string npcNameKey,
        string portraitKey,
        string questId,
        string textKey,
        string promptKey,
        IReadOnlyList<QuestBranchDefinition> choices,
        IReadOnlyList<DialogueOption>? options = null)
    {
        Kind = DialogueKind.BranchChoice;
        NpcId = npcId ?? string.Empty;
        NpcNameKey = npcNameKey ?? string.Empty;
        PortraitKey = portraitKey ?? string.Empty;
        QuestId = questId ?? string.Empty;
        TextKey = textKey ?? string.Empty;
        PromptKey = promptKey ?? string.Empty;
        ObjectiveTargetId = string.Empty;
        ObjectiveCurrent = 0;
        ObjectiveRequired = 0;
        _options = options ?? Array.Empty<DialogueOption>();
        _choices = choices ?? Array.Empty<QuestBranchDefinition>();
        SelectedIndex = OptionCount > 0 ? 0 : -1;
        ConfirmedBranchId = string.Empty;
        ConfirmedOptionId = string.Empty;
        IsVisible = OptionCount > 0;
        _navigation.Reset();
    }

    /// <summary>Shows a new branching choice prompt.</summary>
    public void Show(string promptKey, IReadOnlyList<QuestBranchDefinition> choices)
    {
        ShowBranchDialogue(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, promptKey, choices);
    }

    /// <summary>
    /// Reads discrete vertical navigation from <paramref name="input"/> and moves the highlight one step at a time
    /// while the prompt is visible.
    /// </summary>
    public void Update(float dt, InputService input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!IsVisible)
        {
            return;
        }

        int vertical = _navigation.ReadVertical(input.MoveDirection.Y, dt);

        if (vertical != 0)
        {
            MoveSelection(vertical);
        }
    }

    /// <summary>Moves the highlight up or down, wrapping around the list.</summary>
    public void MoveSelection(int delta)
    {
        int count = OptionCount;

        if (!IsVisible || count == 0)
        {
            return;
        }

        int next = SelectedIndex + delta;

        if (next < 0)
        {
            next = count - 1;
        }
        else if (next >= count)
        {
            next = 0;
        }

        SelectedIndex = next;
    }

    /// <summary>Selects an option by index when it is in range; returns false otherwise.</summary>
    public bool Select(int index)
    {
        if (!IsVisible || index < 0 || index >= OptionCount)
        {
            return false;
        }

        SelectedIndex = index;
        return true;
    }

    /// <summary>Confirms the highlighted choice and hides the prompt, keeping the context until the next dialogue.</summary>
    public bool Confirm()
    {
        int count = OptionCount;

        if (!IsVisible || SelectedIndex < 0 || SelectedIndex >= count)
        {
            return false;
        }

        ConfirmedBranchId = string.Empty;
        ConfirmedOptionId = string.Empty;

        if (Kind == DialogueKind.BranchChoice && SelectedIndex < _choices.Count)
        {
            ConfirmedBranchId = _choices[SelectedIndex].BranchId;
        }
        else
        {
            int optionIndex = Kind == DialogueKind.BranchChoice ? SelectedIndex - _choices.Count : SelectedIndex;

            if (optionIndex >= 0 && optionIndex < _options.Count)
            {
                ConfirmedOptionId = _options[optionIndex].OptionId;
            }
        }

        IsVisible = false;
        return true;
    }

    /// <summary>Hides the prompt without choosing and clears its context.</summary>
    public void Hide()
    {
        IsVisible = false;
        Kind = DialogueKind.Hidden;
        NpcId = string.Empty;
        NpcNameKey = string.Empty;
        PortraitKey = string.Empty;
        QuestId = string.Empty;
        TextKey = string.Empty;
        PromptKey = string.Empty;
        ObjectiveTargetId = string.Empty;
        ObjectiveCurrent = 0;
        ObjectiveRequired = 0;
        _choices = Array.Empty<QuestBranchDefinition>();
        _options = Array.Empty<DialogueOption>();
        SelectedIndex = -1;
        ConfirmedBranchId = string.Empty;
        ConfirmedOptionId = string.Empty;
        _navigation.Reset();
    }
}
