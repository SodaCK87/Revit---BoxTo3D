using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BoxTo3D.Core;
using BoxTo3D.Ui;
using NUnit.Framework;

namespace BoxTo3D.Tests
{
    /// <summary>只建立實例、不顯示：樹的層級、按鈕依選取節點啟用、刪除後原地重整、版面與截字。</summary>
    [Apartment(System.Threading.ApartmentState.STA)]
    public class ManageGroupsDialogTests
    {
        private static ManageGroupsDialog Make(ManageTree tree = null, string user = "ben",
            System.Func<string, ManageActionResult> delete = null, System.Func<ManageActionResult> clear = null)
        {
            var d = new ManageGroupsDialog(tree ?? ManageGroupsTests.SampleTree(), user,
                delete ?? (id => new ManageActionResult(null, "")), clear ?? (() => new ManageActionResult(null, "")));
            // 沒有視窗代碼時 TreeView 不發 AfterSelect；顯示時一定有，這裡先建好才量得到換選取後的按鈕狀態
            _ = d.Tree.Handle;
            return d;
        }

        private static TreeNode Find(ManageGroupsDialog d, System.Func<ManageNode, bool> pred)
        {
            IEnumerable<TreeNode> Walk(TreeNodeCollection ns)
            {
                foreach (TreeNode n in ns)
                {
                    yield return n;
                    foreach (var c in Walk(n.Nodes))
                        yield return c;
                }
            }
            return Walk(d.Tree.Nodes).First(n => pred((ManageNode)n.Tag));
        }

        [Test]
        public void 樹_圖紙然後組然後視圖_最後是不在圖紙上()
        {
            using var d = Make();
            var roots = d.Tree.Nodes.Cast<TreeNode>().ToList();
            Assert.That(roots.Select(n => n.Text), Is.EqualTo(new[]
            {
                CompareNaming.SheetDisplay("BXT-amy", "框選對照 - amy"),
                CompareNaming.SheetDisplay("BXT-ben", "框選對照 - ben"),
                CompareNaming.SheetDisplay("BXT-ben-2", "框選對照 - ben - 2"),
                ManageGroupsDialog.OffSheetText,
            }));
            var ben = roots[1];
            Assert.That(ben.Nodes.Cast<TreeNode>().Select(n => ((ManageNode)n.Tag).GroupId), Is.EqualTo(new[] { "g1", "g2", "g3" }));
            Assert.That(ben.Nodes[2].Text, Does.StartWith("第 3 組"));
            Assert.That(ben.Nodes[2].Nodes.Cast<TreeNode>().Select(n => n.Text).ToList(), Has.Count.EqualTo(3));
            Assert.That(roots[3].Nodes.Count, Is.EqualTo(2));
            Assert.That(ben.IsExpanded, Is.True, "預設全部展開，看得出誰跟誰一組");
        }

        [Test]
        public void 沒有離開圖紙的組_不出現不在圖紙上()
        {
            var tree = ManageTree.Build(new[] { new SheetRef("s1", "BXT-ben", "x") }, new[] { ManageGroupsTests.Group("g1", 1, "ben", "s1", ("L2", 0)) });
            using var d = Make(tree);
            Assert.That(d.Tree.Nodes.Cast<TreeNode>().Select(n => n.Text), Has.No.Member(ManageGroupsDialog.OffSheetText));
        }

        [Test]
        public void 按鈕依選取節點啟用()
        {
            using var d = Make();
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.Sheet);
            Assert.That((d.OpenButton.Enabled, d.DeleteButton.Enabled), Is.EqualTo((true, false)), "圖紙：可開不可刪");
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.Group && n.SheetKey != null);
            Assert.That((d.OpenButton.Enabled, d.DeleteButton.Enabled), Is.EqualTo((true, true)), "組：開所在圖紙、可刪");
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.View);
            Assert.That((d.OpenButton.Enabled, d.DeleteButton.Enabled), Is.EqualTo((true, false)), "視圖：可開不可刪");
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.OffSheetRoot);
            Assert.That((d.OpenButton.Enabled, d.DeleteButton.Enabled), Is.EqualTo((false, false)), "不在圖紙上：都不行");
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.Group && n.SheetKey == null);
            Assert.That((d.OpenButton.Enabled, d.DeleteButton.Enabled), Is.EqualTo((false, true)), "不在圖紙上的組：沒有圖紙可開、可刪");
            Assert.That(d.ClearMineButton.Enabled, Is.True);
            Assert.That(d.CloseButton.Enabled, Is.True);
        }

        [Test]
        public void 停用的按鈕換底色_開啟鈕啟用時是識別青底白字()
        {
            using var d = Make();
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.Sheet);
            Assert.That(d.OpenButton.BackColor.ToArgb(), Is.EqualTo(ColorTranslator.FromHtml("#008080").ToArgb()));
            Assert.That(d.OpenButton.ForeColor.ToArgb(), Is.EqualTo(Color.White.ToArgb()));
            Assert.That(d.DeleteButton.BackColor, Is.EqualTo(Palette.DisabledBack), "停用要換底色，不用 opacity");
            Assert.That(d.Tree.DrawMode, Is.EqualTo(TreeViewDrawMode.OwnerDrawText), "系統預設選取色不是識別色");
        }

        [Test]
        public void 不是我建的組_清除我的全部組停用()
        {
            using var d = Make(user: "carl");
            Assert.That(d.ClearMineButton.Enabled, Is.False);
            d.ClearMine();
            Assert.That(d.StatusLabel.Text, Is.EqualTo(ManageGroupsDialog.NoMineText));
        }

        [Test]
        public void 開啟_視圖節點帶視圖_組與圖紙節點帶圖紙()
        {
            using (var d = Make())
            {
                d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.View && n.GroupId == "g3");
                d.OpenSelected();
                Assert.That(d.DialogResult, Is.EqualTo(DialogResult.OK));
                Assert.That((d.OpenRequest.IsSheet, d.OpenRequest.Key), Is.EqualTo((false, "g3-v1")), "依高程排，第一張是 P＝v1");
            }
            using (var d = Make())
            {
                d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.Group && n.GroupId == "g4");
                d.OpenSelected();
                Assert.That((d.OpenRequest.IsSheet, d.OpenRequest.Key), Is.EqualTo((true, "s2")));
            }
            using (var d = Make())
            {
                d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.OffSheetRoot);
                d.OpenSelected();
                Assert.That(d.OpenRequest, Is.Null);
                Assert.That(d.DialogResult, Is.EqualTo(DialogResult.None));
            }
        }

        [Test]
        public void 關閉_沒有開啟要求()
        {
            using var d = Make();
            d.CloseDialog();
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.Cancel));
            Assert.That(d.OpenRequest, Is.Null);
            Assert.That(d.CancelButton, Is.SameAs(d.CloseButton));
        }

        [Test]
        public void 刪除這一組_帶組號呼叫_原地重整並停在原圖紙_對話框不關()
        {
            string asked = null;
            var after = ManageTree.Build(new[] { new SheetRef("s1", "BXT-ben", "框選對照 - ben") }, new[] { ManageGroupsTests.Group("g1", 1, "ben", "s1", ("L3", 1)) });
            using var d = Make(delete: id =>
            {
                asked = id;
                return new ManageActionResult(after, ManageMessages.Deleted(1, 3, 1, 0));
            });
            d.Tree.SelectedNode = Find(d, n => n.GroupId == "g3" && n.Kind == ManageNodeKind.Group);
            d.DeleteSelected();
            Assert.That(asked, Is.EqualTo("g3"));
            Assert.That(d.DialogResult, Is.EqualTo(DialogResult.None), "刪完對話框不關");
            Assert.That(d.Tree.Nodes.Count, Is.EqualTo(1));
            Assert.That(((ManageNode)d.Tree.SelectedNode.Tag).SheetKey, Is.EqualTo("s1"));
            Assert.That(d.StatusLabel.Text, Does.StartWith("已刪除 1 組"));
            Assert.That(d.CurrentTree, Is.SameAs(after));
        }

        [Test]
        public void 刪除被擋下_樹不換_顯示警告()
        {
            using var d = Make(delete: id => new ManageActionResult(null, ManageGroupsDialog.ActiveViewText, true));
            int before = d.Tree.Nodes.Count;
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.Group);
            d.DeleteSelected();
            Assert.That(d.Tree.Nodes.Count, Is.EqualTo(before));
            Assert.That(d.StatusLabel.Text, Is.EqualTo(ManageGroupsDialog.ActiveViewText));
            Assert.That(d.StatusLabel.ForeColor, Is.EqualTo(Palette.Warn));
        }

        [Test]
        public void 視圖節點選取時_刪除不會呼叫()
        {
            bool called = false;
            using var d = Make(delete: id => { called = true; return null; });
            d.Tree.SelectedNode = Find(d, n => n.Kind == ManageNodeKind.View);
            d.DeleteSelected();
            Assert.That(called, Is.False);
        }

        [Test]
        public void 清除我的全部組_刪光後清除鈕停用()
        {
            using var d = Make(clear: () => new ManageActionResult(ManageTree.Empty, ManageMessages.Deleted(4, 6, 1, 2)));
            d.ClearMine();
            Assert.That(d.Tree.Nodes.Count, Is.EqualTo(0));
            Assert.That(d.ClearMineButton.Enabled, Is.False);
            Assert.That(d.OpenButton.Enabled, Is.False);
            Assert.That(d.DeleteButton.Enabled, Is.False);
        }

        [Test]
        public void 沒有任何組_提示沒有組()
        {
            using var d = Make(ManageTree.Empty);
            Assert.That(d.StatusLabel.Text, Is.EqualTo(ManageGroupsDialog.EmptyText));
        }

        [Test]
        public void 控制項都在ClientSize內且互不重疊([Values(false, true)] bool empty)
        {
            using var d = Make(empty ? ManageTree.Empty : null);
            var client = new Rectangle(Point.Empty, d.ClientSize);
            var controls = d.Controls.Cast<Control>().ToList();
            Assert.That(controls.Count, Is.EqualTo(7));
            foreach (var c in controls)
                Assert.That(client.Contains(c.Bounds), Is.True, $"「{c.Text}」{c.Bounds} 超出 {d.ClientSize}");
            for (int i = 0; i < controls.Count; i++)
                for (int j = i + 1; j < controls.Count; j++)
                    Assert.That(controls[i].Bounds.IntersectsWith(controls[j].Bounds), Is.False,
                        $"「{controls[i].Text}」{controls[i].Bounds} 與「{controls[j].Text}」{controls[j].Bounds} 重疊");
        }

        [Test]
        public void 按鈕與說明的字不被截()
        {
            using var d = Make();
            foreach (var b in new[] { d.OpenButton, d.DeleteButton, d.ClearMineButton, d.CloseButton })
            {
                var need = TextRenderer.MeasureText(b.Text, b.Font);
                Assert.That(b.Width, Is.GreaterThan(need.Width + 8), b.Text);
                Assert.That(b.Height, Is.GreaterThan(need.Height), b.Text);
            }
            var flags = TextFormatFlags.WordBreak;
            var desc = TextRenderer.MeasureText(d.DescriptionLabel.Text, d.DescriptionLabel.Font, new Size(d.DescriptionLabel.Width, int.MaxValue), flags);
            Assert.That(d.DescriptionLabel.Height, Is.GreaterThanOrEqualTo(desc.Height));
            foreach (var m in ManageGroupsDialog.SampleMessages)
            {
                var need = TextRenderer.MeasureText(m, d.StatusLabel.Font, new Size(d.StatusLabel.Width, int.MaxValue), flags);
                Assert.That(d.StatusLabel.Height, Is.GreaterThanOrEqualTo(need.Height), m);
                Assert.That(d.StatusLabel.Width, Is.GreaterThanOrEqualTo(need.Width), m);
            }
        }

        [Test]
        public void 樹的字不被截_列高夠高_至少看得到十列()
        {
            using var d = Make();
            int widest = d.AllNodeTexts().Max(t => TextRenderer.MeasureText(t.Text, d.Tree.Font).Width + (t.Depth + 1) * d.Tree.Indent);
            Assert.That(d.Tree.ClientSize.Width - SystemInformation.VerticalScrollBarWidth, Is.GreaterThanOrEqualTo(widest));
            Assert.That(d.Tree.ItemHeight, Is.GreaterThanOrEqualTo(TextRenderer.MeasureText("樓", d.Tree.Font).Height));
            Assert.That(d.Tree.Height / d.Tree.ItemHeight, Is.GreaterThanOrEqualTo(10));
        }

        [Test]
        public void 畫面不出現技術字()
        {
            using var d = Make();
            var texts = d.Controls.Cast<Control>().Select(c => c.Text).Concat(new[] { d.Text }).Concat(d.AllNodeTexts().Select(t => t.Text))
                .Concat(ManageGroupsDialog.SampleMessages);
            foreach (var t in texts)
                foreach (var bad in new[] { "group_id", "g1", "g3", "s1", "ViewSheet", "View3D", "Viewport", "role", "sheet", "Key", "TextNote" })
                    Assert.That(t, Does.Not.Contain(bad));
        }
    }
}
