using Microsoft.Xna.Framework;
using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.UI;

namespace Vaelmoor.Systems;

/// <summary>
/// Drives the light camp routines of NPCs that have an <see cref="NpcRoutineComponent"/> (T15.4).
/// Each NPC works at its home station facing <see cref="NpcRoutineComponent.DefaultWorkFacing"/>, then walks to
/// <see cref="NpcRoutineComponent.SecondaryPosition"/> and back. When the player comes within
/// <see cref="PlayerInterruptRange"/> or talks to the NPC, the routine pauses and the NPC turns toward the player.
/// Writes only component pools and moves through the shared collision pass, so it allocates nothing per frame.
/// </summary>
public sealed class NpcRoutineSystem : ISystem
{
    /// <summary>Distance in pixels at which an approaching player pauses the routine and turns the NPC.</summary>
    public const float PlayerInterruptRange = 96f;

    /// <summary>Distance in pixels at which a walk waypoint counts as reached.</summary>
    public const float ArrivalTolerance = 4f;

    private const float DefaultWalkSpeed = 42f;
    private const float DefaultPauseDuration = 5f;

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly ComponentPool<VelocityComponent> _velocities;
    private readonly ComponentPool<NpcRoutineComponent> _routines;
    private readonly ComponentPool<NPCComponent> _npcs;
    private readonly ComponentPool<FactionComponent> _factions;
    private readonly ComponentPool<StatsComponent> _stats;
    private readonly DialogueOverlay? _dialogue;

    public NpcRoutineSystem(EntityManager entities, DialogueOverlay? dialogue = null)
    {
        ArgumentNullException.ThrowIfNull(entities);

        _transforms = entities.GetPool<TransformComponent>();
        _velocities = entities.GetPool<VelocityComponent>();
        _routines = entities.GetPool<NpcRoutineComponent>();
        _npcs = entities.GetPool<NPCComponent>();
        _factions = entities.GetPool<FactionComponent>();
        _stats = entities.GetPool<StatsComponent>();
        _dialogue = dialogue;
    }

    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);
        ReadOnlySpan<int> routines = _routines.Entities;

        for (int i = 0; i < routines.Length; i++)
        {
            int entity = routines[i];

            if (!_transforms.Contains(entity))
            {
                continue;
            }

            ref TransformComponent transform = ref _transforms.Get(entity);
            ref NpcRoutineComponent routine = ref _routines.Get(entity);
            Vector2 position = transform.Position;

            bool dialogueOpen = IsTalkingTo(entity);
            bool playerNear = TryFindNearestPlayer(position, out Vector2 playerPosition, out Vector2 toPlayer, out float distanceSquared);

            if (playerNear && (distanceSquared <= PlayerInterruptRange * PlayerInterruptRange || dialogueOpen))
            {
                Stop(entity);
                Face(ref transform, toPlayer);
                continue;
            }

            if (routine.IsWorking)
            {
                Stop(entity);
                Face(ref transform, routine.DefaultWorkFacing);
                routine.StateTimer += step;

                if (routine.StateTimer >= PauseDurationOf(in routine))
                {
                    routine.StateTimer = 0f;
                    routine.IsWorking = false;
                    routine.IsWalkingToSecondary = true;
                }

                continue;
            }

            Vector2 target = routine.IsWalkingToSecondary ? routine.SecondaryPosition : routine.HomePosition;
            Vector2 toTarget = target - position;
            float targetDistanceSquared = toTarget.LengthSquared();

            if (targetDistanceSquared <= ArrivalTolerance * ArrivalTolerance)
            {
                routine.StateTimer = 0f;

                if (routine.IsWalkingToSecondary)
                {
                    routine.IsWalkingToSecondary = false;
                }
                else
                {
                    routine.IsWalkingToSecondary = false;
                    routine.IsWorking = true;
                    Stop(entity);
                    Face(ref transform, routine.DefaultWorkFacing);
                }

                continue;
            }

            Vector2 direction = Vector2.Normalize(toTarget);
            Face(ref transform, direction);
            Move(entity, direction * WalkSpeedOf(in routine));
        }
    }

    private bool IsTalkingTo(int entity)
    {
        if (_dialogue is null || !_dialogue.IsVisible || !_npcs.TryGet(entity, out NPCComponent npc))
        {
            return false;
        }

        return string.Equals(_dialogue.NpcId, npc.NpcId, StringComparison.OrdinalIgnoreCase);
    }

    private bool TryFindNearestPlayer(
        Vector2 position,
        out Vector2 playerPosition,
        out Vector2 toPlayer,
        out float distanceSquared)
    {
        playerPosition = default;
        toPlayer = default;
        distanceSquared = float.MaxValue;

        ReadOnlySpan<int> candidates = _factions.Entities;
        bool found = false;

        for (int i = 0; i < candidates.Length; i++)
        {
            int candidate = candidates[i];

            if (_factions.Get(candidate).Faction != Faction.Player
                || !_transforms.Contains(candidate)
                || IsDead(candidate))
            {
                continue;
            }

            Vector2 candidatePosition = _transforms.Get(candidate).Position;
            Vector2 delta = candidatePosition - position;
            float squared = delta.LengthSquared();

            if (squared >= distanceSquared)
            {
                continue;
            }

            distanceSquared = squared;
            playerPosition = candidatePosition;
            toPlayer = delta;
            found = true;
        }

        return found;
    }

    private bool IsDead(int entity)
    {
        return _stats.TryGet(entity, out StatsComponent stats) && stats.CurrentHealth <= 0f;
    }

    private static float PauseDurationOf(in NpcRoutineComponent routine)
    {
        return routine.PauseDuration > 0f ? routine.PauseDuration : DefaultPauseDuration;
    }

    private static float WalkSpeedOf(in NpcRoutineComponent routine)
    {
        return routine.WalkSpeed > 0f ? routine.WalkSpeed : DefaultWalkSpeed;
    }

    private static void Face(ref TransformComponent transform, Vector2 direction)
    {
        if (direction.LengthSquared() > 0f)
        {
            transform.FacingDirection = Vector2.Normalize(direction);
        }
    }

    private void Move(int entity, Vector2 velocity)
    {
        if (_velocities.Contains(entity))
        {
            _velocities.Get(entity).Velocity = velocity;
        }
    }

    private void Stop(int entity)
    {
        Move(entity, Vector2.Zero);
    }
}
