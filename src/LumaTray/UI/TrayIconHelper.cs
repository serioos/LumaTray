using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using LumaTray.Services;

namespace LumaTray.UI;

internal static class TrayIconHelper
{
    public static Icon LoadAppIcon()
    {
        try
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using Stream? stream = assembly.GetManifestResourceStream("LumaTray.Assets.app.ico");
            if (stream is not null)
            {
                return new Icon(stream);
            }
        }
        catch
        {
            // Fall back to programmatically drawn icon
        }

        return CreateFallbackIcon();
    }

    private static Icon CreateFallbackIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(24, 28, 38));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Pen(Color.FromArgb(96, 165, 250), 4f);
            g.DrawEllipse(ringPen, 6, 6, 20, 20);

            using var coreBrush = new SolidBrush(Color.FromArgb(242, 246, 255));
            g.FillEllipse(coreBrush, 12, 12, 8, 8);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using Icon temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }
}
