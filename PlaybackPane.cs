using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FolderSlideShow
{
    internal sealed class ZoomPictureBox : PictureBox
    {
        private int zoomPercent = 100;

        internal ZoomPictureBox()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.Black;
            SizeMode = PictureBoxSizeMode.Zoom;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw, true);
        }

        internal void SetZoom(int percent)
        {
            if (zoomPercent == percent) return;
            zoomPercent = percent;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // Keep PictureBox animation and aspect-fit drawing on one fixed-size buffer.
            float scale = zoomPercent / 100f;
            var state = e.Graphics.Save();
            try
            {
                e.Graphics.TranslateTransform(ClientSize.Width * (1 - scale) / 2,
                    ClientSize.Height * (1 - scale) / 2);
                e.Graphics.ScaleTransform(scale, scale);
                base.OnPaint(e);
            }
            finally { e.Graphics.Restore(state); }
        }
    }

    internal sealed class PlaybackPane : Panel
    {
        private readonly ZoomPictureBox photo = new ZoomPictureBox();
        private readonly Panel video = new Panel();
        private readonly Label message = new Label();
        private readonly Stopwatch elapsed = new Stopwatch();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly HashSet<string> badFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Action<string> Log;
        private Vlc vlc;
        private WebpImage webp;
        private CancellationTokenSource scan;
        private int scanGeneration, volumeLevel;
        private bool mediaStarted;
        private List<string> roots = new List<string>();
        internal string FirstRoot { get { return roots.FirstOrDefault(); } }
        internal IList<string> Roots { get { return roots.AsReadOnly(); } }
        internal bool Ready { get { return order != null && !message.Visible; } }
        internal string CurrentPhoto { get { return Ready && !IsVideo && photo.Image != null ? order.Current : null; } }
        private readonly HashSet<string> removedDuringScan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private PlayOrder order;
        internal bool Paused { get; private set; }
        internal bool IsVideo { get; private set; }
        internal int Seconds { get; set; }
        internal int ZoomPercent { get; private set; }
        private int wheelRemainder;
        internal int TakeWheelSteps(int delta)
        {
            wheelRemainder += delta;
            int steps = wheelRemainder / SystemInformation.MouseWheelScrollDelta;
            wheelRemainder %= SystemInformation.MouseWheelScrollDelta;
            return steps;
        }
        private bool shuffled, looping;
        internal void SetOrderSettings(bool shuffle, bool loop)
        {
            shuffled = shuffle; looping = loop;
            if (order != null) { order.SetShuffle(shuffle); order.Loop = loop; }
        }
        internal string Heading, Detail, Progress;
        internal int Position;
        internal event Action Changed;
        private void Notify() { if (Changed != null) Changed(); }
        internal PlaybackPane(Action<string> log)
        {
            Log = log;
            BackColor = Color.Black;
            ForeColor = Color.White;
            message.Dock = DockStyle.Fill;
            ZoomPercent = 100;
            message.TextAlign = ContentAlignment.MiddleCenter;
            message.UseMnemonic = false;
            message.Text = "請選擇資料夾開始放映";
            Controls.Add(video); Controls.Add(photo); Controls.Add(message);
            ClientSizeChanged += delegate { if (IsVideo) LayoutVideo(); };
            message.BringToFront();
            timer.Interval = 100; timer.Tick += Tick; timer.Start();
        }
        internal void SetZoom(int percent)
        {
            if (ZoomPercent == percent) return;
            ZoomPercent = percent;
            photo.SetZoom(percent);
            if (IsVideo) LayoutVideo();
        }
        private void LayoutVideo()
        {
            int width = (int)Math.Round(ClientSize.Width * ZoomPercent / 100.0);
            int height = (int)Math.Round(ClientSize.Height * ZoomPercent / 100.0);
            Rectangle bounds = new Rectangle((ClientSize.Width - width) / 2,
                (ClientSize.Height - height) / 2, width, height);
            video.Bounds = bounds;
        }
        internal void SetVolume(int value)
        {
            volumeLevel = value;
            if (vlc != null) vlc.Volume(value);
        }
        internal void Seek(int position)
        {
            if (IsVideo && vlc != null && vlc.Length > 0) vlc.Seek(vlc.Length * position / 1000);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                if (scan != null) scan.Cancel();
                timer.Stop(); ClearPhoto(); timer.Dispose();
                if (vlc != null) vlc.Dispose();
            }
            base.Dispose(disposing);
        }
        internal void LoadFolders(IEnumerable<string> folders)
        {
            if (scan != null) scan.Cancel();
            scan = new CancellationTokenSource(); CancellationToken token = scan.Token;
            int generation = ++scanGeneration;
            if (vlc != null) vlc.Stop(); ClearPhoto(); IsVideo = false; order = null;
            Paused = false; elapsed.Reset(); roots = Library.NormalizeRoots(folders); badFiles.Clear();
            removedDuringScan.Clear();
            string[] selectedRoots = roots.ToArray();
            message.Text = "正在尋找照片和影片…\n包含所有子資料夾"; message.Visible = true; message.BringToFront();
            Text = roots.Count > 1 ? "資料夾隨機放映 · " + roots.Count + " 個資料夾" : "資料夾隨機放映";
            Heading = Text; Detail = String.Join("  ·  ", selectedRoots); Notify();
            Task.Factory.StartNew(delegate
            {
                ScanResult result = null; Exception error = null;
                try { result = Library.Scan(selectedRoots, token); } catch (Exception ex) { error = ex; }
                if (token.IsCancellationRequested || IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (generation != scanGeneration || IsDisposed) return;
                        if (error != null) { message.Text = "無法讀取所選資料夾\n" + error.Message; return; }
                        result.Files.RemoveAll(removedDuringScan.Contains);
                        if (result.Files.Count == 0) { message.Text = "所選資料夾及子資料夾沒有可播放的照片或影片\n支援 JPG、PNG、WebP、GIF、BMP、TIFF，以及 MP4、MOV、MKV 等影片"; return; }
                        order = new PlayOrder(result.Files, shuffled, new Random()); order.Loop = looping;
                        Log("scan count=" + result.Files.Count + " skipped=" + result.SkippedDirectories + " roots=" + selectedRoots.Length);
                        order.Next(); RenderCurrent();
                    });
                }
                catch (InvalidOperationException) { }
            });
        }
        private void ClearPhoto()
        {
            Image old = photo.Image; photo.Image = null;
            if (webp != null) { webp.Dispose(); webp = null; }
            else if (old != null) old.Dispose();
            timer.Interval = 100; Position = 0; Progress = "";
        }
        private void RenderCurrent()
        {
            if (order == null || order.Current == null) return;
            for (int attempt = 0; attempt < order.Count; attempt++)
            {
                if (vlc != null) vlc.Stop(); ClearPhoto(); elapsed.Reset(); mediaStarted = false;
                string path = order.Current; IsVideo = Library.Videos.Contains(Path.GetExtension(path));
                try
                {
                    if (badFiles.Contains(path)) throw new IOException("這個檔案先前播放失敗。");
                    if (IsVideo)
                    {
                        LayoutVideo();
                        video.Visible = true; photo.Visible = false; video.BringToFront();
                        if (vlc == null) vlc = new Vlc(video.Handle);
                        vlc.Play(path); vlc.Volume(volumeLevel);
                    }
                    else
                    {
                        Image image;
                        if (String.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase))
                        {
                            webp = new WebpImage(path); image = webp.Frame;
                            if (webp.Animated) timer.Interval = 15;
                            Log("webp animated=" + webp.Animated);
                        }
                        else image = Image.FromFile(path);
                        try
                        {
                            if (Array.IndexOf(image.PropertyIdList, 0x112) >= 0)
                            {
                                int orientation = BitConverter.ToUInt16(image.GetPropertyItem(0x112).Value, 0);
                                RotateFlipType[] transforms = { RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
                                if (orientation > 0 && orientation < transforms.Length) image.RotateFlip(transforms[orientation]);
                            }
                        }
                        catch (ArgumentException) { }
                        photo.Image = image; photo.Visible = true; video.Visible = false; photo.BringToFront();
                    }
                    message.Visible = false; elapsed.Start();
                    if (Paused) elapsed.Stop();
                    Heading = Path.GetFileName(path);
                    UpdateDetail();
                    Text = "資料夾隨機放映" + (roots.Count > 1 ? " · " + roots.Count + " 個資料夾" : "") + " — " + Path.GetFileName(path);

                    Log("display " + (IsVideo ? "video " : "photo ") + path); Notify(); return;
                }
                catch (Exception ex)
                {
                    badFiles.Add(path); Log("skip " + path + " : " + ex.Message);
                    if (!order.Next()) break;
                }
            }
            SetPaused(true); IsVideo = false;
            message.Text = "沒有可繼續播放的檔案\n檔案可能已移除、損壞，或缺少 64 位元 VLC\n請選擇另一個資料夾，或確認 VLC 已安裝。";
            message.Visible = true; message.BringToFront(); Notify();
        }
        private string Relative(string path)
        {
            if (roots.Count != 1) return path;
            string prefix = roots[0].TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : path;
        }
        private void UpdateDetail()
        {
            Detail = (shuffled ? "隨機" : "依序") + "  ·  " + order.Number + " / " + order.Count + "  ·  " + (IsVideo ? "影片" : "照片") + "  ·  " + Relative(order.Current) + (badFiles.Count > 0 ? "  ·  已略過 " + badFiles.Count + " 個無法播放的檔案" : "");
        }
        internal void PreparePhotoRemoval(string path)
        {
            timer.Stop();
            if (String.Equals(CurrentPhoto, path, StringComparison.OrdinalIgnoreCase)) ClearPhoto();
        }
        internal void FinishPhotoRemoval(string path, bool deleted)
        {
            try
            {
                if (order == null) { if (deleted) removedDuringScan.Add(path); return; }
                bool current = String.Equals(order.Current, path, StringComparison.OrdinalIgnoreCase);
                if (!deleted) { if (current) RenderCurrent(); return; }
                if (!order.Remove(path)) return;
                badFiles.Remove(path);
                if (!current) { if (Ready) { UpdateDetail(); Notify(); } return; }
                if (order.Next()) { RenderCurrent(); return; }
                if (order.Current != null) { SetPaused(true); RenderCurrent(); return; }
                elapsed.Reset(); Heading = "播放清單已空"; Detail = ""; Text = "資料夾隨機放映";
                message.Text = "這個來源已沒有可播放的檔案"; message.Visible = true; message.BringToFront();
                Notify();
            }
            finally { timer.Start(); }
        }
        internal void Next()
        {
            if (order == null) return;
            if (order.Next()) RenderCurrent(); else { SetPaused(true); Detail = "已播放完畢  ·  開啟循環播放可繼續"; Notify(); }
        }
        internal void Previous() { if (order != null && order.Previous()) RenderCurrent(); }
        internal void SetPaused(bool value)
        {
            Paused = value;
            if (Paused) elapsed.Stop(); else elapsed.Start();
            if (IsVideo && vlc != null) vlc.Pause(Paused);
            Log("paused=" + Paused); Notify();
        }
        private static string Stamp(long milliseconds)
        {
            TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }
        private void Tick(object sender, EventArgs e)
        {
            if (order == null || message.Visible) return;
            if (webp != null && !Paused)
            {
                try { if (webp.AdvanceTo(elapsed.ElapsedMilliseconds)) photo.Invalidate(); }
                catch (Exception ex)
                {
                    badFiles.Add(order.Current); Log("webp-error " + ex.Message);
                    if (badFiles.Count >= order.Count) RenderCurrent(); else Next();
                    return;
                }
            }
            if (IsVideo && vlc != null)
            {
                int state = vlc.State;
                if (state == 3 && !mediaStarted)
                {
                    mediaStarted = true; Log("video-playing");
                }
                // Let a newly selected Paused video decode its first frame before stopping it.
                if (Paused && state == 3 && vlc.Time >= 100) vlc.Pause(true);
                if (!Paused && (state == 6 || state == 7 || (!mediaStarted && elapsed.ElapsedMilliseconds > 20000)))
                {
                    if (state != 6) { badFiles.Add(order.Current); Log("video-error state=" + state); }
                    else Log("video-ended");
                    if (badFiles.Count >= order.Count) { RenderCurrent(); return; }
                    Next(); return;
                }
                long length = vlc.Length, time = vlc.Time;
                Progress = Stamp(time) + " / " + Stamp(length);
                if (length > 0) Position = (int)Math.Max(0, Math.Min(1000, time * 1000 / length));
            }
            else
            {
                Progress = (Paused ? "已暫停  ·  " : "") + Math.Max(0, Seconds - elapsed.Elapsed.TotalSeconds).ToString("0.0") + " 秒";
                Position = (int)Math.Max(0, Math.Min(1000, elapsed.Elapsed.TotalSeconds * 1000 / Seconds));
                if (!Paused && elapsed.Elapsed.TotalSeconds >= Seconds) Next();
            }
        }
    }
}
