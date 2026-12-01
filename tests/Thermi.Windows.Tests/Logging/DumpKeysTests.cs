extern alias sensors;

using Microsoft.Win32;
using sensors::Thermi.Sensors.Windows.Install;

namespace Thermi.Windows.Tests.Logging;

/// <summary>Windows Error Reporting's local dumps of the service, written under a key of the test's own in place of the machine's.</summary>
public sealed class DumpKeysTests : IDisposable
{
    private readonly string _parent = @"Software\thermi-tests\dump-keys-" + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_parent, throwOnMissingSubKey: false);

    // A mini dump, the three newest, in the folder the setup checked, by its full path, until the keys are taken off whole.
    [Fact]
    public void TheKeysKeepThreeMiniDumpsInTheFolderChecked()
    {
        using var hive = Registry.CurrentUser.CreateSubKey(_parent);
        var folder = Path.Combine(Path.GetTempPath(), "thermi", "dumps");

        WindowsSetup.DumpsIn(hive, folder);
        using (var key = hive.OpenSubKey(WindowsSetup.DumpsKey)!)
        {
            Assert.Equal(
                (folder, RegistryValueKind.String, 1, 3),
                (key.GetValue("DumpFolder"), key.GetValueKind("DumpFolder"), key.GetValue("DumpType"), key.GetValue("DumpCount")));
        }

        WindowsSetup.DumpsIn(hive, null);
        Assert.Null(hive.OpenSubKey(WindowsSetup.DumpsKey));
    }
}
