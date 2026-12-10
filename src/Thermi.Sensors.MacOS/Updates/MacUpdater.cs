using System.Security.Cryptography;
using Thermi.Core.Updates;
using Thermi.Sensors.Windows.Updates;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>
/// The Mac service's updater (docs/adr/0036-mac-updates-that-go-back.md): a minute after launchd starts the service, when an hour
/// passed since the last check, it reads the manifest of the channel the person follows as Windows' service does, and
/// downloads, checks and swaps in the app it offers at once, as a swap stops nothing running. With the person's switch off
/// it takes no step, and the one due waits for it to be on again (docs/adr/0042-one-switch-turns-updates-on-and-off.md).
/// A withdrawn version, or one that ends twice without stopping in its probation, goes back to the app kept, as on Windows.
/// It decides nothing itself, Core's <see cref="UpdatePlan"/> does, and nothing it meets ends the service: each failure
/// is said, and tried again at the next check.
/// </summary>
internal sealed class MacUpdater(MacUpdateBuild build, UpdateFolder folder, AppSwap swap, ManifestClient client, TimeProvider time, Action<string> say)
{
    /// <summary>How much free space a download needs, in zips: the zip and the app unpacked, which is larger than on Windows.</summary>
    public const int FreeSpace = 8;

    // launchd starts the service every hour to the second, a minute before the check it then makes: a check that
    // came this little short of an hour still counts as due, or every other start would skip one.
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(3);

    private volatile bool _holding;

    /// <summary>Whether a check is due or under way, which the service serves through rather than end idle with its socket unanswered.</summary>
    public bool Holding => _holding;

    // None while updates are off, so launchd's hourly start of a service with no client ends idle rather than wait for one.
    private bool Due(UpdateState state)
    {
        var now = time.GetUtcNow();
        return !Off(state) && (state.LastCheck is not { } last || now - last >= UpdateSchedule.Every - Slack || last > now);
    }

    /// <summary>
    /// What a start of launchd's makes of the runs before it, as Windows' service does as it starts: within ten minutes of
    /// an update, a second run of the new version that ended without stopping sends the Mac back to the app before, and the
    /// new version is never taken again. True once it went back, which the service, now the failed one's, makes way for.
    /// </summary>
    public async Task<bool> StartedAsync(CancellationToken stop)
    {
        if (!build.Built)
        {
            return false;
        }

        try
        {
            // A check run by hand writes the state it read as it ends, and may be mid-swap, so a start then goes uncounted.
            using var held = folder.Hold();
            if (held is null)
            {
                say($"thermi {build.Version} started while a check was under way, so this start is not counted in its probation.");
                return false;
            }

            var (state, step) = SwitchHealth.Started(folder.Read(), build.Version, time.GetUtcNow());
            folder.Write(state);
            return step == StartStep.RollBack && state.Previous is { } previous && await FailedProbationAsync(state, previous, stop);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            say($"thermi could not read its updates' state as it started: {ex.Message}");
            return false;
        }
    }

    /// <summary>Writes down that the service ended as asked, which is never a crash of the version on probation.</summary>
    public void Stopped()
    {
        try
        {
            using var held = folder.Hold();
            if (held is null)
            {
                say($"thermi {build.Version} stopped while a check was under way, which writes its own state as it ends.");
            }
            else if (folder.Read() is { Probation: not null } state)
            {
                folder.Write(SwitchHealth.Stopped(state));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            say($"thermi could not write down that its service stopped: {ex.Message}");
        }
    }

    /// <summary>
    /// A check a minute from now when one is due, and every hour after until <paramref name="served"/>: the first
    /// check holds the service until it is done, so a start of launchd's with no client still checks. With updates off,
    /// the check stays due and is looked at again each minute, holding the service no longer, so it runs within a minute
    /// of their being on again. True once the app was replaced, which the service, now the old one's, makes way for.
    /// </summary>
    public async Task<bool> RunAsync(CancellationToken served, CancellationToken stop)
    {
        if (!build.Built)
        {
            return false;
        }

        using var either = CancellationTokenSource.CreateLinkedTokenSource(served, stop);
        try
        {
            var state = folder.Read();
            var due = Due(state);
            _holding = due;
            var until = due ? stop : either.Token;
            var wait = due || Off(state) ? UpdateSchedule.FirstCheck : UpdateSchedule.Every;
            while (true)
            {
                await Task.Delay(wait, time, until);
                until = either.Token;
                var off = Off(folder.Read());
                if (!off && await CheckAsync(stop))
                {
                    return true;
                }

                _holding = false;
                wait = off ? UpdateSchedule.FirstCheck : UpdateSchedule.Every;
            }
        }
        catch (OperationCanceledException) when (either.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            say($"thermi could not read its updates' state, and checks at the service's next start: {ex.Message}");
            return false;
        }
        finally
        {
            _holding = false;
        }
    }

    /// <summary>
    /// One check of the channel the state names, none with updates off: true once the app was replaced. Never throws but
    /// for <paramref name="stop"/>.
    /// </summary>
    public async Task<bool> CheckAsync(CancellationToken stop)
    {
        _holding = true;
        try
        {
            using var held = folder.Hold();
            if (held is null)
            {
                say("thermi did not check for updates: another check is under way.");
                return false;
            }

            // The person's switch and channel are read under the lock, which the window holds as it writes them, so a
            // change takes effect at the next check with no restart. Off, nothing is written, so the check stays due.
            var read = folder.Read();
            if (Off(read))
            {
                say("thermi did not check for updates: they are turned off.");
                return false;
            }

            return await CheckHeldAsync(read, stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested) // Said; the next check tries again.
        {
            say($"thermi could not check for updates: {ex.Message}");
            return false;
        }
        finally
        {
            _holding = false;
        }
    }

    private async Task<bool> CheckHeldAsync(UpdateState read, CancellationToken stop)
    {
        folder.Sweep();
        var now = time.GetUtcNow();
        var channel = UpdatePolicy.OnMac(build.Built, read).Channel;
        var state = UpdateCheck.Begun(read, now, () => RandomNumberGenerator.GetInt32(100));
        folder.Write(state);

        // A check run by hand may have swapped the app this service still runs from: the new one checks from now on. The
        // check is written down first, so an app in place that answers no version is not met at every start of launchd's.
        if (!await swap.IsAsync(build.Version, stop))
        {
            say($"thermi {build.Version} makes way for the thermi.app now in place.");
            return true;
        }

        if (state.Installed != build.Version)
        {
            state = SwitchHealth.InstalledByHand(state, build.Version);
            folder.Write(state);
        }
        var envelope = await client.EnvelopeAsync(build.ManifestOf(channel), stop);
        var opened = envelope is null ? null : build.Open(envelope, state);
        var plan = opened?.Manifest is null ? null : UpdatePlan.Decide(state, opened, channel, Manifest.MacApp, now, build.ReleaseKeyHash);
        if (opened?.Manifest is null || plan is null || plan.Kind == PlanKind.Refuse)
        {
            say($"thermi refused the {channel} channel's manifest: {UpdateCheck.Refusal(envelope, opened, plan)}.");
            return false;
        }

        state = UpdateCheck.Taken(state, opened, channel, build.ReleaseKeyHash, now);
        folder.Write(state);
        var (next, swapped) = await CarryOutAsync(state, plan, opened.Manifest.Urgent, stop);
        folder.Write(next);
        return swapped;
    }

    // A Mac never holds a version ready, as it swaps at once, so none made ready under the channel the person left is ever switched to.
    private async Task<(UpdateState State, bool Swapped)> CarryOutAsync(UpdateState state, Plan plan, bool urgent, CancellationToken stop)
    {
        if (plan.Kind == PlanKind.Wait)
        {
            say($"{UpdateCheck.Waiting(state, plan)}.");
        }

        if (plan.Kind is not (PlanKind.Download or PlanKind.RollBack) || plan.Version is not { } version)
        {
            return (state with { Ready = null, ReadyUrgent = false }, false);
        }

        if (swap.Blocked() is { } blocked)
        {
            say($"thermi found {version}, and takes no update: {blocked}.");
            return (state, false);
        }

        if (plan is not { Kind: PlanKind.Download, Package: { } package })
        {
            return await RollBackAsync(state, version, stop);
        }

        // Refused for good, as this build would refuse every download of it.
        if (build.Team is null)
        {
            say($"thermi found {version}, and refused it: {AppSignature.NoTeam}.");
            return (state with { Refused = package.Sha256 }, false);
        }

        var stage = swap.Stage();
        try
        {
            return await InstallAsync(state, version, package, stage, urgent, stop);
        }
        finally
        {
            UpdateFolder.Delete(stage);
        }
    }

    // An app refused for what it holds stays refused, as a download again cannot change it; a failed download, or a
    // program that ran too long, is tried again. The release staples the notarization's ticket, so the signature's check
    // needs no network.
    private async Task<(UpdateState State, bool Swapped)> InstallAsync(
        UpdateState state, ReleaseVersion version, Package package, string stage, bool urgent, CancellationToken stop)
    {
        if (new DriveInfo(stage).AvailableFreeSpace < package.Size * FreeSpace)
        {
            say($"thermi found {version}, and waits for {FreeSpace} times its zip's {package.Size} bytes free.");
            return (state, false);
        }

        say($"thermi found {version}, and downloads it.");
        await using var zip = folder.Download();
        if (await client.FetchAsync(package, zip, stop) is { } failed)
        {
            say($"thermi could not download {version}, and tries at the next check: {failed}.");
            return (state, false);
        }

        var refused = AppUnpacker.Unpack(zip, stage) is { } broken ? new Refusal(broken, ForTheApp: true) : await swap.CheckAsync(stage, version, stop);
        if (refused is not null)
        {
            say($"thermi refused {version}: {refused.Why}. Nothing installed changed{(refused.ForTheApp ? "" : ", and it tries at the next check")}.");
            return (refused.ForTheApp ? state with { Refused = package.Sha256 } : state, false);
        }

        return await SwapInAsync(state, version, package, stage, urgent);
    }

    // The switch is written down before the swap, as Windows' is before it starts the new service: when the service dies
    // in the swap, the new version's next start finishes it on probation, and the old one's counts it cut.
    private async Task<(UpdateState State, bool Swapped)> SwapInAsync(UpdateState state, ReleaseVersion version, Package package, string stage, bool urgent)
    {
        var begun = SwitchHealth.Begin(state, version);
        folder.Write(begun);
        var (refused, inPlace, kept) = await swap.SwapAsync(stage, version);
        if (refused is not null)
        {
            // Left in place, it is on probation from its first start, which goes back to the app kept when it fails.
            if (inPlace)
            {
                say($"thermi {version} stays in place on probation: {refused.Why}.");
                return (begun, true);
            }

            say($"thermi refused {version}: {refused.Why}.");
            return (refused.ForTheApp ? state with { Refused = package.Sha256 } : state, false);
        }

        say($"thermi {version} replaced {state.Installed}, which {(kept ? "is kept to go back to" : "could not be kept")}.");

        // This service ends as asked, which is no crash of the version now on probation.
        var done = SwitchHealth.Done(begun, time.GetUtcNow());
        return (SwitchHealth.Stopped(done with { Previous = kept ? done.Previous : null, InstalledUrgent = urgent }), true);
    }

    private bool Off(UpdateState state) => UpdatePolicy.OnMac(build.Built, state).OffByChoice;

    private async Task<bool> FailedProbationAsync(UpdateState state, ReleaseVersion previous, CancellationToken stop)
    {
        if (swap.Blocked() is { } blocked)
        {
            say($"thermi {build.Version} ended twice without stopping since its update, and cannot go back to {previous}: {blocked}.");
            return false;
        }

        say($"thermi {build.Version} ended twice without stopping since its update, so the Mac goes back to {previous}.");
        var (next, back) = await GoBackAsync(state, previous, stop);
        folder.Write(next);
        return back;
    }

    private async Task<(UpdateState State, bool Swapped)> RollBackAsync(UpdateState state, ReleaseVersion previous, CancellationToken stop)
    {
        say($"thermi {state.Installed} was withdrawn, so the Mac goes back to {previous}.");
        return await GoBackAsync(state, previous, stop);
    }

    // The version left is never taken again. As for an update, the switch is written down before the swap, so the app
    // kept finishes going back when the service dies in it.
    private async Task<(UpdateState State, bool Back)> GoBackAsync(UpdateState state, ReleaseVersion previous, CancellationToken stop)
    {
        var refused = await swap.CheckKeptAsync(previous, stop);
        var begun = SwitchHealth.Begin(state, previous, back: true);
        if (refused is null)
        {
            folder.Write(begun);
            refused = await swap.SwapBackAsync(previous);
        }

        if (refused is not null)
        {
            say($"thermi could not go back to {previous}: {refused.Why}.");
            return (state, false);
        }

        return (SwitchHealth.Done(begun, time.GetUtcNow()), true);
    }
}
