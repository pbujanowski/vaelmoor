using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class WorldDropComponentTests
{
    [Fact]
    public void ConstructorUsesDefaultPickupRadiusAndFreshBobTimer()
    {
        WorldDropComponent drop = new("BeastHide", 2);

        Assert.Equal("BeastHide", drop.ItemId);
        Assert.Equal(2, drop.Quantity);
        Assert.Equal(WorldDropComponent.DefaultPickupRadius, drop.PickupRadius);
        Assert.Equal(0f, drop.BobTimer);
    }

    [Fact]
    public void ConstructorKeepsExplicitPickupRadiusAndBobTimer()
    {
        WorldDropComponent drop = new("WolfFang", 1, 48f, 1.5f);

        Assert.Equal(48f, drop.PickupRadius);
        Assert.Equal(1.5f, drop.BobTimer);
    }

    [Fact]
    public void NullItemIdBecomesEmpty()
    {
        WorldDropComponent drop = new(null!, 1);

        Assert.Equal(string.Empty, drop.ItemId);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-100)]
    public void NegativeQuantityIsClampedToZero(int quantity)
    {
        WorldDropComponent drop = new("BanditCoin", quantity);

        Assert.Equal(0, drop.Quantity);
    }

    [Fact]
    public void NegativeRadiusAndBobTimerAreClampedToZero()
    {
        WorldDropComponent drop = new("BanditCoin", 1, -12f, -3f);

        Assert.Equal(0f, drop.PickupRadius);
        Assert.Equal(0f, drop.BobTimer);
    }

    [Fact]
    public void DefaultPickupRadiusIsPositiveAndInteractRangeIsWider()
    {
        Assert.True(WorldDropComponent.DefaultPickupRadius > 0f);
        Assert.True(WorldDropComponent.InteractRadiusMultiplier > 1f);
    }
}
