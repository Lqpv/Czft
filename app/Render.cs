// Render.cs: draws car pieces to a picture (the preview, which the window turns with the mouse), with a depth buffer,
// soft shading and dark outlines where one piece stands in front of another.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Czft
{
    // One coloured mesh of a preview. The engine writes them to a file, the window draws them.
    class Solid
    {
        public Color Colour; public double[] P, N; public int[] T;
        public bool Off;                    // not drawn: a piece of the game car the user took out

        public static void Save(string path, List<Solid> all)
        {
            using (var w = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write)))
            {
                w.Write(0x31565A43); w.Write(all.Count);                        // "CZV1"
                foreach (var s in all)
                {
                    w.Write(s.Colour.ToArgb()); w.Write(s.P.Length / 3); w.Write(s.T.Length); w.Write(s.N != null);
                    var f = new float[s.P.Length];
                    for (int i = 0; i < f.Length; i++) f[i] = (float)s.P[i];
                    var raw = new byte[f.Length * 4];
                    Buffer.BlockCopy(f, 0, raw, 0, raw.Length); w.Write(raw);
                    if (s.N != null)
                    {
                        for (int i = 0; i < f.Length; i++) f[i] = (float)s.N[i];
                        Buffer.BlockCopy(f, 0, raw, 0, raw.Length); w.Write(raw);
                    }
                    raw = new byte[s.T.Length * 4];
                    Buffer.BlockCopy(s.T, 0, raw, 0, raw.Length); w.Write(raw);
                }
            }
        }

        public static List<Solid> Load(string path)
        {
            var all = new List<Solid>();
            using (var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)))
            {
                if (r.ReadInt32() != 0x31565A43) throw new InvalidDataException("not a preview file");
                int count = r.ReadInt32();
                for (int k = 0; k < count; k++)
                {
                    var s = new Solid { Colour = Color.FromArgb(r.ReadInt32()) };
                    int nv = r.ReadInt32(), nt = r.ReadInt32(); bool normals = r.ReadBoolean();
                    var f = new float[nv * 3];
                    Buffer.BlockCopy(r.ReadBytes(nv * 12), 0, f, 0, nv * 12);
                    s.P = new double[nv * 3];
                    for (int i = 0; i < f.Length; i++) s.P[i] = f[i];
                    if (normals)
                    {
                        Buffer.BlockCopy(r.ReadBytes(nv * 12), 0, f, 0, nv * 12);
                        s.N = new double[nv * 3];
                        for (int i = 0; i < f.Length; i++) s.N[i] = f[i];
                    }
                    s.T = new int[nt];
                    Buffer.BlockCopy(r.ReadBytes(nt * 4), 0, s.T, 0, nt * 4);
                    all.Add(s);
                }
            }
            return all;
        }
    }

    // What the preview shows, and from where: the window turns it with the mouse.
    class Scene
    {
        public List<Solid> Solids = new List<Solid>();
        // The collision shape (Collide.cs) and how it shows: 0 not, 1 over the body, 2 alone.
        public List<Solid> Hit = new List<Solid>(); public int HitMode;
        // The groups (Bay.Group) of the first solids, which are what stays of the game car, and the hiding of those
        // the user took out.
        public List<string> Kept = new List<string>();
        // The new body's solids start at ModelFrom; NoModel leaves them out, to see what stays of the game car.
        public int ModelFrom = int.MaxValue; public bool NoModel;
        // The whole game car as it is, and Whole: the picture shows it in place of the new body and of what stays.
        public List<Solid> Stock = new List<Solid>(); public bool Whole;
        bool Shown(int k) { return Whole && Stock.Count > 0 ? k >= Kept.Count && k < ModelFrom : !(NoModel && k >= ModelFrom); }
        // Edit: the pieces the user took out still show, red and see-through, so a click brings them back.
        public bool Edit;
        public Shot Last;                       // the camera of the last picture: to find what a click is on
        static readonly Color Gone = Color.FromArgb(120, 235, 70, 70);

        // The box of the collision shape's body (the green pieces), or false without one.
        public bool HitBox(out double[] lo, out double[] hi)
        {
            lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; hi = new[] { double.MinValue, double.MinValue, double.MinValue };
            bool any = false;
            foreach (var s in Hit)
            {
                if (s.Colour.G != 220) continue;
                for (int i = 0; i + 2 < s.P.Length; i += 3)
                    for (int a = 0; a < 3; a++) { lo[a] = Math.Min(lo[a], s.P[i + a]); hi[a] = Math.Max(hi[a], s.P[i + a]); }
                any = true;
            }
            return any;
        }

        // The piece of the game car under a point of the last picture (its number among the solids), or -1: nothing
        // there, or the new body is in front of it.
        public int Pick(double px, double py)
        {
            if (Last == null || HitMode == 2 || (Whole && Stock.Count > 0)) return -1;
            double[] o, d; Last.Ray(px, py, out o, out d);
            double best = double.MaxValue; int hit = -1;
            for (int k = 0; k < Solids.Count && !(NoModel && k >= ModelFrom); k++)
            {
                var s = Solids[k]; bool kept = k < Kept.Count;
                if (s.Off && !(kept && Edit)) continue;
                if (!kept && s.Colour.A < 255) continue;            // glass does not hide what is behind it
                double[] P = s.P; int[] T = s.T;
                for (int t = 0; t + 2 < T.Length; t += 3)
                {
                    int a = T[t] * 3, b = T[t + 1] * 3, c = T[t + 2] * 3;
                    double e1x = P[b] - P[a], e1y = P[b + 1] - P[a + 1], e1z = P[b + 2] - P[a + 2];
                    double e2x = P[c] - P[a], e2y = P[c + 1] - P[a + 1], e2z = P[c + 2] - P[a + 2];
                    double hx = d[1] * e2z - d[2] * e2y, hy = d[2] * e2x - d[0] * e2z, hz = d[0] * e2y - d[1] * e2x;
                    double det = e1x * hx + e1y * hy + e1z * hz;
                    if (det > -1e-12 && det < 1e-12) continue;
                    double f = 1 / det, sx = o[0] - P[a], sy = o[1] - P[a + 1], sz = o[2] - P[a + 2];
                    double u = f * (sx * hx + sy * hy + sz * hz);
                    if (u < 0 || u > 1) continue;
                    double qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
                    double v = f * (d[0] * qx + d[1] * qy + d[2] * qz);
                    if (v < 0 || u + v > 1) continue;
                    double dist = f * (e2x * qx + e2y * qy + e2z * qz);
                    if (dist > 0.01 && dist < best) { best = dist; hit = kept ? k : -1; }
                }
            }
            return hit;
        }
        public void Hide(HashSet<string> dropped)
        {
            for (int k = 0; k < Kept.Count && k < Solids.Count; k++) Solids[k].Off = dropped.Contains(Kept[k]);
        }
        // The game car's engine room (Bay.cs): the first solids are what stays of the game car, kept here as they
        // stand in the game car, and set again with every change of the user's.
        public BayPlan Bay; public List<KeyValuePair<double, byte[]>> BayParts; public List<double[]> BayFrom;

        public void SetBay(double extra)
        {
            if (Bay == null) return;
            for (int k = 0; k < BayParts.Count && k < Solids.Count; k++)
            {
                double[] from = BayFrom[k], to = Solids[k].P; byte[] kinds = BayParts[k].Value;
                for (int i = 0; i < kinds.Length && i * 3 + 2 < to.Length; i++)
                    to[i * 3 + 2] = Czft.Bay.Z(Bay, kinds[i], from[i * 3 + 2], BayParts[k].Key, extra, true);
            }
        }
        public double[] Lo, Hi;                 // the bulk of the car: what the picture frames
        public double[] BoxLo, BoxHi;           // the game car's own box (what the new body collides as), or null
        public double Ground;
        public double Yaw = 45, Pitch = 20;     // degrees: 0, 0 looks at the car's right side, its front to the right
        public static readonly Color Back = Color.FromArgb(22, 24, 34);

        // Points of the car's bulk, to frame the picture by what is really there (a box's corners stand far out of a
        // car seen from a corner).
        public double[] Fit;               // the points the camera holds in the picture; kept from the picture before when only the size changed
        double[] Sample()
        {
            int total = Solids.Sum(s => s.P.Length / 3), step = Math.Max(1, total / 5000);
            var pts = new List<double>();
            foreach (var s in Solids)
                for (int i = 0; i < s.P.Length / 3; i += step)
                {
                    double x = s.P[i * 3], y = s.P[i * 3 + 1], z = s.P[i * 3 + 2];
                    if (x < Lo[0] - 0.02 || x > Hi[0] + 0.02 || y < Lo[1] - 0.02 || y > Hi[1] + 0.02 || z < Lo[2] - 0.02 || z > Hi[2] + 0.02) continue;
                    pts.Add(x); pts.Add(y); pts.Add(z);
                }
            foreach (int i in Enumerable.Range(0, 8))        // and the corners of its footprint, so the wheels stay in
            {
                if ((i & 4) != 0) continue;
                pts.Add((i & 1) != 0 ? Hi[0] : Lo[0]); pts.Add((i & 2) != 0 ? Hi[1] : Lo[1]); pts.Add(Lo[2]);
            }
            return pts.ToArray();
        }

        // The picture, and with lines the twelve edges of the game car's box in it.
        public Bitmap Render(int width, int height, bool fine, List<PointF[]> lines)
        {
            var shot = new Shot(width, height, Back, fine ? 2 : 1);
            double[] mid = { (Lo[0] + Hi[0]) / 2, (Lo[1] + Hi[1]) / 2, (Lo[2] + Hi[2]) / 2 };
            double yr = Yaw * Math.PI / 180, pr = Pitch * Math.PI / 180;
            double[] dir = { Math.Cos(yr) * Math.Cos(pr), Math.Sin(yr) * Math.Cos(pr), Math.Sin(pr) };
            if (Fit == null) Fit = Sample();
            for (double d = 2.5; d < 90; d *= 1.02)
            {
                shot.Look(new[] { mid[0] + dir[0] * d, mid[1] + dir[1] * d, mid[2] + dir[2] * d }, mid);
                shot.Lens(34);
                if (shot.Holds(Fit, 0.05, 0.1, 0.05)) break;
            }
            // what is see-through (a colour with alpha: the glass) goes on last, so the cabin shows behind it and the
            // outlines are those of the solid pieces
            if (HitMode != 2) for (int k = 0; k < Solids.Count; k++) { var s = Solids[k]; if (Shown(k) && s.Colour.A == 255 && !s.Off) shot.Draw(s.P, s.N, s.T, k < Kept.Count && NoModel ? Color.FromArgb(150, 156, 172) : s.Colour); }
            if (HitMode != 2 && Whole) foreach (var s in Stock) if (s.Colour.A == 255) shot.Draw(s.P, s.N, s.T, s.Colour);
            if (HitMode == 2) foreach (var s in Hit) if (s.Colour.A > 100) shot.Draw(s.P, s.N, s.T, Color.FromArgb(255, s.Colour));
            shot.Outline();
            double m = 0.7;
            shot.Draw(new[] { Lo[0] - m, Lo[1] - m, Ground, Hi[0] + m, Lo[1] - m, Ground, Hi[0] + m, Hi[1] + m, Ground, Lo[0] - m, Hi[1] + m, Ground },
                new double[] { 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 }, new[] { 0, 1, 2, 0, 2, 3 }, Color.FromArgb(44, 47, 62));
            if (HitMode != 2) for (int k = 0; k < Solids.Count; k++) { var s = Solids[k]; if (Shown(k) && s.Colour.A < 255 && !s.Off) shot.Draw(s.P, s.N, s.T, s.Colour); }
            if (HitMode != 2 && Whole) foreach (var s in Stock) if (s.Colour.A < 255) shot.Draw(s.P, s.N, s.T, s.Colour);
            if (Edit && HitMode != 2 && !(Whole && Stock.Count > 0)) for (int k = 0; k < Kept.Count && k < Solids.Count; k++) { var s = Solids[k]; if (s.Off) shot.Draw(s.P, s.N, s.T, Gone); }
            if (HitMode == 1) foreach (var s in Hit) shot.Draw(s.P, s.N, s.T, s.Colour);
            Last = shot;
            if (lines != null && BoxLo != null)
            {
                int[][] edges = { new[] { 0, 1 }, new[] { 1, 3 }, new[] { 3, 2 }, new[] { 2, 0 }, new[] { 4, 5 }, new[] { 5, 7 }, new[] { 7, 6 }, new[] { 6, 4 },
                    new[] { 0, 4 }, new[] { 1, 5 }, new[] { 2, 6 }, new[] { 3, 7 } };
                var c = new PointF[8]; var ok = new bool[8];
                for (int i = 0; i < 8; i++)
                    ok[i] = shot.Project(new[] { (i & 1) != 0 ? BoxHi[0] : BoxLo[0], (i & 2) != 0 ? BoxHi[1] : BoxLo[1], (i & 4) != 0 ? BoxHi[2] : BoxLo[2] }, out c[i]);
                foreach (var e in edges) if (ok[e[0]] && ok[e[1]]) lines.Add(new[] { c[e[0]], c[e[1]] });
            }
            return shot.Picture();
        }
    }

    class Shot
    {
        readonly int w, h, ss;
        readonly int[] px;
        readonly float[] depth;
        double[] eye = { 10, 0, 0 }, right = { 0, 1, 0 }, up = { 0, 0, 1 }, fwd = { -1, 0, 0 };
        bool ortho = true;
        double zoom = 100;                  // pixels a metre (ortho), or the focal length in pixels
        readonly int back;

        public Shot(int width, int height, Color background, int supersample = 2)
        {
            ss = supersample; w = width * ss; h = height * ss;
            px = new int[w * h]; depth = new float[w * h];
            back = background.ToArgb();
            for (int i = 0; i < px.Length; i++) { px[i] = back; depth[i] = float.MaxValue; }
        }

        public void Look(double[] from, double[] at)
        {
            eye = from;
            fwd = Unit(new[] { at[0] - from[0], at[1] - from[1], at[2] - from[2] });
            right = Unit(Cross(fwd, new double[] { 0, 0, 1 }));
            up = Cross(right, fwd);
        }

        public void Ortho(double metresWide) { ortho = true; zoom = w / metresWide; }
        public void Lens(double degreesWide) { ortho = false; zoom = w / 2.0 / Math.Tan(degreesWide * Math.PI / 360); }

        static double[] Cross(double[] a, double[] b) { return new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] }; }
        static double[] Unit(double[] a)
        {
            double l = Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
            return l > 1e-12 ? new[] { a[0] / l, a[1] / l, a[2] / l } : new double[] { 0, 0, 1 };
        }

        // Is the whole box in the picture, with a margin (a share of the picture's size) around it?
        public bool Fits(double[] lo, double[] hi, double margin)
        {
            for (int i = 0; i < 8; i++)
            {
                double x = ((i & 1) != 0 ? hi[0] : lo[0]) - eye[0], y = ((i & 2) != 0 ? hi[1] : lo[1]) - eye[1], z = ((i & 4) != 0 ? hi[2] : lo[2]) - eye[2];
                double vx = x * right[0] + y * right[1] + z * right[2], vy = x * up[0] + y * up[1] + z * up[2], vz = x * fwd[0] + y * fwd[1] + z * fwd[2];
                if (!ortho && vz < 0.1) return false;
                double k = ortho ? zoom : zoom / vz;
                if (Math.Abs(vx * k) > w / 2.0 * (1 - margin) || Math.Abs(vy * k) > h / 2.0 * (1 - margin)) return false;
            }
            return true;
        }

        // Are all these points in the picture, with margins (shares of half the picture) at the sides, top and bottom?
        public bool Holds(double[] pts, double side, double top, double bottom)
        {
            for (int i = 0; i + 2 < pts.Length; i += 3)
            {
                double x = pts[i] - eye[0], y = pts[i + 1] - eye[1], z = pts[i + 2] - eye[2];
                double vx = x * right[0] + y * right[1] + z * right[2], vy = x * up[0] + y * up[1] + z * up[2], vz = x * fwd[0] + y * fwd[1] + z * fwd[2];
                if (!ortho && vz < 0.1) return false;
                double k = ortho ? zoom : zoom / vz;
                if (Math.Abs(vx * k) > w / 2.0 * (1 - side) || vy * k > h / 2.0 * (1 - top) || -vy * k > h / 2.0 * (1 - bottom)) return false;
            }
            return true;
        }

        public void Draw(double[] P, double[] N, int[] T, Color colour)
        {
            int nv = P.Length / 3;
            var sx = new float[nv]; var sy = new float[nv]; var sz = new float[nv]; var li = new float[nv];
            double[] light = Unit(new[] { -fwd[0] * 0.75 + up[0] * 0.55 + right[0] * 0.35, -fwd[1] * 0.75 + up[1] * 0.55 + right[1] * 0.35, -fwd[2] * 0.75 + up[2] * 0.55 + right[2] * 0.35 });
            for (int i = 0; i < nv; i++)
            {
                double x = P[i * 3] - eye[0], y = P[i * 3 + 1] - eye[1], z = P[i * 3 + 2] - eye[2];
                double vx = x * right[0] + y * right[1] + z * right[2], vy = x * up[0] + y * up[1] + z * up[2], vz = x * fwd[0] + y * fwd[1] + z * fwd[2];
                double k = ortho ? zoom : (vz > 0.02 ? zoom / vz : 0);
                sx[i] = (float)(w / 2.0 + vx * k); sy[i] = (float)(h / 2.0 - vy * k); sz[i] = ortho || vz > 0.02 ? (float)vz : float.NaN;
                if (N != null)
                {
                    double d = N[i * 3] * light[0] + N[i * 3 + 1] * light[1] + N[i * 3 + 2] * light[2];
                    li[i] = (float)(0.38 + 0.62 * (d >= 0 ? d : -d * 0.7));
                }
            }
            int cr = colour.R, cg = colour.G, cb = colour.B;
            bool sheer = colour.A < 255;        // every other pixel: half see-through once the picture is scaled down
            for (int t = 0; t + 2 < T.Length; t += 3)
            {
                int a = T[t], b = T[t + 1], c = T[t + 2];
                if (float.IsNaN(sz[a]) || float.IsNaN(sz[b]) || float.IsNaN(sz[c])) continue;
                float ax = sx[a], ay = sy[a], bx = sx[b], by = sy[b], cx = sx[c], cy = sy[c];
                float area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
                if (area > -1e-6f && area < 1e-6f) continue;
                float la = li[a], lb = li[b], lc = li[c];
                if (N == null)
                {
                    double ux = P[b * 3] - P[a * 3], uy = P[b * 3 + 1] - P[a * 3 + 1], uz = P[b * 3 + 2] - P[a * 3 + 2];
                    double wx = P[c * 3] - P[a * 3], wy = P[c * 3 + 1] - P[a * 3 + 1], wz = P[c * 3 + 2] - P[a * 3 + 2];
                    double[] n = Unit(new[] { uy * wz - uz * wy, uz * wx - ux * wz, ux * wy - uy * wx });
                    double d = n[0] * light[0] + n[1] * light[1] + n[2] * light[2];
                    la = lb = lc = (float)(0.38 + 0.62 * (d >= 0 ? d : -d * 0.7));
                }
                int x0 = (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))), x1 = (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx)));
                int y0 = (int)Math.Floor(Math.Min(ay, Math.Min(by, cy))), y1 = (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy)));
                if (x1 < 0 || y1 < 0 || x0 >= w || y0 >= h) continue;
                if (x0 < 0) x0 = 0; if (y0 < 0) y0 = 0; if (x1 >= w) x1 = w - 1; if (y1 >= h) y1 = h - 1;
                float inv = 1f / area;
                for (int y = y0; y <= y1; y++)
                {
                    float py = y + 0.5f;
                    int row = y * w;
                    for (int x = x0; x <= x1; x++)
                    {
                        if (sheer && ((x ^ y) & 1) != 0) continue;
                        float pxx = x + 0.5f;
                        float w0 = ((bx - pxx) * (cy - py) - (by - py) * (cx - pxx)) * inv;
                        float w1 = ((cx - pxx) * (ay - py) - (cy - py) * (ax - pxx)) * inv;
                        float w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float z = w0 * sz[a] + w1 * sz[b] + w2 * sz[c];
                        if (z >= depth[row + x]) continue;
                        depth[row + x] = z;
                        float l = w0 * la + w1 * lb + w2 * lc;
                        int r = (int)(cr * l), g = (int)(cg * l), bl = (int)(cb * l);
                        px[row + x] = unchecked((int)0xFF000000) | (r > 255 ? 255 : r) << 16 | (g > 255 ? 255 : g) << 8 | (bl > 255 ? 255 : bl);
                    }
                }
            }
        }

        public void Draw(Piece p, Color colour) { Draw(p.P, p.N, p.T, colour); }

        // Where a point of the scene is in the finished picture; false when it is behind the eye.
        // The line of sight through a point of the picture (in the picture's own pixels).
        public void Ray(double px, double py, out double[] from, out double[] dir)
        {
            double a = (px * ss - w / 2.0) / zoom, b = (h / 2.0 - py * ss) / zoom;
            if (ortho)
            {
                from = new[] { eye[0] + right[0] * a + up[0] * b, eye[1] + right[1] * a + up[1] * b, eye[2] + right[2] * a + up[2] * b };
                dir = fwd; return;
            }
            from = eye;
            dir = Unit(new[] { fwd[0] + right[0] * a + up[0] * b, fwd[1] + right[1] * a + up[1] * b, fwd[2] + right[2] * a + up[2] * b });
        }

        public bool Project(double[] p, out PointF at)
        {
            double x = p[0] - eye[0], y = p[1] - eye[1], z = p[2] - eye[2];
            double vx = x * right[0] + y * right[1] + z * right[2], vy = x * up[0] + y * up[1] + z * up[2], vz = x * fwd[0] + y * fwd[1] + z * fwd[2];
            at = PointF.Empty;
            if (!ortho && vz < 0.05) return false;
            double k = ortho ? zoom : zoom / vz;
            at = new PointF((float)((w / 2.0 + vx * k) / ss), (float)((h / 2.0 - vy * k) / ss));
            return true;
        }

        // Marks the edges of what is drawn so far: where the depth jumps from one pixel to the next (a mirror in
        // front of a door, a wheel in its arch, the car against the background). Picture() darkens them.
        bool[] edge;
        public void Outline()
        {
            edge = new bool[w * h];
            for (int y = 0; y < h - 1; y++)
                for (int x = 0; x < w - 1; x++)
                {
                    int i = y * w + x;
                    float d = depth[i], r = depth[i + 1], b = depth[i + w];
                    if (d == float.MaxValue && r == float.MaxValue && b == float.MaxValue) continue;
                    float near = Math.Min(d, Math.Min(r, b));
                    float limit = (float)(ortho ? 10 / zoom + 0.03 : 10 * near / zoom + 0.03);
                    if (Math.Abs(r - d) > limit || Math.Abs(b - d) > limit) edge[i] = true;
                }
        }

        public Bitmap Picture()
        {
            int ow = w / ss, oh = h / ss;
            var o = new int[ow * oh];
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                {
                    int r = 0, g = 0, b = 0;
                    for (int j = 0; j < ss; j++)
                        for (int i = 0; i < ss; i++)
                        {
                            int at = (y * ss + j) * w + x * ss + i;
                            int c = px[at];
                            if (edge != null && edge[at]) { r += ((c >> 16) & 255) * 2 / 5; g += ((c >> 8) & 255) * 2 / 5; b += (c & 255) * 2 / 5; continue; }
                            r += (c >> 16) & 255; g += (c >> 8) & 255; b += c & 255;
                        }
                    int n = ss * ss;
                    o[y * ow + x] = unchecked((int)0xFF000000) | (r / n) << 16 | (g / n) << 8 | (b / n);
                }
            var bmp = new Bitmap(ow, oh, PixelFormat.Format32bppArgb);
            var d = bmp.LockBits(new Rectangle(0, 0, ow, oh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(o, 0, d.Scan0, o.Length);
            bmp.UnlockBits(d);
            return bmp;
        }

        public void Save(string path)
        {
            using (var b = Picture()) b.Save(path, ImageFormat.Png);
        }
    }
}
