using System;

namespace BoxTo3D.Core
{
    /// <summary>剖面框的座標系：X、Y 跟著平面視圖的方向（視圖旋轉時框也跟著轉），Z 固定朝上。</summary>
    public sealed class PlanFrame
    {
        public Vec3 BasisX { get; }
        public Vec3 BasisY { get; }
        public Vec3 BasisZ { get; }

        /// <summary>BasisX 是否為 RightDirection 的反向（天花板平面圖這類鏡射視圖會發生）。</summary>
        public bool Flipped { get; }

        private PlanFrame(Vec3 x, Vec3 y, Vec3 z, bool flipped)
        {
            BasisX = x;
            BasisY = y;
            BasisZ = z;
            Flipped = flipped;
        }

        /// <summary>
        /// BasisZ＝BasisX × BasisY。天花板平面圖的 Right×Up 可能朝下，那樣框的本地 Z 會是負的高程，
        /// 所以朝下時把 BasisX 反向，讓 BasisZ 一律朝上、本地 Z＝世界 Z。
        /// </summary>
        public static PlanFrame FromView(Vec3 right, Vec3 up)
        {
            if (Math.Abs(right.Z) > 1e-6 || Math.Abs(up.Z) > 1e-6)
                throw new ArgumentException("平面視圖的 RightDirection／UpDirection 應該是水平的。");
            if (Math.Abs(right.Dot(up)) > 1e-6)
                throw new ArgumentException("RightDirection 與 UpDirection 應該互相垂直。");

            var z = right.Cross(up);
            if (z.Z > 0)
                return new PlanFrame(right, up, z, false);
            var x = -right;
            return new PlanFrame(x, up, x.Cross(up), true);
        }

        public double U(Vec3 p) => p.Dot(BasisX);

        public double V(Vec3 p) => p.Dot(BasisY);

        /// <summary>本地座標（原點在世界原點）轉回世界座標。</summary>
        public Vec3 ToWorld(double u, double v, double z) => new Vec3(
            BasisX.X * u + BasisY.X * v + BasisZ.X * z,
            BasisX.Y * u + BasisY.Y * v + BasisZ.Y * z,
            BasisX.Z * u + BasisY.Z * v + BasisZ.Z * z);
    }
}
