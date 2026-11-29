using System.Xml.Linq;
using Thermi.Core.Install;

namespace Thermi.Tests.Acceptance;

/// <summary>Spec 009, R6 to R9: the MSIs' own pages, and the box on the first that brings the driver.</summary>
public sealed class InstallerPagesTests
{
    private static readonly string Folder = Path.Combine(TestFiles.Root, "src", "Thermi.Installer");

    private static readonly string[] Sources = ["Package.wxs", "Pages.wxs"];

    // The pages the install shows, in its order: the first page alone on a first install, the progress, then how it ended.
    private static readonly (string?, string?, string?)[] ShownPages =
    [
        ("ThermiFirstDlg", "After CostFinalize", "NOT Installed"), ("ThermiProgressDlg", "Before ExecuteAction", null),
        ("ThermiLastDlg", "OnExit success", null), ("ThermiCancelledDlg", "OnExit cancel", null), ("ThermiFailedDlg", "OnExit error", null),
    ];

    // The machine MSI opens on thermi's page, its box checked, hidden once the driver's uninstall key is there or on an
    // upgrade, and with the anti-cheat line still shown in a sensors-only install, which brings the driver anyway. Only that
    // page's Install sets ADDDRIVER, from the box as it shows, and clears it otherwise, so an install with no UI leaves it
    // as its command line has it; the driver comes in a commit action, only once the install succeeded, so a Cancel leaves
    // none. The per-user MSI opens on the same page with no box and no shield. No license page shows, every page stands on
    // thermi's pictures, the progress on its banner and the others on the mark large, and no text names the driver's
    // product: its uninstall key alone does.
    [Fact]
    public void TheInstallerOffersTheDriverChecked()
    {
        var machine = Kept("perMachine");
        var user = Kept("perUser");
        var box = Elements(machine, "Control").Single(control => (string?)control.Attribute("Type") == "CheckBox");
        var property = (string?)box.Attribute("Property");
        var checkedValue = (string?)Elements(machine, "Property").Single(each => Id(each) == property).Attribute("Value");
        var search = Elements(machine, "Property").Single(each => Id(each) == "DRIVERFOUND").Elements().Single();
        var note = Elements(machine, "Control").Single(control => Id(control) == "DriverNote");
        var shown = $"{property} = 1 AND NOT DRIVERFOUND AND NOT WIX_UPGRADE_DETECTED";

        Assert.Equal(
            ("ThermiFirstDlg", "1", "DRIVERFOUND OR WIX_UPGRADE_DETECTED OR SENSORSONLY = 1", "DRIVERFOUND OR WIX_UPGRADE_DETECTED"),
            (Id(box.Parent!), checkedValue, (string?)box.Attribute("HideCondition"), (string?)note.Attribute("HideCondition")));
        Assert.Equal(
            ("HKLM", DriverVersion.UninstallKey, "DisplayVersion", "always64"),
            ((string?)search.Attribute("Root"), (string?)search.Attribute("Key"), (string?)search.Attribute("Name"), (string?)search.Attribute("Bitness")));
        Assert.Equal((string?)box.Attribute("CheckBoxValue"), checkedValue);
        Assert.Equal([("Install", "1", shown), ("Install", "{}", $"NOT ({shown})")], DriverSetBy(machine));
        var driver = Elements(machine, "Custom").Single(custom => (string?)custom.Attribute("Action") == "InstallDriver");
        var commits = Elements(machine, "CustomAction").Single(action => Id(action) == "InstallDriver");
        Assert.Equal(("InstallFinalize", "commit"), ((string?)driver.Attribute("Before"), (string?)commits.Attribute("Execute")));
        Assert.Empty(DriverSetBy(user));
        Assert.DoesNotContain(Elements(user, "Control"), control => (string?)control.Attribute("Type") == "CheckBox");
        Assert.Equal(("yes", "no"), (Shield(machine), Shield(user)));
        Assert.Equal(ShownPages, Shown(machine));
        Assert.Equal(ShownPages, Shown(user));
        Assert.Equal(
            [
                ("ThermiFirstDlg", "WixUI_Bmp_Dialog"), ("ThermiProgressDlg", "WixUI_Bmp_Banner"), ("ThermiLastDlg", "WixUI_Bmp_Dialog"),
                ("ThermiCancelledDlg", "WixUI_Bmp_Dialog"), ("ThermiFailedDlg", "WixUI_Bmp_Dialog"),
            ],
            Elements(machine, "Dialog").Select(dialog => (Id(dialog), Picture(dialog))));
        Assert.Equal(
            [("WixUIBannerBmp", true), ("WixUIDialogBmp", true)],
            Elements(machine, "WixVariable").Select(picture => (Id(picture), File.Exists(Path.Combine(Folder, Bitmap(picture))))));
        Assert.Equal([DriverVersion.UninstallKey], Sources.SelectMany(Texts).Where(text => text.Contains("PawnIO", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(Sources.SelectMany(Texts), text => text.Contains("WinRing0", StringComparison.OrdinalIgnoreCase));
    }

    private static List<(string?, string?, string?)> Shown(List<XNode> kept) =>
        [.. Elements(kept, "Show").Where(show => show.Parent?.Name.LocalName == "InstallUISequence").Select(show => (
            (string?)show.Attribute("Dialog"),
            new[] { "After", "Before", "OnExit" }.Select(when => show.Attribute(when) is { } at ? $"{when} {at.Value}" : null).Single(when => when is not null),
            (string?)show.Attribute("Condition")))];

    // Where anything sets ADDDRIVER: the control whose event does, with the value and its condition, or the element that
    // does otherwise.
    private static List<(string?, string?, string?)> DriverSetBy(List<XNode> kept) =>
        [.. kept.OfType<XElement>().Where(element => element.Name.LocalName switch
        {
            "Publish" or "CustomAction" => (string?)element.Attribute("Property") == InstallForEveryone.DriverProperty,
            "SetProperty" => Id(element) == InstallForEveryone.DriverProperty,
            "Property" => Id(element) == InstallForEveryone.DriverProperty && element.Attribute("Value") is not null,
            _ => false,
        }).Select(element => element.Name.LocalName == "Publish"
            ? (Id(element.Parent!), (string?)element.Attribute("Value"), (string?)element.Attribute("Condition"))
            : (Id(element), (string?)element.Attribute("Value"), "always"))];

    private static string? Shield(List<XNode> kept)
    {
        var shield = (string?)Elements(kept, "Control").Single(control => Id(control) == "Install").Attribute("ElevationShield");
        return shield == "$(var.Shield)"
            ? kept.OfType<XProcessingInstruction>()
                .Single(each => each.Target == "define" && each.Data.TrimStart().StartsWith("Shield", StringComparison.Ordinal)).Data.Split('"')[1]
            : shield;
    }

    // The picture a page stands on, its first bitmap's.
    private static string? Picture(XElement dialog) =>
        (string?)dialog.Elements().First(control => (string?)control.Attribute("Type") == "Bitmap").Attribute("Text");

    private static string Bitmap(XElement variable) =>
        ((string?)variable.Attribute("Value") ?? "").Replace("$(sys.SOURCEFILEDIR)", "", StringComparison.Ordinal);

    // Every attribute's value of a source, whichever scope keeps it, and none of the comments, which no one installing reads.
    private static IEnumerable<string> Texts(string source) =>
        XDocument.Load(Path.Combine(Folder, source)).Descendants().SelectMany(element => element.Attributes()).Select(attribute => attribute.Value);

    // What the preprocessor keeps of both sources for one scope, as every <?if?> in them asks for the scope.
    private static List<XNode> Kept(string scope)
    {
        var kept = new List<XNode>();
        foreach (var source in Sources)
        {
            var open = new Stack<bool>();
            foreach (var node in XDocument.Load(Path.Combine(Folder, source)).DescendantNodes())
            {
                if (node is XProcessingInstruction { Target: "if" or "else" or "endif" } test)
                {
                    Step(open, test, scope);
                }
                else if (open.All(on => on))
                {
                    kept.Add(node);
                }
            }
        }

        return kept;
    }

    private static void Step(Stack<bool> open, XProcessingInstruction test, string scope)
    {
        switch (test.Target)
        {
            case "if":
                open.Push(test.Data.Contains($"\"{scope}\"", StringComparison.Ordinal));
                break;
            case "else":
                open.Push(!open.Pop());
                break;
            default:
                open.Pop();
                break;
        }
    }

    private static IEnumerable<XElement> Elements(List<XNode> kept, string name) =>
        kept.OfType<XElement>().Where(element => element.Name.LocalName == name);

    private static string? Id(XElement element) => (string?)element.Attribute("Id");
}
