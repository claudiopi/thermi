namespace Thermi.Sensors.Windows.Install;

/// <summary>
/// What an install changes in Windows beyond thermi's folder: the services, their log source, Windows' local dumps of the
/// service, Installed apps and the programs that run.
/// </summary>
internal interface ISystemSetup
{
    /// <summary>The service's image path, or null when there is no such service.</summary>
    string? ImagePath(string service);

    /// <summary>Runs the service manager's <c>sc.exe</c>; throws <see cref="SetupRefusedException"/> when it refuses.</summary>
    void Sc(params string[] arguments);

    /// <summary>Stops the service and waits for it, when there is one.</summary>
    void Stop(string service);

    void Start(string service);

    /// <summary>The variables the service alone runs with, in its own key, so deleting the service removes them.</summary>
    void Environment(string service, IReadOnlyList<string> variables);

    void EventSource(string service, bool registered);

    /// <summary>
    /// Windows Error Reporting's local dumps of <c>thermi-sensors.exe</c>, machine-wide, in <paramref name="folder"/>, the one
    /// the setup checked, by its full path, which no process's environment changes; or with null none
    /// (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md).
    /// </summary>
    void Dumps(string? folder);

    /// <summary>thermi's entry in Installed apps: the MSI it uninstalls through and the version it shows, or null.</summary>
    InstalledApp? App();

    /// <summary>Writes thermi's entry in Installed apps, or with null removes it.</summary>
    void App(InstalledApp? app, string top);

    /// <summary>
    /// Turns on the start at sign-in of the launcher in <paramref name="top"/>, on a first install; with false, takes off
    /// that start only while it still names this launcher.
    /// </summary>
    void StartAtSignIn(string top, bool on);

    /// <summary>Ends every thermi program that runs from <paramref name="top"/>, in every session, but this process.</summary>
    void EndPrograms(string top);
}

/// <summary>thermi's entry in Installed apps: the MSI's product code, which uninstalls it, and the version shown.</summary>
internal sealed record InstalledApp(string Product, string Version);
