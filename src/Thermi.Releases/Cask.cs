using Thermi.Core.Updates;

namespace Thermi.Releases;

/// <summary>
/// thermi's Homebrew cask, <c>Casks/thermi.rb</c> in thermi's tap (docs/adr/0021-macos.md): the Mac's app of a version,
/// which it installs, linking <c>thermi-cli</c> onto Homebrew's <c>bin</c> and running <c>thermi register</c>, and whose
/// uninstall runs <c>thermi unregister</c> first. <c>auto_updates</c> keeps <c>brew upgrade</c> off an app that updates itself.
/// </summary>
internal static class Cask
{
    public const string Name = "thermi.rb";

    public static string Of(ReleaseVersion version, Package app) => $$"""
        # thermi's cask, which thermi-releases writes for the version the stable channel offers (docs/RELEASES.md).
        cask "thermi" do
          version "{{version}}"
          sha256 "{{app.Sha256}}"

          url "{{app.Url.AbsoluteUri}}"
          name "thermi"
          desc "Always-on-top hardware monitor that AI agents read through a CLI and MCP"
          homepage "https://github.com/claudiopi/thermi"

          auto_updates true
          depends_on arch: :arm64
          depends_on macos: :sequoia


        """ + Install;

    // What every version installs, runs and leaves on the Mac, which its uninstall and zap take back.
    private const string Install = """
          app "thermi.app"
          binary "#{appdir}/thermi.app/Contents/MacOS/thermi-cli"

          postflight do
            system_command "#{appdir}/thermi.app/Contents/MacOS/thermi", args: ["register"], must_succeed: true
          end

          uninstall_preflight do
            system_command "#{appdir}/thermi.app/Contents/MacOS/thermi", args: ["unregister"]
          end

          uninstall launchctl: [
            "io.github.claudiopi.thermi",
            "io.github.claudiopi.thermi.sensors",
          ]

          zap trash: [
            "~/Library/Application Support/thermi",
            "~/Library/Caches/io.github.claudiopi.thermi",
            "~/Library/LaunchAgents/io.github.claudiopi.thermi.plist",
            "~/Library/LaunchAgents/io.github.claudiopi.thermi.sensors.plist",
            "~/Library/Logs/thermi",
            "~/Library/WebKit/io.github.claudiopi.thermi",
          ]
        end

        """;

    /// <summary>
    /// Writes the cask into <paramref name="tap"/>'s <c>Casks</c> for the Mac's app <paramref name="stable"/> offers new
    /// installs, or deletes it when stable offers none it has not withdrawn: a cask that names a version taken back would
    /// install it for everyone. A channel turned off leaves it as it was. What it did, or null.
    /// </summary>
    public static string? Write(string tap, ChannelHistory stable)
    {
        if (stable.Current is null or { Disabled: true })
        {
            return null;
        }

        if (stable.MacApp is not var (version, app))
        {
            var file = Path.Combine(tap, "Casks", Name);
            if (!File.Exists(file))
            {
                return null;
            }

            File.Delete(file);
            return $"Deleted {file}: stable offers no Mac app it has not withdrawn.";
        }

        return Write(tap, version, app);
    }

    public static string Write(string tap, ReleaseVersion version, Package app)
    {
        var file = Path.Combine(tap, "Casks", Name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, Of(version, app).ReplaceLineEndings("\n"));
        return $"Wrote {file} for the Mac's app {version}.";
    }
}
