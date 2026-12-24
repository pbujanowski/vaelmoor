using Microsoft.Xna.Framework;

namespace Vaelmoor.Components;

/// <summary>
/// Readable posture of the equipped weapon and shield (T7.1b). The player reads incoming strikes and active guards
/// from this pose alone, so every pose has a distinct silhouette.
/// </summary>
public enum WeaponPose
{
    /// <summary>Weapon held low at the side.</summary>
    Idle,

    /// <summary>Guard raised in front of the body.</summary>
    GuardRaised,

    /// <summary>Heavy telegraph: the weapon is drawn back over the head.</summary>
    WindupOverhead,

    /// <summary>Light telegraph: the weapon is cocked to the side.</summary>
    WindupSide,

    /// <summary>The swing has connected or passed: the weapon follows through in front of the body.</summary>
    StrikeFollowThrough,

    /// <summary>Hit reaction: the weapon drops and the guard is open.</summary>
    Staggered,
}

/// <summary>Four directional sprite facings (T10.5). <see cref="Left"/> mirrors the right-facing profile.</summary>
public enum FacingCardinal
{
    /// <summary>Facing the camera; the <c>_down</c> sprite variant.</summary>
    Down,

    /// <summary>Facing away from the camera; the <c>_up</c> back view.</summary>
    Up,

    /// <summary>Facing right; the <c>_side</c> profile.</summary>
    Right,

    /// <summary>Facing left; the <c>_side</c> profile flipped horizontally.</summary>
    Left,
}

/// <summary>
/// Detached weapon and shield layer plus procedural kinematics of an entity (T7.1b, T7.2).
/// <see cref="Systems.AnimationSystem"/> writes the pose, the hand sockets and the kinematics every frame from the
/// action, guard and movement state; <see cref="Systems.RenderSystem"/> draws the sprite and the <c>wpn_*</c> /
/// <c>shd_*</c> overlays with that visual transform. All values are relative to
/// <see cref="TransformComponent.Position"/>, so the physics position never changes for presentation (T7.2).
/// Pure data: no gameplay rules live here.
/// </summary>
public struct VisualTransformComponent
{
    /// <summary>Cardinal sprite facing resolved with diagonal hysteresis (T10.5).</summary>
    public FacingCardinal FacingCardinal;

    /// <summary>Pose that the animation system resolved for this frame.</summary>
    public WeaponPose CurrentWeaponPose;

    /// <summary>Asset key of the equipped weapon overlay, for example <c>wpn_sword</c>; empty hides the layer.</summary>
    public string WeaponTextureKey;

    /// <summary>Asset key of the equipped shield overlay, for example <c>shd_iron</c>; empty hides the layer.</summary>
    public string ShieldTextureKey;

    /// <summary>Asset key of the equipped armor overlay, for example <c>armor_ragged_cloak</c>; empty hides the layer.</summary>
    public string ArmorTextureKey;

    /// <summary>Rotation of the weapon overlay in radians, written by the animation system.</summary>
    public float WeaponAngle;

    /// <summary>Hand socket of the weapon as an offset from <see cref="TransformComponent.Position"/>, in world units.</summary>
    public Vector2 WeaponSocket;

    /// <summary>Rotation of the shield overlay in radians, written by the animation system.</summary>
    public float ShieldAngle;

    /// <summary>Shoulder socket of the shield as an offset from <see cref="TransformComponent.Position"/>, in world units.</summary>
    public Vector2 ShieldSocket;

    /// <summary>Visual scale of the sprite (squash in windup, stretch in the active lunge); <c>(1,1)</c> at rest.</summary>
    public Vector2 Scale;

    /// <summary>Visual displacement of the sprite relative to <see cref="TransformComponent.Position"/>; zero at rest.</summary>
    public Vector2 VisualOffset;

    /// <summary>Visual tilt of the sprite in radians; zero at rest.</summary>
    public float RotationRadians;

    /// <summary>Tint of the one-frame telegraph glint; white when no glint is active.</summary>
    public Color FlashTint;

    /// <summary>Strength of the telegraph glint or hit flash in the <c>0..1</c> range; zero at rest.</summary>
    public float FlashAlpha;

    /// <summary>Seconds left of the hit flash started by <see cref="DamageDealtEvent"/>; zero at rest (T11.2).</summary>
    public float HitFlashRemaining;

    /// <summary>Seconds left of the critical hit flash (<c>#F2ECE1</c>); zero at rest (T16.1).</summary>
    public float HitFlashTimer;

    /// <summary>Seconds until the next surface-aware footstep cue; zero while standing still.</summary>
    public float FootstepTimer;

    /// <summary>Seconds of accumulated walk cycle time; rotation stays zero during movement (T15.2).</summary>
    public float WalkCycleTime;

    /// <summary>Creates the layer of an entity with the given gear; the pose starts at <see cref="WeaponPose.Idle"/>.</summary>
    public VisualTransformComponent(string? weaponTextureKey, string? shieldTextureKey = null)
    {
        this = default;
        FacingCardinal = FacingCardinal.Down;
        WeaponTextureKey = weaponTextureKey ?? string.Empty;
        ShieldTextureKey = shieldTextureKey ?? string.Empty;
        ArmorTextureKey = string.Empty;
        CurrentWeaponPose = WeaponPose.Idle;
        Scale = Vector2.One;
        VisualOffset = Vector2.Zero;
        RotationRadians = 0f;
        FlashTint = Color.White;
        FlashAlpha = 0f;
        HitFlashRemaining = 0f;
        HitFlashTimer = 0f;
        FootstepTimer = 0f;
        WalkCycleTime = 0f;
    }
}
