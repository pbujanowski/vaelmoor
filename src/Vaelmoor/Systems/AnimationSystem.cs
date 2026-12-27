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

        if (state.CurrentState is ActionState.Attacking or ActionState.Dodging or ActionState.Backstep)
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
/// Deterministic 8-frame layout of the horizontal player sprite sheet (T15.2):
/// frame 0 Idle, frames 1-4 Walk, frame 5 Windup, frame 6 Strike, frame 7 Stagger.
/// </summary>
public static class PlayerSpriteSheetRules
{
    public const int FrameSize = 128;
    public const int IdleFrame = 0;
    public const int WalkFirstFrame = 1;
    public const int WalkFrameCount = 4;
    public const int WindupFrame = 5;
    public const int StrikeFrame = 6;
    public const int StaggerFrame = 7;
    public const int FrameCount = 8;
    public const int SheetWidth = FrameSize * FrameCount;
    public const float WalkFramesPerSecond = 10f;

    /// <summary>Base sheet frame of a clip: clip-local frame zero maps to its authored sheet cell.</summary>
    public static int GetClipBaseFrame(AnimationClip clip)
    {
        return clip switch
        {
            AnimationClip.Walk => WalkFirstFrame,
            AnimationClip.Windup => WindupFrame,
            AnimationClip.Attack => StrikeFrame,
            AnimationClip.Stagger => StaggerFrame,
            _ => IdleFrame,
        };
    }

    /// <summary>Exact 128x128 source cell of a frame in the 1024x128 player strip.</summary>
    public static Rectangle GetSourceRectangle(int frameIndex)
    {
        int frame = Math.Clamp(frameIndex, 0, FrameCount - 1);
        return new Rectangle(frame * FrameSize, 0, FrameSize, FrameSize);
    }

    /// <summary>
    /// Advances a player's sprite animation using absolute sheet frame indices: Idle stays on frame 0,
    /// Walk cycles frames 1-4, Windup is frame 5, active/recovery Strike is frame 6 and Stagger is frame 7.
    /// Returns true when the visible frame changed.
    /// </summary>
    public static bool Advance(ref SpriteAnimationComponent animation, AnimationClip clip, float dt)
    {
        int baseFrame = GetClipBaseFrame(clip);

        if (animation.Clip != clip)
        {
            animation.Clip = clip;
            animation.FrameIndex = baseFrame;
            animation.FrameTimer = 0f;
            return true;
        }

        if (clip != AnimationClip.Walk)
        {
            if (animation.FrameIndex == baseFrame)
            {
                return false;
            }

            animation.FrameIndex = baseFrame;
            animation.FrameTimer = 0f;
            return true;
        }

        float step = MathF.Max(dt, 0f);

        if (step <= 0f)
        {
            return false;
        }

        float frameDuration = 1f / WalkFramesPerSecond;
        animation.FrameTimer += step;
        bool changed = false;

        while (animation.FrameTimer >= frameDuration)
        {
            animation.FrameTimer -= frameDuration;
            int current = animation.FrameIndex;
            int next = current >= WalkFirstFrame && current < WalkFirstFrame + WalkFrameCount
                ? current + 1
                : WalkFirstFrame;

            if (next >= WalkFirstFrame + WalkFrameCount)
            {
                next = WalkFirstFrame;
            }

            animation.FrameIndex = next;
            changed = true;
        }

        return changed;
    }
}

/// <summary>
/// Deterministic 6-frame layout of the horizontal enemy sprite sheet (T15.3):
/// frame 0 Idle, frames 1-3 Walk/Prowl, frame 4 Windup, frame 5 Strike.
/// </summary>
public static class EnemySpriteSheetRules
{
    public const int FrameSize = 128;
    public const int IdleFrame = 0;
    public const int WalkFirstFrame = 1;
    public const int WalkFrameCount = 3;
    public const int WindupFrame = 4;
    public const int StrikeFrame = 5;
    public const int StaggerFrame = IdleFrame;
    public const int FrameCount = 6;
    public const int SheetWidth = FrameSize * FrameCount;
    public const float WalkFramesPerSecond = 10f;

    /// <summary>Base sheet frame of a clip: clip-local frame zero maps to its authored sheet cell.</summary>
    public static int GetClipBaseFrame(AnimationClip clip)
    {
        return clip switch
        {
            AnimationClip.Walk => WalkFirstFrame,
            AnimationClip.Windup => WindupFrame,
            AnimationClip.Attack => StrikeFrame,
            _ => IdleFrame,
        };
    }

    /// <summary>Exact 128x128 source cell of a frame in the 768x128 enemy strip.</summary>
    public static Rectangle GetSourceRectangle(int frameIndex)
    {
        int frame = Math.Clamp(frameIndex, 0, FrameCount - 1);
        return new Rectangle(frame * FrameSize, 0, FrameSize, FrameSize);
    }

    /// <summary>Advances an enemy strip using absolute sheet frames: Idle 0, Walk 1-3, Windup 4, Strike 5.</summary>
    public static bool Advance(ref SpriteAnimationComponent animation, AnimationClip clip, float dt)
    {
        int baseFrame = GetClipBaseFrame(clip);

        if (animation.Clip != clip)
        {
            animation.Clip = clip;
            animation.FrameIndex = baseFrame;
            animation.FrameTimer = 0f;
            return true;
        }

        if (clip != AnimationClip.Walk)
        {
            if (animation.FrameIndex == baseFrame)
            {
                return false;
            }

            animation.FrameIndex = baseFrame;
            animation.FrameTimer = 0f;
            return true;
        }

        float step = MathF.Max(dt, 0f);

        if (step <= 0f)
        {
            return false;
        }

        float frameDuration = 1f / WalkFramesPerSecond;
        animation.FrameTimer += step;
        bool changed = false;

        while (animation.FrameTimer >= frameDuration)
        {
            animation.FrameTimer -= frameDuration;
            int current = animation.FrameIndex;
            int next = current >= WalkFirstFrame && current < WalkFirstFrame + WalkFrameCount
                ? current + 1
                : WalkFirstFrame;

            if (next >= WalkFirstFrame + WalkFrameCount)
            {
                next = WalkFirstFrame;
            }

            animation.FrameIndex = next;
            changed = true;
        }

        return changed;
    }
}

/// <summary>
/// Deterministic 6-frame layout of the horizontal boss sprite sheet (T15.3):
/// frame 0 Idle, frames 1-2 Lumbering Advance, frame 3 Claw Sweep Windup, frame 4 Strike,
/// frame 5 Snuffing Roar / Weak-Point Exposed.
/// </summary>
public static class BossSpriteSheetRules
{
    public const int FrameSize = 256;
    public const int IdleFrame = 0;
    public const int WalkFirstFrame = 1;
    public const int WalkFrameCount = 2;
    public const int WindupFrame = 3;
    public const int StrikeFrame = 4;
    public const int ExposedFrame = 5;
    public const int StaggerFrame = ExposedFrame;
    public const int FrameCount = 6;
    public const int SheetWidth = FrameSize * FrameCount;
    public const float WalkFramesPerSecond = 6f;

    /// <summary>Base sheet frame of a clip: clip-local frame zero maps to its authored sheet cell.</summary>
    public static int GetClipBaseFrame(AnimationClip clip)
    {
        return clip switch
        {
            AnimationClip.Walk => WalkFirstFrame,
            AnimationClip.Windup => WindupFrame,
            AnimationClip.Attack => StrikeFrame,
            AnimationClip.Stagger => ExposedFrame,
            _ => IdleFrame,
        };
    }

    /// <summary>Exact 256x256 source cell of a frame in the 1536x256 boss strip.</summary>
    public static Rectangle GetSourceRectangle(int frameIndex)
    {
        int frame = Math.Clamp(frameIndex, 0, FrameCount - 1);
        return new Rectangle(frame * FrameSize, 0, FrameSize, FrameSize);
    }

    /// <summary>Advances the boss strip: Idle 0, Advance 1-2, Windup 3, Strike 4, Exposed 5.</summary>
    public static bool Advance(ref SpriteAnimationComponent animation, AnimationClip clip, float dt)
    {
        int baseFrame = GetClipBaseFrame(clip);

        if (animation.Clip != clip)
        {
            animation.Clip = clip;
            animation.FrameIndex = baseFrame;
            animation.FrameTimer = 0f;
            return true;
        }

        if (clip != AnimationClip.Walk)
        {
            if (animation.FrameIndex == baseFrame)
            {
                return false;
            }

            animation.FrameIndex = baseFrame;
            animation.FrameTimer = 0f;
            return true;
        }

        float step = MathF.Max(dt, 0f);

        if (step <= 0f)
        {
            return false;
        }

        float frameDuration = 1f / WalkFramesPerSecond;
        animation.FrameTimer += step;
        bool changed = false;

        while (animation.FrameTimer >= frameDuration)
        {
            animation.FrameTimer -= frameDuration;
            int current = animation.FrameIndex;
            int next = current >= WalkFirstFrame && current < WalkFirstFrame + WalkFrameCount
                ? current + 1
                : WalkFirstFrame;

            if (next >= WalkFirstFrame + WalkFrameCount)
            {
                next = WalkFirstFrame;
            }

            animation.FrameIndex = next;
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

        if (state.CurrentState is ActionState.Attacking or ActionState.Dodging or ActionState.Backstep)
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

    internal static Vector2 ResolveSocket(Vector2 facing, float forward, float lateral)
    {
        Vector2 direction = NormalizeOrDown(facing);
        Vector2 perpendicular = new(-direction.Y, direction.X);
        return (direction * forward) + (perpendicular * lateral);
    }

    internal static Vector2 NormalizeOrDown(Vector2 facing)
    {
        return facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
    }
}

/// <summary>
/// Pure procedural kinematics rules of T7.2: sinusoidal walk bobbing and tilt, the windup pull-back and squash,
/// the active lunge and stretch, the one-frame telegraph glint timing, and the surface-aware footstep cue.
/// Presentation values only; shared by the system and its tests.
/// </summary>
public static class KinematicsRules
{
    /// <summary>Duration of the damage hit flash on a struck entity, in seconds (T11.2).</summary>
    public const float HitFlashDuration = 0.12f;

    /// <summary>Warm flash tint applied to a struck entity (T11.2).</summary>
    public static readonly Color HitFlashColor = new(255, 228, 196);

    /// <summary>Vertical step bob amplitude of the walk cycle, in world units (T15.2: crisp 1u).</summary>
    public const float WalkBobAmplitude = 1f;

    /// <summary>Angular speed of the walk bob, in radians per second (legacy; walk bobbing is frame-synced in T15.2).</summary>
    public const float WalkCycleSpeed = 9f;

    /// <summary>Legacy tilt amplitude kept at zero: the player sprite never rotates (T15.2).</summary>
    public const float WalkTiltAmplitude = 0f;

    /// <summary>Seconds between two surface-aware footstep cues while walking.</summary>
    public const float FootstepInterval = 0.32f;

    /// <summary>Pull-back distance along <c>-FacingDirection</c> during <see cref="ActionPhase.Windup"/>, in units.</summary>
    public const float WindupPullBack = 6f;

    /// <summary>Width scale of the windup squash.</summary>
    public const float WindupScaleX = 1.10f;

    /// <summary>Height scale of the windup squash.</summary>
    public const float WindupScaleY = 0.90f;

    /// <summary>Forward lunge distance along <c>FacingDirection</c> during <see cref="ActionPhase.Active"/>, in units.</summary>
    public const float ActiveLunge = 12f;

    /// <summary>Width scale of the active stretch.</summary>
    public const float ActiveScaleX = 0.92f;

    /// <summary>Height scale of the active stretch.</summary>
    public const float ActiveScaleY = 1.12f;

    /// <summary>Seconds before <see cref="ActionPhase.Active"/> at which the one-frame glint fires (T7.2).</summary>
    public const float GlintLeadTime = 0.15f;

    /// <summary>Duration of the procedural slash-arc decal drawn during <see cref="ActionPhase.Active"/>, in seconds.</summary>
    public const float SlashArcDuration = 0.12f;

    /// <summary>Warm amber glint color <c>#FFD27A</c> of heavy weapon telegraphs.</summary>
    public static readonly Color WarmGlintColor = new(255, 210, 122);

    /// <summary>Teal glint color <c>#7FCFB8</c> of light weapon telegraphs.</summary>
    public static readonly Color TealGlintColor = new(127, 207, 184);

    /// <summary>Footstep cue of the camp gravel ground.</summary>
    public const string StepCampCue = "sfx_step_camp";

    /// <summary>Footstep cue of the forest floor.</summary>
    public const string StepWoodsCue = "sfx_step_woods";

    /// <summary>Footstep cue of the mire and swamp floor.</summary>
    public const string StepSwampCue = "sfx_step_swamp";

    /// <summary>Visual offset of a windup telegraph: pulled back along <c>-FacingDirection</c> by 6u.</summary>
    public static Vector2 WindupOffset(Vector2 facing)
    {
        return -WeaponPoseRules.NormalizeOrDown(facing) * WindupPullBack;
    }

    /// <summary>Visual offset of the active lunge: snapped forward along <c>FacingDirection</c> by 12u.</summary>
    public static Vector2 ActiveOffset(Vector2 facing)
    {
        return WeaponPoseRules.NormalizeOrDown(facing) * ActiveLunge;
    }

    /// <summary>Foot offset of the walk cycle at cycle time <paramref name="time"/>; kept for legacy callers.</summary>
    public static float WalkBob(float time)
    {
        return MathF.Sin(time * WalkCycleSpeed) * WalkBobAmplitude;
    }

    /// <summary>Crisp 1u vertical step bob that flips strictly on odd/even walk frame transitions (T15.2).</summary>
    public static float WalkBobForFrame(int frameIndex)
    {
        return (frameIndex & 1) == 0 ? 0f : -WalkBobAmplitude;
    }

    /// <summary>Legacy tilt query; procedural rotation is disabled so pixel art never stair-steps (T15.2).</summary>
    public static float WalkTilt(float time)
    {
        return 0f;
    }

    /// <summary>
    /// Glint color of a windup: heavy weapons flash warm amber, light weapons teal. Used for the one-frame glint
    /// and the matching procedural slash arc.
    /// </summary>
    public static Color GetGlintColor(string? weaponTextureKey)
    {
        return WeaponPoseRules.IsHeavyWeapon(weaponTextureKey) ? WarmGlintColor : TealGlintColor;
    }

    /// <summary>
    /// Footstep cue of the zone under the entity (T7.2): Forest -> woods, Mire -> swamp, anything else (camp hub)
    /// -> camp. A missing zone falls back to the camp cue.
    /// </summary>
    public static string GetFootstepCue(in ZoneComponent zone)
    {
        string[]? tags = zone.BiomeTags;

        if (tags is null)
        {
            return StepCampCue;
        }

        for (int i = 0; i < tags.Length; i++)
        {
            string tag = tags[i];

            if (string.Equals(tag, "Forest", StringComparison.OrdinalIgnoreCase))
            {
                return StepWoodsCue;
            }

            if (string.Equals(tag, "Mire", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag, "Swamp", StringComparison.OrdinalIgnoreCase))
            {
                return StepSwampCue;
            }
        }

        return StepCampCue;
    }
}

/// <summary>
/// Four-directional sprite selection rules (T10.5): resolves a cardinal facing from the 8-directional
/// <see cref="TransformComponent.FacingDirection"/> with a ±5° diagonal hysteresis band, and maps base sprite keys to
/// their pre-cached <c>_down</c> / <c>_up</c> / <c>_side</c> asset keys without allocating per frame.
/// </summary>
public static class DirectionalSpriteRules
{
    /// <summary>Half-width of the diagonal hysteresis band in degrees (T10.5).</summary>
    public const float DiagonalHysteresisDegrees = 5f;

    private static readonly string[] _knownBases =
    {
        "player_vanguard",
        "player_stalker",
        "player_witchhunter",
        "player_vanguard_male_1",
        "player_vanguard_male_2",
        "player_vanguard_male_3",
        "player_vanguard_female_1",
        "player_vanguard_female_2",
        "player_vanguard_female_3",
        "player_stalker_male_1",
        "player_stalker_male_2",
        "player_stalker_male_3",
        "player_stalker_female_1",
        "player_stalker_female_2",
        "player_stalker_female_3",
        "player_witchhunter_male_1",
        "player_witchhunter_male_2",
        "player_witchhunter_male_3",
        "player_witchhunter_female_1",
        "player_witchhunter_female_2",
        "player_witchhunter_female_3",
        "enemy_direwolf",
        "enemy_deserterbandit",
        "enemy_banditarcher",
        "enemy_mireghoul",
        "enemy_cursedstag",
        "enemy_cultistacolyte",
        "enemy_swamplurker",
        "enemy_boneshieldbearer",
        "enemy_shadowstalker",
        "npc_warden",
        "npc_quartermaster",
        "npc_mosswitch",
        "npc_campscout",
        "npc_camphealer",
    };

    private static readonly Dictionary<string, string[]> _directionalKeys = BuildDirectionalKeys();

    private static Dictionary<string, string[]> BuildDirectionalKeys()
    {
        Dictionary<string, string[]> map = new(StringComparer.OrdinalIgnoreCase);

        foreach (string baseKey in _knownBases)
        {
            string downKey = baseKey + "_down";
            string[] variants = { downKey, baseKey + "_up", baseKey + "_side", baseKey + "_side" };
            string slashForm = baseKey.Replace('_', '/');
            map[baseKey] = variants;
            map[downKey] = variants;
            map[variants[1]] = variants;
            map[variants[2]] = variants;
            map[slashForm] = variants;
            map[slashForm + "_down"] = variants;
            map[slashForm + "_up"] = variants;
            map[slashForm + "_side"] = variants;
        }

        return map;
    }

    /// <summary>
    /// Resolves the cardinal facing from a direction vector. Inside the ±5° diagonal band the previous cardinal is
    /// kept, so a player walking along a diagonal does not flicker between two sprite profiles.
    /// </summary>
    public static FacingCardinal ResolveCardinal(Vector2 facing, FacingCardinal previous)
    {
        Vector2 direction = facing.LengthSquared() > 0f ? Vector2.Normalize(facing) : new Vector2(0f, 1f);
        float degrees = MathF.Atan2(direction.Y, direction.X) * (180f / MathF.PI);
        FacingCardinal nearest = GetNearestCardinal(degrees);

        if (IsWithinHysteresis(degrees, 45f) && (previous == FacingCardinal.Right || previous == FacingCardinal.Down))
        {
            return previous;
        }

        if (IsWithinHysteresis(degrees, 135f) && (previous == FacingCardinal.Down || previous == FacingCardinal.Left))
        {
            return previous;
        }

        if (IsWithinHysteresis(degrees, -135f) && (previous == FacingCardinal.Left || previous == FacingCardinal.Up))
        {
            return previous;
        }

        if (IsWithinHysteresis(degrees, -45f) && (previous == FacingCardinal.Up || previous == FacingCardinal.Right))
        {
            return previous;
        }

        return nearest;
    }

    /// <summary>True when the cardinal is the back view, whose equipped items draw behind the body (T10.5).</summary>
    public static bool IsBehindBody(FacingCardinal cardinal)
    {
        return cardinal == FacingCardinal.Up;
    }

    /// <summary>True when the right-facing side profile must be flipped horizontally (T10.5).</summary>
    public static bool IsMirrored(FacingCardinal cardinal)
    {
        return cardinal == FacingCardinal.Left;
    }

    /// <summary>
    /// Maps a base sprite key to its pre-cached directional asset key. Unknown keys keep the original key, which
    /// lets the asset manager fall back to the base texture without allocating a suffixed string per frame.
    /// </summary>
    public static string GetTextureKey(string? baseKey, FacingCardinal cardinal)
    {
        if (string.IsNullOrEmpty(baseKey))
        {
            return string.Empty;
        }

        if (_directionalKeys.TryGetValue(baseKey!, out string[]? variants))
        {
            return variants[(int)cardinal];
        }

        return baseKey!;
    }

    private static FacingCardinal GetNearestCardinal(float degrees)
    {
        if (degrees >= 45f && degrees < 135f)
        {
            return FacingCardinal.Down;
        }

        if (degrees >= 135f || degrees < -135f)
        {
            return FacingCardinal.Left;
        }

        if (degrees >= -135f && degrees < -45f)
        {
            return FacingCardinal.Up;
        }

        return FacingCardinal.Right;
    }

    private static bool IsWithinHysteresis(float degrees, float boundaryDegrees)
    {
        float delta = degrees - boundaryDegrees;

        while (delta > 180f)
        {
            delta -= 360f;
        }

        while (delta < -180f)
        {
            delta += 360f;
        }

        return MathF.Abs(delta) <= DiagonalHysteresisDegrees;
    }
}

/// <summary>
/// Maps equipped item ids to the detached <c>wpn_*</c> / <c>shd_*</c> texture keys drawn by the renderer (T10.5).
/// Pure presentation lookup; returns static literals so the hot path never allocates.
/// </summary>
public static class EquipmentVisualRules
{
    /// <summary>Texture key of the equipped main-hand weapon, or empty when the hand is free.</summary>
    public static string ResolveMainHandTextureKey(string? itemId)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return string.Empty;
        }

        return itemId switch
        {
            "RustyBlade" => "wpn_sword",
            "VanguardSword" => "wpn_vanguard_sword",
            "WatchmanHalberd" => "wpn_halberd",
            "StalkerDagger" => "wpn_dagger",
            "ShadowfangKris" => "wpn_shadowfang_kris",
            "HunterLongbow" => "wpn_bow",
            "WitchHunterCrossbow" => "wpn_crossbow",
            "BlessedRepeater" => "wpn_blessed_repeater",
            _ when itemId.StartsWith("wpn_", StringComparison.OrdinalIgnoreCase) => itemId,
            _ => "wpn_sword",
        };
    }

    /// <summary>Texture key of the equipped off-hand shield or lantern, or empty when the hand is free.</summary>
    public static string ResolveOffHandTextureKey(string? itemId)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return string.Empty;
        }

        return itemId switch
        {
            "IronShield" => "shd_iron",
            "Lantern" => "wpn_lantern",
            "CinderCenser" => "wpn_cinder_censer",
            "VoidIdol" => "wpn_void_idol",
            "BloodChalice" => "wpn_blood_chalice",
            _ when itemId.StartsWith("shd_", StringComparison.OrdinalIgnoreCase)
                || itemId.StartsWith("wpn_", StringComparison.OrdinalIgnoreCase) => itemId,
            _ => string.Empty,
        };
    }

    /// <summary>Texture key of the equipped modular armor overlay, or empty when no armor is worn (T15.1).</summary>
    public static string ResolveArmorTextureKey(string? itemId)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return string.Empty;
        }

        return itemId switch
        {
            "RaggedCloak" => "armor_ragged_cloak",
            "VanguardCuirass" => "armor_vanguard_cuirass",
            "WardenChainmail" => "armor_warden_chainmail",
            "BogwalkerBoots" => "armor_bogwalker_boots",
            _ when itemId.StartsWith("armor_", StringComparison.OrdinalIgnoreCase) => itemId,
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Unique 64x64 icon texture key for every shipped item and cursed relic (T15.1). Returns static
    /// literals only, so HUD, shop and drop lookups stay allocation-free.
    /// </summary>
    public static string ResolveIconTextureKey(string? itemId)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return string.Empty;
        }

        return itemId switch
        {
            "RustyBlade" => "wpn_sword",
            "VanguardSword" => "wpn_vanguard_sword",
            "StalkerDagger" => "wpn_dagger",
            "HunterLongbow" => "wpn_bow",
            "WitchHunterCrossbow" => "wpn_crossbow",
            "IronShield" => "shd_iron",
            "Lantern" => "wpn_lantern",
            "RaggedCloak" => "armor_ragged_cloak",
            "VanguardCuirass" => "armor_vanguard_cuirass",
            "WatchmanHalberd" => "wpn_halberd",
            "ShadowfangKris" => "wpn_shadowfang_kris",
            "BlessedRepeater" => "wpn_blessed_repeater",
            "WardenChainmail" => "armor_warden_chainmail",
            "BogwalkerBoots" => "armor_bogwalker_boots",
            "LanternOil" => "icon_lantern_oil",
            "SedativeTincture" => "icon_sedative_tincture",
            "Whetstone" => "icon_whetstone",
            "SilverBolt" => "icon_silver_bolt",
            "FireOilFlask" => "icon_fire_oil_flask",
            "HealingDraught" => "icon_healing_draught",
            "StaminaTonic" => "icon_stamina_tonic",
            "GraveMoss" => "icon_grave_moss",
            "WolfPelt" => "icon_wolf_pelt",
            "BeastHide" => "icon_beast_hide",
            "WolfFang" => "icon_wolf_fang",
            "BanditCoin" => "icon_bandit_coin",
            "ArcherArrow" => "icon_archer_arrow",
            "GhoulEssence" => "icon_ghoul_essence",
            "SwampHeart" => "icon_swamp_heart",
            "MireheartRelic" => "icon_mireheart_relic",
            "BanditLedger" => "icon_bandit_ledger",
            "LanternOfDawn" => "icon_lantern_of_dawn",
            "BrazierWick" => "icon_brazier_wick",
            "AbbeySeal" => "icon_abbey_seal",
            "CinderCenser" => "icon_cinder_censer",
            "VoidIdol" => "icon_void_idol",
            "BloodChalice" => "icon_blood_chalice",
            "Gold" => "icon_gold",
            "ShatteredNavigatorsCompass" => "icon_shattered_navigators_compass",
            "BlackwoodWolfFang" => "icon_blackwood_wolf_fang",
            "JarOfMireWilloTheWisp" => "icon_jar_of_mire_willo_the_wisp",
            "ExecutionersIronBrand" => "icon_executioners_iron_brand",
            "WardensCagedEmber" => "icon_wardens_caged_ember",
            "MireboundWhisperStone" => "icon_mirebound_whisper_stone",
            "DuelistsBrokenOath" => "icon_duelists_broken_oath",
            "HollowTitheChalice" => "icon_hollow_tithe_chalice",
            _ when itemId.StartsWith("icon_", StringComparison.OrdinalIgnoreCase)
                || itemId.StartsWith("wpn_", StringComparison.OrdinalIgnoreCase)
                || itemId.StartsWith("shd_", StringComparison.OrdinalIgnoreCase)
                || itemId.StartsWith("armor_", StringComparison.OrdinalIgnoreCase) => itemId,
            _ => string.Empty,
        };
    }
}

/// <summary>
/// Advances the sprite sheet frames of every entity from its <see cref="ActionStateComponent"/>, resolves the
/// detached weapon and shield layer of every entity that has a <see cref="VisualTransformComponent"/> (T7.1b) and
/// computes the procedural kinematics of T7.2 (walk bob, windup pull-back, active lunge, one-frame glint and
/// footsteps). Runs after the interaction system and before cleanup (AGENTS.md system order). Only writes component
/// pools, so it allocates nothing per frame.
/// </summary>
public sealed class AnimationSystem : ISystem, IDisposable
{
    private readonly ComponentPool<SpriteAnimationComponent> _animations;
    private readonly ComponentPool<ActionStateComponent> _actions;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<VisualTransformComponent> _visuals;
    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<DefenseComponent> _defenses;
    private readonly ComponentPool<ZoneComponent> _zones;
    private readonly ComponentPool<EquipmentComponent> _equipment;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<SpriteComponent> _sprites;
    private readonly EventBus? _events;
    private readonly Action<DamageDealtEvent>? _damageHandler;
    private bool _disposed;

    public AnimationSystem(EntityManager entities, EventBus? events = null)
    {
        ArgumentNullException.ThrowIfNull(entities);

        _animations = entities.GetPool<SpriteAnimationComponent>();
        _actions = entities.GetPool<ActionStateComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _visuals = entities.GetPool<VisualTransformComponent>();
        _transforms = entities.GetPool<TransformComponent>();
        _defenses = entities.GetPool<DefenseComponent>();
        _zones = entities.GetPool<ZoneComponent>();
        _equipment = entities.GetPool<EquipmentComponent>();
        _players = entities.GetPool<PlayerTagComponent>();
        _sprites = entities.GetPool<SpriteComponent>();
        _events = events;

        if (_events is not null)
        {
            _damageHandler = OnDamageDealt;
            _events.Subscribe(_damageHandler);
        }
    }

    /// <summary>Removes the damage-flash subscription (T11.2).</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_events is not null && _damageHandler is not null)
        {
            _events.Unsubscribe(_damageHandler);
        }
    }

    private void OnDamageDealt(DamageDealtEvent evt)
    {
        if (evt.Amount <= 0f || !_visuals.Contains(evt.TargetId))
        {
            return;
        }

        ref VisualTransformComponent visual = ref _visuals.Get(evt.TargetId);

        if (visual.HitFlashRemaining <= 0f)
        {
            visual.HitFlashRemaining = KinematicsRules.HitFlashDuration;
        }

        if (visual.HitFlashTimer <= 0f)
        {
            visual.HitFlashTimer = 0.08f;
        }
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
            bool hasSprite = _sprites.TryGet(entity, out SpriteComponent sprite);
            bool isPlayer = _players.Contains(entity)
                || (hasSprite
                    && sprite.TextureKey.StartsWith("player_", StringComparison.OrdinalIgnoreCase));

            if (isPlayer)
            {
                PlayerSpriteSheetRules.Advance(ref animation, clip, step);
            }
            else if (hasSprite
                && sprite.TextureKey.StartsWith("boss_", StringComparison.OrdinalIgnoreCase))
            {
                BossSpriteSheetRules.Advance(ref animation, clip, step);
            }
            else if (hasSprite
                && sprite.TextureKey.StartsWith("enemy_", StringComparison.OrdinalIgnoreCase))
            {
                EnemySpriteSheetRules.Advance(ref animation, clip, step);
            }
            else
            {
                SpriteAnimationRules.Advance(ref animation, clip, step);
            }
        }

        UpdateVisualLayer(step);
    }

    /// <summary>
    /// Resolves the pose, the sockets and the procedural kinematics of every entity with a detached gear layer.
    /// Idle entities return strictly to offset <c>(0,0)</c>, scale <c>(1,1)</c> and zero rotation; only the visual
    /// component changes, so <see cref="TransformComponent.Position"/> is never mutated here (T7.2).
    /// </summary>
    private void UpdateVisualLayer(float dt)
    {
        ReadOnlySpan<int> visuals = _visuals.Entities;

        for (int i = 0; i < visuals.Length; i++)
        {
            int entity = visuals[i];
            ref VisualTransformComponent visual = ref _visuals.Get(entity);

            ActionStateComponent state = _actions.TryGet(entity, out ActionStateComponent action)
                ? action
                : new ActionStateComponent(ActionPhase.None);

            if (_equipment.TryGet(entity, out EquipmentComponent equipment))
            {
                visual.WeaponTextureKey = EquipmentVisualRules.ResolveMainHandTextureKey(equipment.MainHandItemId);
                visual.ShieldTextureKey = EquipmentVisualRules.ResolveOffHandTextureKey(equipment.OffHandItemId);
                visual.ArmorTextureKey = EquipmentVisualRules.ResolveArmorTextureKey(equipment.ArmorItemId);
            }

            bool isGuarding = _defenses.TryGet(entity, out DefenseComponent defense) && defense.IsGuarding;
            visual.CurrentWeaponPose = WeaponPoseRules.ResolvePose(in state, isGuarding, visual.WeaponTextureKey);

            Vector2 facing = _transforms.TryGet(entity, out TransformComponent transform)
                ? transform.FacingDirection
                : Vector2.Zero;
            visual.FacingCardinal = DirectionalSpriteRules.ResolveCardinal(facing, visual.FacingCardinal);

            visual.WeaponAngle = WeaponPoseRules.ResolveWeaponAngle(facing, visual.CurrentWeaponPose);
            visual.WeaponSocket = WeaponPoseRules.ResolveWeaponSocket(facing, visual.CurrentWeaponPose);
            visual.ShieldAngle = WeaponPoseRules.ResolveShieldAngle(facing, visual.CurrentWeaponPose);
            visual.ShieldSocket = WeaponPoseRules.ResolveShieldSocket(facing, visual.CurrentWeaponPose);

            // Reset the presentation fields every frame so Idle lands exactly on (0,0) / (1,1) (T7.2).
            visual.VisualOffset = Vector2.Zero;
            visual.Scale = Vector2.One;
            visual.RotationRadians = 0f;
            visual.FlashTint = Color.White;
            visual.FlashAlpha = 0f;

            if (visual.HitFlashRemaining > 0f)
            {
                visual.FlashTint = KinematicsRules.HitFlashColor;
                visual.FlashAlpha = Math.Clamp(visual.HitFlashRemaining / KinematicsRules.HitFlashDuration, 0f, 1f);
                visual.HitFlashRemaining = MathF.Max(visual.HitFlashRemaining - dt, 0f);
            }

            if (visual.HitFlashTimer > 0f)
            {
                visual.HitFlashTimer = MathF.Max(visual.HitFlashTimer - dt, 0f);
            }

            if (state.CurrentState is ActionState.Attacking or ActionState.Dodging or ActionState.Backstep)
            {
                ApplyActionKinematics(entity, ref visual, in state, facing);
                continue;
            }

            if (state.CurrentState == ActionState.Staggered)
            {
                visual.WalkCycleTime = 0f;
                visual.FootstepTimer = 0f;
                continue;
            }

            bool isMoving = _velocities.TryGet(entity, out VelocityComponent velocity)
                && velocity.Velocity.LengthSquared() > 0f;

            if (!isMoving)
            {
                visual.WalkCycleTime = 0f;
                visual.FootstepTimer = 0f;
                continue;
            }

            ApplyWalkCycle(entity, ref visual, dt, transform.Position);
        }
    }

    /// <summary>Windup pull-back and squash, active lunge and stretch, and the one-frame glint 0.15s before Active.</summary>
    private void ApplyActionKinematics(
        int entity,
        ref VisualTransformComponent visual,
        in ActionStateComponent state,
        Vector2 facing)
    {
        visual.WalkCycleTime = 0f;
        visual.FootstepTimer = 0f;

        if (state.CurrentPhase == ActionPhase.Windup)
        {
            visual.VisualOffset = KinematicsRules.WindupOffset(facing);
            visual.Scale = new Vector2(KinematicsRules.WindupScaleX, KinematicsRules.WindupScaleY);

            if (!state.TelegraphGlintPlayed && state.PhaseTimer <= KinematicsRules.GlintLeadTime)
            {
                if (_actions.Contains(entity))
                {
                    _actions.Get(entity).TelegraphGlintPlayed = true;
                }
                Color glint = KinematicsRules.GetGlintColor(visual.WeaponTextureKey);
                visual.FlashTint = glint;
                visual.FlashAlpha = 1f;

                Vector2 position = _transforms.TryGet(entity, out TransformComponent transform) ? transform.Position : Vector2.Zero;
                _events?.Publish(new TelegraphGlintEvent(entity, position, glint));
            }

            return;
        }

        if (state.CurrentPhase == ActionPhase.Active)
        {
            visual.VisualOffset = KinematicsRules.ActiveOffset(facing);
            visual.Scale = new Vector2(KinematicsRules.ActiveScaleX, KinematicsRules.ActiveScaleY);
        }
    }

    /// <summary>Crisp frame-synced 1u step bobbing with zero procedural rotation, plus the surface-aware footstep timer.</summary>
    private void ApplyWalkCycle(int entity, ref VisualTransformComponent visual, float dt, Vector2 position)
    {
        visual.WalkCycleTime += dt;
        int frameIndex = _animations.TryGet(entity, out SpriteAnimationComponent animation) ? animation.FrameIndex : 0;
        visual.VisualOffset = new Vector2(0f, KinematicsRules.WalkBobForFrame(frameIndex));
        visual.RotationRadians = 0f;
        visual.Scale = Vector2.One;

        visual.FootstepTimer -= dt;

        if (visual.FootstepTimer > 0f)
        {
            return;
        }

        visual.FootstepTimer = KinematicsRules.FootstepInterval;
        string cue = _zones.TryGet(entity, out ZoneComponent zone)
            ? KinematicsRules.GetFootstepCue(in zone)
            : KinematicsRules.StepCampCue;
        _events?.Publish(new FootstepEvent(entity, position, cue));
    }
}
