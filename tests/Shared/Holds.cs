namespace Thermi.Tests.Shared;

/// <summary>
/// What the run's tests hold of the PC's in common, by name: the first to hold one takes it, the others share that, and when
/// the last lets go, it goes if the run made it. One held again while it goes is taken again once it went.
/// </summary>
internal sealed class Holds
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (Task<bool> Taken, int Holders)> _held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _going = new(StringComparer.Ordinal);

    /// <summary>
    /// Holds <paramref name="name"/>, which <paramref name="take"/> takes, true when it made it, once for every holder: on no
    /// test's token, which ends only that test's wait. A holder that gives up waits for the take to end, as it may run in what
    /// the holder ends after, and lets go as <see cref="LetGoAsync"/> does, with <paramref name="drop"/>.
    /// </summary>
    public async Task HoldAsync(string name, Func<Task<bool>> take, Func<Task> drop, CancellationToken cancel)
    {
        Task<bool> taken;
        lock (_lock)
        {
            var (shared, holders) = _held.GetValueOrDefault(name);
            taken = shared ?? TakeAsync(_going.GetValueOrDefault(name) ?? Task.CompletedTask, take);
            _held[name] = (taken, holders + 1);
        }

        try
        {
            await taken.WaitAsync(cancel).ConfigureAwait(false);
        }
        catch
        {
#pragma warning disable VSTHRD003 // The take this hold shares, begun under the lock, on no UI's thread: this only waits for its end.
            await Task.WhenAny(taken).ConfigureAwait(false);
#pragma warning restore VSTHRD003
            await LetGoAsync(name, drop).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Lets go of <paramref name="name"/>, which <paramref name="drop"/> removes once no one holds it.</summary>
    public Task LetGoAsync(string name, Func<Task> drop)
    {
        lock (_lock)
        {
            var held = _held[name];
            if (held.Holders > 1)
            {
                _held[name] = held with { Holders = held.Holders - 1 };
                return Task.CompletedTask;
            }

            // Set as the entry goes, under the same lock, so a hold that comes next takes only after it.
            _held.Remove(name);
#pragma warning disable VSTHRD103 // A take that ended, as every holder waits for it before it lets go: its result blocks nothing.
            var going = held.Taken.IsCompletedSuccessfully && held.Taken.Result ? drop() : Task.CompletedTask;
#pragma warning restore VSTHRD103
            _going[name] = going;
            return going;
        }
    }

    private static async Task<bool> TakeAsync(Task going, Func<Task<bool>> take)
    {
#pragma warning disable VSTHRD003 // The last let-go's removal, begun under the lock, on no UI's thread: this only waits for its end.
        await Task.WhenAny(going).ConfigureAwait(false);
#pragma warning restore VSTHRD003
        return await take().ConfigureAwait(false);
    }

}
