// Tex.cs: the pictures of a converted car.
// A model's own pictures (the textures of its parts) are laid side by side on one sheet of 2048 x 2048, the parts'
// texture coordinates are moved to their picture's place on it, and the sheet is written in the form the game
// keeps its textures in (BC1 blocks, ten sizes, the GPU's tile order). The game reads its textures from its own
// database files; the sheet takes the place of one picture of those (a livery picture of the game's, see
// Carriers): the loader hands the sheet's bytes over when the game reads that picture.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Czft
{
    // A picture: red, green, blue, alpha a pixel, the top row first.
    class Pic
    {
        public int W, H; public byte[] D;
        public Pic(int w, int h) { W = w; H = h; D = new byte[w * h * 4]; }
        // One plain colour: nothing to place, any point of it will do.
        public bool Flat { get { return W <= 4 && H <= 4; } }

        public static Pic Colour(double r, double g, double b)
        {
            var p = new Pic(4, 4);
            for (int i = 0; i < 16; i++)
            {
                p.D[i * 4] = (byte)Math.Max(0, Math.Min(255, Math.Round(r * 255)));
                p.D[i * 4 + 1] = (byte)Math.Max(0, Math.Min(255, Math.Round(g * 255)));
                p.D[i * 4 + 2] = (byte)Math.Max(0, Math.Min(255, Math.Round(b * 255)));
                p.D[i * 4 + 3] = 255;
            }
            return p;
        }

        public void Save(string path)
        {
            using (var w = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write)))
            {
                w.Write(0x31434950); w.Write(W); w.Write(H); w.Write(D);
            }
        }

        public static Pic Load(string path)
        {
            if (!File.Exists(path)) return null;
            using (var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read)))
            {
                if (r.ReadInt32() != 0x31434950) return null;
                int w = r.ReadInt32(), h = r.ReadInt32();
                if (w <= 0 || h <= 0 || w > 8192 || h > 8192) return null;
                var p = new Pic(w, h);
                if (r.Read(p.D, 0, p.D.Length) != p.D.Length) return null;
                return p;
            }
        }

        // Half the size each way (each pixel the mean of four; colour weighed by how solid each is).
        public Pic Half()
        {
            int w = Math.Max(1, W / 2), h = Math.Max(1, H / 2);
            var o = new Pic(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int r = 0, g = 0, b = 0, a = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int sx = Math.Min(W - 1, x * 2 + (k & 1)), sy = Math.Min(H - 1, y * 2 + (k >> 1)), s = (sy * W + sx) * 4;
                        int al = D[s + 3];
                        r += D[s] * al; g += D[s + 1] * al; b += D[s + 2] * al; a += al;
                    }
                    int d = (y * w + x) * 4;
                    if (a > 0) { o.D[d] = (byte)(r / a); o.D[d + 1] = (byte)(g / a); o.D[d + 2] = (byte)(b / a); }
                    else { int s = (Math.Min(H - 1, y * 2) * W + Math.Min(W - 1, x * 2)) * 4; o.D[d] = D[s]; o.D[d + 1] = D[s + 1]; o.D[d + 2] = D[s + 2]; }
                    o.D[d + 3] = (byte)((a + 2) / 4);
                }
            return o;
        }

        // How far the pixels stray from the picture's mean colour (0: one colour all over; of 255).
        public double Rough()
        {
            double[] m = Mean();
            if (m == null) return 0;
            int step = Math.Max(1, W * H / 65536);
            double sum = 0; int n = 0;
            for (int i = 0; i < W * H; i += step)
            {
                for (int c = 0; c < 3; c++) { double e = D[i * 4 + c] - m[c] * 255; sum += e * e; }
                n++;
            }
            return Math.Sqrt(sum / Math.Max(1, n * 3));
        }

        // Every pixel solid: what showed through takes the mean colour of the rest (the game draws the sheet solid).
        public void Solid()
        {
            double[] m = Mean() ?? new[] { 0.35, 0.35, 0.35 };
            for (int i = 0; i < W * H; i++)
            {
                int a = D[i * 4 + 3];
                if (a == 255) continue;
                for (int c = 0; c < 3; c++) D[i * 4 + c] = (byte)((D[i * 4 + c] * a + m[c] * 255 * (255 - a)) / 255 + 0.5);
                D[i * 4 + 3] = 255;
            }
        }

        // The mean colour of the solid pixels (0..1 each), or null when nothing is solid.
        public double[] Mean()
        {
            double r = 0, g = 0, b = 0; long n = 0;
            int step = Math.Max(1, W * H / 16384);
            for (int i = 0; i < W * H; i += step)
            {
                if (D[i * 4 + 3] < 128) continue;
                r += D[i * 4]; g += D[i * 4 + 1]; b += D[i * 4 + 2]; n++;
            }
            return n == 0 ? null : new[] { r / n / 255, g / n / 255, b / n / 255 };
        }
    }

    // The sheet: where each picture lies on it, and the sheet's own pixels. Only the stretch of a picture that the
    // model's triangles cover is laid on the sheet; a picture the model lays over and over (a tread, a mesh) is laid
    // as many times as its widest triangle needs, up to four.
    class Sheet
    {
        public const int S = 2048;
        const int Pad = 4, MaxRepeat = 4;
        const double Slack = 0.02;

        class Rect
        {
            public int X, Y, W, H; public bool Flat, Any;
            public int Tris, Beyond;            // its triangles, and those that reach past the picture's first turn
            public double Cap = MaxRepeat;      // the turns of it the sheet holds
            public double Area, Density;        // the surface it covers on the car, and its own pixels a metre there
            public double U0 = double.MaxValue, V0 = double.MaxValue, U1 = double.MinValue, V1 = double.MinValue;
        }

        readonly Dictionary<int, Rect> rects = new Dictionary<int, Rect>();
        public Pic Picture;
        public int Count { get { return rects.Count; } }
        // The pixels a metre of the car's surface the sheet gives (pictures finer than that are made smaller; none
        // is made larger than it is), and how many pictures lie on the sheet smaller than they are.
        public double Density; public int Shrunk;

        static int Floor(double v) { return (int)Math.Floor(v + Slack); }
        static bool Bad(double v) { return double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 30000; }

        // The whole turn of the picture a triangle starts in, along one axis, and how far it reaches from there.
        static bool Span(Piece p, int t, int axis, out int turn, out double lo, out double hi)
        {
            double x = p.UV[p.T[t] * 2 + axis], y = p.UV[p.T[t + 1] * 2 + axis], z = p.UV[p.T[t + 2] * 2 + axis];
            turn = 0; lo = 0; hi = 0;
            if (Bad(x) || Bad(y) || Bad(z)) return false;
            lo = Math.Min(x, Math.Min(y, z)); hi = Math.Max(x, Math.Max(y, z));
            turn = Floor(lo);
            lo = Math.Max(0, lo - turn); hi = hi - turn;
            return true;
        }

        // Places for rectangles on the sheet: each goes into the free space it fits most snugly, and what is left of
        // that space is cut in two. False when one finds no room.
        static bool Pack(List<Rect> rects)
        {
            var free = new List<int[]> { new[] { 0, 0, S, S } };
            foreach (Rect r in rects.OrderByDescending(q => Math.Max(q.W, q.H)).ThenByDescending(q => q.W * q.H))
            {
                int w = r.W + 2 * Pad, h = r.H + 2 * Pad, best = -1, bestFit = int.MaxValue;
                for (int i = 0; i < free.Count; i++)
                {
                    int[] f = free[i];
                    if (f[2] < w || f[3] < h) continue;
                    int fit = Math.Min(f[2] - w, f[3] - h);
                    if (fit < bestFit) { bestFit = fit; best = i; }
                }
                if (best < 0) return false;
                int[] at = free[best];
                free.RemoveAt(best);
                r.X = at[0] + Pad; r.Y = at[1] + Pad;
                int rw = at[2] - w, rh = at[3] - h;
                // cut so that the larger leftover stays whole
                if (rw > rh)
                {
                    if (rw > 0) free.Add(new[] { at[0] + w, at[1], rw, at[3] });
                    if (rh > 0) free.Add(new[] { at[0], at[1] + h, w, rh });
                }
                else
                {
                    if (rh > 0) free.Add(new[] { at[0], at[1] + h, at[2], rh });
                    if (rw > 0) free.Add(new[] { at[0] + w, at[1], rw, h });
                }
            }
            return true;
        }

        // The sheet for the pictures the pieces draw with. load gives picture number n (null when it is gone).
        public static Sheet Make(Func<int, Pic> load, List<Piece> pieces)
        {
            var sheet = new Sheet();
            var pics = new Dictionary<int, Pic>();
            foreach (var p in pieces)
            {
                if (p.Image < 0 || pics.ContainsKey(p.Image)) continue;
                Pic pic = load(p.Image);
                if (pic != null) pics[p.Image] = pic;
            }
            if (pics.Count == 0) return null;
            var order = pics.Keys.OrderBy(k => k).ToList();
            foreach (int k in order) sheet.rects[k] = new Rect { Flat = pics[k].Flat };
            // The stretch of each picture the triangles cover. A picture gets more than one turn of itself only when
            // more than a few of its triangles reach past the first; a stray triangle that reaches further than the
            // sheet holds is left out of the count (it draws with the picture's edge).
            foreach (var p in pieces)
            {
                Rect r;
                if (p.Image < 0 || p.UV == null || !sheet.rects.TryGetValue(p.Image, out r) || r.Flat) continue;
                for (int t = 0; t + 2 < p.T.Length; t += 3)
                {
                    int turn; double lo, hi, lo2, hi2;
                    if (!Span(p, t, 0, out turn, out lo, out hi) || !Span(p, t, 1, out turn, out lo2, out hi2)) continue;
                    r.Tris++;
                    if (Math.Max(hi, hi2) > 1 + 2 * Slack) r.Beyond++;
                }
            }
            foreach (Rect r in sheet.rects.Values) if (r.Beyond * 33 < r.Tris) r.Cap = 1 + 2 * Slack;
            foreach (var p in pieces)
            {
                Rect r;
                if (p.Image < 0 || p.UV == null || !sheet.rects.TryGetValue(p.Image, out r) || r.Flat) continue;
                for (int t = 0; t + 2 < p.T.Length; t += 3)
                {
                    int turn; double lo, hi, lo2, hi2;
                    if (!Span(p, t, 0, out turn, out lo, out hi) || !Span(p, t, 1, out turn, out lo2, out hi2)) continue;
                    if (Math.Max(hi, hi2) > r.Cap + 2 * Slack) continue;
                    r.U0 = Math.Min(r.U0, lo); r.U1 = Math.Max(r.U1, hi); r.Any = true;
                    r.V0 = Math.Min(r.V0, lo2); r.V1 = Math.Max(r.V1, hi2);
                    int a = p.T[t] * 3, b = p.T[t + 1] * 3, c = p.T[t + 2] * 3;
                    double ex = p.P[b] - p.P[a], ey = p.P[b + 1] - p.P[a + 1], ez = p.P[b + 2] - p.P[a + 2];
                    double fx = p.P[c] - p.P[a], fy = p.P[c + 1] - p.P[a + 1], fz = p.P[c + 2] - p.P[a + 2];
                    double nx = ey * fz - ez * fy, ny = ez * fx - ex * fz, nz = ex * fy - ey * fx;
                    r.Area += Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2;
                }
            }
            foreach (int k in order)
            {
                Rect r = sheet.rects[k]; Pic pic = pics[k];
                if (r.Flat) continue;
                if (!r.Any || r.U1 <= r.U0 && r.V1 <= r.V0) { r.Flat = true; continue; }      // no triangle lies on it: its mean colour
                // at least a few pixels each way
                double mu = 4.0 / pic.W, mv = 4.0 / pic.H;
                if (r.U1 - r.U0 < mu) { double c = (r.U0 + r.U1) / 2; r.U0 = c - mu / 2; r.U1 = c + mu / 2; }
                if (r.V1 - r.V0 < mv) { double c = (r.V0 + r.V1) / 2; r.V0 = c - mv / 2; r.V1 = c + mv / 2; }
                r.Density = Math.Sqrt(pic.W * (r.U1 - r.U0) * pic.H * (r.V1 - r.V0) / Math.Max(1e-6, r.Area));
            }
            // sizes: the same pixels a metre of the car's surface for every picture, as many as the sheet has room
            // for; a picture that has fewer of its own stays as it is
            Func<double, bool> fits = density =>
            {
                foreach (int k in order)
                {
                    Rect r = sheet.rects[k]; Pic pic = pics[k];
                    if (r.Flat) { r.W = r.H = 8; continue; }
                    double s = Math.Min(1, density / r.Density);
                    r.W = Math.Max(4, Math.Min(S - 2 * Pad, (int)Math.Ceiling(pic.W * (r.U1 - r.U0) * s)));
                    r.H = Math.Max(4, Math.Min(S - 2 * Pad, (int)Math.Ceiling(pic.H * (r.V1 - r.V0) * s)));
                }
                return Pack(order.Select(k => sheet.rects[k]).ToList());
            };
            double finest = 0;
            foreach (int k in order) if (!sheet.rects[k].Flat) finest = Math.Max(finest, sheet.rects[k].Density);
            double scale = finest;
            if (!fits(finest))
            {
                double lo = 0, hi = finest;
                for (int i = 0; i < 24; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (fits(mid)) lo = mid; else hi = mid;
                }
                scale = lo;
                if (!fits(scale)) return null;
            }
            sheet.Density = scale;
            foreach (int k in order) if (!sheet.rects[k].Flat && sheet.rects[k].Density > scale * 1.001) sheet.Shrunk++;
            // pixels
            var sh = new Pic(S, S);
            double mr = 0, mg = 0, mb = 0; int mn = 0;
            foreach (int k in order)
            {
                double[] m = pics[k].Mean();
                if (m == null) continue;
                mr += m[0]; mg += m[1]; mb += m[2]; mn++;
            }
            byte br = (byte)(mn == 0 ? 96 : mr / mn * 255), bg = (byte)(mn == 0 ? 96 : mg / mn * 255), bb = (byte)(mn == 0 ? 96 : mb / mn * 255);
            for (int i = 0; i < S * S; i++) { sh.D[i * 4] = br; sh.D[i * 4 + 1] = bg; sh.D[i * 4 + 2] = bb; sh.D[i * 4 + 3] = 255; }
            foreach (int k in order)
            {
                Rect r = sheet.rects[k]; Pic pic = pics[k];
                if (r.Flat)
                {
                    double[] m = pic.Mean() ?? new[] { 0.4, 0.4, 0.4 };
                    for (int y = -Pad; y < r.H + Pad; y++)
                        for (int x = -Pad; x < r.W + Pad; x++)
                        {
                            int dx = r.X + x, dy = r.Y + y;
                            if (dx < 0 || dy < 0 || dx >= S || dy >= S) continue;
                            int d = (dy * S + dx) * 4;
                            sh.D[d] = (byte)(m[0] * 255 + 0.5); sh.D[d + 1] = (byte)(m[1] * 255 + 0.5); sh.D[d + 2] = (byte)(m[2] * 255 + 0.5); sh.D[d + 3] = 255;
                        }
                    continue;
                }
                double du = r.U1 - r.U0, dv = r.V1 - r.V0;
                // a picture much larger than its place: halved first, so every pixel of it counts
                while (pic.W > 1 && pic.H > 1 && pic.W * du >= 2 * r.W && pic.H * dv >= 2 * r.H) pic = pic.Half();
                for (int y = -Pad; y < r.H + Pad; y++)
                {
                    int dy = r.Y + y;
                    if (dy < 0 || dy >= S) continue;
                    double v = r.V0 + Math.Max(0, Math.Min(1, (y + 0.5) / r.H)) * dv;
                    double fv = (v - Math.Floor(v)) * pic.H - 0.5;
                    for (int x = -Pad; x < r.W + Pad; x++)
                    {
                        int dx = r.X + x;
                        if (dx < 0 || dx >= S) continue;
                        double u = r.U0 + Math.Max(0, Math.Min(1, (x + 0.5) / r.W)) * du;
                        double fu = (u - Math.Floor(u)) * pic.W - 0.5;
                        Sample(pic, fu, fv, sh.D, (dy * S + dx) * 4);
                    }
                }
            }
            sheet.Picture = sh;
            return sheet;
        }

        // One pixel of a picture between its pixels, the picture going round at its edges.
        static void Sample(Pic p, double fx, double fy, byte[] to, int at)
        {
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            double tx = fx - x0, ty = fy - y0;
            double r = 0, g = 0, b = 0, a = 0;
            for (int k = 0; k < 4; k++)
            {
                int x = ((x0 + (k & 1)) % p.W + p.W) % p.W, y = ((y0 + (k >> 1)) % p.H + p.H) % p.H;
                double w = ((k & 1) == 0 ? 1 - tx : tx) * ((k >> 1) == 0 ? 1 - ty : ty);
                int s = (y * p.W + x) * 4;
                double al = p.D[s + 3] * w;
                r += p.D[s] * al; g += p.D[s + 1] * al; b += p.D[s + 2] * al; a += al;
            }
            if (a > 0.5) { to[at] = (byte)Math.Min(255, r / a + 0.5); to[at + 1] = (byte)Math.Min(255, g / a + 0.5); to[at + 2] = (byte)Math.Min(255, b / a + 0.5); }
            to[at + 3] = (byte)Math.Min(255, a + 0.5);
        }

        // The piece's texture coordinates become the sheet's (once). A triangle takes the whole turn of the picture it
        // starts in, so a vertex shared by triangles on different turns becomes one vertex for each.
        public void Apply(Piece p)
        {
            if (p.OnSheet) return;
            p.OnSheet = true;
            int nv = p.Verts;
            Rect r = null;
            if (p.Image >= 0) rects.TryGetValue(p.Image, out r);
            bool known = r != null;
            if (r == null) r = rects[rects.Keys.Min()];
            if (r.Flat || p.UV == null || !known)
            {
                var flat = new double[nv * 2];
                for (int i = 0; i < nv; i++) { flat[i * 2] = (r.X + r.W / 2.0) / S; flat[i * 2 + 1] = (r.Y + r.H / 2.0) / S; }
                p.UV = flat;
                return;
            }
            double du = r.U1 - r.U0, dv = r.V1 - r.V0;
            var index = new Dictionary<long, int>();
            var P = new List<double>(nv * 3); var N = p.N != null ? new List<double>(nv * 3) : null; var UV = new List<double>(nv * 2);
            var T = new int[p.T.Length];
            for (int t = 0; t + 2 < p.T.Length; t += 3)
            {
                int bu, bv; double lo, hi;
                Span(p, t, 0, out bu, out lo, out hi);
                Span(p, t, 1, out bv, out lo, out hi);
                for (int k = 0; k < 3; k++)
                {
                    int v = p.T[t + k], ni;
                    long key = ((long)v << 32) | (uint)(((bu + 32768) << 16) | ((bv + 32768) & 0xFFFF));
                    if (!index.TryGetValue(key, out ni))
                    {
                        ni = index.Count; index[key] = ni;
                        P.Add(p.P[v * 3]); P.Add(p.P[v * 3 + 1]); P.Add(p.P[v * 3 + 2]);
                        if (N != null) { N.Add(p.N[v * 3]); N.Add(p.N[v * 3 + 1]); N.Add(p.N[v * 3 + 2]); }
                        double u = p.UV[v * 2] - bu, w = p.UV[v * 2 + 1] - bv;
                        if (Bad(u)) u = r.U0;
                        if (Bad(w)) w = r.V0;
                        double px = Math.Max(0.5, Math.Min(r.W - 0.5, (u - r.U0) / du * r.W)), py = Math.Max(0.5, Math.Min(r.H - 0.5, (w - r.V0) / dv * r.H));
                        UV.Add((r.X + px) / S); UV.Add((r.Y + py) / S);
                    }
                    T[t + k] = ni;
                }
            }
            p.P = P.ToArray(); p.N = N != null ? N.ToArray() : null; p.UV = UV.ToArray(); p.T = T;
        }
    }

    // A 2048 x 2048 picture as the game keeps one: BC1 blocks (8 bytes for 4 x 4 pixels), ten sizes, the blocks in
    // the GPU's tile order (found on the game's own livery pictures, which decode cleanly with it).
    static class GameTex
    {
        public const int Size = 0x2b0000;
        static readonly int[] XBits = { 1, 4, 8, 64, 256, 1024, 4096 }, YBits = { 2, 16, 32, 128, 512, 2048 };
        const int TileW = 128, TileH = 64;
        // a size: where it starts, blocks a row, and for the small ones packed in the first tile their place there
        static readonly int[][] Mips = {
            new[] { 0xb0000, 512, -1, -1 }, new[] { 0x30000, 256, -1, -1 }, new[] { 0x10000, 128, -1, -1 }, new[] { 0, 64, 64, 0 }, new[] { 0, 32, 0, 32 },
            new[] { 0, 16, 32, 0 }, new[] { 0, 8, 0, 16 }, new[] { 0, 4, 16, 0 }, new[] { 0, 2, 8, 8 }, new[] { 0, 1, 0, 12 } };

        static int Swizzle(int x, int y)
        {
            int o = 0;
            for (int i = 0; i < XBits.Length; i++) if ((x >> i & 1) != 0) o |= XBits[i];
            for (int i = 0; i < YBits.Length; i++) if ((y >> i & 1) != 0) o |= YBits[i];
            return o;
        }

        static int Offset(int mip, int bx, int by)
        {
            int[] m = Mips[mip];
            if (m[2] >= 0) return Swizzle(bx + m[2], by + m[3]) * 8;
            int tilesX = (m[1] + TileW - 1) / TileW;
            int tile = (by / TileH) * tilesX + bx / TileW;
            return m[0] + tile * TileW * TileH * 8 + Swizzle(bx % TileW, by % TileH) * 8;
        }

        public static byte[] Build(Pic sheet)
        {
            if (sheet.W != Sheet.S || sheet.H != Sheet.S) throw new Failure("ورقة الصور مو بمقاسها");
            var res = new byte[Size];
            Pic level = sheet;
            var px = new byte[64]; var block = new byte[8];
            for (int mip = 0; mip < Mips.Length; mip++)
            {
                int w = level.W, h = level.H, bw = (w + 3) / 4, bh = (h + 3) / 4;
                for (int by = 0; by < bh; by++)
                    for (int bx = 0; bx < bw; bx++)
                    {
                        for (int k = 0; k < 16; k++)
                        {
                            int x = Math.Min(w - 1, bx * 4 + k % 4), y = Math.Min(h - 1, by * 4 + k / 4);
                            Buffer.BlockCopy(level.D, (y * w + x) * 4, px, k * 4, 4);
                        }
                        Bc1(px, block);
                        Buffer.BlockCopy(block, 0, res, Offset(mip, bx, by), 8);
                    }
                if (mip + 1 < Mips.Length) level = level.Half();
            }
            return res;
        }

        // One BC1 block: two 5:6:5 colours and 2-bit choices. All solid: four colours on the line between them.
        // With clear pixels (alpha under half): three colours, the fourth choice clear.
        static void Bc1(byte[] px, byte[] to)
        {
            int n = 0;
            var solid = new int[16];
            for (int k = 0; k < 16; k++) if (px[k * 4 + 3] >= 128) solid[n++] = k;
            if (n == 0) { to[0] = to[1] = to[2] = to[3] = 0; to[4] = to[5] = to[6] = to[7] = 0xff; return; }
            bool clear = n < 16;
            // the two ends of the colours' main line (the leading direction of their spread)
            var mean = new double[3];
            for (int i = 0; i < n; i++) for (int c = 0; c < 3; c++) mean[c] += px[solid[i] * 4 + c];
            for (int c = 0; c < 3; c++) mean[c] = Math.Floor(mean[c] / n);
            var cov = new double[9];
            for (int i = 0; i < n; i++)
                for (int a = 0; a < 3; a++)
                    for (int b = 0; b < 3; b++) cov[a * 3 + b] += (px[solid[i] * 4 + a] - mean[a]) * (px[solid[i] * 4 + b] - mean[b]);
            var dir = new double[3];
            int widest = 0;
            for (int c = 1; c < 3; c++) if (cov[c * 3 + c] > cov[widest * 3 + widest]) widest = c;
            dir[widest] = 1;
            for (int it = 0; it < 12; it++)
            {
                double x = cov[0] * dir[0] + cov[1] * dir[1] + cov[2] * dir[2], y = cov[3] * dir[0] + cov[4] * dir[1] + cov[5] * dir[2], z = cov[6] * dir[0] + cov[7] * dir[1] + cov[8] * dir[2];
                double len = Math.Sqrt(x * x + y * y + z * z);
                if (len == 0) break;
                dir[0] = x / len; dir[1] = y / len; dir[2] = z / len;
            }
            double lo = double.MaxValue, hi = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                double t = 0;
                for (int c = 0; c < 3; c++) t += (px[solid[i] * 4 + c] - mean[c]) * dir[c];
                if (t < lo) lo = t;
                if (t > hi) hi = t;
            }
            var e0 = new int[3]; var e1 = new int[3];
            for (int c = 0; c < 3; c++)
            {
                e0[c] = (int)Math.Max(0, Math.Min(255, Math.Round(mean[c] + hi * dir[c])));
                e1[c] = (int)Math.Max(0, Math.Min(255, Math.Round(mean[c] + lo * dir[c])));
            }
            int c0 = ((e0[0] * 31 + 127) / 255) << 11 | ((e0[1] * 63 + 127) / 255) << 5 | ((e0[2] * 31 + 127) / 255);
            int c1 = ((e1[0] * 31 + 127) / 255) << 11 | ((e1[1] * 63 + 127) / 255) << 5 | ((e1[2] * 31 + 127) / 255);
            // four colours while the first is the greater; three and a clear one otherwise
            if ((c0 < c1) != clear) { int s = c0; c0 = c1; c1 = s; }
            if (!clear && c0 == c1)
            {
                // one colour: the first index on every pixel (equal ends would read as the three-colour form)
                Zft.Put16(to, 0, c0); Zft.Put16(to, 2, c1);
                to[4] = to[5] = to[6] = to[7] = 0;
                return;
            }
            var pal = new int[12];
            Wide(c0, pal, 0); Wide(c1, pal, 3);
            bool four = c0 > c1;
            for (int c = 0; c < 3; c++)
            {
                if (four) { pal[6 + c] = (2 * pal[c] + pal[3 + c]) / 3; pal[9 + c] = (pal[c] + 2 * pal[3 + c]) / 3; }
                else { pal[6 + c] = (pal[c] + pal[3 + c]) / 2; pal[9 + c] = 0; }
            }
            int colours = four ? 4 : 3;
            uint bits = 0;
            for (int k = 0; k < 16; k++)
            {
                int pick = 3;
                if (px[k * 4 + 3] >= 128)
                {
                    int best = int.MaxValue;
                    for (int i = 0; i < colours; i++)
                    {
                        int dr = px[k * 4] - pal[i * 3], dg = px[k * 4 + 1] - pal[i * 3 + 1], db = px[k * 4 + 2] - pal[i * 3 + 2];
                        int d = dr * dr + dg * dg + db * db;
                        if (d < best) { best = d; pick = i; }
                    }
                }
                bits |= (uint)pick << (2 * k);
            }
            Zft.Put16(to, 0, c0); Zft.Put16(to, 2, c1); Zft.Put32(to, 4, bits);
        }

        static void Wide(int c, int[] to, int at)
        {
            int r = c >> 11, g = c >> 5 & 63, b = c & 31;
            to[at] = r << 3 | r >> 2; to[at + 1] = g << 2 | g >> 4; to[at + 2] = b << 3 | b >> 2;
        }
    }

    // The game's pictures a sheet may take the place of (GTA VI Xbox 1.0.2.1): livery pictures of 2048 x 2048 in the
    // vehicles' two "loose" texture databases, each read in four pieces. A line: the picture's name, its database,
    // then its pieces as file offset : compressed bytes : unpacked bytes : place in the texture. (The livery that
    // draws with a picture taken here shows the converted car's sheet instead, on whichever car wears it.)
    static class Carriers
    {
        static readonly string[] Table = {
            "093385e528e6a3b4 0 1d7d400:700:10000:0 1d7db00:e00:20000:65536 1d7e900:2d00:80000:196608 1d81600:8a00:200000:720896",
            "1991db4c0c4656bc 0 5874100:6b00:10000:0 587ac00:ed00:20000:65536 5889900:2cf00:80000:196608 58b6800:83900:200000:720896",
            "37d959e1f00747ca 0 bb4e600:2f00:10000:0 bb51500:6000:20000:65536 bb57500:11b00:80000:196608 bb69000:30c00:200000:720896",
            "5ace33c73adda184 0 1301a500:1400:10000:0 1301b900:1f00:20000:65536 1301d800:5300:80000:196608 13022b00:e500:200000:720896",
            "69e4526ba9be72cc 0 161e5d00:1c00:10000:0 161e7900:2a00:20000:65536 161ea300:6d00:80000:196608 161f1000:10000:200000:720896",
            "7599c1a4d08b6ff4 0 17fef800:7500:10000:0 17ff6d00:10c00:20000:65536 18007900:35700:80000:196608 1803d000:a3b00:200000:720896",
            "8911f26e68d2824c 0 1bb03900:5f00:10000:0 1bb09800:c700:20000:65536 1bb15f00:25c00:80000:196608 1bb3bb00:75c00:200000:720896",
            "9b3bc532e3c8fb3a 0 1ff5af00:7700:10000:0 1ff62600:11100:20000:65536 1ff73700:36900:80000:196608 1ffaa000:a5100:200000:720896",
            "b3656a7b3d159e50 0 24c64700:2a00:10000:0 24c67100:3200:20000:65536 24c6a300:6600:80000:196608 24c70900:d400:200000:720896",
            "c41f7e08431982d4 0 27f28300:6200:10000:0 27f2e500:dc00:20000:65536 27f3c100:2af00:80000:196608 27f67000:82d00:200000:720896",
            "dc6d2b504bbc570a 0 2bc35900:3d00:10000:0 2bc39600:7300:20000:65536 2bc40900:14800:80000:196608 2bc55100:3a400:200000:720896",
            "f04c4088b233e09c 0 2f369b00:6e00:10000:0 2f370900:12200:20000:65536 2f382b00:41500:80000:196608 2f3c4000:edf00:200000:720896",
            "fdd951dcc5317672 0 31991d00:6900:10000:0 31998600:e900:20000:65536 319a6f00:2ca00:80000:196608 319d3900:84f00:200000:720896",
            "22cd9a359843ec31 1 78e5f00:5700:10000:0 78eb600:c300:20000:65536 78f7900:24100:80000:196608 791ba00:64f00:200000:720896",
            "3c30cf21e4143ce7 1 cf59500:6e00:10000:0 cf60300:10b00:20000:65536 cf70e00:2f200:80000:196608 cfa0000:81600:200000:720896",
            "4c573bd0d58df93f 1 10f6c400:8200:10000:0 10f74600:13300:20000:65536 10f87900:3bd00:80000:196608 10fc3600:aea00:200000:720896",
            "5ede72f0eda3502f 1 151ef500:5e00:10000:0 151f5300:d500:20000:65536 15202800:2b800:80000:196608 1522e000:86300:200000:720896",
            "7933eb0cfc83047d 1 1a5bc000:3800:10000:0 1a5bf800:5c00:20000:65536 1a5c5400:ee00:80000:196608 1a5d4200:25e00:200000:720896",
            "918dc81910fd12e9 1 1f327d00:7b00:10000:0 1f32f800:12b00:20000:65536 1f342300:3cd00:80000:196608 1f37f000:bff00:200000:720896",
            "a1480208af3b0b9b 1 2261fe00:2400:10000:0 22622200:3f00:20000:65536 22626100:a700:80000:196608 22630800:1a500:200000:720896",
            "ae2888e2e92c9979 1 26120500:6600:10000:0 26126b00:12000:20000:65536 26138b00:47500:80000:196608 26180000:11a500:200000:720896",
            "c3512eab783b15fb 1 2a105f00:8800:10000:0 2a10e700:10700:20000:65536 2a11ee00:27500:80000:196608 2a146300:5dd00:200000:720896",
            "d6391c2d3e3899bb 1 2d567e00:7700:10000:0 2d56f500:10300:20000:65536 2d57f800:30f00:80000:196608 2d5b0700:8c900:200000:720896",
            "e615de742b43a8b3 1 30b44f00:7800:10000:0 30b4c700:14400:20000:65536 30b60b00:4b500:80000:196608 30bac000:11c500:200000:720896",
        };

        public class Carrier
        {
            public ulong Name; public long[] Offset; public int[] Packed, Size, Place;
        }

        public static List<Carrier> All()
        {
            var res = new List<Carrier>();
            foreach (string line in Table)
            {
                string[] w = line.Split(' ');
                var c = new Carrier { Name = Convert.ToUInt64(w[0], 16) };
                int n = w.Length - 2;
                c.Offset = new long[n]; c.Packed = new int[n]; c.Size = new int[n]; c.Place = new int[n];
                for (int i = 0; i < n; i++)
                {
                    string[] f = w[i + 2].Split(':');
                    c.Offset[i] = Convert.ToInt64(f[0], 16); c.Packed[i] = Convert.ToInt32(f[1], 16); c.Size[i] = Convert.ToInt32(f[2], 16); c.Place[i] = int.Parse(f[3]);
                }
                res.Add(c);
            }
            return res;
        }

        // The pictures the picture files of other cars in these folders have taken.
        static HashSet<ulong> Taken(IEnumerable<string> dirs, string own)
        {
            var res = new HashSet<ulong>();
            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*.ctex", SearchOption.AllDirectories))
                {
                    if (string.Equals(Path.GetFileName(f), own, StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        using (var r = new BinaryReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read)))
                        {
                            if (r.ReadInt32() != 0x58545A43 || r.ReadInt32() != 1) continue;
                            int n = r.ReadInt32();
                            for (int i = 0; i < n && i < 64; i++)
                            {
                                res.Add(r.ReadUInt64());
                                int pieces = r.ReadInt32(), bytes = r.ReadInt32();
                                r.BaseStream.Seek(pieces * 24L + bytes, SeekOrigin.Current);
                            }
                        }
                    }
                    catch (IOException) { }
                }
            }
            return res;
        }

        // A picture for the car's sheet: one no other car's file in those folders has, the same one each time for
        // the same car while it is free.
        public static Carrier Pick(IEnumerable<string> dirs, string car)
        {
            List<Carrier> all = All();
            HashSet<ulong> taken = Taken(dirs, car + ".ctex");
            uint h = 2166136261;
            foreach (char ch in car.ToLowerInvariant()) h = (h ^ ch) * 16777619;
            for (int i = 0; i < all.Count; i++)
            {
                Carrier c = all[(int)((h + (uint)i) % (uint)all.Count)];
                if (!taken.Contains(c.Name)) return c;
            }
            throw new Failure("كل أماكن الصور في اللعبة مأخوذة من سيارات محوّلة ثانية (" + all.Count + "): شيل سيارة منها");
        }

        // The picture file the loader reads (carloader's tex.rs says its layout).
        public static void Write(string path, Carrier c, byte[] tex)
        {
            using (var w = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write)))
            {
                w.Write(0x58545A43); w.Write(1); w.Write(1);
                w.Write(c.Name); w.Write(c.Offset.Length); w.Write(tex.Length);
                for (int i = 0; i < c.Offset.Length; i++)
                {
                    w.Write(c.Offset[i]); w.Write(c.Packed[i]); w.Write(c.Size[i]); w.Write(c.Place[i]); w.Write(0);
                }
                w.Write(tex);
            }
        }
    }
}
