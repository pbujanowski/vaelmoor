using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class InputServiceTests
{
    private readonly FakeInputSource _source = new();
    private readonly InputService _service;

    public InputServiceTests()
    {
        _service = new InputService(_source);
    }

    [Fact]
    public void MoveDirectionIsZeroWithNoInput()
    {
        _service.Update();

        Assert.Equal(Vector2.Zero, _service.MoveDirection);
    }

    [Fact]
    public void MoveDirectionReadsWasdAndArrows()
    {
        _source.Keyboard = new KeyboardState(Keys.D);
        _service.Update();
        Assert.Equal(Vector2.UnitX, _service.MoveDirection);

        _source.Keyboard = new KeyboardState(Keys.Left);
        _service.Update();
        Assert.Equal(-Vector2.UnitX, _service.MoveDirection);

        _source.Keyboard = new KeyboardState(Keys.Up);
        _service.Update();
        Assert.Equal(-Vector2.UnitY, _service.MoveDirection);

        _source.Keyboard = new KeyboardState(Keys.S);
        _service.Update();
        Assert.Equal(Vector2.UnitY, _service.MoveDirection);
    }

    [Fact]
    public void MoveDirectionDiagonalIsNormalized()
    {
        _source.Keyboard = new KeyboardState(Keys.W, Keys.D);

        _service.Update();

        Assert.Equal(1f, _service.MoveDirection.Length(), 3);
        Assert.True(_service.MoveDirection.X > 0f);
        Assert.True(_service.MoveDirection.Y < 0f);
    }

    [Fact]
    public void MoveDirectionOppositeKeysCancel()
    {
        _source.Keyboard = new KeyboardState(Keys.A, Keys.D);

        _service.Update();

        Assert.Equal(Vector2.Zero, _service.MoveDirection);
    }

    [Fact]
    public void MoveDirectionUsesLeftStickOutsideDeadZone()
    {
        _source.GamePad = GamePad(thumbStick: new Vector2(0f, 1f));

        _service.Update();

        Assert.Equal(-1f, _service.MoveDirection.Y, 3);
    }

    [Fact]
    public void MoveDirectionIgnoresStickInsideDeadZone()
    {
        _source.Keyboard = new KeyboardState(Keys.D);
        _source.GamePad = GamePad(thumbStick: new Vector2(InputService.StickDeadZone * 0.5f, 0f));

        _service.Update();

        Assert.Equal(Vector2.UnitX, _service.MoveDirection);
    }

    [Fact]
    public void MoveDirectionClampsOverlongStickToUnitLength()
    {
        _source.GamePad = GamePad(thumbStick: new Vector2(1f, 1f));

        _service.Update();

        Assert.Equal(1f, _service.MoveDirection.Length(), 3);
        Assert.True(_service.MoveDirection.X > 0f);
        Assert.True(_service.MoveDirection.Y < 0f);
    }

    [Fact]
    public void RightMouseButtonDoesNotPressAttack()
    {
        _source.Mouse = new MouseState(0, 0, 0, ButtonState.Released, ButtonState.Released, ButtonState.Pressed, ButtonState.Released, ButtonState.Released);

        _service.Update();

        Assert.False(_service.IsAttackPressed);
        Assert.True(_service.IsBlockHeld);
    }

    [Theory]
    [InlineData(Keys.J)]
    public void IsAttackPressedIsTrueOnlyOnFirstHeldFrame(Keys key)
    {
        _source.Keyboard = new KeyboardState(key);
        _service.Update();
        Assert.True(_service.IsAttackPressed);

        _service.Update();
        Assert.False(_service.IsAttackPressed);

        _source.Keyboard = new KeyboardState();
        _service.Update();
        Assert.False(_service.IsAttackPressed);
    }

    [Fact]
    public void IsAttackPressedReadsLeftMouseButton()
    {
        _source.Mouse = Mouse(ButtonState.Pressed);

        _service.Update();

        Assert.True(_service.IsAttackPressed);
    }

    [Fact]
    public void IsAttackPressedReadsGamePadX()
    {
        _source.GamePad = GamePad(buttons: Buttons.X);

        _service.Update();

        Assert.True(_service.IsAttackPressed);
    }

    [Theory]
    [InlineData(Keys.Space, Buttons.B, ActionKind.Dodge)]
    [InlineData(Keys.E, Buttons.A, ActionKind.Interact)]
    [InlineData(Keys.Tab, Buttons.Y, ActionKind.Inventory)]
    [InlineData(Keys.C, Buttons.RightStick, ActionKind.Crouch)]
    [InlineData(Keys.F, Buttons.RightShoulder, ActionKind.Lantern)]
    [InlineData(Keys.F1, Buttons.Back, ActionKind.Debug)]
    public void PressedActionsReadKeyboardAndGamePad(Keys key, Buttons button, ActionKind action)
    {
        Press(key, button);

        Assert.True(IsPressed(action));

        _service.Update();
        Assert.False(IsPressed(action));
    }

    [Fact]
    public void IKeyAlsoTogglesTheInventory()
    {
        _source.Keyboard = new KeyboardState(Keys.I);
        _service.Update();
        Assert.True(_service.IsInventoryPressed);

        _service.Update();
        Assert.False(_service.IsInventoryPressed);
    }

    [Fact]
    public void IsBlockHeldStaysTrueWhileHeld()
    {
        _source.Keyboard = new KeyboardState(Keys.K);

        _service.Update();
        Assert.True(_service.IsBlockHeld);

        _service.Update();
        Assert.True(_service.IsBlockHeld);

        _source.Keyboard = new KeyboardState();
        _service.Update();
        Assert.False(_service.IsBlockHeld);
    }

    [Fact]
    public void IsBlockHeldReadsRightMouseAndLeftShoulder()
    {
        _source.Mouse = new MouseState(0, 0, 0, ButtonState.Released, ButtonState.Released, ButtonState.Pressed, ButtonState.Released, ButtonState.Released);
        _service.Update();
        Assert.True(_service.IsBlockHeld);

        _source.Mouse = default;
        _source.GamePad = GamePad(buttons: Buttons.LeftShoulder);
        _service.Update();
        Assert.True(_service.IsBlockHeld);
    }

    private void Press(Keys key, Buttons button)
    {
        _source.Keyboard = new KeyboardState(key);
        _service.Update();
        _source.Keyboard = new KeyboardState();
        _service.Update();

        _source.GamePad = GamePad(buttons: button);
        _service.Update();
    }

    private bool IsPressed(ActionKind action)
    {
        return action switch
        {
            ActionKind.Dodge => _service.IsDodgePressed,
            ActionKind.Interact => _service.IsInteractPressed,
            ActionKind.Inventory => _service.IsInventoryPressed,
            ActionKind.Crouch => _service.IsCrouchPressed,
            ActionKind.Lantern => _service.IsLanternPressed,
            ActionKind.Debug => _service.IsDebugTogglePressed,
            _ => false,
        };
    }

    private static MouseState Mouse(ButtonState leftButton)
    {
        return new MouseState(0, 0, 0, leftButton, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
    }

    private static GamePadState GamePad(Vector2 thumbStick = default, Buttons buttons = Buttons.None)
    {
        return new GamePadState(
            new GamePadThumbSticks(thumbStick, Vector2.Zero),
            new GamePadTriggers(),
            new GamePadButtons(buttons),
            new GamePadDPad());
    }

    public enum ActionKind
    {
        Dodge,
        Interact,
        Inventory,
        Crouch,
        Lantern,
        Debug,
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
