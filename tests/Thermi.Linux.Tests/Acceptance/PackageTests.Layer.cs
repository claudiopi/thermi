namespace Thermi.Linux.Tests.Acceptance;

/// <summary>thermi's Vulkan layer as the package installs it (<c>docs/specs/007-fps-linux/spec.md</c>, R5).</summary>
public sealed partial class PackageTests
{
    private const string Layers = "/usr/share/vulkan/implicit_layer.d";

    // What the Vulkan loader loads into a program that uses Vulkan, here vulkaninfo on Mesa's software driver: the
    // libraries of the layers it inserts, as its own log of layers names them.
    private const string Loaded = "VK_LOADER_DEBUG=layer vulkaninfo --summary 2>&1 >/dev/null"
        + " | { grep -o '/usr/lib/thermi/libthermi_frames[_0-9]*\\.so' || true; } | sort -u";

    // The ELF header's word size, 1 for 32-bit and 2 for 64-bit, and its machine, 3 for x86 and 183 for arm64.
    private static string Elf(string file) => $"od -An -t u1 -j 4 -N 1 {file} && od -An -t u2 -j 18 -N 2 {file}";

    // The layer the thermi package brings into every Vulkan program, with no setting and no restart, for amd64 and, for
    // 32-bit games, x86 beside it, and for arm64 in its own package; trusting the service's user, which owns the file
    // beside it; and none with thermi-sensors alone, or once thermi is removed. One distribution's loader proves the
    // loading, as every format installs the same files, which ThePackagesInstallWhatTheySay finds on each.
    [Fact(Timeout = Bound.Test)]
    public async Task ThePackageBringsTheLayer()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var tool = Tool.Of(Distribution.Ubuntu2604);
        await using var pc = await Container.BootAsync(session, tool.Image, session.Home, cancel);
        await pc.MustAsync($"{tool.Prepare()} && {Container.Installs(tool.Image, "libvulkan1 mesa-vulkan-drivers vulkan-tools")}", cancel);

        await pc.MustAsync(tool.Install("thermi-sensors"), cancel);
        var alone = await pc.MustAsync(Loaded, cancel);
        await pc.MustAsync(tool.InstallDesktop(), cancel);
        var installed = await pc.MustAsync(Loaded, cancel);
        var owner = await pc.MustAsync("stat -c %U /usr/lib/thermi/thermi-frames.owner", cancel);
        var x86 = await pc.MustAsync($"{Elf("/usr/lib/thermi/libthermi_frames_32.so")} && grep -h library_ {Layers}/thermi_frames_32.json", cancel);
        var arm64 = await pc.MustAsync(
            $"mkdir /tmp/arm64 && dpkg-deb -x $(ls {Container.Packages}/thermi_[0-9]*_arm64.deb) /tmp/arm64"
                + $" && {Elf("/tmp/arm64/usr/lib/thermi/libthermi_frames.so")} && ls /tmp/arm64/usr/lib/thermi/ /tmp/arm64{Layers}",
            cancel);
        await pc.MustAsync(tool.Remove(), cancel);
        var removed = await pc.MustAsync($"{Loaded}; ls {Layers} 2>/dev/null | grep thermi || true", cancel);

        Assert.Equal("", alone.Trim());
        Assert.Equal("/usr/lib/thermi/libthermi_frames.so", installed.Trim());
        Assert.Equal("thermi", owner.Trim());
        Assert.Equal(["1", "3", "\"library_path\": \"/usr/lib/thermi/libthermi_frames_32.so\",", "\"library_arch\": \"32\","], Words(x86));
        var (elf, files) = (Words(arm64)[..2], Words(arm64)[2..]);
        Assert.Equal(["2", "183"], elf);
        Assert.Contains("thermi_frames.json", files);
        Assert.DoesNotContain("libthermi_frames_32.so", files);
        Assert.Equal("", removed.Trim());
    }

    // Each line of a manifest whole, and each other line's words.
    private static string[] Words(string output) =>
    [
        .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(line => line.StartsWith('"') ? [line] : line.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
    ];
}
