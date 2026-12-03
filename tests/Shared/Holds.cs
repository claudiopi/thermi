using System.Diagnostics.CodeAnalysis;

namespace Thermi.Tests.Shared;

/// <summary>
/// What the run's containers hold of the PC's, by name: the first to hold one takes it, and when the last lets go, it goes
/// if the run took it. Taking and going run one at a time, so one held again while it goes is taken again after.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "One a run holds as long as it runs, whose turn nothing waits on after")]
internal sealed class Holds
{
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Dictionary<string, (Task<bool> Taken, int Holders)> _held = new(StringComparer.Ordinal);

    /// <summary>Holds <paramref name="name"/>, which <paramref name="take"/> takes, true when the run made it.</summary>
    public async Task HoldAsync(string name, Func<CancellationToken, Task<bool>> take, CancellationToken cancel)
    {
        Task<bool> taken;
        lock (_lock)
        {
            taken = _held.TryGetValue(name, out var held) ? held.Taken : InTurnAsync(() => take(cancel), cancel);
            _held[name] = (taken, held.Holders + 1);
        }

        try
        {
            await taken.ConfigureAwait(false);
        }
        catch
        {
            await LetGoAsync(name, () => Task.CompletedTask).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Lets go of <paramref name="name"/>, which <paramref name="drop"/> removes once no one holds it.</summary>
    public async Task LetGoAsync(string name, Func<Task> drop)
    {
        Task<bool> taken;
        lock (_lock)
        {
            var held = _held[name];
            if (held.Holders > 1)
            {
                _held[name] = held with { Holders = held.Holders - 1 };
                return;
            }

            _held.Remove(name);
            taken = held.Taken;
        }

        if (taken.IsCompletedSuccessfully && taken.Result)
        {
            await InTurnAsync(async () => { await drop().ConfigureAwait(false); return true; }, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task<bool> InTurnAsync(Func<Task<bool>> work, CancellationToken cancel)
    {
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }
}
