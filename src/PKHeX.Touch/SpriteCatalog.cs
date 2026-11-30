using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Layout;
using PKHeX.Core;

namespace PKHeX.Touch;

// Offline, base/form sprite lookup. Missing variants fall back to base art.
public static class SpriteCatalog
{
    static readonly Dictionary<string, Bitmap?> Cache = new();
    public static Control View(PKM pk, double size)
    {
        string baseName = $"b_{pk.Species}";
        string form = pk.Form == 0 ? baseName : $"{baseName}-{pk.Form}";
        string suffix = pk.IsShiny ? "s" : "";
        Bitmap? bitmap = null;
        if (!pk.IsEgg)
            foreach (string name in new[] { form + suffix, baseName + suffix, form, baseName }.Distinct())
            {
                if (!Cache.TryGetValue(name, out bitmap))
                {
                    try { using var stream = typeof(SpriteCatalog).Assembly.GetManifestResourceStream($"Sprites.{name}.png"); bitmap = stream is null ? null : new Bitmap(stream); }
                    catch { bitmap = null; }
                    Cache[name] = bitmap;
                }
                if (bitmap != null) break;
            }
        if (bitmap == null) return new TextBlock { Text = pk.IsEgg ? "Egg" : $"#{pk.Species}", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
        return new Image { Source = bitmap, Width = size, Height = size, Stretch = Avalonia.Media.Stretch.Uniform };
    }
}
