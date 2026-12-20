using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    public class SheetLayoutTests
    {
        private static readonly LayoutSpacing S = new LayoutSpacing { Left = 0, EmptyTop = 0, GroupGap = 20, ColumnGap = 10, TitleGap = 5 };

        // 三個視埠：框 100×80、120×60、90×100，視埠標題在框下方多佔 8
        private static List<ViewportExtent> Three() => new List<ViewportExtent>
        {
            new ViewportExtent(50, 50, 40, 48),
            new ViewportExtent(60, 60, 30, 38),
            new ViewportExtent(45, 45, 50, 58),
        };

        [Test]
        public void 空圖紙_標題在左上_視埠在標題下方由左到右且不重疊()
        {
            var top = SheetLayout.GroupTop(SheetLayout.LowestBottom(new SheetRect[0]), S);
            Assert.That(top, Is.EqualTo(0));
            var p = SheetLayout.Place(Three(), top, 6, S);
            Assert.That((p.TitleAnchor.X, p.TitleAnchor.Y), Is.EqualTo((0.0, 0.0)));
            // 列頂＝標題頂−標題高−間距
            foreach (var r in p.Rects)
                Assert.That(r.MaxY, Is.EqualTo(-11).Within(1e-9), "各視埠頂端對齊同一條線");
            Assert.That(p.Rects[0].MinX, Is.EqualTo(0).Within(1e-9));
            for (int i = 1; i < p.Rects.Count; i++)
            {
                Assert.That(p.Centers[i].X, Is.GreaterThan(p.Centers[i - 1].X), "依給的順序（高程由低到高）由左到右");
                Assert.That(p.Rects[i].MinX - p.Rects[i - 1].MaxX, Is.EqualTo(10).Within(1e-9), "欄距");
            }
            AssertNoOverlap(p.Rects);
            Assert.That(p.Bottom, Is.EqualTo(-11 - 108).Within(1e-9), "最低緣是最高的那個視埠含標題");
        }

        [Test]
        public void 中心點落在框中心_不是聯集中心()
        {
            var p = SheetLayout.Place(new[] { new ViewportExtent(50, 50, 40, 48) }, 0, 6, S);
            Assert.That((p.Centers[0].X, p.Centers[0].Y), Is.EqualTo((50.0, -51.0)));
        }

        [Test]
        public void 第二組累加在既有最低緣下方_兩組互不重疊()
        {
            var g1 = SheetLayout.Place(Three(), SheetLayout.GroupTop(null, S), 6, S);
            var existing = g1.Rects.Concat(new[] { new SheetRect(0, -6, 80, 0) }).ToList();
            var top2 = SheetLayout.GroupTop(SheetLayout.LowestBottom(existing), S);
            Assert.That(top2, Is.EqualTo(g1.Bottom - 20).Within(1e-9));
            var g2 = SheetLayout.Place(Three(), top2, 6, S);
            Assert.That(g2.Rects.Max(r => r.MaxY), Is.LessThan(g1.Bottom), "新一組整列在舊組下方");
            AssertNoOverlap(g1.Rects.Concat(g2.Rects).Concat(new[] { new SheetRect(0, top2 - 6, 80, top2) }).ToList());
        }

        [Test]
        public void 既有東西不從零開始_以最低緣為準()
        {
            var existing = new[] { new SheetRect(-300, 50, 10, 400), new SheetRect(200, -120, 500, -40) };
            Assert.That(SheetLayout.LowestBottom(existing), Is.EqualTo(-120));
            Assert.That(SheetLayout.GroupTop(-120, S), Is.EqualTo(-140));
        }

        [Test]
        public void 聯集外框換成四邊距離()
        {
            var e = ViewportExtent.Around(10, 20, new SheetRect(-40, -38, 60, 60));
            Assert.That((e.Left, e.Right, e.Up, e.Down), Is.EqualTo((50.0, 50.0, 40.0, 58.0)));
        }

        [Test]
        public void 負的距離與負的標題高_擲例外()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ViewportExtent(-1, 0, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => SheetLayout.Place(Three(), 0, -1, S));
        }

        [Test]
        public void 矩形邊貼邊不算重疊()
        {
            Assert.That(new SheetRect(0, 0, 10, 10).Overlaps(new SheetRect(10, 0, 20, 10)), Is.False);
            Assert.That(new SheetRect(0, 0, 10, 10).Overlaps(new SheetRect(9, 9, 20, 20)), Is.True);
        }

        private static void AssertNoOverlap(IReadOnlyList<SheetRect> rects)
        {
            for (int i = 0; i < rects.Count; i++)
                for (int j = i + 1; j < rects.Count; j++)
                    Assert.That(rects[i].Overlaps(rects[j]), Is.False, $"第 {i} 與第 {j} 個重疊");
        }
    }

    public class CompareNamingTests
    {
        [Test]
        public void 視圖名稱_使用者組序號樓層且清掉禁用字元()
        {
            Assert.That(CompareNaming.ViewName("ben", 3, "1F"), Is.EqualTo("框選3D - ben - 3 - 1F"));
            Assert.That(CompareNaming.ViewName("a:b", 1, "B1{x}"), Is.EqualTo("框選3D - a_b - 1 - B1_x_"));
            Assert.That(CompareNaming.ViewName("", 2, "L2"), Is.EqualTo("框選3D - 2 - L2"));
        }

        [Test]
        public void 名稱撞到就加序號_不分大小寫_同一組連續取也不撞()
        {
            var taken = new HashSet<string> { "框選3D - ben - 1 - L2", "框選3D - BEN - 1 - L3" };
            Assert.That(CompareNaming.Unique("框選3D - ben - 1 - L2", taken), Is.EqualTo("框選3D - ben - 1 - L2 (2)"));
            Assert.That(CompareNaming.Unique("框選3D - ben - 1 - L3", taken), Is.EqualTo("框選3D - ben - 1 - L3 (2)"));
            Assert.That(CompareNaming.Unique("框選3D - ben - 1 - L2", taken), Is.EqualTo("框選3D - ben - 1 - L2 (3)"));
            Assert.That(CompareNaming.Unique("框選3D - ben - 1 - L4", taken), Is.EqualTo("框選3D - ben - 1 - L4"));
        }

        [Test]
        public void 圖紙編號與名稱()
        {
            Assert.That(CompareNaming.SheetNumber("ben"), Is.EqualTo("BXT-ben"));
            Assert.That(CompareNaming.SheetNumber(" a|b "), Is.EqualTo("BXT-a_b"));
            Assert.That(CompareNaming.SheetNumber(null), Is.EqualTo("BXT"));
            Assert.That(CompareNaming.SheetName("ben"), Is.EqualTo("框選對照 - ben"));
        }

        [Test]
        public void 組標題()
        {
            var t = CompareNaming.GroupTitle(3, new DateTime(2026, 12, 20, 14, 5, 0), new[] { "B1", "1F", "2F" });
            Assert.That(t, Is.EqualTo("第 3 組　12/20 14:05　B1、1F、2F"));
        }

        [TestCase(new int[0], 1, TestName = "組序號_空圖紙得1")]
        [TestCase(new[] { 2, 3 }, 1, TestName = "組序號_第1組刪掉後遞補1")]
        [TestCase(new[] { 1, 3 }, 2, TestName = "組序號_刪掉中間號得該號")]
        [TestCase(new[] { 1, 2 }, 3, TestName = "組序號_沒有空號接在後面")]
        [TestCase(new[] { 3, 1, 1, 2, 5 }, 4, TestName = "組序號_重複與亂序也取最小空號")]
        [TestCase(new[] { 0, -2, 2 }, 1, TestName = "組序號_零與負數不算用掉")]
        public void 組序號取最小空號(int[] used, int expected)
        {
            Assert.That(CompareNaming.FirstFreeGroupIndex(used), Is.EqualTo(expected));
        }

        [Test]
        public void 組序號_沒有傳入清單得1()
        {
            Assert.That(CompareNaming.FirstFreeGroupIndex(null), Is.EqualTo(1));
            Assert.That(CompareGroups.NextIndexOnSheet(null), Is.EqualTo(1));
        }

        private static GroupMarkData Mark(string gid, int idx, string role, string level = "", string creator = "ben") =>
            new GroupMarkData(gid, idx, "2026-12-20 10:00:00", creator, level, 500, role);

        [Test]
        public void 組序號每張圖紙各自計算_跨圖紙互不影響()
        {
            // 圖紙甲有第 1、2、3 組；圖紙乙只有第 2 組（第 1 組刪掉了）
            var sheetA = new[]
            {
                Mark("a1", 1, GroupMarkData.RoleView, "L2"), Mark("a1", 1, GroupMarkData.RoleTitle),
                Mark("a2", 2, GroupMarkData.RoleView, "L2"), Mark("a3", 3, GroupMarkData.RoleTitle),
            };
            var sheetB = new[] { Mark("b2", 2, GroupMarkData.RoleView, "L3"), Mark("b2", 2, GroupMarkData.RoleTitle) };
            Assert.That(CompareGroups.NextIndexOnSheet(sheetA), Is.EqualTo(4));
            Assert.That(CompareGroups.NextIndexOnSheet(sheetB), Is.EqualTo(1), "不沿用圖紙甲的號碼");
            Assert.That(CompareGroups.NextIndexOnSheet(new GroupMarkData[0]), Is.EqualTo(1), "新圖紙從第 1 組起");
        }

        [Test]
        public void 組序號只看view與title標記_不分建立者()
        {
            var marks = new[]
            {
                GroupMarkData.ForSheet("ben", "2026-12-20 10:00:00"),          // 圖紙標記略過
                Mark("", 1, GroupMarkData.RoleView, "L2"),                     // 沒有 group_id 略過
                Mark("x", 2, "other"),                                         // 不認得的角色略過
                Mark("g", 1, GroupMarkData.RoleTitle, creator: "someone"),     // 別人建的組也算用掉
            };
            Assert.That(CompareGroups.NextIndexOnSheet(marks), Is.EqualTo(2));
        }

        [Test]
        public void 不同圖紙同號的組_視圖名稱靠加序號仍唯一()
        {
            var taken = new HashSet<string>(StringComparer.Ordinal);
            var first = CompareNaming.Unique(CompareNaming.ViewName("ben", 1, "L2"), taken);   // 圖紙甲第 1 組
            var second = CompareNaming.Unique(CompareNaming.ViewName("ben", 1, "L2"), taken);  // 圖紙乙第 1 組
            Assert.That(first, Is.EqualTo("框選3D - ben - 1 - L2"));
            Assert.That(second, Is.EqualTo("框選3D - ben - 1 - L2 (2)"));
        }

        [Test]
        public void 舊的每人一張視圖名稱不變()
        {
            Assert.That(ViewNaming.For("ben"), Is.EqualTo("框選3D - ben"));
            Assert.That(ViewNaming.For(" a:b "), Is.EqualTo("框選3D - a_b"));
            Assert.That(ViewNaming.For("  "), Is.EqualTo("框選3D"));
        }
    }

    public class GroupMarkDataTests
    {
        [Test]
        public void 寫成欄位再讀回_值相同()
        {
            var m = new GroupMarkData("2f1c0d1e-0000-4000-8000-000000000001", 7, "2026-12-20 14:05:00", "ben", "L2", 500, GroupMarkData.RoleView);
            var f = m.ToFields();
            Assert.That(f.Keys, Is.EquivalentTo(GroupMarkData.FieldNames));
            var r = GroupMarkData.FromFields(k => f[k]);
            Assert.That((r.GroupId, r.GroupIndex, r.Created, r.Creator, r.Level, r.OffsetMm, r.Role),
                Is.EqualTo((m.GroupId, 7, m.Created, "ben", "L2", 500.0, "view")));
        }

        [Test]
        public void 欄位名稱只有英數與底線()
        {
            foreach (var n in GroupMarkData.FieldNames)
                Assert.That(n, Does.Match("^[A-Za-z][A-Za-z0-9_]*$"));
        }

        [Test]
        public void 標題改角色時樓層清空_其餘不變()
        {
            var m = new GroupMarkData("g", 2, "t", "u", "L2", 300, GroupMarkData.RoleView).WithRole(GroupMarkData.RoleTitle, "");
            Assert.That((m.GroupId, m.GroupIndex, m.Level, m.Role, m.OffsetMm), Is.EqualTo(("g", 2, "", "title", 300.0)));
        }

        [Test]
        public void 沒有組ID或組序號壞掉_回null()
        {
            Assert.That(GroupMarkData.FromFields(k => k == GroupMarkData.FieldGroupIndex ? "1" : ""), Is.Null);
            Assert.That(GroupMarkData.FromFields(k => k == GroupMarkData.FieldGroupId ? "g" : "x"), Is.Null);
        }
    }

    public class CompareSheetMemoryTests
    {
        private static readonly string[] Names = { "P", "L2", "L3", "L4", "R2" };

        [Test]
        public void 寫出再讀回_樓層集合與外擴相同()
        {
            var text = CompareSheetMemory.Format(new CompareSheetSettings(new[] { "L2 樓板", "R2", "含=等號" }, 75));
            var s = CompareSheetMemory.Parse(text);
            Assert.That(s.Levels, Is.EqualTo(new[] { "L2 樓板", "R2", "含=等號" }));
            Assert.That(s.OffsetCm, Is.EqualTo(75));
        }

        [Test]
        public void 名稱含逗號分號與管線字元也不會被拆開()
        {
            var names = new[] { "A,B", "C;D", "E|F", "G、H" };
            var s = CompareSheetMemory.Parse(CompareSheetMemory.Format(new CompareSheetSettings(names, 50)));
            Assert.That(s.Levels, Is.EqualTo(names));
        }

        [Test]
        public void 名稱含換行_壓成一行()
        {
            var s = CompareSheetMemory.Parse(CompareSheetMemory.Format(new CompareSheetSettings(new[] { "A\nB" }, 50)));
            Assert.That(s.Levels, Is.EqualTo(new[] { "A B" }));
        }

        [Test]
        public void 壞行與未知欄位略過_重複的名稱只留一個()
        {
            var s = CompareSheetMemory.Parse("垃圾\n=x\nfoo=bar\r\nlevel = L2 \r\nlevel=L2\nlevel=\noffset_cm=abc\n");
            Assert.That(s.Levels, Is.EqualTo(new[] { "L2" }));
            Assert.That(s.OffsetCm, Is.EqualTo(LevelRangeSettings.DefaultOffsetCm));
        }

        [Test]
        public void 找得到的照記憶_找不到的略過_回傳由低到高()
        {
            var idx = CompareSheetMemory.Resolve(new CompareSheetSettings(new[] { "R2", "別的模型", "L2" }, 50), Names, 2);
            Assert.That(idx, Is.EqualTo(new[] { 1, 4 }));
        }

        [Test]
        public void 全都找不到_預選目前平面的樓層()
        {
            Assert.That(CompareSheetMemory.Resolve(new CompareSheetSettings(new[] { "X", "Y" }, 50), Names, 3), Is.EqualTo(new[] { 3 }));
            Assert.That(CompareSheetMemory.Resolve(CompareSheetSettings.Default, Names, 1), Is.EqualTo(new[] { 1 }));
            Assert.That(CompareSheetMemory.Resolve(null, Names, 99), Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void 檔案不存在_回預設值()
        {
            var s = CompareSheetMemory.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "compare-sheet.txt"));
            Assert.That(s.Levels, Is.Empty);
            Assert.That(s.OffsetCm, Is.EqualTo(50));
        }

        [Test]
        public void 存檔再讀檔_無BOM且值相同()
        {
            var dir = Path.Combine(Path.GetTempPath(), "bx3-test-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(dir, "compare-sheet.txt");
            try
            {
                Assert.That(CompareSheetMemory.Save(path, new CompareSheetSettings(new[] { "地下一層", "L4" }, 120)), Is.True);
                Assert.That(File.ReadAllBytes(path)[0], Is.Not.EqualTo(0xEF), "不該寫 BOM");
                var s = CompareSheetMemory.Load(path);
                Assert.That(s.Levels, Is.EqualTo(new[] { "地下一層", "L4" }));
                Assert.That(s.OffsetCm, Is.EqualTo(120));
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
        }

        [Test]
        public void 記憶檔路徑在APPDATA的BoxTo3D底下()
        {
            var p = CompareSheetMemory.DefaultPath();
            Assert.That(Path.GetFileName(p), Is.EqualTo("compare-sheet.txt"));
            Assert.That(Path.GetFileName(Path.GetDirectoryName(p)), Is.EqualTo("BoxTo3D"));
            Assert.That(p, Does.StartWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
        }
    }

    public class CompareLevelRangeTests
    {
        private static readonly double[] Elev = { -5156.2, 2463.8, 5740.4, 9804.4, 17932.4 };

        [Test]
        public void 每層各自到上一層_最高層走替代值不加外擴()
        {
            var l3 = LevelRange.Compute(Elev, 2, 2, 500, 10000);
            Assert.That((l3.Range.ZMin, l3.Range.ZMax), Is.EqualTo((5240.4, 10304.4)));
            var r2 = LevelRange.Compute(Elev, 4, 4, 500, 10000);
            Assert.That((r2.Range.ZMin, r2.Range.ZMax, r2.Range.UsedUnlimitedFallback), Is.EqualTo((17432.4, 27932.4, true)));
        }
    }
}
