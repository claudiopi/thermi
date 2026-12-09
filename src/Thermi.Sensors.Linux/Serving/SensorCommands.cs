using System.CommandLine;
using System.CommandLine.Parsing;
using Thermi.Core;

namespace Thermi.Sensors.Linux.Serving;

internal interface ISensorRequest;

/// <summary>
/// Serve readings: as systemd's service, on the socket systemd hands it, or with <c>--console</c> in a terminal, on a socket
/// of its own in the user's runtime folder; with <c>--root</c>, from a recorded tree in place of the kernel's files.
/// </summary>
internal sealed record SensorServe(bool Console, string? Root) : ISensorRequest;

/// <summary>
/// <c>--dump &lt;file&gt;</c>, one snapshot, or with <c>--seconds &lt;n&gt;</c> a series of one a second; with
/// <c>--tree &lt;folder&gt;</c>, the files the kernel answered with too, for tests to replay; either from <c>--root</c>.
/// </summary>
internal sealed record SensorRecord(string? Dump, string? Tree, int Seconds, string? Root) : ISensorRequest;

/// <summary><c>--frames &lt;file&gt; --seconds &lt;n&gt;</c>: each present thermi's Vulkan layer tells for a while, as ids and times.</summary>
internal sealed record SensorFrames(string File, int Seconds) : ISensorRequest;

/// <summary><c>--help</c> or <c>--version</c>, which System.CommandLine answers itself.</summary>
internal sealed record SensorBuiltIn(ParseResult Parsed) : ISensorRequest;

/// <summary>
/// <c>--give-back</c>, the unit's stop: every fan a run held goes back as it was found, from the marks alone; with
/// <c>--root</c>, on a recorded tree.
/// </summary>
internal sealed record SensorGiveBack(string? Root) : ISensorRequest;

/// <summary><c>fans on</c>, <c>fans off</c> or <c>fans calibrate</c>, as root, which polkit's action runs.</summary>
internal sealed record SensorFans(string Verb) : ISensorRequest;

/// <summary><c>updates on</c>, <c>off</c>, <c>beta</c> or <c>stable</c>, as root, which polkit's action runs.</summary>
internal sealed record SensorUpdates(string Verb) : ISensorRequest;

/// <summary><c>thermi-sensors</c>' command line on Linux, parsed before the sensors are opened.</summary>
internal static class SensorCommands
{
    private static readonly string[] FanVerbs = ["on", "off", "calibrate"];

    private static readonly string[] UpdatesVerbs = ["on", "off", "beta", "stable"];

    /// <summary>The request, or null with <paramref name="errors"/> saying why the arguments make no sense.</summary>
    public static ISensorRequest? Parse(IReadOnlyList<string> args, out IReadOnlyList<string> errors)
    {
        if (args is ["fans", ..])
        {
            var fans = args is [_, var verb] && FanVerbs.Contains(verb, StringComparer.Ordinal) ? new SensorFans(verb) : null;
            errors = fans is null ? ["fans takes one of on, off or calibrate, and nothing else."] : [];
            return fans;
        }

        if (args is ["updates", ..])
        {
            var updates = args is [_, var verb] && UpdatesVerbs.Contains(verb, StringComparer.Ordinal) ? new SensorUpdates(verb) : null;
            errors = updates is null ? ["updates takes one of on, off, beta or stable, and nothing else."] : [];
            return updates;
        }

        var options = new Options();
        var command = new RootCommand("thermi-sensors: the service that reads the sensors for thermi.")
        {
            options.Console, options.Dump, options.Tree, options.Frames, options.Seconds, options.Root, options.GiveBack,
        };
        command.Validators.Add(options.Validate);
        var parsed = command.Parse(args);
        errors = [.. parsed.Errors.Select(error => error.Message)];
        return errors.Count > 0 ? null : parsed.Action is not null ? new SensorBuiltIn(parsed) : options.Request(parsed);
    }

    private sealed class Options
    {
        public Option<bool> Console { get; } = new("--console") { Description = "Serves readings in this terminal, on a socket of your own." };

        public Option<string> Dump { get; } = new("--dump") { Description = "Saves what the sensors read now to a file, for a bug report or test data." };

        public Option<string> Tree { get; } = new("--tree") { Description = "Saves the files under /sys and /proc the sensors read, for tests to replay." };

        public Option<string> Frames { get; } = new("--frames")
        {
            Description = "Records each present thermi's Vulkan layer tells, with the service stopped, for --seconds.",
        };

        public Option<int?> Seconds { get; } = new("--seconds")
        {
            Description = "With --dump or --tree, records a series of one snapshot a second; with --frames, how long it records.",
            CustomParser = SecondsOf,
        };

        public Option<string> Root { get; } = new("--root") { Description = "Reads a tree --tree saved in place of the kernel's files." };

        public Option<bool> GiveBack { get; } = new("--give-back")
        {
            Description = "Gives every fan a run of the service held back as it was found, as the service's unit does once it stops.",
        };

        public void Validate(CommandResult result)
        {
            if (result.GetResult(GiveBack) is not null
                && new Option[] { Console, Dump, Tree, Frames, Seconds }.Any(option => result.GetResult(option) is not null))
            {
                result.AddError("--give-back goes alone, or with --root.");
            }

            var records = result.GetResult(Dump) is not null || result.GetResult(Tree) is not null;
            var frames = result.GetResult(Frames) is not null;
            if (result.GetResult(Seconds) is not null && !records && !frames)
            {
                result.AddError("--seconds needs --dump, --tree or --frames.");
            }

            if (frames && (result.GetResult(Seconds) is null || records || result.GetResult(Console) is not null || result.GetResult(Root) is not null))
            {
                result.AddError("--frames needs --seconds, and goes alone.");
            }

            if (result.GetResult(Console) is not null && records)
            {
                result.AddError("--console goes without --dump and --tree.");
            }
        }

        // --root alone serves a tree as systemd's service, as the tests' unit runs it.
        public ISensorRequest Request(ParseResult parsed) =>
            parsed.GetValue(GiveBack) ? new SensorGiveBack(parsed.GetValue(Root))
            : parsed.GetValue(Frames) is { } frames ? new SensorFrames(frames, parsed.GetValue(Seconds)!.Value)
            : parsed.GetValue(Dump) is not null || parsed.GetValue(Tree) is not null
                ? new SensorRecord(parsed.GetValue(Dump), parsed.GetValue(Tree), parsed.GetValue(Seconds) ?? 1, parsed.GetValue(Root))
                : new SensorServe(parsed.GetValue(Console), parsed.GetValue(Root));

        private static int? SecondsOf(ArgumentResult result)
        {
            var seconds = WholeNumber.Parse(result.Tokens.SingleOrDefault()?.Value, 1, int.MaxValue);
            if (seconds is null)
            {
                result.AddError(WholeNumber.Expected("--seconds", 1));
            }

            return seconds;
        }
    }
}
