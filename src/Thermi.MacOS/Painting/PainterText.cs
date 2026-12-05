using System.Runtime.InteropServices;
using CoreFoundation;
using CoreText;
using ObjCRuntime;
using Thermi.Core.Look;
using Thermi.Core.Painting;
using Thermi.Core.Settings;

namespace Thermi.MacOS.Painting;

/// <summary>A text as CoreText lays it out: its width and height, and its baseline from its top, in pixels.</summary>
internal readonly record struct TextSize(double Width, double Height, double Baseline);

/// <summary>A font the painter draws with: AppKit's, which CoreText draws as its own, as the two are one object.</summary>
internal sealed class PainterFont : IDisposable
{
    public PainterFont(NSFont font)
    {
        Font = font;
        Text = Runtime.GetINativeObject<CTFont>(font.Handle, owns: false) ?? throw new InvalidOperationException("AppKit's font is no font of CoreText's.");
        Attributes = new CTStringAttributes { Font = Text, ForegroundColorFromContext = true }.Dictionary;
    }

    public NSFont Font { get; }

    public CTFont Text { get; }

    /// <summary>What a text is laid out in: the font, in the context's fill, so one line draws in every color an effect needs.</summary>
    public NSDictionary Attributes { get; }

    public void Dispose()
    {
        Attributes.Dispose();
        Text.Dispose();
        Font.Dispose();
    }
}

/// <summary>
/// The labels', values' and tags' fonts of one look at one scale, the Mac's own faces in place of Windows', and what
/// measures and draws text with them on a CoreGraphics context. CoreText neither hints nor smooths onto a picture with no
/// background, so a text measures in step with the scale and draws alike on the screen's picture and the preview's.
/// </summary>
internal sealed partial class PainterText(StyleFont font, TextStyle label, TextStyle value, double scale) : IDisposable
{
    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreTextLibrary = "/System/Library/Frameworks/CoreText.framework/CoreText";

    private readonly double _scale = scale;


    /// <summary>The look whose text effect and colors the next texts are drawn in.</summary>
    public required OverlayLook Look { get; set; }

    public PainterFont Label { get; } = Describe(font, label, scale);

    public PainterFont Value { get; } = Describe(font, value, scale);

    public PainterFont Tag { get; } = Describe(font, new TextStyle(label.Size * PaintSizes.TagShare, TextWeight.Regular), scale);

    /// <summary>How wide <paramref name="text"/> draws in the font of <paramref name="role"/>, for Core's <see cref="PaintLayout"/>.</summary>
    public double Width(string text, TextRole role) => Measure(text, role switch
    {
        TextRole.Label => Label,
        TextRole.Tag => Tag,
        TextRole.Value or _ => Value,
    }).Width;

    public static TextSize Measure(string text, PainterFont font)
    {
        using var line = Line(text, font);
        var width = line.GetTypographicBounds(out var ascent, out var descent, out _);
        return new TextSize(width, ascent + descent, ascent);
    }

    /// <summary>
    /// Draws <paramref name="text"/> with its left middle at <paramref name="x"/>, <paramref name="y"/>, in the look's text
    /// effect, unless <paramref name="plain"/>, and gives where it ends.
    /// </summary>
    public double Draw(CGContext cr, string text, PainterFont font, Rgb color, double x, double y, bool plain = false)
    {
        var look = Look;
        var effect = plain ? TextEffect.None : look.Effect;
        using var line = Line(text, font);
        var width = line.GetTypographicBounds(out var ascent, out var descent, out _);
        var baseline = y - ((ascent + descent) / 2) + ascent;
        if (effect == TextEffect.Outline)
        {
            cr.SaveState();
            cr.SetTextDrawingMode(CGTextDrawingMode.Stroke);
            cr.SetLineWidth((NFloat)(2 * OverlayLook.OutlineWidth * _scale));
            cr.SetLineJoin(CGLineJoin.Round);
            PainterShapes.Stroke(cr, look.OutlineColor);
            DrawAt(cr, line, x, baseline);
            cr.RestoreState();
        }
        else if (effect == TextEffect.Shadow)
        {
            PainterShapes.Fill(cr, look.Pills.Outer, PaintSizes.ShadowAlpha / 255.0);
            DrawAt(cr, line, x + _scale, baseline + _scale);
        }

        PainterShapes.Fill(cr, color);
        DrawAt(cr, line, x, baseline);
        return x + width;
    }

    public void Dispose()
    {
        Label.Dispose();
        Value.Dispose();
        Tag.Dispose();
    }

    private static void DrawAt(CGContext cr, CTLine line, double x, double baseline)
    {
        cr.TextPosition = new CGPoint(x, baseline);
        line.Draw(cr);
    }

    // CoreFoundation's attributed string, not NSAttributedString: a wrapper per text drawn would keep a GC handle.
    private static CTLine Line(string text, PainterFont font)
    {
        var characters = CFString.CreateNative(text);
        var attributed = CreateAttributedString(IntPtr.Zero, characters, font.Attributes.Handle);
        CFString.ReleaseNative(characters);
        if (attributed == IntPtr.Zero)
        {
            throw new InvalidOperationException("CoreFoundation made no attributed string of a text.");
        }

        var line = CreateLine(attributed);
        Release(attributed);
        return Runtime.GetINativeObject<CTLine>(line, owns: true) ?? throw new InvalidOperationException("CoreText laid out no line of a text.");
    }

    // Segoe UI, Bahnschrift and Consolas are Windows' faces, which a Mac has only when someone installed them: each is the
    // Mac's own face that reads alike, San Francisco, its condensed width, and its monospaced one.
    private static PainterFont Describe(StyleFont font, TextStyle text, double scale)
    {
        var size = (NFloat)(text.Size * scale);
        var weight = text.Weight switch
        {
            TextWeight.Regular => NSFontWeight.Regular,
            TextWeight.Semibold => NSFontWeight.Semibold,
            TextWeight.Bold => NSFontWeight.Bold,
            _ => throw new ArgumentOutOfRangeException(nameof(text), text.Weight, "Unknown weight."),
        };
        var face = font switch
        {
            StyleFont.Segoe => NSFont.SystemFontOfSize(size, weight),
            StyleFont.Bahnschrift => NSFont.SystemFontOfSize(size, weight, (NFloat)NSFontWidth.Condensed),
            StyleFont.Consolas => NSFont.MonospacedSystemFont(size, weight),
            _ => throw new ArgumentOutOfRangeException(nameof(font), font, "Unknown font."),
        };
        return new PainterFont(face ?? throw new InvalidOperationException($"AppKit has no system font of {font}."));
    }

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFAttributedStringCreate")]
    private static partial IntPtr CreateAttributedString(IntPtr allocator, IntPtr text, IntPtr attributes);

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFRelease")]
    private static partial void Release(IntPtr value);

    [LibraryImport(CoreTextLibrary, EntryPoint = "CTLineCreateWithAttributedString")]
    private static partial IntPtr CreateLine(IntPtr attributed);
}
