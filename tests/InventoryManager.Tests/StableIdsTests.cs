using InventoryManager.Core.Domain;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Built-in ids are part of the on-disk contract: they must survive an
/// application rename so existing databases keep their seeded types and fields.
/// These golden values were read from a database created by the original build.
/// </summary>
public sealed class StableIdsTests
{
    [Fact]
    public void BuiltInIdsKeepTheirFrozenOnDiskValues()
    {
        Assert.Equal(
            Guid.Parse("CEDFE003-DD73-F6BB-DA14-0942C34AC5FD"),
            StableIds.Create("container-type", "Household"));
        Assert.Equal(
            Guid.Parse("FCA5BE52-E78B-DABB-F3E2-AB769F988E7B"),
            StableIds.Create("container-type", "Box"));
        Assert.Equal(
            Guid.Parse("8EC2DF43-05A9-AF26-9B07-8D4BFFB170DF"),
            StableIds.Create("item-type", "Canned Food"));
        Assert.Equal(
            Guid.Parse("0DED6BCD-8F66-BB66-D297-6C1B3CDBD14E"),
            StableIds.Create("item-type", "Dry Goods"));
        Assert.Equal(
            StableIds.Create("container-type", "Household"),
            BuiltInTypes.HouseholdContainerTypeId);
    }
}
