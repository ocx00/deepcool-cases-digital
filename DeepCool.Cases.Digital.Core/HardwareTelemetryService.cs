using LibreHardwareMonitor.Hardware;

namespace DeepCool.Cases.Digital.Core;

public sealed class HardwareTelemetryService : IDisposable
{
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true
    };

    private bool _opened;

    public void Open()
    {
        if (_opened)
        {
            return;
        }

        _computer.Open();
        _opened = true;
    }

    public TelemetrySnapshot ReadCpu()
    {
        IHardware? cpu = FindHardware(HardwareType.Cpu);
        return cpu is null
            ? new TelemetrySnapshot(0, 0, 0, 0)
            : ReadHardware(
                cpu,
                ["CPU Total"],
                ["CPU Package", "Core (Tctl/Tdie)", "Tctl/Tdie", "Tdie"],
                ["CPU Package", "Package"],
                ["Core #1", "Core"]);
    }

    public TelemetrySnapshot ReadGpu()
    {
        IHardware? gpu = SelectPreferredGpu();

        return gpu is null
            ? new TelemetrySnapshot(0, 0, 0, 0)
            : ReadHardware(
                gpu,
                ["GPU Core", "D3D 3D"],
                ["GPU Core", "GPU Hot Spot"],
                ["GPU Package", "GPU Power", "GPU Core"],
                ["GPU Core"]);
    }

    public IReadOnlyList<IHardware> ListGpus()
    {
        return _computer.Hardware
            .Where(static hardware =>
                hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .ToList();
    }

    public IHardware? SelectPreferredGpu()
    {
        return _computer.Hardware
            .Where(static hardware =>
                hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .OrderByDescending(GetGpuPriority)
            .FirstOrDefault();
    }

    private static int GetGpuPriority(IHardware gpu)
    {
        bool isIntegrated = IsIntegratedGpu(gpu);
        int tierScore = isIntegrated ? 0 : 100;
        int vendorScore = gpu.HardwareType switch
        {
            HardwareType.GpuNvidia => 30,
            HardwareType.GpuAmd => 20,
            HardwareType.GpuIntel => 10,
            _ => 0
        };

        return tierScore + vendorScore;
    }

    private static bool IsIntegratedGpu(IHardware gpu)
    {
        string name = gpu.Name ?? string.Empty;

        if (gpu.HardwareType == HardwareType.GpuNvidia)
        {
            return false;
        }

        if (gpu.HardwareType == HardwareType.GpuIntel)
        {
            bool isDiscreteArc = name.Contains("Arc A", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Arc B", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Arc Pro", StringComparison.OrdinalIgnoreCase);
            return !isDiscreteArc;
        }

        if (gpu.HardwareType == HardwareType.GpuAmd)
        {
            bool isDiscreteAmd = name.Contains("RX ", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon PRO", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon R9", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon R7", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon R5", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon HD", StringComparison.OrdinalIgnoreCase)
                || name.Contains("FirePro", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Instinct", StringComparison.OrdinalIgnoreCase);

            if (isDiscreteAmd)
            {
                return false;
            }

            return name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase)
                || name.Equals("AMD Radeon Graphics", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon Graphics", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Vega", StringComparison.OrdinalIgnoreCase)
                || name.Contains("780M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("760M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("680M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("880M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("890M", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    public void Dispose()
    {
        _computer.Close();
    }

    private IHardware? FindHardware(HardwareType type)
    {
        return _computer.Hardware.FirstOrDefault(hardware => hardware.HardwareType == type);
    }

    private static TelemetrySnapshot ReadHardware(
        IHardware hardware,
        IReadOnlyList<string> loadNames,
        IReadOnlyList<string> temperatureNames,
        IReadOnlyList<string> powerNames,
        IReadOnlyList<string> clockNames)
    {
        hardware.Update();

        SensorValue sensors = new(hardware.Sensors);

        float temperature = sensors.FindAny(SensorType.Temperature, temperatureNames)
            ?? sensors.First(SensorType.Temperature)
            ?? 0;

        float load = sensors.FindAny(SensorType.Load, loadNames)
            ?? sensors.First(SensorType.Load)
            ?? 0;

        float power = sensors.FindAny(SensorType.Power, powerNames)
            ?? sensors.First(SensorType.Power)
            ?? 0;

        float clock = sensors.FindAny(SensorType.Clock, clockNames)
            ?? sensors.First(SensorType.Clock)
            ?? 0;

        return new TelemetrySnapshot(
            ClampUShort(power),
            temperature,
            ClampByte(load),
            ClampUShort(clock));
    }

    private static ushort ClampUShort(float value)
    {
        if (float.IsNaN(value) || value <= 0)
        {
            return 0;
        }

        return (ushort)Math.Clamp((int)MathF.Round(value), 0, ushort.MaxValue);
    }

    private static byte ClampByte(float value)
    {
        if (float.IsNaN(value) || value <= 0)
        {
            return 0;
        }

        return (byte)Math.Clamp((int)MathF.Round(value), 0, 100);
    }

    private readonly struct SensorValue
    {
        private readonly IReadOnlyList<ISensor> _sensors;

        public SensorValue(IReadOnlyList<ISensor> sensors)
        {
            _sensors = sensors;
        }

        public float? Find(SensorType type, string name)
        {
            return _sensors
                .Where(sensor => sensor.SensorType == type && sensor.Value.HasValue)
                .FirstOrDefault(sensor => sensor.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                ?.Value;
        }

        public float? FindAny(SensorType type, IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                float? match = Find(type, name);
                if (match.HasValue)
                {
                    return match;
                }
            }

            return null;
        }

        public float? First(SensorType type)
        {
            return _sensors
                .FirstOrDefault(sensor => sensor.SensorType == type && sensor.Value.HasValue)
                ?.Value;
        }
    }
}
