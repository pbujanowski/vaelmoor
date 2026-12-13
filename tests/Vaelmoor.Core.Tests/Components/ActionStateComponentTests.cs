using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Core.Tests.Components;

public sealed class ActionStateComponentTests
{
    [Fact]
    public void DefaultsToIdleWithoutAction()
    {
        ActionStateComponent state = default;

        Assert.Equal(ActionState.Idle, state.CurrentState);
        Assert.Equal(ActionPhase.None, state.CurrentPhase);
        Assert.Equal(0f, state.PhaseTimer);
        Assert.Equal(0f, state.WindupDuration);
        Assert.Equal(0f, state.ActiveDuration);
        Assert.Equal(0f, state.RecoveryDuration);
        Assert.False(state.HasHitThisSwing);
        Assert.Null(state.BufferedAction);
        Assert.Equal(0f, state.BufferTimer);
    }

    [Fact]
    public void PhaseConstructorStoresThePhaseAndStartsIdle()
    {
        ActionStateComponent state = new(ActionPhase.Windup);

        Assert.Equal(ActionState.Idle, state.CurrentState);
        Assert.Equal(ActionPhase.Windup, state.CurrentPhase);
        Assert.Equal(0f, state.PhaseTimer);
    }

    [Fact]
    public void StateConstructorStoresBothValues()
    {
        ActionStateComponent state = new(ActionState.Staggered, ActionPhase.None);

        Assert.Equal(ActionState.Staggered, state.CurrentState);
        Assert.Equal(ActionPhase.None, state.CurrentPhase);
    }

    [Fact]
    public void BufferedActionCanHoldAnAttackOrDodge()
    {
        ActionStateComponent state = default;

        state.BufferedAction = ActionState.Attacking;
        Assert.Equal(ActionState.Attacking, state.BufferedAction);

        state.BufferedAction = ActionState.Dodging;
        Assert.Equal(ActionState.Dodging, state.BufferedAction);
    }

    [Fact]
    public void HasHitThisSwingStartsFalse()
    {
        ActionStateComponent state = new(ActionPhase.Active);

        Assert.False(state.HasHitThisSwing);
    }
}
