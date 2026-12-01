using CommandCenter.Core.Protocol;
using LibreHardwareMonitor.Hardware;

namespace CommandCenter.Sensors;

/// <summary>
/// LibreHardwareMonitor üzerinden CPU/GPU/depolama sensörleri. Yönetici yetkisi + PawnIO sürücüsü yoksa
/// sıcaklıklar <c>null</c> kalır, yük ve saat değerleri yine okunur.
/// </summary>
public sealed class HardwareSensors : IDisposable
{
    private readonly Computer _computer;
    private readonly Lock _gate = new();

    public HardwareSensors()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = false,
            IsMemoryEnabled = false,
            IsNetworkEnabled = false,
            IsControllerEnabled = false,
        };
        _computer.Open();
    }

    public sealed record Reading(CpuMetrics? Cpu, IReadOnlyList<GpuMetrics> Gpus, IReadOnlyList<StorageReading> Storage, string? CpuName);

    public Reading Read()
    {
        lock (_gate)
        {
            CpuMetrics? cpu = null;
            string? cpuName = null;
            var gpus = new List<GpuMetrics>();
            var storage = new List<StorageReading>();
            var gpuIndex = 0;

            foreach (var hw in _computer.Hardware)
            {
                hw.Update();
                foreach (var sub in hw.SubHardware) sub.Update();
                var sensors = hw.Sensors.Concat(hw.SubHardware.SelectMany(s => s.Sensors)).ToList();

                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu when cpu is null:
                        cpuName = hw.Name;
                        cpu = ReadCpu(sensors);
                        break;
                    case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel:
                        gpus.Add(ReadGpu($"gpu{gpuIndex++}", hw.Name, sensors));
                        break;
                    case HardwareType.Storage:
                        storage.Add(new StorageReading(hw.Name, hw.Identifier.ToString(),
                            First(sensors, SensorType.Temperature, "Temperature", "Composite Temperature", null)));
                        break;
                }
            }
            return new Reading(cpu, gpus, storage, cpuName);
        }
    }

    private static CpuMetrics ReadCpu(List<ISensor> s)
    {
        var coreLoads = s.Where(x => x.SensorType == SensorType.Load && x.Name.StartsWith("CPU Core #", StringComparison.Ordinal)
                                     && !x.Name.Contains("Thread", StringComparison.Ordinal))
                         .OrderBy(x => x.Index).Select(x => Round(x.Value)).ToList();
        if (coreLoads.Count == 0)
            coreLoads = s.Where(x => x.SensorType == SensorType.Load && x.Name.StartsWith("CPU Core #", StringComparison.Ordinal))
                         .OrderBy(x => x.Index).Select(x => Round(x.Value)).ToList();

        var clocks = s.Where(x => x.SensorType == SensorType.Clock && x.Name.StartsWith("Core #", StringComparison.Ordinal) && x.Value > 0)
                      .Select(x => (double)x.Value!.Value).ToList();

        return new CpuMetrics
        {
            Load = First(s, SensorType.Load, "CPU Total"),
            Temp = First(s, SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core Max", "Core Average", "CPU Cores", null),
            ClockMhz = clocks.Count > 0 ? Math.Round(clocks.Average()) : null,
            PowerW = First(s, SensorType.Power, "Package", "CPU Package", null),
            Cores = coreLoads,
        };
    }

    private static GpuMetrics ReadGpu(string id, string name, List<ISensor> s) => new()
    {
        Id = id,
        Name = name,
        Load = First(s, SensorType.Load, "GPU Core", "D3D 3D", null),
        Temp = First(s, SensorType.Temperature, "GPU Core", "GPU Hot Spot", null),
        VramUsedMb = First(s, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"),
        VramTotalMb = First(s, SensorType.SmallData, "GPU Memory Total"),
        PowerW = First(s, SensorType.Power, "GPU Package", "GPU Power", null),
        FanPct = First(s, SensorType.Control, "GPU Fan", null),
    };

    /// <summary>Adlara göre ilk eşleşen sensör; son öğe <c>null</c> ise bu türdeki ilk sensöre düşer.</summary>
    private static double? First(List<ISensor> s, SensorType type, params string?[] names)
    {
        foreach (var n in names)
        {
            var hit = n is null
                ? s.FirstOrDefault(x => x.SensorType == type && x.Value is not null)
                : s.FirstOrDefault(x => x.SensorType == type && x.Name == n && x.Value is not null);
            if (hit is not null)
            {
                // Sürücü/yetki yokken bazı sensörler 0 döner; 0 °C ve 0 W "okunamadı" sayılır.
                if (type is SensorType.Temperature or SensorType.Power && hit.Value <= 0) continue;
                return Round(hit.Value);
            }
        }
        return null;
    }

    private static double? Round(float? v) => v is null || float.IsNaN(v.Value) ? null : Math.Round(v.Value, 1);

    public void Dispose() { lock (_gate) _computer.Close(); }
}
