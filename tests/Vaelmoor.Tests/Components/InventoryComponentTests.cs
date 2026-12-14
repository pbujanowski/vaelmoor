using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class InventoryComponentTests
{
    [Fact]
    public void DefaultInventoryHasSlotsButStartsEmpty()
    {
        InventoryComponent inventory = new();

        Assert.Equal(InventoryComponent.DefaultMaxSlots, inventory.MaxSlots);
        Assert.Empty(inventory.Items);
        Assert.Equal(inventory.MaxSlots, inventory.Items.Capacity);
    }

    [Fact]
    public void CustomSlotLimitIsKept()
    {
        InventoryComponent inventory = new(4);

        Assert.Equal(4, inventory.MaxSlots);
        Assert.Equal(4, inventory.Items.Capacity);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void SlotLimitCannotGoBelowZero(int maxSlots)
    {
        InventoryComponent inventory = new(maxSlots);

        Assert.Equal(0, inventory.MaxSlots);
        Assert.Empty(inventory.Items);
    }

    [Fact]
    public void SlotKeepsItemAndQuantity()
    {
        InventorySlot slot = new("BeastHide", 3);

        Assert.Equal("BeastHide", slot.ItemId);
        Assert.Equal(3, slot.Quantity);
    }

    [Fact]
    public void NullSlotItemIdBecomesEmpty()
    {
        InventorySlot slot = new(null!, 1);

        Assert.Equal(string.Empty, slot.ItemId);
    }
}
