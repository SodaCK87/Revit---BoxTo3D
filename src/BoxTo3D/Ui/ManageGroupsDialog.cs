using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BoxTo3D.Core;

namespace BoxTo3D.Ui
{
    public enum ManageNodeKind
    {
        Sheet,
        Group,
        View,
        OffSheetRoot,
    }

    /// <summary>樹上每個節點帶的資料（TreeNode.Tag）。</summary>
    public sealed class ManageNode
    {
        public ManageNodeKind Kind { get; }
        public string SheetKey { get; }
        public string GroupId { get; }
        public string ViewKey { get; }

        public ManageNode(ManageNodeKind kind, string sheetKey = null, string groupId = null, string viewKey = null)
        {
            Kind = kind;
            SheetKey = sheetKey;
            GroupId = groupId;
            ViewKey = viewKey;
        }
    }

    /// <summary>按「開啟」後要開的視圖：IsSheet＝true 是圖紙，否則是 3D 視圖。對話框關閉後由指令在交易外切換。</summary>
    public sealed class ManageOpen
    {
        public bool IsSheet { get; }
        public string Key { get; }

        public ManageOpen(bool isSheet, string key)
        {
            IsSheet = isSheet;
            Key = key;
        }
    }

    /// <summary>刪除動作的結果：重讀後的樹（null＝沒動模型、樹不換）與要顯示的訊息。</summary>
    public sealed class ManageActionResult
    {
        public ManageTree Tree { get; }
        public string Message { get; }
        public bool IsWarning { get; }

        public ManageActionResult(ManageTree tree, string message, bool isWarning = false)
        {
            Tree = tree;
            Message = message ?? string.Empty;
            IsWarning = isWarning;
        }
    }

    /// <summary>
    /// 框選3D 視圖管理：樹的第一層是對照圖紙、第二層是組、第三層是該組各層 3D 視圖；組是刪除的單位（使用者定案）。
    /// 刪除不跳確認、刪完原地重整、對話框不關；「開啟」關閉對話框，由指令切視圖。
    /// 不碰 Revit API：刪除由指令以委派傳進來，對話框只負責選取與顯示。版面做法同 CompareSheetDialog（96 DPI 座標、AutoScaleMode.Dpi）。
    /// </summary>
    public sealed class ManageGroupsDialog : Form
    {
        internal const string DescriptionText = "每一組是一次拖框建的 3D 視圖。刪掉一組會連同它的視圖與組標題一起刪，下面的組往上補位。";
        internal const string OffSheetText = "不在圖紙上";
        internal const string EmptyText = "目前沒有任何框選3D 對照圖紙的組。";
        internal const string NoMineText = "沒有你建立的組。";
        internal const string ActiveViewText = "要刪的視圖正開著，而且沒有別的已開視圖可以切過去。請先切到別的視圖再刪。";

        private const int Pad = 12;
        private const int Gap = 8;
        private const int RowGap = 10;
        private const int TreeRows = 16;
        private const int MinTreeWidth = 480;
        private const int MaxTreeWidth = 960;

        internal readonly Label DescriptionLabel;
        internal readonly TreeView Tree;
        internal readonly Label StatusLabel;
        internal readonly Button OpenButton;
        internal readonly Button DeleteButton;
        internal readonly Button ClearMineButton;
        internal readonly Button CloseButton;

        private readonly string _user;
        private readonly Func<string, ManageActionResult> _deleteGroup;
        private readonly Func<ManageActionResult> _clearMine;
        private ManageTree _tree;

        /// <summary>按「開啟」後才有值；按關閉或關掉視窗時為 null。</summary>
        public ManageOpen OpenRequest { get; private set; }

        public ManageTree CurrentTree => _tree;

        /// <param name="tree">外掛建的對照圖紙與組。</param>
        /// <param name="user">目前 Revit 使用者名稱；「清除我的全部組」只刪建立者等於它的組。</param>
        /// <param name="deleteGroup">刪一組（參數是 group_id）。</param>
        /// <param name="clearMine">刪目前使用者的全部組。</param>
        public ManageGroupsDialog(ManageTree tree, string user, Func<string, ManageActionResult> deleteGroup, Func<ManageActionResult> clearMine)
        {
            _tree = tree ?? ManageTree.Empty;
            _user = user ?? string.Empty;
            _deleteGroup = deleteGroup;
            _clearMine = clearMine;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft JhengHei UI", 9F);
            Text = "框選3D 視圖管理";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Palette.Panel2;
            ForeColor = Palette.Text1;

            DescriptionLabel = new Label { AutoSize = false, Text = DescriptionText, ForeColor = Palette.Text1, BackColor = Color.Transparent };
            StatusLabel = new Label { AutoSize = false, Text = string.Empty, ForeColor = Palette.Dim, BackColor = Color.Transparent };
            Tree = new TreeView
            {
                // 自繪選取列：系統預設的選取色不是識別色
                DrawMode = TreeViewDrawMode.OwnerDrawText,
                HideSelection = false,
                FullRowSelect = false,
                ShowLines = true,
                BackColor = Palette.PanelWhite,
                ForeColor = Palette.Text1,
                BorderStyle = BorderStyle.FixedSingle,
            };
            Tree.DrawNode += DrawNode;
            Tree.AfterSelect += (s, e) => UpdateState();

            OpenButton = NewButton("開啟");
            DeleteButton = NewButton("刪除這一組");
            ClearMineButton = NewButton("清除我的全部組");
            CloseButton = NewButton("關閉");
            CloseButton.DialogResult = DialogResult.Cancel;
            OpenButton.Click += (s, e) => OpenSelected();
            DeleteButton.Click += (s, e) => DeleteSelected();
            ClearMineButton.Click += (s, e) => ClearMine();
            CloseButton.Click += (s, e) => CloseDialog();
            CancelButton = CloseButton;

            Controls.AddRange(new Control[] { DescriptionLabel, Tree, StatusLabel, OpenButton, DeleteButton, ClearMineButton, CloseButton });

            FillTree(null);
            DoLayout();
            if (_tree.GroupCount == 0)
                SetStatus(EmptyText, false);
            UpdateState();
            ResumeLayout(false);
        }

        public ManageNode SelectedNode => Tree.SelectedNode?.Tag as ManageNode;

        public bool CanOpen
        {
            get
            {
                var n = SelectedNode;
                if (n == null)
                    return false;
                switch (n.Kind)
                {
                    case ManageNodeKind.View:
                        return n.ViewKey != null;
                    case ManageNodeKind.Sheet:
                    case ManageNodeKind.Group:
                        return n.SheetKey != null;
                    default:
                        return false;
                }
            }
        }

        public bool CanDelete => SelectedNode?.Kind == ManageNodeKind.Group && _deleteGroup != null;

        public bool CanClearMine => _clearMine != null && _tree.GroupsOf(_user).Count > 0;

        /// <summary>「開啟」：視圖節點開那張 3D，組或圖紙節點開所在圖紙。測試直接呼叫。</summary>
        internal void OpenSelected()
        {
            if (!CanOpen)
                return;
            var n = SelectedNode;
            OpenRequest = n.Kind == ManageNodeKind.View ? new ManageOpen(false, n.ViewKey) : new ManageOpen(true, n.SheetKey);
            DialogResult = DialogResult.OK;
        }

        internal void DeleteSelected()
        {
            if (!CanDelete)
                return;
            var n = SelectedNode;
            Apply(_deleteGroup(n.GroupId), n.SheetKey);
        }

        internal void ClearMine()
        {
            if (_clearMine == null)
                return;
            if (!CanClearMine)
            {
                SetStatus(NoMineText, false);
                return;
            }
            Apply(_clearMine(), SelectedNode?.SheetKey);
        }

        internal void CloseDialog()
        {
            OpenRequest = null;
            DialogResult = DialogResult.Cancel;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (DialogResult != DialogResult.OK)
                OpenRequest = null;
            base.OnFormClosing(e);
        }

        private void Apply(ManageActionResult result, string preferredSheetKey)
        {
            if (result == null)
                return;
            if (result.Tree != null)
            {
                _tree = result.Tree;
                FillTree(preferredSheetKey);
            }
            SetStatus(result.Message, result.IsWarning);
            UpdateState();
        }

        private void SetStatus(string text, bool warning)
        {
            StatusLabel.Text = text ?? string.Empty;
            StatusLabel.ForeColor = warning ? Palette.Warn : Palette.Dim;
        }

        /// <summary>重建整棵樹並全部展開；選取停在 preferredSheetKey 那張圖紙（還在的話），否則第一個節點。</summary>
        private void FillTree(string preferredSheetKey)
        {
            Tree.BeginUpdate();
            Tree.Nodes.Clear();
            TreeNode preferred = null;
            foreach (var s in _tree.Sheets)
            {
                var sn = new TreeNode(s.Display) { Tag = new ManageNode(ManageNodeKind.Sheet, s.Key) };
                foreach (var g in s.Groups)
                    sn.Nodes.Add(GroupNode(g, s.Key));
                Tree.Nodes.Add(sn);
                if (preferredSheetKey != null && s.Key == preferredSheetKey)
                    preferred = sn;
            }
            if (_tree.OffSheet.Count > 0)
            {
                var off = new TreeNode(OffSheetText) { Tag = new ManageNode(ManageNodeKind.OffSheetRoot) };
                foreach (var g in _tree.OffSheet)
                    off.Nodes.Add(GroupNode(g, null));
                Tree.Nodes.Add(off);
            }
            Tree.ExpandAll();
            Tree.SelectedNode = preferred ?? (Tree.Nodes.Count > 0 ? Tree.Nodes[0] : null);
            Tree.EndUpdate();
        }

        private static TreeNode GroupNode(ManagedGroup g, string sheetKey)
        {
            var gn = new TreeNode(g.Display) { Tag = new ManageNode(ManageNodeKind.Group, sheetKey, g.GroupId) };
            foreach (var v in g.Views)
                gn.Nodes.Add(new TreeNode(v.Name) { Tag = new ManageNode(ManageNodeKind.View, sheetKey, g.GroupId, v.Key) });
            return gn;
        }

        /// <summary>樹上所有節點的字（含縮排層級），量寬度與測試用。</summary>
        internal IEnumerable<(string Text, int Depth)> AllNodeTexts()
        {
            IEnumerable<(string, int)> Walk(TreeNodeCollection nodes, int depth)
            {
                foreach (TreeNode n in nodes)
                {
                    yield return (n.Text, depth);
                    foreach (var x in Walk(n.Nodes, depth + 1))
                        yield return x;
                }
            }
            return Walk(Tree.Nodes, 0).ToList();
        }

        private void UpdateState()
        {
            Style(OpenButton, CanOpen, true);
            Style(DeleteButton, CanDelete, false);
            Style(ClearMineButton, CanClearMine, false);
        }

        // 停用不用 opacity，另給一組字色與底色
        private static void Style(Button b, bool enabled, bool primary)
        {
            b.Enabled = enabled;
            if (!enabled)
            {
                b.BackColor = Palette.DisabledBack;
                b.ForeColor = Palette.DisabledText;
                b.FlatAppearance.BorderColor = Palette.Line2;
                return;
            }
            b.BackColor = primary ? Palette.Accent : Palette.PanelWhite;
            b.ForeColor = primary ? Palette.OnAccent : Palette.Text1;
            b.FlatAppearance.BorderColor = primary ? Palette.Accent : Palette.Line2;
        }

        private void DrawNode(object sender, DrawTreeNodeEventArgs e)
        {
            if (e.Node == null || e.Bounds.IsEmpty)
                return;
            bool selected = (e.State & TreeNodeStates.Selected) != 0;
            var kind = (e.Node.Tag as ManageNode)?.Kind;
            var fore = selected ? Palette.OnAccent : kind == ManageNodeKind.View || kind == ManageNodeKind.OffSheetRoot ? Palette.Dim : Palette.Text1;
            var font = e.Node.NodeFont ?? Tree.Font;
            var size = TextRenderer.MeasureText(e.Node.Text, font);
            var rect = new Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(e.Bounds.Width, size.Width + 4), e.Bounds.Height);
            using (var brush = new SolidBrush(selected ? Palette.Accent : Palette.PanelWhite))
                e.Graphics.FillRectangle(brush, rect);
            TextRenderer.DrawText(e.Graphics, e.Node.Text, font, rect, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        /// <summary>狀態列可能出現的最長訊息（量高度用）。</summary>
        internal static IEnumerable<string> SampleMessages => new[]
        {
            EmptyText, NoMineText, ActiveViewText,
            ManageMessages.Deleted(1, 12, 1, 3),
            ManageMessages.Deleted(28, 140, 4, 4),
        };

        private void DoLayout()
        {
            int textH = TextRenderer.MeasureText("樓", Font).Height;
            Tree.ItemHeight = textH + 6;
            int textW = AllNodeTexts().Select(t => TextRenderer.MeasureText(t.Text, Font).Width + t.Depth * Tree.Indent)
                .DefaultIfEmpty(0).Max();
            // 左邊的展開鈕與線佔一個縮排，右邊留捲軸
            int treeW = Math.Max(MinTreeWidth, Math.Min(MaxTreeWidth, textW + Tree.Indent + SystemInformation.VerticalScrollBarWidth + 16));
            int treeH = TreeRows * Tree.ItemHeight + 2;

            var descSize = TextRenderer.MeasureText(DescriptionText, Font, new Size(treeW, int.MaxValue), TextFormatFlags.WordBreak);
            int y = Pad;
            DescriptionLabel.SetBounds(Pad, y, treeW, descSize.Height + 2);
            y += DescriptionLabel.Height + Gap;
            Tree.SetBounds(Pad, y, treeW, treeH);
            y += treeH + Gap;
            int statusH = SampleMessages.Max(m => TextRenderer.MeasureText(m, Font, new Size(treeW, int.MaxValue), TextFormatFlags.WordBreak).Height);
            StatusLabel.SetBounds(Pad, y, treeW, Math.Max(statusH, textH * 2) + 2);
            y += StatusLabel.Height + RowGap;

            int btnH = Math.Max(30, textH + 12);
            int x = Pad;
            foreach (var b in new[] { OpenButton, DeleteButton, ClearMineButton })
            {
                int w = Math.Max(84, TextRenderer.MeasureText(b.Text, Font).Width + 36);
                b.SetBounds(x, y, w, btnH);
                x = b.Right + Gap;
            }
            int closeW = Math.Max(84, TextRenderer.MeasureText(CloseButton.Text, Font).Width + 36);
            int clientW = Math.Max(Pad + treeW + Pad, x + RowGap + closeW + Pad);
            CloseButton.SetBounds(clientW - Pad - closeW, y, closeW, btnH);
            y += btnH + Pad;
            ClientSize = new Size(clientW, y);
        }

        private static Button NewButton(string text)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderSize = 1;
            return b;
        }
    }

    /// <summary>狀態列訊息；指令與版面測試共用同一個格式。</summary>
    public static class ManageMessages
    {
        public static string Deleted(int groups, int views, int sheetsShifted, int sheetsDeleted)
        {
            var s = "已刪除 " + groups + " 組、" + views + " 張 3D 視圖";
            if (sheetsShifted > 0)
                s += "，" + sheetsShifted + " 張圖紙上的組已往上補位";
            if (sheetsDeleted > 0)
                s += "，刪掉 " + sheetsDeleted + " 張空的圖紙";
            return s + "。";
        }
    }
}
