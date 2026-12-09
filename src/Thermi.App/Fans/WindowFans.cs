using System.Text;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Sensors;

namespace Thermi.App.Fans;

/// <summary>
/// What the settings window's Fans page asks: each message checked as the service's door checks it, sent, and the answer
/// made the page by Core. A host with no fans is one whose OS thermi sets none of, as a Mac.
/// </summary>
internal sealed class WindowFans(IFans? fans, Func<Snapshot?> shown)
{
    private static readonly FanMessage Read = new(FanMessageKind.Read);

    public Task<FansPageView> ViewAsync() => AskAsync(Read);

    /// <summary>A fan's choice; with no fan, the choice of all; with no choice, the fan back to the choice of all.</summary>
    public Task<FansPageView> SetAsync(string? fan, FanChoice? choice) =>
        AskAsync(
            fan is null ? new FanMessage(FanMessageKind.All) { Choice = choice }
            : choice is null ? new FanMessage(FanMessageKind.Same) { Control = fan }
            : new FanMessage(FanMessageKind.Set) { Control = fan, Choice = choice });

    public Task<FansPageView> PumpAsync(string fan) => AskAsync(new FanMessage(FanMessageKind.Pump) { Control = fan });

    public Task<FansPageView> GiveBackAsync() => AskAsync(new FanMessage(FanMessageKind.GiveBack));

    public Task<FanSwitchAnswer> SwitchAsync(FanSwitchAsk ask) =>
        fans is null || fans.Blocked is not null ? Task.FromResult(FanSwitchAnswer.Failed) : fans.SwitchAsync(ask);

    private async Task<FansPageView> AskAsync(FanMessage message)
    {
        if (fans is null || fans.Blocked is not null)
        {
            return FansPage.Of(null, fans?.Blocked ?? FansBlocked.Mac, null);
        }

        if (FanMessage.Parse(Encoding.UTF8.GetBytes(message.Write())).Message is null)
        {
            throw new ArgumentException("The service's door refuses this fans' message.", nameof(message));
        }

        // A message refused answers no fans, so the page reads them again.
        var answer = await fans.AskAsync(message);
        if (answer is null && message.Kind != FanMessageKind.Read)
        {
            answer = await fans.AskAsync(Read);
        }

        return FansPage.Of(answer, null, shown());
    }
}
