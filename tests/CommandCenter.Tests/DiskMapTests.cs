using CommandCenter.Sensors;

namespace CommandCenter.Tests;

public class DiskMapTests
{
    // Gerçek bir PC'deki durum: 6 fiziksel disk, LibreHardwareMonitor sırası sürücü harflerinden farklı.
    private static readonly StorageReading[] Storage =
    [
        new("Samsung SSD 860 QVO 1TB", "/ssd/0", 34),
        new("KIOXIA-EXCERIA G2 SSD", "/nvme/1", 51),
        new("ADATA SX8100NP", "/nvme/2", 38),
        new("Samsung SSD 990 EVO Plus 2TB", "/nvme/3", 48),
        new("WDC WD40NDZW-11BCSS1", "/hdd/4", null),
        new("SanDisk Extreme 55AE", "/ssd/5", 40),
    ];

    [Theory]
    [InlineData(1, "KIOXIA-EXCERIA G2 SSD", 51.0)]
    [InlineData(2, "ADATA SX8100NP", 38.0)]
    [InlineData(0, "Samsung SSD 860 QVO 1TB", 34.0)]
    [InlineData(3, "Samsung SSD 990 EVO", 48.0)]       // USB kutusu kısa ad bildirir; içerme ile eşleşir
    [InlineData(5, "SanDisk Extreme 55AE", 40.0)]
    public void MatchesByModel(int disk, string model, double expected) =>
        Assert.Equal(expected, DiskMap.Match(new(disk, model), Storage)?.Temp);

    [Fact]
    public void UnknownModelGivesNothingRatherThanWrongDisk() =>
        Assert.Null(DiskMap.Match(new(4, "WD Elements 2620"), Storage));

    [Fact]
    public void SameModelTwiceUsesDiskNumber()
    {
        StorageReading[] twins = [new("ADATA SX8100NP", "/nvme/0", 30), new("ADATA SX8100NP", "/nvme/1", 45)];
        Assert.Equal(45.0, DiskMap.Match(new(1, "ADATA SX8100NP"), twins)?.Temp);
    }

    [Fact]
    public void SingleDiskAlwaysMatches() =>
        Assert.Equal(42.0, DiskMap.Match(new(null, null), [new StorageReading("Any", "/nvme/0", 42)])?.Temp);
}
