using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class EquipmentComponentTests
{
    [Fact]
    public void NewEquipmentStartsWithEverySlotFree()
    {
        EquipmentComponent equipment = new();

        Assert.Equal(string.Empty, equipment.MainHandItemId);
        Assert.Equal(string.Empty, equipment.OffHandItemId);
        Assert.Equal(string.Empty, equipment.ArmorItemId);
    }

    [Fact]
    public void SlotsKeepAssignedItemIds()
    {
        EquipmentComponent equipment = new()
        {
            MainHandItemId = "VanguardSword",
            OffHandItemId = "IronShield",
            ArmorItemId = "VanguardCuirass",
        };

        Assert.Equal("VanguardSword", equipment.MainHandItemId);
        Assert.Equal("IronShield", equipment.OffHandItemId);
        Assert.Equal("VanguardCuirass", equipment.ArmorItemId);
    }
}
