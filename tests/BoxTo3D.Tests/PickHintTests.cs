using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using BoxTo3D.Core;
using BoxTo3D.Ui;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    public class HintPlacementTests
    {
        [Test]
        public void 預設放游標右下()
        {
            Assert.That(HintPlacement.Place(100, 100, 50, 20, 0, 0, 1000, 800), Is.EqualTo((120, 120)));
        }

        [Test]
        public void 右邊放不下翻到游標左側()
        {
            Assert.That(HintPlacement.Place(990, 100, 50, 20, 0, 0, 1000, 800), Is.EqualTo((920, 120)));
        }

        [Test]
        public void 下面放不下翻到游標上方()
        {
            Assert.That(HintPlacement.Place(100, 790, 50, 20, 0, 0, 1000, 800), Is.EqualTo((120, 750)));
        }

        [Test]
        public void 副螢幕的負座標也夾在工作區內()
        {
            Assert.That(HintPlacement.Place(-1910, -5, 50, 20, -1920, 0, 0, 1040), Is.EqualTo((-1890, 15)));
        }

        [Test]
        public void 比工作區還大時貼齊左上()
        {
            Assert.That(HintPlacement.Place(10, 10, 500, 500, 0, 0, 100, 100), Is.EqualTo((0, 0)));
        }
    }

    /// <summary>浮動提示不能搶焦點、不能吃滑鼠，拖框期間計時器要在跑。</summary>
    [Apartment(System.Threading.ApartmentState.STA)]
    public class PickHintOverlayTests
    {
        [Test]
        public void 不啟用不吃滑鼠不進工作列()
        {
            using var h = new PickHintOverlay();
            Assert.That(h.ExStyle & PickHintOverlay.WS_EX_NOACTIVATE, Is.Not.Zero);
            Assert.That(h.ExStyle & PickHintOverlay.WS_EX_TRANSPARENT, Is.Not.Zero);
            Assert.That(h.ExStyle & PickHintOverlay.WS_EX_TOOLWINDOW, Is.Not.Zero);
            Assert.That(h.ShowInTaskbar, Is.False);
            Assert.That(h.TopMost, Is.True);
            Assert.That(h.ShowsWithoutActivation, Is.True);
        }

        [Test]
        public void 識別色底白字且字不被截()
        {
            using var h = new PickHintOverlay();
            h.CreateControl();
            Assert.That(h.BackColor.ToArgb(), Is.EqualTo(Palette.Accent.ToArgb()));
            Assert.That(h.TextLabel.ForeColor.ToArgb(), Is.EqualTo(Palette.OnAccent.ToArgb()));
            Assert.That(h.TextLabel.Text, Does.Contain("拖一個框").And.Contain("Esc"));
            Assert.That(h.TextLabel.Right, Is.LessThanOrEqualTo(h.ClientSize.Width));
            Assert.That(h.TextLabel.Bottom, Is.LessThanOrEqualTo(h.ClientSize.Height));
        }

        [Test]
        public void 位置照游標與工作區()
        {
            using var h = new PickHintOverlay();
            h.CreateControl();
            h.MoveNear(new Point(100, 100), new Rectangle(0, 0, 1000, 800));
            Assert.That(h.Location, Is.EqualTo(new Point(120, 120)));
        }

        [Test]
        public void 拖框期間計時器有在跑並回傳拖框結果()
        {
            var log = new Dictionary<string, object>();
            var result = PickHintOverlay.Around(() => { Pump(300); return 42; }, log);
            Assert.That(result, Is.EqualTo(42));
            var info = (Dictionary<string, object>)log["pick_hint"];
            Assert.That(info["shown"], Is.True);
            Assert.That(info.ContainsKey("error"), Is.False);
            Assert.That((int)info["ticks"], Is.GreaterThan(0));
        }

        [Test]
        public void 拖框取消時例外照樣往外丟且提示收掉()
        {
            var log = new Dictionary<string, object>();
            Assert.Throws<OperationCanceledException>(() =>
                PickHintOverlay.Around<int>(() => { Pump(50); throw new OperationCanceledException(); }, log));
            var info = (Dictionary<string, object>)log["pick_hint"];
            Assert.That(info.ContainsKey("ticks"), Is.True);
            foreach (Form f in Application.OpenForms)
                Assert.That(f, Is.Not.InstanceOf<PickHintOverlay>());
        }

        private static void Pump(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(5);
            }
        }
    }
}
