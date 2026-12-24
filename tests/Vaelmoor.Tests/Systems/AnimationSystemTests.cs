using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

public sealed class AnimationSystemTests
{
    private readonly EntityManager _entities = new();

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new AnimationSystem(null!));
    }

    [Fact]
    public void IdleStatePlaysIdleAndMovingPlaysWalk()
    {
        ActionStateComponent idle = new(ActionState.Idle, ActionPhase.None);
        ActionStateComponent moving = new(ActionState.Moving, ActionPhase.None);
        ActionStateComponent movingWithoutVelocity = new(ActionState.Idle, ActionPhase.None);

        Assert.Equal(AnimationClip.Idle, SpriteAnimationRules.ResolveClip(in idle, 0f));
        Assert.Equal(AnimationClip.Walk, SpriteAnimationRules.ResolveClip(in moving, 0f));
        Assert.Equal(AnimationClip.Walk, SpriteAnimationRules.ResolveClip(in movingWithoutVelocity, 100f));
    }

    [Fact]
    public void BlockingKeepsTheIdleClip()
    {
        ActionStateComponent blocking = new(ActionState.Blocking, ActionPhase.None);

        Assert.Equal(AnimationClip.Idle, SpriteAnimationRules.ResolveClip(in blocking, 0f));
    }

    [Fact]
    public void AttackPhasesMapToWindupAndAttack()
    {
        ActionStateComponent windup = new(ActionState.Attacking, ActionPhase.Windup);
        ActionStateComponent active = new(ActionState.Attacking, ActionPhase.Active);
        ActionStateComponent recovery = new(ActionState.Attacking, ActionPhase.Recovery);
        ActionStateComponent dodgeWindup = new(ActionState.Dodging, ActionPhase.Windup);

        Assert.Equal(AnimationClip.Windup, SpriteAnimationRules.ResolveClip(in windup, 0f));
        Assert.Equal(AnimationClip.Attack, SpriteAnimationRules.ResolveClip(in active, 0f));
        Assert.Equal(AnimationClip.Attack, SpriteAnimationRules.ResolveClip(in recovery, 0f));
        Assert.Equal(AnimationClip.Windup, SpriteAnimationRules.ResolveClip(in dodgeWindup, 0f));
    }

    [Fact]
    public void StaggerWinsOverEveryOtherState()
    {
        ActionStateComponent staggered = new(ActionState.Staggered, ActionPhase.Windup);

        Assert.Equal(AnimationClip.Stagger, SpriteAnimationRules.ResolveClip(in staggered, 100f));
    }

    [Fact]
    public void WindupPhaseFlipsTheClipToAttackAndResetsTheFrame()
    {
        ActionStateComponent state = new(ActionState.Attacking, ActionPhase.Windup);
        SpriteAnimationComponent animation = new(AnimationClip.Windup) { FrameIndex = 1, FrameTimer = 0.05f };

        bool changed = SpriteAnimationRules.Advance(ref animation, AnimationClip.Attack, 1f / 60f);

        Assert.True(changed);
        Assert.Equal(AnimationClip.Attack, animation.Clip);
        Assert.Equal(0, animation.FrameIndex);
        Assert.Equal(0f, animation.FrameTimer);
        Assert.Equal(AnimationClip.Windup, SpriteAnimationRules.ResolveClip(in state, 0f));
    }

    [Fact]
    public void IdleLoopsBackToTheFirstFrame()
    {
        SpriteAnimationComponent animation = new(AnimationClip.Idle);
        float frameDuration = 1f / SpriteAnimationRules.IdleFramesPerSecond;

        for (int i = 1; i < SpriteAnimationRules.IdleFrameCount; i++)
        {
            Assert.True(SpriteAnimationRules.Advance(ref animation, AnimationClip.Idle, frameDuration));
            Assert.Equal(i, animation.FrameIndex);
        }

        Assert.True(SpriteAnimationRules.Advance(ref animation, AnimationClip.Idle, frameDuration));
        Assert.Equal(0, animation.FrameIndex);
    }

    [Fact]
    public void AttackStopsOnItsLastFrame()
    {
        SpriteAnimationComponent animation = new(AnimationClip.Attack);
        float frameDuration = 1f / SpriteAnimationRules.AttackFramesPerSecond;

        for (int i = 0; i < SpriteAnimationRules.AttackFrameCount * 3; i++)
        {
            SpriteAnimationRules.Advance(ref animation, AnimationClip.Attack, frameDuration);
        }

        Assert.Equal(SpriteAnimationRules.AttackFrameCount - 1, animation.FrameIndex);
        Assert.Equal(0f, animation.FrameTimer);

        Assert.False(SpriteAnimationRules.Advance(ref animation, AnimationClip.Attack, frameDuration));
        Assert.Equal(SpriteAnimationRules.AttackFrameCount - 1, animation.FrameIndex);
    }

    [Fact]
    public void OneLongFramePassesSeveralFrames()
    {
        SpriteAnimationComponent animation = new(AnimationClip.Attack);
        float frameDuration = 1f / SpriteAnimationRules.AttackFramesPerSecond;

        SpriteAnimationRules.Advance(ref animation, AnimationClip.Attack, frameDuration * 2.5f);

        Assert.Equal(2, animation.FrameIndex);
        Assert.Equal(frameDuration * 0.5f, animation.FrameTimer, precision: 4);
    }

    [Fact]
    public void NegativeAndZeroDeltaTimeLeaveTheFrameAlone()
    {
        SpriteAnimationComponent animation = new(AnimationClip.Walk) { FrameIndex = 2, FrameTimer = 0.02f };

        Assert.False(SpriteAnimationRules.Advance(ref animation, AnimationClip.Walk, 0f));
        Assert.False(SpriteAnimationRules.Advance(ref animation, AnimationClip.Walk, -1f));

        Assert.Equal(2, animation.FrameIndex);
        Assert.Equal(0.02f, animation.FrameTimer, precision: 4);
    }

    [Fact]
    public void EveryClipHasFramesAndPositiveSpeed()
    {
        foreach (AnimationClip clip in Enum.GetValues<AnimationClip>())
        {
            Assert.True(SpriteAnimationRules.GetFrameCount(clip) > 0);
            Assert.True(SpriteAnimationRules.GetFramesPerSecond(clip) > 0f);
        }

        Assert.True(SpriteAnimationRules.IsLooping(AnimationClip.Idle));
        Assert.True(SpriteAnimationRules.IsLooping(AnimationClip.Walk));
        Assert.False(SpriteAnimationRules.IsLooping(AnimationClip.Windup));
        Assert.False(SpriteAnimationRules.IsLooping(AnimationClip.Attack));
        Assert.False(SpriteAnimationRules.IsLooping(AnimationClip.Stagger));
    }

    [Fact]
    public void SystemSwitchesTheClipFromActionStateAndVelocity()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new ActionStateComponent(ActionState.Moving, ActionPhase.None));
        _entities.AddComponent(player, new VelocityComponent(new Vector2(100f, 0f), 100f));
        _entities.AddComponent(player, new SpriteAnimationComponent(AnimationClip.Idle));

        new AnimationSystem(_entities).Update(1f / 60f);

        Assert.True(_entities.TryGetComponent(player, out SpriteAnimationComponent animation));
        Assert.Equal(AnimationClip.Walk, animation.Clip);
    }

    [Fact]
    public void SystemPlaysTheStaggerClipDuringAHitReaction()
    {
        int enemy = _entities.CreateEntity();
        _entities.AddComponent(enemy, new ActionStateComponent(ActionState.Staggered, ActionPhase.None));
        _entities.AddComponent(enemy, new SpriteAnimationComponent(AnimationClip.Attack));

        new AnimationSystem(_entities).Update(1f / 60f);

        _entities.TryGetComponent(enemy, out SpriteAnimationComponent animation);
        Assert.Equal(AnimationClip.Stagger, animation.Clip);
    }

    [Fact]
    public void EntityWithoutActionStateFallsBackToIdle()
    {
        int npc = _entities.CreateEntity();
        _entities.AddComponent(npc, new SpriteAnimationComponent(AnimationClip.Windup) { FrameIndex = 1 });

        new AnimationSystem(_entities).Update(1f / 60f);

        _entities.TryGetComponent(npc, out SpriteAnimationComponent animation);
        Assert.Equal(AnimationClip.Idle, animation.Clip);
        Assert.Equal(0, animation.FrameIndex);
    }

    [Fact]
    public void SystemIgnoresNegativeDeltaTime()
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new ActionStateComponent(ActionState.Idle, ActionPhase.None));
        _entities.AddComponent(entity, new SpriteAnimationComponent(AnimationClip.Idle) { FrameIndex = 3, FrameTimer = 0.01f });

        new AnimationSystem(_entities).Update(-5f);

        _entities.TryGetComponent(entity, out SpriteAnimationComponent animation);
        Assert.Equal(3, animation.FrameIndex);
        Assert.Equal(0.01f, animation.FrameTimer, precision: 4);
    }

    [Fact]
    public void RendererSourceRectangleFollowsTheFrameIndex()
    {
        Rectangle frame = RenderSystem.GetSourceRectangle(384, 64, new Point(64, 64), 2);

        Assert.Equal(new Rectangle(128, 0, 64, 64), frame);
    }

    [Fact]
    public void RendererFallsBackToTheWholeTextureWhenTheSheetIsTooSmall()
    {
        Assert.Equal(new Rectangle(0, 0, 64, 64), RenderSystem.GetSourceRectangle(64, 64, new Point(64, 64), 0));
        Assert.Equal(new Rectangle(0, 0, 64, 64), RenderSystem.GetSourceRectangle(64, 64, new Point(64, 64), 3));
    }

    [Fact]
    public void EnemySpriteSheetUsesSix128CellsAndMapsClips()
    {
        Assert.Equal(768, EnemySpriteSheetRules.SheetWidth);
        Assert.Equal(6, EnemySpriteSheetRules.FrameCount);
        Assert.Equal(new Point(128, 128), RenderSystem.GetTextureFrameSize(768, 128));

        for (int frame = 0; frame < EnemySpriteSheetRules.FrameCount; frame++)
        {
            Rectangle expected = new(frame * 128, 0, 128, 128);
            Assert.Equal(expected, EnemySpriteSheetRules.GetSourceRectangle(frame));
            Assert.Equal(expected, RenderSystem.GetSourceRectangle(768, 128, new Point(128, 128), frame));
        }

        SpriteAnimationComponent animation = new(AnimationClip.Idle);
        Assert.False(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Idle, 1f / 60f));
        Assert.Equal(EnemySpriteSheetRules.IdleFrame, animation.FrameIndex);

        Assert.True(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Walk, 1f / 60f));
        Assert.Equal(EnemySpriteSheetRules.WalkFirstFrame, animation.FrameIndex);

        float walkStep = 1f / EnemySpriteSheetRules.WalkFramesPerSecond;
        Assert.True(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Walk, walkStep));
        Assert.Equal(2, animation.FrameIndex);
        Assert.True(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Walk, walkStep));
        Assert.Equal(3, animation.FrameIndex);
        Assert.True(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Walk, walkStep));
        Assert.Equal(EnemySpriteSheetRules.WalkFirstFrame, animation.FrameIndex);

        Assert.True(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Windup, 1f / 60f));
        Assert.Equal(EnemySpriteSheetRules.WindupFrame, animation.FrameIndex);
        Assert.True(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Attack, 1f / 60f));
        Assert.Equal(EnemySpriteSheetRules.StrikeFrame, animation.FrameIndex);
        Assert.True(EnemySpriteSheetRules.Advance(ref animation, AnimationClip.Stagger, 1f / 60f));
        Assert.Equal(EnemySpriteSheetRules.StaggerFrame, animation.FrameIndex);
    }

    [Fact]
    public void BossSpriteSheetUsesSix256CellsAndMapsClips()
    {
        Assert.Equal(1536, BossSpriteSheetRules.SheetWidth);
        Assert.Equal(6, BossSpriteSheetRules.FrameCount);
        Assert.Equal(new Point(256, 256), RenderSystem.GetTextureFrameSize(1536, 256));

        for (int frame = 0; frame < BossSpriteSheetRules.FrameCount; frame++)
        {
            Rectangle expected = new(frame * 256, 0, 256, 256);
            Assert.Equal(expected, BossSpriteSheetRules.GetSourceRectangle(frame));
            Assert.Equal(expected, RenderSystem.GetSourceRectangle(1536, 256, new Point(256, 256), frame));
        }

        SpriteAnimationComponent animation = new(AnimationClip.Idle);
        Assert.False(BossSpriteSheetRules.Advance(ref animation, AnimationClip.Idle, 1f / 60f));
        Assert.Equal(BossSpriteSheetRules.IdleFrame, animation.FrameIndex);

        Assert.True(BossSpriteSheetRules.Advance(ref animation, AnimationClip.Walk, 1f / 60f));
        Assert.Equal(BossSpriteSheetRules.WalkFirstFrame, animation.FrameIndex);

        float walkStep = 1f / BossSpriteSheetRules.WalkFramesPerSecond;
        Assert.True(BossSpriteSheetRules.Advance(ref animation, AnimationClip.Walk, walkStep));
        Assert.Equal(2, animation.FrameIndex);
        Assert.True(BossSpriteSheetRules.Advance(ref animation, AnimationClip.Walk, walkStep));
        Assert.Equal(BossSpriteSheetRules.WalkFirstFrame, animation.FrameIndex);

        Assert.True(BossSpriteSheetRules.Advance(ref animation, AnimationClip.Windup, 1f / 60f));
        Assert.Equal(BossSpriteSheetRules.WindupFrame, animation.FrameIndex);
        Assert.True(BossSpriteSheetRules.Advance(ref animation, AnimationClip.Attack, 1f / 60f));
        Assert.Equal(BossSpriteSheetRules.StrikeFrame, animation.FrameIndex);
        Assert.True(BossSpriteSheetRules.Advance(ref animation, AnimationClip.Stagger, 1f / 60f));
        Assert.Equal(BossSpriteSheetRules.ExposedFrame, animation.FrameIndex);
    }

    [Fact]
    public void SystemAnimatesEnemyAndBossSheetsWithoutTilt()
    {
        int wolf = _entities.CreateEntity();
        _entities.AddComponent(wolf, new SpriteComponent("enemy_direwolf"));
        _entities.AddComponent(wolf, new VisualTransformComponent("wpn_sword"));
        _entities.AddComponent(wolf, new VelocityComponent(new Vector2(100f, 0f), 100f));
        _entities.AddComponent(wolf, new ActionStateComponent(ActionState.Moving, ActionPhase.None));
        _entities.AddComponent(wolf, new SpriteAnimationComponent(AnimationClip.Idle));

        int boss = _entities.CreateEntity();
        _entities.AddComponent(boss, new SpriteComponent("boss_mire_sovereign"));
        _entities.AddComponent(boss, new VisualTransformComponent("wpn_sword"));
        _entities.AddComponent(boss, new VelocityComponent(new Vector2(100f, 0f), 100f));
        _entities.AddComponent(boss, new ActionStateComponent(ActionState.Moving, ActionPhase.None));
        _entities.AddComponent(boss, new SpriteAnimationComponent(AnimationClip.Idle));

        AnimationSystem system = new(_entities);
        ComponentPool<ActionStateComponent> actions = _entities.GetPool<ActionStateComponent>();
        ComponentPool<SpriteAnimationComponent> animations = _entities.GetPool<SpriteAnimationComponent>();
        ComponentPool<VisualTransformComponent> visuals = _entities.GetPool<VisualTransformComponent>();

        system.Update(1f / 60f);
        Assert.Equal(EnemySpriteSheetRules.WalkFirstFrame, animations.Get(wolf).FrameIndex);
        Assert.Equal(BossSpriteSheetRules.WalkFirstFrame, animations.Get(boss).FrameIndex);
        Assert.Equal(0f, visuals.Get(wolf).RotationRadians);
        Assert.Equal(0f, visuals.Get(boss).RotationRadians);

        actions.Get(wolf).CurrentState = ActionState.Attacking;
        actions.Get(wolf).CurrentPhase = ActionPhase.Windup;
        actions.Get(boss).CurrentState = ActionState.Attacking;
        actions.Get(boss).CurrentPhase = ActionPhase.Windup;
        system.Update(1f / 60f);
        Assert.Equal(EnemySpriteSheetRules.WindupFrame, animations.Get(wolf).FrameIndex);
        Assert.Equal(BossSpriteSheetRules.WindupFrame, animations.Get(boss).FrameIndex);

        actions.Get(wolf).CurrentPhase = ActionPhase.Active;
        actions.Get(boss).CurrentPhase = ActionPhase.Active;
        system.Update(1f / 60f);
        Assert.Equal(EnemySpriteSheetRules.StrikeFrame, animations.Get(wolf).FrameIndex);
        Assert.Equal(BossSpriteSheetRules.StrikeFrame, animations.Get(boss).FrameIndex);

        actions.Get(wolf).CurrentState = ActionState.Staggered;
        actions.Get(boss).CurrentState = ActionState.Staggered;
        system.Update(1f / 60f);
        Assert.Equal(EnemySpriteSheetRules.StaggerFrame, animations.Get(wolf).FrameIndex);
        Assert.Equal(BossSpriteSheetRules.ExposedFrame, animations.Get(boss).FrameIndex);
        Assert.Equal(0f, visuals.Get(wolf).RotationRadians);
        Assert.Equal(0f, visuals.Get(boss).RotationRadians);
    }
}
