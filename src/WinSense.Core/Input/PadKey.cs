using System.Buffers.Binary;
using System.Security.Cryptography;

namespace WinSense.Core.Input;

/// <summary>The name under which a controller's own settings are kept. The same over USB and Bluetooth.</summary>
public static class PadKey
{
    public const int Length = 16;

    /// <summary>A short code made from the controller's address, so the address itself isn't written down. Null if it isn't known.</summary>
    public static string? For(ulong address)
    {
        if (address == 0) return null;
        Span<byte> text = stackalloc byte[8], hash = stackalloc byte[SHA256.HashSizeInBytes];
        BinaryPrimitives.WriteUInt64BigEndian(text, address);
        SHA256.HashData(text, hash);
        return Convert.ToHexStringLower(hash[..(Length / 2)]);
    }

    public static bool IsValid(string key) => key.Length == Length && key.All(char.IsAsciiHexDigitLower);
}
