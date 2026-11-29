namespace Thermi.Core.Tray;

/// <summary>Where the overlay's lock is: offering the driver's fix, running it behind its one prompt, or after a refused prompt.</summary>
public enum DriverFixState
{
    Offered,
    Running,

    /// <summary>The prompt was refused, which changed nothing: a click tries again.</summary>
    Refused,
}

/// <summary>
/// The driver's fix the overlay's lock offers: thermi's driver, or in a per-user install, which has neither the service
/// nor the driver, thermi installed for everyone, which brings both (docs/adr/0016-admin-on-demand.md); and where its run is.
/// </summary>
public sealed record DriverOffer(bool ForEveryone, DriverFixState State = DriverFixState.Offered)
{
    public static DriverOffer Driver { get; } = new(ForEveryone: false);
}
