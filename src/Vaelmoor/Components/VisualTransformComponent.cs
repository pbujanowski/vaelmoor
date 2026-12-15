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

/// <summary>
/// Detached weapon and shield layer of an entity (T7.1b). <see cref="Systems.AnimationSystem"/> writes the pose and the
/// hand sockets every frame from the action state and the guard state; <see cref="Systems.RenderSystem"/> draws the
/// <c>wpn_*</c> / <c>shd_*</c> overlays there. Pure data: no gameplay rules live here.
/// </summary>
public struct VisualTransformComponent
{
    /// <summary>Pose that the animation system resolved for this frame.</summary>
    public WeaponPose Pose;

    /// <summary>Asset key of the equipped weapon overlay, for example <c>wpn_sword</c>; empty hides the layer.</summary>
    public string WeaponTextureKey;

    /// <summary>Asset key of the equipped shield overlay, for example <c>shd_iron</c>; empty hides the layer.</summary>
    public string ShieldTextureKey;

    /// <summary>Rotation of the weapon overlay in radians, written by the animation system.</summary>
    public float WeaponAngle;

    /// <summary>Hand socket of the weapon as an offset from <see cref="TransformComponent.Position"/>, in world units.</summary>
    public Vector2 WeaponSocket;

    /// <summary>Rotation of the shield overlay in radians, written by the animation system.</summary>
    public float ShieldAngle;

    /// <summary>Shoulder socket of the shield as an offset from <see cref="TransformComponent.Position"/>, in world units.</summary>
    public Vector2 ShieldSocket;

    /// <summary>Creates the layer of an entity with the given gear; the pose starts at <see cref="WeaponPose.Idle"/>.</summary>
    public VisualTransformComponent(string? weaponTextureKey, string? shieldTextureKey = null)
    {
        this = default;
        WeaponTextureKey = weaponTextureKey ?? string.Empty;
        ShieldTextureKey = shieldTextureKey ?? string.Empty;
        Pose = WeaponPose.Idle;
    }
}
