namespace Thermi.Core.Archive;

/// <summary>CRC-32 as zip and PNG compute it, which catches a block a cut or a crash left half written; Core takes no package for it.</summary>
internal static class Crc32
{
    private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(index => Entry((uint)index))];

    public static uint Of(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var each in bytes)
        {
            crc = Table[(crc ^ each) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint Entry(uint index)
    {
        for (var bit = 0; bit < 8; bit++)
        {
            index = (index & 1) != 0 ? 0xEDB88320u ^ (index >> 1) : index >> 1;
        }

        return index;
    }
}
