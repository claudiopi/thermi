using System.Globalization;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using static Thermi.Tests.Acceptance.Edited;

namespace Thermi.Tests.Acceptance;

public sealed partial class OverlayEditTests
{
    // A fan of the board's with a pill label of its own, "opt", in a pill past the others, as a person adds one, set to
    // start a pill of its own, as the person's file had it.
    private static ThermiConfig Opt => WithOverlay(One, 0, o => o with
    {
        Items = [.. o.Items, new ItemConfig { Id = "opt", Sensor = "/lpc/it8689e/0/fan/4", Label = "opt", Own = true }],
    });

    // The GPU's pill between two of the CPU's dragged off, which leaves the second CPU pill a start of its own.
    private static ThermiConfig Split =>
        Done(OverlayEdits.DragOff(Done(ItemEdits.Move(One, Metrics.GpuLoad.Id, 2)), Metrics.GpuLoad.Id, new Position(400, 300)));

    // The window lists the pills the overlay labels, in every layout, and a join or a split leaves every pill a start of
    // its own: a file joined by hand with its single bar over GPU, CPU and RAM; the GPU pill between two of the CPU's
    // dragged off; an overlay of the RAM merged after the RAM's pill; an item lifted off its pill, before it or within it,
    // or off the second of two CPU pills, which stays apart; and the CPU fan's pill set apart, or an item lifted off the
    // other CPU pill, dropped within a pill of their label, which they join, but not within one of another. A row of a label
    // of its own dropped in the list within a pill joins it, taking its label, and between two pills keeps its own; a pill
    // relabeled as the pills beside it joins them, as that row moved within the CPU's pill, the CPU's after it apart, as a
    // drop left it before it took the pill's label, but named as it was stays apart; and the first item of a pill set
    // apart, dropped within its own pill, leaves the pill apart. Where it starts, the edit, then the first overlay's pills after it as
    // each one's label and its items' count.
    [Theory] // Rows: each layout of the joined file and each join or split its steps state, three of them fixes' bugs
    [InlineData("joined", "", "GPU:2 CPU:4 RAM:1")]
    [InlineData("joined pills", "", "GPU:2 CPU:3 CPU:1 RAM:1")]
    [InlineData("joined each", "", "GPU:1 GPU:1 CPU:1 CPU:1 CPU:1 CPU:1 RAM:1")]
    [InlineData("between", "drag gpu.load 400 300", "CPU:2 CPU:2 RAM:1")]
    [InlineData("ram", "merge 1 0", "CPU:4 GPU:1 RAM:1 RAM:1")]
    [InlineData("one", "desk 0 hold500+value:cpu.load 400 300 0 cpu.temperature", "CPU:1 CPU:3 GPU:1 RAM:1")]
    [InlineData("split", "desk 0 hold500+value:cpu.load 400 300", "CPU:2 CPU:1 RAM:1")]
    [InlineData("split", "desk 0 hold500+value:cpu.load 400 300 0 - in", "CPU:2 CPU:2 RAM:1")]
    [InlineData("apart", "desk 0 hold500+fan.cpu 400 300 0 cpu.load in:cpu.temperature", "CPU:4 GPU:1 RAM:1")]
    [InlineData("apart", "desk 0 hold500+fan.cpu 400 300 0 gpu.load in:gpu.load", "CPU:3 CPU:1 GPU:1 RAM:1")]
    [InlineData("split", "desk 0 hold500+value:cpu.load 400 300 0 fan.cpu in:cpu.temperature", "CPU:3 CPU:1 RAM:1")]
    [InlineData("opt", "drop opt 0 cpu.load", "CPU:5 GPU:1 RAM:1")]
    [InlineData("opt", "drop opt 0 gpu.load", "CPU:4 opt:1 GPU:1 RAM:1")]
    [InlineData("optsplit", "label opt CPU", "CPU:5 GPU:1 RAM:1")]
    [InlineData("apart", "label cpu.temperature CPU", "CPU:1 CPU:3 GPU:1 RAM:1")]
    [InlineData("apart", "drop cpu.temperature 0 cpu.power", "CPU:1 CPU:3 GPU:1 RAM:1")]
    public void TheWindowListsThePillsTheOverlayLabels(string start, string edit, string expected)
    {
        var joined = ThermiConfigJson.Read(TestFiles.Config("joined.json")).Config;
        var before = start.Split(' ') switch
        {
            ["joined", var layout] =>
                WithOverlay(joined, 0, overlay => overlay with { Style = overlay.Style with { Layout = Enum.Parse<PillLayout>(layout, true) } }),
            ["joined"] => joined,
            ["between"] => Done(ItemEdits.Move(One, Metrics.GpuLoad.Id, 2)),
            ["one"] => One,
            ["apart"] => FanApart,
            ["split"] => Split,
            ["opt"] => Opt,
            ["optsplit"] => Done(ItemEdits.SetOwn(Done(ItemEdits.Move(Opt, "opt", 2)), Metrics.CpuLoad.Id, own: true)),
            _ => WithOverlay(Two, 1, overlay => overlay with { Items = [new ItemConfig { Id = "ram2", Metric = Metrics.RamUsed.Id }] }),
        };

        var after = edit.Length == 0 ? before : Done(Edit(before, edit.Split(' ')));
        var runs = OverlayLayout.Runs(after.Overlays[0], Texts.English);
        var drawn = OverlayLayout.Build(after.Overlays[0], TrayTextTests.Quiet, CultureInfo.InvariantCulture, Texts.English, window: WindowSight.Open);

        Assert.Equal(expected, string.Join(' ', runs.Select(run => $"{run.Label}:{run.Last - run.First + 1}")));
        Assert.Equal(runs.Select(run => run.Label), drawn.Select(item => item.Label).OfType<string>());
    }
}
