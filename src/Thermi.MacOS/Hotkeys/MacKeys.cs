using Thermi.Core;

namespace Thermi.MacOS.Hotkeys;

/// <summary>
/// Core's hotkeys, written with Windows' virtual-key codes, as a Mac's keyboard has them: Carbon's key codes and modifiers,
/// which hold a hot key, and AppKit's key equivalents, which show a combination beside a menu's entry as ⌃⌥⇧⌘ and its key.
/// A letter's code is its place on a US keyboard, as Carbon's are; F21 to F24, which no Mac has, have none.
/// </summary>
internal static class MacKeys
{
    // Carbon's controlKey, optionKey, shiftKey and cmdKey.
    private const uint Control = 0x1000;
    private const uint Option = 0x800;
    private const uint Shift = 0x200;
    private const uint Command = 0x100;

    private const int F1 = 0x70;

    // AppKit's NSF1FunctionKey, the first of the function keys' characters in a key equivalent.
    private const char FunctionKeys = '';

    // kVK_ANSI_A to kVK_ANSI_Z, then kVK_ANSI_0 to kVK_ANSI_9, and kVK_F1 to kVK_F20.
    private static readonly uint[] Letters =
    [
        0x00, 0x0B, 0x08, 0x02, 0x0E, 0x03, 0x05, 0x04, 0x22, 0x26, 0x28, 0x25, 0x2E,
        0x2D, 0x1F, 0x23, 0x0C, 0x0F, 0x01, 0x11, 0x20, 0x09, 0x0D, 0x07, 0x10, 0x06,
    ];

    private static readonly uint[] Digits = [0x1D, 0x12, 0x13, 0x14, 0x15, 0x17, 0x16, 0x1A, 0x1C, 0x19];

    private static readonly uint[] Functions =
        [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, 0x67, 0x6F, 0x69, 0x6B, 0x71, 0x6A, 0x40, 0x4F, 0x50, 0x5A];

    // Core's named keys, by Windows' code: Carbon's code and AppKit's character for each; Insert is a Mac's Help key, and
    // Delete its forward delete.
    private static readonly Dictionary<int, (uint Code, char Key)> Named = new()
    {
        [0x20] = (0x31, ' '),
        [0x21] = (0x74, ''),
        [0x22] = (0x79, ''),
        [0x23] = (0x77, ''),
        [0x24] = (0x73, ''),
        [0x25] = (0x7B, ''),
        [0x26] = (0x7E, ''),
        [0x27] = (0x7C, ''),
        [0x28] = (0x7D, ''),
        [0x2D] = (0x72, ''),
        [0x2E] = (0x75, ''),
    };

    /// <summary>Carbon's code of the key, or null for one no Mac has.</summary>
    public static uint? CodeOf(int key) => key switch
    {
        >= 'A' and <= 'Z' => Letters[key - 'A'],
        >= '0' and <= '9' => Digits[key - '0'],
        _ when key >= F1 && key - F1 < Functions.Length => Functions[key - F1],
        _ => Named.TryGetValue(key, out var named) ? named.Code : null,
    };

    /// <summary>Carbon's modifiers of a combination: ⌘ for Win, the key in its place on Windows' keyboards.</summary>
    public static uint ModifiersOf(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Ctrl) ? Control : 0)
        | (modifiers.HasFlag(KeyModifiers.Alt) ? Option : 0)
        | (modifiers.HasFlag(KeyModifiers.Shift) ? Shift : 0)
        | (modifiers.HasFlag(KeyModifiers.Win) ? Command : 0);

    /// <summary>Shows <paramref name="combination"/>, as the file writes it, beside <paramref name="entry"/>, as the Mac's menus show a shortcut.</summary>
    public static void Show(NSMenuItem entry, string? combination)
    {
        if (Core.Hotkeys.Parse(combination) is not { } hotkey || KeyOf(hotkey.Key) is not { } key)
        {
            return;
        }

        var modifiers = hotkey.Modifiers;
        entry.KeyEquivalent = key;
        entry.KeyEquivalentModifierMask =
            Mask(modifiers, KeyModifiers.Ctrl, NSEventModifierMask.ControlKeyMask)
            | Mask(modifiers, KeyModifiers.Alt, NSEventModifierMask.AlternateKeyMask)
            | Mask(modifiers, KeyModifiers.Shift, NSEventModifierMask.ShiftKeyMask)
            | Mask(modifiers, KeyModifiers.Win, NSEventModifierMask.CommandKeyMask);
    }

    private static NSEventModifierMask Mask(KeyModifiers modifiers, KeyModifiers key, NSEventModifierMask mask) =>
        modifiers.HasFlag(key) ? mask : default;

    // A letter as the menu writes it, lowercase, its Shift in the mask; F1 to F24 and the named keys by AppKit's characters.
    private static string? KeyOf(int key) => key switch
    {
        >= 'A' and <= 'Z' => ((char)(key - 'A' + 'a')).ToString(),
        >= '0' and <= '9' => ((char)key).ToString(),
        >= F1 and <= F1 + 23 => ((char)(FunctionKeys + key - F1)).ToString(),
        _ => Named.TryGetValue(key, out var named) ? named.Key.ToString() : null,
    };
}
