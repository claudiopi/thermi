using System.Text;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Sensors;
using Thermi.Core.Translations;

namespace Thermi.App.Fans;

/// <summary>
/// What the settings window's Fans page asks: each message checked as the service's door checks it, sent, and the answer
/// made the page by Core, each fan named in the window's language and by the person's names. A host with no fans is one
/// whose OS thermi sets none of, as a Mac.
/// </summary>
internal sealed class WindowFans(IFans? fans, Func<Snapshot?> shown, Func<(Texts Texts, IReadOnlyDictionary<string, string>? Own)> names)
{
    private static readonly FanMessage Read = new(FanMessageKind.Read);

    public Task<FansPageView> ViewAsync() => AskAsync(Read);

    /// <summary>
    /// A fan's choice. A curve goes to each fan sharing it too; any other choice leaves them the curve, each its own. Any
    /// set refused says so, though a later one passes.
    /// </summary>
    public async Task<FansPageView> SetAsync(string fan, FanChoice choice)
    {
        var now = fans is { Blocked: null } ? await fans.AskAsync(Read) : null;
        var sharing = now is null ? [] : FansPage.Sharing(now, fan);
        var view = await AskAsync(new FanMessage(FanMessageKind.Set) { Control = fan, Choice = choice });
        var refused = view.Refused;
        foreach (var other in refused ? [] : sharing)
        {
            var kept = now!.Fans.First(each => each.Id == other).Choice with { Shares = null };
            var shared = choice.Mode == FanMode.Curve ? choice with { Shares = fan } : kept;
            view = await AskAsync(new FanMessage(FanMessageKind.Set) { Control = other, Choice = shared });
            refused |= view.Refused;
        }

        return view with { Refused = refused };
    }

    public Task<FansPageView> PumpAsync(string fan) => AskAsync(new FanMessage(FanMessageKind.Pump) { Control = fan });

    public Task<FansPageView> AgreeAsync(string fan) => AskAsync(new FanMessage(FanMessageKind.Agree) { Control = fan });

    public Task<FansPageView> GiveBackAsync() => AskAsync(new FanMessage(FanMessageKind.GiveBack));

    /// <summary>
    /// The switch's change behind the OS's prompt; turning control on where a fan offered waits for its calibration asks
    /// for the calibration instead, which turns control on too, so one prompt does both.
    /// </summary>
    public async Task<FanSwitchAnswer> SwitchAsync(FanSwitchAsk ask)
    {
        if (fans is null || fans.Blocked is not null)
        {
            return FanSwitchAnswer.Failed;
        }

        if (ask == FanSwitchAsk.On && await fans.AskAsync(Read) is { } now && FansPage.WaitsForCalibration(now))
        {
            ask = FanSwitchAsk.Calibrate;
        }

        return await fans.SwitchAsync(ask);
    }

    private async Task<FansPageView> AskAsync(FanMessage message)
    {
        if (fans is null || fans.Blocked is not null)
        {
            var (texts, own) = names();
            return FansPage.Of(null, fans?.Blocked ?? FansBlocked.Mac, shown(), texts: texts, own: own);
        }

        // A message the door would refuse is never sent, and one the service refused answers no fans: either way the page
        // reads them again, and says the change was refused.
        var valid = FanMessage.Parse(Encoding.UTF8.GetBytes(message.Write())).Message is not null;
        var answer = valid ? await fans.AskAsync(message) : null;
        var refused = answer is null && message.Kind != FanMessageKind.Read;
        if (refused)
        {
            answer = await fans.AskAsync(Read);
        }

        var (words, mine) = names();
        return FansPage.Of(answer, null, shown(), fans.OffersDriver, words, mine) with { Refused = refused && answer is not null };
    }
}
