using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BoxTo3D
{
    /// <summary>
    /// Ribbon 按鈕圖示用程式畫：不必帶圖檔進 bundle，五個年份共用同一份；
    /// 以 32 單位的格子畫，32px 給大圖示、16px 給快速存取列。
    /// </summary>
    internal static class RibbonIcons
    {
        private static readonly Color Teal = Color.FromRgb(0x00, 0x80, 0x80);
        private static readonly Color Ink = Color.FromRgb(0x21, 0x2C, 0x31);

        public static ImageSource ViewRange(int px) => Render(px, dc =>
        {
            DashedRect(dc, 2, 2, 28, 28);
            Cube(dc, 5.5, 5.5, 15);
        });

        public static ImageSource LevelRange(int px) => Render(px, dc =>
        {
            var line = Pen(Ink, 2);
            dc.DrawLine(line, new Point(2, 4), new Point(30, 4));
            dc.DrawLine(line, new Point(2, 29), new Point(30, 29));
            Cube(dc, 7.6, 8.1, 12);
        });

        public static ImageSource CompareSheet(int px) => Render(px, dc =>
        {
            dc.DrawRectangle(Brushes.White, Pen(Ink, 1.6), new Rect(2, 5, 28, 22));
            Cube(dc, 4.5, 11, 8);
            Cube(dc, 16, 11, 8);
        });

        public static ImageSource ManageGroups(int px) => Render(px, dc =>
        {
            var ink = Pen(Ink, 2);
            var teal = new SolidColorBrush(Teal);
            foreach (var y in new[] { 6.0, 16.0, 26.0 })
            {
                dc.DrawRectangle(teal, null, new Rect(3, y - 3, 6, 6));
                dc.DrawLine(ink, new Point(13, y), new Point(29, y));
            }
        });

        /// <summary>等角小立方體：左上角在 (x, y)，邊長 s。</summary>
        private static void Cube(DrawingContext dc, double x, double y, double s)
        {
            double d = s * 0.4;
            var front = new Rect(x, y + d, s, s);
            var pen = Pen(Ink, 0.8);
            var top = Poly(new Point(x, y + d), new Point(x + d, y), new Point(x + s + d, y), new Point(x + s, y + d));
            var side = Poly(new Point(x + s, y + d), new Point(x + s + d, y), new Point(x + s + d, y + s), new Point(x + s, y + s + d));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x7F, 0xC0, 0xC0)), pen, top);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x00, 0x66, 0x66)), pen, side);
            dc.DrawRectangle(new SolidColorBrush(Teal), pen, front);
        }

        private static void DashedRect(DrawingContext dc, double x, double y, double w, double h)
        {
            var pen = Pen(Ink, 1.6);
            pen.DashStyle = new DashStyle(new[] { 2.0, 1.5 }, 0);
            dc.DrawRectangle(null, pen, new Rect(x, y, w, h));
        }

        private static Geometry Poly(params Point[] pts)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(pts[0], true, true);
                for (int i = 1; i < pts.Length; i++)
                    c.LineTo(pts[i], true, false);
            }
            return g;
        }

        private static Pen Pen(Color c, double w) => new Pen(new SolidColorBrush(c), w) { LineJoin = PenLineJoin.Round };

        private static ImageSource Render(int px, Action<DrawingContext> draw)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                double k = px / 32.0;
                dc.PushTransform(new ScaleTransform(k, k));
                draw(dc);
            }
            var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }
    }
}
