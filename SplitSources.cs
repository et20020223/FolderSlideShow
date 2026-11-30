using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace FolderSlideShow
{
    internal sealed class SplitSources : Form
    {
        private readonly TextBox left = new TextBox(), right = new TextBox();
        public string LeftPath { get { return left.Text.Trim().Trim('"'); } }
        public string RightPath { get { return right.Text.Trim().Trim('"'); } }

        public SplitSources(string first, string second)
        {
            Text = "分割播放";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(570, 158);
            left.Text = first; right.Text = second;
            AddSourceRow("左側資料夾", left, 18);
            AddSourceRow("右側資料夾", right, 60);
            Button play = new Button { Text = "開始播放", Bounds = new Rectangle(355, 111, 95, 32) };
            Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(460, 111, 90, 32) };
            play.Click += delegate
            {
                foreach (TextBox box in new TextBox[] { left, right })
                {
                    string path = box == left ? LeftPath : RightPath;
                    if (Directory.Exists(path)) continue;
                    MessageBox.Show(this, "請選擇可讀取的" + (box == left ? "左側" : "右側") + "資料夾。", Text);
                    box.Focus(); return;
                }
                DialogResult = DialogResult.OK;
            };
            Controls.Add(play); Controls.Add(cancel);
            AcceptButton = play; CancelButton = cancel;
        }

        private void AddSourceRow(string caption, TextBox box, int y)
        {
            Controls.Add(new Label { Text = caption, Bounds = new Rectangle(16, y, 86, 30), TextAlign = ContentAlignment.MiddleLeft });
            box.SetBounds(104, y + 4, 354, 28);
            box.AccessibleName = caption;
            Controls.Add(box);
            Button browse = new Button { Text = "瀏覽…", Bounds = new Rectangle(470, y, 80, 30) };
            browse.Click += delegate
            {
                using (FolderBrowserDialog picker = new FolderBrowserDialog())
                {
                    picker.Description = caption;
                    picker.ShowNewFolderButton = false;
                    if (Directory.Exists(box.Text)) picker.SelectedPath = box.Text;
                    if (picker.ShowDialog(this) == DialogResult.OK) box.Text = picker.SelectedPath;
                }
            };
            Controls.Add(browse);
        }
    }
}
