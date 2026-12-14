using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class NPCComponentTests
{
    [Fact]
    public void ConstructorUsesDefaultInteractRange()
    {
        NPCComponent npc = new("Warden", "npc.warden.name", "HuntTheDireWolves");

        Assert.Equal("Warden", npc.NpcId);
        Assert.Equal("npc.warden.name", npc.NameKey);
        Assert.Equal("HuntTheDireWolves", npc.QuestId);
        Assert.Equal(NPCComponent.DefaultInteractRange, npc.InteractRange);
    }

    [Fact]
    public void ConstructorKeepsExplicitInteractRange()
    {
        NPCComponent npc = new("Warden", "npc.warden.name", "HuntTheDireWolves", 120f);

        Assert.Equal(120f, npc.InteractRange);
    }

    [Fact]
    public void NullStringsBecomeEmpty()
    {
        NPCComponent npc = new(null!, null!, null!);

        Assert.Equal(string.Empty, npc.NpcId);
        Assert.Equal(string.Empty, npc.NameKey);
        Assert.Equal(string.Empty, npc.QuestId);
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(-100f)]
    public void NegativeInteractRangeIsClampedToZero(float range)
    {
        NPCComponent npc = new("Warden", "npc.warden.name", string.Empty, range);

        Assert.Equal(0f, npc.InteractRange);
    }

    [Fact]
    public void DefaultInteractRangeIsPositive()
    {
        Assert.True(NPCComponent.DefaultInteractRange > 0f);
    }
}
