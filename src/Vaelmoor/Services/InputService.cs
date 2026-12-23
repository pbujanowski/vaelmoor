using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Vaelmoor.Services;

/// <summary>Device the player used last (T7.3). Drives the keyboard or gamepad prompts of the HUD legend.</summary>
public enum InputDeviceType
{
    Keyboard,
    GamePad,
}

/// <summary>
/// Polls keyboard and gamepad once per frame and exposes game intents.
/// "Pressed" values are edge-triggered: they are true for one frame only.
/// </summary>
public sealed class InputService
{
    public const float StickDeadZone = 0.25f;

    public const Keys AttackKey = Keys.J;
    public const Keys DodgeKey = Keys.Space;
    public const Keys BlockKey = Keys.K;
    public const Keys InteractKey = Keys.E;
    public const Keys InventoryKey = Keys.Tab;
    public const Keys InventoryAltKey = Keys.I;
    public const Keys BestiaryKey = Keys.B;
    public const Keys JournalKey = Keys.M;
    public const Keys CrouchKey = Keys.C;
    public const Keys LanternKey = Keys.F;
    public const Keys AbilityKey = Keys.Q;
    public const Keys DebugToggleKey = Keys.F1;

    /// <summary>Keyboard key that shows or hides the HUD control legend (T7.3).</summary>
    public const Keys LegendToggleKey = Keys.H;
    public const Keys PauseKey = Keys.Escape;
    public const Keys RespawnKey = Keys.R;
    public const Keys ContinueKey = Keys.Enter;
    public const Keys ClassSelectKey1 = Keys.D1;
    public const Keys ClassSelectKey2 = Keys.D2;
    public const Keys ClassSelectKey3 = Keys.D3;

    public const Buttons AttackButton = Buttons.X;
    public const Buttons DodgeButton = Buttons.B;
    public const Buttons BlockButton = Buttons.LeftShoulder;
    public const Buttons InteractButton = Buttons.A;
    public const Buttons BackstepButton = Buttons.A;
    public const Buttons InventoryButton = Buttons.Y;
    public const Buttons CrouchButton = Buttons.RightStick;
    public const Buttons LanternButton = Buttons.RightShoulder;
    public const Buttons AbilityButton = Buttons.LeftShoulder;
    public const Buttons DebugToggleButton = Buttons.Back;
    public const Buttons JournalButton = Buttons.LeftStick;

    /// <summary>GamePad button that shows or hides the HUD control legend; never <see cref="DebugToggleButton"/> (T7.3).</summary>
    public const Buttons LegendToggleButton = Buttons.DPadDown;
    public const Buttons PauseButton = Buttons.Start;

    // T10.10 haptic pulses: (low frequency, high frequency, duration in seconds).
    public const float LightHitLowFrequency = 0.15f;
    public const float LightHitHighFrequency = 0.25f;
    public const float LightHitDuration = 0.08f;
    public const float HeavyHitLowFrequency = 0.35f;
    public const float HeavyHitHighFrequency = 0.45f;
    public const float HeavyHitDuration = 0.14f;
    public const float ParryLowFrequency = 0.40f;
    public const float ParryHighFrequency = 0.75f;
    public const float ParryDuration = 0.16f;
    public const float PlayerDamagedLowFrequency = 0.55f;
    public const float PlayerDamagedHighFrequency = 0.35f;
    public const float PlayerDamagedDuration = 0.20f;
    public const float BossPhaseLowFrequency = 0.85f;
    public const float BossPhaseHighFrequency = 0.60f;
    public const float BossPhaseDuration = 0.40f;

    /// <summary>Damage amount at or above which a hit counts as heavy for haptic feedback (T10.10).</summary>
    public const float HeavyHitThreshold = 20f;

    // Every enum value is copied once at static init, so the device scan never allocates inside Update().
    private static readonly Keys[] _allKeys = Enum.GetValues<Keys>();
    private static readonly Buttons[] _allButtons = Enum.GetValues<Buttons>();

    private readonly IInputSource _source;
    private readonly EventBus? _events;
    private SettingsService? _settings;
    private float _rumbleTimer;
    private float _lowFreq;
    private float _highFreq;
    private bool _motorsRunning;

    private const int MaxTypedCharacters = 16;

    private readonly char[] _typedChars = new char[MaxTypedCharacters];
    private KeyboardState _previousKeyboard;
    private GamePadState _previousGamePad;
    private bool _hasPreviousSnapshot;

    public InputService(EventBus? events = null, SettingsService? settings = null)
        : this(new MonoGameInputSource(), events, settings)
    {
    }

    public InputService(IInputSource source, EventBus? events = null, SettingsService? settings = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _events = events;
        _settings = settings;

        if (_events is not null)
        {
            _events.Subscribe<DamageDealtEvent>(OnDamageDealt);
            _events.Subscribe<ParrySuccessEvent>(OnParrySuccess);
            _events.Subscribe<PlayerDamagedEvent>(OnPlayerDamaged);
            _events.Subscribe<BossPhaseChangedEvent>(OnBossPhaseChanged);
            _events.Subscribe<PlayerDiedEvent>(OnPlayerDied);
        }
    }

    /// <summary>Settings governing haptic feedback; <see langword="null"/> keeps vibration enabled (T10.10).</summary>
    public SettingsService? Settings
    {
        get => _settings;
        set => _settings = value;
    }

    /// <summary>
    /// Entity id of the player for haptic filtering; negative accepts events from any source (T10.10).
    /// </summary>
    public int PlayerEntityId { get; set; } = -1;

    /// <summary>Remaining haptic pulse time in seconds (T10.10).</summary>
    public float RumbleTimer => _rumbleTimer;

    /// <summary>Low-frequency motor strength of the active haptic pulse (T10.10).</summary>
    public float RumbleLowFrequency => _lowFreq;

    /// <summary>High-frequency motor strength of the active haptic pulse (T10.10).</summary>
    public float RumbleHighFrequency => _highFreq;

    /// <summary>True while the controller motors are driven non-zero (T10.10).</summary>
    public bool IsRumbleActive => _motorsRunning;

    /// <summary>Device the player used last; starts on <see cref="InputDeviceType.Keyboard"/> (T7.3).</summary>
    public InputDeviceType ActiveDevice { get; private set; } = InputDeviceType.Keyboard;

    /// <summary>Key badge shown for the interact prompt on the active device.</summary>
    public string InteractKeyBadge => ActiveDevice == InputDeviceType.GamePad ? "A" : "E";

    /// <summary>Formats a world-space interaction prompt for the active device, for example <c>E  Talk</c>.</summary>
    public string FormatInteractionPrompt(string action) => InteractKeyBadge + "  " + (action ?? string.Empty);

    /// <summary>True for one frame when the legend toggle was pressed (H or DPad down).</summary>
    public bool IsLegendTogglePressed { get; private set; }

    /// <summary>Move axis in screen space: X right, Y down. Length is at most 1.</summary>
    public Vector2 MoveDirection { get; private set; }

    public bool IsAttackPressed { get; private set; }

    public bool IsDodgePressed { get; private set; }

    /// <summary>
    /// Defensive footwork press (T7.2): Space or GamePad A. <see cref="Systems.ActionStateSystem"/> turns it into
    /// the universal quick backstep while moving backward or standing still, and into the class dodge otherwise.
    /// </summary>
    public bool IsBackstepPressed { get; private set; }

    public bool IsBlockHeld { get; private set; }

    public bool IsInteractPressed { get; private set; }

    public bool IsInventoryPressed { get; private set; }

    /// <summary>True for one frame when the bestiary overlay key was pressed (B, T8.4).</summary>
    public bool IsBestiaryPressed { get; private set; }

    /// <summary>True for one frame when the journal overlay key was pressed (M / Left Stick, T11.5).</summary>
    public bool IsJournalPressed { get; private set; }

    public bool IsCrouchPressed { get; private set; }

    public bool IsLanternPressed { get; private set; }

    public bool IsAbilityPressed { get; private set; }

    public bool IsDebugTogglePressed { get; private set; }

    public bool IsPausePressed { get; private set; }

    /// <summary>Respawn request on the death overlay (T5.2). Keyboard only: the gamepad has no free face button.</summary>
    public bool IsRespawnPressed { get; private set; }

    /// <summary>Main menu request to continue the saved run (T5.3). Keyboard only: Enter.</summary>
    public bool IsContinuePressed { get; private set; }

    /// <summary>Class picked this frame: 1, 2 or 3; 0 when no class key was pressed.</summary>
    public int ClassSelectionPressed { get; private set; }

    /// <summary>Menu confirm press: Enter or GamePad A.</summary>
    public bool IsConfirmPressed { get; private set; }

    /// <summary>Menu back press: Escape or GamePad B.</summary>
    public bool IsBackPressed { get; private set; }

    /// <summary>Backspace press for character-creator name editing (T10.7).</summary>
    public bool IsBackspacePressed { get; private set; }

    /// <summary>Vertical overlay scroll up press (T14.5): PageUp or GamePad DPad up is not free, so keyboard only.</summary>
    public bool IsScrollUpPressed { get; private set; }

    /// <summary>Vertical overlay scroll down press (T14.5): PageDown.</summary>
    public bool IsScrollDownPressed { get; private set; }

    /// <summary>Characters typed this frame for name entry (T10.7); zero-allocation view over an internal buffer.</summary>
    public ReadOnlySpan<char> TypedCharacters => _typedChars.AsSpan(0, TypedCharacterCount);

    /// <summary>Number of characters typed this frame (T10.7).</summary>
    public int TypedCharacterCount { get; private set; }

    /// <summary>Reads the devices and updates every intent without advancing haptic timers.</summary>
    public void Update()
    {
        Update(0f);
    }

    /// <summary>Reads the devices, updates every intent and decays the haptic pulse. Call once per frame.</summary>
    public void Update(float dt)
    {
        InputSnapshot snapshot = _source.Poll();

        KeyboardState keyboard = snapshot.Keyboard;
        GamePadState gamePad = snapshot.GamePad;

        KeyboardState previousKeyboard = _hasPreviousSnapshot ? _previousKeyboard : default;
        GamePadState previousGamePad = _hasPreviousSnapshot ? _previousGamePad : default;

        MoveDirection = ReadMoveDirection(keyboard, gamePad);

        IsAttackPressed = IsKeyPressed(keyboard, previousKeyboard, AttackKey)
            || IsButtonPressed(gamePad, previousGamePad, AttackButton);
        IsDodgePressed = IsKeyPressed(keyboard, previousKeyboard, DodgeKey)
            || IsButtonPressed(gamePad, previousGamePad, DodgeButton);
        IsBackstepPressed = IsKeyPressed(keyboard, previousKeyboard, DodgeKey)
            || IsButtonPressed(gamePad, previousGamePad, BackstepButton);
        IsBlockHeld = keyboard.IsKeyDown(BlockKey)
            || gamePad.IsButtonDown(BlockButton);
        IsInteractPressed = IsKeyPressed(keyboard, previousKeyboard, InteractKey)
            || IsButtonPressed(gamePad, previousGamePad, InteractButton);
        IsInventoryPressed = IsKeyPressed(keyboard, previousKeyboard, InventoryKey)
            || IsKeyPressed(keyboard, previousKeyboard, InventoryAltKey)
            || IsButtonPressed(gamePad, previousGamePad, InventoryButton);
        IsBestiaryPressed = IsKeyPressed(keyboard, previousKeyboard, BestiaryKey);
        IsJournalPressed = IsKeyPressed(keyboard, previousKeyboard, JournalKey)
            || IsButtonPressed(gamePad, previousGamePad, JournalButton);
        IsCrouchPressed = IsKeyPressed(keyboard, previousKeyboard, CrouchKey)
            || IsButtonPressed(gamePad, previousGamePad, CrouchButton);
        IsLanternPressed = IsKeyPressed(keyboard, previousKeyboard, LanternKey)
            || IsButtonPressed(gamePad, previousGamePad, LanternButton);
        IsAbilityPressed = IsKeyPressed(keyboard, previousKeyboard, AbilityKey)
            || IsButtonPressed(gamePad, previousGamePad, AbilityButton);
        IsDebugTogglePressed = IsKeyPressed(keyboard, previousKeyboard, DebugToggleKey)
            || IsButtonPressed(gamePad, previousGamePad, DebugToggleButton);
        IsPausePressed = IsKeyPressed(keyboard, previousKeyboard, PauseKey)
            || IsButtonPressed(gamePad, previousGamePad, PauseButton);
        IsLegendTogglePressed = IsKeyPressed(keyboard, previousKeyboard, LegendToggleKey)
            || IsButtonPressed(gamePad, previousGamePad, LegendToggleButton);
        IsRespawnPressed = IsKeyPressed(keyboard, previousKeyboard, RespawnKey);
        IsContinuePressed = IsKeyPressed(keyboard, previousKeyboard, ContinueKey);
        ClassSelectionPressed = ReadClassSelection(keyboard, previousKeyboard);
        IsConfirmPressed = IsKeyPressed(keyboard, previousKeyboard, ContinueKey)
            || IsButtonPressed(gamePad, previousGamePad, InteractButton);
        IsBackPressed = IsKeyPressed(keyboard, previousKeyboard, PauseKey)
            || IsButtonPressed(gamePad, previousGamePad, DodgeButton);
        IsBackspacePressed = IsKeyPressed(keyboard, previousKeyboard, Keys.Back);
        IsScrollUpPressed = IsKeyPressed(keyboard, previousKeyboard, Keys.PageUp);
        IsScrollDownPressed = IsKeyPressed(keyboard, previousKeyboard, Keys.PageDown);
        TypedCharacterCount = ReadTypedCharacters(keyboard, previousKeyboard);
        UpdateActiveDevice(keyboard, gamePad);

        _previousKeyboard = keyboard;
        _previousGamePad = gamePad;
        _hasPreviousSnapshot = true;

        UpdateRumble(dt);
    }

    /// <summary>Stops the active pulse and zeroes both motors (T10.10).</summary>
    public void StopRumble()
    {
        _rumbleTimer = 0f;
        _lowFreq = 0f;
        _highFreq = 0f;

        if (_motorsRunning)
        {
            GamePad.SetVibration(PlayerIndex.One, 0f, 0f);
            _motorsRunning = false;
        }
    }

    /// <summary>Removes every gameplay event subscription held for haptic feedback (T10.10).</summary>
    public void Dispose()
    {
        if (_events is null)
        {
            return;
        }

        _events.Unsubscribe<DamageDealtEvent>(OnDamageDealt);
        _events.Unsubscribe<ParrySuccessEvent>(OnParrySuccess);
        _events.Unsubscribe<PlayerDamagedEvent>(OnPlayerDamaged);
        _events.Unsubscribe<BossPhaseChangedEvent>(OnBossPhaseChanged);
        _events.Unsubscribe<PlayerDiedEvent>(OnPlayerDied);
    }

    private void UpdateRumble(float dt)
    {
        bool enabled = _settings is null || _settings.Settings.VibrationEnabled;

        if (!enabled || ActiveDevice != InputDeviceType.GamePad)
        {
            StopRumble();
            return;
        }

        if (_rumbleTimer <= 0f)
        {
            StopRumble();
            return;
        }

        _rumbleTimer = MathF.Max(_rumbleTimer - MathF.Max(dt, 0f), 0f);

        if (_rumbleTimer <= 0f)
        {
            StopRumble();
            return;
        }

        GamePad.SetVibration(PlayerIndex.One, _lowFreq, _highFreq);
        _motorsRunning = true;
    }

    private void TriggerRumble(float low, float high, float duration)
    {
        // A stronger pulse overrides a weaker active pulse; a weaker one never cuts a stronger pulse short.
        if (_rumbleTimer > 0f && (low + high) <= (_lowFreq + _highFreq))
        {
            return;
        }

        _lowFreq = low;
        _highFreq = high;
        _rumbleTimer = duration;
    }

    private void OnDamageDealt(DamageDealtEvent evt)
    {
        if (PlayerEntityId >= 0 && evt.SourceId != PlayerEntityId)
        {
            return;
        }

        if (evt.IsCrit || evt.Amount >= HeavyHitThreshold)
        {
            TriggerRumble(HeavyHitLowFrequency, HeavyHitHighFrequency, HeavyHitDuration);
        }
        else
        {
            TriggerRumble(LightHitLowFrequency, LightHitHighFrequency, LightHitDuration);
        }
    }

    private void OnParrySuccess(ParrySuccessEvent evt)
    {
        if (PlayerEntityId >= 0 && evt.DefenderId != PlayerEntityId)
        {
            return;
        }

        TriggerRumble(ParryLowFrequency, ParryHighFrequency, ParryDuration);
    }

    private void OnPlayerDamaged(PlayerDamagedEvent evt)
    {
        if (PlayerEntityId >= 0 && evt.PlayerId != PlayerEntityId)
        {
            return;
        }

        TriggerRumble(PlayerDamagedLowFrequency, PlayerDamagedHighFrequency, PlayerDamagedDuration);
    }

    private void OnBossPhaseChanged(BossPhaseChangedEvent evt)
    {
        TriggerRumble(BossPhaseLowFrequency, BossPhaseHighFrequency, BossPhaseDuration);
    }

    private void OnPlayerDied(PlayerDiedEvent evt)
    {
        if (PlayerEntityId >= 0 && evt.PlayerId != PlayerEntityId)
        {
            return;
        }

        TriggerRumble(BossPhaseLowFrequency, BossPhaseHighFrequency, BossPhaseDuration);
    }

    /// <summary>
    /// Switches <see cref="ActiveDevice"/> to the device that is in use and publishes one
    /// <see cref="InputDeviceChangedEvent"/> per real switch. GamePad activity wins over keyboard activity on the
    /// same frame, so an explicit button press or stick push is never lost.
    /// </summary>
    private void UpdateActiveDevice(KeyboardState keyboard, GamePadState gamePad)
    {
        InputDeviceType detected = ActiveDevice;

        if (HasGamePadActivity(gamePad))
        {
            detected = InputDeviceType.GamePad;
        }
        else if (HasKeyboardActivity(keyboard))
        {
            detected = InputDeviceType.Keyboard;
        }

        if (detected == ActiveDevice)
        {
            return;
        }

        ActiveDevice = detected;
        _events?.Publish(new InputDeviceChangedEvent(detected));
    }

    private static bool HasGamePadActivity(GamePadState gamePad)
    {
        Vector2 left = gamePad.ThumbSticks.Left;
        Vector2 right = gamePad.ThumbSticks.Right;
        float deadZoneSquared = StickDeadZone * StickDeadZone;

        if (left.LengthSquared() > deadZoneSquared || right.LengthSquared() > deadZoneSquared)
        {
            return true;
        }

        for (int i = 0; i < _allButtons.Length; i++)
        {
            if (gamePad.IsButtonDown(_allButtons[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasKeyboardActivity(KeyboardState keyboard)
    {
        for (int i = 0; i < _allKeys.Length; i++)
        {
            if (keyboard.IsKeyDown(_allKeys[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static Vector2 ReadMoveDirection(KeyboardState keyboard, GamePadState gamePad)
    {
        Vector2 stick = gamePad.ThumbSticks.Left;
        stick.Y = -stick.Y;

        if (stick.LengthSquared() > StickDeadZone * StickDeadZone)
        {
            return ClampToUnitLength(stick);
        }

        bool left = keyboard.IsKeyDown(Keys.A) || keyboard.IsKeyDown(Keys.Left) || gamePad.DPad.Left == ButtonState.Pressed;
        bool right = keyboard.IsKeyDown(Keys.D) || keyboard.IsKeyDown(Keys.Right) || gamePad.DPad.Right == ButtonState.Pressed;
        bool up = keyboard.IsKeyDown(Keys.W) || keyboard.IsKeyDown(Keys.Up) || gamePad.DPad.Up == ButtonState.Pressed;
        bool down = keyboard.IsKeyDown(Keys.S) || keyboard.IsKeyDown(Keys.Down) || gamePad.DPad.Down == ButtonState.Pressed;

        float x = (right ? 1f : 0f) - (left ? 1f : 0f);
        float y = (down ? 1f : 0f) - (up ? 1f : 0f);

        return ClampToUnitLength(new Vector2(x, y));
    }

    private static readonly (Keys Key, char Lower, char Upper)[] _textKeys =
    {
        (Keys.A, 'a', 'A'), (Keys.B, 'b', 'B'), (Keys.C, 'c', 'C'), (Keys.D, 'd', 'D'),
        (Keys.E, 'e', 'E'), (Keys.F, 'f', 'F'), (Keys.G, 'g', 'G'), (Keys.H, 'h', 'H'),
        (Keys.I, 'i', 'I'), (Keys.J, 'j', 'J'), (Keys.K, 'k', 'K'), (Keys.L, 'l', 'L'),
        (Keys.M, 'm', 'M'), (Keys.N, 'n', 'N'), (Keys.O, 'o', 'O'), (Keys.P, 'p', 'P'),
        (Keys.Q, 'q', 'Q'), (Keys.R, 'r', 'R'), (Keys.S, 's', 'S'), (Keys.T, 't', 'T'),
        (Keys.U, 'u', 'U'), (Keys.V, 'v', 'V'), (Keys.W, 'w', 'W'), (Keys.X, 'x', 'X'),
        (Keys.Y, 'y', 'Y'), (Keys.Z, 'z', 'Z'),
        (Keys.D0, '0', ')'), (Keys.D1, '1', '!'), (Keys.D2, '2', '@'), (Keys.D3, '3', '#'),
        (Keys.D4, '4', '$'), (Keys.D5, '5', '%'), (Keys.D6, '6', '^'), (Keys.D7, '7', '&'),
        (Keys.D8, '8', '*'), (Keys.D9, '9', '('), (Keys.Space, ' ', ' '), (Keys.OemMinus, '-', '_'),
    };

    private int ReadTypedCharacters(KeyboardState keyboard, KeyboardState previous)
    {
        int count = 0;
        bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);

        for (int i = 0; i < _textKeys.Length && count < MaxTypedCharacters; i++)
        {
            (Keys key, char lower, char upper) = _textKeys[i];

            if (!keyboard.IsKeyDown(key) || previous.IsKeyDown(key))
            {
                continue;
            }

            _typedChars[count++] = shift ? upper : lower;
        }

        return count;
    }

    private static int ReadClassSelection(KeyboardState keyboard, KeyboardState previous)
    {
        if (IsKeyPressed(keyboard, previous, ClassSelectKey1))
        {
            return 1;
        }

        if (IsKeyPressed(keyboard, previous, ClassSelectKey2))
        {
            return 2;
        }

        if (IsKeyPressed(keyboard, previous, ClassSelectKey3))
        {
            return 3;
        }

        return 0;
    }

    private static Vector2 ClampToUnitLength(Vector2 value)
    {
        if (value.LengthSquared() > 1f)
        {
            return Vector2.Normalize(value);
        }

        return value;
    }

    private static bool IsKeyPressed(KeyboardState current, KeyboardState previous, Keys key)
    {
        return current.IsKeyDown(key) && !previous.IsKeyDown(key);
    }

    private static bool IsButtonPressed(GamePadState current, GamePadState previous, Buttons button)
    {
        return current.IsButtonDown(button) && !previous.IsButtonDown(button);
    }
}
