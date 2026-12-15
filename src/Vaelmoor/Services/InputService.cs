using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Vaelmoor.Services;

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
    public const Keys CrouchKey = Keys.C;
    public const Keys LanternKey = Keys.F;
    public const Keys DebugToggleKey = Keys.F1;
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
    public const Buttons DebugToggleButton = Buttons.Back;
    public const Buttons PauseButton = Buttons.Start;

    private readonly IInputSource _source;

    private KeyboardState _previousKeyboard;
    private MouseState _previousMouse;
    private GamePadState _previousGamePad;
    private bool _hasPreviousSnapshot;

    public InputService()
        : this(new MonoGameInputSource())
    {
    }

    public InputService(IInputSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
    }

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

    public bool IsCrouchPressed { get; private set; }

    public bool IsLanternPressed { get; private set; }

    public bool IsDebugTogglePressed { get; private set; }

    public bool IsPausePressed { get; private set; }

    /// <summary>Respawn request on the death overlay (T5.2). Keyboard only: the gamepad has no free face button.</summary>
    public bool IsRespawnPressed { get; private set; }

    /// <summary>Main menu request to continue the saved run (T5.3). Keyboard only: Enter.</summary>
    public bool IsContinuePressed { get; private set; }

    /// <summary>Class picked this frame: 1, 2 or 3; 0 when no class key was pressed.</summary>
    public int ClassSelectionPressed { get; private set; }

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
        IsCrouchPressed = IsKeyPressed(keyboard, previousKeyboard, CrouchKey)
            || IsButtonPressed(gamePad, previousGamePad, CrouchButton);
        IsLanternPressed = IsKeyPressed(keyboard, previousKeyboard, LanternKey)
            || IsButtonPressed(gamePad, previousGamePad, LanternButton);
        IsDebugTogglePressed = IsKeyPressed(keyboard, previousKeyboard, DebugToggleKey)
            || IsButtonPressed(gamePad, previousGamePad, DebugToggleButton);
        IsPausePressed = IsKeyPressed(keyboard, previousKeyboard, PauseKey)
            || IsButtonPressed(gamePad, previousGamePad, PauseButton);
        IsRespawnPressed = IsKeyPressed(keyboard, previousKeyboard, RespawnKey);
        IsContinuePressed = IsKeyPressed(keyboard, previousKeyboard, ContinueKey);
        ClassSelectionPressed = ReadClassSelection(keyboard, previousKeyboard);

        _previousKeyboard = keyboard;
        _previousMouse = mouse;
        _previousGamePad = gamePad;
        _hasPreviousSnapshot = true;
    }

    private static Vector2 ReadMoveDirection(KeyboardState keyboard, GamePadState gamePad)
    {
        Vector2 stick = gamePad.ThumbSticks.Left;
        stick.Y = -stick.Y;

        if (stick.LengthSquared() > StickDeadZone * StickDeadZone)
        {
            return ClampToUnitLength(stick);
        }

        bool left = keyboard.IsKeyDown(Keys.A) || keyboard.IsKeyDown(Keys.Left);
        bool right = keyboard.IsKeyDown(Keys.D) || keyboard.IsKeyDown(Keys.Right);
        bool up = keyboard.IsKeyDown(Keys.W) || keyboard.IsKeyDown(Keys.Up);
        bool down = keyboard.IsKeyDown(Keys.S) || keyboard.IsKeyDown(Keys.Down);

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
