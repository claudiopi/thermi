using System.Globalization;
using System.Reflection;
using LibreHardwareMonitor.Hardware;
using Thermi.Core.Sensors;

namespace Thermi.Windows.Tests.Sensors.Reading;

/// <summary>LibreHardwareMonitor's devices and sensors as a recording lists them, for the service to read as it reads the library's.</summary>
public static class LibreFakes
{
    /// <summary>The board every fake device hangs from, as the library names it.</summary>
    public const string Board = "Gigabyte B650 GAMING X AX V2";

    /// <summary>The device of <paramref name="sensors"/>, all of one device, listing them in their order.</summary>
    public static IHardware Device(IReadOnlyList<RawSensor> sensors) =>
        Fake<IHardware>(new()
        {
            ["HardwareType"] = Enum.Parse<HardwareType>(sensors[0].HardwareType),
            ["Name"] = sensors[0].Hardware,
            ["Identifier"] = Identifier(SensorMap.DeviceIdOf(sensors[0])),
            ["Sensors"] = sensors.Select(Sensor).ToArray(),
            ["Parent"] = Fake<IHardware>(new() { ["Name"] = Board }),
        });

    public static ISensor Sensor(RawSensor sensor) =>
        Fake<ISensor>(new()
        {
            ["Identifier"] = Identifier(sensor.Id),
            ["SensorType"] = Enum.Parse<SensorType>(sensor.Type),
            ["Name"] = sensor.Name,
            ["Index"] = int.Parse(sensor.Id[(sensor.Id.LastIndexOf('/') + 1)..], CultureInfo.InvariantCulture),
            ["Value"] = (float?)sensor.Value,
        });

    public static T Fake<T>(Dictionary<string, object?> properties)
        where T : class
    {
        var fake = DispatchProxy.Create<T, Properties>();
        ((Properties)(object)fake).Values = properties;
        return fake;
    }

    // The library escapes each part of an id, as a network adapter's braces.
    private static Identifier Identifier(string id) => new([.. id.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString)]);

    // Answers each property it was given and takes any it is set; anything else is a call the service must not make.
    public class Properties : DispatchProxy
    {
        public Dictionary<string, object?> Values { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name switch
            {
                ['g', 'e', 't', '_', .. var name] when Values.TryGetValue(name, out var value) => value,
                ['s', 'e', 't', '_', ..] => null,
                var name => throw new NotSupportedException(name),
            };
    }
}
