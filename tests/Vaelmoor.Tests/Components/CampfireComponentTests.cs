using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class CampfireComponentTests
{
    [Fact]
    public void DefaultConstructorUsesTheDefaultRange()
    {
        CampfireComponent campfire = new("CampOfVaelmoor", "CursedWoods");

        Assert.Equal("CampOfVaelmoor", campfire.CampfireId);
        Assert.Equal("CursedWoods", campfire.ZoneId);
        Assert.Equal(CampfireComponent.DefaultInteractRange, campfire.InteractRange);
        Assert.True(campfire.AutoSave);
        Assert.True(campfire.RespawnsZoneEnemies);
    }

    [Fact]
    public void NegativeInteractRangeIsClampedToZero()
    {
        CampfireComponent campfire = new("Camp", "CursedWoods", -10f, autoSave: false, respawnsZoneEnemies: false);

        Assert.Equal(0f, campfire.InteractRange);
        Assert.False(campfire.AutoSave);
        Assert.False(campfire.RespawnsZoneEnemies);
    }

    [Fact]
    public void NullIdsBecomeEmptyStrings()
    {
        CampfireComponent campfire = new(null!, null!);

        Assert.Equal(string.Empty, campfire.CampfireId);
        Assert.Equal(string.Empty, campfire.ZoneId);
    }
}
