using System.Text.Json;

namespace Thermi.Core.Fans;

/// <summary>
/// The service's answer to a fans' read, which the page, <c>thermi-cli fans</c> and both services share: whether fan
/// control is on, the known fan program running, if one is, and every fan.
/// </summary>
public sealed record FanView(bool On)
{
    public IReadOnlyList<FanViewFan> Fans { get; init; } = [];

    /// <summary>The known fan program running, by its name, while every fan is given back to it.</summary>
    public string? Program { get; init; }

    /// <summary>
    /// The controls a run of thermi held before it ended that the board no longer shows, after it was opened again three
    /// times: each stays as that run left it until the PC restarts, which the page asks for.
    /// </summary>
    public IReadOnlyList<string> Lost { get; init; } = [];

    public string Write() => JsonSerializer.Serialize(this, FansJson.Default.FanView);

    /// <summary>The answer read from its text, or null for one broken.</summary>
    public static FanView? Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, FansJson.Default.FanView);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// A fan as a read answers it: its control's id and name, its speed and duty now, its choice and the curve it runs, its
/// floor and where it stands, its stall's mark, and why it is not offered, where it is not.
/// </summary>
public sealed record FanViewFan(string Id, string Name)
{
    /// <summary>Its speed in RPM, or null where it reads nothing.</summary>
    public double? Speed { get; init; }

    /// <summary>Its duty in percent as read back, or null where it reads nothing.</summary>
    public double? Duty { get; init; }

    public FanChoice Choice { get; init; } = FanChoice.Auto;

    /// <summary>The points it runs: its own curve's, or its preset's against its part's limit; null for Auto and a fixed duty.</summary>
    public IReadOnlyList<CurvePoint>? Curve { get; init; }

    /// <summary>The least duty thermi sets it to, or null for a fan not calibrated yet.</summary>
    public double? Floor { get; init; }

    public FanState State { get; init; } = FanState.Auto;

    public bool Pump { get; init; }

    /// <summary>The stall's mark, which only a new calibration takes off.</summary>
    public bool Stalled { get; init; }

    /// <summary>Why thermi does not set it, or null where it may.</summary>
    public FanRefusal? Refusal { get; init; }
}
