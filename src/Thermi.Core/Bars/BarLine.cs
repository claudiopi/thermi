using System.Text;
using Thermi.Core.Agents;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.Core.Bars;

/// <summary>
/// <c>bar</c>'s line, as Waybar's custom module reads it: the overlay's text, a tooltip of a line for each value, and the
/// worst level as the class a bar's style colors, or "stopped" while the sensors are. Text and tooltip are escaped for
/// Pango's markup, which Waybar reads them as, so a label of the person's own never turns into markup.
/// </summary>
public sealed record BarAnswer(string Text, string Tooltip, string Class, string Alt)
{
    public int Schema { get; init; } = AgentSchema.Current;
}

/// <summary>An overlay as it shows now, made one line of text for a status bar, with each value's tooltip and the worst level.</summary>
public sealed record BarLine(string Text, string Tooltip, string Class)
{
    public const string Stopped = "stopped";

    // Two spaces part the pills, as the overlay's gap parts them; one parts what a pill holds.
    private const string PillGap = "  ";

    /// <summary>
    /// The line of <paramref name="overlay"/>, or of the first while there is no such overlay; with the settings' error
    /// after the values while <paramref name="problem"/> says the file is broken. Settings of no overlay, which only a hand
    /// can write, show nothing, as the overlay does.
    /// </summary>
    public static BarLine Of(ThermiConfig config, int overlay, TrayInput input, ConfigProblem? problem)
    {
        if (config.Overlays.Count == 0)
        {
            return new BarLine("", "", ClassOf(Level.Normal));
        }

        var at = overlay < config.Overlays.Count ? overlay : 0;
        var scene = ThermiMark.Overlay(config, at, input);
        var items = scene.WithProblem(problem, input.Texts);
        var style = config.Overlays[at].Style;
        var pills = OverlayLayout.Groups(items, style.Layout, !style.NoLabels).Select(Pill);
        var live = ThermiMark.Live(input);
        var stopped = input.Texts.Of(OverlayText.SensorsStopped);
        var text = string.Join(PillGap, live is null ? pills.Prepend(stopped) : pills);
        var names = Names.OfItems(config, live, input.Texts);
        var tips = items.Select(item => Tip(item, names.GetValueOrDefault(item.Id) ?? item.Label ?? "", input));
        var tooltip = string.Join('\n', live is null ? tips.Prepend(stopped) : tips);
        var level = items.Select(item => item.Level).DefaultIfEmpty(Level.Normal).Max();
        return new BarLine(text, tooltip, live is null ? Stopped : ClassOf(level));
    }

    public string Json() => AgentJson.Write(new BarAnswer(Escaped(Text), Escaped(Tooltip), Class, Class));

    private static string Pill(IReadOnlyList<OverlayItem> pill)
    {
        var words = new StringBuilder();
        foreach (var item in pill)
        {
            words.AppendJoin(' ', new[] { item.Label, item.Value, item.Tag }.Where(word => !string.IsNullOrEmpty(word)));
            words.Append(' ');
        }

        return words.ToString().TrimEnd();
    }

    private static string Tip(OverlayItem item, string name, TrayInput input)
    {
        var value = string.Join(' ', new[] { item.Value, item.Tag }.Where(word => !string.IsNullOrEmpty(word)));
        var named = input.Texts.Format(input.Numbers, OverlayText.NameAndValue, name, value);
        return item.Level switch
        {
            Level.Critical => input.Texts.Format(input.Numbers, TrayText.AtLevel, named, input.Texts.Of(TrayText.Critical)),
            Level.Warning => input.Texts.Format(input.Numbers, TrayText.AtLevel, named, input.Texts.Of(TrayText.Warning)),
            Level.Normal or _ => named,
        };
    }

    private static string ClassOf(Level level) => level switch
    {
        Level.Critical => "critical",
        Level.Warning => "warning",
        Level.Normal or _ => "normal",
    };

    private static string Escaped(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
}
