using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// Light daily routine of a camp NPC (T15.4). Pure data: <see cref="Systems.NpcRoutineSystem"/> cycles the NPC
/// between working at its station and walking to a secondary waypoint and back, and pauses it while the player
/// is close. Center-origin rule: every position is a world-space center.
/// </summary>
public struct NpcRoutineComponent
{
    /// <summary>World center of the workstation the NPC returns to and works at.</summary>
    public Vector2 HomePosition;

    /// <summary>World center of the waypoint the NPC walks to during its routine.</summary>
    public Vector2 SecondaryPosition;

    /// <summary>Direction the NPC faces while working at its station.</summary>
    public Vector2 DefaultWorkFacing;

    /// <summary>Seconds spent in the current work or walk state.</summary>
    public float StateTimer;

    /// <summary>Seconds the NPC works at its station before walking to the secondary waypoint.</summary>
    public float PauseDuration;

    /// <summary>Walk speed in pixels per second while pacing the routine.</summary>
    public float WalkSpeed;

    /// <summary>True while walking from home to the secondary waypoint.</summary>
    public bool IsWalkingToSecondary;

    /// <summary>True while working at the home station.</summary>
    public bool IsWorking;

    public NpcRoutineComponent(
        Vector2 homePosition,
        Vector2 secondaryPosition,
        Vector2 defaultWorkFacing,
        float pauseDuration,
        float walkSpeed)
        : this()
    {
        HomePosition = homePosition;
        SecondaryPosition = secondaryPosition;
        DefaultWorkFacing = defaultWorkFacing.LengthSquared() > 0f ? Vector2.Normalize(defaultWorkFacing) : Vector2.UnitY;
        StateTimer = 0f;
        PauseDuration = MathF.Max(pauseDuration, 0f);
        WalkSpeed = MathF.Max(walkSpeed, 0f);
        IsWalkingToSecondary = false;
        IsWorking = true;
    }
}
