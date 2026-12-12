using System.Runtime.InteropServices;
using Thermi.Core.Sensors;

namespace Thermi.Core.Fans;

/// <summary>What the rules keep between steps: each temperature and speed as they follow it, each fan's track, and the parts.</summary>
public sealed partial class FanRules
{
    private void Read(Snapshot? snapshot, long now)
    {
        if (snapshot is not null)
        {
            _snapshot = snapshot;
            var read = SensorMap.Named(snapshot)
                .Where(named => named.Sensor.Type is nameof(SensorKind.Temperature) or nameof(SensorKind.Fan))
                .ToDictionary(named => named.Id, named => SensorMap.ReadingOf(named.Sensor)?.Usable, StringComparer.Ordinal);
            foreach (var id in _readings.Keys.Union(read.Keys, StringComparer.Ordinal).ToList())
            {
                TrackedOf(id).Read(read.GetValueOrDefault(id), now);
            }

            _parts = Parts.Of(snapshot, now);
        }
        else if (_parts.ReadAt is { } at && Since(at, now) > Stale)
        {
            foreach (var reading in _readings.Values)
            {
                reading.Read(null, now);
            }
        }

        _parts = _parts.With(Value);
    }

    private Tracked TrackedOf(string id)
    {
        ref var reading = ref CollectionsMarshal.GetValueRefOrAddDefault(_readings, id, out _);
        reading ??= new Tracked();
        return reading;
    }

    // A temperature or a speed as the rules follow it, since when it has read: a rise at once, a fall only once it has dropped
    // 2 °C past where it rose to; and whether it has stopped reading since the rules began, which one not read yet has not.
    private sealed class Tracked
    {
        public long? Since { get; private set; }

        public bool Lapsed { get; private set; }

        public double? Value { get; private set; }

        public void Read(double? value, long now)
        {
            if (value is not { } read)
            {
                Lapsed |= Since is not null;
                (Since, Value) = (null, null);
                return;
            }

            Since ??= now;
            Value = Value is { } held && read < held && read > held - Hysteresis ? held : read;
        }
    }

    private sealed class Track
    {
        public double? Duty { get; set; }

        /// <summary>The duty set the tick before <see cref="Duty"/>, which a driver answering a tick late still reads back.</summary>
        public double? Before { get; set; }

        public double SetDuty { get; set; }

        public long SetAt { get; set; }

        public long? SeenAt { get; set; }

        public long? CheckingSince { get; set; }

        public FanState? Lost { get; set; }

        /// <summary>Whether the rules have held it at its target since the service started, so a fall from its duty is slow.</summary>
        public bool Ruled { get; set; }

        public bool Stalled { get; set; }

        public CalibratedFan? StalledWith { get; set; }

        public FanChoice? TakenFrom { get; set; }

        public string? TakenRead { get; set; }

        /// <summary>The duty the board ran it at as thermi first took it, or 10 points over the one its fan stopped at.</summary>
        public double? BoardDuty { get; set; }

        public Watch? Watch { get; set; }

        /// <summary>Caught by a watch: its way back is 100 % from then on.</summary>
        public bool NoWayBack { get; set; }
    }

    // A give-back watched: since when, and the duty and the CPU's temperature first read after it.
    private sealed class Watch(long since)
    {
        public long Since { get; } = since;

        public double? Duty { get; set; }

        public double? Cpu { get; set; }
    }

    // The parts' sensors in the newest snapshot, read when it came, and their temperatures as the rules follow them: the
    // CPU's own, or the board's reading of it where that reads nothing.
    private sealed record Parts(
        PartSensor? CpuSensor, PartSensor? BoardCpuSensor, IReadOnlyList<PartSensor> Gpus, IReadOnlyList<PartSensor> BoardSensors, long? ReadAt)
    {
        public static Parts None { get; } = new(null, null, [], [], null);

        public double? Cpu { get; private init; }

        public double CpuLimit => (CpuSensor ?? BoardCpuSensor)?.Limit ?? PartLimits.Default;

        /// <summary>The CPU's and the GPUs' temperatures that read, each with its limit, which every held fan's ramp takes.</summary>
        public IReadOnlyList<(double Value, double Limit)> Ramped { get; private init; } = [];

        public IReadOnlyList<(double Value, double Limit)> Board { get; private init; } = [];

        public static Parts Of(Snapshot snapshot, long now) =>
            new(PartLimits.Cpu(snapshot), PartLimits.BoardCpu(snapshot), [.. PartLimits.Gpus(snapshot)], [.. PartLimits.Board(snapshot)], now);

        public Parts With(Func<string, double?> value)
        {
            var cpu = (CpuSensor is { } own ? value(own.Id) : null) ?? (BoardCpuSensor is { } board ? value(board.Id) : null);
            List<(double, double)> Valued(IEnumerable<PartSensor> parts)
            {
                return
                [
                    .. parts.Select(part => (Value: value(part.Id), part.Limit))
                        .Where(part => part.Value is not null)
                        .Select(part => (part.Value!.Value, part.Limit)),
                ];
            }

            return this with
            {
                Cpu = cpu,
                Ramped = [.. Valued(Gpus).Prepend((cpu ?? double.NegativeInfinity, CpuLimit))],
                Board = Valued(BoardSensors),
            };
        }
    }
}
