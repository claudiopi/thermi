using System.Text.Json;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.Core;
using Thermi.Core.Settings;
using Thermi.MacOS.Overlay;

namespace Thermi.MacOS.Hotkeys;

/// <summary>
/// The four hotkeys of the settings, held through Carbon's hot keys each time they change, and what each does when pressed,
/// as on Windows (<see cref="HotkeyPresses"/>), with no permission asked. One another program holds is refused, as is one
/// of a key no Mac has: thermi logs it, and under <c>--trace</c> says <c>hotkey-refused</c> with its role as the settings
/// name it. On AppKit's main thread.
/// </summary>
internal sealed partial class MacHotkeys(OverlayParts parts, TraceEvents trace) : IDisposable
{
    // What Carbon is never asked: a combination of a key no Mac's keyboard has.
    private const int NoKey = -1;

    private readonly List<IntPtr> _held = [];
    private HotkeysConfig? _tried;
    private bool _taken;

    public void Update(ThermiConfig config)
    {
        if (_taken && config.Hotkeys == _tried)
        {
            return;
        }

        (_tried, _taken) = (config.Hotkeys, true);
        Let();
        foreach (var role in Core.Hotkeys.Roles)
        {
            if (Core.Hotkeys.Of(config.Hotkeys, role) is not { } written)
            {
                continue;
            }

            var (status, hotKey) = Core.Hotkeys.Parse(written) is { } hotkey && MacKeys.CodeOf(hotkey.Key) is { } code
                ? CarbonKeys.Hold(code, MacKeys.ModifiersOf(hotkey.Modifiers), exclusive: true, () => parts.Post(() => Pressed(role)))
                : (NoKey, IntPtr.Zero);
            if (hotKey != IntPtr.Zero)
            {
                _held.Add(hotKey);
                continue;
            }

            Refused(parts.Log, role, written, status);
            trace.Write(TraceEvents.HotkeyRefused, JsonNamingPolicy.CamelCase.ConvertName(role.ToString()));
        }
    }

    public void Dispose() => Let();

    private void Let()
    {
        _held.ForEach(CarbonKeys.Let);
        _held.Clear();
    }

    private void Pressed(HotkeyRole role)
    {
        Heard(parts.Log, role);
        HotkeyPresses.Pressed(role, parts.Settings, parts.Visibility, parts.History);
        parts.RequestPaint();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The hotkey {Role}, {Combination}, is not thermi's: Carbon answered {Status}")]
    private static partial void Refused(ILogger logger, HotkeyRole role, string combination, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "The hotkey {Role} was pressed")]
    private static partial void Heard(ILogger logger, HotkeyRole role);
}
