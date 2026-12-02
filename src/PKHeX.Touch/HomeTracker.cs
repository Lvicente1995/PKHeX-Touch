using System.Globalization;
using PKHeX.Core;

namespace PKHeX.Touch;

public static class HomeTracker
{
    public static string Format(ulong value) => value.ToString("X16", CultureInfo.InvariantCulture);
    public static ulong Parse(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        if (text.Length is < 1 or > 16 || !ulong.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException("HOME Tracker must be 1–16 hexadecimal digits (0–9, A–F). Zero means missing.");
        return value;
    }
    public static void Set(PKM pk, string? input)
    {
        if (pk is not IHomeTrack home) throw new InvalidOperationException("This Pokémon format has no HOME Tracker field.");
        home.Tracker = Parse(input);
    }
}
