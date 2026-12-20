using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BoxTo3D.Core;
using BoxTo3D.Ui;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    /// <summary>只建立實例、不顯示：檢查預設值、結束低於起始的行為、確定與取消的結果、版面不溢出不重疊、字不被截。</summary>
    [Apartment(System.Threading.ApartmentState.STA)]
    public class LevelRangeDialogTests
    {
        private static readonly List<LevelEntry> Levels = new List<LevelEntry>
        {
            new LevelEntry("P", -5156.2),
            new LevelEntry("L2", 2463.8),
            new LevelEntry("L3", 5740.4),
            new LevelEntry("L4", 9804.4),
            new LevelEntry("R2 屋突層很長的樓層名稱", 17932.4),
        };

        [Test]
        public void 預設值帶入()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 75);
            Assert.That(d.StartCombo.SelectedIndex, Is.EqualTo(1));
            Assert.That(d.EndCombo.SelectedIndex, Is.EqualTo(2));
            Assert.That(d.OffsetInput.Value, Is.EqualTo(75m));
            Assert.That(d.StartCombo.Items[1], Is.EqualTo("L2（2.46 m）"));
            Assert.That(d.EndCombo.Items[0], Is.EqualTo("P（-5.16 m）"));
            Assert.That(d.OkButton.Enabled, Is.True);
            Assert.That(d.HintLabel.Text, Is.Empty);
        }

        [Test]
        public void 預設值超出範圍_夾回有效值()
        {
            using var d = new LevelRangeDialog(Levels, -3, 99, -10);
            Assert.That((d.StartCombo.SelectedIndex, d.EndCombo.SelectedIndex), Is.EqualTo((0, 4)));
            Assert.That(d.OffsetInput.Value, Is.EqualTo((decimal)LevelRangeSettings.DefaultOffsetCm));
        }

        [Test]
        public void 結束低於起始_確定鈕停用並提示_按確定沒有結果()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            d.StartCombo.SelectedIndex = 3;
            Assert.That(d.OkButton.Enabled, Is.False);
            Assert.That(d.HintLabel.Text, Is.EqualTo(LevelRangeDialog.EndBelowStartMessage));
            Assert.That(d.OkButton.BackColor, Is.Not.EqualTo(LevelRangeDialog.Accent), "停用要換底色，不用 opacity");
            d.Accept();
            Assert.That(d.Choice, Is.Null);
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.None));

            d.EndCombo.SelectedIndex = 4;
            Assert.That(d.OkButton.Enabled, Is.True);
            Assert.That(d.HintLabel.Text, Is.Empty);
        }

        [Test]
        public void 起訖同一層_可以確定()
        {
            using var d = new LevelRangeDialog(Levels, 2, 2, 50);
            Assert.That(d.OkButton.Enabled, Is.True);
        }

        [Test]
        public void 按確定_回傳選擇()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            d.EndCombo.SelectedIndex = 3;
            d.OffsetInput.Value = 120;
            d.Accept();
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.OK));
            Assert.That((d.Choice.StartIndex, d.Choice.EndIndex, d.Choice.OffsetCm), Is.EqualTo((1, 3, 120.0)));
        }

        [Test]
        public void 按取消_沒有結果()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            d.Cancel();
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.Cancel));
            Assert.That(d.Choice, Is.Null);
            Assert.That(d.CancelButton, Is.SameAs(d.CloseButton), "Esc 要對到取消");
            Assert.That(d.AcceptButton, Is.SameAs(d.OkButton), "Enter 要對到確定");
        }

        [Test]
        public void 確定鈕說明接著拖框_按鈕上方有拖框說明()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            Assert.That(d.OkButton.Text, Is.EqualTo("確定，接著拖框"));
            Assert.That(d.PickHintLabel.Text, Is.EqualTo("按確定後，在平面上按住滑鼠拖一個框；按 Esc 取消。"));
            Assert.That(d.PickHintLabel.Bottom, Is.LessThanOrEqualTo(d.OkButton.Top), "說明在按鈕上方");
            Assert.That(d.OkButton.Top - d.PickHintLabel.Bottom, Is.LessThanOrEqualTo(12), "緊貼按鈕，看得出是在講這顆鈕");
            Assert.That(d.PickHintLabel.Top, Is.GreaterThanOrEqualTo(d.HintLabel.Bottom), "不壓到錯誤提示");
        }

        [Test]
        public void 確定鈕是識別青底白字()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            Assert.That(d.OkButton.BackColor.ToArgb(), Is.EqualTo(ColorTranslator.FromHtml("#008080").ToArgb()));
            Assert.That(d.OkButton.ForeColor.ToArgb(), Is.EqualTo(Color.White.ToArgb()));
            Assert.That(d.OkButton.FlatStyle, Is.EqualTo(FlatStyle.Flat), "非 Flat 時系統樣式會蓋掉底色");
        }

        [Test]
        public void 控制項都在ClientSize內且互不重疊([Values(false, true)] bool invalidState)
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            if (invalidState)
                d.StartCombo.SelectedIndex = 4;
            var client = new Rectangle(Point.Empty, d.ClientSize);
            var controls = d.Controls.Cast<Control>().ToList();
            Assert.That(controls.Count, Is.EqualTo(12));
            foreach (var c in controls)
                Assert.That(client.Contains(c.Bounds), Is.True, $"{c.GetType().Name}「{c.Text}」{c.Bounds} 超出 {d.ClientSize}");
            for (int i = 0; i < controls.Count; i++)
                for (int j = i + 1; j < controls.Count; j++)
                    Assert.That(controls[i].Bounds.IntersectsWith(controls[j].Bounds), Is.False,
                        $"「{controls[i].Text}」{controls[i].Bounds} 與「{controls[j].Text}」{controls[j].Bounds} 重疊");
        }

        [Test]
        public void 標籤與按鈕的字不被截()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            d.StartCombo.SelectedIndex = 4;   // 讓提示字出現
            var labels = new[] { d.DescriptionLabel, d.StartLabel, d.EndLabel, d.OffsetLabel, d.UnitLabel, d.HintLabel, d.PickHintLabel };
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
        public void 下拉選項的字不被截()
        {
            using var d = new LevelRangeDialog(Levels, 1, 2, 50);
            foreach (var combo in new[] { d.StartCombo, d.EndCombo })
            {
                int widest = combo.Items.Cast<string>().Max(s => TextRenderer.MeasureText(s, combo.Font).Width);
                Assert.That(combo.Width - SystemInformation.VerticalScrollBarWidth, Is.GreaterThanOrEqualTo(widest));
            }
        }

        [Test]
        public void 畫面不出現技術字()
        {
            using var d = new LevelRangeDialog(Levels, 1, 4, 50);
            d.StartCombo.SelectedIndex = 4;
            var texts = d.Controls.Cast<Control>().Select(c => c.Text).Concat(new[] { d.Text })
                .Concat(d.StartCombo.Items.Cast<string>());
            foreach (var t in texts)
                foreach (var bad in new[] { "Elevation", "mm", "ProjectElevation", "Level" })
                    Assert.That(t, Does.Not.Contain(bad));
        }
    }
}
