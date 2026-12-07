namespace Thermi.Linux.Tests.Scripts;

/// <summary>
/// What scripts/channel-sync.ps1 sends up where the release workflow's Linux job runs it, on Linux, whose PowerShell
/// expands a wildcard in an argument it passes a program from an array, as a shell would, into the files of the folder it
/// runs in: an aws of the test's own refuses a word no option takes, as the real one does.
/// </summary>
[Trait("Page", "None")]
public sealed class ChannelSyncTests
{
    [Fact(Timeout = Bound.Test)]
    public async Task ANewPackageGoesUpOnlyIfTheBucketHasNoneOfItsName()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var channels = Path.Combine(session.Home, "channels");
        var tarballs = Directory.CreateDirectory(Path.Combine(channels, "linux", "tarballs", "0.10.0-beta.9")).FullName;
        await File.WriteAllTextAsync(Path.Combine(tarballs, "thermi.tar.gz"), "bytes", cancel);
        Directory.CreateDirectory(Path.Combine(session.Home, "channels.linux.fetched"));
        await File.WriteAllTextAsync(
            Path.Combine(session.Home, "channels.linux.fetched", "fetched.json"), """{ "tags": {}, "files": [] }""", cancel);
        var sent = Path.Combine(session.Home, "sent.txt");
        string[] arguments = ["-NoProfile", "-NonInteractive", "-File", Path.Combine(Built.Root, "scripts", "channel-sync.ps1"), "up", "-Linux"];

        var ran = await session.RunAsync("pwsh", arguments, new Dictionary<string, string>
        {
            ["PATH"] = FakeAws(session.Home) + ":" + session.Variables["PATH"],
            ["THERMI_TEST_SENT"] = sent,
            ["R2_ACCOUNT_ID"] = "none",
        }, cancel);

        Assert.True(ran.Exit == 0, ran.Error);
        Assert.Equal("s3api put-object --if-none-match=*\n", File.Exists(sent) ? await File.ReadAllTextAsync(sent, cancel) : "");
    }

    // It answers the version conditional puts need, takes each option with its value, as --name value or --name=value,
    // and the two words of a command, and ends with 252 on any other word, as the real one does; it records each command
    // with the condition it was given.
    private static string FakeAws(string home)
    {
        var bin = Directory.CreateDirectory(Path.Combine(home, "bin")).FullName;
        var aws = Path.Combine(bin, "aws");
        File.WriteAllText(aws, """
            #!/bin/sh
            if [ "$1" = --version ]; then echo 'aws-cli/2.30.0 Python/3.13 Linux/6'; exit 0; fi
            command="$1 $2"
            shift 2
            while [ $# -gt 0 ]; do
                case "$1" in
                    --if-*=*) condition=" $1"; shift ;;
                    --if-*) condition=" $1=$2"; shift 2 ;;
                    --only-show-errors|--*=*) shift ;;
                    --*) shift 2 ;;
                    *) echo "aws: [ERROR]: Unknown options: $1" >&2; exit 252 ;;
                esac
            done
            echo "$command$condition" >> "$THERMI_TEST_SENT"
            """.ReplaceLineEndings("\n"));
        File.SetUnixFileMode(aws, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return bin;
    }
}
