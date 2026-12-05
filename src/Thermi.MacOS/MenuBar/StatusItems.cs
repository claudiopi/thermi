using System.Runtime.InteropServices;
using Thermi.App.Gestures;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.MacOS.Logging;
using Thermi.MacOS.Overlay;
using Thermi.MacOS.Painting;

namespace Thermi.MacOS.MenuBar;

/// <summary>
/// thermi's icon and the items' tray icons as the menu bar's items, as Windows' tray shows them: Core's
/// <see cref="TrayScene"/>, each item set again only when <see cref="TrayRefresh"/> says it changed. thermi's icon is its
/// mark, one color that macOS tints for the menu bar while the sensors are stopped and under Increase contrast; an item's
/// is its characters in their level's color. macOS keeps where the person put each by its name, across restarts. A click
/// does what <see cref="TrayPresses"/> says: on thermi's icon it shows the overlays it hid, or opens its menu, as a
/// Control-click always does; on an item's, its overlay's menu on that item. On AppKit's main thread.
/// </summary>
internal sealed class StatusItems(OverlayParts parts, MacMenus menus) : IDisposable
{
    // The menu bar's icons' side, in points, which the mark fills with its own margin, as a tray's icon.
    private const double Side = 22;

    // Between an item and its menu, in points, as the menu bar's own menus open.
    private const double Gap = 4;

    // NSVariableStatusItemLength: an item as wide as what it shows.
    private static readonly NFloat Variable = -1;

    private readonly Dictionary<Guid, NSStatusItem> _items = [];
    private TrayRefresh _refresh = new();
    private IReadOnlyList<TrayIcon> _shown = [];
    private double _scale;

    // The menu last shown, which AppKit holds no longer than its items' clicks need it.
    private NSMenu? _menu;

    // The values' font and their attributes in each color, held: an item's text changes as often as its value.
    private readonly Dictionary<Rgb, (NSColor Color, NSStringAttributes Attributes)> _attributes = [];
    private NSFont? _font;

    public void Refresh(ThermiConfig config, TrayInput input)
    {
        var icons = TrayScene.Of(config, input);
        var update = _refresh.Next(icons);
        var scale = parts.Screens().Monitors.Select(monitor => monitor.Backing).DefaultIfEmpty(2).Max();
        var redrawn = Math.Abs(scale - _scale) > 0.001 ? icons : update.Redrawn;
        _scale = scale;
        foreach (var gone in update.Removed)
        {
            if (_items.Remove(gone, out var item))
            {
                NSStatusBar.SystemStatusBar.RemoveStatusItem(item);
                item.Dispose();
            }
        }

        foreach (var icon in redrawn)
        {
            Show(icon);
        }

        foreach (var icon in update.Retipped)
        {
            Tip(icon);
        }

        // Only the colors shown now stay held, so a color dragged across the settings' picker leaves none behind.
        var shown = icons.Select(icon => icon.Color).ToHashSet();
        Forget(_attributes.Keys.Where(color => !shown.Contains(color)).ToList());
        _shown = icons;
    }

    public void Dispose()
    {
        foreach (var item in _items.Values)
        {
            NSStatusBar.SystemStatusBar.RemoveStatusItem(item);
            item.Dispose();
        }

        _items.Clear();
        _refresh = new TrayRefresh();
        _menu?.Dispose();
        Forget([.. _attributes.Keys]);
        _font?.Dispose();
    }

    private void Forget(List<Rgb> colors)
    {
        foreach (var gone in colors)
        {
            if (_attributes.Remove(gone, out var held))
            {
                held.Attributes.Dictionary.Dispose();
                held.Color.Dispose();
            }
        }
    }

    private void Show(TrayIcon icon)
    {
        var fresh = !_items.ContainsKey(icon.Id);
        if (!_items.TryGetValue(icon.Id, out var item))
        {
            item = NSStatusBar.SystemStatusBar.CreateStatusItem(Variable);
            item.AutosaveName = icon.Name;
            var id = icon.Id;
            if (item.Button is { } made)
            {
                made.Activated += (_, _) => Clicked(id);
            }

            _items[id] = item;
        }

        if (item.Button is not { } button)
        {
            return;
        }

        parts.Log.MenuBarItemDrawn(icon.Name, fresh);

        // The button keeps what it shows, so what is made here goes once it is handed over.
        if (icon.Mark is { } mark)
        {
            using var image = Marked(mark, icon.Color);
            button.Image = image;
            button.Title = "";
        }
        else
        {
            using var title = new NSAttributedString(icon.Text ?? "", Attributes(icon.Color));
            button.Image = null;
            button.AttributedTitle = title;
        }

        Tip(icon);
    }

    // Its tooltip, which VoiceOver reads as the name of an icon with no text, as Narrator reads it on Windows.
    private void Tip(TrayIcon icon)
    {
        if (_items.TryGetValue(icon.Id, out var item) && item.Button is { } button)
        {
            button.ToolTip = icon.Tooltip;
            if (button.Image is { } image)
            {
                image.AccessibilityDescription = icon.Tooltip;
            }
        }
    }

    // A press reaches thermi as the action of the item's button, which a click, the keyboard after Control-F8 and VoiceOver
    // all send. A menu opens once the press is done, so neither a click nor VoiceOver waits on the menu while it is open.
    private void Clicked(Guid id)
    {
        if (_shown.FirstOrDefault(icon => icon.Id == id) is not { } icon)
        {
            return;
        }

        var control = NSApplication.SharedApplication.CurrentEvent is { } now && now.ModifierFlags.HasFlag(NSEventModifierMask.ControlKeyMask);
        var press = icon.ItemId is null && !control ? TrayPress.Activate : TrayPress.Menu;
        switch (TrayPresses.Of(icon.ItemId, press, parts.Visibility))
        {
            case TrayAnswer.Paint:
                parts.RequestPaint();
                break;
            case TrayAnswer.Menu:
                parts.Post(() => Open(id, icon.ItemId));
                break;
            case TrayAnswer.Settings:
                parts.OpenSettings(TrayScene.OverlayOf(parts.Settings.Config, icon.ItemId), icon.ItemId);
                break;
            case TrayAnswer.None:
            default:
                break;
        }
    }

    // The item's own menu, under it, as the menu bar's other items open theirs.
    private void Open(Guid id, string? itemId)
    {
        if (!_items.TryGetValue(id, out var item) || item.Button is not { } button)
        {
            return;
        }

        _menu?.Dispose();
        _menu = menus.Menu(itemId is null ? null : TrayScene.OverlayOf(parts.Settings.Config, itemId), itemId, fromTray: true);
        _ = PoppedMenu.Pop(parts, _menu, menu => menu.PopUpMenu(null, new CGPoint(0, button.Bounds.Height + Gap), button));
    }

    // The mark at the menu bar's scale, as a template that macOS tints for the menu bar where it is one color.
    private NSImage Marked(MarkState mark, Rgb color)
    {
        var template = mark is MarkState.Stopped or MarkState.HighContrast;
        var pixels = (int)Math.Round(Side * _scale);
        using var picture = new Picture(pixels, pixels, Picture.Srgb);
        MarkPainter.Draw(picture, mark, template ? new Rgb(0, 0, 0) : color, pixels);
        using var image = picture.Image();
        return new NSImage(image, new CGSize(Side, Side)) { Template = template };
    }

    // Semibold, as Windows' Bahnschrift, at the size of the menu bar's own text.
    private NSStringAttributes Attributes(Rgb color)
    {
        if (!_attributes.TryGetValue(color, out var held))
        {
            _font ??= NSFont.SystemFontOfSize(NSFont.SystemFontSize, NSFontWeight.Semibold)
                ?? throw new InvalidOperationException("AppKit has no system font.");
            var drawn = Color(color);
            held = (drawn, new NSStringAttributes { Font = _font, ForegroundColor = drawn });
            _attributes[color] = held;
        }

        return held.Attributes;
    }

    private static NSColor Color(Rgb color)
    {
        using var srgb = new CGColor(Picture.Srgb, [color.R / (NFloat)255, color.G / (NFloat)255, color.B / (NFloat)255, 1]);
        return NSColor.FromCGColor(srgb) ?? throw new InvalidOperationException("AppKit made no color of CoreGraphics' own.");
    }
}
