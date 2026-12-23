namespace Thermi.Linux.Tests.Acceptance;

public sealed partial class PackageTests
{
    /// <summary>The owner's levers of spec 004 on a channel's repositories, as the release workflow pulls them.</summary>
    internal sealed class Levers(OwnSession session, string channel)
    {
        public async Task RunAsync(IEnumerable<string> args, CancellationToken cancel, string? packages = null)
        {
            var pulled = await PullAsync(args, cancel, packages);
            Assert.True(pulled.Exit == 0, pulled.Error);
        }

        /// <summary>A lever pulled, whether or not it refused.</summary>
        public Task<Ran> PullAsync(IEnumerable<string> args, CancellationToken cancel, string? packages = null) => session.RunAsync(
            "pwsh",
            ["-NoProfile", "-File", Path.Combine(Built.Root, "scripts", "updates.ps1"), .. args, "--packages", packages ?? Built.Packages,
                "--repository", channel],
            cancel: cancel);

        /// <summary>The Release a channel's apt suite serves, as signed.</summary>
        public string Served(string suite) => File.ReadAllText(Path.Combine(channel, "apt", "dists", suite, "InRelease"));

        /// <summary>The channel signed by a key that is not thermi's: an OpenPGP key of the test's own, made for it.</summary>
        public async Task ServeForeignAsync(CancellationToken cancel)
        {
            var keys = Directory.CreateDirectory(Path.Combine(session.Home, "foreign-gpg")).FullName;
            var foreign = Path.Combine(session.Home, "foreign.asc");
            string[][] steps =
            [
                ["--homedir", keys, "--batch", "--passphrase", "", "--quick-generate-key", "not thermi <foreign@example.org>", "default", "default", "never"],
                ["--homedir", keys, "--batch", "--armor", "--output", foreign, "--export-secret-keys"],
            ];
            foreach (var step in steps)
            {
                var made = await session.RunAsync("gpg", step, cancel: cancel);
                Assert.True(made.Exit == 0, made.Error);
            }

            // gpg starts an agent of its own for the key's folder, which would outlive the test.
            await session.RunAsync("gpgconf", ["--homedir", keys, "--kill", "all"], cancel: cancel);
            await RunAsync(["sign", "--key", foreign, "--channel", "stable"], cancel);
        }

        /// <summary>
        /// A version's tarballs gone from the channel's folder, as <c>scripts/channel-sync.ps1</c> leaves it for the release
        /// workflow's levers: it fetches only those a rollback would pack again.
        /// </summary>
        public void Unfetched(string version) => Directory.Delete(Path.Combine(channel, "tarballs", version), recursive: true);

        /// <summary>
        /// The build's packages with tarballs as before the .deb had a pre-install, which a rollback packs again as they shipped.
        /// </summary>
        public async Task<string> PackedEarlierAsync(CancellationToken cancel)
        {
            var earlier = Path.Combine(session.Home, "earlier");
            Built.Copy(Built.Packages, earlier);
            const string Repack = """
                set -e
                for tarball in "$1"/*.tar.gz; do
                    files=$(mktemp -d "$2/packed-XXXXXX")
                    tar -xzf "$tarball" -C "$files"
                    packaging=$(echo "$files"/*/packaging/Thermi.Linux)
                    rm -f "$packaging/preinstall.sh"
                    sed -i '/^    scripts:$/d; /^      preinstall:/d' "$packaging/nfpm.yaml"
                    tar -czf "$tarball" -C "$files" "$(ls "$files")"
                done
                """;
            var repacked = await session.RunAsync("sh", ["-c", Repack.ReplaceLineEndings("\n"), "sh", earlier, session.Home], cancel: cancel);
            Assert.True(repacked.Exit == 0, repacked.Error);
            return earlier;
        }

        // A copy of the channel's indexes as served now, as a mirror that stops following it keeps.
        private string Copy => Path.Combine(session.Home, "snapshot");

        private static readonly string[] Indexes = [Path.Combine("apt", "dists"), Path.Combine("rpm", "stable", "repodata")];

        public void Snapshot()
        {
            foreach (var index in Indexes)
            {
                Built.Copy(Path.Combine(channel, index), Path.Combine(Copy, index));
            }
        }

        /// <summary>The indexes <see cref="Snapshot"/> copied, served over the channel's own, with the packages they name.</summary>
        public void ServeSnapshot()
        {
            foreach (var index in Indexes)
            {
                Built.Copy(Path.Combine(Copy, index), Path.Combine(channel, index), replace: true);
            }
        }

        /// <summary>The Date of the Release the channel serves.</summary>
        public string ServedDate() => File.ReadLines(Path.Combine(channel, "apt", "dists", "stable", "InRelease"))
            .First(line => line.StartsWith("Date: ", StringComparison.Ordinal))["Date: ".Length..];
    }
}
