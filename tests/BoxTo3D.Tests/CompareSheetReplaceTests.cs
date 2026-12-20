using System;
using System.Collections.Generic;
using System.Linq;
using BoxTo3D.Core;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    /// <summary>v0.4 取代某一組、選圖紙、圖紙標記、記憶檔圖紙欄位的純邏輯。</summary>
    public class CompareSheetReplaceTests
    {
        private static readonly LayoutSpacing S = new LayoutSpacing { Left = 0, EmptyTop = 0, GroupGap = 20, ColumnGap = 10, TitleGap = 5 };
        private const double TitleH = 6;

        /// <summary>照外掛的排法由上往下疊幾組，每組一個視埠，框高 h、視埠標題 8。</summary>
        private static List<(string key, GroupPlacement p)> Stack(params (string key, double h)[] groups)
        {
            var list = new List<(string, GroupPlacement)>();
            double? bottom = null;
            foreach (var (key, h) in groups)
            {
                var top = SheetLayout.GroupTop(bottom, S);
                var p = SheetLayout.Place(new[] { new ViewportExtent(50, 50, h / 2, h / 2 + 8) }, top, TitleH, S);
                list.Add((key, p));
                bottom = p.Bottom;
            }
            return list;
        }

        private static GroupBand Band(string key, GroupPlacement p, double dy = 0) =>
            GroupBand.From(key, p.TitleAnchor.Y + dy, p.Rects.Select(r => new SheetRect(r.MinX, r.MinY + dy, r.MaxX, r.MaxY + dy)));

        /// <summary>模擬外掛：新組放在舊組頂端，下面各組照 ReplaceShift 整體移動；回傳取代後每組的上下範圍。</summary>
        private static List<GroupBand> Replace(List<(string key, GroupPlacement p)> stack, string replacedKey, double newHeight, bool shiftBelow = true)
        {
            var bands = stack.Select(g => Band(g.key, g.p)).ToList();
            var old = bands.Single(b => b.Key == replacedKey);
            var placed = SheetLayout.Place(new[] { new ViewportExtent(50, 50, newHeight / 2, newHeight / 2 + 8) }, old.Top, TitleH, S);
            var below = SheetLayout.Below(bands, old).Select(b => b.Key).ToHashSet();
            double dy = SheetLayout.ReplaceShift(old.Bottom, placed.Bottom);
            var result = new List<GroupBand>();
            foreach (var (key, p) in stack)
            {
                if (key == replacedKey)
                    result.Add(Band("new", placed));
                else
                    result.Add(Band(key, p, shiftBelow && below.Contains(key) ? dy : 0));
            }
            return result;
        }

        private static void AssertStackedWithGap(IReadOnlyList<GroupBand> bands, double gap)
        {
            for (int i = 1; i < bands.Count; i++)
                Assert.That(bands[i - 1].Bottom - bands[i].Top, Is.EqualTo(gap).Within(1e-9),
                    $"「{bands[i - 1].Key}」底到「{bands[i].Key}」頂的組距");
        }

        [Test]
        public void 新組比較高_下面各組往下移_組距維持且不重疊_上面的不動()
        {
            var stack = Stack(("a", 80), ("b", 80), ("c", 60), ("d", 100));
            var before = stack.Select(g => Band(g.key, g.p)).ToList();
            var after = Replace(stack, "b", 140);
            Assert.That(after[0].Top, Is.EqualTo(before[0].Top));
            Assert.That(after[0].Bottom, Is.EqualTo(before[0].Bottom), "上面的組不動");
            Assert.That(after[1].Top, Is.EqualTo(before[1].Top).Within(1e-9), "新組在原列頂端");
            Assert.That(after[2].Top, Is.EqualTo(before[2].Top - 60).Within(1e-9), "高 60，下面往下 60");
            AssertStackedWithGap(after, 20);
        }

        [Test]
        public void 新組比較矮_下面各組往上移_組距維持()
        {
            var stack = Stack(("a", 80), ("b", 120), ("c", 60));
            var after = Replace(stack, "b", 40);
            Assert.That(after[2].Top, Is.EqualTo(Band("c", stack[2].p).Top + 80).Within(1e-9));
            AssertStackedWithGap(after, 20);
        }

        [Test]
        public void 一樣高_位移是零()
        {
            Assert.That(SheetLayout.ReplaceShift(-100, -100), Is.EqualTo(0));
            Assert.That(SheetLayout.ReplaceShift(-100, -160), Is.EqualTo(-60), "新組較高：往下");
            Assert.That(SheetLayout.ReplaceShift(-100, -70), Is.EqualTo(30), "新組較矮：往上");
        }

        [Test]
        public void 陽性對照_下面的組不移就重疊()
        {
            var stack = Stack(("a", 80), ("b", 80), ("c", 60));
            var after = Replace(stack, "b", 140, shiftBelow: false);
            Assert.That(after[1].Bottom, Is.LessThan(after[2].Top), "沒移時新組底低於下一組頂＝重疊");
        }

        [Test]
        public void 只算整組在舊組下面的_並排與上面的不算()
        {
            var old = new GroupBand("b", -100, -200);
            var others = new[]
            {
                new GroupBand("above", 0, -80),
                new GroupBand("beside", -150, -260),  // 上下與舊組重疊：使用者自己挪到旁邊的
                new GroupBand("touch", -200, -300),   // 頂端剛好貼著舊組底
                new GroupBand("far", -400, -500),
                old,
            };
            var below = SheetLayout.Below(others, old).Select(b => b.Key).ToList();
            Assert.That(below, Is.EqualTo(new[] { "touch", "far" }), "依頂端由高到低");
        }

        [Test]
        public void 組範圍_有標題取標題插入點_沒標題取視埠最高處()
        {
            var rects = new[] { new SheetRect(0, -100, 100, -20), new SheetRect(110, -130, 200, -11) };
            var a = GroupBand.From("a", 0, rects);
            Assert.That((a.Top, a.Bottom), Is.EqualTo((0.0, -130.0)));
            var b = GroupBand.From("b", null, rects);
            Assert.That((b.Top, b.Bottom), Is.EqualTo((-11.0, -130.0)));
            Assert.That(GroupBand.From("c", null, new SheetRect[0]), Is.Null);
            var d = GroupBand.From("d", -5, new SheetRect[0]);
            Assert.That((d.Top, d.Bottom), Is.EqualTo((-5.0, -5.0)));
        }
    }

    public class CompareSheetTargetTests
    {
        private static readonly string[] Order = { "P", "L2", "L3", "L4", "R2" };

        private static int Rank(string n)
        {
            int i = Array.IndexOf(Order, n);
            return i < 0 ? int.MaxValue : i;
        }

        [Test]
        public void 圖紙編號往下編_跳過已存在的_不分大小寫()
        {
            Assert.That(CompareNaming.NextSheetSeq("ben", new string[0]), Is.EqualTo(1));
            Assert.That(CompareNaming.NextSheetSeq("ben", new[] { "BXT-ben" }), Is.EqualTo(2));
            Assert.That(CompareNaming.NextSheetSeq("ben", new[] { "bxt-BEN", "BXT-ben-2", "BXT-ben-4" }), Is.EqualTo(3));
            Assert.That(CompareNaming.NextSheetSeq("ben", new[] { "BXT-ben-2", "A101" }), Is.EqualTo(1), "第 1 張空著就用第 1 張");
            Assert.That(CompareNaming.NextSheetSeq("ben", null), Is.EqualTo(1));
        }

        [Test]
        public void 圖紙編號與名稱帶序號()
        {
            Assert.That(CompareNaming.SheetNumber("ben", 1), Is.EqualTo("BXT-ben"));
            Assert.That(CompareNaming.SheetNumber("ben", 3), Is.EqualTo("BXT-ben-3"));
            Assert.That(CompareNaming.SheetNumber("", 2), Is.EqualTo("BXT-2"));
            Assert.That(CompareNaming.SheetName("ben", 1), Is.EqualTo("框選對照 - ben"));
            Assert.That(CompareNaming.SheetName("ben", 3), Is.EqualTo("框選對照 - ben - 3"));
            Assert.That(CompareNaming.SheetName(null, 2), Is.EqualTo("框選對照 - 2"));
            Assert.That(CompareNaming.SheetDisplay("BXT-ben-3", "框選對照 - ben - 3"), Is.EqualTo("BXT-ben-3　框選對照 - ben - 3"));
        }

        [Test]
        public void 組清單_依組序號排_樓層由低到高_不認得的排最後_圖紙標記略過()
        {
            var marks = new[]
            {
                new GroupMarkData("g-3", 3, "2026-12-20 11:00:00", "ben", "R2", 500, GroupMarkData.RoleView),
                new GroupMarkData("g-3", 3, "2026-12-20 11:00:00", "ben", "X 不在模型", 500, GroupMarkData.RoleView),
                new GroupMarkData("g-3", 3, "2026-12-20 11:00:00", "ben", "L2", 500, GroupMarkData.RoleView),
                new GroupMarkData("g-1", 1, "2026-12-20 09:05:00", "ben", "", 500, GroupMarkData.RoleTitle),
                new GroupMarkData("g-1", 1, "2026-12-20 09:05:00", "ben", "L3", 500, GroupMarkData.RoleView),
                new GroupMarkData("g-1", 1, "2026-12-20 09:05:00", "ben", "L3", 500, GroupMarkData.RoleView),
                GroupMarkData.ForSheet("ben", "2026-12-20 09:05:00"),
                null,
            };
            var groups = CompareGroups.Summarize(marks, Rank);
            Assert.That(groups.Select(g => g.GroupId), Is.EqualTo(new[] { "g-1", "g-3" }));
            Assert.That(groups[0].Levels, Is.EqualTo(new[] { "L3" }), "同一層兩張只列一次");
            Assert.That(groups[1].Levels, Is.EqualTo(new[] { "L2", "R2", "X 不在模型" }));
            Assert.That(groups[1].Display, Is.EqualTo("第 3 組　12/20 11:00　L2、R2、X 不在模型"));
        }

        [Test]
        public void 組只剩標題_也列出_顯示不留尾巴空白()
        {
            var groups = CompareGroups.Summarize(new[]
            {
                new GroupMarkData("g-5", 5, "2026-12-20 08:00:00", "ben", "", 0, GroupMarkData.RoleTitle),
            }, Rank);
            Assert.That(groups.Single().Display, Is.EqualTo("第 5 組　12/20 08:00"));
        }

        [Test]
        public void 時間讀不懂_照原字串顯示()
        {
            var g = new GroupSummary("g", 2, "昨天", new[] { "L2" });
            Assert.That(g.Display, Is.EqualTo("第 2 組　昨天　L2"));
        }

        [Test]
        public void 圖紙標記_組別欄位留空_讀回認得是圖紙()
        {
            var m = GroupMarkData.ForSheet("ben", "2026-12-20 09:05:00");
            var f = m.ToFields();
            Assert.That(f.Keys, Is.EquivalentTo(GroupMarkData.FieldNames), "同一個 schema、不加欄位");
            Assert.That(f[GroupMarkData.FieldGroupId], Is.Empty);
            Assert.That(f[GroupMarkData.FieldGroupIndex], Is.Empty);
            Assert.That(f[GroupMarkData.FieldLevel], Is.Empty);
            Assert.That(f[GroupMarkData.FieldOffsetMm], Is.Empty);
            Assert.That(f[GroupMarkData.FieldRole], Is.EqualTo("sheet"));
            Assert.That((f[GroupMarkData.FieldCreator], f[GroupMarkData.FieldCreated]), Is.EqualTo(("ben", "2026-12-20 09:05:00")));
            var r = GroupMarkData.FromFields(k => f[k]);
            Assert.That(r, Is.Not.Null);
            Assert.That(r.IsSheet, Is.True);
            Assert.That((r.Creator, r.Created), Is.EqualTo(("ben", "2026-12-20 09:05:00")));
        }

        [Test]
        public void 記憶檔_圖紙編號寫出再讀回_沒有就不寫()
        {
            var text = CompareSheetMemory.Format(new CompareSheetSettings(new[] { "L2" }, 50, "BXT-ben-2"));
            Assert.That(text, Does.Contain("sheet=BXT-ben-2\n"));
            Assert.That(CompareSheetMemory.Parse(text).Sheet, Is.EqualTo("BXT-ben-2"));
            var none = CompareSheetMemory.Format(new CompareSheetSettings(new[] { "L2" }, 50));
            Assert.That(none, Does.Not.Match("(^|\n)sheet="));
            Assert.That(CompareSheetMemory.Parse(none).Sheet, Is.Null);
            Assert.That(CompareSheetMemory.Parse("level=L2\noffset_cm=50\n").Sheet, Is.Null, "v0.4 舊記憶檔照讀");
        }

        [Test]
        public void 記憶檔_預設圖紙_找得到選它_找不到選第一張_沒有圖紙是新增()
        {
            var numbers = new[] { "BXT-ben", "BXT-ben-2" };
            Assert.That(CompareSheetMemory.ResolveSheet("BXT-ben-2", numbers), Is.EqualTo(1));
            Assert.That(CompareSheetMemory.ResolveSheet("bxt-BEN-2", numbers), Is.EqualTo(1));
            Assert.That(CompareSheetMemory.ResolveSheet("BXT-ben-9", numbers), Is.EqualTo(0));
            Assert.That(CompareSheetMemory.ResolveSheet(null, numbers), Is.EqualTo(0));
            Assert.That(CompareSheetMemory.ResolveSheet("BXT-ben", new string[0]), Is.EqualTo(0), "只有「新增一張圖紙」");
        }

        [Test]
        public void 記憶檔_上次選新增一張圖紙_預設回最後一項新增()
        {
            var numbers = new[] { "BXT-ben", "BXT-ben-2" };
            Assert.That(CompareSheetMemory.ResolveSheet("BXT-ben", numbers, newSheet: true), Is.EqualTo(2));
            Assert.That(CompareSheetMemory.ResolveSheet(null, new string[0], newSheet: true), Is.EqualTo(0));
            Assert.That(CompareSheetMemory.ResolveSheet("BXT-ben-2", numbers, newSheet: false), Is.EqualTo(1));
        }

        [Test]
        public void 記憶檔_新增圖紙與取代某組寫出再讀回()
        {
            var text = CompareSheetMemory.Format(new CompareSheetSettings(new[] { "L2" }, 50, "BXT-ben", newSheet: true, replace: true, replaceGroup: 3));
            Assert.That(text, Does.Contain("new_sheet=true\n"));
            Assert.That(text, Does.Contain("action=replace\n"));
            Assert.That(text, Does.Contain("replace_group=3\n"));
            var s = CompareSheetMemory.Parse(text);
            Assert.That((s.Sheet, s.NewSheet, s.Replace, s.ReplaceGroup), Is.EqualTo(("BXT-ben", true, true, (int?)3)));

            var append = CompareSheetMemory.Format(new CompareSheetSettings(new[] { "L2" }, 50, "BXT-ben"));
            Assert.That(append, Does.Contain("new_sheet=false\n"));
            Assert.That(append, Does.Contain("action=append\n"));
            Assert.That(append, Does.Not.Contain("replace_group="));
            var a = CompareSheetMemory.Parse(append);
            Assert.That((a.NewSheet, a.Replace, a.ReplaceGroup), Is.EqualTo((false, false, (int?)null)));
        }

        [Test]
        public void 記憶檔_新key沒有或壞值_照舊行為()
        {
            var old = CompareSheetMemory.Parse("level=L2\noffset_cm=50\nsheet=BXT-ben\n");
            Assert.That((old.NewSheet, old.Replace, old.ReplaceGroup), Is.EqualTo((false, false, (int?)null)), "舊記憶檔");
            var bad = CompareSheetMemory.Parse("new_sheet=也許\naction=刪掉\nreplace_group=abc\n");
            Assert.That((bad.NewSheet, bad.Replace, bad.ReplaceGroup), Is.EqualTo((false, false, (int?)null)));
            var zero = CompareSheetMemory.Parse("action=REPLACE\nreplace_group=0\nnew_sheet=True\n");
            Assert.That((zero.NewSheet, zero.Replace, zero.ReplaceGroup), Is.EqualTo((true, true, (int?)null)), "大小寫不分、組序號 0 略過");
            var neg = CompareSheetMemory.Parse("replace_group=-2\n");
            Assert.That(neg.ReplaceGroup, Is.Null);
        }
    }
}
