using System.Text.Json;
using System.Text.Json.Nodes;
using Thermi.Core.Fans;

namespace Thermi.Tests.Fans;

/// <summary>What the fan service keeps in <c>fans.json</c> across its runs, and what a held mark writes back on Linux.</summary>
public sealed class FansFileTests
{
    private const string Control = "/lpc/nct6798d/0/control/1";

    private static readonly CalibratedFan Calibration = new(Control, "/lpc/nct6798d/0/fan/1") { Start = 25, Version = CalibratedFan.CurrentVersion };

    [Fact]
    public void KeepsItsMarksUntilTheirOwnWayOff()
    {
        // The first run's mark stays until a give-back; a stall's mark until a new calibration; a pump's until a new calibration.
        var file = FansFile.Read(new FansFile().Calibrated(Calibration, CalibrationOutcome.Paired)
            .Held(Control, new FanMark("first boot"))
            .Held(Control, new FanMark("crashed run"))
            .Stalled(Control)
            .Pump(Control)
            .Write())!;
        var fan = file.Find(Control)!;
        var again = file.GivenBack(Control).Held(Control, new FanMark("next run")).Calibrated(Calibration, CalibrationOutcome.Paired).Find(Control)!;

        Assert.Equal(("first boot", true, true), (fan.Held!.Boot, fan.Stalled, fan.Calibration!.Pump));
        Assert.Equal(("next run", false, false), (again.Held!.Boot, again.Stalled, again.Calibration!.Pump));
        Assert.True(file.Calibrated(Calibration, CalibrationOutcome.Stalled).Find(Control)!.Stalled);

        // What LibreHardwareMonitor saved at the first write stays in the mark, never a later run's, nor on a fan never held;
        // another fan's choice changes none of it.
        var saved = new Dictionary<string, JsonElement> { ["first"] = JsonSerializer.SerializeToElement(1) };
        var kept = file.Saved(Control, saved).Saved(Control, new Dictionary<string, JsonElement>()).Saved("other", saved)
            .Chose("other", new FanChoice { Mode = FanMode.Fixed, Duty = 60 });
        Assert.Equal(
            (true, true, 60),
            (ReferenceEquals(saved, kept.Find(Control)!.Held!.Saved), kept.Find("other")!.Held is null, kept.Find("other")!.Choice.Duty));

        // A calibration and a choice read again are the same ones, and only they, which a stall's mark and a taken fan are
        // kept against.
        var calibrated = FansFile.Read(new FansFile().Calibrated(Calibration, CalibrationOutcome.Paired).Write())!.Find(Control)!.Calibration!;
        var none = JsonSerializer.Deserialize<CalibratedFan>("null");
        Assert.Equal((true, false, false), (Calibration.Equals(calibrated), Calibration.Equals(calibrated with { Start = 30 }), Calibration.Equals(none)));
        Assert.Single(new HashSet<CalibratedFan> { Calibration, calibrated });
        var curve = new FanChoice { Mode = FanMode.Curve, Points = [new(40, 30), new(80, 100)], Sources = [Control] };
        var choice = JsonSerializer.Deserialize<FanChoice>(JsonSerializer.Serialize(curve));
        var other = choice! with { Sources = ["other"] };
        Assert.Equal((true, false, 1), (curve.Equals(choice), curve.Equals(other), new HashSet<FanChoice> { curve, choice }.Count));
        var fixedDuty = new FanChoice { Mode = FanMode.Fixed, Duty = 50 };
        var fixedAgain = JsonSerializer.Deserialize<FanChoice>(JsonSerializer.Serialize(fixedDuty))!;
        var noChoice = JsonSerializer.Deserialize<FanChoice>("null");
        Assert.Equal((false, false, false, 2), (curve.Equals(noChoice), fixedDuty.Equals(fixedAgain with { Duty = 60 }), fixedDuty.Equals(curve),
            new HashSet<FanChoice> { fixedDuty, fixedAgain, curve }.Count));

        // What a later version wrote is kept; a broken or oversized file is no file.
        var later = JsonNode.Parse(FansFile.Read(
            """
            {"version":2,"fans":[{"control":"c","later":{"a":1},"calibration":{"control":"c","fan":null,"version":1,"later":2}}],"later":true}
            """)!.Write())!;
        Assert.Equal((true, 1, 2), ((bool)later["later"]!, (int)later["fans"]![0]!["later"]!["a"]!, (int)later["fans"]![0]!["calibration"]!["later"]!));
        Assert.Null(FansFile.Read("""{"fans":"""));

        // A calibration from before one held every other fan still and stopped for a fan program is asked again, as are two
        // that paired the same fan, which would show two rows of one name and speed; their choices stay.
        var it = "/lpc/it8689e/0/";
        var trusted = FansFile.Read(new FansFile()
            .Calibrated(new CalibratedFan($"{it}control/0", $"{it}fan/4"), CalibrationOutcome.Paired)
            .Calibrated(Calibration with { Control = $"{it}control/2", Fan = $"{it}fan/0" }, CalibrationOutcome.Paired)
            .Calibrated(Calibration with { Control = $"{it}control/3", Fan = $"{it}fan/0" }, CalibrationOutcome.Paired)
            .Calibrated(Calibration with { Control = $"{it}control/4", Fan = null }, CalibrationOutcome.NoFanFollows)
            .Calibrated(Calibration with { Control = $"{it}control/1", Fan = $"{it}fan/1" }, CalibrationOutcome.Paired)
            .Chose($"{it}control/2", new FanChoice { Mode = FanMode.Quiet })
            .Write())!;
        Assert.Equal(
            [null, null, null, "none", $"{it}fan/1"],
            new[] { 0, 2, 3, 4, 1 }.Select(header => trusted.Find($"{it}control/{header}")!.Calibration is { } kept ? kept.Fan ?? "none" : null));
        Assert.Equal(FanMode.Quiet, trusted.Find($"{it}control/2")!.Choice.Mode);
        Assert.Null(FansFile.Read(new string(' ', FansFile.MaxLength + 1)));

        // Beside fans.json, the switch an administrator writes is on only at 1, and a calibration's number reads 0 until one
        // was asked, whatever else either holds.
        Assert.Equal((true, false, false, 3, 0), (FanSwitch.IsOn(1), FanSwitch.IsOn(2), FanSwitch.IsOn("1"), FanSwitch.Number(3), FanSwitch.Number("3")));

        // The fans' answer reads back as it was written.
        var view = new FanView(true) { Fans = [new FanViewFan(Control, "Fan #2") { State = FanState.Held, Stalled = true, Floor = 35 }], Program = "fan2go" };
        Assert.Equal((view.Fans[0], view.Program), FanView.Read(view.Write()) is { } read ? (read.Fans[0], read.Program) : default);
        Assert.Null(FanView.Read("{"));
    }

    [Fact]
    public void WritesBackOnlyWhatKeepsTheFanCool()
    {
        // Against a floor of 35 %: an automatic mode, a manual 50 %, a manual 20 %, amdgpu's manual 20 %, and full speed.
        FoundMode[] found =
        [
            new("platform/nct6775.656", "nct6798", 2, 5, 0), new("platform/nct6775.656", "nct6798", 2, 1, 128),
            new("platform/nct6775.656", "nct6798", 2, 1, 51), new("0000:03:00.0", "amdgpu", 1, 1, 51), new("platform/it87.2608", "it8689", 1, 0, 0),
        ];

        FoundWrite[] written = [new(5, null), new(1, 128), new(1, 255), new(2, null), new(1, 255)];

        Assert.Equal(written, found.Select(mode => mode.WriteBack(35)));
    }
}
