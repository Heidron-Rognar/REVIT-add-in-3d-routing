using System.Diagnostics;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace SmoothRoute;

internal enum RibbonIcon { CreateRoute, ExtendPipe, Routing3D, Labels, LabelsOn, LabelsOff, SystemFamilies, BomTrim, Table, AutoDimension }

internal static class RibbonImages
{
    // Embedded PNGs ship inside the existing DLL; no installer copy rules, external
    // image paths, network access, Python or SVG runtime are required on the user's PC.
    private static readonly Dictionary<string, BitmapSource> Cache = new();
    // RibbonButton covers PushButton and the SplitButton/PulldownButton family.
    public static void Apply(RibbonButton button, RibbonIcon icon)
    {
        try
        {
            var name = icon switch
            {
                RibbonIcon.CreateRoute => "create-route",
                RibbonIcon.ExtendPipe => "extend-pipe",
                RibbonIcon.Routing3D => "routing-3d",
                RibbonIcon.Labels => "labels",
                RibbonIcon.LabelsOn => "labels-on",
                RibbonIcon.LabelsOff => "labels-off",
                RibbonIcon.SystemFamilies => "system-families",
                RibbonIcon.BomTrim => "bom-trim",
                RibbonIcon.Table => "table",
                RibbonIcon.AutoDimension => "auto-dimension",
                _ => throw new ArgumentOutOfRangeException(nameof(icon))
            };
            button.Image = Load(name + "-16.png");
            button.LargeImage = Load(name + "-32.png");
            button.ToolTipImage = Load(name + "-tooltip.png");
        }
        catch (Exception ex)
        {
            // Artwork is cosmetic: a missing/corrupt resource must not disable commands
            // or prevent the add-in from starting. Keep text/tooltips as the fallback.
            Trace.TraceError($"SmoothRoute ribbon image {icon}: {ex.Message}");
        }
    }

    private static BitmapSource Load(string name)
    {
        if (Cache.TryGetValue(name, out var cached)) return cached;
        using var stream = typeof(RibbonImages).Assembly.GetManifestResourceStream("SmoothRoute.Ribbon." + name)
            ?? throw new InvalidOperationException("Missing embedded ribbon artwork: " + name);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze(); // decoded independently of the disposed stream; safe to reuse
        Cache.Add(name, bitmap);
        return bitmap;
    }
}
