using ScottPlot;

namespace Awing.EnvironmentControl.App.Views;

internal static class ScottPlotFontHelper
{
    public const string DefaultChineseFontName = "Microsoft YaHei UI";

    public static void ApplyChineseFont(object? target, string fontName = DefaultChineseFontName)
    {
        if (target is null)
        {
            return;
        }

        var type = target.GetType();
        type.GetProperty("FontName")?.SetValue(target, fontName);
        ApplyChineseFont(type.GetProperty("Label")?.GetValue(target), fontName);
        ApplyChineseFont(type.GetProperty("LabelStyle")?.GetValue(target), fontName);
        ApplyChineseFont(type.GetProperty("TickLabelStyle")?.GetValue(target), fontName);
        type.GetMethod("SetBestFont", Type.EmptyTypes)?.Invoke(target, null);
    }

    public static void ApplyAxesChineseText(Plot plot, string fontName = DefaultChineseFontName)
    {
        ApplyChineseFont(plot.Axes.Bottom, fontName);
        ApplyChineseFont(plot.Axes.Left, fontName);
        ApplyChineseFont(plot.Axes.Title.Label, fontName);
        ApplyChineseFont(plot.Axes.Bottom.Label, fontName);
        ApplyChineseFont(plot.Axes.Left.Label, fontName);

        foreach (var panel in plot.Axes.GetPanels())
        {
            ApplyChineseFont(panel, fontName);
        }
    }

    public static void ApplyLegendChineseText(
        Plot plot,
        string fontName = DefaultChineseFontName,
        bool disableBestFontOnEachRender = true)
    {
        plot.Legend.FontName = fontName;
        plot.Legend.SetBestFontOnEachRender = !disableBestFontOnEachRender;
    }

    public static void ApplyPlotChineseText(
        Plot plot,
        string fontName = DefaultChineseFontName,
        bool includeLegend = false,
        bool disableLegendBestFontOnEachRender = true)
    {
        ApplyAxesChineseText(plot, fontName);

        if (includeLegend)
        {
            ApplyLegendChineseText(plot, fontName, disableLegendBestFontOnEachRender);
        }
    }
}
