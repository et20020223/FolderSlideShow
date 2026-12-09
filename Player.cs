using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FolderSlideShow
{
    internal sealed class PlayerForm : Form
    {
        private readonly Panel stage = new Panel(), bottom = new Panel();
        private readonly PlaybackPane left;
        private PlaybackPane right, active;
        private readonly ComboBox side = new ComboBox();
        private readonly Label help;
        private readonly ToolStripMenuItem leaveSplit = new ToolStripMenuItem("返回單畫面");
        private readonly Label heading = new Label(), detail = new Label(), progress = new Label();
        private readonly FlowLayoutPanel actions = new FlowLayoutPanel(), settings = new FlowLayoutPanel();
        private readonly PlayerButton pauseButton, shuffleButton, loopButton, muteButton, fullscreenButton;
        private readonly ComboBox interval = new ComboBox();
        private static readonly int[] zoomLevels = { 50, 75, 100, 125, 150, 200, 300 };
        private readonly ComboBox zoom = new ComboBox();
        private readonly PlayerSlider volume = new PlayerSlider(), seek = new PlayerSlider();
        private readonly Panel seekRow = new Panel();
        private readonly ToolTip tips = new ToolTip();
        private readonly ContextMenuStrip playbackMenu = new ContextMenuStrip();
        private readonly ToolStripMenuItem fullscreenItem = new ToolStripMenuItem("全螢幕"), windowedItem = new ToolStripMenuItem("視窗");
        private MediaClickInput mediaClicks;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Stopwatch chromeClock = Stopwatch.StartNew();
        private long topLastHover = -1000, bottomLastHover = -1000;
        private readonly string config = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");
        private readonly string trace;
        private bool full, shuffled = true, looping = true, muted, dragging;
        private int seconds = 5, sound = 70;
        private Rectangle normalBounds;
        private FormWindowState normalState;
        private readonly Color panelColor = Color.FromArgb(17, 22, 30), accent = Color.FromArgb(103, 229, 197);

        public PlayerForm(string[] folders, bool windowed, string tracePath)
        {
            trace = tracePath;
            ReadSettings();
            left = active = CreatePane();
            Text = "資料夾隨機放映"; BackColor = Color.Black; ForeColor = Color.White;
            SuspendLayout();
            Font = new Font("Microsoft JhengHei UI", 10);
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(1200, 740);
            MinimumSize = new Size(1060, 550); KeyPreview = true;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            heading.Height = 46; heading.Padding = new Padding(28, 8, 28, 0);
            heading.Font = new Font(Font.FontFamily, 13, FontStyle.Bold); heading.BackColor = panelColor;
            heading.AutoEllipsis = true; heading.TextAlign = ContentAlignment.MiddleLeft;
            heading.UseMnemonic = false; detail.UseMnemonic = false;
            detail.Height = 32; detail.Padding = new Padding(28, 1, 28, 8);
            detail.BackColor = panelColor; detail.ForeColor = Color.FromArgb(145, 161, 178); detail.AutoEllipsis = true;
            bottom.Height = 152; bottom.BackColor = panelColor;
            bottom.Paint += delegate(object sender, PaintEventArgs e) { using (Pen border = new Pen(Color.FromArgb(43, 54, 66))) e.Graphics.DrawLine(border, 0, 0, bottom.Width, 0); };
            stage.BackColor = Color.Black;
            stage.AccessibleName = "放映畫面"; bottom.AccessibleName = "播放控制";
            actions.AccessibleName = "播放按鈕"; settings.AccessibleName = "放映設定";
            seek.AccessibleName = "播放進度"; volume.AccessibleName = "音量"; interval.AccessibleName = "照片間隔";
            stage.Controls.Add(left);
            Controls.Add(stage); Controls.Add(bottom); Controls.Add(detail); Controls.Add(heading);
            actions.Height = 48; actions.WrapContents = false;
            settings.Height = 36; settings.WrapContents = false;
            seekRow.Height = 30;
            progress.Dock = DockStyle.Right; progress.Width = 150; progress.TextAlign = ContentAlignment.MiddleRight; progress.ForeColor = Color.FromArgb(164, 184, 199);
            seek.Dock = DockStyle.Fill; seek.Minimum = 0; seek.Maximum = 1000;
            seek.BackColor = panelColor; seek.TabStop = false;
            seek.MouseDown += delegate { dragging = true; };
            seek.MouseUp += delegate { active.Seek(seek.Value); dragging = false; Focus(); };
            seekRow.Controls.Add(seek); seekRow.Controls.Add(progress);
            bottom.Controls.Add(seekRow); bottom.Controls.Add(settings); bottom.Controls.Add(actions);
            AddButton(actions, "←  上一個", delegate { active.Previous(); }, 104);
            pauseButton = AddButton(actions, "暫停", delegate { TogglePause(); }, 118); pauseButton.Primary = true;
            tips.SetToolTip(pauseButton, "空白鍵：暫停／繼續");
            AddButton(actions, "下一個  →", delegate { active.Next(); }, 104);
            shuffleButton = AddButton(actions, "", delegate { shuffled = !shuffled; ApplyOrderSettings(); UpdateButtons(); SaveSettings(); }, 112);
            loopButton = AddButton(actions, "", delegate { looping = !looping; ApplyOrderSettings(); UpdateButtons(); SaveSettings(); }, 112);
            AddButton(actions, "選擇資料夾", delegate { PickFolder(); }, 115);
            fullscreenButton = AddButton(actions, "全螢幕 F11", delegate { ToggleFullscreen(); }, 120);
            AddButton(actions, "結束  Esc", delegate { Close(); }, 100);
            Label caption = new Label { Text = "照片間隔", AutoSize = false, Width = 76, Height = 32, TextAlign = ContentAlignment.MiddleLeft };
            settings.Controls.Add(caption);
            interval.DropDownStyle = ComboBoxStyle.DropDownList; interval.Width = 90;
            interval.FlatStyle = FlatStyle.Flat; interval.BackColor = Color.FromArgb(31, 37, 47); interval.ForeColor = Color.FromArgb(224, 232, 240);
            interval.Margin = new Padding(0, 4, 14, 0);
            foreach (int n in new int[] { 2, 3, 5, 8, 10, 15, 30, 60 }) interval.Items.Add(n + " 秒");
            int selected = Array.IndexOf(new int[] { 2, 3, 5, 8, 10, 15, 30, 60 }, seconds);
            interval.SelectedIndex = selected < 0 ? 2 : selected;
            interval.SelectedIndexChanged += delegate { seconds = new int[] { 2, 3, 5, 8, 10, 15, 30, 60 }[interval.SelectedIndex]; left.Seconds = seconds; if (right != null) right.Seconds = seconds; SaveSettings(); Focus(); };
            settings.Controls.Add(interval);
            settings.Controls.Add(new Label { Text = "倍率", AutoSize = false, Width = 40, Height = 32, TextAlign = ContentAlignment.MiddleLeft });
            zoom.AccessibleName = "放大倍率"; zoom.DropDownStyle = ComboBoxStyle.DropDownList;
            zoom.Width = 76; zoom.FlatStyle = FlatStyle.Flat;
            zoom.BackColor = interval.BackColor; zoom.ForeColor = interval.ForeColor;
            zoom.Margin = interval.Margin;
            foreach (int percent in zoomLevels) zoom.Items.Add(percent + "%");
            zoom.SelectedIndex = Array.IndexOf(zoomLevels, active.ZoomPercent);
            zoom.SelectionChangeCommitted += delegate { SetActiveZoom(zoom.SelectedIndex); Focus(); };
            settings.Controls.Add(zoom);
            muteButton = AddButton(settings, "", delegate { muted = !muted; ApplyVolume(); }, 100);
            volume.Minimum = 0; volume.Maximum = 100; volume.Value = sound; volume.Width = 120; volume.Height = 32;
            volume.BackColor = panelColor; volume.TabStop = false;
            volume.ValueChanged += delegate { sound = volume.Value; if (sound > 0) muted = false; ApplyVolume(); };
            settings.Controls.Add(volume);
            help = new Label { Text = "單擊畫面換下一個", AutoSize = false, Width = 170, Height = 32, Padding = new Padding(12, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(134, 153, 170) };
            AddButton(settings, "分割播放", delegate { PickSplitSources(); }, 106);
            side.DropDownStyle = ComboBoxStyle.DropDownList;
            side.Items.AddRange(new string[] { "操作左側", "操作右側" });
            side.Width = 110; side.Visible = false;
            side.SelectedIndexChanged += delegate { SelectPane(side.SelectedIndex == 1 ? right : left); };
            settings.Controls.Add(side); settings.Controls.Add(help);
            tips.SetToolTip(fullscreenButton, "F11 / F：全螢幕或視窗");
            tips.SetToolTip(shuffleButton, "S：隨機／依序播放"); tips.SetToolTip(loopButton, "L：開關循環");
            playbackMenu.Font = Font; playbackMenu.ShowImageMargin = false; playbackMenu.ShowCheckMargin = true;
            ToolStripItem pauseItem = playbackMenu.Items.Add("暫停", null, delegate { TogglePause(); });
            ToolStripMenuItem zoomMenu = new ToolStripMenuItem("放大倍率");
            zoomMenu.Name = "zoomMenu";
            for (int i = 0; i < zoomLevels.Length; i++)
            {
                int index = i;
                zoomMenu.DropDownItems.Add(zoomLevels[i] + "%", null, delegate { SetActiveZoom(index); });
            }
            playbackMenu.Items.Add(zoomMenu);
            playbackMenu.Items.Add(new ToolStripSeparator());
            playbackMenu.Items.Add("分割播放…", null, delegate { PickSplitSources(); });
            leaveSplit.Click += delegate { EndSplit(); };
            playbackMenu.Items.Add(leaveSplit);
            fullscreenItem.Click += delegate { if (!full) ToggleFullscreen(); };
            windowedItem.Click += delegate { if (full) ToggleFullscreen(); };
            playbackMenu.Items.Add(fullscreenItem); playbackMenu.Items.Add(windowedItem);
            playbackMenu.Items.Add(new ToolStripSeparator());
            playbackMenu.Items.Add("關閉", null, delegate { Close(); });
            playbackMenu.Opening += delegate
            {
                leaveSplit.Visible = right != null;
                for (int i = 0; i < zoomLevels.Length; i++)
                    ((ToolStripMenuItem)zoomMenu.DropDownItems[i]).Checked = zoomLevels[i] == active.ZoomPercent;
                pauseItem.Text = active.Paused ? "繼續播放" : "暫停";
                pauseItem.Enabled = active.Ready;
                fullscreenItem.Checked = full;
                windowedItem.Checked = !full;
            };
            timer.Interval = 100; timer.Tick += delegate
            {
                ShowControls(); progress.Text = active.Progress;
                if (!dragging) seek.Value = active.Position;
            };
            timer.Start();
            FormClosed += delegate
            {
                timer.Stop(); SaveSettings();
                timer.Dispose(); tips.Dispose(); playbackMenu.Dispose(); Log("closed");
            };
            UpdateButtons();
            Shown += delegate
            {
                if (!windowed) ToggleFullscreen();
                if (folders.Length > 0) left.LoadFolders(folders); else PickFolder();
            };
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(true); PerformAutoScale();
            ClientSizeChanged += delegate { LayoutChrome(); };
            stage.SendToBack(); LayoutChrome();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            mediaClicks = new MediaClickInput(Handle, stage, delegate(Point location)
            {
                PlaybackPane target = PaneAt(location);
                if (target.Ready && !IsDisposed)
                    BeginInvoke((Action)delegate { if (!IsDisposed && !target.IsDisposed) { SelectPane(target); Log("surface-click-next"); target.Next(); Focus(); } });
            }, delegate(Point location)
            {
                if (!IsDisposed) BeginInvoke((Action)delegate
                {
                    if (!IsDisposed) { SelectPane(PaneAt(location)); Log("surface-context-menu"); playbackMenu.Show(this, PointToClient(location)); }
                });
            }, ZoomAtPointer, delegate
            {
                return ActiveForm == this && Enabled && !playbackMenu.Visible &&
                    !zoom.DroppedDown && !interval.DroppedDown && !side.DroppedDown;
            });
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (mediaClicks != null) { mediaClicks.Dispose(); mediaClicks = null; }
            base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x00FF && mediaClicks != null) mediaClicks.Process(m.LParam);
            base.WndProc(ref m);
        }
        private PlayerButton AddButton(FlowLayoutPanel parent, string text, Action action, int width)
        {
            PlayerButton button = new PlayerButton { Text = text, Width = width, Height = parent == settings ? 32 : 40, FlatStyle = FlatStyle.Flat, BackColor = panelColor, ForeColor = Color.White, TabStop = false, Margin = new Padding(0, 0, 8, 0) };
            button.FlatAppearance.BorderSize = 0;
            button.Click += delegate { ShowControls(); action(); Focus(); };
            parent.Controls.Add(button); return button;
        }
        private void ReadSettings()
        {
            try
            {
                if (!File.Exists(config)) return;
                foreach (string line in File.ReadAllLines(config))
                {
                    string[] pair = line.Split('='); if (pair.Length != 2) continue;
                    int n; bool b;
                    if (pair[0] == "seconds" && Int32.TryParse(pair[1], out n) && new int[] { 2, 3, 5, 8, 10, 15, 30, 60 }.Contains(n)) seconds = n;
                    if (pair[0] == "volume" && Int32.TryParse(pair[1], out n)) sound = Math.Max(0, Math.Min(100, n));
                    if (pair[0] == "shuffle" && Boolean.TryParse(pair[1], out b)) shuffled = b;
                    if (pair[0] == "loop" && Boolean.TryParse(pair[1], out b)) looping = b;
                    if (pair[0] == "mute" && Boolean.TryParse(pair[1], out b)) muted = b;
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private void SaveSettings()
        {
            try { File.WriteAllLines(config, new string[] { "seconds=" + seconds, "volume=" + sound, "shuffle=" + shuffled, "loop=" + looping, "mute=" + muted }); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private void Log(string value)
        {
            if (trace == null) return;
            try { File.AppendAllText(trace, DateTime.UtcNow.ToString("O") + " " + value + Environment.NewLine); } catch (IOException) { }
        }
        private void PickFolder()
        {
            PlaybackPane target = active;
            bool wasPaused = target.Paused;
            target.SetPaused(true);
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "選擇要放映的資料夾（含子資料夾）";
                dialog.ShowNewFolderButton = false;
                if (target.FirstRoot != null) dialog.SelectedPath = target.FirstRoot;
                if (dialog.ShowDialog(this) == DialogResult.OK) target.LoadFolders(new string[] { dialog.SelectedPath });
                else target.SetPaused(wasPaused);
            }
        }
        private PlaybackPane CreatePane()
        {
            PlaybackPane pane = new PlaybackPane(Log);
            pane.Seconds = seconds; pane.SetOrderSettings(shuffled, looping);
            pane.SetVolume(muted ? 0 : sound);
            pane.Changed += delegate { if (pane == active) RefreshPane(); };
            return pane;
        }
        private void RefreshPane()
        {
            Text = right == null ? active.Text : "左右分割播放";
            if (String.IsNullOrEmpty(Text)) Text = "資料夾隨機放映";
            heading.Text = (right == null ? "" : active == left ? "左側  ·  " : "右側  ·  ") + active.Heading;
            detail.Text = active.Detail;
            seek.Enabled = active.Ready && active.IsVideo;
            UpdateButtons();
        }
        private PlaybackPane PaneAt(Point screenPoint)
        {
            return right != null && right.Bounds.Contains(stage.PointToClient(screenPoint)) ? right : left;
        }
        private void SelectPane(PlaybackPane pane)
        {
            if (pane == null) return;
            active = pane;
            zoom.SelectedIndex = Array.IndexOf(zoomLevels, active.ZoomPercent);
            if (right != null) side.SelectedIndex = active == left ? 0 : 1;
            SetPaneVolumes();
            RefreshPane();
        }
        private void SetActiveZoom(int index)
        {
            if (index < 0 || index >= zoomLevels.Length) return;
            active.SetZoom(zoomLevels[index]);
            zoom.SelectedIndex = index;
        }
        private void ZoomAtPointer(Point screenPoint, int delta)
        {
            PlaybackPane pane = PaneAt(screenPoint);
            if (!pane.Ready || !pane.ClientRectangle.Contains(pane.PointToClient(screenPoint))) return;
            int steps = pane.TakeWheelSteps(delta);
            if (steps == 0) return;
            int index = Array.IndexOf(zoomLevels, pane.ZoomPercent);
            index = Math.Max(0, Math.Min(zoomLevels.Length - 1, index + steps));
            pane.SetZoom(zoomLevels[index]);
            if (pane == active) zoom.SelectedIndex = index;
        }
        private void SetPaneVolumes()
        {
            left.SetVolume(active == left && !muted ? sound : 0);
            if (right != null) right.SetVolume(active == right && !muted ? sound : 0);
        }
        private void PickSplitSources()
        {
            string second = right != null ? right.FirstRoot : left.Roots.Count == 2 ? left.Roots[1] : "";
            using (SplitSources dialog = new SplitSources(left.FirstRoot, second))
                if (dialog.ShowDialog(this) == DialogResult.OK) StartSplit(dialog.LeftPath, dialog.RightPath);
        }
        private void StartSplit(string first, string second)
        {
            if (right == null) { right = CreatePane(); stage.Controls.Add(right); }
            help.Visible = false; side.Visible = true;
            SelectPane(left); LayoutPanes();
            left.LoadFolders(new string[] { first }); right.LoadFolders(new string[] { second });
        }
        private void EndSplit()
        {
            if (right == null) return;
            PlaybackPane removed = right;
            right = null; active = left;
            removed.Dispose();
            side.Visible = false; help.Visible = true;
            SelectPane(left); LayoutPanes();
        }
        private void LayoutPanes()
        {
            int width = stage.ClientSize.Width, height = stage.ClientSize.Height;
            int half = right == null ? width : width / 2;
            left.SetBounds(0, 0, half, height);
            if (right != null) right.SetBounds(half + 1, 0, Math.Max(0, width - half - 1), height);
        }
        private void TogglePause() { if (active.Ready) active.SetPaused(!active.Paused); }
        private void DeleteCurrentPhoto()
        {
            PlaybackPane target = active;
            string path = target.CurrentPhoto;
            if (path == null) return;
            bool wasPaused = target.Paused;
            target.SetPaused(true);
            try
            {
                string title = right == null ? "刪除照片" : target == left ? "刪除左側照片" : "刪除右側照片";
                if (MessageBox.Show(this, "要將這張照片移到資源回收筒嗎？\n\n" + path, title,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (!String.Equals(target.CurrentPhoto, path, StringComparison.OrdinalIgnoreCase)) return;
                target.SetPaused(wasPaused);
                RecyclePhoto(path);
            }
            catch (IOException ex) { MessageBox.Show(this, ex.Message, "刪除照片", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            finally { if (target.Ready && target.CurrentPhoto == path) target.SetPaused(wasPaused); }
        }
        private void RecyclePhoto(string path)
        {
            bool deleted = false;
            left.PreparePhotoRemoval(path);
            if (right != null) right.PreparePhotoRemoval(path);
            try { deleted = PhotoRecycle.Send(Handle, path); }
            finally
            {
                left.FinishPhotoRemoval(path, deleted);
                if (right != null) right.FinishPhotoRemoval(path, deleted);
            }
        }
        private void ApplyOrderSettings()
        {
            foreach (PlaybackPane pane in new PlaybackPane[] { left, right })
            {
                if (pane == null) continue;
                pane.SetOrderSettings(shuffled, looping);
            }
        }
        private void ApplyVolume()
        {
            SetPaneVolumes();
            UpdateButtons(); SaveSettings();
        }
        private void UpdateButtons()
        {
            pauseButton.Text = active.Paused ? "▶  繼續播放" : "Ⅱ  暫停";
            shuffleButton.Text = shuffled ? "隨機播放  ·" : "依序播放"; shuffleButton.Selected = shuffled;
            loopButton.Text = looping ? "循環播放  ·" : "循環已關"; loopButton.Selected = looping;
            muteButton.Text = muted ? "已靜音" : "音量  " + sound; muteButton.Selected = muted;
            fullscreenButton.Text = full ? "視窗 F11" : "全螢幕 F11";
            shuffleButton.Invalidate(); loopButton.Invalidate(); muteButton.Invalidate(); pauseButton.Invalidate();
        }
        private void LayoutChrome()
        {
            heading.SetBounds(0, 0, ClientSize.Width, heading.Height);
            detail.SetBounds(0, heading.Height, ClientSize.Width, detail.Height);
            bottom.SetBounds(0, Math.Max(0, ClientSize.Height - bottom.Height), ClientSize.Width, bottom.Height);
            float scale = AutoScaleDimensions.Width / 96f;
            int margin = (int)(28 * scale), width = Math.Min(ClientSize.Width - margin * 2, (int)(1040 * scale));
            int left = (ClientSize.Width - width) / 2;
            seekRow.SetBounds(left, (int)(8 * scale), width, (int)(30 * scale));
            actions.SetBounds(left, (int)(44 * scale), width, (int)(48 * scale));
            settings.SetBounds(left, (int)(102 * scale), width, (int)(36 * scale));
            int topSpace = full ? 0 : heading.Height + detail.Height;
            int bottomSpace = full ? 0 : bottom.Height;
            // Fullscreen controls overlay the media, so revealing them never resizes the picture or video.
            stage.SetBounds(0, topSpace, ClientSize.Width, Math.Max(0, ClientSize.Height - topSpace - bottomSpace));
            LayoutPanes();
        }
        private void SetChromeVisibility(bool topVisible, bool bottomVisible)
        {
            if (heading.Visible == topVisible && detail.Visible == topVisible && bottom.Visible == bottomVisible) return;
            heading.Visible = detail.Visible = topVisible;
            bottom.Visible = bottomVisible;
            if (topVisible) { heading.BringToFront(); detail.BringToFront(); }
            if (bottomVisible) bottom.BringToFront();
            LayoutChrome();
            Log("chrome top=" + topVisible + " bottom=" + bottomVisible + " fullscreen=" + full);
        }
        private void ShowControls()
        {
            if (!full) { SetChromeVisibility(true, true); LayoutChrome(); return; }
            Point mouse = PointToClient(Cursor.Position);
            bool inside = ClientRectangle.Contains(mouse);
            int edge = Math.Max(16, (int)Math.Round(24 * AutoScaleDimensions.Width / 96f));
            long now = chromeClock.ElapsedMilliseconds;
            if (inside && (mouse.Y < edge || (heading.Visible && mouse.Y < detail.Bottom))) topLastHover = now;
            if ((inside && (mouse.Y >= ClientSize.Height - edge || (bottom.Visible && bottom.Bounds.Contains(mouse))))
                || interval.DroppedDown || side.DroppedDown || zoom.DroppedDown || dragging || volume.Capture || seek.Capture) bottomLastHover = now;
            // A short grace period keeps menus stable while moving onto their controls.
            SetChromeVisibility(now - topLastHover < 300, now - bottomLastHover < 300);
        }
        private void ToggleFullscreen()
        {
            if (!full)
            {
                normalBounds = Bounds; normalState = WindowState;
                WindowState = FormWindowState.Normal; FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds; full = true;
                topLastHover = bottomLastHover = -1000;
                SetChromeVisibility(false, false);
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable; Bounds = normalBounds; WindowState = normalState; full = false;
            }
            LayoutChrome(); ShowControls(); UpdateButtons(); Log("fullscreen=" + full);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (playbackMenu.Visible) return base.ProcessCmdKey(ref msg, keyData);
            if (interval.DroppedDown || side.DroppedDown || zoom.DroppedDown) return base.ProcessCmdKey(ref msg, keyData);
            switch (keyData)
            {
                case Keys.Escape: Close(); return true;
                case Keys.Space: TogglePause(); return true;
                case Keys.Add: case Keys.Oemplus: case Keys.Shift | Keys.Oemplus: SetActiveZoom(zoom.SelectedIndex + 1); return true;
                case Keys.Subtract: case Keys.OemMinus: SetActiveZoom(zoom.SelectedIndex - 1); return true;
                case Keys.NumPad0: case Keys.D0: SetActiveZoom(Array.IndexOf(zoomLevels, 100)); return true;
                case Keys.Delete: DeleteCurrentPhoto(); return true;
                case Keys.Right: active.Next(); ShowControls(); return true;
                case Keys.Left: active.Previous(); ShowControls(); return true;
                case Keys.F11: case Keys.F: ToggleFullscreen(); return true;
                case Keys.S: shuffled = !shuffled; ApplyOrderSettings(); UpdateButtons(); SaveSettings(); ShowControls(); return true;
                case Keys.L: looping = !looping; ApplyOrderSettings(); UpdateButtons(); SaveSettings(); ShowControls(); return true;
                case Keys.M: muted = !muted; ApplyVolume(); ShowControls(); return true;
                case Keys.Up: volume.Value = Math.Min(100, volume.Value + 5); ShowControls(); return true;
                case Keys.Down: volume.Value = Math.Max(0, volume.Value - 5); ShowControls(); return true;
                case Keys.Control | Keys.O: PickFolder(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
