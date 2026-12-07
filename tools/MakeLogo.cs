// Rysuje logo (to samo co logo.svg) w GDI+ i zapisuje app.ico + logo.png
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class MakeLogo
{
    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Doc(float x)
    {
        // prostokąt 80x152 od y=52, zaokrąglony 12, ścięty róg 20
        var p = new GraphicsPath();
        p.AddArc(x, 52, 24, 24, 180, 90);
        p.AddLine(x + 12, 52, x + 60, 52);
        p.AddLine(x + 60, 52, x + 80, 72);
        p.AddArc(x + 56, 180, 24, 24, 0, 90);
        p.AddArc(x, 180, 24, 24, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Bar(Graphics g, Brush b, float x, float y, float w)
    {
        using (var p = Round(x, y, w, 12, 6)) g.FillPath(b, p);
    }

    static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.ScaleTransform(size / 256f, size / 256f);

            using (var bg = new LinearGradientBrush(new PointF(8, 8), new PointF(248, 248), ColorTranslator.FromHtml("#3B6FE0"), ColorTranslator.FromHtml("#1E3A8A")))
            using (var p = Round(8, 8, 240, 240, 52)) g.FillPath(bg, p);

            using (var white = new SolidBrush(Color.White))
            using (var fold = new SolidBrush(ColorTranslator.FromHtml("#C9D6F2")))
            {
                foreach (float x in new[] { 40f, 136f })
                {
                    using (var d = Doc(x)) g.FillPath(white, d);
                    using (var f = new GraphicsPath())
                    {
                        f.AddPolygon(new[] { new PointF(x + 60, 52), new PointF(x + 80, 72), new PointF(x + 60, 72) });
                        g.FillPath(fold, f);
                    }
                }
            }

            using (var bar = new SolidBrush(ColorTranslator.FromHtml("#A9BCE3")))
            {
                foreach (float x in new[] { 52f, 148f })
                {
                    Bar(g, bar, x, 84, 44);
                    Bar(g, bar, x, 148, 56);
                    Bar(g, bar, x, 172, 34);
                }
            }
            using (var band = new SolidBrush(Color.FromArgb(115, 0xFF, 0xB3, 0xB3)))
            using (var p = Round(28, 110, 200, 28, 14)) g.FillPath(band, p);
            using (var red = new SolidBrush(ColorTranslator.FromHtml("#EF5B5B")))
            {
                Bar(g, red, 52, 118, 56);
                Bar(g, red, 148, 118, 36);
            }
        }
        return bmp;
    }

    static void Main(string[] args)
    {
        string outDir = args[0];
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (int s in sizes)
            using (var b = Render(s))
            using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); pngs.Add(ms.ToArray()); }

        using (var fs = File.Create(Path.Combine(outDir, "app.ico")))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }
        using (var b = Render(512)) b.Save(Path.Combine(outDir, "logo.png"), ImageFormat.Png);
    }
}
