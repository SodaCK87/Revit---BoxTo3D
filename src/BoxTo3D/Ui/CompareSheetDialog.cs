using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BoxTo3D.Core;

namespace BoxTo3D.Ui
{
    /// <summary>對照圖紙對話框按確定後的選擇：排序後樓層清單的索引（由低到高）與外擴（公分）。</summary>
    public sealed class CompareSheetChoice
    {
        public IReadOnlyList<int> Indices { get; }
        public double OffsetCm { get; }

        public CompareSheetChoice(IReadOnlyList<int> indices, double offsetCm)
        {
            Indices = indices;
            OffsetCm = offsetCm;
        }
    }

    /// <summary>
    /// 選要對照的樓層（可多選）與外擴距離。版面、配色、測試方式照 LevelRangeDialog：
    /// WinForms 純程式碼建、不碰 Revit API、建構時依量到的字寬一次排好（96 DPI 座標），顯示時由 AutoScaleMode.Dpi 放大。
    /// 清單用 MultiExtended：Ctrl 點選加減、Shift 點選連續選取（使用者定案）。
    /// </summary>
    public sealed class CompareSheetDialog : Form
    {
        internal const string NoLevelMessage = "請至少選一層。";
        internal const string HelpText = "按住 Ctrl 點選可加選或取消，按住 Shift 點選可連續選取。";

        private const int Pad = 12;
        private const int Gap = 8;
        private const int RowGap = 10;
        private const int MaxVisibleRows = 12;
        private const int MinVisibleRows = 5;

        internal readonly Label DescriptionLabel;
        internal readonly Label HelpLabel;
        internal readonly Label LevelsLabel;
        internal readonly ListBox LevelList;
        internal readonly Label OffsetLabel;
        internal readonly NumericUpDown OffsetInput;
        internal readonly Label UnitLabel;
        internal readonly Label HintLabel;
        internal readonly Button OkButton;
        internal readonly Button CloseButton;

        /// <summary>按確定後才有值；取消或關閉視窗時為 null。</summary>
        public CompareSheetChoice Choice { get; private set; }

        /// <param name="levels">由低到高排好的樓層，Elevation 單位 mm。</param>
        /// <param name="selected">預選的索引；超出範圍的略過。</param>
        public CompareSheetDialog(IReadOnlyList<LevelEntry> levels, IEnumerable<int> selected, double offsetCm)
        {
            if (levels == null || levels.Count == 0)
                throw new ArgumentException("沒有樓層。", nameof(levels));

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft JhengHei UI", 9F);
            Text = "框選3D 對照圖紙";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Palette.Panel2;
            ForeColor = Palette.Text1;

            DescriptionLabel = NewLabel("選要對照的樓層，每層建一張 3D 視圖，放到你的對照圖紙上。", Palette.Text1);
            HelpLabel = NewLabel(HelpText, Palette.Dim);
            LevelsLabel = NewLabel("樓層", Palette.Text1);
            OffsetLabel = NewLabel("上下外擴", Palette.Text1);
            UnitLabel = NewLabel("公分", Palette.Text1);
            HintLabel = new Label { AutoSize = false, ForeColor = Palette.Warn, BackColor = Color.Transparent, Text = string.Empty };

            var items = levels.Select(LevelRangeDialog.Display).ToArray();
            LevelList = new ListBox
            {
                SelectionMode = SelectionMode.MultiExtended,
                // 自繪選取列：系統預設的選取色不是識別色
                DrawMode = DrawMode.OwnerDrawFixed,
                IntegralHeight = false,
                BackColor = Palette.PanelWhite,
                ForeColor = Palette.Text1,
                BorderStyle = BorderStyle.FixedSingle,
            };
            LevelList.Items.AddRange(items);
            LevelList.DrawItem += DrawLevelItem;

            OffsetInput = new NumericUpDown
            {
                Minimum = (decimal)LevelRangeSettings.MinOffsetCm,
                Maximum = (decimal)LevelRangeSettings.MaxOffsetCm,
                DecimalPlaces = 0,
                Increment = 10,
                TextAlign = HorizontalAlignment.Right,
                BackColor = Palette.PanelWhite,
                ForeColor = Palette.Text1,
            };

            OkButton = NewButton("確定");
            CloseButton = NewButton("取消");
            CloseButton.BackColor = Palette.PanelWhite;
            CloseButton.ForeColor = Palette.Text1;
            CloseButton.FlatAppearance.BorderColor = Palette.Line2;
            CloseButton.DialogResult = DialogResult.Cancel;
            OkButton.Click += (s, e) => Accept();
            CloseButton.Click += (s, e) => Cancel();
            AcceptButton = OkButton;
            CancelButton = CloseButton;

            Controls.AddRange(new Control[]
            {
                DescriptionLabel, HelpLabel, LevelsLabel, LevelList,
                OffsetLabel, OffsetInput, UnitLabel, HintLabel, OkButton, CloseButton,
            });

            foreach (var i in (selected ?? Enumerable.Empty<int>()).Distinct())
                if (i >= 0 && i < levels.Count)
                    LevelList.SetSelected(i, true);
            OffsetInput.Value = (decimal)(LevelRangeSettings.IsValidOffset(offsetCm) ? offsetCm : LevelRangeSettings.DefaultOffsetCm);
            LevelList.SelectedIndexChanged += (s, e) => UpdateState();

            DoLayout(items);
            UpdateState();
            ResumeLayout(false);
        }

        /// <summary>至少選一層才可以按確定。</summary>
        public bool IsValid => LevelList.SelectedIndices.Count > 0;

        /// <summary>目前選的索引，由低到高。</summary>
        public List<int> SelectedIndices => LevelList.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();

        /// <summary>確定鈕的動作；測試直接呼叫（未顯示的表單 PerformClick 不會觸發）。</summary>
        internal void Accept()
        {
            if (!IsValid)
                return;
            Choice = new CompareSheetChoice(SelectedIndices, (double)OffsetInput.Value);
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

        private void UpdateState()
        {
            bool ok = IsValid;
            OkButton.Enabled = ok;
            // 停用不用 opacity，另給一組字色與底色
            OkButton.BackColor = ok ? Palette.Accent : Palette.DisabledBack;
            OkButton.ForeColor = ok ? Palette.OnAccent : Palette.DisabledText;
            OkButton.FlatAppearance.BorderColor = ok ? Palette.Accent : Palette.Line2;
            HintLabel.Text = ok ? string.Empty : NoLevelMessage;
        }

        private void DrawLevelItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0)
                return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            var back = selected ? Palette.Accent : Palette.PanelWhite;
            var fore = selected ? Palette.OnAccent : Palette.Text1;
            using (var brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);
            var text = LevelList.Items[e.Index].ToString();
            var textBounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, e.Font ?? Font, textBounds, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }

        private void DoLayout(string[] items)
        {
            foreach (var l in new[] { DescriptionLabel, HelpLabel, LevelsLabel, OffsetLabel, UnitLabel })
            {
                var sz = TextRenderer.MeasureText(l.Text, Font);
                l.Size = new Size(sz.Width + 4, sz.Height + 2);
            }
            int labelW = new[] { LevelsLabel, OffsetLabel }.Max(l => l.Width);
            int fieldX = Pad + labelW + Gap;

            int textH = TextRenderer.MeasureText("樓", Font).Height;
            LevelList.ItemHeight = textH + 6;
            int rows = Math.Max(MinVisibleRows, Math.Min(MaxVisibleRows, items.Length));
            int listH = rows * LevelList.ItemHeight + 2;
            int itemW = items.Max(s => TextRenderer.MeasureText(s, Font).Width) + 8;
            int listW = Math.Max(220, itemW + SystemInformation.VerticalScrollBarWidth + 8);

            int y = Pad;
            DescriptionLabel.Location = new Point(Pad, y);
            y += DescriptionLabel.Height + 4;
            HelpLabel.Location = new Point(Pad, y);
            y += HelpLabel.Height + RowGap;

            LevelsLabel.Location = new Point(Pad, y + 2);
            LevelList.SetBounds(fieldX, y, listW, listH);
            y += listH + RowGap;

            int rowH = Math.Max(OffsetInput.PreferredHeight, OffsetLabel.Height);
            int numW = Math.Max(80, TextRenderer.MeasureText("2000", Font).Width + 40);
            OffsetInput.SetBounds(fieldX, y, numW, rowH);
            OffsetLabel.Location = new Point(Pad, y + (rowH - OffsetLabel.Height) / 2);
            UnitLabel.Location = new Point(fieldX + numW + Gap, y + (rowH - UnitLabel.Height) / 2);
            y += rowH + RowGap;

            var hintSize = TextRenderer.MeasureText(NoLevelMessage, Font);
            HintLabel.SetBounds(Pad, y, hintSize.Width + 4, hintSize.Height + 2);
            y += HintLabel.Height + RowGap;

            int contentRight = new[]
            {
                fieldX + listW,
                UnitLabel.Right,
                DescriptionLabel.Right,
                HelpLabel.Right,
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

        private static Button NewButton(string text)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderSize = 1;
            return b;
        }
    }
}
