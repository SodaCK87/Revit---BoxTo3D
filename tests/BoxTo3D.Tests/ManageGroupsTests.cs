using System.Collections.Generic;
using System.Linq;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    /// <summary>視圖管理的純邏輯：刪組補位量、樹的資料模型與排序、空圖紙判斷、作用中視圖切換。</summary>
    public class ManageGroupsTests
    {
        // 照外掛排版由上往下疊：組距 20，每組高 100（標題頂到視埠最低緣）
        private static List<GroupBand> Stack(params (string key, double height)[] groups)
        {
            var list = new List<GroupBand>();
            double top = 0;
            foreach (var (key, h) in groups)
            {
                list.Add(new GroupBand(key, top, top - h));
                top = top - h - 20;
            }
            return list;
        }

        [Test]
        public void 刪中間一組_下面的組補到它的頂端_組距不變()
        {
            var bands = Stack(("a", 100), ("b", 150), ("c", 80), ("d", 60));
            var s = SheetLayout.DeleteShifts(bands, new[] { "b" });
            // b 高 150＋組距 20：c、d 都往上 170
            Assert.That(s["a"], Is.EqualTo(0));
            Assert.That(s["c"], Is.EqualTo(170).Within(1e-9));
            Assert.That(s["d"], Is.EqualTo(170).Within(1e-9));
            Assert.That(s.ContainsKey("b"), Is.False);
            // 補位後 a 底到 c 頂仍是組距
            var a = bands[0];
            var c = bands[2];
            Assert.That(a.Bottom - (c.Top + s["c"]), Is.EqualTo(20).Within(1e-9));
        }

        [Test]
        public void 刪最上面一組_下面的組補到圖紙頂端()
        {
            var bands = Stack(("a", 100), ("b", 50));
            var s = SheetLayout.DeleteShifts(bands, new[] { "a" });
            Assert.That(bands[1].Top + s["b"], Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void 刪最下面一組_沒有組要移()
        {
            var bands = Stack(("a", 100), ("b", 50));
            var s = SheetLayout.DeleteShifts(bands, new[] { "b" });
            Assert.That(s, Is.EqualTo(new Dictionary<string, double> { ["a"] = 0 }));
        }

        [Test]
        public void 一次刪不相鄰的兩組_等於一組一組刪()
        {
            var bands = Stack(("a", 100), ("b", 150), ("c", 80), ("d", 60), ("e", 40));
            var once = SheetLayout.DeleteShifts(bands, new[] { "b", "d" });
            Assert.That(once["a"], Is.EqualTo(0));
            Assert.That(once["c"], Is.EqualTo(170).Within(1e-9));
            Assert.That(once["e"], Is.EqualTo(170 + 80).Within(1e-9));

            var first = SheetLayout.DeleteShifts(bands, new[] { "d" });
            var moved = bands.Where(b => b.Key != "d").Select(b => new GroupBand(b.Key, b.Top + first[b.Key], b.Bottom + first[b.Key])).ToList();
            var second = SheetLayout.DeleteShifts(moved, new[] { "b" });
            foreach (var k in new[] { "a", "c", "e" })
                Assert.That(first[k] + second[k], Is.EqualTo(once[k]).Within(1e-9), k);
        }

        [Test]
        public void 刪掉全部_沒有留下的組()
        {
            var bands = Stack(("a", 100), ("b", 150));
            Assert.That(SheetLayout.DeleteShifts(bands, new[] { "a", "b" }), Is.Empty);
        }

        [Test]
        public void 左右並排的組不算下面_不移()
        {
            var bands = new List<GroupBand> { new GroupBand("a", 0, -100), new GroupBand("side", -50, -150), new GroupBand("c", -120, -200) };
            var s = SheetLayout.DeleteShifts(bands, new[] { "a" });
            Assert.That(s["side"], Is.EqualTo(0), "上下與被刪那組重疊的不動");
            Assert.That(s["c"], Is.EqualTo(120).Within(1e-9));
        }

        [Test]
        public void 原本組距不是20_刪掉後上一組與補上的組沿用被刪那組的距離()
        {
            var bands = new List<GroupBand> { new GroupBand("a", 0, -100), new GroupBand("b", -130, -200), new GroupBand("c", -240, -300) };
            var s = SheetLayout.DeleteShifts(bands, new[] { "b" });
            Assert.That(bands[2].Top + s["c"], Is.EqualTo(-130).Within(1e-9));
        }

        [Test]
        public void DeleteShift_下面沒組回0()
        {
            Assert.That(SheetLayout.DeleteShift(new GroupBand("x", 0, -10), new GroupBand[0]), Is.EqualTo(0));
        }

        [TestCase(0, 0, true)]
        [TestCase(1, 0, false)]
        [TestCase(0, 1, false)]
        [TestCase(2, 3, false)]
        public void 圖紙沒有組也沒有手放的東西才刪(int remainingGroups, int otherElements, bool expected)
        {
            Assert.That(GroupCleanup.CanDeleteSheet(remainingGroups, otherElements), Is.EqualTo(expected));
        }

        [Test]
        public void 作用中視圖不刪_不必切()
        {
            Assert.That(GroupCleanup.SwitchTarget("1", new[] { "1", "2" }, new[] { "9" }), Is.EqualTo("1"));
            Assert.That(GroupCleanup.MustAbort("1", new[] { "1" }, new[] { "9" }), Is.False);
        }

        [Test]
        public void 作用中視圖要刪_切到第一個不刪的已開視圖()
        {
            Assert.That(GroupCleanup.SwitchTarget("1", new[] { "1", "3", "4" }, new[] { "1", "3" }), Is.EqualTo("4"));
            Assert.That(GroupCleanup.MustAbort("1", new[] { "1", "3", "4" }, new[] { "1", "3" }), Is.False);
        }

        [Test]
        public void 作用中視圖要刪_沒有別的已開視圖_中止()
        {
            Assert.That(GroupCleanup.SwitchTarget("1", new[] { "1", "3" }, new[] { "1", "3" }), Is.Null);
            Assert.That(GroupCleanup.MustAbort("1", new[] { "1", "3" }, new[] { "1", "3" }), Is.True);
        }

        internal static ManagedGroup Group(string id, int index, string creator, string sheet, params (string level, double? elev)[] views) =>
            new ManagedGroup(id, index, "2026-12-20 10:2" + index + ":00", creator, sheet,
                views.Select((v, i) => new ManagedView(id + "-v" + i, "框選3D - " + creator + " - " + index + " - " + v.level, v.level, v.elev)));

        internal static ManageTree SampleTree() => ManageTree.Build(
            new[] { new SheetRef("s2", "BXT-ben-2", "框選對照 - ben - 2"), new SheetRef("s1", "BXT-ben", "框選對照 - ben"), new SheetRef("s3", "BXT-amy", "框選對照 - amy") },
            new[]
            {
                Group("g3", 3, "ben", "s1", ("L4", 9804.4), ("P", -5156.2), ("L2", 2463.8)),
                Group("g1", 1, "ben", "s1", ("L3", 5740.4)),
                Group("g2", 2, "amy", "s1", ("R2 屋突層很長的樓層名稱", 17932.4)),
                Group("g4", 1, "ben", "s2", ("L2", 2463.8)),
                Group("g5", 2, "ben", null, ("L2", 2463.8)),
                Group("g6", 1, "amy", "不在清單的圖紙", ("沒有這層", null), ("L3", 5740.4)),
            });

        [Test]
        public void 樹_圖紙依編號_組依序號_視圖依高程()
        {
            var t = SampleTree();
            Assert.That(t.Sheets.Select(s => s.Number), Is.EqualTo(new[] { "BXT-amy", "BXT-ben", "BXT-ben-2" }));
            var ben = t.Sheets[1];
            Assert.That(ben.Groups.Select(g => g.GroupId), Is.EqualTo(new[] { "g1", "g2", "g3" }));
            Assert.That(ben.Groups[2].Views.Select(v => v.Level), Is.EqualTo(new[] { "P", "L2", "L4" }));
            Assert.That(t.Sheets[0].Groups, Is.Empty, "沒有組的對照圖紙照樣列出");
        }

        [Test]
        public void 樹_不在圖紙上或圖紙不在清單的組_放進不在圖紙上()
        {
            var t = SampleTree();
            Assert.That(t.OffSheet.Select(g => g.GroupId), Is.EqualTo(new[] { "g6", "g5" }));
            Assert.That(t.OffSheet[0].Views.Select(v => v.Level), Is.EqualTo(new[] { "L3", "沒有這層" }), "讀不到高程的排最後");
            Assert.That(t.GroupCount, Is.EqualTo(6));
        }

        [Test]
        public void 組的顯示_序號時間樓層與建立者()
        {
            var g = SampleTree().Sheets[1].Groups[2];
            Assert.That(g.Display, Is.EqualTo("第 3 組　12/20 10:23　P、L2、L4　ben 建立"));
        }

        [Test]
        public void 我的全部組_只認建立者逐字相同()
        {
            var t = SampleTree();
            Assert.That(t.GroupsOf("ben").Select(g => g.GroupId).OrderBy(x => x), Is.EqualTo(new[] { "g1", "g3", "g4", "g5" }));
            Assert.That(t.GroupsOf("Ben"), Is.Empty);
            Assert.That(t.GroupsOf(""), Is.Empty);
            Assert.That(t.FindGroup("g2").Creator, Is.EqualTo("amy"));
        }

        [Test]
        public void 空的樹()
        {
            var t = ManageTree.Build(null, null);
            Assert.That(t.Sheets, Is.Empty);
            Assert.That(t.OffSheet, Is.Empty);
            Assert.That(t.GroupCount, Is.EqualTo(0));
        }
    }
}
