using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BoxTo3D.Core;

namespace BoxTo3D.Ui
{
    /// <summary>
    /// 對照圖紙對話框按確定後的選擇：排序後樓層清單的索引（由低到高）、外擴（公分）、
    /// 放到哪張圖紙（傳入清單的索引，-1＝新增一張）、要取代的組（null＝新增一組）與圖紙名稱（已清掉 Revit 不接受的字元）。
    /// </summary>
    public sealed class CompareSheetChoice
    {
        public IReadOnlyList<int> Indices { get; }
        public double OffsetCm { get; }
        public int SheetIndex { get; }
        public string ReplaceGroupId { get; }
        public int? ReplaceGroupIndex { get; }
        public string SheetName { get; }

        public CompareSheetChoice(IReadOnlyList<int> indices, double offsetCm, int sheetIndex = -1, string replaceGroupId = null,
            string sheetName = null, int? replaceGroupIndex = null)
        {
            Indices = indices;
            OffsetCm = offsetCm;
            SheetIndex = sheetIndex;
            ReplaceGroupId = replaceGroupId;
            ReplaceGroupIndex = replaceGroupId == null ? null : replaceGroupIndex;
            SheetName = sheetName;
        }

        public bool IsNewSheet => SheetIndex < 0;
        public bool IsReplace => ReplaceGroupId != null;
    }

    /// <summary>
    /// 選要對照的樓層（可多選）與外擴距離。版面、配色、測試方式照 LevelRangeDialog：
    /// WinForms 純程式碼建、不碰 Revit API、建構時依量到的字寬一次排好（96 DPI 座標），顯示時由 AutoScaleMode.Dpi 放大。
    /// 清單用 MultiExtended：Ctrl 點選加減、Shift 點選連續選取（使用者定案）。
    /// 由上往下三塊：樓層（與外擴）、放到哪張圖紙、這次要新增一組或取代某一組（使用者定案）。
    /// </summary>
    public sealed class CompareSheetDialog : Form
    {
        internal const string NoLevelMessage = "請至少選一層。";
        internal const string NoNameMessage = "圖紙名稱不可空白。";
        internal const string HelpText = "按住 Ctrl 點選可加選或取消，按住 Shift 點選可連續選取。";
        internal const string NewSheetText = "新增一張圖紙";
        internal const string NewGroupText = "新增一組（加在最下面）";
        internal const string ReplaceText = "取代某一組";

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
        internal readonly Label SheetLabel;
        internal readonly ComboBox SheetCombo;
        internal readonly Label SheetNameLabel;
        internal readonly TextBox SheetNameInput;
        internal readonly Label ActionLabel;
        internal readonly RadioButton NewGroupRadio;
        internal readonly RadioButton ReplaceRadio;
        internal readonly ComboBox GroupCombo;
        internal readonly Label HintLabel;
        internal readonly Label PickHintLabel;
        internal readonly Button OkButton;
        internal readonly Button CloseButton;

        private readonly IReadOnlyList<SheetTarget> _sheets;
        private readonly string _newSheetName;

        /// <summary>按確定後才有值；取消或關閉視窗時為 null。</summary>
        public CompareSheetChoice Choice { get; private set; }

        /// <param name="levels">由低到高排好的樓層，Elevation 單位 mm。</param>
        /// <param name="selected">預選的索引；超出範圍的略過。</param>
        /// <param name="sheets">外掛建過的對照圖紙；下拉清單在它們後面補一項「新增一張圖紙」。</param>
        /// <param name="sheetIndex">預設選的圖紙（下拉清單的索引，等於 sheets.Count 就是「新增一張圖紙」）；超出範圍用 0。</param>
        /// <param name="newSheetName">選「新增一張圖紙」時名稱欄帶入的預設名稱；null 用「框選對照」。</param>
        /// <param name="replace">上次選的是「取代某一組」：預設圖紙有組可取代時預選取代，否則退回新增一組。</param>
        /// <param name="replaceGroupIndex">上次取代的組序號；這張圖紙上沒有這組就選第一組。</param>
        public CompareSheetDialog(IReadOnlyList<LevelEntry> levels, IEnumerable<int> selected, double offsetCm,
            IReadOnlyList<SheetTarget> sheets = null, int sheetIndex = 0,
            string newSheetName = null, bool replace = false, int? replaceGroupIndex = null)
        {
            if (levels == null || levels.Count == 0)
                throw new ArgumentException("沒有樓層。", nameof(levels));
            _sheets = sheets ?? new List<SheetTarget>();
            _newSheetName = string.IsNullOrWhiteSpace(newSheetName) ? CompareNaming.SheetNamePrefix : newSheetName;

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
            SheetLabel = NewLabel("圖紙", Palette.Text1);
            SheetNameLabel = NewLabel("圖紙名稱", Palette.Text1);
            ActionLabel = NewLabel("這次要", Palette.Text1);
            HintLabel = new Label { AutoSize = false, ForeColor = Palette.Warn, BackColor = Color.Transparent, Text = string.Empty };
            PickHintLabel = NewLabel(LevelRangeDialog.PickHintText, Palette.Text1);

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

            SheetCombo = NewCombo();
            SheetCombo.Items.AddRange(_sheets.Cast<object>().ToArray());
            SheetCombo.Items.Add(NewSheetText);
            SheetNameInput = new TextBox
            {
                BackColor = Palette.PanelWhite,
                ForeColor = Palette.Text1,
                BorderStyle = BorderStyle.FixedSingle,
            };
            GroupCombo = NewCombo();
            NewGroupRadio = NewRadio(NewGroupText);
            ReplaceRadio = NewRadio(ReplaceText);
            NewGroupRadio.Checked = true;

            OkButton = NewButton(LevelRangeDialog.OkText);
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
                OffsetLabel, OffsetInput, UnitLabel,
                SheetLabel, SheetCombo, SheetNameLabel, SheetNameInput, ActionLabel, NewGroupRadio, ReplaceRadio, GroupCombo,
                HintLabel, PickHintLabel, OkButton, CloseButton,
            });

            foreach (var i in (selected ?? Enumerable.Empty<int>()).Distinct())
                if (i >= 0 && i < levels.Count)
                    LevelList.SetSelected(i, true);
            OffsetInput.Value = (decimal)(LevelRangeSettings.IsValidOffset(offsetCm) ? offsetCm : LevelRangeSettings.DefaultOffsetCm);
            LevelList.SelectedIndexChanged += (s, e) => UpdateState();

            SheetCombo.SelectedIndex = sheetIndex >= 0 && sheetIndex < SheetCombo.Items.Count ? sheetIndex : 0;
            FillGroups();
            FillSheetName();
            // 上次選取代：這張圖紙有組才預選取代，組序號不在了就留在 FillGroups 預選的第一組
            if (replace && CanReplace)
            {
                ReplaceRadio.Checked = true;
                if (replaceGroupIndex.HasValue)
                {
                    for (int i = 0; i < GroupCombo.Items.Count; i++)
                    {
                        if (((GroupSummary)GroupCombo.Items[i]).GroupIndex == replaceGroupIndex.Value)
                        {
                            GroupCombo.SelectedIndex = i;
                            break;
                        }
                    }
                }
            }
            SheetCombo.SelectedIndexChanged += (s, e) =>
            {
                FillGroups();
                FillSheetName();
                UpdateState();
            };
            SheetNameInput.TextChanged += (s, e) => UpdateState();
            NewGroupRadio.CheckedChanged += (s, e) => UpdateState();
            ReplaceRadio.CheckedChanged += (s, e) => UpdateState();

            DoLayout(items);
            UpdateState();
            ResumeLayout(false);
        }

        /// <summary>至少選一層、圖紙名稱清理後不是空的，才可以按確定。</summary>
        public bool IsValid => HasLevels && CleanSheetName.Length > 0;

        private bool HasLevels => LevelList.SelectedIndices.Count > 0;

        /// <summary>名稱欄清掉 Revit 不接受的字元、去頭尾空白後的名稱。</summary>
        public string CleanSheetName => ViewNaming.Clean(SheetNameInput.Text);

        /// <summary>目前選的索引，由低到高。</summary>
        public List<int> SelectedIndices => LevelList.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();

        /// <summary>選的圖紙在傳入清單的索引；選「新增一張圖紙」時是 -1。</summary>
        public int SelectedSheetIndex => SheetCombo.SelectedIndex < _sheets.Count ? SheetCombo.SelectedIndex : -1;

        /// <summary>選的圖紙上有組，才可以取代。</summary>
        public bool CanReplace => SelectedSheetIndex >= 0 && _sheets[SelectedSheetIndex].Groups.Count > 0;

        /// <summary>選「取代某一組」時要取代的組；其餘為 null。</summary>
        public GroupSummary SelectedGroup =>
            ReplaceRadio.Checked && CanReplace ? GroupCombo.SelectedItem as GroupSummary : null;

        /// <summary>確定鈕的動作；測試直接呼叫（未顯示的表單 PerformClick 不會觸發）。</summary>
        internal void Accept()
        {
            if (!IsValid)
                return;
            var group = SelectedGroup;
            Choice = new CompareSheetChoice(SelectedIndices, (double)OffsetInput.Value, SelectedSheetIndex, group?.GroupId,
                CleanSheetName, group?.GroupIndex);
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
            HintLabel.Text = ok ? string.Empty : !HasLevels ? NoLevelMessage : NoNameMessage;

            // 新增一張圖紙、或圖紙上沒有組：取代停用，已選取代就退回新增一組
            bool canReplace = CanReplace;
            if (!canReplace && ReplaceRadio.Checked)
                NewGroupRadio.Checked = true;
            ReplaceRadio.Enabled = canReplace;
            GroupCombo.Enabled = canReplace && ReplaceRadio.Checked;
            GroupCombo.BackColor = GroupCombo.Enabled ? Palette.PanelWhite : Palette.DisabledBack;
        }

        /// <summary>組清單換成目前圖紙上的組（依組序號），預選第一組。</summary>
        private void FillGroups()
        {
            GroupCombo.BeginUpdate();
            GroupCombo.Items.Clear();
            int i = SelectedSheetIndex;
            if (i >= 0)
                GroupCombo.Items.AddRange(_sheets[i].Groups.Cast<object>().ToArray());
            if (GroupCombo.Items.Count > 0)
                GroupCombo.SelectedIndex = 0;
            GroupCombo.EndUpdate();
        }

        /// <summary>名稱欄換成目前圖紙的名稱；「新增一張圖紙」帶新圖紙會用的預設名稱。改過的字會被蓋掉（使用者定案可接受）。</summary>
        private void FillSheetName()
        {
            int i = SelectedSheetIndex;
            SheetNameInput.Text = i >= 0 ? _sheets[i].Name : _newSheetName;
        }

        private void DrawComboItem(object sender, DrawItemEventArgs e)
        {
            var combo = (ComboBox)sender;
            if (e.Index < 0 || e.Index >= combo.Items.Count)
                return;
            bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            var back = !combo.Enabled ? Palette.DisabledBack : selected ? Palette.Accent : Palette.PanelWhite;
            var fore = !combo.Enabled ? Palette.DisabledText : selected ? Palette.OnAccent : Palette.Text1;
            using (var brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);
            var textBounds = new Rectangle(e.Bounds.X + 2, e.Bounds.Y, e.Bounds.Width - 2, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, combo.GetItemText(combo.Items[e.Index]), e.Font ?? Font, textBounds, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        /// <summary>清單裡所有可能出現的字串（含每張圖紙的組），量寬度用。</summary>
        private IEnumerable<string> AllGroupTexts() => _sheets.SelectMany(s => s.Groups).Select(g => g.Display);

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
            foreach (var l in new[] { DescriptionLabel, HelpLabel, LevelsLabel, OffsetLabel, UnitLabel, SheetLabel, SheetNameLabel, ActionLabel, PickHintLabel })
            {
                var sz = TextRenderer.MeasureText(l.Text, Font);
                l.Size = new Size(sz.Width + 4, sz.Height + 2);
            }
            int labelW = new[] { LevelsLabel, OffsetLabel, SheetLabel, SheetNameLabel, ActionLabel }.Max(l => l.Width);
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

            // 下拉清單：寬度容得下最長的一項（含下拉鈕），展開的清單同寬
            int dropBtn = SystemInformation.VerticalScrollBarWidth;
            SheetCombo.ItemHeight = textH + 4;
            GroupCombo.ItemHeight = textH + 4;
            int sheetTextW = SheetCombo.Items.Cast<object>().Max(o => TextRenderer.MeasureText(SheetCombo.GetItemText(o), Font).Width);
            int sheetW = Math.Max(listW, sheetTextW + dropBtn + 16);
            int comboH = SheetCombo.Height;
            SheetCombo.SetBounds(fieldX, y, sheetW, comboH);
            SheetCombo.DropDownWidth = sheetW;
            SheetLabel.Location = new Point(Pad, y + (comboH - SheetLabel.Height) / 2);
            y += comboH + RowGap;

            // 名稱欄與圖紙下拉同寬，容得下目前清單裡最長的名稱
            int nameH = Math.Max(SheetNameInput.PreferredHeight, SheetNameLabel.Height);
            SheetNameInput.SetBounds(fieldX, y, sheetW, nameH);
            SheetNameLabel.Location = new Point(Pad, y + (nameH - SheetNameLabel.Height) / 2);
            y += nameH + RowGap;

            foreach (var r in new[] { NewGroupRadio, ReplaceRadio })
            {
                var sz = TextRenderer.MeasureText(r.Text, Font);
                r.Size = new Size(sz.Width + RadioGlyph, Math.Max(sz.Height + 4, comboH));
            }
            NewGroupRadio.Location = new Point(fieldX, y);
            ActionLabel.Location = new Point(Pad, y + (NewGroupRadio.Height - ActionLabel.Height) / 2);
            y += NewGroupRadio.Height + 4;
            ReplaceRadio.Location = new Point(fieldX, y);
            var groupTexts = AllGroupTexts().ToList();
            int groupTextW = groupTexts.Count == 0 ? 0 : groupTexts.Max(t => TextRenderer.MeasureText(t, Font).Width);
            int groupW = Math.Max(180, groupTextW + dropBtn + 16);
            GroupCombo.SetBounds(ReplaceRadio.Right + Gap, y + (ReplaceRadio.Height - comboH) / 2, groupW, comboH);
            GroupCombo.DropDownWidth = groupW;
            y += ReplaceRadio.Height + RowGap;

            var hintSize = new[] { NoLevelMessage, NoNameMessage }.Select(t => TextRenderer.MeasureText(t, Font))
                .Aggregate((a, b) => new Size(Math.Max(a.Width, b.Width), Math.Max(a.Height, b.Height)));
            HintLabel.SetBounds(Pad, y, hintSize.Width + 4, hintSize.Height + 2);
            y += HintLabel.Height + RowGap;

            // 拖框說明緊貼在按鈕上方
            PickHintLabel.Location = new Point(Pad, y);
            y += PickHintLabel.Height + Gap;

            int contentRight = new[]
            {
                PickHintLabel.Right,
                fieldX + listW,
                UnitLabel.Right,
                SheetCombo.Right,
                SheetNameInput.Right,
                NewGroupRadio.Right,
                GroupCombo.Right,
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

        // 單選鈕圓圈與字之間佔的寬度（96 DPI）
        private const int RadioGlyph = 24;

        private ComboBox NewCombo()
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                // 自繪選取列：系統預設的選取色不是識別色
                DrawMode = DrawMode.OwnerDrawFixed,
                FlatStyle = FlatStyle.Flat,
                BackColor = Palette.PanelWhite,
                ForeColor = Palette.Text1,
            };
            c.DrawItem += DrawComboItem;
            return c;
        }

        private static RadioButton NewRadio(string text) =>
            new RadioButton { AutoSize = false, Text = text, ForeColor = Palette.Text1, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };

        private static Button NewButton(string text)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderSize = 1;
            return b;
        }
    }
}
