using System;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    public class PickRectTests
    {
        [Test]
        public void 由右上往左下拖_逐軸排序()
        {
            var r = PickRect.Normalize(10, 20, 2, 5, 0.01);
            Assert.That(r, Is.Not.Null);
            Assert.That((r.UMin, r.UMax, r.VMin, r.VMax), Is.EqualTo((2.0, 10.0, 5.0, 20.0)));
        }

        [Test]
        public void 由左上往右下拖_兩軸方向相反也排得對()
        {
            var r = PickRect.Normalize(2, 20, 10, 5, 0.01);
            Assert.That((r.UMin, r.UMax, r.VMin, r.VMax), Is.EqualTo((2.0, 10.0, 5.0, 20.0)));
        }

        [TestCase(3, 3, 3, 3)]
        [TestCase(0, 0, 5, 0.001)]
        [TestCase(0, 0, 0.001, 5)]
        public void 只點一下或拖成一條線_擋掉(double u1, double v1, double u2, double v2)
        {
            Assert.That(PickRect.Normalize(u1, v1, u2, v2, 0.01), Is.Null);
        }
    }

    public class PlanFrameTests
    {
        private const double Tol = 1e-9;

        [Test]
        public void 一般樓板平面_座標系等於世界座標()
        {
            var f = PlanFrame.FromView(new Vec3(1, 0, 0), new Vec3(0, 1, 0));
            Assert.That(f.Flipped, Is.False);
            Assert.That(f.BasisZ.Z, Is.EqualTo(1).Within(Tol));
            Assert.That(f.U(new Vec3(3, 4, 7)), Is.EqualTo(3).Within(Tol));
            Assert.That(f.V(new Vec3(3, 4, 7)), Is.EqualTo(4).Within(Tol));
        }

        [Test]
        public void 旋轉30度的平面_框跟著轉且Z朝上()
        {
            double a = Math.PI / 6;
            var right = new Vec3(Math.Cos(a), Math.Sin(a), 0);
            var up = new Vec3(-Math.Sin(a), Math.Cos(a), 0);
            var f = PlanFrame.FromView(right, up);
            Assert.That(f.Flipped, Is.False);
            Assert.That(f.BasisZ.Z, Is.EqualTo(1).Within(Tol));

            // 沿視圖右方 5、上方 2 的點，投影回來要是 (5, 2)
            var p = new Vec3(right.X * 5 + up.X * 2, right.Y * 5 + up.Y * 2, 0);
            Assert.That(f.U(p), Is.EqualTo(5).Within(Tol));
            Assert.That(f.V(p), Is.EqualTo(2).Within(Tol));
        }

        [Test]
        public void 鏡射視圖_Right乘Up朝下時翻轉BasisX讓Z朝上()
        {
            var f = PlanFrame.FromView(new Vec3(-1, 0, 0), new Vec3(0, 1, 0));
            Assert.That(f.Flipped, Is.True);
            Assert.That(f.BasisX.X, Is.EqualTo(1).Within(Tol));
            Assert.That(f.BasisZ.Z, Is.EqualTo(1).Within(Tol));
        }

        [Test]
        public void ToWorld_是U_V的反運算()
        {
            double a = 1.1;
            var f = PlanFrame.FromView(new Vec3(Math.Cos(a), Math.Sin(a), 0), new Vec3(-Math.Sin(a), Math.Cos(a), 0));
            var w = f.ToWorld(7, -3, 12);
            Assert.That(f.U(w), Is.EqualTo(7).Within(Tol));
            Assert.That(f.V(w), Is.EqualTo(-3).Within(Tol));
            Assert.That(w.Z, Is.EqualTo(12).Within(Tol));
        }

        [Test]
        public void 方向不是水平_擲例外()
        {
            Assert.Throws<ArgumentException>(() => PlanFrame.FromView(new Vec3(1, 0, 0), new Vec3(0, 0, 1)));
        }
    }
}
