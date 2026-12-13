using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Vaelmoor.Services;

/// <summary>
/// Reads the real hardware devices. A disconnected gamepad reads as an empty state.
/// </summary>
public sealed class MonoGameInputSource : IInputSource
{
    private readonly PlayerIndex _playerIndex;

    public MonoGameInputSource(PlayerIndex playerIndex = PlayerIndex.One)
    {
        _playerIndex = playerIndex;
    }

    public InputSnapshot Poll()
    {
        return new InputSnapshot
        {
            Keyboard = Keyboard.GetState(),
            Mouse = Mouse.GetState(),
            GamePad = GamePad.GetState(_playerIndex),
        };
    }
}
