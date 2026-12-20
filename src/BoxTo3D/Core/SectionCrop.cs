using System;

namespace BoxTo3D.Core
{
    /// <summary>剖面框八個角投影到 3D 視圖裁剪框座標（右、上）後的範圍，再往外留一段邊。</summary>
    public readonly struct CropRect
    {
        public readonly double MinX;
        public readonly double MinY;
        public readonly double MaxX;
        public readonly double MaxY;

        public CropRect(double minX, double minY, double maxX, double maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public double Width => MaxX - MinX;
        public double Height => MaxY - MinY;
    }

    /// <summary>
    /// 對照 3D 不開裁剪時，視埠範圍會被剖面框外的東西撐開，而且撐開多少跟樓層高程有關，
    /// 同一列的視埠內容就高低不齊（0.4.2 實測 L2、L4）。所以裁剪框一律貼著剖面框的投影。
    /// </summary>
    public static class SectionCrop
    {
        /// <param name="origin">裁剪框 Transform 的原點（世界座標）。</param>
        /// <param name="right">裁剪框 Transform 的 BasisX（世界座標，單位向量）。</param>
        /// <param name="up">裁剪框 Transform 的 BasisY（世界座標，單位向量）。</param>
        public static CropRect Fit(PlanFrame frame, PickRect rect, HeightRange z,
            Vec3 origin, Vec3 right, Vec3 up, double margin)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var u in new[] { rect.UMin, rect.UMax })
            foreach (var v in new[] { rect.VMin, rect.VMax })
            foreach (var h in new[] { z.ZMin, z.ZMax })
            {
                var w = frame.ToWorld(u, v, h);
                var d = new Vec3(w.X - origin.X, w.Y - origin.Y, w.Z - origin.Z);
                double x = d.Dot(right), y = d.Dot(up);
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
            return new CropRect(minX - margin, minY - margin, maxX + margin, maxY + margin);
        }
    }
}
