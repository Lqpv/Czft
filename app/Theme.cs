// Czft.exe: the app's colours and fonts in one place. Midnight violet surfaces under a sunset accent
// (amber to coral to pink), and one typeface for Arabic and English alike: IBM Plex Sans Arabic, carried
// inside the exe (app/fonts, SIL Open Font License). Copyright (c) 2026 Lqpv, see LICENSE.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Czft
{
    static class Theme
    {
        // Surfaces, darkest first.
        public static readonly Color Bg = Color.FromArgb(12, 11, 20);
        public static readonly Color Bar = Color.FromArgb(9, 8, 15);
        public static readonly Color Panel = Color.FromArgb(24, 22, 36);
        public static readonly Color PanelHot = Color.FromArgb(36, 33, 54);
        public static readonly Color Field = Color.FromArgb(31, 29, 46);
        public static readonly Color FieldLine = Color.FromArgb(60, 56, 84);
        // Lines and text.
        public static readonly Color Line = Color.FromArgb(24, 255, 255, 255);
        public static readonly Color Text = Color.FromArgb(244, 242, 250);
        public static readonly Color Muted = Color.FromArgb(164, 159, 186);
        public static readonly Color Faint = Color.FromArgb(108, 103, 132);
        // The accent: coral, with amber on one side of it and pink on the other (the three make the sunset).
        public static readonly Color Accent = Color.FromArgb(255, 107, 74);
        public static readonly Color Accent2 = Color.FromArgb(255, 176, 86);
        public static readonly Color Pink = Color.FromArgb(255, 61, 129);
        public static readonly Color AccentDim = Color.FromArgb(74, 34, 48);
        public static readonly Color OnAccent = Color.FromArgb(28, 10, 14);
        public static readonly Color Good = Color.FromArgb(74, 222, 128);
        public static readonly Color Warn = Color.FromArgb(251, 191, 36);
        public static readonly Color Bad = Color.FromArgb(244, 96, 108);

        // The sunset across a rectangle (lighter under the mouse). The caller disposes it.
        public static LinearGradientBrush Sun(RectangleF r, float angle = 0f, bool hot = false)
        {
            if (r.Width < 1) r.Width = 1;
            if (r.Height < 1) r.Height = 1;
            var b = new LinearGradientBrush(r, Accent2, Pink, angle);
            Func<Color, Color> lift = c => hot ? Color.FromArgb(c.R + (255 - c.R) / 5, c.G + (255 - c.G) / 5, c.B + (255 - c.B) / 5) : c;
            b.InterpolationColors = new ColorBlend { Colors = new[] { lift(Accent2), lift(Accent), lift(Pink) }, Positions = new[] { 0f, 0.52f, 1f } };
            b.WrapMode = WrapMode.TileFlipXY;
            return b;
        }

        // ---- The typeface ------------------------------------------------------------------------------------
        public const string OwnName = "IBM Plex Sans Arabic";
        static FontFamily plain, semi;
        static PrivateFontCollection keep;
        static bool tried;

        [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr font, uint size, IntPtr reserved, ref uint count);

        // The fonts inside the exe, made known to both of Windows' ways of drawing text. (Their memory is kept
        // for the life of the app: the fonts are read from it as they are used.)
        static void Load()
        {
            if (tried) return;
            tried = true;
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var all = new PrivateFontCollection();
                foreach (string name in new[] { "IBMPlexSansArabic-Regular.ttf", "IBMPlexSansArabic-SemiBold.ttf", "IBMPlexSansArabic-Bold.ttf" })
                    using (var st = asm.GetManifestResourceStream(name))
                    {
                        if (st == null) continue;
                        var data = new byte[st.Length];
                        int got = 0;
                        while (got < data.Length) { int n = st.Read(data, got, data.Length - got); if (n <= 0) break; got += n; }
                        IntPtr mem = Marshal.AllocCoTaskMem(data.Length);
                        Marshal.Copy(data, 0, mem, data.Length);
                        all.AddMemoryFont(mem, data.Length);
                        uint count = 0;
                        AddFontMemResourceEx(mem, (uint)data.Length, IntPtr.Zero, ref count);
                    }
                foreach (var f in all.Families)
                {
                    if (f.Name == OwnName) plain = f;
                    else if (f.Name.EndsWith("SemiBold")) semi = f;
                }
                keep = all;
            }
            catch { plain = semi = null; }
        }

        public static bool HasOwn { get { Load(); return plain != null; } }

        static Font Build(float size, int weight, GraphicsUnit unit)
        {
            Load();
            try
            {
                if (plain != null)
                {
                    if (weight == 1 && semi != null) return new Font(semi, size, FontStyle.Regular, unit);
                    if (weight >= 1 && plain.IsStyleAvailable(FontStyle.Bold)) return new Font(plain, size, FontStyle.Bold, unit);
                    return new Font(plain, size, FontStyle.Regular, unit);
                }
            }
            catch { }
            return new Font("Segoe UI", size, weight >= 1 ? FontStyle.Bold : FontStyle.Regular, unit);
        }

        // A font by its size in pixels. weight: 0 regular, 1 semibold, 2 bold.
        public static Font Make(float px, int weight) { return Build(Math.Max(6f, px), weight, GraphicsUnit.Pixel); }
        public static Font Face(float px, bool bold) { return Make(px, bold ? 1 : 0); }
        // A font for Windows' own controls (dialogs), in points.
        public static Font UiFont(float pt, bool bold) { return Build(pt, bold ? 1 : 0, GraphicsUnit.Point); }

        // The family for big drawn titles (bold is there).
        public static FontFamily Title { get { Load(); return plain ?? FontFamily.GenericSansSerif; } }

        // A family by its name: the app's own, or one of Windows'. owned: the caller disposes it when done.
        public static FontFamily Family(string name, out bool owned)
        {
            Load();
            owned = false;
            if (plain != null && (name == OwnName || name == null)) return plain;
            if (semi != null && name == semi.Name) return semi;
            try { var f = new FontFamily(name); owned = true; return f; }
            catch { }
            if (plain != null) return plain;
            owned = true;
            return new FontFamily("Segoe UI");
        }
    }
}
