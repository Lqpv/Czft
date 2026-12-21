// Czft.exe: puts a car model (glb, gltf, obj, or a Grand Theft Auto V car: yft, dlc.rpf) into the game in the place of
// one of its cars. Drop the model on the window: Czft measures it, ranks the game's cars by how close they are in
// size, shows it fitted on the one picked, and converts it to that car's _hi.zft (and puts it in the game's
// mods\carloader). The work is done by Engine.cs, in a second copy of this program (Czft.exe --engine ...): no
// Blender, no Python, nothing else to install.
//
// Updates itself from the GitHub releases (https://github.com/Lqpv/Czft/releases): downloads the release zip,
// checks it against the SHA-256 GitHub gives for it, and puts its files over these ones (data\ is kept).
//
// One borderless window, painted by hand. Built with the C# compiler that comes with Windows (.NET Framework 4.x):
// see build.cmd. Copyright (c) 2026 Lqpv, see LICENSE.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Czft")]
[assembly: AssemblyProduct("Czft")]
[assembly: AssemblyCompany("Lqpv")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Lqpv")]
[assembly: AssemblyDescription("Czft: car models (glb, obj, GTA V) into the game (any runner of the larp family). By Lqpv")]
[assembly: AssemblyVersion(Czft.App.AppVersion + ".0")]
[assembly: AssemblyFileVersion(Czft.App.AppVersion + ".0")]

namespace Czft
{
    class Release
    {
        public string Tag, ZipUrl, ZipName, ZipSha256;
        public System.Version Version;
    }

    class Hot
    {
        public string Id;
        public RectangleF Rect;
        public Action Do;
    }

    // The entry is in a class of its own, with no fields, so the two switches are set before anything touches a path:
    // without them .NET Framework refuses any path over 260 characters, and a car mod unpacked into a folder with its
    // full download name easily gets there ("the file does not exist" on a file that does).
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            try { LongPaths(); } catch { }
            App.Start(args);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void LongPaths()
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        }
    }

    class App : Form
    {
        public const string AppVersion = "1.6.0";
        const string Repo = "Lqpv/Czft";
        const string Name_ = "Czft";
        const float W = 1000, H = 640;

        static readonly string AppDir = Path.GetDirectoryName(Application.ExecutablePath);
        static string DataDir = Path.Combine(AppDir, "data");
        static string SettingsFile { get { return Path.Combine(DataDir, "settings.json"); } }

        // settings
        string game = "", bin = "";
        bool install = true;
        bool archive;                       // the second way of installing: inside the game's own levels.rpf (Install.cs)
        int show;                           // the picture: 0 the new body on the game car, 1 the whole game car as it is, 2 what stays of it
        bool noModel;                       // the picture without the new body: what stays of the game car alone
        bool tools;                         // the hand settings show under the picture in place of the check
        int[] hitBy = new int[4];           // the user's own changes to the collision shape, cm: front, rear, width, height
        HashSet<string> drops = new HashSet<string>();     // groups of the game car's pieces the user took out
        int dropPage;
        bool big;                           // the picture over the whole page
        int grip = -1, gripFrom;            // the collision shape's handle the mouse holds (front, rear, width, height), and its value at the grab
        PointF gripAt, gripWay;             // where the mouse took it, and a metre of its way in the picture
        int[] hitShown = new int[4];        // the values the collision picture on screen was made with
        bool hitWaits;                      // a newer value waits for the engine to be free
        Point downAt;                       // where the button went down in the picture: a press without moving is a click
        PointF[] gripDots = new PointF[4];  // the handles in the window, as last drawn
        int hitMode;                        // the collision shape in the picture: 0 not, 1 over the body, 2 alone
        int engineDrop;                     // the user's own change to the engine's height, cm down (Bay.cs); per model
        bool asNew;                         // as a car of its own beside the game's, replacing none (NewCar.cs)

        // what is on screen
        string model, work, status = "", hover;
        string measures = "";
        readonly List<Dictionary<string, object>> cars = new List<Dictionary<string, object>>();
        int selected = -1, scroll;
        int page;                           // 0 the conversion, 1 the installed cars, 2 about the ManualVI mod
        class Inst { public string Key, Car, Info; public Dictionary<string, string> Made; }      // Key: "L:<car>" files in mods\carloader, "A:<car>" inside the game's file
        readonly List<Inst> installed = new List<Inst>();
        bool instLoaded;
        int instScroll;
        string instNote = "";               // what the page of installed cars last did
        string find = "";                   // what was typed to search the car list
        bool flip;
        string editOver, editTitle;            // the new car being made again (its folder, its name), or null
        bool keepFrame;                        // the next picture keeps this one's camera: only the model's size changed
        int sizePct = 100, sizeRan = 100;      // the model's size against its file's, and the size the picture shows
        // the preview: a scene the window draws itself and the mouse turns, and what the check said of this car
        Scene scene;
        Bitmap view;
        bool viewDirty, viewFine = true, dragging;
        Point dragAt;
        RectangleF viewRect;
        readonly List<PointF[]> boxLines = new List<PointF[]>();
        string grade = "", verdict = "", sizeLevel = "good";
        readonly List<string[]> notes = new List<string[]>();          // level, text, what it is about
        string lastFile;

        Release latest;
        bool busy;
        int percent = -1;
        float scale = 1, spin;
        readonly List<Hot> hots = new List<Hot>();
        readonly Timer anim = new Timer { Interval = 30 };
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        internal static void Start(string[] args)
        {
            if (args.Length > 0 && args[0] == "--engine")
            {
                Environment.ExitCode = Engine.Run(args.Skip(1).ToArray());
                return;
            }
            try { SetProcessDPIAware(); } catch { }
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var app = new App(args.Contains("--updated"));
            string file = args.FirstOrDefault(a => !a.StartsWith("--") && File.Exists(Engine.Long(a)));
            if (file != null) app.Shown += delegate { app.Open(file); };
            Application.Run(app);
        }

        App(bool updated)
        {
            CleanOldExe();
            CleanOldEngine();
            PickDataDir();
            ReadSettings();

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            Text = Name_ + " " + AppVersion + " - By Lqpv";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            ClientSize = new Size((int)(W * scale), (int)(H * scale));
            anim.Tick += delegate { spin = (spin + 0.012f) % 1f; Invalidate(); };

            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e) { if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && !busy) Open(files[0]);
            };

            status = updated ? string.Format("تحدّث البرنامج إلى v{0}", AppVersion) : Missing() ?? "اسحب ملف الموتر على النافذة، أو اضغط على المربع وتختاره";
            Shown += delegate { CheckForUpdates(false); if (updated) ShowHelp(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x20000 | 0x80000; // minimize box, system menu: the taskbar button can minimize and restore
                cp.ClassStyle |= 0x20000;      // drop shadow
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { } // rounded corners (Windows 11)
        }

        // ---- Drawing helpers (logical 1000x640 units, mirrored: the window reads right to left) -----------------
        static Color A(int a, int r, int g, int b) { return Color.FromArgb(a, r, g, b); }
        // the sunset's two ends (Theme.cs): every gradient of the window runs between them
        static readonly Color Violet = Theme.Accent2, Pink = Theme.Pink;
        static readonly Color Amber = Color.FromArgb(255, 180, 70);

        Font F(float px, bool bold)
        {
            string key = px + (bold ? "b" : "");
            Font f;
            if (!fonts.TryGetValue(key, out f)) fonts[key] = f = Theme.Make(px, bold ? 1 : 0);
            return f;
        }

        static RectangleF M(float x, float y, float w, float h) { return new RectangleF(W - x - w, y, w, h); }

        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        static void Grad(Graphics g, RectangleF r, float rad, Color a, Color b, float angle)
        {
            using (var p = Round(r, rad)) using (var br = new LinearGradientBrush(r, a, b, angle)) g.FillPath(br, p);
        }

        static void Border(Graphics g, RectangleF r, float rad, Color c, float width = 1f, bool dashed = false)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, width))
            {
                if (dashed) pen.DashPattern = new[] { 5f, 4f };
                g.DrawPath(pen, p);
            }
        }

        // align: 0 start (right), 1 centre, 2 end (left). ltr: text that runs left to right (names, paths).
        static void Txt(Graphics g, string text, Font f, Color c, RectangleF r, int align = 0, bool wrap = false, bool ltr = false)
        {
            using (var sf = new StringFormat())
            using (var b = new SolidBrush(c))
            {
                if (!ltr) sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                int a = align;
                if (ltr && a != 1) a = 2 - a;
                sf.Alignment = a == 0 ? StringAlignment.Near : a == 1 ? StringAlignment.Center : StringAlignment.Far;
                sf.LineAlignment = wrap ? StringAlignment.Near : StringAlignment.Center;
                if (!wrap) { sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip; r = new RectangleF(r.X, r.Y - 8, r.Width, r.Height + 16); }
                sf.Trimming = ltr ? StringTrimming.EllipsisPath : StringTrimming.EllipsisCharacter;
                g.DrawString(text, f, b, r, sf);
            }
        }

        void AddHot(string id, RectangleF r, Action a) { hots.Add(new Hot { Id = id, Rect = r, Do = a }); }
        bool Hov(string id) { return hover == id; }

        // The logo: a car's side on the gradient tile (also drawn for the icon by build.cmd's helper).
        public static void DrawLogo(Graphics g, RectangleF r)
        {
            using (var p = Round(r, r.Width * 0.26f))
            using (var b = new LinearGradientBrush(r, Violet, Pink, 45f))
                g.FillPath(b, p);
            float u = r.Width / 34f, x = r.X, y = r.Y;
            using (var body = new GraphicsPath())
            {
                body.AddLines(new[] {
                    new PointF(x + 5 * u, y + 22 * u), new PointF(x + 5 * u, y + 18.5f * u), new PointF(x + 8 * u, y + 16.5f * u),
                    new PointF(x + 12 * u, y + 15.5f * u), new PointF(x + 15.5f * u, y + 11.5f * u), new PointF(x + 22 * u, y + 11.5f * u),
                    new PointF(x + 25.5f * u, y + 15.5f * u), new PointF(x + 28.5f * u, y + 16.5f * u), new PointF(x + 29 * u, y + 22 * u) });
                body.CloseFigure();
                using (var wb = new SolidBrush(Color.White)) g.FillPath(wb, body);
            }
            using (var glass = new SolidBrush(Color.FromArgb(150, 110, 220))) g.FillPolygon(glass, new[] {
                new PointF(x + 14 * u, y + 15.5f * u), new PointF(x + 16.3f * u, y + 13 * u), new PointF(x + 21.3f * u, y + 13 * u), new PointF(x + 23.6f * u, y + 15.5f * u) });
            using (var tyre = new SolidBrush(Color.FromArgb(30, 22, 46)))
            using (var rim = new SolidBrush(Color.FromArgb(255, 214, 80)))
            {
                foreach (float cx in new[] { 10.5f, 23.5f })
                {
                    g.FillEllipse(tyre, x + (cx - 3.6f) * u, y + (22 - 3.6f) * u, 7.2f * u, 7.2f * u);
                    g.FillEllipse(rim, x + (cx - 1.6f) * u, y + (22 - 1.6f) * u, 3.2f * u, 3.2f * u);
                }
            }
        }

        // ---- Painting -----------------------------------------------------------------------------------------
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.ScaleTransform(scale, scale);
            hots.Clear();
            DrawBackground(g);
            if (page == 1) DrawInstalled(g);
            else if (page == 2) DrawManual(g);
            else
            {
                // the big picture takes the whole page: the rest is not drawn, so nothing under it can be pressed
                if (!(big && model != null)) { DrawModelCard(g); DrawCarList(g); DrawSwitches(g); DrawMainButton(g); }
                DrawPreview(g);
            }
            DrawTopBar(g);
            DrawFooter(g);
        }

        void DrawBackground(Graphics g)
        {
            var body = new RectangleF(0, 0, W, H);
            using (var b = new LinearGradientBrush(body, Color.Black, Color.Black, 35f))
            {
                b.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(12, 11, 20), Color.FromArgb(22, 16, 34), Color.FromArgb(58, 24, 46), Color.FromArgb(104, 44, 44) },
                    Positions = new[] { 0f, 0.45f, 0.75f, 1f }
                };
                g.FillRectangle(b, body);
            }
            using (var b = new LinearGradientBrush(body, A(225, 14, 12, 22), A(120, 14, 12, 22), 180f)) g.FillRectangle(b, body);
        }

        void DrawTopBar(Graphics g)
        {
            using (var b = new SolidBrush(A(170, 12, 11, 18))) g.FillRectangle(b, 0, 0, W, 60);
            DrawLogo(g, M(20, 13, 34, 34));
            Txt(g, Name_, F(21, true), Color.White, M(62, 10, 64, 40), 0, false, true);
            Txt(g, "By Lqpv", F(13, false), A(170, 255, 255, 255), M(126, 12, 80, 40), 0, false, true);

            // the two pages
            if (!instLoaded) LoadInstalled();
            Tab(g, "tab0", M(212, 14, 94, 32), "تحويل موتر", page == 0, () => { page = 0; });
            Tab(g, "tab1", M(310, 14, 142, 32), installed.Count > 0 ? "سياراتي المركّبة  " + installed.Count : "سياراتي المركّبة", page == 1,
                () => { if (!busy) { page = 1; instScroll = 0; instNote = ""; LoadInstalled(); } });
            Tab(g, "tab2", M(456, 14, 92, 32), "مود مانويل", page == 2, () => { if (!busy) page = 2; });
            Tab(g, "help", M(552, 14, 110, 32), "الجديد والشرح", false, ShowHelp);

            Color dot; string pill; Action act;
            Pill(out dot, out pill, out act);
            var pr = M(668, 15, 152, 30);
            Fill(g, pr, 15, Hov("pill") ? A(190, 30, 26, 44) : A(150, 0, 0, 0));
            Border(g, pr, 15, A(act != null ? 80 : 30, 255, 255, 255));
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, pr.Right - 22, pr.Y + 11, 8, 8);
            Txt(g, pill, F(13, true), Color.White, new RectangleF(pr.X + 8, pr.Y, pr.Width - 36, pr.Height), 0);
            if (act != null) AddHot("pill", pr, act);

            var sr = M(832, 13, 34, 34);
            if (Hov("settings")) Fill(g, sr, 8, A(30, 255, 255, 255));
            DrawGear(g, sr);
            AddHot("settings", sr, ShowSettings);

            var mr = M(874, 13, 34, 34);
            if (Hov("min")) Fill(g, mr, 8, A(30, 255, 255, 255));
            using (var pen = new Pen(A(220, 255, 255, 255), 1.4f)) g.DrawLine(pen, mr.X + 11, mr.Y + 17, mr.X + 23, mr.Y + 17);
            AddHot("min", mr, () => { WindowState = FormWindowState.Minimized; });

            var cr = M(916, 13, 34, 34);
            if (Hov("close")) Fill(g, cr, 8, Color.FromArgb(196, 43, 28));
            using (var pen = new Pen(A(230, 255, 255, 255), 1.4f))
            {
                g.DrawLine(pen, cr.X + 12, cr.Y + 12, cr.X + 22, cr.Y + 22);
                g.DrawLine(pen, cr.X + 22, cr.Y + 12, cr.X + 12, cr.Y + 22);
            }
            AddHot("close", cr, Close);
        }

        void Tab(Graphics g, string id, RectangleF r, string text, bool on, Action act)
        {
            if (on) Fill(g, r, 10, A(60, 255, 255, 255));
            else if (Hov(id)) Fill(g, r, 10, A(26, 255, 255, 255));
            Txt(g, text, F(14, on), on ? Color.White : A(190, 255, 255, 255), r, 1);
            if (on) Grad(g, new RectangleF(r.X + 14, r.Bottom + 4, r.Width - 28, 3), 1.5f, Violet, Pink, 0f);
            AddHot(id, r, act);
        }

        static void DrawGear(Graphics g, RectangleF r)
        {
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            using (var pen = new Pen(A(220, 255, 255, 255), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    g.DrawLine(pen, cx + (float)Math.Cos(a) * 6.5f, cy + (float)Math.Sin(a) * 6.5f, cx + (float)Math.Cos(a) * 9.5f, cy + (float)Math.Sin(a) * 9.5f);
                }
                g.DrawEllipse(pen, cx - 6.5f, cy - 6.5f, 13, 13);
                g.DrawEllipse(pen, cx - 2.5f, cy - 2.5f, 5, 5);
            }
        }

        void DrawFooter(Graphics g)
        {
            using (var b = new SolidBrush(A(215, 9, 8, 13))) g.FillRectangle(b, 0, 612, W, 28);
            var lr = M(20, 612, 640, 28);
            var fc = Hov("bin") ? Color.White : A(150, 255, 255, 255);
            Txt(g, "مجلد اللعبة:", F(12, true), fc, M(20, 612, 84, 28), 0);
            if (bin == "") Txt(g, "ما انحدد، اضغط هنا", F(12, false), Amber, M(104, 612, 556, 28), 0);
            else Txt(g, bin, F(12, false), fc, M(104, 612, 556, 28), 0, false, true);
            AddHot("bin", lr, BrowseBin);
            var gr = M(700, 612, 280, 28);
            Txt(g, "Czft v" + AppVersion + "  ·  By Lqpv  ·  GitHub", F(12, false), Hov("github") ? Color.White : A(150, 255, 255, 255), gr, 2, false, true);
            AddHot("github", gr, () => { try { Process.Start("https://github.com/" + Repo); } catch { } });
        }

        void Step(Graphics g, float x, float y, string n, string text)
        {
            var c = M(x, y, 22, 22);
            Grad(g, c, 11, Violet, Pink, 45f);
            Txt(g, n, F(12, true), Color.White, c, 1, false, true);
            Txt(g, text, F(14, true), Color.White, M(x + 30, y - 2, 300, 26));
        }

        void DrawModelCard(Graphics g)
        {
            Step(g, 24, 72, "1", "الموتر");
            var r = M(24, 98, 344, 62);
            bool hot = Hov("model");
            Fill(g, r, 12, hot ? A(235, 36, 33, 54) : A(215, 24, 22, 36));
            Border(g, r, 12, model == null ? A(hot ? 150 : 90, 255, 255, 255) : A(hot ? 60 : 28, 255, 255, 255), 1.2f, model == null);
            if (model == null)
            {
                Txt(g, "اسحب ملف الموتر هنا، أو اضغط وتختاره", F(15, true), Color.White, M(40, 104, 312, 28), 1);
                Txt(g, "glb  ·  gltf  ·  obj  ·  yft  ·  dlc.rpf", F(12, false), A(160, 255, 255, 255), M(40, 132, 312, 22), 1, false, true);
            }
            else
            {
                Txt(g, Path.GetFileName(model), F(15, true), Color.White, M(40, 104, 312, 26), 0, false, true);
                Txt(g, hot ? "اضغط أو اسحب ملف ثاني عشان تغيّره" : measures == "" ? "..." : measures, F(12, false), hot ? A(170, 255, 255, 255) : Amber, M(40, 132, 312, 22));
            }
            AddHot("model", r, () => { if (!busy) PickModel(); });
        }

        const int Rows = 9;
        const float RowH = 27, ListTop = 196;
        static readonly Color Green = Color.FromArgb(90, 220, 120), Red = Color.FromArgb(244, 96, 96), Soft = Color.FromArgb(150, 170, 215);

        static Color LevelColour(string level) { return level == "good" ? Green : level == "warn" ? Amber : level == "bad" ? Red : Soft; }

        static void Dot(Graphics g, RectangleF r, Color c)
        {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
        }

        void DrawCarList(Graphics g)
        {
            Step(g, 24, 170, "2", "السيارة اللي يركب مكانها");
            Txt(g, find == "" ? "الأخضر أنسب  ·  اكتب للبحث" : "بحث: " + find, F(12, false), find == "" ? A(150, 255, 255, 255) : Amber, M(190, 170, 178, 22), 2, false, false);
            var box = M(24, ListTop, 344, Rows * RowH + 12);
            Fill(g, box, 12, A(215, 24, 22, 36));
            Border(g, box, 12, A(28, 255, 255, 255));
            if (cars.Count == 0)
            {
                Txt(g, model == null ? "تطلع هنا السيارات بعد ما تحط الموتر" : busy ? "أقيس الموتر..." : "-", F(13, false), A(150, 255, 255, 255), box, 1);
                return;
            }
            List<int> shown = Listed();
            if (shown.Count == 0)
            {
                Txt(g, "ما في سيارة بهالاسم (Esc يمسح البحث)", F(13, false), A(150, 255, 255, 255), box, 1);
                return;
            }
            scroll = Math.Max(0, Math.Min(scroll, shown.Count - Rows));
            for (int i = 0; i < Rows && scroll + i < shown.Count; i++)
            {
                int k = shown[scroll + i];
                var c = cars[k];
                var r = M(30, ListTop + 6 + i * RowH, 332, RowH - 2);
                string id = "car" + k;
                if (k == selected) Grad(g, r, 8, A(215, 255, 150, 80), A(215, 255, 61, 129), 0f);
                else if (Hov(id)) Fill(g, r, 8, A(30, 255, 255, 255));
                string level = c.ContainsKey("level") ? (string)c["level"] : "good", why = c.ContainsKey("why") ? (string)c["why"] : "";
                Color lc = LevelColour(level);
                var dot = M(40, r.Y + (r.Height - 9) / 2, 9, 9);
                if (k == selected) Dot(g, new RectangleF(dot.X - 2, dot.Y - 2, 13, 13), A(210, 20, 18, 28));
                Dot(g, dot, lc);
                Txt(g, (string)c["name"], F(14, k == selected), Color.White, M(58, r.Y, 136, r.Height), 0, false, true);
                string info = level == "good" ? "تناسب" : level == "warn" ? "ملاحظة: " + why : "ما تناسب: " + why;
                Txt(g, info, F(12, false), k == selected ? Color.White : level == "good" ? A(200, 90, 220, 120) : level == "warn" ? A(215, 255, 190, 70) : A(215, 244, 96, 96), M(196, r.Y, 160, r.Height), 2);
                int pick = k;
                AddHot(id, r, () => { if (!busy && pick != selected) { selected = pick; engineDrop = 0; hitBy = new int[4]; drops.Clear(); dropPage = 0; Prep(); } });
            }
            if (shown.Count > Rows)
            {
                float track = Rows * RowH, thumb = track * Rows / shown.Count, top = ListTop + 6 + (track - thumb) * scroll / (shown.Count - Rows);
                Fill(g, M(362, ListTop + 6, 3, track), 1.5f, A(25, 255, 255, 255));
                Fill(g, M(362, top, 3, thumb), 1.5f, A(120, 255, 255, 255));
            }
        }

        // The cars the list shows: all of them, or those whose name has what was typed.
        List<int> Listed()
        {
            var l = new List<int>();
            for (int i = 0; i < cars.Count; i++)
                if (find == "" || ((string)cars[i]["name"]).IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0) l.Add(i);
            return l;
        }

        // Typing searches the car list (by the key, whatever the keyboard's language); Backspace and Esc take it back.
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (page != 0 || cars.Count == 0 || e.Control || e.Alt) return;
            if (e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z) find += (char)('a' + (e.KeyCode - Keys.A));
            else if (e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9) find += (char)('0' + (e.KeyCode - Keys.D0));
            else if (e.KeyCode >= Keys.NumPad0 && e.KeyCode <= Keys.NumPad9) find += (char)('0' + (e.KeyCode - Keys.NumPad0));
            else if (e.KeyCode == Keys.Back && find.Length > 0) find = find.Substring(0, find.Length - 1);
            else if (e.KeyCode == Keys.Escape && find != "") find = "";
            else return;
            if (find.Length > 20) find = find.Substring(0, 20);
            scroll = 0;
            Invalidate();
        }

        void Switch(Graphics g, string id, float y, string text, string sub, bool on, Action toggle)
        {
            var r = M(24, y, 344, 30);
            var t = M(24, y + 5, 40, 20);
            if (on) Grad(g, t, 10, Violet, Pink, 0f); else Fill(g, t, 10, A(60, 255, 255, 255));
            float kx = on ? t.X + 2 : t.Right - 18;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx, t.Y + 2, 16, 16);
            Txt(g, text, F(14, false), Hov(id) ? Color.White : A(225, 255, 255, 255), M(74, y, 160, 30));
            if (sub != null) Txt(g, sub, F(11, false), A(140, 255, 255, 255), M(234, y, 134, 30), 2);
            AddHot(id, r, toggle);
        }

        void DrawSwitches(Graphics g)
        {
            // one switch; the second way of installing (inside the game's own file) is in the settings
            Switch(g, "install", 456, "ركّبها في اللعبة على طول", archive && install && !asNew ? "داخل ملف اللعبة" : null, install, () => { if (!busy) { install = !install; if (!install) asNew = false; SaveSettings(); } });
            // a car of its own: the game's car stays as it is, and the new one is spawned by its own name
            Switch(g, "asnew", 488, "سيارة جديدة", asNew ? "ما تبدّل سيارة اللعبة" : "بدل سيارة اللعبة", asNew, () => { if (!busy) { asNew = !asNew; if (asNew) install = true; SaveSettings(); } });
        }

        // The second way is explained once, when it is turned on: it is the one that writes in the game's own file.
        void ToggleArchive()
        {
            if (busy) return;
            if (archive) { archive = false; SaveSettings(); Invalidate(); return; }
            install = true;
            archive = Ask("هالطريقة تكتب الموتر داخل ملف اللعبة levels.rpf نفسه، مكان ملفات السيارة الأصلية (نفس طريقة باكات السيارات اللي تبدّل ملفات اللعبة)، بدل ملفات mods\\carloader.\r\n\r\n"
                + "• قبل أي تغيير ينحفظ اللي بيتغيّر من ملف اللعبة في مجلد " + GameFiles.BackupDir + " جنبه، وترجّع الملف الأصلي بأي وقت من الإعدادات أو من صفحة «سياراتي المركّبة».\r\n"
                + "• ملف اللعبة يكبر من 150 إلى 700 ميقا لكل فئة سيارات تركّب فيها (مرة وحدة للفئة).\r\n"
                + "• اللعبة لازم تكون مسكّرة وقت التركيب.\r\n"
                + "• تنبيه: فيه احتمال يخرب ملف اللعبة وما تشتغل اللعبة (لانشر ما يدعم الطريقة، انقطاع وقت الكتابة، تحديث للعبة). خل عندك نسخة من ملفات اللعبة ترجع لها.\r\n"
                + "• البرنامج ما يكتب إلا بعد ما يتأكد إن لانشرك يقبل الملف المعدّل (يبي تشغيل اللعبة مرة وحدة بـ carloader.dll الجديد).\r\n"
                + "• carloader.dll يبقى في mods: هو اللي يخلّي اللعبة تقبل الملف المعدّل، وصور الموتر تجي منه.\r\n"
                + "• شكل الموتر وتضرره نفس الطريقة العادية بالضبط: اللي يتغيّر مكان الملفات بس.\r\n\r\n"
                + "تفعّلها؟", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
            if (archive)
            {
                // on only once the runner's game was seen taking the loader's switch (Engine.Ready); the engine
                // says what to do when it was not
                archive = false;
                if (!IsBinDir(bin)) BrowseBin();
                if (IsBinDir(bin)) Run(new[] { "runner", bin }, r => { archive = true; SaveSettings(); Invalidate(); });
            }
            SaveSettings();
            Invalidate();
        }

        void DrawMainButton(Graphics g)
        {
            var br = M(24, 522, 344, 52);
            bool ready = !busy && work != null && scene != null;
            if (busy) Fill(g, br, 10, A(255, 64, 62, 78));
            else if (!ready) Fill(g, br, 10, A(70, 255, 255, 255));
            else
            {
                using (var p = Round(br, 10))
                using (var b = Theme.Sun(br, 0f, Hov("main")))
                    g.FillPath(b, p);
            }
            string label = busy ? (percent >= 0 ? "يشتغل...  " + percent + "%" : "يشتغل...") : install ? (archive ? "حوّل وركّب داخل اللعبة" : "حوّل وركّب") : "حوّل";
            Txt(g, label, F(20, true), busy || !ready ? A(200, 255, 255, 255) : Theme.OnAccent, br, 1);
            if (ready) AddHot("main", br, Build);

            var track = M(24, 580, 344, 4);
            if (busy)
            {
                Fill(g, track, 2, A(40, 255, 255, 255));
                if (percent >= 0) Grad(g, M(24 + 344 * (1 - percent / 100f), 580, Math.Max(4, 344 * percent / 100f), 4), 2, Violet, Pink, 0f);
                else
                {
                    float seg = 90, pos = spin * (344 + seg) - seg, a = Math.Max(0, pos), bnd = Math.Min(344, pos + seg);
                    if (bnd > a) Fill(g, M(24 + a, 580, bnd - a, 4), 2, Color.FromArgb(120, 200, 255));
                }
            }
            else if (lastFile != null)
            {
                var or = M(24, 584, 344, 22);
                Txt(g, "افتح مكان الملف", F(12, true), Hov("open") ? Color.White : Amber, or, 1);
                AddHot("open", or, () => { try { Process.Start("explorer.exe", "/select,\"" + lastFile + "\""); } catch { } });
            }
        }

        // One small button over the picture.
        void Chip(Graphics g, string id, RectangleF r, string text, bool on, Action act)
        {
            if (on) Grad(g, r, r.Height / 2, A(235, 255, 150, 80), A(235, 255, 61, 129), 0f);
            else Fill(g, r, r.Height / 2, Hov(id) ? A(235, 60, 56, 82) : A(200, 30, 28, 44));
            Border(g, r, r.Height / 2, A(on ? 0 : 50, 255, 255, 255));
            Txt(g, text, F(12, on), Color.White, r, 1);
            AddHot(id, r, act);
        }

        // The model smaller or bigger: the number changes at once, the picture follows when the engine is free.
        void SizeBy(int by)
        {
            if (work == null || selected < 0) return;
            sizePct = Math.Max(60, Math.Min(140, sizePct + by));
            Say("الحجم " + sizePct + "% من حجم الملف");
            Invalidate();
            if (!busy && sizePct != sizeRan) ResizeModel();
        }

        // The model at its new size: the game cars are judged against it again (the one chosen stays chosen), then
        // the picture is made again.
        void ResizeModel()
        {
            if (work == null || model == null || selected < 0 || busy) return;
            string chosen = (string)cars[selected]["name"];
            Run(new[] { "probe", model, "--size", sizePct.ToString() }, r =>
            {
                keepFrame = true;
                measures = string.Format("قاعدة العجلات {0} م  ·  العرض {1} م  ·  {2} أبواب", r["wheelbase"], r["track"], r["doors"]);
                cars.Clear();
                foreach (var o in (ArrayList)r["cars"]) cars.Add((Dictionary<string, object>)o);
                selected = Math.Max(0, cars.FindIndex(c => (string)c["name"] == chosen));
                if (cars.Count == 0) selected = -1;
                Prep();
            });
        }

        // The game car's engine a centimetre lower (or higher) than the bonnets alone ask for.
        void EngineBy(int cm)
        {
            if (scene == null || scene.Bay == null || busy) return;
            int to = Math.Max((int)Math.Round(Bay.Least * 100), Math.Min((int)Math.Round(Bay.Most * 100), engineDrop + cm));
            if (to == engineDrop) return;
            engineDrop = to;
            scene.SetBay(engineDrop / 100.0);
            viewDirty = true; viewFine = true; lastFile = null;
            Say(engineDrop == 0 ? "المكينة على مكانها المحسوب" : "المكينة " + Math.Abs(engineDrop) + " سم " + (engineDrop > 0 ? "أنزل" : "أرفع") + " من المحسوب: اضغط حوّل وبتركب كذا");
            Invalidate();
        }

        static readonly Dictionary<string, string> PartNames = new Dictionary<string, string>
        {
            { "engine", "المكينة" }, { "exhaust", "الشكمان" }, { "chassis", "الشاصي" }, { "suspension", "المساعدات" }, { "axles", "المحاور" },
            { "skid", "الحماية" }, { "tank", "الخزان" }, { "cabin", "الداخلية" }, { "other", "ثانية" },
        };

        // The hand settings: the collision shape's four measures, and the game car's kept pieces to take out.
        static readonly string[] GripNames = { "قدام", "ورا", "العرض", "الارتفاع" };

        // The hand settings: done in the picture itself (the handles of the collision shape are dragged, a piece of the
        // game car is clicked); here only what was changed, and the way back.
        void DrawTools(Graphics g)
        {
            bool wide = big;
            float w = wide ? 900 : 534;
            var moved = new List<string>();
            for (int i = 0; i < 4; i++) if (hitBy[i] != 0) moved.Add(GripNames[i] + " " + (hitBy[i] > 0 ? "+" : "−") + Math.Abs(hitBy[i]) + " سم");
            Dot(g, Q(411, 461, 8, 8), Color.FromArgb(60, 220, 120));
            Txt(g, "التصادم: اسحب النقط الخضراء في الصورة" + (moved.Count == 0 ? "" : " · " + string.Join("، ", moved.ToArray())),
                F(12.5f, false), A(235, 255, 255, 255), Q(430, 454, w - 110, 22));
            if (moved.Count > 0) Chip(g, "hitreset", Q(404 + w - 96, 454, 96, 22), "رجّع التصادم", false, () => { hitBy = new int[4]; HitRun(); Invalidate(); });
            Dot(g, Q(411, 487, 8, 8), Color.FromArgb(235, 70, 70));
            Txt(g, scene.Kept.Count == 0 ? "ما بقى من سيارة اللعبة قطع تنحذف" : "قطع سيارة اللعبة: اضغط القطعة في الصورة تنحذف لحالها، أو احذف النوع كله من هنا",
                F(12.5f, false), A(235, 255, 255, 255), Q(430, 480, w - 110, 22));
            if (drops.Count > 0)
                Chip(g, "dropreset", Q(404 + w - 96, 480, 96, 22), "رجّع القطع", false, () => { drops.Clear(); scene.Hide(drops); viewDirty = true; viewFine = true; lastFile = null; Invalidate(); });
            // one switch for each kind of piece: lit when all of its pieces are out, with how many when only some are
            var kinds = scene.Kept.Select(k => k.Contains(":") ? k.Substring(0, k.IndexOf(':')) : k).Distinct().ToList();
            int perRow = wide ? 10 : 6;
            float cw = (w - (perRow - 1) * 4) / perRow;
            for (int i = 0; i < kinds.Count && i < perRow * 2; i++)
            {
                string kind = kinds[i], label;
                var mine = scene.Kept.Where(k => k == kind || k.StartsWith(kind + ":")).Distinct().ToList();
                int outNow = mine.Count(drops.Contains);
                if (!PartNames.TryGetValue(kind, out label)) label = kind;
                if (outNow > 0 && outNow < mine.Count) label += " " + outNow + "/" + mine.Count;
                Chip(g, "kind" + i, Q(404 + (i % perRow) * (cw + 4), 506 + (i / perRow) * 26, cw, 22), label, outNow == mine.Count, () =>
                {
                    if (scene == null || busy) return;
                    if (outNow == mine.Count) foreach (string k in mine) drops.Remove(k); else foreach (string k in mine) drops.Add(k);
                    scene.Hide(drops); viewDirty = true; viewFine = true; lastFile = null;
                    Say(drops.Count == 0 ? "كل قطع سيارة اللعبة باقية" : "المحذوف ما ينرسم ولا ينكتب في السيارة: اضغط حوّل وبيركب كذا");
                    Invalidate();
                });
            }
        }

        // The handles of the collision shape over the picture: one at the middle of its front, its rear, its side and
        // its top. They stand where the shape's own box is, and go with the mouse at once while the engine works.
        void DrawGrips(Graphics g, RectangleF r)
        {
            for (int i = 0; i < 4; i++) gripDots[i] = PointF.Empty;
            double[] lo, hi;
            if (!tools || scene == null || scene.Last == null || hitMode == 0 || !scene.HitBox(out lo, out hi)) return;
            double mx = (lo[0] + hi[0]) / 2, my = (lo[1] + hi[1]) / 2, mz = (lo[2] + hi[2]) / 2;
            double[][] at = { new[] { mx, hi[1], mz }, new[] { mx, lo[1], mz }, new[] { hi[0], my, mz }, new[] { mx, my, hi[2] } };
            double[][] way = { new[] { 0.0, 1, 0 }, new[] { 0.0, -1, 0 }, new[] { 1.0, 0, 0 }, new[] { 0.0, 0, 1 } };
            var state = g.Save();
            using (var clip = Round(r, 10)) g.SetClip(clip);
            for (int i = 0; i < 4; i++)
            {
                double ahead = (hitBy[i] - hitShown[i]) / 100.0;              // not in the picture yet
                PointF a, b;
                var from = new[] { at[i][0] + way[i][0] * ahead, at[i][1] + way[i][1] * ahead, at[i][2] + way[i][2] * ahead };
                if (!scene.Last.Project(from, out a) || !scene.Last.Project(new[] { from[0] + way[i][0], from[1] + way[i][1], from[2] + way[i][2] }, out b)) continue;
                var dot = new PointF(r.X + a.X / scale, r.Y + a.Y / scale);
                gripDots[i] = dot;
                if (grip < 0) gripWays[i] = new PointF((b.X - a.X) / scale, (b.Y - a.Y) / scale);
                bool held = grip == i, over = hover == "grip" + i;
                float rad = held || over ? 9 : 7;
                using (var halo = new SolidBrush(Color.FromArgb(held ? 120 : 70, 60, 220, 120))) g.FillEllipse(halo, dot.X - rad - 4, dot.Y - rad - 4, (rad + 4) * 2, (rad + 4) * 2);
                using (var fill = new SolidBrush(Color.FromArgb(255, 60, 220, 120))) g.FillEllipse(fill, dot.X - rad, dot.Y - rad, rad * 2, rad * 2);
                using (var pen = new Pen(Color.White, 1.6f)) g.DrawEllipse(pen, dot.X - rad, dot.Y - rad, rad * 2, rad * 2);
                string label = GripNames[i] + (hitBy[i] == 0 ? "" : " " + (hitBy[i] > 0 ? "+" : "−") + Math.Abs(hitBy[i]));
                var box = new RectangleF(dot.X - 50, dot.Y - rad - 24, 100, 18);
                Txt(g, label, F(10.5f, true), Color.Black, new RectangleF(box.X + 1, box.Y + 1, box.Width, box.Height), 1);
                Txt(g, label, F(10.5f, true), Color.White, box, 1);
            }
            g.Restore(state);
        }
        PointF[] gripWays = new PointF[4];      // a metre of each handle's way, in the window

        int GripAt(Point p)
        {
            if (!tools || scene == null) return -1;
            float x = p.X / scale, y = p.Y / scale;
            for (int i = 0; i < 4; i++)
                if (gripDots[i] != PointF.Empty && Math.Abs(gripDots[i].X - x) <= 13 && Math.Abs(gripDots[i].Y - y) <= 13) return i;
            return -1;
        }

        // The collision shape with the user's own values: its picture is made again, and once more if the values
        // moved on while the engine was at it.
        void HitRun()
        {
            if (scene == null || work == null) return;
            lastFile = null;
            if (busy) { hitWaits = true; return; }
            hitWaits = false;
            Scene now = scene; int[] sent = (int[])hitBy.Clone();
            Run(new[] { "hit", work, "--collide", string.Join(",", sent) }, r =>
            {
                string file = r.ContainsKey("collide") ? (string)r["collide"] : "";
                if (file == "" || scene != now) return;
                try { now.Hit = Solid.Load(file); } catch { return; }
                hitShown = sent;
                if (hitMode == 0) hitMode = 1;
                now.HitMode = hitMode; viewDirty = true; viewFine = grip < 0;
                if (hitWaits || !sent.SequenceEqual(hitBy)) { hitWaits = false; BeginInvoke(new Action(HitRun)); }
                else Say("التصادم تعدّل: اضغط حوّل وبيركب كذا");
            });
        }

        // One group of the game car's kept pieces out of the car, or back in it.
        void DropPart(string key)
        {
            if (scene == null || busy) return;
            if (!drops.Remove(key)) drops.Add(key);
            scene.Hide(drops);
            viewDirty = true; viewFine = true; lastFile = null;
            Say(drops.Count == 0 ? "كل قطع سيارة اللعبة باقية" : "المحذوف ما ينرسم ولا ينكتب في السيارة: اضغط حوّل وبيركب كذا");
            Invalidate();
        }

        void Look(double yaw, double pitch)
        {
            if (scene == null) return;
            scene.Yaw = yaw; scene.Pitch = pitch; viewDirty = true; viewFine = true;
        }

        bool Looks(double yaw, double pitch) { return scene != null && Math.Abs(scene.Yaw - yaw) < 0.5 && Math.Abs(scene.Pitch - pitch) < 0.5; }

        // A place in or under the picture: in the big picture those rows sit lower and start further right.
        float qx, qy;
        RectangleF Q(float x, float y, float w, float h) { return M(x + qx, y + (y >= 380 ? qy : 0), w, h); }

        void DrawPreview(Graphics g)
        {
            bool wide = big && model != null;
            float dx = wide ? 24 - 404 : 0, dy = wide ? 40 : 0;      // the rows under the picture move with its bottom edge
            var card = wide ? M(12, 66, 976, 540) : M(392, 74, 584, 530);
            Fill(g, card, 16, A(240, 18, 16, 28));
            Border(g, card, 16, A(34, 255, 255, 255));
            if (model == null) { viewRect = RectangleF.Empty; DrawHero(g, card); return; }

            // the picture: the car as it will be, turned with the mouse
            var r = wide ? M(24, 76, 952, 380) : M(404, 86, 560, 330);
            viewRect = r; qx = dx; qy = dy;
            Fill(g, r, 10, Scene.Back);
            if (scene == null)
                Txt(g, busy ? "أجهز المعاينة..." : "-", F(14, false), A(170, 255, 255, 255), r, 1);
            else
            {
                int pw = Math.Max(16, (int)(r.Width * scale)), ph = Math.Max(16, (int)(r.Height * scale));
                if (view == null || viewDirty || view.Width != pw || view.Height != ph)
                {
                    boxLines.Clear();
                    Bitmap old = view;
                    try { view = scene.Render(pw, ph, viewFine, sizeLevel != "good" ? boxLines : null); } catch { view = null; }
                    if (old != null) old.Dispose();
                    viewDirty = false;
                }
                var state = g.Save();
                using (var p = Round(r, 10)) g.SetClip(p);
                if (view != null) g.DrawImage(view, r);
                if (boxLines.Count > 0)
                    using (var pen = new Pen(Color.FromArgb(230, LevelColour(sizeLevel)), 1.3f) { DashPattern = new[] { 5f, 4f } })
                        foreach (var l in boxLines)
                            g.DrawLine(pen, r.X + l[0].X / scale, r.Y + l[0].Y / scale, r.X + l[1].X / scale, r.Y + l[1].Y / scale);
                g.Restore(state);
                Txt(g, tools ? "اسحب النقط تعدّل التصادم · اضغط قطعة من سيارة اللعبة تنحذف" : "اسحب الصورة بالماوس وتدور", F(11, false), A(tools ? 220 : 130, 255, 255, 255), Q(416, 90, 330, 20));
                Chip(g, "big", new RectangleF(r.X + 10, r.Y + 8, 74, 24), wide ? "صغّر" : "كبّر", wide, () => { big = !big; viewDirty = true; viewFine = true; Invalidate(); });
                DrawGrips(g, r);
                if (wide) Chip(g, "main2", M(786, 460, 190, 30), busy ? (percent >= 0 ? "يشتغل...  " + percent + "%" : "يشتغل...") : "حوّل", true, () => { if (!busy && work != null && scene != null) Build(); });
                if (boxLines.Count > 0 && selected >= 0)
                    Txt(g, "الخط المنقط: حدود صدام " + cars[selected]["name"], F(11, false), Color.FromArgb(230, LevelColour(sizeLevel)), Q(654, 90, 300, 20), 2);
                string[] names = { "زاوية", "جنب", "قدام", "ورا", "فوق" };
                double[][] looks = { new[] { 45.0, 20 }, new[] { 0.0, 4 }, new[] { 90.0, 6 }, new[] { -90.0, 6 }, new[] { 0.0, 84 } };
                for (int i = 0; i < names.Length; i++)
                {
                    double yaw = looks[i][0], pitch = looks[i][1];
                    Chip(g, "look" + i, Q(404 + i * 60, 422, 54, 26), names[i], Looks(yaw, pitch), () => Look(yaw, pitch));
                }
                if (scene.Bay != null)
                {
                    // the game car's engine: lower or higher, seen at once in the picture
                    Chip(g, "engdown", Q(710, 422, 24, 26), "▼", false, () => EngineBy(1));
                    Txt(g, engineDrop == 0 ? "المكينة" : "المكينة " + (engineDrop > 0 ? "-" : "+") + Math.Abs(engineDrop), F(11, false), A(engineDrop == 0 ? 150 : 235, 255, 255, 255), Q(736, 422, 66, 26), 1);
                    Chip(g, "engup", Q(804, 422, 24, 26), "▲", false, () => EngineBy(-1));
                }
                if (scene.Hit.Count > 0)
                {
                    // the collision shape: over the body (green the body's, blue the doors' and bumpers'), then alone
                    string[] hitNames = { "التصادم", "التصادم: مع الموتر", "التصادم: لحاله" };
                    Chip(g, "hit", Q(412, 382, 128, 26), hitNames[hitMode], hitMode != 0, () =>
                    {
                        hitMode = (hitMode + 1) % 3; scene.HitMode = hitMode; viewDirty = true; viewFine = true;
                        Say(hitMode == 0 ? "" : "الأخضر: اللي يوقف السيارات والجدران والشجر. الأزرق: الأبواب والكبوت والصدام");
                        Invalidate();
                    });
                }
                // the model's size: some are drawn bigger than the real car
                Chip(g, "sizedown", Q(682, 382, 22, 26), "▼", false, () => SizeBy(-2));
                Txt(g, "الحجم " + sizePct + "%", F(11, false), A(sizePct == 100 ? 150 : 235, 255, 255, 255), Q(706, 382, 90, 26), 1);
                Chip(g, "sizeup", Q(798, 382, 22, 26), "▲", false, () => SizeBy(2));
                string[] showNames = { "الموتر على السيارة", "سيارة اللعبة كاملة", "اللي بقى منها" };
                Chip(g, "nomodel", Q(546, 382, 130, 26), showNames[show], show != 0, () =>
                {
                    show = (show + 1) % 3; noModel = show == 2;
                    scene.NoModel = noModel; scene.Whole = show == 1; viewDirty = true; viewFine = true;
                    Say(show == 1 ? "سيارة اللعبة بكل قطعها قبل ما يركب عليها الموتر" : show == 2 ? "هذا اللي يبقى من سيارة اللعبة تحت الموتر: احذف منه من «تعديل يدوي»" : "");
                    Invalidate();
                });
                Chip(g, "tools", Q(826, 382, 130, 26), "تعديل يدوي", tools, () =>
                {
                    tools = !tools; scene.Edit = tools;
                    if (tools && hitMode == 0 && scene.Hit.Count > 0) { hitMode = 1; scene.HitMode = 1; }
                    viewDirty = true; viewFine = true; Invalidate();
                });
                Chip(g, "flip", Q(834, 422, 130, 26), "اقلب الأمام والخلف", flip, () => { if (!busy) { flip = !flip; if (work != null && selected >= 0) Prep(); } });
            }

            // the check: one verdict, then what to know; or the hand settings in its place
            if (tools && scene != null) DrawTools(g);
            else if (verdict != "")
            {
                Color vc = LevelColour(grade);
                Dot(g, Q(408, 461, 14, 14), vc);
                Txt(g, verdict, F(16, true), vc, Q(430, 454, 534, 28));
                // four lines: when there is more to say, the last one names the rest
                var lines = notes.Count <= 4 ? notes : notes.Take(3).Concat(new[] { new[] { "info",
                    "وملاحظات ثانية على: " + string.Join("، ", notes.Skip(3).Where(n => n[0] != "good").Select(n => n[2]).Distinct().ToArray()) } }).ToList();
                for (int i = 0; i < lines.Count; i++)
                {
                    float y = 484 + i * 21;
                    if (wide && i > 0) break;                                   // the big picture leaves room for one
                    Dot(g, Q(411, y + 7, 8, 8), LevelColour(lines[i][0]));
                    Txt(g, lines[i][1], F(12.5f, false), A(lines[i][0] == "good" ? 170 : 235, 255, 255, 255), Q(430, y, wide ? 900 : 534, 21));
                }
            }
            else if (scene == null && !busy)
                Txt(g, "اختر سيارة من القائمة", F(13, false), A(150, 255, 255, 255), Q(404, 454, 560, 28), 1);
            Txt(g, status, F(13, false), A(225, 255, 255, 255), wide ? M(24, 578, 952, 24) : M(404, 572, 560, 26), 1);
        }

        static void DrawImage(Graphics g, Image img, RectangleF r)
        {
            Fill(g, r, 10, A(255, 51, 51, 51));
            if (img == null) return;
            float s = Math.Min(r.Width / img.Width, r.Height / img.Height);
            float w = img.Width * s, h = img.Height * s;
            var state = g.Save();
            using (var p = Round(r, 10)) g.SetClip(p);
            g.DrawImage(img, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            g.Restore(state);
        }

        // The preview card before a model is in: the name, what it does, and the three steps.
        void DrawHero(Graphics g, RectangleF card)
        {
            var tr = new RectangleF(card.X + 24, card.Y + 34, card.Width - 48, 96);
            using (var path = new GraphicsPath())
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var b = new LinearGradientBrush(tr, Theme.Accent2, Theme.Pink, 0f))
            {
                path.AddString(Name_, Theme.Title, (int)FontStyle.Bold, 84, tr, sf);
                using (var shadow = (GraphicsPath)path.Clone())
                {
                    shadow.Transform(new Matrix(1, 0, 0, 1, 0, 3));
                    using (var sb = new SolidBrush(A(90, 0, 0, 0))) g.FillPath(sb, shadow);
                }
                g.FillPath(b, path);
            }
            Txt(g, "حوّل أي موتر إلى سيارة في اللعبة، بدون برامج ثانية", F(18, false), A(235, 255, 255, 255), new RectangleF(card.X, card.Y + 132, card.Width, 30), 1);
            Txt(g, "By Lqpv", F(13, false), A(150, 255, 255, 255), new RectangleF(card.X, card.Y + 162, card.Width, 22), 1, false, true);

            string[][] steps = {
                new[] { "اسحب ملف الموتر", "glb أو obj أو سيارة قراند 5 (yft / dlc.rpf)" },
                new[] { "اختر سيارة من اللعبة", "الموتر يركب مكانها. الأخضر في القائمة أنسب لمقاسه" },
                new[] { "اضغط حوّل وركّب", "يحط الموتر في اللعبة مكان السيارة اللي اخترتها" } };
            for (int i = 0; i < 3; i++)
            {
                float y = card.Y + 214 + i * 76;
                var r = new RectangleF(card.X + 60, y, card.Width - 120, 64);
                Fill(g, r, 12, A(150, 30, 28, 44));
                Border(g, r, 12, A(26, 255, 255, 255));
                var n = new RectangleF(r.Right - 52, y + 14, 36, 36);
                Grad(g, n, 18, Violet, Pink, 45f);
                Txt(g, (i + 1).ToString(), F(17, true), Color.White, n, 1, false, true);
                Txt(g, steps[i][0], F(16, true), Color.White, new RectangleF(r.X + 16, y + 8, r.Width - 84, 26));
                Txt(g, steps[i][1], F(13, false), A(170, 255, 255, 255), new RectangleF(r.X + 16, y + 32, r.Width - 84, 24));
            }
            Txt(g, status, F(14, false), A(235, 255, 255, 255), new RectangleF(card.X + 20, card.Bottom - 40, card.Width - 40, 28), 1);
        }

        // The pill in the top bar: where things stand, and an action when there is one (the update).
        void Pill(out Color dot, out string text, out Action act)
        {
            act = null;
            if (busy) { dot = Color.FromArgb(120, 200, 255); text = "يشتغل"; }
            else if (latest != null && latest.Version > ParseVersion(AppVersion) && latest.ZipUrl != null)
            {
                dot = Color.FromArgb(255, 190, 70); text = "حدّث إلى " + latest.Tag; act = UpdateApp;
            }
            else if (Missing() != null) { dot = Color.FromArgb(240, 90, 90); text = "ناقص إعداد"; act = ShowSettings; }
            else { dot = Color.FromArgb(90, 220, 120); text = "جاهز"; }
        }

        // ---- Mouse --------------------------------------------------------------------------------------------
        Hot HotAt(Point p)
        {
            var q = new PointF(p.X / scale, p.Y / scale);
            for (int i = hots.Count - 1; i >= 0; i--) if (hots[i].Rect.Contains(q)) return hots[i];
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (grip >= 0 && scene != null)
            {
                float mx = e.X / scale - gripAt.X, my = e.Y / scale - gripAt.Y, len = gripWay.X * gripWay.X + gripWay.Y * gripWay.Y;
                int to = len < 1 ? gripFrom : Math.Max(-60, Math.Min(60, gripFrom + (int)Math.Round((mx * gripWay.X + my * gripWay.Y) / len * 100)));
                if (to != hitBy[grip]) { hitBy[grip] = to; HitRun(); Invalidate(); }
                return;
            }
            if (dragging && scene != null)
            {
                scene.Yaw -= (e.X - dragAt.X) * 0.45 / scale;
                scene.Pitch = Math.Max(-4, Math.Min(86, scene.Pitch + (e.Y - dragAt.Y) * 0.35 / scale));
                dragAt = e.Location;
                viewDirty = true; viewFine = false;
                Invalidate();
                return;
            }
            var h = HotAt(e.Location);
            int over = h == null && page == 0 ? GripAt(e.Location) : -1;
            string id = h != null ? h.Id : over >= 0 ? "grip" + over : null;
            Cursor = h == null && over < 0 ? Cursors.Default : Cursors.Hand;
            if (id != hover) { hover = id; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != null) { hover = null; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var h = HotAt(e.Location);
            if (h != null) { h.Do(); Invalidate(); return; }
            if (page == 0 && scene != null && viewRect.Contains(new PointF(e.X / scale, e.Y / scale)))
            {
                int g = GripAt(e.Location);
                if (g >= 0) { grip = g; gripFrom = hitBy[g]; gripAt = new PointF(e.X / scale, e.Y / scale); gripWay = gripWays[g]; Capture = true; return; }
                dragging = true; dragAt = e.Location; downAt = e.Location; Capture = true; return;
            }
            if (e.Y < 60 * scale) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } // drag by the top bar
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (grip >= 0) { grip = -1; Capture = false; viewDirty = true; viewFine = true; Invalidate(); return; }
            if (!dragging) return;
            dragging = false; Capture = false;
            if (tools && scene != null && Math.Abs(e.X - downAt.X) < 4 && Math.Abs(e.Y - downAt.Y) < 4)
            {
                // a click, not a turn: the piece of the game car under it goes out, or comes back
                int k = scene.Pick(e.X - viewRect.X * scale, e.Y - viewRect.Y * scale);
                if (k >= 0 && k < scene.Kept.Count) DropPart(scene.Kept[k]);
            }
            viewDirty = true; viewFine = true;         // the sharp picture, once the turning stops
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (page == 1)
            {
                instScroll = Math.Max(0, Math.Min(Math.Max(0, installed.Count - InstRows), instScroll - Math.Sign(e.Delta)));
                Invalidate();
                return;
            }
            int count = Listed().Count;
            if (count <= Rows) return;
            scroll = Math.Max(0, Math.Min(count - Rows, scroll - Math.Sign(e.Delta)));
            Invalidate();
        }

        void Say(string text)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Say), text); return; }
            status = text;
            Invalidate();
        }

        void SetBusy(bool on)
        {
            if (InvokeRequired) { BeginInvoke(new Action<bool>(SetBusy), on); return; }
            busy = on;
            if (on) percent = -1;
            anim.Enabled = on;
            UseWaitCursor = on;
            Invalidate();
        }

        DialogResult Ask(string text, MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
        {
            return MessageBox.Show(this, text, Name_, buttons, icon, MessageBoxDefaultButton.Button1, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        }

        // ---- Settings -----------------------------------------------------------------------------------------
        // data\ beside the program; when that folder cannot be written, %LOCALAPPDATA%\Czft.
        static void PickDataDir()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                string probe = Path.Combine(DataDir, ".write");
                File.WriteAllText(probe, "");
                File.Delete(probe);
            }
            catch
            {
                DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Czft");
                Directory.CreateDirectory(DataDir);
            }
        }

        static string Get(Dictionary<string, object> s, string k)
        {
            object v;
            return s != null && s.TryGetValue(k, out v) && v is string ? (string)v : "";
        }

        void ReadSettings()
        {
            Dictionary<string, object> s = null;
            try { if (File.Exists(SettingsFile)) s = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(SettingsFile, Encoding.UTF8)); }
            catch { }
            game = Get(s, "game"); bin = Get(s, "bin");
            object inst;
            if (s != null && s.TryGetValue("install", out inst) && inst is bool) install = (bool)inst;
            if (s != null && s.TryGetValue("archive", out inst) && inst is bool) archive = (bool)inst;
            if (s != null && s.TryGetValue("new", out inst) && inst is bool) asNew = (bool)inst && install;
            bool changed = false;
            if (!IsGameDir(game)) { game = FindGameDir(); changed |= game != ""; }
            if (!IsBinDir(bin)) { bin = FindBinDir(); changed |= bin != ""; }
            if (changed) SaveSettings();
        }

        void SaveSettings()
        {
            var s = new Dictionary<string, object>();
            s["game"] = game; s["bin"] = bin; s["install"] = install; s["archive"] = archive; s["new"] = asNew;
            try { File.WriteAllText(SettingsFile, json.Serialize(s), new UTF8Encoding(false)); } catch { }
        }

        // What is missing before a model can go in, or null.
        string Missing()
        {
            if (!IsGameDir(game)) return "حدد مجلد ملفات اللعبة (فيه levels.rpf) من الإعدادات (الترس فوق)";
            return null;
        }

        static bool IsGameDir(string d)
        {
            return !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "levels.rpf")) && File.Exists(Path.Combine(d, "game_scarlett_master.exe"));
        }

        // The runner's folder (Runners.cs): one with a runner's program in it or in its "bin", whatever the
        // runner is called; one picked by hand also counts with any program, as long as it has a mods folder.
        static bool IsBinDir(string d) { return Runners.ModsDirs(d, "carloader.dll", true).Count > 0; }

        // Folders near the program, then near the larp folder ManualVI knows (its settings.txt), two levels down.
        static IEnumerable<string> NearDirs()
        {
            var starts = new List<string>();
            var up = new DirectoryInfo(AppDir);
            for (int i = 0; i < 3 && up != null; i++, up = up.Parent) starts.Add(up.FullName);
            try
            {
                var mv = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"ManualVI\settings.txt");
                if (File.Exists(mv))
                    foreach (var line in File.ReadAllLines(mv, Encoding.UTF8))
                        if (line.StartsWith("LarpDir=") && Directory.Exists(line.Substring(8)))
                        {
                            starts.Insert(0, line.Substring(8));
                            var p = Directory.GetParent(line.Substring(8));
                            if (p != null) starts.Insert(1, p.FullName);
                            if (p != null && p.Parent != null) starts.Insert(2, p.Parent.FullName);
                        }
            }
            catch { }
            foreach (var s in starts)
            {
                yield return s;
                string[] subs;
                try { subs = Directory.GetDirectories(s); } catch { continue; }
                foreach (var a in subs)
                {
                    yield return a;
                    string[] subs2;
                    try { subs2 = Directory.GetDirectories(a); } catch { continue; }
                    foreach (var b in subs2) yield return b;
                }
            }
        }

        static string FindGameDir() { return NearDirs().FirstOrDefault(IsGameDir) ?? ""; }
        static string FindBinDir() { return NearDirs().Select(Runners.Here).FirstOrDefault(d => d != null) ?? ""; }

        void BrowseBin()
        {
            if (busy) return;
            using (var d = new FolderBrowserDialog { Description = "اختار مجلد اللانشر اللي تشغّل منه اللعبة (أي لانشر: المجلد اللي فيه برنامجه أو فيه مجلد mods)" })
            {
                if (IsBinDir(bin)) d.SelectedPath = bin;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string dir = d.SelectedPath;
                if (!IsBinDir(dir)) { Ask("ما لقيت لانشر للعبة ولا مجلد mods في هالمجلد"); return; }
                bin = dir;
                SaveSettings();
            }
        }

        // What changed in this version and the ways of installing, in a few lines: the button of the top bar, and
        // once by itself after an update.
        static readonly string[] News = {
            "«سيارة جديدة»: موترك ينضاف كسيارة مستقلة باسمها، وسيارة اللعبة تبقى مثل ما هي.",
            "قائمة داخل اللعبة (F4) تطلّع منها سياراتك الجديدة بأسمائها.",
            "المعاينة: تشوف سيارة اللعبة قبل وبعد، وتحذف قطعها بضغطة، وتعدّل التصادم بالسحب، وتغير حجم الموتر وارتفاع المكينة.",
            "«عدّل» في صفحة «سياراتي المركّبة»: تفتح الموتر بإعداداته وتركبه من جديد.",
            "موترات GTA V: تختار ملف الصور (ytd) من أي مكان.",
            "الأنوار: لمبات السيارة الجديدة من موترك، وأشرطة LED حقت سيارة اللعبة تنتقل للمبات موترك الخلفية.",
            "التصادم من ورا وعلى الجوانب صار على مقاس موترك." };
        static readonly string[][] Ways = {
            new[] { "١. العادية (لأغلب الناس)", "خل «ركّبها في اللعبة على طول» شغّال واضغط «حوّل وركّب». الموتر ينحط في مجلد المودات مع carloader.dll، وملفات اللعبة ما تنلمس. الحذف من صفحة «سياراتي المركّبة»." },
            new[] { "٢. بيدك", "طفّ «ركّبها في اللعبة على طول» واضغط «حوّل». تطلع ملفات الموتر، وتحطها أنت في mods\\carloader وتحط carloader.dll في mods." },
            new[] { "٣. داخل ملف اللعبة (متقدم)", "من الإعدادات ← «متقدم». يكتب الموتر داخل levels.rpf نفسه. ما يشتغل على كل لانشر وفيه احتمال يخرب ملف اللعبة، فخل عندك نسخة منه. الترجيع من الإعدادات." } };

        void ShowHelp()
        {
            if (busy) return;
            var f = new Form
            {
                Text = "الجديد والشرح", RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, Font = Theme.UiFont(10f, false),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(18), BackColor = Color.FromArgb(24, 22, 34), ForeColor = Color.White
            };
            var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
            Func<string, float, bool, Color, int, Label> line = (text, size, bold, colour, top) => new Label
            {
                Text = text, AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = colour, Margin = new Padding(3, top, 3, 2),
                Font = Theme.UiFont(size, bold)
            };
            Color soft = Color.FromArgb(205, 205, 215), head = Color.FromArgb(255, 200, 110);
            t.Controls.Add(line("الجديد في v" + AppVersion, 13f, true, Color.White, 0));
            foreach (string n in News) t.Controls.Add(line("•  " + n, 10f, false, soft, 4));
            t.Controls.Add(line("طرق التركيب", 13f, true, Color.White, 18));
            foreach (string[] w in Ways)
            {
                t.Controls.Add(line(w[0], 10.5f, true, head, 8));
                t.Controls.Add(line(w[1], 10f, false, soft, 0));
            }
            var ok = Btn("تمام"); ok.DialogResult = DialogResult.OK; ok.Margin = new Padding(3, 16, 3, 0);
            t.Controls.Add(ok);
            f.Controls.Add(t);
            f.AcceptButton = ok; f.CancelButton = ok;
            f.ShowDialog(this);
        }

        // The settings window: same colours as the main one.
        // The name a new car gets in the game: asked once for each. The engine fits it to the game's letters and length.
        string AskName(string first)
        {
            var f = new Form
            {
                Text = "اسم السيارة الجديدة", RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, Font = Theme.UiFont(10f, false),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(14), BackColor = Color.FromArgb(24, 22, 34), ForeColor = Color.White
            };
            var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
            t.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(3, 3, 3, 8),
                Text = "اكتب اسم للسيارة بحروف إنجليزية وأرقام. بهالاسم تطلّعها من منيو داخل اللعبة." });
            var box = new TextBox { Width = 420, Text = first, BackColor = Color.FromArgb(36, 33, 50), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle, RightToLeft = RightToLeft.No, MaxLength = 24 };
            t.Controls.Add(box);
            t.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = Color.FromArgb(170, 170, 185), Margin = new Padding(3, 8, 3, 8),
                Text = "البرنامج يضبط الاسم على طول اسم سيارة اللعبة اللي اخترتها (يقصّه أو يكمّله)، ويعطيك الاسم النهائي بعد التحويل.\r\nسيارة اللعبة نفسها ما تتغير، والسيارة الجديدة تاخذ منها القيادة والصوت." });
            var ok = Btn("حوّل"); ok.DialogResult = DialogResult.OK;
            t.Controls.Add(ok);
            f.Controls.Add(t);
            f.AcceptButton = ok;
            if (f.ShowDialog(this) != DialogResult.OK) return null;
            string name = new string(box.Text.Trim().Where(c => c < 128).ToArray());
            return name.Any(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) ? name : "car";
        }

        void ShowSettings()
        {
            if (busy) return;
            var f = new Form
            {
                Text = "الإعدادات", RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, Font = Theme.UiFont(10f, false),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(14), BackColor = Color.FromArgb(24, 22, 34), ForeColor = Color.White
            };
            var t = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill };
            var gmB = Row(t, "ملفات اللعبة (levels.rpf):", game, null, true);
            var binB = Row(t, "مجلد اللانشر:", bin, null, true);
            var note = new Label { AutoSize = true, ForeColor = Color.FromArgb(170, 170, 185), Margin = new Padding(3, 10, 3, 6),
                Text = "البرنامج ما يحتاج بلندر ولا أي برنامج ثاني. البيانات وملفات الشغل في:\r\n" + DataDir };
            t.Controls.Add(new Label()); t.Controls.Add(note); t.Controls.Add(new Label());
            // the game's own file, when cars were put inside it (the second way of installing)
            bool restore = false;
            if (GameFiles.Changed(game))
            {
                var cars = GameFiles.Cars(game);
                var back = Btn("رجّع ملف اللعبة الأصلي");
                back.Click += delegate
                {
                    if (Ask("يرجع ملف اللعبة levels.rpf مثل ما كان قبل أول تركيب داخله، والسيارات اللي داخله ترجع سيارات اللعبة الأصلية"
                        + (cars.Count > 0 ? " (" + string.Join("، ", cars.ToArray()) + ")" : "") + ".\r\n\r\nاللعبة لازم تكون مسكّرة. تكمل؟", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    restore = true;
                    f.DialogResult = DialogResult.Cancel;
                };
                t.Controls.Add(new Label { Text = "داخل ملف اللعبة:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
                t.Controls.Add(new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 3), ForeColor = Color.FromArgb(255, 200, 110),
                    Text = cars.Count > 0 ? cars.Count + " سيارة: " + string.Join("، ", cars.ToArray()) : "ملف اللعبة معدّل من هالبرنامج" });
                t.Controls.Add(back);
            }
            // the second way of installing, for those who know it: off the main window on purpose
            bool second = false;
            var adv = Btn(archive ? "عطّله" : "فعّله");
            adv.Click += delegate { second = true; f.DialogResult = DialogResult.Cancel; };
            t.Controls.Add(new Label { Text = "متقدم:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
            t.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 8, 3, 3), ForeColor = Color.FromArgb(170, 170, 185),
                Text = "التركيب داخل ملف اللعبة levels.rpf نفسه: " + (archive ? "مفعّل" : "معطّل") + "\r\nيكتب في ملف اللعبة وفيه احتمال يخربه. الطريقة العادية ما تلمس ملفات اللعبة وتكفي أغلب الناس." });
            t.Controls.Add(adv);
            var ok = Btn("احفظ"); ok.DialogResult = DialogResult.OK;
            t.Controls.Add(new Label()); t.Controls.Add(ok);
            f.Controls.Add(t);
            f.AcceptButton = ok;
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                game = gmB.Text.Trim();
                bin = binB.Text.Trim();
                SaveSettings();
                Say(Missing() ?? (model == null ? "انحفظت الإعدادات. اسحب ملف الموتر عشان نبدأ" : "انحفظت الإعدادات"));
            }
            Invalidate();
            instLoaded = false;
            if (restore) RestoreGame();
            else if (second) ToggleArchive();
        }

        // ---- The installed cars ---------------------------------------------------------------------------------
        // A car in the runner's mods\carloader is its files there (<car>.zft, _mid, _hi, and its pictures .ctex);
        // a car inside the game's own file is in the list Install.cs keeps. The first kind is taken out one by one
        // by deleting its files; the second kind only all together, by putting the game's own file back.
        static readonly string[] CarFiles = { "_hi.zft", "_mid.zft", ".zft", ".ctex", ".czft" };

        static Dictionary<string, string> MadeNew(NewCarInfo c)
        {
            var d = new Dictionary<string, string>(c.Made);
            d["car"] = c.Donor; d["title"] = c.Title ?? "";
            return d;
        }

        // how a car was made (the lines Czft keeps beside it)
        static Dictionary<string, string> MadeOf(string file)
        {
            var d = new Dictionary<string, string>();
            try
            {
                foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            catch { }
            return d;
        }

        List<string> CarloaderDirs()
        {
            var dirs = new List<string>();
            if (!IsBinDir(bin)) return dirs;
            foreach (string mods in Runners.ModsDirs(bin, "carloader.dll", true))
            {
                string d = Path.Combine(mods, "carloader");
                if (Directory.Exists(d)) dirs.Add(d);
            }
            return dirs;
        }

        // car -> its files in the mods folders
        SortedDictionary<string, List<string>> LooseCars()
        {
            var cars = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in CarloaderDirs())
                foreach (string file in Directory.GetFiles(dir))
                {
                    string n = Path.GetFileName(file).ToLowerInvariant();
                    string end = CarFiles.FirstOrDefault(e => n.EndsWith(e));
                    if (end == null || n.Length == end.Length) continue;
                    string car = n.Substring(0, n.Length - end.Length);
                    if (!cars.ContainsKey(car)) cars[car] = new List<string>();
                    cars[car].Add(file);
                }
            return cars;
        }

        void LoadInstalled()
        {
            instLoaded = true;
            installed.Clear();
            try
            {
                var inside = GameFiles.Cars(game);
                foreach (var c in LooseCars())
                {
                    int n = c.Value.Count(x => x.EndsWith(".zft", StringComparison.OrdinalIgnoreCase));
                    string made = c.Value.FirstOrDefault(x => x.EndsWith(".czft", StringComparison.OrdinalIgnoreCase));
                    if (n == 0 && c.Value.All(x => x.EndsWith(".czft", StringComparison.OrdinalIgnoreCase))) continue;
                    if (n == 0 && inside.Contains(c.Key)) continue;          // the pictures of a car inside the game's file
                    long size = c.Value.Sum(x => new FileInfo(x).Length);
                    installed.Add(new Inst { Key = "L:" + c.Key, Car = c.Key, Info = (n > 0 ? "مركّب في اللعبة" : "صور بس، بدون ملفات الموتر") + "  ·  " + Math.Max(1, (size + (1 << 19)) >> 20) + " ميقا", Made = n > 0 && made != null ? MadeOf(made) : null });
                }
                foreach (string c in inside) installed.Add(new Inst { Key = "A:" + c, Car = c, Info = "داخل ملف اللعبة نفسه" });
                if (IsBinDir(bin))
                    foreach (string mods in Runners.ModsDirs(bin, "carloader.dll", false))
                        foreach (var c in NewCars.List(mods))
                            if (!installed.Any(x => x.Key == "N:" + c.Name))
                                installed.Add(new Inst { Key = "N:" + c.Name, Car = string.IsNullOrEmpty(c.Title) ? c.Name : c.Title, Made = c.Made.ContainsKey("source") ? MadeNew(c) : null, Info = "سيارة جديدة  ·  " + Math.Max(1, (c.Size + (1 << 19)) >> 20) + " ميقا  ·  " + c.Donor });
            }
            catch { }
        }

        // Takes cars out: the files of those in mods\carloader; those inside the game's file only all together.
        void RemoveCars(List<string> picked)
        {
            if (busy || picked.Count == 0) return;
            if (IsBinDir(bin) && Runners.Running(bin)) { Ask("اللعبة شغّالة: سكّرها أول وبعدين احذف."); return; }
            var loose = picked.Where(k => k.StartsWith("L:")).Select(k => k.Substring(2)).ToList();
            var added = picked.Where(k => k.StartsWith("N:")).Select(k => k.Substring(2)).ToList();
            bool inside = picked.Any(k => k.StartsWith("A:"));
            var all = GameFiles.Cars(game);
            string text = "";
            if (loose.Count > 0) text += "ينحذف من اللعبة: " + string.Join("، ", loose.ToArray()) + "\r\nوترجع سيارة اللعبة الأصلية مكانه.\r\n\r\n";
            if (added.Count > 0) text += "تنحذف السيارات الجديدة: " + string.Join("، ", added.ToArray()) + "\r\n\r\n";
            if (inside) text += "السيارات اللي داخل ملف اللعبة ما تنحذف وحدة وحدة: يرجع ملف اللعبة الأصلي، وترجع كلها سيارات اللعبة (" + string.Join("، ", all.ToArray()) + ").\r\n\r\n";
            if (Ask(text + "تكمل؟", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var failed = new List<string>();
            var cars = LooseCars();
            foreach (string car in loose)
                if (cars.ContainsKey(car))
                    foreach (string file in cars[car])
                    {
                        // its pictures stay while the car is also inside the game's file: they are that one's too
                        if (!inside && all.Contains(car) && file.EndsWith(".ctex", StringComparison.OrdinalIgnoreCase)) continue;
                        try { File.Delete(file); } catch { failed.Add(Path.GetFileName(file)); }
                    }
            if (failed.Count > 0) Ask("ما قدرت أحذف: " + string.Join("، ", failed.ToArray()) + "\r\n\r\nتأكد إن اللعبة مسكّرة وجرب مرة ثانية.");
            else if (loose.Count > 0) instNote = loose.Count == 1 ? "انحذف " + loose[0] + " ورجعت سيارة اللعبة" : "انحذفت " + loose.Count + " ورجعت سيارات اللعبة";
            LoadInstalled();
            Invalidate();
            if (added.Count > 0)
            {
                // the game's tables are written again without them: the engine's job, like every long one
                var args = new List<string> { "unnew", bin };
                args.AddRange(added);
                Run(args.ToArray(), r =>
                {
                    instNote = added.Count == 1 ? "انحذفت السيارة الجديدة " + added[0] : "انحذفت " + added.Count + " سيارات جديدة";
                    LoadInstalled();
                    Invalidate();
                    if (inside) RestoreGame();
                });
            }
            else if (inside) RestoreGame();
        }

        // ---- The page about ManualVI: the other mod of the same author, what it does and where to get it ----------
        const string ManualUrl = "https://github.com/Lqpv/ManualVI/releases/latest";
        static readonly string[][] ManualDoes = {
            new[] { "قير عادي بست سرعات", "ست سرعات مع كلتش من يد التحكم، وتبديل سريع بدون كلتش." },
            new[] { "عداد على الشاشة", "القير والسرعة والـ rpm والحصان والعزم، بأشكال وألوان تختارها." },
            new[] { "تحكم بالجر ولانش كنترول", "يخفف زحلقة العجلات، وانطلاقة ثابتة من الوقوف." },
            new[] { "نوع الدفع", "رباعي أو خلفي أو أمامي للسيارة اللي أنت فيها." },
            new[] { "الكراج بأي مكان", "قائمة تعديل السيارة تفتح وين ما كنت، بكل الخيارات." },
            new[] { "ترفيع وتنزيل وكامبر", "ارتفاع السيارة، ميلان الكفرات، تباعدها ومكانها." },
            new[] { "ملصقات القزاز", "ملصقاتك وكتاباتك على القزاز الأمامي والخلفي." },
            new[] { "تلبيسات من تصميمك", "ترسم التلبيسة على معاينة 3D للسيارة وتطلع في اللعبة." },
            new[] { "عربي وإنجليزي", "المنيو داخل اللعبة والبرنامج باللغتين، ويشتغل مع أي لانشر." } };

        void DrawManual(Graphics g)
        {
            var card = M(24, 74, 952, 530);
            Fill(g, card, 16, A(240, 18, 16, 28));
            Border(g, card, 16, A(34, 255, 255, 255));
            Txt(g, "ManualVI", F(30, true), Color.White, M(48, 88, 300, 44), 0, false, true);
            Txt(g, "مود ثاني من نفس صاحب Czft: قير عادي وتعديلات سيارات داخل اللعبة. مجاني.", F(14, false), A(185, 255, 255, 255), M(48, 132, 620, 26));
            var get = M(776, 96, 180, 46);
            using (var p = Round(get, 12)) using (var b = Theme.Sun(get, 0f, Hov("getmanual"))) g.FillPath(b, p);
            Txt(g, "نزّل مانويل", F(17, true), Theme.OnAccent, get, 1);
            AddHot("getmanual", get, () => { try { Process.Start(ManualUrl); } catch { } });
            for (int i = 0; i < ManualDoes.Length; i++)
            {
                float x = 48 + (i % 3) * 304, y = 180 + (i / 3) * 122;
                var r = M(x, y, 292, 110);
                Fill(g, r, 14, A(150, 30, 28, 44));
                Border(g, r, 14, A(26, 255, 255, 255));
                Grad(g, M(x + 12, y + 16, 4, 78), 2, Violet, Pink, 90f);
                Txt(g, ManualDoes[i][0], F(16, true), Color.White, M(x + 28, y + 12, 252, 28));
                Txt(g, ManualDoes[i][1], F(13, false), A(185, 255, 255, 255), M(x + 28, y + 46, 252, 56), 0, true);
            }
            Txt(g, "الزر يفتح صفحة التحميل الرسمية: github.com/Lqpv/ManualVI", F(12, false), A(140, 255, 255, 255), M(48, 566, 904, 24), 1);
        }

        const int InstRows = 8;
        const float InstH = 50, InstTop = 168;

        void DrawInstalled(Graphics g)
        {
            var card = M(24, 74, 952, 530);
            Fill(g, card, 16, A(240, 18, 16, 28));
            Border(g, card, 16, A(34, 255, 255, 255));
            Txt(g, "سياراتي المركّبة", F(22, true), Color.White, M(48, 90, 500, 34));
            Txt(g, "كل موتر ركّبته من البرنامج في اللعبة. حذف الموتر يرجّع سيارة اللعبة مكانه، والسيارة الجديدة تنحذف لحالها.", F(13, false), A(170, 255, 255, 255), M(48, 126, 640, 24));
            if (installed.Count == 0)
            {
                Txt(g, "ما فيه سيارات مركّبة", F(20, true), A(220, 255, 255, 255), M(24, 280, 952, 34), 1);
                Txt(g, IsBinDir(bin) ? "ركّب أول موتر من صفحة «تحويل موتر»" : "حدد مجلد اللعبة من تحت أول", F(14, false), A(160, 255, 255, 255), M(24, 318, 952, 26), 1);
                var go = M(430, 360, 140, 40);
                Grad(g, go, 10, Violet, Pink, 0f);
                Txt(g, "تحويل موتر", F(15, true), Color.White, go, 1);
                AddHot("go", go, () => { page = 0; });
                Txt(g, instNote, F(13, false), A(225, 255, 255, 255), M(44, 572, 912, 26), 1);
                return;
            }
            var allR = M(826, 96, 130, 36);
            Fill(g, allR, 10, Hov("delall") ? Color.FromArgb(196, 43, 28) : A(50, 244, 96, 96));
            Border(g, allR, 10, A(150, 244, 96, 96));
            Txt(g, "احذف الكل", F(14, true), Color.White, allR, 1);
            AddHot("delall", allR, () => RemoveCars(installed.Select(i => i.Key).ToList()));

            instScroll = Math.Max(0, Math.Min(instScroll, Math.Max(0, installed.Count - InstRows)));
            for (int i = 0; i < InstRows && instScroll + i < installed.Count; i++)
            {
                Inst c = installed[instScroll + i];
                float y = InstTop + i * InstH;
                var r = M(44, y, 912, InstH - 8);
                Fill(g, r, 12, A(150, 30, 28, 44));
                Border(g, r, 12, A(26, 255, 255, 255));
                Dot(g, M(62, y + (InstH - 8 - 10) / 2, 10, 10), c.Key[0] == 'A' ? Amber : c.Key[0] == 'N' ? Pink : Green);
                Txt(g, c.Car, F(17, true), Color.White, M(84, y, 260, InstH - 8), 0, false, true);
                Txt(g, c.Info, F(13, false), A(175, 255, 255, 255), M(360, y, 420, InstH - 8));
                var d = M(850, y + 7, 96, InstH - 22);
                string id = "del" + (instScroll + i);
                Fill(g, d, 9, Hov(id) ? Color.FromArgb(196, 43, 28) : A(40, 244, 96, 96));
                Border(g, d, 9, A(140, 244, 96, 96));
                Txt(g, "احذف", F(13, true), Color.White, d, 1);
                string key = c.Key;
                AddHot(id, d, () => RemoveCars(new List<string> { key }));
                if (c.Made != null && c.Made.ContainsKey("source"))
                {
                    var ed = M(746, y + 7, 96, InstH - 22);
                    string eid = "edit" + (instScroll + i);
                    Fill(g, ed, 9, Hov(eid) ? A(235, 60, 56, 82) : A(200, 30, 28, 44));
                    Border(g, ed, 9, A(90, 255, 255, 255));
                    Txt(g, "عدّل", F(13, true), Color.White, ed, 1);
                    Inst pick = c;
                    AddHot(eid, ed, () => EditCar(pick));
                }
            }
            if (installed.Count > InstRows)
            {
                float track = InstRows * InstH - 8, thumb = track * InstRows / installed.Count, top = InstTop + (track - thumb) * instScroll / (installed.Count - InstRows);
                Fill(g, M(962, InstTop, 3, track), 1.5f, A(25, 255, 255, 255));
                Fill(g, M(962, top, 3, thumb), 1.5f, A(120, 255, 255, 255));
            }
            Txt(g, instNote, F(13, false), A(225, 255, 255, 255), M(44, 572, 912, 26), 1);
        }

        // The game's own levels.rpf back (Install.cs), by the engine like every long job.
        void RestoreGame()
        {
            if (busy) return;
            if (IsBinDir(bin) && Runners.Running(bin)) { Ask("اللعبة شغّالة: سكّرها أول وبعدين رجّع الملف."); return; }
            var args = new List<string> { "restore" };
            if (IsBinDir(bin)) { args.Add("--mods"); args.Add(bin); }
            Run(args.ToArray(), r =>
            {
                Say("رجع ملف اللعبة الأصلي");
                LoadInstalled();
                Ask("رجع ملف اللعبة levels.rpf مثل ما كان، وانحذف مجلد " + GameFiles.BackupDir + ".\r\n\r\nالسيارات اللي كانت داخله رجعت سيارات اللعبة الأصلية. إذا تبيها، حوّلها من جديد بأي طريقة.");
            });
        }

        static Button Btn(string text)
        {
            var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(46, 42, 64), ForeColor = Color.White, Padding = new Padding(8, 2, 8, 2) };
            b.FlatAppearance.BorderColor = Color.FromArgb(90, 84, 120);
            return b;
        }

        TextBox Row(TableLayoutPanel t, string label, string value, string filter, bool folder)
        {
            var box = new TextBox { Width = 520, Text = value, BackColor = Color.FromArgb(36, 33, 50), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle, RightToLeft = RightToLeft.No };
            var btn = Btn("...");
            btn.Click += delegate
            {
                if (folder)
                {
                    using (var d = new FolderBrowserDialog()) if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
                }
                else
                {
                    using (var d = new OpenFileDialog { Filter = filter }) if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.FileName;
                }
            };
            t.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
            t.Controls.Add(box);
            t.Controls.Add(btn);
            return box;
        }

        // ---- The steps ----------------------------------------------------------------------------------------
        void PickModel()
        {
            using (var f = new OpenFileDialog { Filter = "مودل سيارة|*.glb;*.gltf;*.obj;*.yft;*.ydr;*.rpf|كل الملفات|*.*", Title = "اختار ملف الموتر" })
                if (f.ShowDialog(this) == DialogResult.OK) { PickPictures(f.FileName); Open(f.FileName); }
        }

        // A GTA V model's pictures are in a .ytd file. The one beside the model with its name is taken by itself;
        // here the user can give another one, from any folder and with any name.
        void PickPictures(string model)
        {
            string ext = Path.GetExtension(model).ToLowerInvariant();
            if (ext != ".yft" && ext != ".ydr") return;
            string now = Gta5.Picked(model);
            if (now != null && !File.Exists(now)) now = null;
            if (now == null) now = Gta5.Beside(model);
            using (var f = new OpenFileDialog { Filter = "ملف صور الموتر (ytd)|*.ytd|كل الملفات|*.*",
                Title = now != null ? "ملف الصور (ytd): لقيت " + Path.GetFileName(now) + "، اختار غيره أو اضغط إلغاء عشان يبقى" : "اختار ملف صور الموتر (ytd)، أو إلغاء لو ما عندك" })
            {
                if (now != null) { f.InitialDirectory = Path.GetDirectoryName(now); f.FileName = Path.GetFileName(now); }
                else f.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(model));
                try { if (f.ShowDialog(this) == DialogResult.OK) Gta5.Pick(model, f.FileName); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        // An installed car opened again as it was made: its model, its game car and the user's own settings. The
        // next «حوّل» puts it in the same car's place.
        void EditCar(Inst c)
        {
            if (busy || c.Made == null) return;
            string file;
            if (!c.Made.TryGetValue("source", out file) || !File.Exists(file)) { Ask("ملف الموتر الأصلي مو في مكانه:\r\n" + file + "\r\n\r\nرجّعه لمكانه، أو افتحه من صفحة «تحويل موتر» وركّبه من جديد."); return; }
            page = 0;
            Open(file, c);
        }

        void Open(string file) { Open(file, null); }

        void Open(string file, Inst edit)
        {
            if (busy) return;
            string missing = Missing();
            if (missing != null) { Say(missing); Ask(missing); return; }
            model = file;
            work = null; measures = ""; cars.Clear(); selected = -1; scroll = 0; flip = false; sizePct = sizeRan = 100; editOver = editTitle = null; lastFile = null; find = ""; engineDrop = 0; hitBy = new int[4]; drops.Clear(); dropPage = 0;
            scene = null; verdict = ""; grade = ""; notes.Clear(); viewDirty = true;
            var probe = new List<string> { "probe", file };
            string wanted = null;
            if (edit != null)
            {
                Dictionary<string, string> m = edit.Made; string v; int n;
                if (m.TryGetValue("size", out v) && int.TryParse(v, out n)) sizePct = sizeRan = Math.Max(60, Math.Min(140, n));
                flip = m.ContainsKey("flip");
                if (m.TryGetValue("collide", out v))
                {
                    string[] p = v.Split(',');
                    for (int i = 0; i < 4 && i < p.Length; i++) int.TryParse(p[i], out hitBy[i]);
                }
                if (m.TryGetValue("drop", out v)) foreach (string d in v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) drops.Add(d);
                if (m.TryGetValue("engine-drop", out v) && int.TryParse(v, out n)) engineDrop = n;
                m.TryGetValue("car", out wanted);
                install = true;
                if (edit.Key.StartsWith("N:")) { asNew = true; editOver = edit.Key.Substring(2); editTitle = m.ContainsKey("title") && m["title"] != "" ? m["title"] : editOver; }
                else asNew = false;
                if (sizePct != 100) { probe.Add("--size"); probe.Add(sizePct.ToString()); }
            }
            string editing = edit != null ? edit.Car : null;
            Run(probe.ToArray(), r =>
            {
                work = (string)r["work"];
                measures = string.Format("قاعدة العجلات {0} م  ·  العرض {1} م  ·  {2} أبواب", r["wheelbase"], r["track"], r["doors"]);
                foreach (var o in (ArrayList)r["cars"]) cars.Add((Dictionary<string, object>)o);
                selected = cars.Count > 0 ? 0 : -1;
                if (wanted != null) { int at = cars.FindIndex(c => (string)c["name"] == wanted); if (at >= 0) { selected = at; scroll = Math.Max(0, at - 2); } }
                Prep();
                if (editing != null) Say("تعدّل على " + editing + ": غيّر اللي تبي واضغط «حوّل» وتتركّب مكانها");
            });
        }

        static double[] Nums(object o) { return ((IEnumerable)o).Cast<object>().Select(v => Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); }

        void Prep()
        {
            if (work == null || selected < 0 || busy) return;
            var args = new List<string> { "prep", work, (string)cars[selected]["name"] };
            if (flip) args.Add("--flip");
            int size = sizePct;
            if (size != 100) { args.Add("--size"); args.Add(size.ToString()); }
            if (hitBy.Any(v => v != 0)) { args.Add("--collide"); args.Add(string.Join(",", hitBy)); }
            lastFile = null;
            int car = selected;
            Run(args.ToArray(), r =>
            {
                sizeRan = size;
                if (sizePct != sizeRan) BeginInvoke(new Action(() => { if (!busy && sizePct != sizeRan) ResizeModel(); }));
                var frame = (ArrayList)r["frame"]; var box = (ArrayList)r["box"];
                var next = new Scene { Lo = Nums(frame[0]), Hi = Nums(frame[1]), BoxLo = Nums(box[0]), BoxHi = Nums(box[1]), Ground = Convert.ToDouble(r["ground"]) };
                if (scene != null) { next.Yaw = scene.Yaw; next.Pitch = scene.Pitch; }
                // The model made smaller or bigger: the camera stays where it was, so the game car keeps its size in
                // the picture and the model is seen to change. It moves back only for a model that outgrows the picture.
                if (keepFrame && scene != null && scene.Fit != null && Enumerable.Range(0, 3).All(a => next.Lo[a] > scene.Lo[a] - 0.1 && next.Hi[a] < scene.Hi[a] + 0.1))
                { next.Lo = scene.Lo; next.Hi = scene.Hi; next.Fit = scene.Fit; }
                keepFrame = false;
                try { next.Solids = Solid.Load((string)r["view"]); } catch (Exception e) { Say("ما انفتحت المعاينة: " + e.Message); return; }
                // the game car's engine room, lowered as the car will have it
                try
                {
                    string bayFile = r.ContainsKey("bay") ? (string)r["bay"] : "";
                    if (bayFile != "")
                    {
                        var parts = new List<KeyValuePair<double, byte[]>>();
                        next.Bay = Bay.Load(bayFile, parts); next.BayParts = parts;
                        next.BayFrom = next.Solids.Take(parts.Count).Select(x => (double[])x.P.Clone()).ToList();
                        next.SetBay(engineDrop / 100.0);
                    }
                }
                catch { next.Bay = null; }
                try { string hitFile = r.ContainsKey("collide") ? (string)r["collide"] : ""; if (hitFile != "") next.Hit = Solid.Load(hitFile); } catch { }
                next.HitMode = next.Hit.Count > 0 ? hitMode : 0;
                if (r.ContainsKey("kept")) foreach (object k in (ArrayList)r["kept"]) next.Kept.Add(k.ToString());
                // a whole kind named by an older save is all of its pieces
                foreach (string whole in drops.Where(d => !d.Contains(":")).ToList())
                    foreach (string k in next.Kept) if (k.StartsWith(whole + ":")) drops.Add(k);
                drops.IntersectWith(next.Kept); next.Hide(drops);
                if (r.ContainsKey("model_from")) next.ModelFrom = Convert.ToInt32(r["model_from"]);
                try { string stockFile = r.ContainsKey("stock") ? (string)r["stock"] : ""; if (stockFile != "") next.Stock = Solid.Load(stockFile); } catch { }
                next.Whole = show == 1;
                next.NoModel = noModel; next.Edit = tools; hitShown = (int[])hitBy.Clone();
                scene = next; viewDirty = true; viewFine = true;
                sizeLevel = (string)r["size"];
                var check = (Dictionary<string, object>)r["check"];
                grade = (string)check["grade"]; verdict = (string)check["title"];
                notes.Clear();
                var tags = new List<string>();
                foreach (Dictionary<string, object> n in (ArrayList)check["notes"])
                {
                    notes.Add(new[] { (string)n["level"], (string)n["text"], (string)n["name"] });
                    if ((string)n["level"] == "bad" || (string)n["level"] == "warn") tags.Add((string)n["name"]);
                }
                // the list's mark was by measures alone; this one opened the car's file
                if (car < cars.Count) { cars[car]["level"] = grade; cars[car]["why"] = string.Join("، ", tags.Distinct().ToArray()); }
                Say(grade == "good" ? "جاهزة: اضغط حوّل" : grade == "warn" ? "اقرأ الملاحظات، وإذا تناسبك اضغط حوّل" : "");
            });
        }

        void Build()
        {
            if (work == null || busy) return;
            if (grade == "bad" && Ask("الفحص يقول إن الموتر ما يناسب هالسيارة، والنتيجة بتطلع فيها مشاكل واضحة.\r\n\r\nتكمل التحويل؟", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            var args = new List<string> { "build", work };
            if (hitBy.Any(v => v != 0)) { args.Add("--collide"); args.Add(string.Join(",", hitBy)); }
            if (drops.Count > 0) { args.Add("--drop"); args.Add(string.Join(",", drops)); }
            if (engineDrop != 0) { args.Add("--engine-drop"); args.Add(engineDrop.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
            if (install)
            {
                if (!IsBinDir(bin)) { BrowseBin(); if (!IsBinDir(bin)) return; }
                args.Add("--install"); args.Add(bin);
                if (asNew)
                {
                    if (Runners.Running(bin)) { Ask("اللعبة شغّالة، وإضافة سيارة جديدة تبيها مسكّرة: سكّرها وجرب مرة ثانية."); return; }
                    string name = editOver != null ? editTitle : AskName(Path.GetFileNameWithoutExtension(model ?? "car"));
                    if (name == null) return;
                    args.Add("--new"); args.Add(name);
                    if (editOver != null) { args.Add("--over"); args.Add(editOver); }
                }
                else if (archive)
                {
                    if (Runners.Running(bin)) { Ask("اللعبة شغّالة، والتركيب داخل ملفاتها يبيها مسكّرة: سكّرها وجرب مرة ثانية."); return; }
                    args.Add("--archive");
                }
            }
            else if (IsBinDir(bin)) { args.Add("--mods"); args.Add(bin); }
            Run(args.ToArray(), r =>
            {
                lastFile = (string)r["file"];
                string car = (string)r["car"];
                instLoaded = false;
                if (r.ContainsKey("new"))
                {
                    string made = (string)r["new"];
                    if (editOver != null) editOver = made;
                    Say("خلص، وانضافت سيارة جديدة باسم " + made + ". شغّل اللعبة وطلّعها من منيو باسمها.");
                    Ask("خلص التحويل وانضافت للعبة سيارة جديدة، وسيارة اللعبة " + car + " باقية مثل ما هي.\r\n\r\nاسمها في اللعبة: " + made
                        + "\r\nرقمها (لو المنيو يطلب رقم): " + r["hash"] + "\r\n\r\nشغّل اللعبة وطلّعها من منيو بكتابة الاسم.\r\nتحذفها من صفحة «سياراتي المركّبة».\r\n\r\n" + r["installed"]);
                }
                else if (r.ContainsKey("archive"))
                {
                    Say("خلص، وانكتب داخل ملف اللعبة مكان " + car + ". شغّل اللعبة وطلّعها من منيو.");
                    Ask("خلص التحويل وانكتب الموتر داخل ملف اللعبة مكان " + car + ".\r\n\r\nشغّل اللعبة وطلّع " + car + " من منيو.\r\n\r\n"
                        + r["installed"] + "\r\n\r\nترجيع ملف اللعبة الأصلي: من الإعدادات.");
                }
                else if (r.ContainsKey("installed"))
                {
                    Say("خلص، وانحط في اللعبة مكان " + car + ". شغّل اللعبة وطلّعها من منيو.");
                    Ask("خلص التحويل وانحطت في اللعبة مكان " + car + ".\r\n\r\nشغّل اللعبة وطلّع " + car + " من منيو.\r\n\r\n" + r["installed"]);
                }
                else
                {
                    // the car's files: its three shapes, and its pictures when the model brought any
                    var made = new List<string>();
                    if (r.ContainsKey("files")) foreach (object f in (ArrayList)r["files"]) made.Add(f.ToString());
                    if (made.Count == 0) made.Add(Path.GetFileName(lastFile));
                    Say("خلص: حط ملفات الموتر كلها في mods\\carloader، و carloader.dll في mods");
                    Ask("خلص التحويل. الملفات في:\r\n" + Path.GetDirectoryName(lastFile) + "\r\n\r\n" + string.Join("\r\n", made.ToArray())
                        + "\r\n\r\nحطها كلها في mods\\carloader، وحط carloader.dll اللي جنب البرنامج في mods (بدّل القديم لو موجود).");
                }
            });
        }

        static Image LoadImage(string path)
        {
            try { return Image.FromStream(new MemoryStream(File.ReadAllBytes(path))); } catch { return null; }
        }

        // ---- The engine ---------------------------------------------------------------------------------------
        // Runs the engine (this program again, with --engine): @P <percent> <text> lines move the bar, @R <json> is the
        // result, @E <text> an error.
        void Run(string[] args, Action<Dictionary<string, object>> done)
        {
            SetBusy(true);
            var psi = new ProcessStartInfo
            {
                FileName = Application.ExecutablePath, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = DataDir,
            };
            var sb = new StringBuilder("--engine");
            foreach (var a in args) sb.Append(" \"").Append(a.Replace("\"", "").TrimEnd('\\')).Append('"');
            psi.Arguments = sb.ToString();
            psi.EnvironmentVariables["CZFT_DATA"] = DataDir;
            Dictionary<string, object> result = null;
            string error = null;
            var tail = new List<string>();
            var log = new StringBuilder();
            Process p;
            try { p = new Process { StartInfo = psi, EnableRaisingEvents = true }; p.Start(); }
            catch (Exception e)
            {
                SetBusy(false);
                Ask("ما قدرت أشغّل المحرك: " + e.Message);
                return;
            }
            DataReceivedEventHandler onLine = (s, e) =>
            {
                if (e.Data == null) return;
                string line = e.Data;
                lock (log) log.AppendLine(line);
                BeginInvoke(new Action(() =>
                {
                    if (line.StartsWith("@P "))
                    {
                        int sp = line.IndexOf(' ', 3), pct;
                        if (sp > 0 && int.TryParse(line.Substring(3, sp - 3), out pct)) percent = Math.Max(0, Math.Min(100, pct));
                        Say(sp > 0 ? line.Substring(sp + 1) : line);
                    }
                    else if (line.StartsWith("@R "))
                    {
                        try { result = json.Deserialize<Dictionary<string, object>>(line.Substring(3)); } catch (Exception ex) { error = ex.Message; }
                    }
                    else if (line.StartsWith("@E ")) error = line.Substring(3);
                    else { tail.Add(line); if (tail.Count > 12) tail.RemoveAt(0); }
                }));
            };
            p.OutputDataReceived += onLine;
            p.ErrorDataReceived += onLine;
            p.Exited += delegate
            {
                p.WaitForExit(); // the last lines
                BeginInvoke(new Action(() => BeginInvoke(new Action(() =>
                {
                    try { lock (log) File.WriteAllText(Path.Combine(DataDir, "last-run.log"), log.ToString(), Encoding.UTF8); } catch { }
                    SetBusy(false);
                    if (error == null && result == null) error = "وقف بدون نتيجة:\r\n" + string.Join("\r\n", tail.ToArray());
                    if (error != null)
                    {
                        Say("صار خطأ: " + error.Split('\n')[0]);
                        Ask(error + "\r\n\r\nالتفاصيل في: " + Path.Combine(DataDir, "last-run.log"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    done(result);
                    Invalidate();
                }))));
            };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }

        // ---- GitHub -------------------------------------------------------------------------------------------
        static System.Version ParseVersion(string text)
        {
            System.Version v;
            if (text != null && System.Version.TryParse(text.TrimStart('v', 'V'), out v)) return v;
            return new System.Version(0, 0, 0);
        }

        static WebClient Client()
        {
            var c = new WebClient();
            c.Headers[HttpRequestHeader.UserAgent] = "Czft-App/" + AppVersion;
            c.Encoding = Encoding.UTF8;
            return c;
        }

        static string Sha(object digest)
        {
            string d = digest as string;
            if (d != null && d.StartsWith("sha256:") && d.Length == 71) return d.Substring(7).ToLowerInvariant();
            return "";
        }

        static bool IsZip(string name) { return name.StartsWith("Czft-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase); }

        // The API first; when it refuses (its limit is 60 asks an hour from one address) the release page,
        // which is not limited and lists the same files and SHA-256s.
        static Release GetLatest()
        {
            try { return GetLatestApi(); }
            catch (WebException apiError)
            {
                try { return GetLatestPage(); }
                catch (Exception) { throw apiError; }
            }
        }

        static Release GetLatestApi()
        {
            string text;
            using (var c = Client())
            {
                c.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                text = c.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
            }
            var r = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(text);
            var rel = new Release { Tag = (string)r["tag_name"] };
            rel.Version = ParseVersion(rel.Tag);
            foreach (var o in (object[])r["assets"])
            {
                var a = (Dictionary<string, object>)o;
                string name = (string)a["name"];
                object digest;
                a.TryGetValue("digest", out digest);
                if (IsZip(name)) { rel.ZipName = name; rel.ZipUrl = (string)a["browser_download_url"]; rel.ZipSha256 = Sha(digest); }
            }
            return rel;
        }

        static Release GetLatestPage()
        {
            var q = (HttpWebRequest)WebRequest.Create("https://github.com/" + Repo + "/releases/latest");
            q.UserAgent = "Czft-App/" + AppVersion;
            q.AllowAutoRedirect = false;
            string where;
            using (var r = (HttpWebResponse)q.GetResponse()) where = r.Headers["Location"] ?? "";
            int at = where.IndexOf("/releases/tag/", StringComparison.Ordinal);
            if (at < 0) throw new WebException("no latest release");
            string tag = Uri.UnescapeDataString(where.Substring(at + 14));
            string html;
            using (var c = Client()) html = c.DownloadString("https://github.com/" + Repo + "/releases/expanded_assets/" + Uri.EscapeDataString(tag));
            var rel = new Release { Tag = tag, Version = ParseVersion(tag) };
            var links = System.Text.RegularExpressions.Regex.Matches(html, "href=\"(/" + System.Text.RegularExpressions.Regex.Escape(Repo) + "/releases/download/[^\"]+)\"");
            for (int i = 0; i < links.Count; i++)
            {
                string href = links[i].Groups[1].Value;
                string name = Uri.UnescapeDataString(href.Substring(href.LastIndexOf('/') + 1));
                int from = links[i].Index, to = i + 1 < links.Count ? links[i + 1].Index : html.Length;
                var d = System.Text.RegularExpressions.Regex.Match(html.Substring(from, to - from), "sha256:[0-9a-f]{64}");
                if (IsZip(name)) { rel.ZipName = name; rel.ZipUrl = "https://github.com" + href; rel.ZipSha256 = Sha(d.Success ? d.Value : null); }
            }
            return rel;
        }

        static string FileSha256(string path)
        {
            using (var s = File.OpenRead(path))
            using (var h = SHA256.Create())
                return string.Concat(h.ComputeHash(s).Select(b => b.ToString("x2")));
        }

        // At start, quietly: the pill turns orange when a newer release is out.
        void CheckForUpdates(bool loud)
        {
            Task.Factory.StartNew(() =>
            {
                Release rel = null;
                try { rel = GetLatest(); } catch { }
                BeginInvoke(new Action(() =>
                {
                    if (rel == null || rel.ZipUrl == null) return;
                    latest = rel;
                    if (rel.Version > ParseVersion(AppVersion) && !busy && model == null)
                        Say("في نسخة جديدة " + rel.Tag + ": اضغط «حدّث» فوق");
                    Invalidate();
                }));
            });
        }

        // ---- The app itself -----------------------------------------------------------------------------------
        static string ExePath { get { return Application.ExecutablePath; } }

        static void CleanOldExe()
        {
            string old = ExePath + ".old";
            for (int i = 0; i < 10 && File.Exists(old); i++)
            {
                try { File.Delete(old); } catch { System.Threading.Thread.Sleep(300); }
            }
        }

        // The engine was Python files in engine\ up to 1.0.0; an update leaves them behind, and nothing uses them now.
        static void CleanOldEngine()
        {
            try
            {
                string dir = Path.Combine(AppDir, "engine");
                if (!Directory.Exists(dir) || !File.Exists(Path.Combine(AppDir, "carloader.dll"))) return;
                foreach (var n in new[] { "carconv.py", "bl_car.py", "import_obj.py", "export_obj.py", "partinfo.py", "rpf9.py", "zft.py" })
                    if (File.Exists(Path.Combine(dir, n))) File.Delete(Path.Combine(dir, n));
                string cache = Path.Combine(dir, "__pycache__");
                if (Directory.Exists(cache)) Directory.Delete(cache, true);
            }
            catch { }
        }

        // Downloads the release zip (checked against its SHA-256), puts its files over these ones (data\ is not in it)
        // and starts the new Czft.exe: the running exe is renamed out of the way first, which Windows allows.
        void UpdateApp()
        {
            if (busy || latest == null || latest.ZipUrl == null) return;
            var rel = latest;
            if (Ask("تحدّث Czft من v" + AppVersion + " إلى " + rel.Tag + "؟\r\n\r\nإعداداتك وملفاتك في data تبقى مثل ما هي.", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SetBusy(true);
            Say("أنزّل " + rel.Tag + "...");
            Task.Factory.StartNew(() =>
            {
                string root = Path.Combine(DataDir, "update");
                string zip = Path.Combine(root, rel.ZipName);
                string old = ExePath + ".old";
                bool moved = false;
                try
                {
                    if (Directory.Exists(root)) Directory.Delete(root, true);
                    Directory.CreateDirectory(root);
                    using (var c = Client()) c.DownloadFile(rel.ZipUrl, zip);
                    if (rel.ZipSha256 != "" && FileSha256(zip) != rel.ZipSha256) throw new Exception("الملف اللي نزل ما يطابق بصمته في GitHub (SHA-256)");
                    string files = Path.Combine(root, "files");
                    ZipFile.ExtractToDirectory(zip, files);
                    string exe = Directory.GetFiles(files, "Czft.exe", SearchOption.AllDirectories).OrderBy(f => f.Length).FirstOrDefault();
                    if (exe == null || !File.Exists(Path.Combine(Path.GetDirectoryName(exe), "carloader.dll"))) throw new Exception("ملف التحديث ناقص");
                    string from = Path.GetDirectoryName(exe);
                    Say("أركّب " + rel.Tag + "...");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(ExePath, old);
                    moved = true;
                    foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                    {
                        string rest = f.Substring(from.Length).TrimStart('\\');
                        if (rest.StartsWith("data\\", StringComparison.OrdinalIgnoreCase)) continue;
                        string to = Path.Combine(AppDir, rest);
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        File.Copy(f, to, true);
                    }
                    try { Directory.Delete(root, true); } catch { }
                    Process.Start(new ProcessStartInfo(ExePath, "--updated") { UseShellExecute = false });
                    BeginInvoke(new Action(Close));
                }
                catch (Exception e)
                {
                    try { if (moved && !File.Exists(ExePath) && File.Exists(old)) File.Move(old, ExePath); } catch { }
                    Say("ما تم التحديث: " + e.Message);
                    SetBusy(false);
                }
            });
        }
    }
}
