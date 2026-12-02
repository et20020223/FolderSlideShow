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
            Call(form,"StartSplit",photo,webp);
            Panel right = Field<Panel>(form,"right");
            Await(delegate { return Field<object>(right,"webp") != null && Field<PictureBox>(left,"photo").Image != null; }, "photo and WebP on separate sides");
            Check(left.Right < right.Left && left.Height == right.Height && Math.Abs(left.Width-right.Width)<=2, "equal panes");
            Call(form,"SelectPane",right); Call(form,"TogglePause");
            Check(!Field<Stopwatch>(right,"elapsed").IsRunning && Field<Stopwatch>(left,"elapsed").IsRunning,"independent pause");
            Call(form,"ToggleFullscreen"); Call(form,"ToggleFullscreen");
            Call(form,"StartSplit",video,video);
            Await(delegate { return VideoTime(left)>100 && VideoTime(right)>100; }, "two concurrent videos");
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
