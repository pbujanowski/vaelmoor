namespace Vaelmoor.UI;

/// <summary>
/// Zero-allocation, value-type directional navigation for menus and overlays (T10.6). Each axis emits at most
/// one discrete step per press, waits <see cref="InitialRepeatDelay"/> while held and then repeats every
/// <see cref="RepeatInterval"/> seconds. Releasing the axis resets the timer immediately.
/// </summary>
public struct MenuNavigationHelper
{
    /// <summary>Delay before a held direction starts repeating.</summary>
    public const float InitialRepeatDelay = 0.35f;

    /// <summary>Interval between repeat steps while a direction is held.</summary>
    public const float RepeatInterval = 0.12f;

    /// <summary>Axis magnitude below which no navigation happens.</summary>
    public const float DeadZone = 0.5f;

    private const float TimerEpsilon = 0.0001f;

    private float _verticalTimer;
    private float _horizontalTimer;
    private int _verticalDirection;
    private int _horizontalDirection;

    /// <summary>
    /// Reads the vertical axis: returns -1 for Up, 1 for Down or 0 when no step is due this frame.
    /// </summary>
    public int ReadVertical(float axis, float dt)
    {
        return ReadAxis(axis, dt, ref _verticalTimer, ref _verticalDirection);
    }

    /// <summary>
    /// Reads the horizontal axis: returns -1 for Left, 1 for Right or 0 when no step is due this frame.
    /// </summary>
    public int ReadHorizontal(float axis, float dt)
    {
        return ReadAxis(axis, dt, ref _horizontalTimer, ref _horizontalDirection);
    }

    /// <summary>Resets both direction timers immediately.</summary>
    public void Reset()
    {
        ResetVertical();
        ResetHorizontal();
    }

    /// <summary>Resets the vertical direction timer immediately.</summary>
    public void ResetVertical()
    {
        _verticalTimer = 0f;
        _verticalDirection = 0;
    }

    /// <summary>Resets the horizontal direction timer immediately.</summary>
    public void ResetHorizontal()
    {
        _horizontalTimer = 0f;
        _horizontalDirection = 0;
    }

    private static int ReadAxis(float axis, float dt, ref float timer, ref int direction)
    {
        int current = axis > DeadZone ? 1 : axis < -DeadZone ? -1 : 0;

        if (current == 0)
        {
            timer = 0f;
            direction = 0;
            return 0;
        }

        if (direction != current)
        {
            direction = current;
            timer = InitialRepeatDelay;
            return current;
        }

        float step = dt > 0f ? dt : 0f;
        timer -= step;

        if (timer > TimerEpsilon)
        {
            return 0;
        }

        timer = RepeatInterval;
        return current;
    }
}
