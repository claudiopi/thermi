using Thermi.Core.Frames;

namespace Thermi.App.Window;

internal partial class PageBridge
{
    public Task<IReadOnlyList<RunningApp>> RunningApps() => Ready(() => RunningApp.Of(_host.RunningApps()));
}
