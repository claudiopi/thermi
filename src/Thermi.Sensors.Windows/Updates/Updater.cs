using System.Diagnostics;
using System.Security.Cryptography;
using Thermi.Core.Updates;
using Thermi.Trust;

namespace Thermi.Sensors.Windows.Updates;

/// <summary>
/// The service's updater (docs/adr/0008-updates.md): a minute after the service starts, every hour and after a
/// resume, and when About opens, it reads the channel's manifest, and downloads, checks and unpacks the version it offers,
/// which then waits for a quiet moment or About's restart. It decides nothing itself: Core's <see cref="UpdatePlan"/> and
/// <see cref="SwitchHealth"/> do. Nothing it meets ever stops the service: every failure is written to the event log and
/// tried again at the next check.
/// </summary>
internal sealed class Updater(
    UpdateBuild build, InstallFolder folder, ManifestClient client, TimeProvider time, Action<string, EventLogEntryType> say,
    UpdateHost? host = null, Func<InstallFolder, ISwitchTarget>? target = null)
    : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan AfterStart = TimeSpan.FromMinutes(1);

    private readonly UpdateHost _host = host ?? UpdateHost.Windows;
    private readonly Switcher _switcher = new(folder, time, say, (host ?? UpdateHost.Windows).Start, target: target);

    /// <summary>Held while the updater reads and writes the state, as another writer of it holds it too.</summary>
    public SemaphoreSlim Busy { get; } = new(1, 1);

    /// <summary>
    /// What gives every fan back to the board before a switch begins
    /// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
    /// </summary>
    public Action? Switching { get; init; }

    private volatile bool _checkSoon;
    private volatile bool _switchSoon;
    private DateTimeOffset _lastQuiet = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastAsked;
    private DateTimeOffset _due;
    private int _restarting;

    /// <summary>
    /// At the service's start: finishes or undoes a switch left written down, counts a run that never stopped and puts the
    /// launchers of this version back, as each check does again while a program holds one. A version that failed its
    /// probation goes back at once, its watchdog waiting for the service to run; a version ready switches a minute after
    /// the service started.
    /// </summary>
    public void Started()
    {
        if (_switcher.UnderWay() || !Trusted())
        {
            return;
        }

        var (state, step) = SwitchHealth.Started(folder.Read(), build.Version, time.GetUtcNow());
        PlaceLaunchers();

        folder.Write(state);
        if (step == StartStep.RollBack)
        {
            say(
                $"thermi {build.Version} ended without stopping twice since it was installed, so the PC goes back to {state.Previous}.",
                EventLogEntryType.Warning);
        }

        // Back at once, from the start itself: a version that ends within seconds of every start would never reach a later
        // tick. The watchdog waits for the service to run before it stops it.
        if (step == StartStep.RollBack && state.Previous is { } previous)
        {
            Begin(state, previous, build.Version, back: true);
            return;
        }

        _switchSoon = state.Ready is not null;
    }

    private void PlaceLaunchers()
    {
        try
        {
            if (folder.PlaceLaunchers(build.Version))
            {
                say($"thermi put back the launchers of {build.Version}.", EventLogEntryType.Information);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            say($"thermi could not put back the launchers of {build.Version}, and tries at its next check: {ex.Message}", EventLogEntryType.Warning);
        }
    }

    /// <summary>At a stop asked for, which is never a crash.</summary>
    public void Stopped()
    {
        if (!_switcher.UnderWay() && Trusted())
        {
            folder.Write(SwitchHealth.Stopped(folder.Read()));
        }
    }

    public void Resumed() => _checkSoon |= UpdateSchedule.DueOnResume(time.GetUtcNow(), folder.Read().LastCheck);

    /// <summary>Code 128: an overlay's session is quiet, so a ready version may switch now; at most once a minute.</summary>
    public void Quiet()
    {
        var now = time.GetUtcNow();
        if (now - _lastQuiet < UpdateSchedule.QuietEvery || !Busy.Wait(0))
        {
            return;
        }

        _lastQuiet = now;
        try
        {
            SwitchReady();
        }
        finally
        {
            Busy.Release();
        }
    }

    /// <summary>Code 129: About opened, so a check runs now; at most once a minute.</summary>
    public Task AskedAsync(CancellationToken stop)
    {
        if (!UpdateSchedule.MayAsk(_lastAsked, time.GetUtcNow()))
        {
            return Task.CompletedTask;
        }

        _lastAsked = time.GetUtcNow();
        return CheckAsync(stop);
    }

    /// <summary>Code 130, About's restart: a person asked, so it waits out a check under way, one restart at a time.</summary>
    public async Task RestartAsync(CancellationToken stop)
    {
        if (Interlocked.Exchange(ref _restarting, 1) == 0)
        {
            try
            {
                await SwitchReadyAsync(stop);
            }
            finally
            {
                Volatile.Write(ref _restarting, 0);
            }
        }
    }

    public async Task RunAsync(CancellationToken stop)
    {
        if (!build.Built)
        {
            return;
        }

        _due = time.GetUtcNow() + UpdateSchedule.FirstCheck;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                // A switch the start asked for waits a minute, for a boot's disk and antivirus to settle.
                await Task.Delay(_switchSoon ? AfterStart : Tick, time, stop);
                await TickAsync(stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopping is the normal way out.
        }
    }

    // With updates off, a step due is kept rather than spent, so the first tick once they are on again takes it.
    private async Task TickAsync(CancellationToken stop)
    {
        if (!(_switchSoon || time.GetUtcNow() >= _due || _checkSoon) || Off())
        {
            return;
        }

        if (_switchSoon)
        {
            _switchSoon = false;
            await SwitchReadyAsync(stop);
        }
        else
        {
            _checkSoon = false;
            _due = time.GetUtcNow() + UpdateSchedule.Every;
            await CheckAsync(stop);
        }
    }

    // A registry that cannot be read lets the step run, which reads it again and logs why.
    private bool Off()
    {
        try
        {
            return !_host.Policy(build).Checks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public async Task CheckAsync(CancellationToken stop)
    {
        await Busy.WaitAsync(stop);
        try
        {
            var policy = _host.Policy(build);
            if (policy.Checks && !_switcher.UnderWay() && Trusted())
            {
                // A launcher a program held as a switch finished is put back here, or overlays would start the old one.
                PlaceLaunchers();
                await CheckAsync(policy.Channel, stop);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested) // Logged; the next check tries again.
        {
            say($"thermi could not check for updates: {ex.Message}", EventLogEntryType.Warning);
        }
        finally
        {
            Busy.Release();
        }
    }

    public void Dispose() => Busy.Dispose();

    private async Task CheckAsync(string channel, CancellationToken stop)
    {
        var now = time.GetUtcNow();
        var state = folder.Read();
        if (state.Installed != build.Version)
        {
            return;
        }

        state = UpdateCheck.Begun(state, now, () => RandomNumberGenerator.GetInt32(100));
        var envelope = await EnvelopeAsync(state, channel, stop);
        var read = envelope is null ? null : build.Open(envelope, state);
        var plan = read?.Manifest is null ? null : UpdatePlan.Decide(state, read, channel, build.Processor, now, build.ReleaseKeyHash);
        if (read?.Manifest is null || plan is null || plan.Kind == PlanKind.Refuse)
        {
            say($"thermi refused the {channel} channel's manifest: {UpdateCheck.Refusal(envelope, read, plan)}.", EventLogEntryType.Warning);
            WriteAfterCheck(state);
            return;
        }

        state = UpdateCheck.Taken(state, read, channel, build.ReleaseKeyHash, now);
        var (next, switchTo) = UpdatePlan.Apply(state, plan, await CarryOutAsync(state, plan, stop), build.Version, now);
        next = WriteAfterCheck(next);
        if (switchTo is { } to)
        {
            // From the state as it is now: a stop's mark written since the check's own write is kept. A start that
            // throws leaves the prune to the next check.
            Begin(folder.Read(), to, build.Version, back: to < build.Version);
        }

        folder.Prune(next, build.Version, say);
    }

    // A check that could not reach the channel still counts, so About tells a PC that never could.
    private async Task<byte[]?> EnvelopeAsync(UpdateState state, string channel, CancellationToken stop)
    {
        try
        {
            return await client.EnvelopeAsync(build.ManifestOf(channel), stop);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !stop.IsCancellationRequested)
        {
            WriteAfterCheck(state);
            throw;
        }
    }

    // A stop while the check ran wrote the probation; the check's own state never takes it back.
    private UpdateState WriteAfterCheck(UpdateState state)
    {
        var written = state with { Probation = folder.Read().Probation };
        folder.Write(written);
        return written;
    }

    // What the plan asks of the PC: a download, or only a word in the event log. What it leaves in the state is Core's.
    private async Task<Fetched> CarryOutAsync(UpdateState state, Plan plan, CancellationToken stop)
    {
        if (plan is { Kind: PlanKind.Download, Version: { } version, Package: { } package })
        {
            var metered = !UpdateSchedule.MayDownload(_host.Metered(), plan.Urgent);
            say(
                metered ? $"thermi found {version}, and downloads it once the network is not metered." : $"thermi found {version}, and downloads it.",
                EventLogEntryType.Information);
            return metered ? Fetched.Later : await FetchAsync(version, package, stop);
        }

        if (plan.Kind == PlanKind.DropReady)
        {
            say($"thermi {state.Ready} is no longer offered, so it is deleted.", EventLogEntryType.Information);
        }
        else if (plan.Kind == PlanKind.RollBack)
        {
            say($"thermi {state.Installed} was withdrawn, so the PC goes back to {plan.Version}.", EventLogEntryType.Warning);
        }
        else if (plan.Kind == PlanKind.Wait)
        {
            say($"{UpdateCheck.Waiting(state, plan)}.", EventLogEntryType.Information);
        }

        return Fetched.Later;
    }

    // A refused zip stays refused, as a download again cannot change it; a failed download is retried at the next check.
    private async Task<Fetched> FetchAsync(ReleaseVersion version, Package package, CancellationToken stop)
    {
        Download download;
        try
        {
            download = await client.DownloadAsync(package, folder, stop);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !stop.IsCancellationRequested)
        {
            say($"thermi could not download {version}, and tries at the next check: {ex.Message}", EventLogEntryType.Warning);
            return Fetched.Later;
        }

        await using var zip = download.Zip;
        Unpacker.Refusal? refused;
        try
        {
            refused = zip is null ? new Unpacker.Refusal(download.Refused!, ForTheZip: false) : Unpacker.Unpack(zip, folder, version, Catalog());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            refused = new Unpacker.Refusal(ex.Message, ForTheZip: false);
        }

        if (refused is not null)
        {
            say($"thermi refused {version}: {refused.Why}. Nothing installed changed.", EventLogEntryType.Warning);
            return refused.ForTheZip ? Fetched.Refused : Fetched.Later;
        }

        say($"thermi {version} is ready, and switches when the PC is quiet.", EventLogEntryType.Information);
        return Fetched.Ready;
    }

    // A release build takes a version only when thermi's certificate signed its catalog and the catalog lists every file.
    private Func<string, string?>? Catalog() => build.Signers is { Count: > 0 } signers
        ? unpacked => Authenticode.SignedBy(Path.Combine(unpacked, FileCatalog.Name), signers)
            ? FileCatalog.Lists(unpacked)
            : $"its {FileCatalog.Name} is not signed by thermi's certificate"
        : null;

    // A version ready switches when a quiet overlay or About's restart says so, or when the service starts; a PC no one signs in to has no overlay.
    // Only one the channel followed now made ready: another's waits for this channel's next check, which keeps or drops it.
    private void SwitchReady()
    {
        try
        {
            var state = folder.Read();
            var policy = _host.Policy(build);
            if (policy.Checks && !_switcher.UnderWay() && SwitchHealth.ReadyFor(state, build.Version, policy.Channel, time.GetUtcNow()) is { } ready
                && Trusted())
            {
                Begin(state, ready, build.Version);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) // As a check: logged, never the updater's end nor a control handler's.
        {
            say($"thermi could not switch to the version ready: {ex.Message}", EventLogEntryType.Warning);
        }
    }

    // After OnStart returned, so the watchdog may stop the service, or once a check under way is done.
    private async Task SwitchReadyAsync(CancellationToken stop)
    {
        await Busy.WaitAsync(stop);
        try
        {
            SwitchReady();
        }
        finally
        {
            Busy.Release();
        }
    }

    private void Begin(UpdateState state, ReleaseVersion to, ReleaseVersion self, bool back = false)
    {
        Switching?.Invoke();
        _switcher.Begin(state, to, self, back);
    }

    private bool Trusted()
    {
        if (folder.Trusted())
        {
            return true;
        }

        say($"{folder.Top} is not a folder only its owners change, so thermi does not update.", EventLogEntryType.Error);
        return false;
    }
}
