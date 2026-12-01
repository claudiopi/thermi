extern alias sensors;

using sensors::Thermi.Sensors.Windows.Install;

namespace Thermi.Windows.Tests.Updates;

/// <summary>
/// The service manager and registry as the install and the logs' setup change them: an image path per service, set only
/// when a step is taken, and whether Windows keeps the service's dumps.
/// </summary>
internal sealed class FakeSystem : ISystemSetup
{
    public Dictionary<string, string> Images { get; } = [];

    public HashSet<string> Sources { get; } = [];

    public string? Fails { get; set; }

    public InstalledApp? Shown { get; set; }

    public bool Running { get; private set; } = true;

    public bool Ended { get; private set; }

    /// <summary>The folder the dumps' keys name, or null where there are none.</summary>
    public string? DumpFolder { get; set; }

    public bool Dumps => DumpFolder is not null;

    public string? ImagePath(string service) => Images.GetValueOrDefault(service);

    public void Sc(params string[] arguments)
    {
        if (arguments[0] == Fails)
        {
            throw new SetupRefusedException($"{arguments[0]} refused");
        }

        if (arguments[0] is "create" or "config")
        {
            Images[arguments[1]] = arguments[3];
        }
        else if (arguments[0] == "delete")
        {
            Images.Remove(arguments[1]);
        }
    }

    public void Stop(string service) => Running = false;

    public void Start(string service) => Running = true;

    public void Environment(string service, IReadOnlyList<string> variables)
    {
        if (Fails == "environment")
        {
            throw new UnauthorizedAccessException("the service's key refused");
        }
    }

    public void EventSource(string service, bool registered)
    {
        if (registered)
        {
            Sources.Add(service);
        }
        else
        {
            Sources.Remove(service);
        }
    }

    void ISystemSetup.Dumps(string? folder) =>
        DumpFolder = Fails == "dumps" ? throw new UnauthorizedAccessException("Access to the registry key is denied.") : folder;

    public InstalledApp? App() => Shown;

    public void App(InstalledApp? app, string top) => Shown = app;

    public void StartAtSignIn(string top, bool on)
    {
        // The machine's install leaves it to Active Setup.
    }

    public void EndPrograms(string top) => Ended = true;
}
