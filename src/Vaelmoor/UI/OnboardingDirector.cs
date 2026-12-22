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

    public OnboardingDirector(LocalizationService localization, int initialStep = 0)
    {
        ArgumentNullException.ThrowIfNull(localization);

        _localization = localization;
        Step = (OnboardingStep)ClampStep(initialStep);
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
    public bool IsPromptVisible => _hintsEnabled && !_suppressed && !IsComplete && IsStepTriggered();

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
        return _hintsEnabled && !_suppressed && !IsComplete;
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
