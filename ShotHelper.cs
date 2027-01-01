using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Gta6SaudiLauncher;

/// <summary>Renders a live window's visual tree to a PNG (used for visual verification during development).</summary>
internal static class ShotHelper
{
    public static void SaveWindow(Window window, string path)
    {
        if (window.Content is not FrameworkElement root) return;
        // The root carries the window's shadow margin; render the full frame including it.
        int w = (int)Math.Ceiling(root.ActualWidth + root.Margin.Left + root.Margin.Right);
        int h = (int)Math.Ceiling(root.ActualHeight + root.Margin.Top + root.Margin.Bottom);
        if (w <= 0 || h <= 0) return;

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x22, 0x24, 0x2A)), null, new Rect(0, 0, w, h));
            // RenderTargetBitmap mirrors a RightToLeft root; flip the captured frame back.
            if (root.FlowDirection == FlowDirection.RightToLeft)
                dc.PushTransform(new ScaleTransform(-1, 1, w / 2.0, h / 2.0));
            dc.DrawImage(rtb, new Rect(0, 0, w, h));
            if (root.FlowDirection == FlowDirection.RightToLeft)
                dc.Pop();
        }
        var final = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        final.Render(dv);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(final));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
