using Vaelmoor.Services;

namespace Vaelmoor;

/// <summary>Top-level game states. Gameplay only runs in <see cref="Playing"/>.</summary>
public enum GameState
{
    /// <summary>Dark-fantasy main menu over the live VaelmoorCamp diorama (T8.6).</summary>
    MainMenu,

    /// <summary>Class-selection cards reached from New Pilgrimage before the run starts.</summary>
    ClassSelect,

    /// <summary>Normal gameplay; systems update in their deterministic order.</summary>
    Playing,

    /// <summary>Gameplay is frozen. Toggle back to <see cref="Playing"/> to continue.</summary>
    Paused,

    /// <summary>Campaign completed (T8.5): gameplay is frozen behind the victory summary screen.</summary>
    Victory,
}

/// <summary>The three rigid starting classes. The numbers match the 1-2-3 picker keys.</summary>
public enum PlayerClass
{
    Vanguard = 1,
    Stalker = 2,
    WitchHunter = 3,
}

/// <summary>
/// Receives the routed update and draw calls of the active state.
/// <see cref="GameStateManager"/> owns the transitions; the router owns the per-state behavior.
/// </summary>
public interface IGameStateRouter
{
    void OnStateUpdate(GameState state, float dt);

    void OnStateDraw(GameState state);
}

/// <summary>
/// Holds the active <see cref="GameState"/>, handles the class pick and the pause toggle, and routes
/// <see cref="Update"/> and <see cref="Draw"/> to the injected <see cref="IGameStateRouter"/>.
/// It touches no graphics resources, so the transitions are unit-testable without a window.
/// </summary>
public sealed class GameStateManager
{
    /// <summary>Number of pickable classes: Vanguard, Stalker and WitchHunter.</summary>
    public const int ClassCount = 3;

    private readonly IGameStateRouter _router;
    private readonly InputService _input;

    public GameStateManager(IGameStateRouter router, InputService input)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(input);

        _router = router;
        _input = input;
    }

    /// <summary>Active state. A new game starts at the main menu (T8.6).</summary>
    public GameState State { get; private set; } = GameState.MainMenu;

    /// <summary>Class chosen in the picker. Defaults to <see cref="PlayerClass.Vanguard"/>.</summary>
    public PlayerClass SelectedClass { get; private set; } = PlayerClass.Vanguard;

    public bool IsPlaying => State == GameState.Playing;

    /// <summary>
    /// Optional guard that can veto the pause toggle while a pause sub-panel (controls or settings) owns Escape/Start
    /// (T8.6). Defaults to allowing every toggle.
    /// </summary>
    public Func<bool>? PauseToggleGuard { get; set; }

    /// <summary>True when a save slot exists, so the picker offers <c>Continue</c> (T5.3).</summary>
    public bool CanContinue { get; private set; }

    /// <summary>Enables or disables the <c>Continue</c> option, normally from <c>SaveService.HasSave</c>.</summary>
    public void SetCanContinue(bool value)
    {
        CanContinue = value;
    }

    public static bool IsValidState(GameState state)
    {
        return state is GameState.MainMenu or GameState.ClassSelect or GameState.Playing or GameState.Paused or GameState.Victory;
    }

    /// <summary>A class number is valid when it is in <c>1..ClassCount</c>, matching the picker keys 1-2-3.</summary>
    public static bool IsValidClass(int classNumber)
    {
        return classNumber >= 1 && classNumber <= ClassCount;
    }

    /// <summary>Handles input, then routes the frame to the active state.</summary>
    public void Update(float dt)
    {
        HandleInput();
        _router.OnStateUpdate(State, dt);
    }

    /// <summary>Routes the draw call to the active state.</summary>
    public void Draw()
    {
        _router.OnStateDraw(State);
    }

    /// <summary>
    /// Picks a class by its number. The pick starts the run when the picker is open.
    /// Returns <see langword="false"/> for a number outside <c>1..ClassCount</c>.
    /// </summary>
    public bool TrySelectClass(int classNumber)
    {
        if (!IsValidClass(classNumber))
        {
            return false;
        }

        SelectedClass = (PlayerClass)classNumber;

        if (State is GameState.MainMenu or GameState.ClassSelect)
        {
            SetState(GameState.Playing);
        }

        return true;
    }

    /// <summary>Changes the state directly. Throws for a value outside the enum.</summary>
    public void SetState(GameState state)
    {
        if (!IsValidState(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown game state.");
        }

        State = state;
    }

    /// <summary>Flips <see cref="GameState.Playing"/> and <see cref="GameState.Paused"/>; other states stay unchanged.</summary>
    public void TogglePause()
    {
        State = State switch
        {
            GameState.Playing => GameState.Paused,
            GameState.Paused => GameState.Playing,
            _ => State,
        };
    }

    private void HandleInput()
    {
        if (State == GameState.MainMenu)
        {
            // The main menu overlay owns its navigation and class cards; the manager only routes frames.
            return;
        }

        if (State == GameState.ClassSelect)
        {
            int pick = _input.ClassSelectionPressed;

            if (pick != 0)
            {
                TrySelectClass(pick);
            }

            return;
        }

        if (_input.IsPausePressed && (PauseToggleGuard?.Invoke() ?? true))
        {
            TogglePause();
        }
    }
}
