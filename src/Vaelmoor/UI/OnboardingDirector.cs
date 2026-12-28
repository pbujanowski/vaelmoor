using Vaelmoor.Models;
using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>Ordered first-run tutorial hints (T11.4). <see cref="Complete"/> means every hint was handled.</summary>
public enum OnboardingStep
{
    /// <summary>Camp arrival: talk to the Warden, the Quartermaster and MossWitch.</summary>
    CampArrival = 0,

    /// <summary>First dark zone: move and toggle the lantern.</summary>
    DarknessLantern = 1,

    /// <summary>First enemy telegraphed attack: attack or guard/parry.</summary>
    CombatBasics = 2,

    /// <summary>Backstep and dodge footwork.</summary>
    Footwork = 3,

    /// <summary>Inventory and equipment.</summary>
    Inventory = 4,

    /// <summary>Campfire rest and lantern fuel.</summary>
    CampfireFuel = 5,

    /// <summary>Every hint was handled; no further prompt is shown.</summary>
    Complete = 6,
}

/// <summary>Ordered first-run opening beats (T24.1). <see cref="Complete"/> means the opening ended.</summary>
public enum IntroBeat
{
    /// <summary>Wake by the campfire: rest at it or speak with the camp NPCs.</summary>
    WakingAtCamp = 0,

    /// <summary>Light or snuff the lantern and learn what it does to Dread.</summary>
    LanternAndDread = 1,

    /// <summary>The first step past the palisade into AshSwamp.</summary>
    IntoAshSwamp = 2,

    /// <summary>The first Dread whisper hint from the mire.</summary>
    FirstWhisper = 3,

    /// <summary>The opening ended; no further opening beat is shown.</summary>
    Complete = 4,
}

/// <summary>
/// State and string cache of the contextual first-run hints (T11.4). It is decoupled from <c>GraphicsDevice</c> and
/// <c>SpriteBatch</c> so xUnit can test it without an OpenGL context.
/// <para>
/// The director never blocks, pauses or consumes input. Every hint advances only on the matching player action and
/// its title and body lines are cached on step, language or profile changes, so <see cref="Update"/> and the getters
/// allocate nothing in steady state (AGENTS.md zero-allocation rule).
/// </para>
/// </summary>
public sealed class OnboardingDirector : IDisposable
{
    /// <summary>Number of active hint steps before <see cref="OnboardingStep.Complete"/>.</summary>
    public const int ActiveStepCount = 6;

    /// <summary>Step index stored when every hint was handled.</summary>
    public const int CompletedStepIndex = (int)OnboardingStep.Complete;

    /// <summary>Maximum cached body lines of one hint.</summary>
    public const int MaxBodyLines = 3;

    /// <summary>Maximum characters per wrapped body line.</summary>
    public const int MaxLineCharacters = 52;

    /// <summary>Speed below which the move stick does not count as movement.</summary>
    public const float MoveInputEpsilon = 0.01f;

    /// <summary>Number of opening beats before <see cref="IntroBeat.Complete"/> (T24.1).</summary>
    public const int IntroBeatCount = 4;

    /// <summary>Beat index stored when the opening ended (T24.1).</summary>
    public const int IntroCompleteIndex = (int)IntroBeat.Complete;

    /// <summary>Data id of the campfire voice that speaks the opening beats (T24.1).</summary>
    public const string IntroSpeakerId = "Campfire";

    /// <summary>Localization key of the continue/skip control hint shown with each opening beat (T24.1).</summary>
    public const string IntroHintKey = "intro.hint";

    private static readonly string[] _introSpeakerKeys =
    {
        "intro.waking.speaker",
        "intro.lantern.speaker",
        "intro.swamp.speaker",
        "intro.whisper.speaker",
    };

    private static readonly string[] _introBodyKeys =
    {
        "intro.waking.body",
        "intro.lantern.body",
        "intro.swamp.body",
        "intro.whisper.body",
    };

    private static readonly string[] _titleKeys =
    {
        "onboarding.campArrival.title",
        "onboarding.darknessLantern.title",
        "onboarding.combat.title",
        "onboarding.footwork.title",
        "onboarding.inventory.title",
        "onboarding.campfire.title",
    };

    private static readonly string[] _bodyKeys =
    {
        "onboarding.campArrival.body",
        "onboarding.darknessLantern.body",
        "onboarding.combat.body",
        "onboarding.footwork.body",
        "onboarding.inventory.body",
        "onboarding.campfire.body",
    };

    private readonly LocalizationService _localization;
    private readonly string[] _lines = new string[MaxBodyLines];

    private string _title = string.Empty;
    private string _playerName = string.Empty;
    private CharacterGender _gender = CharacterGender.Male;
    private int _lineCount;
    private bool _hintsEnabled = true;
    private bool _suppressed;
    private bool _combatTriggered;
    private bool _movedInDarkZone;
    private bool _lanternToggled;
    private bool _lastZoneSafe = true;
    private bool _campfireInRange;
    private DialogueOverlay? _dialogue;
    private bool _introSeen = true;
    private IntroBeat _introBeat = IntroBeat.Complete;

    public OnboardingDirector(
        LocalizationService localization,
        int initialStep = 0,
        bool introSeen = true,
        DialogueOverlay? dialogue = null)
    {
        ArgumentNullException.ThrowIfNull(localization);

        _localization = localization;
        _dialogue = dialogue;
        _introSeen = introSeen;
        Step = (OnboardingStep)ClampStep(initialStep);

        if (!introSeen)
        {
            StartIntro();
        }

        RefreshPrompt();
        _localization.Changed += OnLocalizationChanged;
    }

    /// <summary>Current hint step.</summary>
    public OnboardingStep Step { get; private set; }

    /// <summary>Step as a plain integer for save persistence.</summary>
    public int StepIndex => (int)Step;

    /// <summary>True when every hint was handled.</summary>
    public bool IsComplete => Step == OnboardingStep.Complete;

    /// <summary>True while the current hint has a visible prompt.</summary>
    public bool IsPromptVisible => _hintsEnabled && !_suppressed && !IsComplete && !IsIntroActive && IsStepTriggered();

    /// <summary>True once the first-run opening was finished or skipped (T24.1).</summary>
    public bool IntroSeen => _introSeen;

    /// <summary>Current opening beat (T24.1); <see cref="IntroBeat.Complete"/> when inactive or done.</summary>
    public IntroBeat IntroBeat => _introBeat;

    /// <summary>True while the first-run opening is playing (T24.1).</summary>
    public bool IsIntroActive => !_introSeen && _introBeat != IntroBeat.Complete;

    /// <summary>
    /// True while the opening owns gameplay input, like an open conversation (T24.1). It becomes false when the
    /// opening ends, is skipped or was already seen.
    /// </summary>
    public bool IsInputLocked => IsIntroActive;

    /// <summary>True when the persisted tutorial-hints setting is on.</summary>
    public bool HintsEnabled => _hintsEnabled;

    /// <summary>Cached title of the current hint; empty when complete.</summary>
    public string Title => _title;

    /// <summary>Cached body lines of the current hint; empty when complete.</summary>
    public ReadOnlySpan<string> BodyLines => _lines.AsSpan(0, _lineCount);

    /// <summary>Clamps a stored step index into the valid range.</summary>
    public static int ClampStep(int stepIndex)
    {
        return Math.Clamp(stepIndex, 0, CompletedStepIndex);
    }

    /// <summary>Applies the persisted tutorial-hints setting; when off, no prompt shows and no step advances.</summary>
    public void SetHintsEnabled(bool enabled)
    {
        _hintsEnabled = enabled;
    }

    /// <summary>Shows or hides the prompt while a HUD overlay, shop, dialogue or menu is open.</summary>
    public void SetSuppressed(bool suppressed)
    {
        _suppressed = suppressed;
    }

    /// <summary>Binds the shared dialogue overlay that renders the first-run opening beats (T24.1).</summary>
    public void AttachDialogue(DialogueOverlay? dialogue)
    {
        if (ReferenceEquals(_dialogue, dialogue))
        {
            return;
        }

        if (_dialogue is not null && _dialogue.Kind == DialogueKind.Opening && _dialogue.IsVisible)
        {
            _dialogue.Hide();
        }

        _dialogue = dialogue;

        if (IsIntroActive)
        {
            ShowCurrentIntroBeat();
        }
    }

    /// <summary>
    /// Applies the persisted opening flag (T24.1). False starts the opening at the first beat; true ends it and
    /// hides an opening beat that is still on screen.
    /// </summary>
    public void SetIntroSeen(bool seen)
    {
        if (seen)
        {
            bool wasActive = IsIntroActive;
            _introSeen = true;
            _introBeat = IntroBeat.Complete;

            if (wasActive)
            {
                HideOpeningDialogue();
            }

            return;
        }

        _introSeen = false;

        if (_introBeat == IntroBeat.Complete)
        {
            StartIntro();
        }
    }

    /// <summary>
    /// Drives the opening from live input: confirm/interact advances one beat and back/cancel skips the whole
    /// opening (T24.1). Does nothing when the opening is inactive.
    /// </summary>
    public void UpdateIntro(InputService input)
    {
        ArgumentNullException.ThrowIfNull(input);

        UpdateIntro(input.IsConfirmPressed || input.IsInteractPressed, input.IsBackPressed);
    }

    /// <summary>Primitive-input overload for tests; never allocates.</summary>
    public void UpdateIntro(bool advancePressed, bool skipPressed)
    {
        if (!IsIntroActive)
        {
            return;
        }

        if (skipPressed)
        {
            SkipIntro();
            return;
        }

        if (advancePressed)
        {
            AdvanceIntro();
        }
    }

    /// <summary>Skips the opening: marks it seen, hides the beat and releases the input lock (T24.1).</summary>
    public bool SkipIntro()
    {
        if (!IsIntroActive)
        {
            return false;
        }

        _introSeen = true;
        _introBeat = IntroBeat.Complete;
        HideOpeningDialogue();
        return true;
    }

    /// <summary>Restores a persisted step; sub-step progress restarts from zero.</summary>
    public void SetStep(int stepIndex)
    {
        Step = (OnboardingStep)ClampStep(stepIndex);
        _combatTriggered = false;
        _movedInDarkZone = false;
        _lanternToggled = false;
        _campfireInRange = false;
        RefreshPrompt();
    }

    /// <summary>Resets the onboarding for a fresh New Game.</summary>
    public void Reset()
    {
        SetStep(0);
    }

    /// <summary>Updates the cached profile used for the <c>{playerName}</c> text; refreshes only on a real change.</summary>
    public void SetPlayerProfile(string? playerName, CharacterGender gender)
    {
        string name = playerName ?? string.Empty;
        CharacterGender normalizedGender = gender == CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;

        if (string.Equals(name, _playerName, StringComparison.Ordinal) && normalizedGender == _gender)
        {
            return;
        }

        _playerName = name;
        _gender = normalizedGender;
        RefreshPrompt();
    }

    /// <summary>Advances the camp arrival hint after the player talked to an NPC.</summary>
    public void NotifyNpcInteracted()
    {
        if (Step == OnboardingStep.CampArrival && CanAdvance())
        {
            Advance();
        }
    }

    /// <summary>Arms the combat hint when an enemy begins a telegraphed attack.</summary>
    public void NotifyEnemyTelegraph()
    {
        if (Step == OnboardingStep.CombatBasics && CanAdvance())
        {
            _combatTriggered = true;
        }
    }

    /// <summary>Completes the combat hint after a successful parry.</summary>
    public void NotifyParry()
    {
        if (Step == OnboardingStep.CombatBasics && _combatTriggered && CanAdvance())
        {
            Advance();
        }
    }

    /// <summary>Completes the campfire hint after the player rested.</summary>
    public void NotifyCampfireRested()
    {
        if (Step == OnboardingStep.CampfireFuel && _campfireInRange && CanAdvance())
        {
            Advance();
        }
    }

    /// <summary>Reads the live input intents and advances the current hint on the matching player action.</summary>
    public void Update(float dt, InputService input, bool isZoneSafe, bool campfireInRange)
    {
        ArgumentNullException.ThrowIfNull(input);

        Update(
            dt,
            input.MoveDirection.LengthSquared() > MoveInputEpsilon,
            input.IsLanternPressed,
            input.IsAttackPressed,
            input.IsBlockHeld,
            input.IsBackstepPressed || input.IsDodgePressed,
            input.IsInventoryPressed,
            isZoneSafe,
            campfireInRange);
    }

    /// <summary>Primitive-input overload used by tests and the renderer; never allocates.</summary>
    public void Update(
        float dt,
        bool isMoving,
        bool lanternPressed,
        bool attackPressed,
        bool blockHeld,
        bool footworkPressed,
        bool inventoryPressed,
        bool isZoneSafe,
        bool campfireInRange)
    {
        _lastZoneSafe = isZoneSafe;
        _campfireInRange = campfireInRange;

        if (!CanAdvance())
        {
            return;
        }

        if (IsIntroActive)
        {
            return;
        }

        switch (Step)
        {
            case OnboardingStep.CampArrival:
                // Walking out of the camp replaces the camp hint with the dark-zone hint.
                if (!isZoneSafe)
                {
                    Advance();
                }

                break;

            case OnboardingStep.DarknessLantern:
                if (isZoneSafe)
                {
                    break;
                }

                if (isMoving)
                {
                    _movedInDarkZone = true;
                }

                if (lanternPressed)
                {
                    _lanternToggled = true;
                }

                if (_movedInDarkZone && _lanternToggled)
                {
                    Advance();
                }

                break;

            case OnboardingStep.CombatBasics:
                if (!_combatTriggered)
                {
                    break;
                }

                if (attackPressed || blockHeld)
                {
                    Advance();
                }

                break;

            case OnboardingStep.Footwork:
                if (footworkPressed)
                {
                    Advance();
                }

                break;

            case OnboardingStep.Inventory:
                if (inventoryPressed)
                {
                    Advance();
                }

                break;

            case OnboardingStep.CampfireFuel:
            case OnboardingStep.Complete:
            default:
                break;
        }
    }

    public void Dispose()
    {
        _localization.Changed -= OnLocalizationChanged;
    }

    private bool CanAdvance()
    {
        return _hintsEnabled && !_suppressed && !IsComplete && !IsIntroActive;
    }

    private void StartIntro()
    {
        _introBeat = IntroBeat.WakingAtCamp;
        ShowCurrentIntroBeat();
    }

    private void AdvanceIntro()
    {
        int next = Math.Min((int)_introBeat + 1, IntroCompleteIndex);

        if (next >= IntroCompleteIndex)
        {
            _introBeat = IntroBeat.Complete;
            _introSeen = true;
            HideOpeningDialogue();
            return;
        }

        _introBeat = (IntroBeat)next;
        ShowCurrentIntroBeat();
    }

    private void ShowCurrentIntroBeat()
    {
        if (_dialogue is null)
        {
            return;
        }

        int index = (int)_introBeat;

        if (index < 0 || index >= IntroBeatCount)
        {
            return;
        }

        _dialogue.ShowDialogue(
            DialogueKind.Opening,
            IntroSpeakerId,
            _introSpeakerKeys[index],
            string.Empty,
            string.Empty,
            _introBodyKeys[index],
            promptKey: IntroHintKey);
    }

    private void HideOpeningDialogue()
    {
        if (_dialogue is not null && _dialogue.IsVisible && _dialogue.Kind == DialogueKind.Opening)
        {
            _dialogue.Hide();
        }
    }

    private bool IsStepTriggered()
    {
        return Step switch
        {
            OnboardingStep.CampArrival => true,
            OnboardingStep.DarknessLantern => !_lastZoneSafe,
            OnboardingStep.CombatBasics => _combatTriggered,
            OnboardingStep.Footwork => true,
            OnboardingStep.Inventory => true,
            OnboardingStep.CampfireFuel => _campfireInRange,
            _ => false,
        };
    }

    private void Advance()
    {
        int next = Math.Min((int)Step + 1, CompletedStepIndex);
        Step = (OnboardingStep)next;
        _combatTriggered = false;
        _movedInDarkZone = false;
        _lanternToggled = false;
        _campfireInRange = false;
        RefreshPrompt();
    }

    private void RefreshPrompt()
    {
        int index = (int)Step;

        if (index < 0 || index >= ActiveStepCount)
        {
            _title = string.Empty;
            _lineCount = 0;
            return;
        }

        _title = _localization.Get(_titleKeys[index]);
        string body = _localization.FormatForPlayer(_bodyKeys[index], _playerName, _gender);
        WrapBody(body);
    }

    private void WrapBody(string body)
    {
        _lineCount = 0;
        int start = 0;

        while (start < body.Length && _lineCount < MaxBodyLines)
        {
            while (start < body.Length && body[start] == ' ')
            {
                start++;
            }

            int remaining = body.Length - start;

            if (remaining <= 0)
            {
                break;
            }

            if (remaining <= MaxLineCharacters)
            {
                _lines[_lineCount++] = body.Substring(start, remaining);
                break;
            }

            int limit = start + MaxLineCharacters;
            int breakIndex = -1;

            for (int i = limit; i > start; i--)
            {
                if (body[i] == ' ')
                {
                    breakIndex = i;
                    break;
                }
            }

            if (breakIndex <= start)
            {
                breakIndex = limit;
            }

            _lines[_lineCount++] = body.Substring(start, breakIndex - start);
            start = breakIndex;
        }
    }

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshPrompt();
    }
}
