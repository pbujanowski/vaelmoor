using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>
/// Lightweight branching choice prompt (T8.2). Pure UI state: the game drives it with a prompt key and a list of
/// branch choices, and reads the selected branch id back.
/// </summary>
public sealed class DialogueOverlay
{
    private IReadOnlyList<QuestBranchDefinition> _choices = Array.Empty<QuestBranchDefinition>();
    private MenuNavigationHelper _navigation;

    /// <summary>True while a choice prompt is on screen.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>Localization key of the prompt text.</summary>
    public string PromptKey { get; private set; } = string.Empty;

    /// <summary>Choices currently offered.</summary>
    public IReadOnlyList<QuestBranchDefinition> Choices => _choices;

    /// <summary>Index of the highlighted choice, or -1 when none.</summary>
    public int SelectedIndex { get; private set; } = -1;

    /// <summary>Branch id the player confirmed, or an empty string while undecided.</summary>
    public string ConfirmedBranchId { get; private set; } = string.Empty;

    /// <summary>Shows a new branching choice prompt.</summary>
    public void Show(string promptKey, IReadOnlyList<QuestBranchDefinition> choices)
    {
        PromptKey = promptKey ?? string.Empty;
        _choices = choices ?? Array.Empty<QuestBranchDefinition>();
        SelectedIndex = _choices.Count > 0 ? 0 : -1;
        ConfirmedBranchId = string.Empty;
        IsVisible = _choices.Count > 0;
        _navigation.Reset();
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
        if (!IsVisible || _choices.Count == 0)
        {
            return;
        }

        int next = SelectedIndex + delta;

        if (next < 0)
        {
            next = _choices.Count - 1;
        }
        else if (next >= _choices.Count)
        {
            next = 0;
        }

        SelectedIndex = next;
    }

    /// <summary>Confirms the highlighted choice and hides the prompt.</summary>
    public bool Confirm()
    {
        if (!IsVisible || SelectedIndex < 0 || SelectedIndex >= _choices.Count)
        {
            return false;
        }

        ConfirmedBranchId = _choices[SelectedIndex].BranchId;
        IsVisible = false;
        return true;
    }

    /// <summary>Hides the prompt without choosing.</summary>
    public void Hide()
    {
        IsVisible = false;
        SelectedIndex = -1;
        ConfirmedBranchId = string.Empty;
        _navigation.Reset();
    }
}
