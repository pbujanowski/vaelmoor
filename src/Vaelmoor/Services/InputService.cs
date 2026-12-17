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
/// Polls keyboard, mouse and gamepad once per frame and exposes game intents.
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

    /// <summary>GamePad button that shows or hides the HUD control legend; never <see cref="DebugToggleButton"/> (T7.3).</summary>
    public const Buttons LegendToggleButton = Buttons.DPadDown;
    public const Buttons PauseButton = Buttons.Start;

    // Every enum value is copied once at static init, so the device scan never allocates inside Update().
    private static readonly Keys[] _allKeys = Enum.GetValues<Keys>();
    private static readonly Buttons[] _allButtons = Enum.GetValues<Buttons>();

    private readonly IInputSource _source;
    private readonly EventBus? _events;

    private KeyboardState _previousKeyboard;
    private MouseState _previousMouse;
    private GamePadState _previousGamePad;
    private bool _hasPreviousSnapshot;

    public InputService(EventBus? events = null)
        : this(new MonoGameInputSource(), events)
    {
    }

    public InputService(IInputSource source, EventBus? events = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _events = events;
    }

    /// <summary>Device the player used last; starts on <see cref="InputDeviceType.Keyboard"/> (T7.3).</summary>
    public InputDeviceType ActiveDevice { get; private set; } = InputDeviceType.Keyboard;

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

    /// <summary>Raw mouse position in window pixels; convert with <see cref="ViewportManager.ScreenToVirtual(Vector2)"/> for UI hit tests.</summary>
    public Point MousePosition { get; private set; }

    /// <summary>True for one frame when the left mouse button was pressed.</summary>
    public bool IsLeftMousePressed { get; private set; }

    /// <summary>True for one frame when the mouse cursor moved to a new window pixel position.</summary>
    public bool IsMouseMoved { get; private set; }

    /// <summary>Menu confirm press: Enter or GamePad A.</summary>
    public bool IsConfirmPressed { get; private set; }

    /// <summary>Menu back press: Escape or GamePad B.</summary>
    public bool IsBackPressed { get; private set; }

    /// <summary>Reads the devices and updates every intent. Call once per frame.</summary>
    public void Update()
    {
        InputSnapshot snapshot = _source.Poll();

        KeyboardState keyboard = snapshot.Keyboard;
        MouseState mouse = snapshot.Mouse;
        GamePadState gamePad = snapshot.GamePad;

        KeyboardState previousKeyboard = _hasPreviousSnapshot ? _previousKeyboard : default;
        MouseState previousMouse = _hasPreviousSnapshot ? _previousMouse : default;
        GamePadState previousGamePad = _hasPreviousSnapshot ? _previousGamePad : default;

        MoveDirection = ReadMoveDirection(keyboard, gamePad);

        IsAttackPressed = IsKeyPressed(keyboard, previousKeyboard, AttackKey)
            || IsMouseButtonPressed(mouse, previousMouse, ButtonState.Pressed, mouseButton: MouseButton.Left)
            || IsButtonPressed(gamePad, previousGamePad, AttackButton);
        IsDodgePressed = IsKeyPressed(keyboard, previousKeyboard, DodgeKey)
            || IsButtonPressed(gamePad, previousGamePad, DodgeButton);
        IsBackstepPressed = IsKeyPressed(keyboard, previousKeyboard, DodgeKey)
            || IsButtonPressed(gamePad, previousGamePad, BackstepButton);
        IsBlockHeld = keyboard.IsKeyDown(BlockKey)
            || mouse.RightButton == ButtonState.Pressed
            || gamePad.IsButtonDown(BlockButton);
        IsInteractPressed = IsKeyPressed(keyboard, previousKeyboard, InteractKey)
            || IsButtonPressed(gamePad, previousGamePad, InteractButton);
        IsInventoryPressed = IsKeyPressed(keyboard, previousKeyboard, InventoryKey)
            || IsKeyPressed(keyboard, previousKeyboard, InventoryAltKey)
            || IsButtonPressed(gamePad, previousGamePad, InventoryButton);
        IsBestiaryPressed = IsKeyPressed(keyboard, previousKeyboard, BestiaryKey);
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
        IsLeftMousePressed = IsMouseButtonPressed(mouse, previousMouse, ButtonState.Pressed, MouseButton.Left);
        MousePosition = new Point(mouse.X, mouse.Y);
        IsMouseMoved = _hasPreviousSnapshot && (mouse.X != previousMouse.X || mouse.Y != previousMouse.Y);
        IsConfirmPressed = IsKeyPressed(keyboard, previousKeyboard, ContinueKey)
            || IsButtonPressed(gamePad, previousGamePad, InteractButton);
        IsBackPressed = IsKeyPressed(keyboard, previousKeyboard, PauseKey)
            || IsButtonPressed(gamePad, previousGamePad, DodgeButton);
        UpdateActiveDevice(keyboard, mouse, gamePad);

        _previousKeyboard = keyboard;
        _previousMouse = mouse;
        _previousGamePad = gamePad;
        _hasPreviousSnapshot = true;
    }

    /// <summary>
    /// Switches <see cref="ActiveDevice"/> to the device that is in use and publishes one
    /// <see cref="InputDeviceChangedEvent"/> per real switch. GamePad activity wins over keyboard activity on the
    /// same frame, so an explicit button press or stick push is never lost.
    /// </summary>
    private void UpdateActiveDevice(KeyboardState keyboard, MouseState mouse, GamePadState gamePad)
    {
        InputDeviceType detected = ActiveDevice;

        if (HasGamePadActivity(gamePad))
        {
            detected = InputDeviceType.GamePad;
        }
        else if (HasKeyboardActivity(keyboard, mouse))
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

    private static bool HasKeyboardActivity(KeyboardState keyboard, MouseState mouse)
    {
        if (mouse.LeftButton == ButtonState.Pressed || mouse.RightButton == ButtonState.Pressed)
        {
            return true;
        }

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

    private enum MouseButton
    {
        Left,
        Right,
    }

    private static bool IsKeyPressed(KeyboardState current, KeyboardState previous, Keys key)
    {
        return current.IsKeyDown(key) && !previous.IsKeyDown(key);
    }

    private static bool IsButtonPressed(GamePadState current, GamePadState previous, Buttons button)
    {
        return current.IsButtonDown(button) && !previous.IsButtonDown(button);
    }

    private static bool IsMouseButtonPressed(MouseState current, MouseState previous, ButtonState pressed, MouseButton mouseButton)
    {
        ButtonState currentState = mouseButton == MouseButton.Left ? current.LeftButton : current.RightButton;
        ButtonState previousState = mouseButton == MouseButton.Left ? previous.LeftButton : previous.RightButton;
        return currentState == pressed && previousState != pressed;
    }
}
