using System;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    public class SectionCropTests
    {
        private static readonly PlanFrame Plan = PlanFrame.FromView(new Vec3(1, 0, 0), new Vec3(0, 1, 0));
        private static readonly PickRect Rect = PickRect.Normalize(-14, 10, -9, 13, 0.01);
        private static readonly Vec3 IsoRight = new Vec3(1 / Math.Sqrt(2), 1 / Math.Sqrt(2), 0);
        private static readonly Vec3 IsoUp = new Vec3(-1 / Math.Sqrt(6), 1 / Math.Sqrt(6), 2 / Math.Sqrt(6));

        [Test]
        public void 俯視時就是拖框外加邊()
        {
            var c = SectionCrop.Fit(Plan, Rect, HeightRange.Create(0, 3, false),
                new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 1, 0), 0.5);
            Assert.That(c.MinX, Is.EqualTo(-14.5).Within(1e-9));
            Assert.That(c.MaxX, Is.EqualTo(-8.5).Within(1e-9));
            Assert.That(c.MinY, Is.EqualTo(9.5).Within(1e-9));
            Assert.That(c.MaxY, Is.EqualTo(13.5).Within(1e-9));
        }

        [Test]
        public void 等角視圖下不同樓層同高的框裁出來一樣大只差上下位移()
        {
            var low = SectionCrop.Fit(Plan, Rect, HeightRange.Create(2, 6, false), new Vec3(5, 5, 5), IsoRight, IsoUp, 1);
            var high = SectionCrop.Fit(Plan, Rect, HeightRange.Create(30, 34, false), new Vec3(5, 5, 5), IsoRight, IsoUp, 1);
            Assert.That(high.Width, Is.EqualTo(low.Width).Within(1e-9));
            Assert.That(high.Height, Is.EqualTo(low.Height).Within(1e-9));
            Assert.That(high.MinX, Is.EqualTo(low.MinX).Within(1e-9));
            Assert.That(high.MinY - low.MinY, Is.EqualTo(28 * IsoUp.Z).Within(1e-9));
        }

        [Test]
        public void 八個角都在裁剪範圍內且至少貼著一個角()
        {
            var z = HeightRange.Create(2, 6, false);
            var origin = new Vec3(3, -2, 1);
            var c = SectionCrop.Fit(Plan, Rect, z, origin, IsoRight, IsoUp, 0);
            bool touchesMinY = false;
            foreach (var u in new[] { Rect.UMin, Rect.UMax })
            foreach (var v in new[] { Rect.VMin, Rect.VMax })
            foreach (var h in new[] { z.ZMin, z.ZMax })
            {
                var w = Plan.ToWorld(u, v, h);
                var d = new Vec3(w.X - origin.X, w.Y - origin.Y, w.Z - origin.Z);
                double x = d.Dot(IsoRight), y = d.Dot(IsoUp);
                Assert.That(x, Is.InRange(c.MinX - 1e-9, c.MaxX + 1e-9));
                Assert.That(y, Is.InRange(c.MinY - 1e-9, c.MaxY + 1e-9));
                touchesMinY |= Math.Abs(y - c.MinY) < 1e-9;
            }
            Assert.That(touchesMinY, Is.True);
        }
    }
}
