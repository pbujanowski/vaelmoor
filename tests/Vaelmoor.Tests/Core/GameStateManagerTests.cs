using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Core;

public sealed class GameStateManagerTests
{
    private static readonly GameState[] _paused = new[] { GameState.Paused };
    private static readonly GameState[] _pausedThenPlaying = new[] { GameState.Paused, GameState.Playing };

    private readonly FakeInputSource _source = new();
    private readonly InputService _input;
    private readonly RecordingRouter _router = new();
    private readonly GameStateManager _manager;

    public GameStateManagerTests()
    {
        _input = new InputService(_source);
        _manager = new GameStateManager(_router, _input);
    }

    [Fact]
    public void StartsInMainMenu()
    {
        Assert.Equal(GameState.MainMenu, _manager.State);
        Assert.Equal(PlayerClass.Vanguard, _manager.SelectedClass);
        Assert.False(_manager.IsPlaying);
    }

    [Theory]
    [InlineData(Keys.D1, PlayerClass.Vanguard)]
    [InlineData(Keys.D2, PlayerClass.Stalker)]
    [InlineData(Keys.D3, PlayerClass.WitchHunter)]
    public void ClassKeyPicksTheClassAndStartsPlaying(Keys key, PlayerClass expected)
    {
        _manager.SetState(GameState.ClassSelect);
        Press(key);

        Assert.Equal(GameState.Playing, _manager.State);
        Assert.Equal(expected, _manager.SelectedClass);
    }

    [Fact]
    public void NoClassKeyKeepsThePickerOpen()
    {
        _manager.SetState(GameState.ClassSelect);
        _manager.Update(0.016f);

        Assert.Equal(GameState.ClassSelect, _manager.State);
    }

    [Fact]
    public void ClassKeyIsIgnoredOutsideThePicker()
    {
        _manager.TrySelectClass(1);
        Press(Keys.D3);

        Assert.Equal(GameState.Playing, _manager.State);
        Assert.Equal(PlayerClass.Vanguard, _manager.SelectedClass);
    }

    [Fact]
    public void EscapePausesAndResumesPlaying()
    {
        _manager.TrySelectClass(1);

        Press(Keys.Escape);
        Assert.Equal(GameState.Paused, _manager.State);

        Press(Keys.Escape);
        Assert.Equal(GameState.Playing, _manager.State);
    }

    [Fact]
    public void PauseIsIgnoredInClassSelect()
    {
        _manager.SetState(GameState.ClassSelect);
        Press(Keys.Escape);

        Assert.Equal(GameState.ClassSelect, _manager.State);
    }

    [Fact]
    public void PauseIsIgnoredInMainMenu()
    {
        Press(Keys.Escape);

        Assert.Equal(GameState.MainMenu, _manager.State);
    }

    [Fact]
    public void PauseToggleGuardCanVetoTheToggle()
    {
        _manager.TrySelectClass(1);
        _manager.PauseToggleGuard = () => false;

        Press(Keys.Escape);

        Assert.Equal(GameState.Playing, _manager.State);
    }

    [Fact]
    public void GamePadStartTogglesPause()
    {
        _manager.TrySelectClass(1);

        Press(Buttons.Start);

        Assert.Equal(GameState.Paused, _manager.State);
    }

    [Fact]
    public void TrySelectClassRejectsInvalidNumbers()
    {
        Assert.False(_manager.TrySelectClass(0));
        Assert.False(_manager.TrySelectClass(4));
        Assert.False(_manager.TrySelectClass(-1));
        Assert.Equal(GameState.MainMenu, _manager.State);
        Assert.Equal(PlayerClass.Vanguard, _manager.SelectedClass);
    }

    [Fact]
    public void TrySelectClassChangesTheClassWithoutStartingFromPause()
    {
        _manager.SetState(GameState.Paused);

        Assert.True(_manager.TrySelectClass(2));

        Assert.Equal(PlayerClass.Stalker, _manager.SelectedClass);
        Assert.Equal(GameState.Paused, _manager.State);
    }

    [Fact]
    public void TogglePauseLeavesClassSelectUnchanged()
    {
        _manager.SetState(GameState.ClassSelect);
        _manager.TogglePause();

        Assert.Equal(GameState.ClassSelect, _manager.State);
    }

    [Fact]
    public void SetStateRejectsValuesOutsideTheEnum()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _manager.SetState((GameState)99));
        Assert.Equal(GameState.MainMenu, _manager.State);
    }

    [Fact]
    public void UpdateRoutesToTheActiveState()
    {
        _manager.Update(0.5f);
        _manager.TrySelectClass(1);
        _manager.Update(0.25f);

        Assert.Equal(new[] { GameState.MainMenu, GameState.Playing }, _router.UpdateStates);
        Assert.Equal(0.5f, _router.FirstDt);
        Assert.Equal(0.25f, _router.LastDt);
    }

    [Fact]
    public void PausedStateIsRoutedWithoutSkippingTheFrame()
    {
        _manager.TrySelectClass(1);
        _manager.TogglePause();

        _manager.Update(0.016f);

        Assert.Equal(_paused, _router.UpdateStates);
    }

    [Fact]
    public void DrawRoutesToTheActiveState()
    {
        _manager.Draw();
        _manager.TrySelectClass(1);
        _manager.Draw();
        _manager.TogglePause();
        _manager.Draw();

        Assert.Equal(new[] { GameState.MainMenu, GameState.Playing, GameState.Paused }, _router.DrawStates);
    }

    [Fact]
    public void StateChangesKeepTheRouteOrder()
    {
        _manager.TrySelectClass(1);
        _manager.TogglePause();
        _manager.Update(0.016f);
        _manager.TogglePause();
        _manager.Update(0.016f);

        Assert.Equal(_pausedThenPlaying, _router.UpdateStates);
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new GameStateManager(null!, _input));
        Assert.Throws<ArgumentNullException>(() => new GameStateManager(_router, null!));
    }

    [Fact]
    public void ClassCountMatchesThePickerKeys()
    {
        Assert.Equal(3, GameStateManager.ClassCount);
        Assert.True(GameStateManager.IsValidClass(1));
        Assert.True(GameStateManager.IsValidClass(GameStateManager.ClassCount));
        Assert.False(GameStateManager.IsValidClass(GameStateManager.ClassCount + 1));
    }

    [Fact]
    public void IsValidStateRecognisesEveryStateAndRejectsOthers()
    {
        Assert.True(GameStateManager.IsValidState(GameState.MainMenu));
        Assert.True(GameStateManager.IsValidState(GameState.ClassSelect));
        Assert.True(GameStateManager.IsValidState(GameState.Playing));
        Assert.True(GameStateManager.IsValidState(GameState.Paused));
        Assert.True(GameStateManager.IsValidState(GameState.Victory));
        Assert.False(GameStateManager.IsValidState((GameState)(-1)));
    }

    [Fact]
    public void VictoryFreezesTheWorldAndRoutesLikeTheOtherStates()
    {
        _manager.TrySelectClass(1);
        _manager.SetState(GameState.Victory);

        Assert.Equal(GameState.Victory, _manager.State);
        Assert.False(_manager.IsPlaying);

        _manager.Update(0.016f);
        _manager.Draw();

        Assert.Equal(new[] { GameState.Victory }, _router.UpdateStates);
        Assert.Equal(new[] { GameState.Victory }, _router.DrawStates);

        // Pausing does not steal focus from the victory screen.
        Press(Keys.Escape);
        Assert.Equal(GameState.Victory, _manager.State);
    }

    private void Press(Keys key)
    {
        _source.Keyboard = new KeyboardState(key);
        _input.Update();
        _manager.Update(0.016f);

        // Release the key and poll once, so the next press is a new edge.
        _source.Keyboard = new KeyboardState();
        _input.Update();
    }

    private void Press(Buttons button)
    {
        _source.GamePad = GamePad(button);
        _input.Update();
        _manager.Update(0.016f);

        _source.GamePad = default;
        _input.Update();
    }

    private static GamePadState GamePad(Buttons buttons)
    {
        return new GamePadState(
            new GamePadThumbSticks(Vector2.Zero, Vector2.Zero),
            new GamePadTriggers(),
            new GamePadButtons(buttons),
            new GamePadDPad());
    }

    private sealed class RecordingRouter : IGameStateRouter
    {
        public List<GameState> UpdateStates { get; } = new();

        public List<GameState> DrawStates { get; } = new();

        public float FirstDt { get; private set; }

        public float LastDt { get; private set; }

        public void OnStateUpdate(GameState state, float dt)
        {
            if (UpdateStates.Count == 0)
            {
                FirstDt = dt;
            }

            LastDt = dt;
            UpdateStates.Add(state);
        }

        public void OnStateDraw(GameState state)
        {
            DrawStates.Add(state);
        }
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }
}
