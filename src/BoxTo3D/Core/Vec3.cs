using System;

namespace BoxTo3D.Core
{
    /// <summary>不依賴 Revit 的三維向量，讓幾何計算能在 dotnet test 裡驗。</summary>
    public readonly struct Vec3
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);

        public double Dot(Vec3 o) => X * o.X + Y * o.Y + Z * o.Z;

        public Vec3 Cross(Vec3 o) => new Vec3(
            Y * o.Z - Z * o.Y,
            Z * o.X - X * o.Z,
            X * o.Y - Y * o.X);

        public double Length => Math.Sqrt(Dot(this));

        public override string ToString() => $"({X:0.######}, {Y:0.######}, {Z:0.######})";
    }
}
