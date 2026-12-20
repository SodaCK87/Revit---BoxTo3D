using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BoxTo3D.Core;

namespace BoxTo3D.Ui
{
    /// <summary>
    /// 拖框期間跟著游標的提示。對話框一關畫面上就沒有提示，使用者會忘了要拖框（0.4.2 實測回報）。
    /// 不能搶走焦點也不能吃滑鼠：搶了焦點 Revit 的拖框會中斷，所以不啟用、滑鼠穿透。
    /// </summary>
    internal sealed class PickHintOverlay : Form
    {
        public const string DefaultText = "按住滑鼠左鍵拖一個框，放開即完成；Esc 取消";

        internal const int WS_EX_TRANSPARENT = 0x20;
        internal const int WS_EX_TOOLWINDOW = 0x80;
        internal const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_NCHITTEST = 0x84;
        private const int HTTRANSPARENT = -1;

        internal readonly Label TextLabel;
        private readonly Timer _timer;
        private Point _lastLocation;

        public int Ticks { get; private set; }
        public int Moves { get; private set; }
        public int HiddenTicks { get; private set; }

        public PickHintOverlay(string text = DefaultText)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Palette.Accent;
            // 不到 1 讓 WinForms 把它設成分層視窗，WS_EX_TRANSPARENT 才會讓滑鼠穿透
            Opacity = 0.95;
            Padding = new Padding(8, 5, 8, 5);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TextLabel = new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = Palette.OnAccent,
                BackColor = Palette.Accent,
                Font = new Font("Microsoft JhengHei UI", 10f, FontStyle.Bold),
                Location = new Point(8, 5),
            };
            Controls.Add(TextLabel);

            _timer = new Timer { Interval = 30 };
            _timer.Tick += (s, e) => Follow();
        }

        protected override bool ShowWithoutActivation => true;

        internal bool ShowsWithoutActivation => ShowWithoutActivation;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        internal int ExStyle => CreateParams.ExStyle;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = (IntPtr)HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }

        /// <summary>依游標位置與該螢幕的工作區放到游標旁。</summary>
        internal void MoveNear(Point cursor, Rectangle area)
        {
            var (x, y) = HintPlacement.Place(cursor.X, cursor.Y, Width, Height, area.Left, area.Top, area.Right, area.Bottom);
            var next = new Point(x, y);
            if (next != _lastLocation)
            {
                Location = next;
                _lastLocation = next;
                Moves++;
            }
        }

        private void Follow()
        {
            Ticks++;
            // 使用者切到別的程式時不要蓋在別人上面
            if (!RevitIsForeground())
            {
                HiddenTicks++;
                if (Visible) Hide();
                return;
            }
            if (!Visible) Show();
            var pos = Cursor.Position;
            MoveNear(pos, Screen.FromPoint(pos).WorkingArea);
        }

        private static bool RevitIsForeground()
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            GetWindowThreadProcessId(fg, out var pid);
            return pid == (uint)Process.GetCurrentProcess().Id;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>
        /// 顯示提示、執行拖框、收掉提示。提示本身出錯不影響拖框。
        /// 紀錄 pick_hint：shown、ticks（計時器在拖框期間有沒有在跑）、moves、foreground_kept（顯示後前景視窗不是提示本身）。
        /// </summary>
        public static T Around<T>(Func<T> pick, IDictionary<string, object> log, string text = DefaultText)
        {
            PickHintOverlay hint = null;
            var info = new Dictionary<string, object> { ["shown"] = false };
            try
            {
                hint = new PickHintOverlay(text);
                var pos = Cursor.Position;
                hint.CreateControl();
                hint.MoveNear(pos, Screen.FromPoint(pos).WorkingArea);
                hint.Show();
                hint._timer.Start();
                info["shown"] = true;
                // 不比顯示前後是否相同：對話框剛關、前景還在交接，0.4.3 實測三次都判 false，拖框卻都正常完成
                info["foreground_kept"] = GetForegroundWindow() != hint.Handle;
            }
            catch (Exception ex)
            {
                info["error"] = ex.GetType().Name + ": " + ex.Message;
                hint?.Dispose();
                hint = null;
            }
            log["pick_hint"] = info;
            try
            {
                return pick();
            }
            finally
            {
                if (hint != null)
                {
                    info["ticks"] = hint.Ticks;
                    info["moves"] = hint.Moves;
                    info["hidden_ticks"] = hint.HiddenTicks;
                    hint._timer.Stop();
                    hint.Close();
                    hint.Dispose();
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }
}
