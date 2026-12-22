// Livery.cs: the game car's liveries on the model's body.
// A livery is a picture laid over the body by a second set of texture coordinates every body vertex carries
// (slot 30: two 16-bit numbers with 8192 for one, or two floats; inside 0..1 = on the picture). A vertex of the
// model takes the coordinates of the point of the game car's body nearest to it, worked out inside that triangle,
// so a stripe along the game car's side runs along the model's side. Where the corners of a triangle of the model
// land on places far apart on the picture (the two sides of a seam), the triangle is laid beside the place its
// middle lands on, and a vertex that needs two places is made twice.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Czft
{
    class LiverySurface
    {
        // (slot 31 is laid the same way: the coordinates the game's patterned paint jobs are drawn by)
        public const int Slot = 30, Second = 31;
        const double Cell = 0.08;
        double[] p;          // 9 numbers a triangle
        double[] uv;         // 6 numbers a triangle
        // the rest of what a body vertex is painted by, a triangle's three corners each: the other three sets of
        // coordinates (slots 28, 29, 31; NaN where the part has none) and the two numbers of slots 24 and 25
        static readonly int[] Sets = { 28, 29, 31 };
        const uint RoofNumber = 4;
        double[][] more = new double[3][]; double[] look;
        static bool HasSet(Part q, int slot) { return q.Slots.ContainsKey(slot) && (q.Slots[slot].Size == 4 || q.Slots[slot].Size == 8); }
        static bool HasLook(Part q, int slot) { return q.Slots.ContainsKey(slot) && q.Slots[slot].Size == 4; }
        double[] nrm;        // 3 numbers a triangle
        double[] scale;      // picture widths a metre, a triangle
        Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
        public int Count { get { return scale.Length; } }

        static long Key(int x, int y, int z) { return (long)(uint)(x + 4096) | ((long)(uint)(y + 4096) << 16) | ((long)(uint)(z + 4096) << 32); }
        static int C(double v) { return (int)Math.Floor(v / Cell); }

        public static bool Has(Part q) { return q.Slots.ContainsKey(Slot) && (q.Slots[Slot].Size == 4 || q.Slots[Slot].Size == 8); }
        static double[] Read(Part q, int slot = Slot)
        {
            int size = q.Slots[slot].Size; byte[] raw = q.Raw[slot];
            var r = new double[q.Count * 2];
            for (int i = 0; i < q.Count; i++)
            {
                if (size == 8) { r[i * 2] = BitConverter.ToSingle(raw, i * 8); r[i * 2 + 1] = BitConverter.ToSingle(raw, i * 8 + 4); }
                else { r[i * 2] = BitConverter.ToInt16(raw, i * 4) / 8192.0; r[i * 2 + 1] = BitConverter.ToInt16(raw, i * 4 + 2) / 8192.0; }
            }
            return r;
        }

        // The triangles of the game car that wear a livery, from the parts of its nearest level of detail. Null when
        // it has none.
        public static LiverySurface Of(IEnumerable<KeyValuePair<Geometry, Part>> stock)
        {
            var parts = stock.Where(gp => gp.Value.Count > 0 && gp.Value.Tris != null && Has(gp.Value)).ToList();
            if (parts.Count == 0) return null;
            // the outer skin alone, where the car has one told apart: its parts carry all four sets of coordinates, while
            // the door shuts and the trim under the skin carry fewer, and a vertex of the model that lands on those takes
            // places no patterned paint job is drawn at
            var skin = parts.Where(gp => Sets.All(e => HasSet(gp.Value, e))).ToList();
            if (skin.Count > 0) parts = skin;
            int lod = parts.Min(gp => gp.Key.Lod);
            var P = new List<double>(); var U = new List<double>(); var M = new[] { new List<double>(), new List<double>(), new List<double>() }; var LK = new List<double>(); var ratio = new List<double>();
            foreach (var gp in parts)
            {
                if (gp.Key.Lod != lod) continue;
                Part q = gp.Value; double[] t = Read(q); double[] s = q.Points;
                var ts = new double[3][]; for (int e = 0; e < 3; e++) ts[e] = HasSet(q, Sets[e]) ? Read(q, Sets[e]) : null;
                bool l24 = HasLook(q, 24), l25 = HasLook(q, 25);
                for (int k = 0; k + 2 < q.Tris.Length; k += 3)
                {
                    int a = q.Tris[k], b = q.Tris[k + 1], c = q.Tris[k + 2];
                    bool on = true;
                    foreach (int v in new[] { a, b, c }) if (t[v * 2] < 0 || t[v * 2] > 1 || t[v * 2 + 1] < 0 || t[v * 2 + 1] > 1) on = false;
                    if (!on) continue;
                    double ux = s[b * 3] - s[a * 3], uy = s[b * 3 + 1] - s[a * 3 + 1], uz = s[b * 3 + 2] - s[a * 3 + 2];
                    double wx = s[c * 3] - s[a * 3], wy = s[c * 3 + 1] - s[a * 3 + 1], wz = s[c * 3 + 2] - s[a * 3 + 2];
                    double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                    double area = Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2;
                    double ta = Math.Abs((t[b * 2] - t[a * 2]) * (t[c * 2 + 1] - t[a * 2 + 1]) - (t[c * 2] - t[a * 2]) * (t[b * 2 + 1] - t[a * 2 + 1])) / 2;
                    if (area < 1e-9 || ta < 1e-12) continue;
                    foreach (int v in new[] { a, b, c }) { P.Add(s[v * 3]); P.Add(s[v * 3 + 1]); P.Add(s[v * 3 + 2]); U.Add(t[v * 2]); U.Add(t[v * 2 + 1]);
                        for (int e = 0; e < 3; e++) { M[e].Add(ts[e] == null ? double.NaN : ts[e][v * 2]); M[e].Add(ts[e] == null ? double.NaN : ts[e][v * 2 + 1]); }
                        LK.Add(l24 ? BitConverter.ToUInt32(q.Raw[24], v * 4) : double.NaN); LK.Add(l25 ? BitConverter.ToUInt32(q.Raw[25], v * 4) : double.NaN); }
                    ratio.Add(ta / area);
                }
            }
            if (ratio.Count < 50) return null;
            // small fittings are spread over a large piece of the picture: not places to take from
            var sorted = ratio.OrderBy(x => x).ToList();
            double median = sorted[sorted.Count / 2];
            var surf = new LiverySurface();
            var keepP = new List<double>(); var keepU = new List<double>(); var keepM = new[] { new List<double>(), new List<double>(), new List<double>() }; var keepL = new List<double>(); var sc = new List<double>();
            for (int k = 0; k < ratio.Count; k++)
            {
                if (ratio[k] > 36 * median) continue;
                for (int j = 0; j < 9; j++) keepP.Add(P[k * 9 + j]);
                for (int j = 0; j < 6; j++) { keepU.Add(U[k * 6 + j]); keepL.Add(LK[k * 6 + j]); for (int e = 0; e < 3; e++) keepM[e].Add(M[e][k * 6 + j]); }
                sc.Add(Math.Sqrt(ratio[k]));
            }
            surf.p = keepP.ToArray(); surf.uv = keepU.ToArray(); surf.look = keepL.ToArray(); for (int e = 0; e < 3; e++) surf.more[e] = keepM[e].ToArray(); surf.scale = sc.ToArray();
            surf.nrm = new double[sc.Count * 3];
            for (int k = 0; k < sc.Count; k++)
            {
                double[] s = surf.p; int o = k * 9;
                double ux = s[o + 3] - s[o], uy = s[o + 4] - s[o + 1], uz = s[o + 5] - s[o + 2];
                double wx = s[o + 6] - s[o], wy = s[o + 7] - s[o + 1], wz = s[o + 8] - s[o + 2];
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                surf.nrm[k * 3] = nx / len; surf.nrm[k * 3 + 1] = ny / len; surf.nrm[k * 3 + 2] = nz / len;
                int x0 = C(Math.Min(s[o], Math.Min(s[o + 3], s[o + 6]))), x1 = C(Math.Max(s[o], Math.Max(s[o + 3], s[o + 6])));
                int y0 = C(Math.Min(s[o + 1], Math.Min(s[o + 4], s[o + 7]))), y1 = C(Math.Max(s[o + 1], Math.Max(s[o + 4], s[o + 7])));
                int z0 = C(Math.Min(s[o + 2], Math.Min(s[o + 5], s[o + 8]))), z1 = C(Math.Max(s[o + 2], Math.Max(s[o + 5], s[o + 8])));
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                {
                    List<int> l; long key = Key(x, y, z);
                    if (!surf.grid.TryGetValue(key, out l)) surf.grid[key] = l = new List<int>();
                    l.Add(k);
                }
            }
            return surf;
        }

        // The point of triangle k nearest to a point: its distance, and the point's weights at the three corners.
        double Closest(int k, double x, double y, double z, double[] w)
        {
            int o = k * 9;
            double ax = p[o], ay = p[o + 1], az = p[o + 2];
            double abx = p[o + 3] - ax, aby = p[o + 4] - ay, abz = p[o + 5] - az;
            double acx = p[o + 6] - ax, acy = p[o + 7] - ay, acz = p[o + 8] - az;
            double apx = x - ax, apy = y - ay, apz = z - az;
            double d1 = abx * apx + aby * apy + abz * apz, d2 = acx * apx + acy * apy + acz * apz;
            double v, u;
            if (d1 <= 0 && d2 <= 0) { v = 0; u = 0; }
            else
            {
                double bpx = apx - abx, bpy = apy - aby, bpz = apz - abz;
                double d3 = abx * bpx + aby * bpy + abz * bpz, d4 = acx * bpx + acy * bpy + acz * bpz;
                if (d3 >= 0 && d4 <= d3) { v = 1; u = 0; }
                else
                {
                    double vc = d1 * d4 - d3 * d2;
                    if (vc <= 0 && d1 >= 0 && d3 <= 0) { v = d1 / (d1 - d3); u = 0; }
                    else
                    {
                        double cpx = apx - acx, cpy = apy - acy, cpz = apz - acz;
                        double d5 = abx * cpx + aby * cpy + abz * cpz, d6 = acx * cpx + acy * cpy + acz * cpz;
                        if (d6 >= 0 && d5 <= d6) { v = 0; u = 1; }
                        else
                        {
                            double vb = d5 * d2 - d1 * d6;
                            if (vb <= 0 && d2 >= 0 && d6 <= 0) { v = 0; u = d2 / (d2 - d6); }
                            else
                            {
                                double va = d3 * d6 - d5 * d4;
                                if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0) { u = (d4 - d3) / ((d4 - d3) + (d5 - d6)); v = 1 - u; }
                                else { double den = 1 / (va + vb + vc); v = vb * den; u = vc * den; }
                            }
                        }
                    }
                }
            }
            w[0] = 1 - v - u; w[1] = v; w[2] = u;
            double qx = ax + abx * v + acx * u - x, qy = ay + aby * v + acy * u - y, qz = az + abz * v + acz * u - z;
            return Math.Sqrt(qx * qx + qy * qy + qz * qz);
        }

        // The place on the picture of the body's point nearest to a point that faces the same way; with `by`, only
        // among triangles within `reach` (on the picture) of that place. The triangle found, or -1.
        // (`only`: among the triangles of the panel with that paint number alone, or -1 for any)
        int Find(double x, double y, double z, double nx, double ny, double nz, double[] by, double reach, double[] place, int only = -1)
        {
            int cx = C(x), cy = C(y), cz = C(z);
            int best = -1; double score = double.MaxValue;
            var w = new double[3]; var seen = new HashSet<int>();
            for (int r = 0; r <= 14; r++)
            {
                if (best >= 0 && score <= (r - 1) * Cell) break;
                for (int dx = -r; dx <= r; dx++) for (int dy = -r; dy <= r; dy++) for (int dz = -r; dz <= r; dz++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz))) != r) continue;
                    List<int> l;
                    if (!grid.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out l)) continue;
                    foreach (int k in l)
                    {
                        if (!seen.Add(k)) continue;
                        if (only >= 0 && (double.IsNaN(look[k * 6]) || (int)((uint)look[k * 6] >> 24) != only)) continue;
                        if (by != null)
                        {
                            double mu = (uv[k * 6] + uv[k * 6 + 2] + uv[k * 6 + 4]) / 3 - by[0], mv = (uv[k * 6 + 1] + uv[k * 6 + 3] + uv[k * 6 + 5]) / 3 - by[1];
                            if (mu * mu + mv * mv > reach * reach) continue;
                        }
                        double d = Closest(k, x, y, z, w);
                        // a face that looks the other way (the inside of a panel, the far side of an edge) is a last resort
                        double dot = nrm[k * 3] * nx + nrm[k * 3 + 1] * ny + nrm[k * 3 + 2] * nz;
                        double sc = d + (dot > 0.25 ? 0 : 0.12);
                        if (sc >= score) continue;
                        score = sc; best = k;
                        place[0] = uv[k * 6] * w[0] + uv[k * 6 + 2] * w[1] + uv[k * 6 + 4] * w[2];
                        place[1] = uv[k * 6 + 1] * w[0] + uv[k * 6 + 3] * w[1] + uv[k * 6 + 5] * w[2];
                        if (place.Length >= 10)
                        {
                            for (int e = 0; e < 3; e++)
                            {
                                double[] m = more[e];
                                place[2 + e * 2] = m[k * 6] * w[0] + m[k * 6 + 2] * w[1] + m[k * 6 + 4] * w[2];
                                place[3 + e * 2] = m[k * 6 + 1] * w[0] + m[k * 6 + 3] * w[1] + m[k * 6 + 5] * w[2];
                            }
                            int near = w[0] >= w[1] && w[0] >= w[2] ? 0 : w[1] >= w[2] ? 1 : 2;
                            place[8] = look[k * 6 + near * 2]; place[9] = look[k * 6 + near * 2 + 1];
                        }
                    }
                }
            }
            return best;
        }


        // (test only) side and top views coloured by place on the picture
        public static void Shot(string file, List<double[]> tris)
        {
            using (var bmp = new System.Drawing.Bitmap(1600, 1100))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.FromArgb(30, 30, 30));
                for (int view = 0; view < 2; view++)
                    foreach (double[] t in tris.OrderBy(t => view == 0 ? -(t[0] + t[5] + t[10]) : (t[2] + t[7] + t[12])))
                    {
                        double ux = t[5] - t[0], uy = t[6] - t[1], uz = t[7] - t[2], wx = t[10] - t[0], wy = t[11] - t[1], wz = t[12] - t[2];
                        double nx = uy * wz - uz * wy, nz = ux * wy - uy * wx;
                        if (view == 0 ? nx >= 0 : nz <= 0) continue;
                        var pts = new System.Drawing.PointF[3];
                        for (int k = 0; k < 3; k++)
                            pts[k] = view == 0 ? new System.Drawing.PointF((float)(800 - t[k * 5 + 1] * 260), (float)(300 - t[k * 5 + 2] * 260)) : new System.Drawing.PointF((float)(800 - t[k * 5 + 1] * 260), (float)(820 - t[k * 5] * 260));
                        double u = (t[3] + t[8] + t[13]) / 3, v = (t[4] + t[9] + t[14]) / 3;
                        bool on = u >= 0 && u <= 1 && v >= 0 && v <= 1;
                        int chk = (((int)Math.Floor(u * 24) + (int)Math.Floor(v * 24)) & 1) == 0 ? 0 : 70;
                        var col = on ? System.Drawing.Color.FromArgb((int)(u * 180) + chk, (int)(v * 180) + chk, 90) : System.Drawing.Color.FromArgb(60, 60, 60);
                        using (var b = new System.Drawing.SolidBrush(col)) g.FillPolygon(b, pts);
                    }
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        public List<double[]> Own()
        {
            var l = new List<double[]>();
            for (int k = 0; k < Count; k++)
            {
                var t = new double[15];
                for (int c = 0; c < 3; c++) { t[c * 5] = p[k * 9 + c * 3]; t[c * 5 + 1] = p[k * 9 + c * 3 + 1]; t[c * 5 + 2] = p[k * 9 + c * 3 + 2]; t[c * 5 + 3] = uv[k * 6 + c * 2]; t[c * 5 + 4] = uv[k * 6 + c * 2 + 1]; }
                l.Add(t);
            }
            return l;
        }
        public static List<double[]> Of(Part q)
        {
            var l = new List<double[]>(); double[] uvs = Read(q);
            for (int k = 0; k + 2 < q.Tris.Length; k += 3)
            {
                var t = new double[15];
                for (int c = 0; c < 3; c++) { int v = q.Tris[k + c]; t[c * 5] = q.Points[v * 3]; t[c * 5 + 1] = q.Points[v * 3 + 1]; t[c * 5 + 2] = q.Points[v * 3 + 2]; t[c * 5 + 3] = uvs[v * 2]; t[c * 5 + 4] = uvs[v * 2 + 1]; }
                l.Add(t);
            }
            return l;
        }

        static void Put(Part q, int i, double u, double v, int slot = Slot)
        {
            byte[] raw = q.Raw[slot];
            if (q.Slots[slot].Size == 8) { Zft.PutF(raw, i * 8, u); Zft.PutF(raw, i * 8 + 4, v); }
            else
            {
                Zft.Put16(raw, i * 4, (int)Math.Round(Math.Max(-3.9, Math.Min(3.9, u)) * 8192) & 0xFFFF);
                Zft.Put16(raw, i * 4 + 2, (int)Math.Round(Math.Max(-3.9, Math.Min(3.9, v)) * 8192) & 0xFFFF);
            }
        }

        // All a place gives a vertex: the livery's coordinates, the three other sets and the two numbers, each where
        // both the part and the game car's surface there have it.
        static void PutAll(Part q, int v, double[] pl, int o)
        {
            Put(q, v, pl[o], pl[o + 1]);
            for (int e = 0; e < 3; e++)
                if (HasSet(q, Sets[e]) && !double.IsNaN(pl[o + 2 + e * 2])) Put(q, v, pl[o + 2 + e * 2], pl[o + 3 + e * 2], Sets[e]);
            // The two numbers stay as they are (one plain body value: the game car's bumpers and arches have their own,
            // which would paint patches of the model's body as plastic); the roof's are given by RoofByShape.
        }

        // The roof, which the garage paints on its own by the roof number (4, the last byte of slot 24). Which of the
        // model's vertices are roof is told by the model's own shape (the top of the painted skin, facing up), so the
        // edge runs along the model's own roof edge and not along the game car's, which crosses its triangles. Each
        // takes the two numbers of the game car's nearest roof corner. Returns how many.
        public int RoofByShape(Part q, bool[] painted)
        {
            if (!HasLook(q, 24) || look == null) return 0;
            var rp = new List<double>(); var rl = new List<double>();
            for (int k = 0; k < scale.Length; k++)
                for (int c = 0; c < 3; c++)
                {
                    double a = look[k * 6 + c * 2];
                    if (double.IsNaN(a) || ((uint)a >> 24) != RoofNumber) continue;
                    rp.Add(p[k * 9 + c * 3]); rp.Add(p[k * 9 + c * 3 + 1]); rp.Add(p[k * 9 + c * 3 + 2]); rl.Add(a); rl.Add(look[k * 6 + c * 2 + 1]);
                }
            if (rl.Count == 0) return 0;
            double[] P = q.Points; double[] N = Normals.OfFaces(P, q.Tris);
            double top = double.MinValue;
            for (int i = 0; i < q.Count; i++) if ((painted == null || (i < painted.Length && painted[i])) && N[i * 3 + 2] > 0.8) top = Math.Max(top, P[i * 3 + 2]);
            int set = 0;
            for (int i = 0; i < q.Count; i++)
            {
                if (painted != null && (i >= painted.Length || !painted[i])) continue;
                if (N[i * 3 + 2] < 0.8 || P[i * 3 + 2] < top - 0.22) continue;
                int best = 0; double bd = double.MaxValue;
                for (int k = 0; k * 3 < rp.Count; k++)
                {
                    double dx = rp[k * 3] - P[i * 3], dy = rp[k * 3 + 1] - P[i * 3 + 1], dz = rp[k * 3 + 2] - P[i * 3 + 2], dd = dx * dx + dy * dy + dz * dz;
                    if (dd < bd) { bd = dd; best = k; }
                }
                // (a part whose highest skin is not a roof at all, a bonnet say, lies far under the game car's roof)
                if (bd > 0.5 * 0.5) continue;
                for (int e = 0; e < 2; e++)
                    if (HasLook(q, 24 + e) && !double.IsNaN(rl[best * 2 + e])) Buffer.BlockCopy(BitConverter.GetBytes((uint)rl[best * 2 + e]), 0, q.Raw[24 + e], i * 4, 4);
                set++;
            }
            return set;
        }

        // The roof's edge. The roof number sits on vertices, and a triangle with corners on both sides of the game
        // car's roof edge is painted as a ragged tooth. Each such triangle goes wholly to the side two of its corners
        // are on; the third corner is made twice, with the numbers of one of the other two. Returns how many were made.
        public static int RoofEdges(Part q)
        {
            if (!HasLook(q, 24)) return 0;
            int total = q.Count; int[] T = q.Tris;
            Func<int, bool> roof = v => q.Raw[24][v * 4 + 3] == RoofNumber;
            var addFrom = new List<int>(); var lookFrom = new List<int>(); var twins = new Dictionary<long, int>();
            for (int t = 0; t + 2 < T.Length; t += 3)
            {
                bool ra = roof(T[t]), rb = roof(T[t + 1]), rc = roof(T[t + 2]);
                if (ra == rb && rb == rc) continue;
                bool side = (ra ? 1 : 0) + (rb ? 1 : 0) + (rc ? 1 : 0) >= 2;
                int like = ra == side ? T[t] : rb == side ? T[t + 1] : T[t + 2];
                for (int e = 0; e < 3; e++)
                {
                    int v = T[t + e];
                    if (roof(v) == side) continue;
                    long key = ((long)v << 1) | (side ? 1L : 0L); int twin;
                    if (!twins.TryGetValue(key, out twin)) { twin = total + addFrom.Count; addFrom.Add(v); lookFrom.Add(like); twins[key] = twin; }
                    T[t + e] = twin;
                }
            }
            if (addFrom.Count == 0) return 0;
            int n2 = total + addFrom.Count;
            foreach (int sl in q.Slots.Keys.ToList())
            {
                int size = q.Slots[sl].Size;
                var nb = new byte[n2 * size];
                Buffer.BlockCopy(q.Raw[sl], 0, nb, 0, total * size);
                for (int k = 0; k < addFrom.Count; k++) Buffer.BlockCopy(q.Raw[sl], ((sl == 24 || sl == 25) && size == 4 ? lookFrom[k] : addFrom[k]) * size, nb, (total + k) * size, size);
                q.Raw[sl] = nb;
            }
            var pts = new double[n2 * 3];
            Buffer.BlockCopy(q.Points, 0, pts, 0, total * 24);
            for (int k = 0; k < addFrom.Count; k++) Buffer.BlockCopy(q.Points, addFrom[k] * 24, pts, (total + k) * 24, 24);
            q.Points = pts; q.Count = n2; q.Changed = true;
            return addFrom.Count;
        }

        // Lays the livery over vertices from..from+count of a filled part (one piece of the model's body, whose
        // triangles are those of the part that use these vertices). Returns how many vertices were made twice.
        public int Lay(Part q, int from, int count, int only = -1)
        {
            double[] P = q.Points;
            double[] N = Normals.OfFaces(P, q.Tris);
            var place = new double[count * 2]; var hit = new int[count];
            var pl = new double[10];
            for (int i = 0; i < count; i++)
            {
                int v = from + i;
                hit[i] = Find(P[v * 3], P[v * 3 + 1], P[v * 3 + 2], N[v * 3], N[v * 3 + 1], N[v * 3 + 2], null, 0, pl, only);
                // (a panel of the model with none of the game car's panel in reach: any place rather than none)
                if (hit[i] < 0 && only >= 0) hit[i] = Find(P[v * 3], P[v * 3 + 1], P[v * 3 + 2], N[v * 3], N[v * 3 + 1], N[v * 3 + 2], null, 0, pl);
                place[i * 2] = pl[0]; place[i * 2 + 1] = pl[1];
                if (hit[i] >= 0) PutAll(q, v, pl, 0);
            }
            // triangles whose corners landed far apart on the picture
            var twins = new Dictionary<long, int>();
            var addFrom = new List<int>(); var addUV = new List<double>();
            int[] T = q.Tris; int total = q.Count;
            for (int t = 0; t + 2 < T.Length; t += 3)
            {
                int a = T[t], b = T[t + 1], c = T[t + 2];
                if (a < from || a >= from + count || b < from || b >= from + count || c < from || c >= from + count) continue;
                int ia = a - from, ib = b - from, ic = c - from;
                if (hit[ia] < 0 || hit[ib] < 0 || hit[ic] < 0) continue;
                double s = Math.Max(scale[hit[ia]], Math.Max(scale[hit[ib]], scale[hit[ic]]));
                bool torn = false; double longest = 0;
                int[] vs = { a, b, c };
                for (int e = 0; e < 3; e++)
                {
                    int m = vs[e], n = vs[(e + 1) % 3];
                    double dx = P[m * 3] - P[n * 3], dy = P[m * 3 + 1] - P[n * 3 + 1], dz = P[m * 3 + 2] - P[n * 3 + 2];
                    double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    double du = place[(m - from) * 2] - place[(n - from) * 2], dv = place[(m - from) * 2 + 1] - place[(n - from) * 2 + 1];
                    if (Math.Sqrt(du * du + dv * dv) > 4 * s * Math.Max(len, 0.03)) torn = true;
                    longest = Math.Max(longest, len);
                }
                if (!torn) continue;
                // the place its middle lands on, and each corner again among the triangles around that place
                double mx = (P[a * 3] + P[b * 3] + P[c * 3]) / 3, my = (P[a * 3 + 1] + P[b * 3 + 1] + P[c * 3 + 1]) / 3, mz = (P[a * 3 + 2] + P[b * 3 + 2] + P[c * 3 + 2]) / 3;
                double fx = (P[b * 3 + 1] - P[a * 3 + 1]) * (P[c * 3 + 2] - P[a * 3 + 2]) - (P[b * 3 + 2] - P[a * 3 + 2]) * (P[c * 3 + 1] - P[a * 3 + 1]);
                double fy = (P[b * 3 + 2] - P[a * 3 + 2]) * (P[c * 3] - P[a * 3]) - (P[b * 3] - P[a * 3]) * (P[c * 3 + 2] - P[a * 3 + 2]);
                double fz = (P[b * 3] - P[a * 3]) * (P[c * 3 + 1] - P[a * 3 + 1]) - (P[b * 3 + 1] - P[a * 3 + 1]) * (P[c * 3] - P[a * 3]);
                double fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
                if (fl < 1e-12) continue;
                var mid = new double[10];
                int mk = Find(mx, my, mz, fx / fl, fy / fl, fz / fl, null, 0, mid, only);
                if (mk < 0 && only >= 0) mk = Find(mx, my, mz, fx / fl, fy / fl, fz / fl, null, 0, mid);
                if (mk < 0) continue;
                double reach = 4 * scale[mk] * (longest + 0.05);
                long cellKey = ((long)Math.Round(mid[0] * 64) << 20) | (long)Math.Round(mid[1] * 64);
                for (int e = 0; e < 3; e++)
                {
                    int v = vs[e];
                    double du = place[(v - from) * 2] - mid[0], dv = place[(v - from) * 2 + 1] - mid[1];
                    if (Math.Sqrt(du * du + dv * dv) <= reach) continue;
                    long key = ((long)v << 40) | cellKey;
                    int twin;
                    if (!twins.TryGetValue(key, out twin))
                    {
                        var np = new double[10];
                        if (Find(P[v * 3], P[v * 3 + 1], P[v * 3 + 2], fx / fl, fy / fl, fz / fl, mid, reach, np, only) < 0) Array.Copy(mid, np, 10);
                        twin = total + addFrom.Count;
                        addFrom.Add(v); addUV.AddRange(np);
                        twins[key] = twin;
                    }
                    T[t + e] = twin;
                }
            }
            if (addFrom.Count == 0) return 0;
            int n2 = total + addFrom.Count;
            foreach (int sl in q.Slots.Keys.ToList())
            {
                int size = q.Slots[sl].Size;
                var nb = new byte[n2 * size];
                Buffer.BlockCopy(q.Raw[sl], 0, nb, 0, total * size);
                for (int k = 0; k < addFrom.Count; k++) Buffer.BlockCopy(q.Raw[sl], addFrom[k] * size, nb, (total + k) * size, size);
                q.Raw[sl] = nb;
            }
            var pts = new double[n2 * 3];
            Buffer.BlockCopy(P, 0, pts, 0, total * 24);
            for (int k = 0; k < addFrom.Count; k++) Buffer.BlockCopy(P, addFrom[k] * 24, pts, (total + k) * 24, 24);
            q.Points = pts; q.Count = n2; q.Changed = true;
            double[] all = addUV.ToArray();
            for (int k = 0; k < addFrom.Count; k++) PutAll(q, total + k, all, k * 10);
            return addFrom.Count;
        }
    }
}
