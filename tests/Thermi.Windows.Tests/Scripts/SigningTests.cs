using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Thermi.Core.Install;
using Thermi.Trust;
using Thermi.Windows.Tests.Processes;
using Thermi.Windows.Tests.Updates;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// How a release is signed (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md): <c>scripts/signing.ps1</c> run by
/// PowerShell 7 with a certificate of the test's own in place of thermi's, the one-time codes SimplySign logs in with, and
/// the signing runner's hook.
/// </summary>
public sealed class SigningTests : IDisposable
{
    private static readonly string Scripts = Path.Combine(TestRecordings.RepoRoot(), "scripts");

    // The runtime thermi ships, which Microsoft signs.
    private static readonly string Runtime = Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "coreclr.dll");

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "signing", Guid.NewGuid().ToString("N"));

    public SigningTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Spec 004, A49: the whole chain, from the script that signs a version to the updater that pins its certificate. A
    // version of thermi's own unsigned programs and a vendor's signed library is signed as the release signs it, then
    // zipped and offered; a build that pins that certificate takes it, one that pins another refuses it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheUpdaterTakesAVersionOnlyWhenThePinnedCertificateSignedIt(bool pinned)
    {
        Assert.SkipUnless(CanTrustARoot, TrustTakesAnAdministrator);
        using var signer = new TestSigner();
        await using var pc = new UpdatePc();
        var version = Lay(Path.Combine(_folder, "version"));

        var (signed, said) = await PowerShellAsync(
            $". '{Scripts}/signing.ps1'; Protect-Version '{version}' '{signer.Sha256}' '' '{Path.Combine(_folder, "cache")}'");
        Assert.True(signed == 0, said);
        Assert.True(Authenticode.SignedBy(Path.Combine(version, "launchers", "thermi.exe"), [signer.Sha256]));
        Assert.Equal(Authenticode.Signer(Runtime), Authenticode.Signer(Path.Combine(version, "coreclr.dll")));

        pc.Publish(pc.Offer(UpdatePc.Built, pc.Zip(UpdatePc.Built, version)));
        using var updater = pc.Updater(pc.Build(catalog: true, signer: pinned ? signer.Sha256 : UpdatePc.Thumbprint));
        await updater.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(pinned ? UpdatePc.Built : null, pc.State.Ready);
        Assert.Equal(!pinned, pc.Events.Any(said => said.Message.Contains("is not signed by thermi's certificate", StringComparison.Ordinal)));
    }

    // Each signature spends Certum's quota: a version's files signed before, the same bytes, are put back from the signing
    // account's copies, and its catalog alone is signed again; a file whose bytes changed is signed, and so is every file
    // when the copies are another certificate's. A signtool of the test's own says what it signs, then signs it.
    [Theory]
    [InlineData("the same", false)]
    [InlineData("changed", true)]
    [InlineData("another signer's", true)]
    public async Task AFileSignedBeforeIsPutBackRatherThanSignedAgain(string second, bool signsTheProgram)
    {
        Assert.SkipUnless(CanTrustARoot, TrustTakesAnAdministrator);
        using var signer = new TestSigner();
        using var other = second == "another signer's" ? new TestSigner() : null;
        var cache = Path.Combine(_folder, "cache");
        var first = Lay(Path.Combine(_folder, "first"));
        var (signed, said) = await PowerShellAsync($". '{Scripts}/signing.ps1'; Protect-Version '{first}' '{signer.Sha256}' '' '{cache}'");
        Assert.True(signed == 0, said);
        var version = Lay(Path.Combine(_folder, "second"));
        if (second == "changed")
        {
            await File.AppendAllBytesAsync(Path.Combine(version, "thermi.exe"), [0], TestContext.Current.CancellationToken);
        }

        var log = Path.Combine(_folder, "signed.txt");
        var signtool = Path.Combine(_folder, "signtool.cmd");
        await File.WriteAllLinesAsync(signtool, ["@echo off", $"echo %* >> \"{log}\"", "\"%THERMI_SIGNTOOL%\" %*"], TestContext.Current.CancellationToken);

        (signed, said) = await PowerShellAsync(
            $". '{Scripts}/signing.ps1'; $env:THERMI_SIGNTOOL = Get-SignTool; function Get-SignTool {{ '{signtool}' }}; " +
            $"Protect-Version '{version}' '{(other ?? signer).Sha256}' '' '{cache}'");

        Assert.True(signed == 0, said);
        var names = (await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken))
            .Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => Path.GetExtension(word) is ".exe" or ".dll" or ".cat")
            .Select(word => Path.GetRelativePath(version, word))
            .ToList();
        Assert.Contains("thermi.cat", names);
        Assert.Equal(signsTheProgram, names.Contains("thermi.exe"));
        Assert.Equal(second == "the same", names.SequenceEqual(["thermi.cat"]));
    }

    // SimplySign, ended without logging out, leaves its certificate in the store, and signtool then fails on the key no
    // one serves with "an unexpected internal error": a certificate whose key opens no more is none to sign with.
    [Fact]
    public async Task ACertificateWhoseKeyOpensNoMoreIsNoneToSignWith()
    {
        using var signer = new TestSigner(trusted: false);
        signer.ForgetKey();

        var (_, said) = await PowerShellAsync($". '{Scripts}/signing.ps1'; [Console]::Error.Write([bool](Find-SigningCertificate '{signer.Sha256}'))");

        Assert.Equal("False", said);
    }

    // Certum answering 403 to every signature, in maintenance or its quota spent, read as signtool's "unexpected internal
    // error" thrice a batch, each try spending more: a refusal SimplySign logs during the batch, in today's log or, past
    // midnight, in yesterday's, ends it at the first try. A signtool of the test's own fails as Certum's refusal does, and
    // logs it as SimplySign does, after one refused before the batch.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ASignatureCertumRefusedIsNeverTriedAgain(int day)
    {
        using var signer = new TestSigner(trusted: false);
        // SimplySign names its log by the local day, as the script reads it.
        var log = Path.Combine(_folder, $"SimplySign_{TimeProvider.System.GetLocalNow().AddDays(day):yyyy_MM_dd}_log.txt");
        string[] before = ["23:15:40;SCSSIGN->signRSACert(4096,SHA256,1,0A1B) ...", "... SCSSIGN->signRSACert(4096) error: 403; <!DOCTYPE HTML>"];
        await File.WriteAllLinesAsync(log, [.. before, "23:15:41;SCSSIGN->signRSACert(4096) ok"], TestContext.Current.CancellationToken);
        var signtool = Path.Combine(_folder, "signtool.cmd");
        string[] refuses =
        [
            "@echo off",
            $"echo 23:15:45;SCSSIGN-^>signRSACert(4096,SHA256,1,0A1B) ...>> \"{log}\"",
            $"echo ... SCSSIGN-^>signRSACert(4096) error: 403; ^<!DOCTYPE HTML^>>> \"{log}\"",
            "exit /b 1",
        ];
        await File.WriteAllLinesAsync(signtool, refuses, TestContext.Current.CancellationToken);
        var program = Path.Combine(_folder, "thermi.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Thermi.Windows.Tests.exe"), program);

        var (code, said) = await PowerShellAsync(
            $". '{Scripts}/signing.ps1'; $SimplySignLogs = '{_folder}'; function Get-SignTool {{ '{signtool}' }}; " +
            $"Invoke-SignTool '{program}' '{signer.Sha256}' ''");

        Assert.True(code != 0, said);
        var lines = await File.ReadAllLinesAsync(log, TestContext.Current.CancellationToken);
        Assert.Equal(2, lines.Count(line => line.Contains("error: 403", StringComparison.Ordinal)));
    }

    // Spec 004, A51: the codes SimplySign's login takes, from its activation QR's URI, as RFC 6238's own vectors give them.
    [Theory]
    [InlineData("otpauth://totp/Certum:someone%40example.org?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&digits=8", "94287082")]
    [InlineData("otpauth://totp/Certum:someone?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZA&algorithm=SHA256&digits=8", "46119246")]
    public async Task TheLoginCodeIsRfc6238s(string uri, string code)
    {
        var (_, said) = await PowerShellAsync(
            $". '{Scripts}/signing.ps1'; [Console]::Error.Write((Get-Totp (ConvertFrom-OtpAuth '{uri}') ([DateTimeOffset]::FromUnixTimeSeconds(59))))");

        Assert.Equal(code, said);
    }

    // Spec 004, A50: only the two workflows that sign run on the runner that holds the seed, each from its own refs.
    [Theory]
    [InlineData("release.yml@refs/heads/main", 0)]
    [InlineData("preview.yml@refs/tags/v0.10.0", 0)]
    [InlineData("ci.yml@refs/pull/7/merge", 1)]
    [InlineData("release.yml@refs/heads/feat/x", 1)]
    public async Task OnlyTheReleaseWorkflowsRunWhereTheSeedIs(string workflow, int code)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GITHUB_REPOSITORY"] = "claudiopi/thermi",
            ["GITHUB_WORKFLOW_REF"] = $"claudiopi/thermi/.github/workflows/{workflow}",
        };

        var (ran, _) = await DesktopProcess.RunAsync(
            "pwsh", ["-NoProfile", "-NonInteractive", "-File", Path.Combine(Scripts, "signing-hook.ps1")], TimeSpan.FromMinutes(1), environment);

        Assert.Equal(code, ran);
    }

    // cmd, ssh's shell on Living, takes no ; between commands, so pwsh got "-ScriptsOnly;" and two words more: the setup
    // ran whole, as the switch bound to nothing. An argument the setup does not know ends it before it does anything.
    [Fact]
    public async Task TheSetupRefusesAnArgumentItDoesNotKnow()
    {
        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Path.Combine(Scripts, "signing-setup.ps1"), "-ScriptsOnly;", "echo", "exit=0"],
            TimeSpan.FromMinutes(1));

        Assert.True(code != 0, said);
        Assert.Contains("ScriptsOnly;", said, StringComparison.Ordinal);
    }

    // Never false on the CI, whose runner is an administrator: there a green run proves what needs the test's root trusted.
    private static bool CanTrustARoot =>
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator) || Environment.GetEnvironmentVariable("CI") == "true";

    private const string TrustTakesAnAdministrator = "Trusting the test's own root takes an administrator, as the CI's runner is.";

    private static Task<(int Code, string Said)> PowerShellAsync(string command) =>
        DesktopProcess.RunAsync(
            "pwsh", ["-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference = 'Stop'; " + command], TimeSpan.FromMinutes(3));

    // A version's folder as the publish leaves it: thermi's programs and launchers, unsigned as built, its libraries, a
    // library its vendor signed, and the notices.
    private static string Lay(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, "launchers"));
        var program = Path.Combine(AppContext.BaseDirectory, "Thermi.Windows.Tests.exe");
        foreach (var name in InstallLayout.Programs)
        {
            File.Copy(program, Path.Combine(folder, name + ".exe"));
            File.Copy(program, Path.Combine(folder, "launchers", name + ".exe"));
        }

        foreach (var library in InstallLayout.Libraries)
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, library + ".dll"), Path.Combine(folder, library + ".dll"));
        }

        File.Copy(Runtime, Path.Combine(folder, "coreclr.dll"));
        File.WriteAllText(Path.Combine(folder, "LICENSE"), "MIT");
        File.WriteAllText(Path.Combine(folder, "THIRD-PARTY-NOTICES.md"), "None.");
        return folder;
    }

    // A code-signing certificate of the test's own with its key in the user's store, where SimplySign shows thermi's, issued
    // by a root the machine trusts while the test runs, as Windows trusts Certum's.
    private sealed class TestSigner : IDisposable
    {
        // Valid all along, as Windows judges a certificate by its own clock.
        private static readonly DateTimeOffset From = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private static readonly DateTimeOffset Until = new(2099, 1, 1, 0, 0, 0, TimeSpan.Zero);

        private readonly X509Certificate2 _root;
        private readonly X509Certificate2 _leaf;
        private readonly bool _trusted;
        private bool _keyGone;

        public TestSigner(bool trusted = true)
        {
            _trusted = trusted;
            var name = "thermi test " + Guid.NewGuid().ToString("N");
            using var rootKey = RSA.Create(2048);
            var rootRequest = new CertificateRequest($"CN={name} root", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
            using var root = rootRequest.CreateSelfSigned(From, Until);
            _root = X509CertificateLoader.LoadCertificate(root.RawData);

            using var leafKey = RSA.Create(2048);
            var leafRequest = new CertificateRequest($"CN={name}", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            leafRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            leafRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
            using var issued = leafRequest.Create(root, From, Until, Guid.NewGuid().ToByteArray());
            using var withKey = issued.CopyWithPrivateKey(leafKey);
            _leaf = X509CertificateLoader.LoadPkcs12(
                withKey.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);

            try
            {
                if (trusted)
                {
                    Store(StoreName.Root, StoreLocation.LocalMachine, store => store.Add(_root));
                }

                Store(StoreName.My, StoreLocation.CurrentUser, store => store.Add(_leaf));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Sha256 => _leaf.GetCertHashString(HashAlgorithmName.SHA256);

        /// <summary>Deletes the key, leaving the certificate in the store naming it, as SimplySign does when it ends logged in.</summary>
        public void ForgetKey()
        {
            DeleteKey();
            _keyGone = true;
        }

        public void Dispose()
        {
            var leaf = _leaf;
            var root = _root;
            try
            {
                Store(StoreName.My, StoreLocation.CurrentUser, store => store.Remove(leaf));
                if (_trusted)
                {
                    Store(StoreName.Root, StoreLocation.LocalMachine, store => store.Remove(root));
                }
            }
            finally
            {
                // The key the import kept on disk, wherever Windows kept it, even when a store refused.
                if (!_keyGone)
                {
                    DeleteKey();
                }

                _leaf.Dispose();
                _root.Dispose();
            }
        }

        private void DeleteKey()
        {
            using var key = _leaf.GetRSAPrivateKey();
            if (key is RSACryptoServiceProvider legacy)
            {
                legacy.PersistKeyInCsp = false;
            }

            (key as RSACng)?.Key.Delete();
        }

        private static void Store(StoreName name, StoreLocation location, Action<X509Store> change)
        {
            using var store = new X509Store(name, location);
            store.Open(OpenFlags.ReadWrite);
            change(store);
        }
    }
}
