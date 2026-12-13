using Vaelmoor.Components;
using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class FactionComponentTests
{
    [Theory]
    [InlineData(Faction.Player, Faction.HostileBeast, true)]
    [InlineData(Faction.Player, Faction.HostileBandit, true)]
    [InlineData(Faction.Player, Faction.HostileMonster, true)]
    [InlineData(Faction.HostileBeast, Faction.HostileBandit, true)]
    [InlineData(Faction.HostileBandit, Faction.HostileMonster, true)]
    [InlineData(Faction.HostileMonster, Faction.HostileBeast, true)]
    [InlineData(Faction.Player, Faction.Player, false)]
    [InlineData(Faction.HostileBeast, Faction.HostileBeast, false)]
    [InlineData(Faction.Player, Faction.NeutralNPC, false)]
    [InlineData(Faction.NeutralNPC, Faction.Player, false)]
    [InlineData(Faction.NeutralNPC, Faction.NeutralNPC, false)]
    public void HostilityMatrixIsMutualExceptForNeutralNpcs(Faction self, Faction other, bool hostile)
    {
        FactionComponent component = new(self);

        Assert.Equal(hostile, component.IsHostileTo(other));
        Assert.Equal(hostile, FactionComponent.IsHostile(self, other));
    }

    [Fact]
    public void IsHostileToComponentUsesItsFaction()
    {
        FactionComponent player = new(Faction.Player);
        FactionComponent beast = new(Faction.HostileBeast);
        FactionComponent npc = new(Faction.NeutralNPC);

        Assert.True(player.IsHostileTo(beast));
        Assert.True(beast.IsHostileTo(player));
        Assert.False(player.IsHostileTo(npc));
    }

    [Fact]
    public void EntitiesAreAwareByDefaultAndCanBeMarkedUnaware()
    {
        Assert.False(new FactionComponent(Faction.HostileBeast).IsUnaware);
        Assert.True(new FactionComponent(Faction.HostileBeast, isUnaware: true).IsUnaware);
    }
}
