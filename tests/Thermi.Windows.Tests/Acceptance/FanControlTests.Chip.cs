using LibreHardwareMonitor.Hardware;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// A board's Super I/O chip as LibreHardwareMonitor drives it, for the service's fans to run over: its registers, which
/// outlive each run of the service as the hardware does, and a run's library, whose memory dies with it.
/// </summary>
public sealed partial class FanControlTests
{
    // The library's controller of a Gigabyte board, both kinds by their names, as the way back reads them by reflection.
    private interface IController
    {
        bool Enable(bool enabled);

        void Restore();
    }

    /// <summary>
    /// The chip's registers: each header's mode, its board's own or software's, its duty and its output bit, and a Gigabyte
    /// board's second controller, which may ignore what it is told. Each write is counted, and its thread's name kept.
    /// </summary>
    private sealed class Registers(int headers) : IDisposable
    {
        public const byte Software = 0x7F;

        private const byte Automatic = 0x80;

        private readonly SemaphoreSlim _written = new(0);

        public byte[] Mode { get; } = [.. Enumerable.Repeat(Automatic, headers)];

        public byte[] Pwm { get; } = new byte[headers];

        public bool[] Output { get; } = new bool[headers];

        public int[] Writes { get; } = new int[headers];

        public bool ControllerOn { get; private set; } = true;

        public bool ControllerStuck { get; set; }

        /// <summary>Whether the controller's next read fails, as a read of the board's controller may.</summary>
        public bool ControllerUnread { get; set; }

        public string? Writer { get; private set; }

        public List<string> Order { get; } = [];

        public void Write(int header, byte mode, byte pwm, bool output)
        {
            (Mode[header], Pwm[header], Output[header], Writer) = (mode, pwm, output, Thread.CurrentThread.Name);
            Writes[header]++;
            lock (Order)
            {
                Order.Add($"write {header}");
            }

            _written.Release();
        }

        public bool ReadController(out bool on)
        {
            on = ControllerOn;
            var read = !ControllerUnread;
            ControllerUnread = false;
            return read;
        }

        public void Turn(bool on)
        {
            ControllerOn = ControllerStuck ? ControllerOn : on;
            _written.Release();
        }

        /// <summary>A PC that wakes from sleep finds every header in the board's own mode again, its library none the wiser.</summary>
        public void Wake() => Array.Fill(Mode, Automatic);

        /// <summary>What every header and the controller hold, to compare with what they held before.</summary>
        public string State() => $"{Convert.ToHexString(Mode)} {Convert.ToHexString(Pwm)} {string.Join(',', Output)} {ControllerOn}";

        /// <summary>Waits, bounded, for another thread's writes to make <paramref name="done"/> true.</summary>
        public void Until(Func<bool> done)
        {
            while (!done())
            {
                Assert.True(_written.Wait(TimeSpan.FromSeconds(10)), "Nothing was written for 10 s.");
            }
        }

        public void Dispose() => _written.Dispose();
    }

    /// <summary>
    /// A run's library of the chip, as the pinned LibreHardwareMonitor's IT87XX keeps it, its fields of the same names and
    /// types: a header's first write saves its registers and turns a Gigabyte controller off, and its restore writes them
    /// back, the last one turning the controller back as it found it; the library's close restores every header.
    /// </summary>
    private sealed class SuperIO(Registers chip, IController? controller, string bus)
    {
        private readonly bool _hasExtReg = true;
        private readonly byte[] _initialFanPwmControl = new byte[chip.Mode.Length];
        private readonly byte[] _initialFanPwmControlExt = new byte[chip.Mode.Length];
        private readonly bool[] _initialFanOutputModeEnabled = new bool[Math.Min(3, chip.Mode.Length)];
        private readonly bool[] _restoreDefaultFanPwmControlRequired = new bool[chip.Mode.Length];
        private readonly IController? _gigabyteController = controller;

        public bool Closed { get; private set; }

        /// <summary>Runs <paramref name="then"/> holding the board's bus, or false where another holds it past <paramref name="wait"/>.</summary>
        public static bool Took(string bus, TimeSpan wait, Action then)
        {
            using var mutex = new Mutex(false, bus);
            try
            {
                if (!mutex.WaitOne(wait))
                {
                    return false;
                }
            }
            catch (AbandonedMutexException)
            {
                // Taken all the same.
            }

            try
            {
                then();
            }
            finally
            {
                mutex.ReleaseMutex();
            }

            return true;
        }

        // The library's own wait for the bus is 10 ms, past which it skips the write and says nothing.
        public void SetControl(int index, byte? value) => Took(bus, TimeSpan.FromMilliseconds(10), () => Control(index, value));

        private void Control(int index, byte? value)
        {
            if (value is { } pwm)
            {
                if (!_restoreDefaultFanPwmControlRequired[index])
                {
                    (_initialFanPwmControl[index], _initialFanPwmControlExt[index]) = (chip.Mode[index], chip.Pwm[index]);
                    if (index < _initialFanOutputModeEnabled.Length)
                    {
                        _initialFanOutputModeEnabled[index] = chip.Output[index];
                    }
                }

                _restoreDefaultFanPwmControlRequired[index] = true;
                _gigabyteController?.Enable(false);
                chip.Write(index, Registers.Software, _hasExtReg ? pwm : (byte)(pwm / 2), output: true);
                return;
            }

            if (!_restoreDefaultFanPwmControlRequired[index])
            {
                return;
            }

            var output = index < _initialFanOutputModeEnabled.Length ? _initialFanOutputModeEnabled[index] : chip.Output[index];
            chip.Write(index, _initialFanPwmControl[index], _initialFanPwmControlExt[index], output);
            _restoreDefaultFanPwmControlRequired[index] = false;
            if (_gigabyteController is not null && _restoreDefaultFanPwmControlRequired.All(required => !required))
            {
                _gigabyteController.Restore();
            }
        }

        public void Close()
        {
            Closed = true;
            for (var header = 0; header < chip.Mode.Length; header++)
            {
                SetControl(header, null);
            }
        }
    }

    // As the library's: its first call reads the chip, keeping what it read as the state it found.
    private sealed class IsaBridgeGigabyteController(Registers chip) : IController
    {
        private bool? _enabled;
        private bool? _restoreEnabled;

        public bool Enable(bool enabled)
        {
            if (_enabled is null)
            {
                if (!chip.ReadController(out var on))
                {
                    return false;
                }

                _enabled = on;
                _restoreEnabled ??= _enabled;
            }

            if (_enabled != enabled)
            {
                chip.Turn(enabled);
                _enabled = enabled;
            }

            return true;
        }

        public void Restore()
        {
            if (_restoreEnabled is { } found)
            {
                Enable(found);
            }
        }
    }

    private sealed class EcioPortGigabyteController(Registers chip) : IController
    {
        private bool? _initialState;
        private bool? _current;

        public bool Enable(bool enabled)
        {
            if (_current is null)
            {
                if (!chip.ReadController(out var on))
                {
                    return false;
                }

                _current = on;
                _initialState ??= _current;
            }

            if (_current != enabled)
            {
                chip.Turn(enabled);
                _current = enabled;
            }

            return true;
        }

        public void Restore()
        {
            if (_initialState is { } found)
            {
                Enable(found);
            }
        }
    }

    /// <summary>A header's control as the library's: it writes the chip only when its mode or its duty changes.</summary>
    private sealed class LibraryControl(SuperIO chip, int index) : IControl
    {
        public ControlMode ControlMode { get; private set; } = ControlMode.Undefined;

        public Identifier Identifier => throw new NotSupportedException();

        public float MaxSoftwareValue => 100;

        public float MinSoftwareValue => 0;

        public ISensor Sensor => throw new NotSupportedException();

        public float SoftwareValue { get; private set; }

        public void SetDefault()
        {
            if (ControlMode != ControlMode.Default)
            {
                ControlMode = ControlMode.Default;
                chip.SetControl(index, null);
            }
        }

        public void SetSoftware(float value)
        {
            if (SoftwareValue.CompareTo(value) != 0)
            {
                SoftwareValue = value;
                if (ControlMode == ControlMode.Software)
                {
                    chip.SetControl(index, Byte(value));
                }
            }

            if (ControlMode != ControlMode.Software)
            {
                ControlMode = ControlMode.Software;
                chip.SetControl(index, Byte(value));
            }
        }

        private static byte Byte(float duty) => (byte)(duty * 2.55f);
    }
}
