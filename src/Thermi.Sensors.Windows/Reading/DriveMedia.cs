using System.Reflection;
using DiskInfoToolkit.Smart;
using LibreHardwareMonitor.Hardware;
using Drive = LibreHardwareMonitor.Hardware.Storage.StorageDevice;
using DriveInfo = DiskInfoToolkit.Devices.StorageDevice;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// What a drive is, as DiskInfoToolkit 2 tells it by the SMART attributes it reads it with: LibreHardwareMonitor 0.9.6 named
/// a drive "ssd" or "hdd" by DiskInfoToolkit 1's own flag, which 2 no longer has, and 0.9.7 names it by how it is attached
/// (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md).
/// </summary>
internal static class DriveMedia
{
    // The library keeps the drive it reads private: its own member is the only way to it.
#pragma warning disable S3011 // A drive's DiskInfoToolkit device is a private field of the library's; a test pins it.
    private static readonly FieldInfo? Info = typeof(Drive).GetField("_storage", BindingFlags.Instance | BindingFlags.NonPublic);
#pragma warning restore S3011

    /// <summary>The profile <paramref name="device"/> is read by, or unknown for no drive of the library's or one not yet read.</summary>
    public static SmartAttributeProfile Of(IHardware device) =>
        device is Drive && Info?.GetValue(device) is DriveInfo info ? info.SmartAttributeProfile : SmartAttributeProfile.Unknown;
}
