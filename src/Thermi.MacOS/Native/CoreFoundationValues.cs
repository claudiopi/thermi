using System.Runtime.InteropServices;
using CoreFoundation;

namespace Thermi.MacOS.Native;

/// <summary>
/// CoreFoundation's values read and made by their handles, never as .NET's NSArray, NSDictionary, NSNumber or
/// NSAttributedString: what the overlay reads and draws each second would make a wrapper each time, and each wrapper
/// keeps a GC handle in the bindings' table until a full collection, which the overlay's few allocations hardly ever bring.
/// </summary>
internal static partial class CoreFoundationValues
{
    public const string Library = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    // CFNumberType's kCFNumberFloat64Type.
    private const int Float64 = 6;

    private static readonly nuint NumberType = CFNumberGetTypeID();
    private static readonly nuint StringType = CFStringGetTypeID();
    private static readonly nuint DictionaryType = CFDictionaryGetTypeID();

    /// <summary>A CFArray's values, which the array keeps.</summary>
    public static IntPtr[] Items(IntPtr array) =>
        [.. Enumerable.Range(0, (int)CFArrayGetCount(array)).Select(index => CFArrayGetValueAtIndex(array, index))];

    /// <summary>A CFDictionary's value by <paramref name="key"/>, which the dictionary keeps, or zero, as for what is no dictionary.</summary>
    public static IntPtr Get(IntPtr dictionary, IntPtr key) =>
        dictionary != IntPtr.Zero && CFGetTypeID(dictionary) == DictionaryType ? CFDictionaryGetValue(dictionary, key) : IntPtr.Zero;

    /// <summary>A CFNumber's value, or 0 for zero or anything else.</summary>
    public static double Number(IntPtr value) =>
        value != IntPtr.Zero && CFGetTypeID(value) == NumberType && CFNumberGetValue(value, Float64, out double number) ? number : 0;

    /// <summary>A CFString's text, or empty for zero or anything else.</summary>
    public static string Text(IntPtr value) =>
        value != IntPtr.Zero && CFGetTypeID(value) == StringType ? CFString.FromHandle(value) ?? "" : "";

    /// <summary><paramref name="text"/> with <paramref name="attributes"/>, a CFDictionary, which its caller releases.</summary>
    public static IntPtr AttributedString(string text, IntPtr attributes)
    {
        var characters = CFString.CreateNative(text);
        try
        {
            var attributed = CFAttributedStringCreate(IntPtr.Zero, characters, attributes);
            return attributed != IntPtr.Zero ? attributed : throw new InvalidOperationException("CoreFoundation made no attributed string of a text.");
        }
        finally
        {
            CFString.ReleaseNative(characters);
        }
    }

    /// <summary>Lets go of what a Create or Copy call answered; zero is nothing.</summary>
    public static void Release(IntPtr value)
    {
        if (value != IntPtr.Zero)
        {
            CFRelease(value);
        }
    }

    [LibraryImport(Library)]
    private static partial nint CFArrayGetCount(IntPtr array);

    [LibraryImport(Library)]
    private static partial IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [LibraryImport(Library)]
    private static partial IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);

    [LibraryImport(Library)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool CFNumberGetValue(IntPtr number, int type, out double value);

    [LibraryImport(Library)]
    private static partial IntPtr CFAttributedStringCreate(IntPtr allocator, IntPtr text, IntPtr attributes);

    [LibraryImport(Library)]
    private static partial nuint CFGetTypeID(IntPtr value);

    [LibraryImport(Library)]
    private static partial nuint CFNumberGetTypeID();

    [LibraryImport(Library)]
    private static partial nuint CFStringGetTypeID();

    [LibraryImport(Library)]
    private static partial nuint CFDictionaryGetTypeID();

    [LibraryImport(Library)]
    private static partial void CFRelease(IntPtr value);
}
