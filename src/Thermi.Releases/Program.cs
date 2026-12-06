using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Thermi.Core.Updates;

namespace Thermi.Releases;

/// <summary>
/// <c>thermi-releases</c>: the owner's levers on the update channels, each writing the channel's next signed manifest into
/// a channels folder, and <c>serve</c>, which answers that folder on this PC. The private key comes from <c>--key</c>, a PEM
/// file, or the <c>THERMI_UPDATES_KEY</c> variable holding the PEM itself, as the release workflow gives it. The two public
/// keys, which open each channel's signed history, come from <c>--trust</c>, a folder with <c>release.pub.pem</c> and
/// <c>backup.pub.pem</c>, or the <c>THERMI_UPDATES_RELEASE_PUB</c> and <c>THERMI_UPDATES_BACKUP_PUB</c> variables.
/// </summary>
internal static class Program
{
    private static readonly Option<DirectoryInfo> Folder = new("--folder") { Description = "The channels folder.", Required = true };
    private static readonly Option<FileInfo?> Key = new("--key") { Description = "The private key's PEM; else THERMI_UPDATES_KEY." };
    private static readonly Option<string> Channel = new("--channel") { Description = "stable or beta.", DefaultValueFactory = _ => Manifest.Stable };
    private static readonly Option<int> Rollout = new("--rollout") { Description = "The percentage of PCs that take it.", DefaultValueFactory = _ => 100 };
    private static readonly Option<bool> Urgent = new("--urgent") { Description = "Switches without waiting for a quiet moment." };
    private static readonly Option<DirectoryInfo?> Tap = new("--tap") { Description = "thermi's Homebrew tap, whose cask follows stable's Mac app." };
    private static readonly Option<DirectoryInfo?> Trust = new("--trust")
    {
        Description = "The folder with release.pub.pem and backup.pub.pem; else THERMI_UPDATES_RELEASE_PUB and THERMI_UPDATES_BACKUP_PUB.",
    };

    private static int Main(string[] args) => Root().Parse(args).Invoke();

    internal static RootCommand Root()
    {
        var root = new RootCommand("thermi-releases: the levers on thermi's update channels (docs/adr/0008-updates.md).");
        root.Subcommands.Add(Keys());
        root.Subcommands.Add(Publish());
        root.Subcommands.Add(Promote());
        root.Subcommands.Add(Lever("rollback", "Withdraws the channel's version and offers the one before it.", Levers.RollBack));
        root.Subcommands.Add(Lever("disable", "Keeps every PC on the channel where it is.", Levers.Disable));
        root.Subcommands.Add(Lever("refresh", "Signs the channel's manifest again before it expires.", Levers.Refresh));
        root.Subcommands.Add(Revoke());
        root.Subcommands.Add(Lever("unrevoke", "Clears the channel's revocation, once PCs run a build with the new release key.", Levers.Unrevoke));
        root.Subcommands.Add(Status());
        root.Subcommands.Add(BuildCask());
        root.Subcommands.Add(Serve());
        return root;
    }

    private static Command Keys()
    {
        var output = new Option<DirectoryInfo>("--out") { Description = "Where the two key pairs go.", Required = true };
        var command = new Command("keys", "Makes the release and backup key pairs, each a private and a public PEM.") { output };
        command.SetAction(parsed =>
        {
            var folder = parsed.GetValue(output)!;
            if (KeyFiles.MakeIn(folder) is { } refused)
            {
                Console.Error.WriteLine(refused);
                return 1;
            }

            Console.WriteLine($"Wrote release and backup keys to {folder.FullName}. Keep the backup's private key offline.");
            return 0;
        });
        return command;
    }

    private static Command Publish()
    {
        var version = new Option<string>("--version") { Description = "The build's version.", Required = true };
        var zips = new Option<string[]>("--zip")
        {
            Description = "processor=path of each zip, x64 and arm64.",
            AllowMultipleArgumentsPerToken = true,
        };
        var app = new Option<FileInfo?>("--app") { Description = $"The Mac's thermi.app, zipped with {ChannelFolder.MacZip}." };
        var msis = new Option<string[]>("--msi")
        {
            Description = "processor=path of each machine MSI, which a per-user install runs to install for everyone.",
            AllowMultipleArgumentsPerToken = true,
        };
        var baseUrl = new Option<string>("--base-url")
        {
            Description = "Where the folder is served, ending in /v1/, or in /v1/macos/ for the Mac's.",
            Required = true,
        };
        var command = new Command("publish", "Puts a build on a channel.")
        {
            Folder, Trust, Key, Tap, Channel, version, zips, msis, app, baseUrl, Rollout, Urgent,
        };
        command.SetAction(parsed => Run(parsed, (channels, folder, now) =>
        {
            var release = ReleaseVersion.Parse(parsed.GetValue(version)) ?? throw new InvalidOperationException("--version is not a release version.");
            if (parsed.GetValue(zips) is not { Length: > 0 } && parsed.GetValue(app) is null)
            {
                return new LeverResult(channels, "Give --zip, --app or both: a version offers something to install.");
            }

            var served = new Uri(parsed.GetValue(baseUrl)!);
            Dictionary<string, Package> Added(string[]? files, bool msi)
            {
                return (files ?? []).Select(file => file.Split('=', 2)).ToDictionary(
                    pair => pair[0],
                    pair => folder.Add(release, pair[0], pair[1], served, msi),
                    StringComparer.Ordinal);
            }

            var mac = parsed.GetValue(app) is { } zipped ? folder.AddMac(release, zipped.FullName, served) : null;
            var files = new VersionFiles(Added(parsed.GetValue(zips), msi: false), Added(parsed.GetValue(msis), msi: true), mac);
            return Levers.Publish(channels, parsed.GetValue(Channel)!, release, files, parsed.GetValue(Rollout), parsed.GetValue(Urgent), now);
        }));
        return command;
    }

    private static Command Promote()
    {
        var from = new Option<string>("--from") { DefaultValueFactory = _ => Manifest.Beta };
        var to = new Option<string>("--to") { DefaultValueFactory = _ => Manifest.Stable };
        var command = new Command("promote", "Takes one channel's version, files and all, to another.") { Folder, Trust, Key, Tap, from, to, Rollout, Urgent };
        command.SetAction(parsed => Run(parsed, (channels, _, now) => Levers.Promote(
            channels, parsed.GetValue(from)!, parsed.GetValue(to)!, parsed.GetValue(Rollout), parsed.GetValue(Urgent) ? true : null, now)));
        return command;
    }

    // Signed with the backup key alone, never the release key's variable: every PC refuses a revocation the release key
    // signed, and the channel would go dark. The hash is the one PCs compare, of the public key itself, not of its file.
    private static Command Revoke()
    {
        var backup = new Option<FileInfo>("--backup-key") { Description = "The backup key's private PEM.", Required = true };
        var release = new Option<FileInfo>("--release-key") { Description = "The revoked release key's public PEM.", Required = true };
        var command = new Command("revoke", "Names the release key as revoked, signed with the backup key.") { Folder, Trust, Tap, Channel, backup, release };
        command.SetAction(parsed =>
        {
            using var signer = SigningKey(parsed.GetValue(backup));
            using var revoked = ECDsa.Create();
            revoked.ImportFromPem(File.ReadAllText(parsed.GetValue(release)!.FullName));
            var hash = Convert.ToHexStringLower(SHA256.HashData(revoked.ExportSubjectPublicKeyInfo()));
            if (Convert.ToHexStringLower(SHA256.HashData(signer.ExportSubjectPublicKeyInfo())) == hash)
            {
                Console.Error.WriteLine("--backup-key is the release key it revokes: sign with the backup key.");
                return 1;
            }

            return Run(parsed, signer, (channels, _, now) => Levers.Revoke(channels, parsed.GetValue(Channel)!, hash, now));
        });
        return command;
    }

    private static Command Lever(string name, string description, Func<IReadOnlyDictionary<string, ChannelHistory>, string, DateTimeOffset, LeverResult> lever)
    {
        var command = new Command(name, description) { Folder, Trust, Key, Tap, Channel };
        command.SetAction(parsed => Run(parsed, (channels, _, now) => lever(channels, parsed.GetValue(Channel)!, now)));
        return command;
    }

    private static Command Status()
    {
        var command = new Command("status", "Shows what each channel serves.") { Folder, Trust };
        command.SetAction(parsed =>
        {
            foreach (var (channel, history) in FolderOf(parsed).Read())
            {
                Console.WriteLine(history.Current is { } current ? Describe(channel, current) : $"{channel}: nothing published");
            }

            return 0;
        });
        return command;
    }

    // No channel offers the app of a build, which the CI installs as it packed it.
    private static Command BuildCask()
    {
        var version = new Option<string>("--version") { Description = "The app's version.", Required = true };
        var app = new Option<FileInfo>("--app") { Description = $"The Mac's thermi.app, zipped with {ChannelFolder.MacZip}.", Required = true };
        var url = new Option<string>("--url") { Description = "Where the cask downloads that zip from.", Required = true };
        var tap = new Option<DirectoryInfo>("--tap") { Description = "The tap whose Casks it writes into.", Required = true };
        var command = new Command("cask", "Writes the cask of a build's app, which no channel offers.") { version, app, url, tap };
        command.SetAction(parsed =>
        {
            var release = ReleaseVersion.Parse(parsed.GetValue(version)) ?? throw new InvalidOperationException("--version is not a release version.");
            ChannelFolder.CheckMac(parsed.GetValue(app)!.FullName);
            using var zip = File.OpenRead(parsed.GetValue(app)!.FullName);
            var package = new Package(new Uri(parsed.GetValue(url)!), zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip)));
            Console.WriteLine(Cask.Write(parsed.GetValue(tap)!.FullName, release, package));
            return 0;
        });
        return command;
    }

    // One address of this PC, as written: the listener answers only requests that name the address it was given, so a
    // wildcard's would answer none, and a port given here would read as an address.
    private static IPAddress? BoundAddress(ArgumentResult result)
    {
        var text = result.Tokens.Single().Value;
        if (IPAddress.TryParse(text, out var address) && address.ToString() == text && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any))
        {
            return address;
        }

        result.AddError($"--bind takes one of this PC's addresses, not {text}.");
        return null;
    }

    private static Command Serve()
    {
        var port = new Option<int>("--port") { DefaultValueFactory = _ => 8765 };
        var bind = new Option<IPAddress>("--bind")
        {
            Description = "The address it listens on: this PC's alone, unless a test's virtual machines reach it on another.",
            DefaultValueFactory = _ => IPAddress.Loopback,
            CustomParser = BoundAddress,
        };
        var command = new Command("serve", "Answers the channels folder, for a test build.") { Folder, port, bind };
        command.SetAction((parsed, stop) =>
            Server.RunAsync(parsed.GetValue(Folder)!.FullName, parsed.GetValue(bind)!, parsed.GetValue(port), Console.Out, stop));
        return command;
    }

    private static int Run(ParseResult parsed, Func<IReadOnlyDictionary<string, ChannelHistory>, ChannelFolder, DateTimeOffset, LeverResult> lever)
    {
        using var key = SigningKey(parsed.GetValue(Key));
        return Run(parsed, key, lever);
    }

    private static int Run(
        ParseResult parsed, ECDsa key, Func<IReadOnlyDictionary<string, ChannelHistory>, ChannelFolder, DateTimeOffset, LeverResult> lever)
    {
        var folder = FolderOf(parsed);
        var before = folder.Read();
        var result = lever(before, folder, TimeProvider.System.GetUtcNow());
        if ((result.Refused ?? folder.Refuses(before, result.Channels, key)) is { } refused)
        {
            Console.Error.WriteLine(refused);
            return 1;
        }

        foreach (var manifest in folder.Write(before, result.Channels, key))
        {
            Console.WriteLine(Describe(manifest.Channel, manifest));
        }

        if (parsed.GetValue(Tap) is { } tap && Cask.Write(tap.FullName, result.Channels[Manifest.Stable]) is { } cask)
        {
            Console.WriteLine(cask);
        }

        return 0;
    }

    private static ChannelFolder FolderOf(ParseResult parsed)
    {
        var trust = parsed.GetValue(Trust);
        return new ChannelFolder(parsed.GetValue(Folder)!.FullName, PublicKey(trust, "release"), PublicKey(trust, "backup"));
    }

    private static byte[] PublicKey(DirectoryInfo? trust, string name)
    {
        var variable = $"THERMI_UPDATES_{name.ToUpperInvariant()}_PUB";
        var pem = trust is not null ? File.ReadAllText(Path.Combine(trust.FullName, name + ".pub.pem")) : Environment.GetEnvironmentVariable(variable)
            ?? throw new InvalidOperationException($"Give --trust or {variable}.");
        using var key = ECDsa.Create();
        key.ImportFromPem(pem);
        return key.ExportSubjectPublicKeyInfo();
    }

    private static ECDsa SigningKey(FileInfo? file)
    {
        var pem = file is not null ? File.ReadAllText(file.FullName) : Environment.GetEnvironmentVariable("THERMI_UPDATES_KEY")
            ?? throw new InvalidOperationException("Give --key or THERMI_UPDATES_KEY.");
        var key = ECDsa.Create();
        key.ImportFromPem(pem);
        return key;
    }

    private static string Describe(string channel, Manifest manifest) => string.Create(
        CultureInfo.InvariantCulture,
        $"{channel}: {manifest.Version?.ToString() ?? "nothing"} to {manifest.Rollout} %"
            + $"{(manifest.Urgent ? ", urgent" : "")}{(manifest.Disabled ? ", turned off" : "")}, "
            + $"sequence {manifest.Sequence}, expires {manifest.Expires:yyyy-MM-dd}, withdrawn [{string.Join(", ", manifest.Withdrawn)}]");
}
