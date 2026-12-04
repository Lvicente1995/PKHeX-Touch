using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Layout;
using PKHeX.Core;

namespace PKHeX.Touch;

// Offline, base/form sprite lookup. Missing variants fall back to base art.
public static class SpriteCatalog
{
    static readonly Dictionary<string, Bitmap?> Cache = new();
    static Control EggSprite(double size)
    {
        const string key = "__egg__";
        if (!Cache.TryGetValue(key,out var bitmap))
        {
            var assembly = typeof(SpriteCatalog).Assembly;
            var resources = assembly.GetManifestResourceNames();
            var candidates = new[] { "Sprites.b_egg.png", "Sprites.b_egg_0.png" }
                .Concat(resources.Where(n => n.StartsWith("EggSprites.",StringComparison.Ordinal)).OrderBy(n=>n,StringComparer.Ordinal));
            foreach (var resource in candidates)
            {
                try { using var stream = assembly.GetManifestResourceStream(resource); if (stream == null) continue; bitmap = new Bitmap(stream); break; }
                catch { bitmap = null; }
            }
            Cache[key] = bitmap;
        }
        if (bitmap != null) return new Image { Source = bitmap, Width = size, Height = size, Stretch = Avalonia.Media.Stretch.Uniform };
        // Offline fallback if the pinned upstream changes the resource layout.
        var canvas = new Canvas { Width = 40, Height = 40 };
        void Oval(double x,double y,double w,double h,string fill,string? stroke = null)
        {
            var oval = new Avalonia.Controls.Shapes.Ellipse { Width=w, Height=h, Fill=Avalonia.Media.Brush.Parse(fill) };
            if (stroke != null) { oval.Stroke=Avalonia.Media.Brush.Parse(stroke); oval.StrokeThickness=1; }
            Canvas.SetLeft(oval,x); Canvas.SetTop(oval,y); canvas.Children.Add(oval);
        }
        Oval(7,2,26,35,"#FFF4D7","#716B56"); Oval(12,13,9,8,"#76A66A"); Oval(23,24,7,7,"#76A66A"); Oval(14,29,5,4,"#76A66A");
        return new Viewbox { Width=size, Height=size, Child=canvas, Stretch=Avalonia.Media.Stretch.Uniform };
    }
    public static Control View(PKM pk, double size)
    {
        string baseName = $"b_{pk.Species}";
        string form = pk.Form == 0 ? baseName : $"{baseName}-{pk.Form}";
        string suffix = pk.IsShiny ? "s" : "";
        Bitmap? bitmap = null;
        if (pk.IsEgg) return EggSprite(size);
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
