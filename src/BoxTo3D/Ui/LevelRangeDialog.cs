using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BoxTo3D.Core;

namespace BoxTo3D.Ui
{
    /// <summary>對話框按確定後的選擇：排序後樓層清單的索引與外擴（公分）。</summary>
    public sealed class LevelRangeChoice
    {
        public int StartIndex { get; }
        public int EndIndex { get; }
        public double OffsetCm { get; }

        public LevelRangeChoice(int startIndex, int endIndex, double offsetCm)
        {
            StartIndex = startIndex;
            EndIndex = endIndex;
            OffsetCm = offsetCm;
        }
    }

    /// <summary>
    /// 選起訖樓層與外擴距離的小對話框。用 WinForms 不用 WPF：Revit 會對外掛的 WPF 內容注入樣式，WinForms 不受影響。
    /// 不碰 Revit API，輸入是排序好的樓層（高程 mm），讓 dotnet test 不開 Revit 就能建立實例檢查。
    /// 版面在建構時依量到的字寬一次算好（96 DPI 座標），顯示時由 AutoScaleMode.Dpi 放大。
    /// </summary>
    public sealed class LevelRangeDialog : Form
    {
        // 識別色（identity-color 淺色組）
        internal static readonly Color Accent = ColorTranslator.FromHtml("#008080");
        internal static readonly Color OnAccent = ColorTranslator.FromHtml("#ffffff");
        internal static readonly Color DisabledBack = ColorTranslator.FromHtml("#dde4e7");
        internal static readonly Color DisabledText = ColorTranslator.FromHtml("#4e5c64");
        internal static readonly Color Panel2 = ColorTranslator.FromHtml("#f2f5f6");
        internal static readonly Color PanelWhite = ColorTranslator.FromHtml("#ffffff");
        internal static readonly Color Text1 = ColorTranslator.FromHtml("#1a1d23");
        internal static readonly Color Dim = ColorTranslator.FromHtml("#4e5c64");
        internal static readonly Color Line2 = ColorTranslator.FromHtml("#bccad2");
        internal static readonly Color Warn = ColorTranslator.FromHtml("#8a5d00");

        internal const string EndBelowStartMessage = "結束樓層不可低於起始樓層，請重新選擇。";

        private const int Pad = 12;
        private const int Gap = 8;
        private const int RowGap = 10;

        internal readonly Label DescriptionLabel;
        internal readonly Label StartLabel;
        internal readonly Label EndLabel;
        internal readonly Label OffsetLabel;
        internal readonly Label UnitLabel;
        internal readonly Label HintLabel;
        internal readonly ComboBox StartCombo;
        internal readonly ComboBox EndCombo;
        internal readonly NumericUpDown OffsetInput;
        internal readonly Button OkButton;
        internal readonly Button CloseButton;

        /// <summary>按確定後才有值；取消或關閉視窗時為 null。</summary>
        public LevelRangeChoice Choice { get; private set; }

        /// <param name="levels">由低到高排好的樓層，Elevation 單位 mm。</param>
        public LevelRangeDialog(IReadOnlyList<LevelEntry> levels, int startIndex, int endIndex, double offsetCm)
        {
            if (levels == null || levels.Count == 0)
                throw new ArgumentException("沒有樓層。", nameof(levels));

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft JhengHei UI", 9F);
            Text = "框選3D 樓層區間";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Panel2;
            ForeColor = Text1;

            DescriptionLabel = NewLabel("剖面框高度：起始樓層到結束樓層的上一層，上下各再外擴。", Dim);
            StartLabel = NewLabel("起始樓層", Text1);
            EndLabel = NewLabel("結束樓層", Text1);
            OffsetLabel = NewLabel("上下外擴", Text1);
            UnitLabel = NewLabel("公分", Text1);
            HintLabel = new Label { AutoSize = false, ForeColor = Warn, BackColor = Color.Transparent, Text = string.Empty };

            var items = levels.Select(Display).ToArray();
            StartCombo = NewCombo(items);
            EndCombo = NewCombo(items);

            OffsetInput = new NumericUpDown
            {
                Minimum = (decimal)LevelRangeSettings.MinOffsetCm,
                Maximum = (decimal)LevelRangeSettings.MaxOffsetCm,
                DecimalPlaces = 0,
                Increment = 10,
                TextAlign = HorizontalAlignment.Right,
                BackColor = PanelWhite,
                ForeColor = Text1,
            };

            OkButton = NewButton("確定");
            CloseButton = NewButton("取消");
            CloseButton.BackColor = PanelWhite;
            CloseButton.ForeColor = Text1;
            CloseButton.FlatAppearance.BorderColor = Line2;
            CloseButton.DialogResult = DialogResult.Cancel;
            OkButton.Click += (s, e) => Accept();
            CloseButton.Click += (s, e) => Cancel();
            AcceptButton = OkButton;
            CancelButton = CloseButton;

            Controls.AddRange(new Control[]
            {
                DescriptionLabel, StartLabel, StartCombo, EndLabel, EndCombo,
                OffsetLabel, OffsetInput, UnitLabel, HintLabel, OkButton, CloseButton,
            });

            StartCombo.SelectedIndex = Clamp(startIndex, levels.Count);
            EndCombo.SelectedIndex = Clamp(endIndex, levels.Count);
            OffsetInput.Value = (decimal)(LevelRangeSettings.IsValidOffset(offsetCm) ? offsetCm : LevelRangeSettings.DefaultOffsetCm);
            StartCombo.SelectedIndexChanged += (s, e) => UpdateState();
            EndCombo.SelectedIndexChanged += (s, e) => UpdateState();

            DoLayout(items);
            UpdateState();
            ResumeLayout(false);
        }

        /// <summary>結束低於起始時停用確定鈕並顯示提示，不自動對調：對調會悄悄改掉使用者剛選的值。</summary>
        public bool IsValid => EndCombo.SelectedIndex >= StartCombo.SelectedIndex;

        /// <summary>確定鈕的動作；測試直接呼叫（未顯示的表單 PerformClick 不會觸發）。</summary>
        internal void Accept()
        {
            if (!IsValid)
                return;
            Choice = new LevelRangeChoice(StartCombo.SelectedIndex, EndCombo.SelectedIndex, (double)OffsetInput.Value);
            DialogResult = DialogResult.OK;
        }

        internal void Cancel()
        {
            Choice = null;
            DialogResult = DialogResult.Cancel;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (DialogResult != DialogResult.OK)
                Choice = null;
            base.OnFormClosing(e);
        }

        internal static string Display(LevelEntry l) =>
            l.Name + "（" + (l.Elevation / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " m）";

        private void UpdateState()
        {
            bool ok = IsValid;
            OkButton.Enabled = ok;
            // 停用不用 opacity，另給一組字色與底色
            OkButton.BackColor = ok ? Accent : DisabledBack;
            OkButton.ForeColor = ok ? OnAccent : DisabledText;
            OkButton.FlatAppearance.BorderColor = ok ? Accent : Line2;
            HintLabel.Text = ok ? string.Empty : EndBelowStartMessage;
        }

        private void DoLayout(string[] items)
        {
            // 標籤不用 AutoSize：AutoSize 給的寬比 TextRenderer.MeasureText 少 1 px（測試量到），改成量好再留邊距
            foreach (var l in new[] { DescriptionLabel, StartLabel, EndLabel, OffsetLabel, UnitLabel })
            {
                var sz = TextRenderer.MeasureText(l.Text, Font);
                l.Size = new Size(sz.Width + 4, sz.Height + 2);
            }
            var rowLabels = new[] { StartLabel, EndLabel, OffsetLabel };
            int labelW = rowLabels.Max(l => l.Width);
            int fieldX = Pad + labelW + Gap;

            int itemW = items.Max(s => TextRenderer.MeasureText(s, Font).Width);
            int comboW = Math.Max(200, itemW + SystemInformation.VerticalScrollBarWidth + 16);
            int rowH = Math.Max(Math.Max(StartCombo.PreferredHeight, OffsetInput.PreferredHeight), StartLabel.Height);

            int y = Pad;
            DescriptionLabel.Location = new Point(Pad, y);
            y += DescriptionLabel.Height + RowGap;

            void Row(Label label, Control field, int fieldW)
            {
                field.SetBounds(fieldX, y, fieldW, rowH);
                label.Location = new Point(Pad, y + (rowH - label.Height) / 2);
                y += rowH + RowGap;
            }

            Row(StartLabel, StartCombo, comboW);
            Row(EndLabel, EndCombo, comboW);
            int numW = Math.Max(80, TextRenderer.MeasureText("2000", Font).Width + 40);
            int unitY = y;
            Row(OffsetLabel, OffsetInput, numW);
            UnitLabel.Location = new Point(fieldX + numW + Gap, unitY + (rowH - UnitLabel.Height) / 2);

            var hintSize = TextRenderer.MeasureText(EndBelowStartMessage, Font);
            HintLabel.SetBounds(Pad, y, hintSize.Width + 4, hintSize.Height + 2);
            y += HintLabel.Height + RowGap;

            int contentRight = new[]
            {
                fieldX + comboW,
                UnitLabel.Right,
                DescriptionLabel.Right,
                HintLabel.Right,
            }.Max();

            int btnW = new[] { OkButton, CloseButton }.Max(b => TextRenderer.MeasureText(b.Text, Font).Width) + 36;
            btnW = Math.Max(btnW, 84);
            int btnH = Math.Max(30, TextRenderer.MeasureText("確定", Font).Height + 12);
            int clientW = Math.Max(contentRight, Pad + btnW * 2 + Gap) + Pad;
            CloseButton.SetBounds(clientW - Pad - btnW, y, btnW, btnH);
            OkButton.SetBounds(CloseButton.Left - Gap - btnW, y, btnW, btnH);
            y += btnH + Pad;

            ClientSize = new Size(clientW, y);
        }

        private static Label NewLabel(string text, Color fore) =>
            new Label { AutoSize = false, Text = text, ForeColor = fore, BackColor = Color.Transparent };

        private static ComboBox NewCombo(string[] items)
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = PanelWhite,
                ForeColor = Text1,
                MaxDropDownItems = 15,
            };
            c.Items.AddRange(items);
            return c;
        }

        private static Button NewButton(string text)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderSize = 1;
            return b;
        }

        private static int Clamp(int i, int count) => Math.Max(0, Math.Min(count - 1, i));
    }
}
