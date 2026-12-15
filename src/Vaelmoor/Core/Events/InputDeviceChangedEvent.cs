using Vaelmoor.Services;

namespace Vaelmoor;

/// <summary>
/// Published once per device switch by <see cref="InputService"/> (T7.3). The HUD control legend listens to it, so
/// no system has to poll the input service to know which device the player used last (AGENTS.md event-driven rule).
/// </summary>
public readonly struct InputDeviceChangedEvent
{
    public InputDeviceChangedEvent(InputDeviceType newDevice)
    {
        NewDevice = newDevice;
    }

    /// <summary>Device the player just used, for example <see cref="InputDeviceType.GamePad"/>.</summary>
    public InputDeviceType NewDevice { get; }
}
