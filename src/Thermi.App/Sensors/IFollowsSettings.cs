using Thermi.Core.Settings;

namespace Thermi.App.Sensors;

/// <summary>A feed whose readings depend on the settings, as the ping's host or which apps FPS reads, and follows them.</summary>
public interface IFollowsSettings
{
    /// <summary>Follows the settings <paramref name="settings"/> gives, read as each snapshot is made; with null, the defaults.</summary>
    void Follow(Func<ThermiConfig?>? settings);
}
