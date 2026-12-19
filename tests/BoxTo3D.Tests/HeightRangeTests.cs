using System;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    /// <summary>數字取自 Snowdon Towers Sample HVAC.rvt 的 L3 平面（單位 mm）：L2＝2464、L3＝5740、L4＝9804。</summary>
    public class HeightRangeTests
    {
        private static readonly double[] Levels = { 0, 2464, 5740, 9804, 13868 };

        [Test]
        public void 樓板平面_下緣取視景深度不是底部()
        {
            var top = new PlaneRef(PlaneLevelKind.Specific, 9804, -1524).Resolve(5740, Levels);   // L4 − 5'
            var cut = new PlaneRef(PlaneLevelKind.Specific, 5740, 914.4).Resolve(5740, Levels);   // L3 + 3'
            var depth = new PlaneRef(PlaneLevelKind.Specific, 2464, 0).Resolve(5740, Levels);     // L2

            var z = HeightRange.FromViewRange(PlanKind.FloorPlan, top, cut, depth, 0, 13868, 10000);

            Assert.That(z.ZMin, Is.EqualTo(2464).Within(1e-6), "內建轉向至視圖給 5740（底部），外掛要給視景深度");
            Assert.That(z.ZMax, Is.EqualTo(8280).Within(1e-6));
            Assert.That(z.UsedUnlimitedFallback, Is.False);
        }

        [Test]
        public void 天花板平面_剖切面到頂部與視景深度較高者()
        {
            var z = HeightRange.FromViewRange(PlanKind.CeilingPlan, top: 9000, cut: 7000, viewDepth: 9804, 0, 13868, 10000);
            Assert.That((z.ZMin, z.ZMax), Is.EqualTo((7000.0, 9804.0)));
        }

        [Test]
        public void 視景深度無限制_用最低樓層再往下推並標記()
        {
            var z = HeightRange.FromViewRange(PlanKind.FloorPlan, top: 8280, cut: 6654, viewDepth: null, 0, 13868, 10000);
            Assert.That(z.ZMin, Is.EqualTo(-10000));
            Assert.That(z.UsedUnlimitedFallback, Is.True);
        }

        [Test]
        public void 上緣不高於下緣_擲例外()
        {
            Assert.Throws<InvalidOperationException>(() =>
                HeightRange.FromViewRange(PlanKind.FloorPlan, top: 1000, cut: 500, viewDepth: 1000, 0, 13868, 10000));
        }

        [TestCase(PlaneLevelKind.Current, 100, 5840)]
        [TestCase(PlaneLevelKind.LevelAbove, -1524, 8280)]
        [TestCase(PlaneLevelKind.LevelBelow, 0, 2464)]
        public void 特殊樓層參考_相對目前樓層解析(PlaneLevelKind kind, double offset, double expected)
        {
            Assert.That(new PlaneRef(kind, 0, offset).Resolve(5740, Levels), Is.EqualTo(expected).Within(1e-6));
        }

        [Test]
        public void 無限制與最上層的上一層_回null()
        {
            Assert.That(new PlaneRef(PlaneLevelKind.Unlimited, 0, 0).Resolve(5740, Levels), Is.Null);
            Assert.That(new PlaneRef(PlaneLevelKind.LevelAbove, 0, 0).Resolve(13868, Levels), Is.Null);
            Assert.That(new PlaneRef(PlaneLevelKind.LevelBelow, 0, 0).Resolve(0, Levels), Is.Null);
        }
    }

    public class ViewNamingTests
    {
        [Test]
        public void 一般使用者名稱() => Assert.That(ViewNaming.For("user01"), Is.EqualTo("框選3D - user01"));

        [Test]
        public void 名稱裡的禁用字元換成底線() => Assert.That(ViewNaming.For("a{b}:c"), Is.EqualTo("框選3D - a_b__c"));

        [Test]
        public void 沒有使用者名稱() => Assert.That(ViewNaming.For("  "), Is.EqualTo("框選3D"));
    }

    public class MiniJsonTests
    {
        [Test]
        public void 巢狀物件_跳脫與數字格式()
        {
            var json = MiniJson.Serialize(new System.Collections.Generic.Dictionary<string, object>
            {
                ["s"] = "a\"b\\c\n中",
                ["d"] = 1.5,
                ["n"] = null,
                ["b"] = true,
                ["l"] = new object[] { 1, "x" },
                ["o"] = new System.Collections.Generic.Dictionary<string, object> { ["k"] = 2L },
            });
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            Assert.That(root.GetProperty("s").GetString(), Is.EqualTo("a\"b\\c\n中"));
            Assert.That(root.GetProperty("d").GetDouble(), Is.EqualTo(1.5));
            Assert.That(root.GetProperty("n").ValueKind, Is.EqualTo(System.Text.Json.JsonValueKind.Null));
            Assert.That(root.GetProperty("l")[1].GetString(), Is.EqualTo("x"));
            Assert.That(root.GetProperty("o").GetProperty("k").GetInt64(), Is.EqualTo(2));
        }
    }
}
