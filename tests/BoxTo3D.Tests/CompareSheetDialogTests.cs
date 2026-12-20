using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BoxTo3D.Core;
using BoxTo3D.Ui;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    /// <summary>只建立實例、不顯示：預選、至少一層、確定與取消、多選模式、版面、截字、技術字。</summary>
    [Apartment(System.Threading.ApartmentState.STA)]
    public class CompareSheetDialogTests
    {
        private static readonly List<LevelEntry> Levels = new List<LevelEntry>
        {
            new LevelEntry("P", -5156.2),
            new LevelEntry("L2", 2463.8),
            new LevelEntry("L3", 5740.4),
            new LevelEntry("L4", 9804.4),
            new LevelEntry("R2 屋突層很長的樓層名稱", 17932.4),
        };

        // 第一張有兩組（序號故意倒著給，清單要依序號排）、第二張沒有組
        private static readonly List<SheetTarget> Sheets = new List<SheetTarget>
        {
            new SheetTarget("BXT-ben", "框選對照 - ben", CompareGroups.Summarize(new[]
            {
                new GroupMarkData("g-2", 2, "2026-12-20 10:27:00", "ben", "L4", 500, GroupMarkData.RoleView),
                new GroupMarkData("g-2", 2, "2026-12-20 10:27:00", "ben", "L2", 500, GroupMarkData.RoleView),
                new GroupMarkData("g-2", 2, "2026-12-20 10:27:00", "ben", "", 500, GroupMarkData.RoleTitle),
                new GroupMarkData("g-1", 1, "2026-12-20 09:05:00", "ben", "R2 屋突層很長的樓層名稱", 500, GroupMarkData.RoleView),
            }, n => Levels.FindIndex(l => l.Name == n))),
            new SheetTarget("BXT-ben-2", "框選對照 - ben - 2", new List<GroupSummary>()),
        };

        private static CompareSheetDialog WithSheets(int sheetIndex) =>
            new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, sheetIndex);

        [Test]
        public void 預選與外擴帶入_清單顯示名稱與公尺()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 3, 1 }, 75);
            Assert.That(d.SelectedIndices, Is.EqualTo(new[] { 1, 3 }));
            Assert.That(d.OffsetInput.Value, Is.EqualTo(75m));
            Assert.That(d.LevelList.Items[0], Is.EqualTo("P（-5.16 m）"));
            Assert.That(d.LevelList.Items.Count, Is.EqualTo(5));
            Assert.That(d.OkButton.Enabled, Is.True);
            Assert.That(d.HintLabel.Text, Is.Empty);
        }

        [Test]
        public void 清單是Ctrl與Shift加減選的多選模式()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50);
            Assert.That(d.LevelList.SelectionMode, Is.EqualTo(SelectionMode.MultiExtended));
        }

        [Test]
        public void 超出範圍的預選略過_外擴壞值用預設()
        {
            using var d = new CompareSheetDialog(Levels, new[] { -1, 2, 99 }, -10);
            Assert.That(d.SelectedIndices, Is.EqualTo(new[] { 2 }));
            Assert.That(d.OffsetInput.Value, Is.EqualTo((decimal)LevelRangeSettings.DefaultOffsetCm));
        }

        [Test]
        public void 一層都沒選_確定鈕停用並提示_按確定沒有結果()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50);
            d.LevelList.ClearSelected();
            Assert.That(d.OkButton.Enabled, Is.False);
            Assert.That(d.HintLabel.Text, Is.EqualTo(CompareSheetDialog.NoLevelMessage));
            Assert.That(d.OkButton.BackColor, Is.Not.EqualTo(Palette.Accent), "停用要換底色，不用 opacity");
            d.Accept();
            Assert.That(d.Choice, Is.Null);
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.None));

            d.LevelList.SetSelected(4, true);
            Assert.That(d.OkButton.Enabled, Is.True);
            Assert.That(d.HintLabel.Text, Is.Empty);
        }

        [Test]
        public void 沒有預選_一開就停用()
        {
            using var d = new CompareSheetDialog(Levels, new int[0], 50);
            Assert.That(d.OkButton.Enabled, Is.False);
        }

        [Test]
        public void 按確定_回傳由低到高的索引與外擴()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 4 }, 50);
            d.LevelList.SetSelected(0, true);
            d.LevelList.SetSelected(2, true);
            d.LevelList.SetSelected(4, false);
            d.OffsetInput.Value = 120;
            d.Accept();
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.OK));
            Assert.That(d.Choice.Indices, Is.EqualTo(new[] { 0, 2 }));
            Assert.That(d.Choice.OffsetCm, Is.EqualTo(120.0));
        }

        [Test]
        public void 按取消_沒有結果()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50);
            d.Cancel();
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.Cancel));
            Assert.That(d.Choice, Is.Null);
            Assert.That(d.CancelButton, Is.SameAs(d.CloseButton));
            Assert.That(d.AcceptButton, Is.SameAs(d.OkButton));
        }

        [Test]
        public void 確定鈕是識別青底白字_清單自繪選取列()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50);
            Assert.That(d.OkButton.BackColor.ToArgb(), Is.EqualTo(ColorTranslator.FromHtml("#008080").ToArgb()));
            Assert.That(d.OkButton.ForeColor.ToArgb(), Is.EqualTo(Color.White.ToArgb()));
            Assert.That(d.OkButton.FlatStyle, Is.EqualTo(FlatStyle.Flat));
            Assert.That(d.LevelList.DrawMode, Is.EqualTo(DrawMode.OwnerDrawFixed), "系統預設選取色不是識別色");
        }

        [Test]
        public void 控制項都在ClientSize內且互不重疊([Values(false, true)] bool invalidState, [Values(false, true)] bool withSheets)
        {
            using var d = withSheets ? WithSheets(0) : new CompareSheetDialog(Levels, new[] { 1 }, 50);
            if (invalidState)
                d.LevelList.ClearSelected();
            if (withSheets)
                d.ReplaceRadio.Checked = true;
            var client = new Rectangle(Point.Empty, d.ClientSize);
            var controls = d.Controls.Cast<Control>().ToList();
            Assert.That(controls.Count, Is.EqualTo(19));
            foreach (var c in controls)
                Assert.That(client.Contains(c.Bounds), Is.True, $"{c.GetType().Name}「{c.Text}」{c.Bounds} 超出 {d.ClientSize}");
            for (int i = 0; i < controls.Count; i++)
                for (int j = i + 1; j < controls.Count; j++)
                    Assert.That(controls[i].Bounds.IntersectsWith(controls[j].Bounds), Is.False,
                        $"「{controls[i].Text}」{controls[i].Bounds} 與「{controls[j].Text}」{controls[j].Bounds} 重疊");
        }

        [Test]
        public void 確定鈕說明接著拖框_按鈕上方有拖框說明([Values(false, true)] bool withSheets)
        {
            using var d = withSheets ? WithSheets(0) : new CompareSheetDialog(Levels, new[] { 1 }, 50);
            Assert.That(d.OkButton.Text, Is.EqualTo("確定，接著拖框"));
            Assert.That(d.PickHintLabel.Text, Is.EqualTo("按確定後，在平面上按住滑鼠拖一個框；按 Esc 取消。"));
            Assert.That(d.PickHintLabel.Bottom, Is.LessThanOrEqualTo(d.OkButton.Top), "說明在按鈕上方");
            Assert.That(d.OkButton.Top - d.PickHintLabel.Bottom, Is.LessThanOrEqualTo(12), "緊貼按鈕，看得出是在講這顆鈕");
            Assert.That(d.PickHintLabel.Top, Is.GreaterThanOrEqualTo(d.HintLabel.Bottom), "不壓到錯誤提示");
        }

        [Test]
        public void 標籤與按鈕的字不被截()
        {
            using var d = new CompareSheetDialog(Levels, new int[0], 50);
            var labels = new[] { d.DescriptionLabel, d.HelpLabel, d.LevelsLabel, d.OffsetLabel, d.UnitLabel, d.SheetLabel, d.SheetNameLabel, d.ActionLabel, d.HintLabel, d.PickHintLabel };
            foreach (var l in labels)
            {
                var need = TextRenderer.MeasureText(l.Text, l.Font);
                Assert.That(l.Width, Is.GreaterThanOrEqualTo(need.Width), $"「{l.Text}」寬 {l.Width} < {need.Width}");
                Assert.That(l.Height, Is.GreaterThanOrEqualTo(need.Height), $"「{l.Text}」高 {l.Height} < {need.Height}");
            }
            foreach (var b in new[] { d.OkButton, d.CloseButton })
            {
                var need = TextRenderer.MeasureText(b.Text, b.Font);
                Assert.That(b.Width, Is.GreaterThan(need.Width + 8));
                Assert.That(b.Height, Is.GreaterThan(need.Height));
            }
        }

        [Test]
        public void 清單的字不被截_列高夠高_至少看得到五列()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50);
            var list = d.LevelList;
            int widest = list.Items.Cast<string>().Max(s => TextRenderer.MeasureText(s, list.Font).Width);
            Assert.That(list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4, Is.GreaterThanOrEqualTo(widest));
            Assert.That(list.ItemHeight, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText("樓", list.Font).Height));
            Assert.That(list.Height / list.ItemHeight, Is.GreaterThanOrEqualTo(5));
        }

        [Test]
        public void 很多樓層時清單限高_不撐爆對話框()
        {
            var many = Enumerable.Range(0, 40).Select(i => new LevelEntry("L" + i, i * 3000.0)).ToList();
            using var d = new CompareSheetDialog(many, new[] { 0 }, 50);
            Assert.That(d.LevelList.Height / d.LevelList.ItemHeight, Is.LessThanOrEqualTo(12));
        }

        [Test]
        public void 畫面不出現技術字()
        {
            using var d = WithSheets(0);
            var texts = d.Controls.Cast<Control>().Select(c => c.Text).Concat(new[] { d.Text })
                .Concat(d.LevelList.Items.Cast<string>())
                .Concat(d.SheetCombo.Items.Cast<object>().Select(d.SheetCombo.GetItemText))
                .Concat(d.GroupCombo.Items.Cast<object>().Select(d.GroupCombo.GetItemText));
            foreach (var t in texts)
                foreach (var bad in new[] { "Elevation", "mm", "ProjectElevation", "Level", "View3D", "Viewport", "MultiExtended",
                    "group_id", "g-1", "g-2", "ViewSheet", "role", "sheet" })
                    Assert.That(t, Does.Not.Contain(bad));
        }

        [Test]
        public void 圖紙清單_外掛的圖紙加最後一項新增_預設照傳入索引()
        {
            using var d = WithSheets(1);
            var items = d.SheetCombo.Items.Cast<object>().Select(d.SheetCombo.GetItemText).ToList();
            Assert.That(items, Is.EqualTo(new[] { "BXT-ben　框選對照 - ben", "BXT-ben-2　框選對照 - ben - 2", "新增一張圖紙" }));
            Assert.That(d.SelectedSheetIndex, Is.EqualTo(1));
            Assert.That(d.NewGroupRadio.Checked, Is.True, "預設新增一組");
        }

        [Test]
        public void 沒有任何對照圖紙_只有新增一張_取代停用()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, new List<SheetTarget>(), 0);
            Assert.That(d.SheetCombo.Items.Count, Is.EqualTo(1));
            Assert.That(d.SelectedSheetIndex, Is.EqualTo(-1));
            Assert.That(d.ReplaceRadio.Enabled, Is.False);
            Assert.That(d.GroupCombo.Enabled, Is.False);
        }

        [Test]
        public void 預設索引超出範圍_用第一張()
        {
            using var d = WithSheets(9);
            Assert.That(d.SelectedSheetIndex, Is.EqualTo(0));
        }

        [Test]
        public void 組清單依組序號排_顯示序號時間與樓層()
        {
            using var d = WithSheets(0);
            var items = d.GroupCombo.Items.Cast<object>().Select(d.GroupCombo.GetItemText).ToList();
            Assert.That(items, Is.EqualTo(new[] { "第 1 組　12/20 09:05　R2 屋突層很長的樓層名稱", "第 2 組　12/20 10:27　L2、L4" }));
            Assert.That(d.ReplaceRadio.Enabled, Is.True);
            Assert.That(d.GroupCombo.Enabled, Is.False, "還沒選取代時組清單不能選");
            d.ReplaceRadio.Checked = true;
            Assert.That(d.GroupCombo.Enabled, Is.True);
            Assert.That(d.GroupCombo.SelectedIndex, Is.EqualTo(0));
        }

        [Test]
        public void 換到沒有組的圖紙或新增圖紙_取代停用並退回新增一組_換回來組清單跟著換()
        {
            using var d = WithSheets(0);
            d.ReplaceRadio.Checked = true;
            d.SheetCombo.SelectedIndex = 1;
            Assert.That(d.GroupCombo.Items.Count, Is.EqualTo(0));
            Assert.That(d.ReplaceRadio.Enabled, Is.False);
            Assert.That(d.NewGroupRadio.Checked, Is.True);
            Assert.That(d.GroupCombo.Enabled, Is.False);

            d.SheetCombo.SelectedIndex = 0;
            Assert.That(d.GroupCombo.Items.Count, Is.EqualTo(2));
            Assert.That(d.ReplaceRadio.Enabled, Is.True);

            d.SheetCombo.SelectedIndex = 2;
            Assert.That(d.SelectedSheetIndex, Is.EqualTo(-1));
            Assert.That(d.ReplaceRadio.Enabled, Is.False);
            Assert.That(d.GroupCombo.Items.Count, Is.EqualTo(0));
        }

        [Test]
        public void 按確定_帶回圖紙與要取代的組()
        {
            using var d = WithSheets(0);
            d.ReplaceRadio.Checked = true;
            d.GroupCombo.SelectedIndex = 1;
            d.Accept();
            Assert.That(d.Choice.SheetIndex, Is.EqualTo(0));
            Assert.That(d.Choice.ReplaceGroupId, Is.EqualTo("g-2"));
            Assert.That(d.Choice.IsReplace, Is.True);
        }

        [Test]
        public void 按確定_新增一組時不帶組_新增圖紙時索引是負一()
        {
            using (var d = WithSheets(0))
            {
                d.Accept();
                Assert.That((d.Choice.SheetIndex, d.Choice.ReplaceGroupId), Is.EqualTo((0, (string)null)));
            }
            using (var d = WithSheets(2))
            {
                d.Accept();
                Assert.That(d.Choice.IsNewSheet, Is.True);
                Assert.That(d.Choice.ReplaceGroupId, Is.Null);
            }
        }

        // ---- 記住上次的選擇 ----

        [Test]
        public void 記住新增一張圖紙_預設選新增並退回新增一組()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, Sheets.Count, "框選對照 - ben - 3", replace: true, replaceGroupIndex: 2);
            Assert.That(d.SelectedSheetIndex, Is.EqualTo(-1));
            Assert.That(d.SheetCombo.SelectedItem, Is.EqualTo(CompareSheetDialog.NewSheetText));
            Assert.That(d.NewGroupRadio.Checked, Is.True, "新增一張圖紙沒有組可取代");
            Assert.That(d.ReplaceRadio.Enabled, Is.False);
        }

        [Test]
        public void 記住取代_預選取代與記住的組()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, 0, replace: true, replaceGroupIndex: 2);
            Assert.That(d.ReplaceRadio.Checked, Is.True);
            Assert.That(d.GroupCombo.Enabled, Is.True);
            Assert.That(((GroupSummary)d.GroupCombo.SelectedItem).GroupIndex, Is.EqualTo(2));
            d.Accept();
            Assert.That((d.Choice.ReplaceGroupId, d.Choice.ReplaceGroupIndex), Is.EqualTo(("g-2", (int?)2)));
        }

        [Test]
        public void 記住取代_組序號不在了選第一組()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, 0, replace: true, replaceGroupIndex: 7);
            Assert.That(d.ReplaceRadio.Checked, Is.True);
            Assert.That(d.GroupCombo.SelectedIndex, Is.EqualTo(0));
            using var none = new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, 0, replace: true);
            Assert.That(none.GroupCombo.SelectedIndex, Is.EqualTo(0));
        }

        [Test]
        public void 記住取代_圖紙沒有組_退回新增一組()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, 1, replace: true, replaceGroupIndex: 1);
            Assert.That(d.NewGroupRadio.Checked, Is.True);
            Assert.That(d.ReplaceRadio.Checked, Is.False);
            d.Accept();
            Assert.That((d.Choice.ReplaceGroupId, d.Choice.ReplaceGroupIndex), Is.EqualTo(((string)null, (int?)null)));
        }

        [Test]
        public void 沒記住取代_預設新增一組()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, 0, replace: false, replaceGroupIndex: 2);
            Assert.That(d.NewGroupRadio.Checked, Is.True);
        }

        // ---- 圖紙名稱 ----

        [Test]
        public void 名稱欄_既有圖紙帶入目前名稱_新增帶入預設名稱_切換跟著換()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, Sheets, 0, "框選對照 - ben - 3");
            Assert.That(d.SheetNameInput.Text, Is.EqualTo("框選對照 - ben"));
            d.SheetCombo.SelectedIndex = 1;
            Assert.That(d.SheetNameInput.Text, Is.EqualTo("框選對照 - ben - 2"));
            d.SheetNameInput.Text = "我改過的";
            d.SheetCombo.SelectedIndex = 2;
            Assert.That(d.SheetNameInput.Text, Is.EqualTo("框選對照 - ben - 3"));
            d.SheetCombo.SelectedIndex = 0;
            Assert.That(d.SheetNameInput.Text, Is.EqualTo("框選對照 - ben"));
        }

        [Test]
        public void 名稱欄_沒給預設名稱用框選對照()
        {
            using var d = new CompareSheetDialog(Levels, new[] { 1 }, 50, new List<SheetTarget>(), 0);
            Assert.That(d.SheetNameInput.Text, Is.EqualTo(CompareNaming.SheetNamePrefix));
        }

        [Test]
        public void 按確定_帶回清理過的圖紙名稱()
        {
            using var d = WithSheets(0);
            d.SheetNameInput.Text = "  2F:3F 對照?  ";
            d.Accept();
            Assert.That(d.Choice.SheetName, Is.EqualTo("2F_3F 對照_"));
        }

        [Test]
        public void 名稱空白或清完是空的_確定鈕停用並提示_按確定沒有結果()
        {
            using var d = WithSheets(0);
            foreach (var blank in new[] { "", "   " })
            {
                d.SheetNameInput.Text = blank;
                Assert.That(d.OkButton.Enabled, Is.False, $"「{blank}」");
                Assert.That(d.HintLabel.Text, Is.EqualTo(CompareSheetDialog.NoNameMessage));
                d.Accept();
                Assert.That(d.Choice, Is.Null);
                Assert.That(d.DialogResult, Is.EqualTo(DialogResult.None));
            }
            d.LevelList.ClearSelected();
            Assert.That(d.HintLabel.Text, Is.EqualTo(CompareSheetDialog.NoLevelMessage), "兩個都缺先提示樓層");
            d.LevelList.SetSelected(1, true);
            d.SheetNameInput.Text = "新名稱";
            Assert.That(d.OkButton.Enabled, Is.True);
            Assert.That(d.HintLabel.Text, Is.Empty);
        }

        [Test]
        public void 名稱欄在圖紙下拉正下方_同寬_容得下名稱_錯誤提示不被截()
        {
            using var d = WithSheets(0);
            Assert.That(d.SheetNameInput.Left, Is.EqualTo(d.SheetCombo.Left));
            Assert.That(d.SheetNameInput.Width, Is.EqualTo(d.SheetCombo.Width));
            Assert.That(d.SheetNameInput.Top, Is.GreaterThan(d.SheetCombo.Bottom));
            Assert.That(d.SheetNameInput.Bottom, Is.LessThan(d.NewGroupRadio.Top));
            Assert.That(d.SheetNameInput.Height, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText("樓", d.SheetNameInput.Font).Height));
            int widest = Sheets.Select(s => s.Name).Max(t => TextRenderer.MeasureText(t, d.SheetNameInput.Font).Width);
            Assert.That(d.SheetNameInput.ClientSize.Width, Is.GreaterThanOrEqualTo(widest + 4));
            Assert.That(d.SheetNameLabel.Right, Is.LessThanOrEqualTo(d.SheetNameInput.Left));
            d.SheetNameInput.Text = "";
            var need = TextRenderer.MeasureText(d.HintLabel.Text, d.HintLabel.Font);
            Assert.That(d.HintLabel.Width, Is.GreaterThanOrEqualTo(need.Width));
            Assert.That(d.HintLabel.Height, Is.GreaterThanOrEqualTo(need.Height));
        }

        [Test]
        public void 單選鈕與下拉清單的字不被截()
        {
            using var d = WithSheets(0);
            foreach (var r in new[] { d.NewGroupRadio, d.ReplaceRadio })
                Assert.That(r.Width, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText(r.Text, r.Font).Width + 16), r.Text);
            int btn = SystemInformation.VerticalScrollBarWidth;
            foreach (var c in new[] { d.SheetCombo, d.GroupCombo })
            {
                int widest = Sheets.SelectMany(s => s.Groups).Select(g => g.Display)
                    .Concat(d.SheetCombo.Items.Cast<object>().Select(d.SheetCombo.GetItemText))
                    .Where(t => c == d.SheetCombo ? !t.StartsWith("第") : t.StartsWith("第"))
                    .Max(t => TextRenderer.MeasureText(t, c.Font).Width);
                Assert.That(c.Width - btn - 4, Is.GreaterThanOrEqualTo(widest), c.Name);
                Assert.That(c.ItemHeight, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText("樓", c.Font).Height));
                Assert.That(c.DrawMode, Is.EqualTo(DrawMode.OwnerDrawFixed), "系統預設選取色不是識別色");
            }
        }
    }
}
