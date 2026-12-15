using Microsoft.Xna.Framework;

using Vaelmoor.Components;

namespace Vaelmoor.Systems;

/// <summary>Sprite sheet animation that is played for an entity right now.</summary>
public enum AnimationClip
{
    /// <summary>Standing still and free to act.</summary>
    Idle,

    /// <summary>Moving or strafing.</summary>
    Walk,

    /// <summary>Telegraph of an attack or a dodge.</summary>
    Windup,

    /// <summary>Active and recovery part of an attack or a dodge.</summary>
    Attack,

    /// <summary>Hit reaction.</summary>
    Stagger,
}

/// <summary>
/// Playback state of the sprite sheet of one entity: the running clip and the current frame.
/// Pure data; <see cref="AnimationSystem"/> owns the transitions and the timing.
/// </summary>
public struct SpriteAnimationComponent
{
    /// <summary>Clip that is playing.</summary>
    public AnimationClip Clip;

    /// <summary>Zero-based index of the visible frame in the horizontal sprite sheet strip.</summary>
    public int FrameIndex;

    /// <summary>Seconds spent in the current frame.</summary>
    public float FrameTimer;

    public SpriteAnimationComponent(AnimationClip clip)
    {
        this = default;
        Clip = clip;
    }
}

/// <summary>
/// Pure animation rules shared by the system and its tests: which clip an action state plays, how many frames a
/// clip has, and how a frame advances. Frame counts and speeds are presentation values, not game balance.
/// </summary>
public static class SpriteAnimationRules
{
    /// <summary>Frames in the horizontal strip of each clip (64x64 frames).</summary>
    public const int IdleFrameCount = 4;

    public const int WalkFrameCount = 6;

    public const int WindupFrameCount = 2;

    public const int AttackFrameCount = 4;

    public const int StaggerFrameCount = 2;

    /// <summary>Playback speed of the idle loop, in frames per second.</summary>
    public const float IdleFramesPerSecond = 6f;

    /// <summary>Playback speed of the walk loop, in frames per second.</summary>
    public const float WalkFramesPerSecond = 10f;

    /// <summary>Playback speed of the windup telegraph, in frames per second.</summary>
    public const float WindupFramesPerSecond = 8f;

    /// <summary>Playback speed of the attack swing, in frames per second.</summary>
    public const float AttackFramesPerSecond = 14f;

    /// <summary>Playback speed of the hit reaction, in frames per second.</summary>
    public const float StaggerFramesPerSecond = 6f;

    /// <summary>Frames of a clip in its sheet strip. Unknown values give one frame.</summary>
    public static int GetFrameCount(AnimationClip clip)
    {
        return clip switch
        {
            AnimationClip.Idle => IdleFrameCount,
            AnimationClip.Walk => WalkFrameCount,
            AnimationClip.Windup => WindupFrameCount,
            AnimationClip.Attack => AttackFrameCount,
            AnimationClip.Stagger => StaggerFrameCount,
            _ => 1,
        };
    }

    /// <summary>Frames per second of a clip. Unknown values give zero, so the frame never changes.</summary>
    public static float GetFramesPerSecond(AnimationClip clip)
    {
        return clip switch
        {
            AnimationClip.Idle => IdleFramesPerSecond,
            AnimationClip.Walk => WalkFramesPerSecond,
            AnimationClip.Windup => WindupFramesPerSecond,
            AnimationClip.Attack => AttackFramesPerSecond,
            AnimationClip.Stagger => StaggerFramesPerSecond,
            _ => 0f,
        };
    }

    /// <summary>Idle and walk loop; the telegraph, the swing and the hit reaction stop on their last frame.</summary>
    public static bool IsLooping(AnimationClip clip)
    {
        return clip is AnimationClip.Idle or AnimationClip.Walk;
    }

    /// <summary>
    /// Picks the clip that matches the combat action state (AGENTS.md phase discipline): stagger first, then the
    /// windup telegraph, then the active and recovery part, then walk or idle.
    /// </summary>
    public static AnimationClip ResolveClip(in ActionStateComponent state, float speedSquared)
    {
        if (state.CurrentState == ActionState.Staggered)
        {
            return AnimationClip.Stagger;
        }

        if (state.CurrentState is ActionState.Attacking or ActionState.Dodging)
        {
            return state.CurrentPhase == ActionPhase.Windup ? AnimationClip.Windup : AnimationClip.Attack;
        }

        return speedSquared > 0f || state.CurrentState == ActionState.Moving
            ? AnimationClip.Walk
            : AnimationClip.Idle;
    }

    /// <summary>
    /// Changes the clip if needed, then advances the frame for <paramref name="dt"/> seconds. Returns
    /// <see langword="true"/> when the visible frame index changed, so the renderer could redraw only changed sprites.
    /// The exact frame is resolved immediately, so a zero-length frame never stalls the animation.
    /// </summary>
    public static bool Advance(ref SpriteAnimationComponent animation, AnimationClip clip, float dt)
    {
        if (animation.Clip != clip)
        {
            animation.Clip = clip;
            animation.FrameIndex = 0;
            animation.FrameTimer = 0f;
            return true;
        }

        int frameCount = GetFrameCount(clip);
        float framesPerSecond = GetFramesPerSecond(clip);

        if (frameCount <= 1 || framesPerSecond <= 0f)
        {
            return false;
        }

        float step = MathF.Max(dt, 0f);

        if (step <= 0f)
        {
            return false;
        }

        float frameDuration = 1f / framesPerSecond;
        animation.FrameTimer += step;

        bool changed = false;

        while (animation.FrameTimer >= frameDuration)
        {
            animation.FrameTimer -= frameDuration;

            if (animation.FrameIndex + 1 < frameCount)
            {
                animation.FrameIndex++;
                changed = true;
                continue;
            }

            if (!IsLooping(clip))
            {
                animation.FrameTimer = 0f;
                break;
            }

            animation.FrameIndex = 0;

            // A full loop back to frame zero is visible only when the loop has more than one frame.
            changed = true;
        }

        return changed;
    }
}

/// <summary>
/// Pure rules of the detached weapon and shield layer (T7.1b): which <see cref="WeaponPose"/> an action state and a
/// guard state produce, and where the hand and shoulder sockets sit for that pose. The values are presentation values,
/// not game balance, and they are shared by the system and its tests.
/// </summary>
public static class WeaponPoseRules
{
    /// <summary>Weapon and shield overlays are authored upright, so this offset aims them along the facing direction.</summary>
    public static readonly float UpwardAngle = MathF.PI / 2f;

    /// <summary>Attack order of the offsets of one pose: rotation, forward and lateral socket offset.</summary>
    public readonly struct PoseOffsets
    {
        public PoseOffsets(float angle, float forward, float lateral)
        {
            Angle = angle;
            Forward = forward;
            Lateral = lateral;
        }

        /// <summary>Rotation offset on top of the facing angle and <see cref="UpwardAngle"/>, in radians.</summary>
        public float Angle { get; }

        /// <summary>Socket distance in front of the entity center, in world units.</summary>
        public float Forward { get; }

        /// <summary>Socket distance to the side of the facing direction, in world units.</summary>
        public float Lateral { get; }
    }

    /// <summary>
    /// Picks the readable pose: stagger first, then the windup telegraph (overhead for heavy weapons, side for light
    /// ones), then the follow-through, then the raised guard, then the idle stance.
    /// </summary>
    public static WeaponPose ResolvePose(in ActionStateComponent state, bool isGuarding, string? weaponTextureKey)
    {
        if (state.CurrentState == ActionState.Staggered)
        {
            return WeaponPose.Staggered;
        }

        if (state.CurrentState is ActionState.Attacking or ActionState.Dodging)
        {
            if (state.CurrentPhase == ActionPhase.Windup)
            {
                return IsHeavyWeapon(weaponTextureKey) ? WeaponPose.WindupOverhead : WeaponPose.WindupSide;
            }

            return WeaponPose.StrikeFollowThrough;
        }

        return isGuarding ? WeaponPose.GuardRaised : WeaponPose.Idle;
    }

    /// <summary>Heavy weapons telegraph over the head; light weapons cock to the side.</summary>
    public static bool IsHeavyWeapon(string? weaponTextureKey)
    {
        return weaponTextureKey is "wpn_sword" or "wpn_halberd" or "wpn_staff";
    }

    /// <summary>Rotation, forward and lateral offset of a pose.</summary>
    public static PoseOffsets GetOffsets(WeaponPose pose)
    {
        return pose switch
        {
            WeaponPose.GuardRaised => new PoseOffsets(1.25f, 16f, -2f),
            WeaponPose.WindupOverhead => new PoseOffsets(2.35f, 2f, -8f),
            WeaponPose.WindupSide => new PoseOffsets(-1.6f, 4f, -10f),
            WeaponPose.StrikeFollowThrough => new PoseOffsets(0.05f, 22f, 2f),
            WeaponPose.Staggered => new PoseOffsets(2.7f, 0f, -10f),
            _ => new PoseOffsets(0.4f, 10f, 8f),
        };
    }

    /// <summary>World rotation of the weapon overlay for a pose.</summary>
    public static float ResolveWeaponAngle(Vector2 facing, WeaponPose pose)
    {
        return ResolveFacingAngle(facing) + UpwardAngle + GetOffsets(pose).Angle;
    }

    /// <summary>Hand socket of the weapon relative to the entity center for a pose.</summary>
    public static Vector2 ResolveWeaponSocket(Vector2 facing, WeaponPose pose)
    {
        PoseOffsets offsets = GetOffsets(pose);
        return ResolveSocket(facing, offsets.Forward, offsets.Lateral);
    }

    /// <summary>World rotation of the shield overlay: square to the facing direction when raised, angled at the side.</summary>
    public static float ResolveShieldAngle(Vector2 facing, WeaponPose pose)
    {
        return ResolveFacingAngle(facing) + UpwardAngle + (pose == WeaponPose.GuardRaised ? 0f : 0.6f);
    }

    /// <summary>Shoulder socket of the shield relative to the entity center for a pose.</summary>
    public static Vector2 ResolveShieldSocket(Vector2 facing, WeaponPose pose)
    {
        return pose == WeaponPose.GuardRaised
            ? ResolveSocket(facing, 17f, 0f)
            : ResolveSocket(facing, 8f, 11f);
    }

    /// <summary>Angle of the facing direction in radians; a zero vector faces down like the combat systems.</summary>
    public static float ResolveFacingAngle(Vector2 facing)
    {
        Vector2 direction = NormalizeOrDown(facing);
        return MathF.Atan2(direction.Y, direction.X);
    }

    private static Vector2 ResolveSocket(Vector2 facing, float forward, float lateral)
    {
        Vector2 direction = NormalizeOrDown(facing);
        Vector2 perpendicular = new(-direction.Y, direction.X);
        return (direction * forward) + (perpendicular * lateral);
    }

    private static Vector2 NormalizeOrDown(Vector2 facing)
    {
        return facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
    }
}

/// <summary>
/// Advances the sprite sheet frames of every entity from its <see cref="ActionStateComponent"/> and resolves the
/// detached weapon and shield layer of every entity that has a <see cref="VisualTransformComponent"/> (T7.1b).
/// Runs after the interaction system and before cleanup (AGENTS.md system order). Only writes component pools,
/// so it allocates nothing per frame.
/// </summary>
public sealed class AnimationSystem : ISystem
{
    private readonly ComponentPool<SpriteAnimationComponent> _animations;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<VisualTransformComponent> _visuals;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<DefenseComponent> _defenses;

    public AnimationSystem(EntityManager entities)
    {
        ArgumentNullException.ThrowIfNull(entities);

        _animations = entities.GetPool<SpriteAnimationComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _visuals = entities.GetPool<VisualTransformComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _defenses = entities.GetPool<DefenseComponent>();
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);
        ReadOnlySpan<int> entities = _animations.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            int entity = entities[i];
            ref SpriteAnimationComponent animation = ref _animations.Get(entity);

            ActionStateComponent state = _actions.TryGet(entity, out ActionStateComponent action)
                ? action
                : new ActionStateComponent(ActionPhase.None);

            float speedSquared = _velocities.TryGet(entity, out VelocityComponent velocity)
                ? velocity.Velocity.LengthSquared()
                : 0f;

            AnimationClip clip = SpriteAnimationRules.ResolveClip(in state, speedSquared);
            SpriteAnimationRules.Advance(ref animation, clip, step);
        }

        UpdateVisualLayer();
    }

    /// <summary>Resolves the pose and the sockets of the detached gear layer from the action and guard state.</summary>
    private void UpdateVisualLayer()
    {
        ReadOnlySpan<int> visuals = _visuals.Entities;

        for (int i = 0; i < visuals.Length; i++)
        {
            int entity = visuals[i];
            ref VisualTransformComponent visual = ref _visuals.Get(entity);

            ActionStateComponent state = _actions.TryGet(entity, out ActionStateComponent action)
                ? action
                : new ActionStateComponent(ActionPhase.None);

            bool isGuarding = _defenses.TryGet(entity, out DefenseComponent defense) && defense.IsGuarding;
            visual.Pose = WeaponPoseRules.ResolvePose(in state, isGuarding, visual.WeaponTextureKey);

            Vector2 facing = _transforms.TryGet(entity, out TransformComponent transform)
                ? transform.FacingDirection
                : Vector2.Zero;

            visual.WeaponAngle = WeaponPoseRules.ResolveWeaponAngle(facing, visual.Pose);
            visual.WeaponSocket = WeaponPoseRules.ResolveWeaponSocket(facing, visual.Pose);
            visual.ShieldAngle = WeaponPoseRules.ResolveShieldAngle(facing, visual.Pose);
            visual.ShieldSocket = WeaponPoseRules.ResolveShieldSocket(facing, visual.Pose);
        }
    }
}
