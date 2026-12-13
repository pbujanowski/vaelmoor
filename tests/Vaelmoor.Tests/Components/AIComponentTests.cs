using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class AIComponentTests
{
    [Fact]
    public void ConstructorStartsPatrollingWithoutTarget()
    {
        AIComponent ai = new("Beast", new Vector2(10f, 20f), 220f, 42f);

        Assert.Equal("Beast", ai.ArchetypeId);
        Assert.Equal(AIState.Patrol, ai.State);
        Assert.Null(ai.TargetEntityId);
        Assert.Equal(new Vector2(10f, 20f), ai.SpawnOrigin);
        Assert.Equal(220f, ai.AggroRange);
        Assert.Equal(42f, ai.AttackRange);
        Assert.Equal(0f, ai.DecisionTimer);
    }

    [Fact]
    public void NullArchetypeBecomesEmptyString()
    {
        AIComponent ai = new(null!, Vector2.Zero, 10f, 5f);

        Assert.Equal(string.Empty, ai.ArchetypeId);
    }

    [Fact]
    public void DefaultComponentHasNoTargetAndPatrolState()
    {
        AIComponent ai = default;

        Assert.Equal(AIState.Patrol, ai.State);
        Assert.Null(ai.TargetEntityId);
    }

    [Theory]
    [InlineData(AIState.Patrol)]
    [InlineData(AIState.Chase)]
    [InlineData(AIState.Attack)]
    [InlineData(AIState.Return)]
    public void StateAndTargetAreMutable(AIState state)
    {
        AIComponent ai = new("Monster", Vector2.Zero, 100f, 40f)
        {
            State = state,
            TargetEntityId = 7,
        };

        Assert.Equal(state, ai.State);
        Assert.Equal(7, ai.TargetEntityId);
    }
}
