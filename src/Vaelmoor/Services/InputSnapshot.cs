using Microsoft.Xna.Framework.Input;

namespace Vaelmoor.Services;

/// <summary>
/// One frame of raw hardware state. Produced by an <see cref="IInputSource"/>.
/// </summary>
public readonly struct InputSnapshot
{
    public KeyboardState Keyboard { get; init; }

    public MouseState Mouse { get; init; }

    public GamePadState GamePad { get; init; }
}

/// <summary>
/// Supplies raw keyboard, mouse and gamepad state once per frame.
/// An interface keeps <see cref="InputService"/> testable without a window.
/// </summary>
public interface IInputSource
{
    InputSnapshot Poll();
}
