using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

// Reads only approved projected images from stdin. No desktop capture or input privileges.
internal sealed class Preview : Form
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    protected override bool ShowWithoutActivation { get { return true; } }
    private PictureBox picture;
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly NotifyIcon tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "Computer Use | 双击停止本次连接" };
    private Point? previous;
    private bool uiBuilt;
    private bool quitting;
    private int status;
    private Preview()
    {
        Text = "Computer Use  最近一次截图与请求坐标";
        ClientSize = new Size(640, 420);
        BackColor = Color.FromArgb(18, 22, 29);
        tray.DoubleClick += delegate { End(11); };
        menu.Items.Add("查看最近一次截图", null, delegate { if (picture != null && picture.Image != null) Show(); });
        menu.Items.Add("停止本次连接", null, delegate { End(11); });
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        };
    }
    private void EnsureUi()
    {
        if (uiBuilt) return;
        uiBuilt = true;
        picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
        var stop = new Button { Text = "停止本次连接", BackColor = Color.White, Dock = DockStyle.Bottom, Height = 36 };
        stop.Click += delegate { End(11); };
        Controls.Add(picture);
        Controls.Add(stop);
    }
    private void DisposeImage()
    {
        if (picture == null) return;
        var old = picture.Image;
        picture.Image = null;
        if (old != null) old.Dispose();
        previous = null;
    }
    private void End(int code)
    {
        quitting = true;
        status = code;
        DisposeImage();
        tray.Visible = false;
        Close();
        Application.ExitThread();
    }
    private void Receive(string line)
    {
        if (line == "clear" || line.StartsWith("image "))
        {
            DisposeImage();
            if (line == "clear") { Hide(); return; }
            EnsureUi();
            using (var source = new MemoryStream(Convert.FromBase64String(line.Substring(6))))
            using (var frame = Image.FromStream(source)) picture.Image = new Bitmap(frame);
            Show();
            return;
        }
        if (picture == null || picture.Image == null) return;
        var parts = line.Split(' ');
        if (parts.Length != 3) return;
        var x = int.Parse(parts[1]);
        var y = int.Parse(parts[2]);
        if (parts[0] == "ratio") { x = x * picture.Image.Width / 1000; y = y * picture.Image.Height / 1000; }
        if (x < 0 || y < 0 || x >= picture.Image.Width || y >= picture.Image.Height) return;
        var point = new Point(x,y);
        using (var g = Graphics.FromImage(picture.Image))
        using (var pen = new Pen(Color.DeepSkyBlue, 3)) {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (previous.HasValue) g.DrawLine(pen, previous.Value, point);
            g.FillEllipse(Brushes.White,x-7,y-7,14,14);
            g.DrawEllipse(pen,x-7,y-7,14,14);
            g.FillEllipse(Brushes.DarkBlue,x-3,y-3,6,6);
        }
        previous = point;
        picture.Invalidate();
    }
    [STAThread]
    private static int Main()
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        using (var form = new Preview())
        {
            var handle = form.Handle;
            Task.Run(delegate {
                try {
                    using (var input = new StreamReader(Console.OpenStandardInput())) {
                        string line;
                        while ((line = input.ReadLine()) != null) {
                            string message = line;
                            form.Invoke(new Action(delegate { form.Receive(message); }));
                        }
                    }
                } finally {
                    if (!form.IsDisposed) form.BeginInvoke(new Action(delegate { form.End(0); }));
                }
            });
            Application.Run();
            form.DisposeImage();
            form.tray.Dispose();
            form.menu.Dispose();
            return form.status;
        }
    }
}
