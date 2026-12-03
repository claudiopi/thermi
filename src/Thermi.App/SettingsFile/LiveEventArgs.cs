using Thermi.Core.Messages;

namespace Thermi.App.SettingsFile;

/// <summary>An edit of the window's as it shows, or that its edits up to a time landed, as the overlay is told it.</summary>
internal sealed class LiveEventArgs(Live live) : EventArgs
{
    public Live Live => live;
}
