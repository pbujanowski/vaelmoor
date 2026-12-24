namespace Vaelmoor;

/// <summary>
/// Lightweight freeze-frame timer used by the gameplay pipeline. While <see cref="RemainingSeconds"/> is positive,
/// physics/movement/AI integration is paused; UI and hit-flash timers keep ticking.
/// </summary>
public sealed class HitstopTimer
{
    /// <summary>Seconds left of the current hitstop; zero when inactive.</summary>
    public float RemainingSeconds;

    /// <summary>Whether a hitstop is currently active.</summary>
    public bool IsActive => RemainingSeconds > 0f;

    /// <summary>Triggers a hitstop of at least the given duration.</summary>
    public void Trigger(float seconds)
    {
        if (seconds > RemainingSeconds)
        {
            RemainingSeconds = seconds;
        }
    }

    /// <summary>Counts the timer down by <paramref name="dt"/> seconds, clamped at zero.</summary>
    public void Update(float dt)
    {
        RemainingSeconds = MathF.Max(RemainingSeconds - MathF.Max(dt, 0f), 0f);
    }

    /// <summary>Clears the timer.</summary>
    public void Reset()
    {
        RemainingSeconds = 0f;
    }
}
