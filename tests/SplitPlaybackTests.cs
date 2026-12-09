using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

class SplitPlaybackTests
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static T Field<T>(object owner, string name)
    {
        return (T)owner.GetType().GetField(name, Members).GetValue(owner);
    }
    static void Call(object owner, string name, params object[] args)
    {
        owner.GetType().GetMethod(name, Members).Invoke(owner, args);
    }
    static int Zoom(Panel pane)
    {
        return (int)pane.GetType().GetProperty("ZoomPercent",Members).GetValue(pane,null);
    }
    static void VerifyPhotoPainting(Form form, Panel pane)
    {
        string folder = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"zoom-test")).FullName;
        using (Bitmap fixture = new Bitmap(64,64))
        using (Graphics graphics = Graphics.FromImage(fixture))
        {
            graphics.Clear(Color.Red);
            graphics.FillRectangle(Brushes.White,24,24,16,16);
            fixture.Save(Path.Combine(folder,"marker.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        Call(pane,"LoadFolders",(object)new string[] { folder });
        PictureBox picture = Field<PictureBox>(pane,"photo");
        Await(delegate { return picture.Image != null; }, "single photo fixture loaded");
        Call(pane,"SetPaused",true);
        int moves = 0;
        picture.SizeChanged += delegate { moves++; };
        picture.LocationChanged += delegate { moves++; };
        Point center = new Point(picture.Width / 2, picture.Height / 2);
        Point pointer = picture.PointToScreen(center);
        int side = Math.Min(picture.Width,picture.Height);
        using (Bitmap frame = new Bitmap(picture.Width,picture.Height))
        {
            for (int i = 0; i < 6; i++)
            {
                bool enlarge = i % 2 == 0;
                Call(form,"ZoomAtPointer",pointer,enlarge ? (i == 0 ? 360 : 600) : -600);
                picture.DrawToBitmap(frame,picture.ClientRectangle);
                Color middle = frame.GetPixel(center.X,center.Y);
                Color marker = frame.GetPixel(center.X + side / 6,center.Y);
                Color border = frame.GetPixel(center.X + side / 3,center.Y);
                Check(middle.G > 240 && (enlarge ? marker.G > 240 && border.R > 240 :
                    marker.R > 240 && marker.G < 10 && border.R < 10), "centered photo and background painted at " + Zoom(pane) + "%");
            }
        }
        Check(moves == 0 && picture.Bounds == pane.ClientRectangle, "rapid zoom never moves or resizes photo window");
        Call(form,"ZoomAtPointer",pointer,240);
    }
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    static void Await(Func<bool> condition, string label)
    {
        Stopwatch time = Stopwatch.StartNew();
        while (!condition() && time.ElapsedMilliseconds < 15000) { Application.DoEvents(); Thread.Sleep(25); }
        Check(condition(), label);
    }
    [STAThread]
    static void Main(string[] args)
    {
        string photo = args[0], video = args[1], webp = args[2];
        Assembly app = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FolderSlideShow.exe"));
        using (Form form = (Form)Activator.CreateInstance(app.GetType("FolderSlideShow.PlayerForm"),
                new object[] { new string[] { photo, video }, true, Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"trace.log") }))
        {
            form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000,-20000);
            form.ShowInTaskbar = false; form.Show();
            Panel left = Field<Panel>(form,"left");
            Await(delegate { return Field<object>(left,"order") != null; }, "original merged playback");
            VerifyPhotoPainting(form,left);
            Call(form,"StartSplit",photo,webp);
            Panel right = Field<Panel>(form,"right");
            Await(delegate { return Field<object>(right,"webp") != null && Field<PictureBox>(left,"photo").Image != null; }, "photo and WebP on separate sides");
            Check(left.Right < right.Left && left.Height == right.Height && Math.Abs(left.Width-right.Width)<=2, "equal panes");
            ComboBox zoom = Field<ComboBox>(form,"zoom");
            Point leftCenter = left.PointToScreen(new Point(left.Width / 2, left.Height / 2));
            Point rightCenter = right.PointToScreen(new Point(right.Width / 2, right.Height / 2));
            PictureBox picture = Field<PictureBox>(right,"photo");
            Call(form,"ZoomAtPointer",rightCenter,60);
            Call(form,"ZoomAtPointer",leftCenter,60);
            Check(zoom.Text == "100%" && picture.Width == right.Width, "partial wheel steps stay with each pane");
            Call(form,"ZoomAtPointer",rightCenter,60);
            Check(zoom.Text == "100%" && Field<Panel>(form,"active") == left &&
                Zoom(right) == 125 && picture.Bounds == right.ClientRectangle, "wheel zooms hovered WebP without switching active pane");
            Call(form,"ZoomAtPointer",rightCenter,-120);
            Call(form,"ZoomAtPointer",leftCenter,60);
            Check(zoom.Text == "125%" && Zoom(right) == 100, "wheel updates active photo zoom and reverses WebP zoom");
            Call(form,"ZoomAtPointer",leftCenter,1200);
            Check(zoom.Text == "300%", "wheel stops at maximum");
            Call(form,"ZoomAtPointer",leftCenter,-1200);
            Check(zoom.Text == "50%", "wheel stops at minimum");
            Call(form,"ZoomAtPointer",leftCenter,240);
            Check(zoom.Text == "100%", "multi-step wheel returns to fit");
            Call(form,"SelectPane",right); Call(form,"TogglePause");
            Check(!Field<Stopwatch>(right,"elapsed").IsRunning && Field<Stopwatch>(left,"elapsed").IsRunning,"independent pause");
            ToolStripMenuItem menu = (ToolStripMenuItem)Field<ContextMenuStrip>(form,"playbackMenu").Items["zoomMenu"];
            menu.DropDownItems[zoom.Items.IndexOf("200%")].PerformClick();
            Check(zoom.Text == "200%" && picture.Bounds == right.ClientRectangle &&
                Zoom(left) == 100 && Field<PictureBox>(left,"photo").Bounds == left.ClientRectangle,
                "right menu zooms paused WebP independently around center");
            Call(form,"ToggleFullscreen");
            Check(Zoom(right) == 200 && picture.Bounds == right.ClientRectangle, "zoom follows fullscreen resize");
            Call(form,"ToggleFullscreen");
            Call(form,"StartSplit",video,video);
            Await(delegate { return VideoTime(left)>100 && VideoTime(right)>100; }, "two concurrent videos");
            Check(zoom.Text == "100%" && Field<Panel>(right,"video").Width == right.ClientSize.Width * 2,
                "video inherits pane zoom across media changes");
            Call(form,"ZoomAtPointer",right.PointToScreen(new Point(right.Width / 2, right.Height / 2)),120);
            Check(Field<Panel>(right,"video").Width == right.Width * 3 && zoom.Text == "100%", "wheel zooms hovered video independently");
            Call(form,"SelectPane",right);
            Call(form,"ProcessCmdKey",new Message(),Keys.D0);
            Check(zoom.Text == "100%" && Field<Panel>(right,"video").Bounds == right.ClientRectangle, "zero restores fit");
            Call(form,"ProcessCmdKey",new Message(),Keys.Subtract);
            Check(zoom.Text == "75%" && Field<Panel>(right,"video").Left > 0 && Field<Panel>(right,"video").Top > 0, "minus reduces zoom");
            Check(left.GetType().GetProperty("CurrentPhoto",Members).GetValue(left,null) == null, "Delete ignores videos");
            // Only recycle a disposable copy created inside this test's unique temporary directory.
            string disposable = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"delete-test")).FullName;
            string copy = Path.Combine(disposable, Guid.NewGuid().ToString("N") + ".jpg");
            using (Bitmap fixture = new Bitmap(8,8)) fixture.Save(copy, System.Drawing.Imaging.ImageFormat.Jpeg);
            Call(form,"StartSplit",disposable,disposable);
            Await(delegate { return Field<PictureBox>(left,"photo").Image != null && Field<PictureBox>(right,"photo").Image != null; }, "both sides display disposable photo");
            Call(form,"RecyclePhoto",copy);
            Check(!File.Exists(copy) && Field<Label>(left,"message").Visible && Field<Label>(right,"message").Visible, "recycle shared photo and empty both playlists");
            Call(form,"EndSplit");
            Check(right.IsDisposed && left.Width == left.Parent.ClientSize.Width, "return to single player");
            form.Close();
        }
    }
    static long VideoTime(Panel pane)
    {
        object vlc = Field<object>(pane,"vlc");
        return vlc == null ? 0L : (long)vlc.GetType().GetProperty("Time").GetValue(vlc,null);
    }
}
