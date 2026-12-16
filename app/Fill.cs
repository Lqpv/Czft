// Fill.cs: puts the new model's pieces into the game car's parts and writes the car file.
// What a new vertex gets: its position and normal from the model; the rest (bone, colours, texture coordinates,
// tangent's sign, slot 33) from the nearest vertex of the game car's same part, so doors, bonnet and boot stay on
// their hinges when the new shape is near the old.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Czft
{
    // Points in a grid of cells, to find the nearest one.
    class Grid
    {
        struct Cell : IEquatable<Cell>
        {
            public int X, Y, Z;
            public bool Equals(Cell o) { return X == o.X && Y == o.Y && Z == o.Z; }
            public override int GetHashCode() { return unchecked(X * 73856093 ^ Y * 19349663 ^ Z * 83492791); }
        }

        readonly double[] pts; readonly int n; readonly double c;
        readonly double[] lo, hi;
        readonly Dictionary<Cell, List<int>> cells = new Dictionary<Cell, List<int>>();

        public Grid(double[] points)
        {
            pts = points; n = points.Length / 3;
            lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; hi = new[] { double.MinValue, double.MinValue, double.MinValue };
            for (int i = 0; i < n; i++)
                for (int a = 0; a < 3; a++) { double v = pts[i * 3 + a]; if (v < lo[a]) lo[a] = v; if (v > hi[a]) hi[a] = v; }
            double vol = Math.Max((hi[0] - lo[0]) * (hi[1] - lo[1]) * (hi[2] - lo[2]), 1e-9);
            c = Math.Max(Math.Pow(vol / n * 4, 1.0 / 3), 1e-4);
            for (int i = 0; i < n; i++)
            {
                Cell k = Key(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]);
                List<int> l;
                if (!cells.TryGetValue(k, out l)) cells[k] = l = new List<int>();
                l.Add(i);
            }
        }

        Cell Key(double x, double y, double z)
        {
            return new Cell { X = (int)Math.Floor(x / c), Y = (int)Math.Floor(y / c), Z = (int)Math.Floor(z / c) };
        }

        // Points at the place of point i (split vertices share one), in number order.
        public List<int> Ties(int i, double eps = 1e-5)
        {
            double x = pts[i * 3], y = pts[i * 3 + 1], z = pts[i * 3 + 2];
            var res = new List<int>();
            List<int> l;
            if (cells.TryGetValue(Key(x, y, z), out l))
                foreach (int k in l)
                    if (Math.Abs(pts[k * 3] - x) < eps && Math.Abs(pts[k * 3 + 1] - y) < eps && Math.Abs(pts[k * 3 + 2] - z) < eps) res.Add(k);
            return res;
        }

        int best; double bd;

        void Try(Cell k, double x, double y, double z)
        {
            List<int> l;
            if (!cells.TryGetValue(k, out l)) return;
            foreach (int i in l)
            {
                double dx = pts[i * 3] - x, dy = pts[i * 3 + 1] - y, dz = pts[i * 3 + 2] - z;
                double d = dx * dx + dy * dy + dz * dz;
                if (d < bd) { best = i; bd = d; }
            }
        }

        public int Nearest(double x, double y, double z)
        {
            Cell k = Key(x, y, z);
            best = -1; bd = 1e30;
            // how far outside the points' box: nothing is nearer than that
            double ox = Math.Max(0, Math.Max(lo[0] - x, x - hi[0])), oy = Math.Max(0, Math.Max(lo[1] - y, y - hi[1])), oz = Math.Max(0, Math.Max(lo[2] - z, z - hi[2]));
            bool far = Math.Sqrt(ox * ox + oy * oy + oz * oz) > 5 * c;
            for (int r = 0; ; r++)
            {
                if (r > 8 || far)
                {
                    // far from every point: look at them all (the lowest number wins a tie, as in the cells)
                    best = -1; bd = 1e30;
                    for (int i = 0; i < n; i++)
                    {
                        double dx = pts[i * 3] - x, dy = pts[i * 3 + 1] - y, dz = pts[i * 3 + 2] - z;
                        double d = dx * dx + dy * dy + dz * dz;
                        if (d < bd) { best = i; bd = d; }
                    }
                    return best;
                }
                // the shell of cells at distance r, in x, y, z order
                for (int cx = k.X - r; cx <= k.X + r; cx++)
                {
                    bool xe = cx == k.X - r || cx == k.X + r;
                    for (int cy = k.Y - r; cy <= k.Y + r; cy++)
                    {
                        if (xe || cy == k.Y - r || cy == k.Y + r)
                        {
                            for (int cz = k.Z - r; cz <= k.Z + r; cz++) Try(new Cell { X = cx, Y = cy, Z = cz }, x, y, z);
                        }
                        else
                        {
                            Try(new Cell { X = cx, Y = cy, Z = k.Z - r }, x, y, z);
                            if (r > 0) Try(new Cell { X = cx, Y = cy, Z = k.Z + r }, x, y, z);
                        }
                    }
                }
                if (best >= 0 && Math.Sqrt(bd) <= r * c) return best;
            }
        }
    }

    class FlatSpec
    {
        public string[] Targets; public string From; public double[] At;
    }

    static class Filler
    {
        // A unit normal as format 0x29 (10-bit octahedral map, bit 31 set); bits 20 to 30 from old.
        static uint OctWord(double x, double y, double z, uint old)
        {
            double s = Math.Abs(x) + Math.Abs(y) + Math.Abs(z);
            if (s == 0) s = 1.0;
            x /= s; y /= s; z /= s;
            if (z < 0)
            {
                double nx = (1 - Math.Abs(y)) * (x >= 0 ? 1 : -1), ny = (1 - Math.Abs(x)) * (y >= 0 ? 1 : -1);
                x = nx; y = ny;
            }
            uint fx = (uint)Math.Min(1023, Math.Max(0, Math.Round((x + 1) / 2 * 1023, MidpointRounding.ToEven)));
            uint fy = (uint)Math.Min(1023, Math.Max(0, Math.Round((y + 1) / 2 * 1023, MidpointRounding.ToEven)));
            return (old & 0x7FF00000) | 0x80000000 | fx | fy << 10;
        }

        // Slot 4 of format 0x29 (octahedral map) as unit normals, else null.
        public static double[] StockNormals(Part p)
        {
            if (!p.Slots.ContainsKey(4) || p.Slots[4].Size != 4 || p.Slots[4].Fmt != 0x29) return null;
            var res = new double[p.Count * 3];
            byte[] raw = p.Raw[4];
            for (int i = 0; i < p.Count; i++)
            {
                uint w = BitConverter.ToUInt32(raw, i * 4);
                double x, y;
                if ((w >> 31) != 0) { x = (w & 1023) / 1023.0 * 2 - 1; y = ((w >> 10) & 1023) / 1023.0 * 2 - 1; }
                else { x = (w & 255) / 255.0 * 2 - 1; y = ((w >> 8) & 255) / 255.0 * 2 - 1; }
                double z = 1 - Math.Abs(x) - Math.Abs(y);
                if (z < 0)
                {
                    double nx = x - (x >= 0 ? 1 : -1) * -z, ny = y - (y >= 0 ? 1 : -1) * -z;
                    x = nx; y = ny;
                }
                double l = Math.Sqrt(x * x + y * y + z * z);
                if (l == 0) l = 1;
                res[i * 3] = x / l; res[i * 3 + 1] = y / l; res[i * 3 + 2] = z / l;
            }
            return res;
        }

        // Binds vertex i to one bone alone, in whatever form the part keeps its bones.
        static void SetBone(Part p, Dictionary<int, byte[]> raw, int i, int bone)
        {
            int size = p.Slots[20].Size;
            byte[] b = raw[20];
            if (size == 1) { if (bone > 255) return; b[i] = (byte)bone; }
            else if (size == 2) Zft.Put16(b, i * 2, bone);
            else if (size == 4) { if (bone > 255) return; b[i * 4] = (byte)bone; b[i * 4 + 1] = 0; b[i * 4 + 2] = 0; b[i * 4 + 3] = 0; }
            else if (size == 8) { Zft.Put16(b, i * 8, bone); Zft.Put16(b, i * 8 + 2, 0); Zft.Put16(b, i * 8 + 4, 0); Zft.Put16(b, i * 8 + 6, 0); }
            else if (size == 16)
            {
                uint old = BitConverter.ToUInt32(b, i * 16);
                Zft.Put32(b, i * 16, (old & ~0xFFFu) | (uint)bone); Zft.Put32(b, i * 16 + 4, 0); Zft.Put32(b, i * 16 + 8, 0); Zft.Put32(b, i * 16 + 12, 0);
            }
            if (p.Slots.ContainsKey(16) && p.Slots[16].Size == 4)
            {
                byte[] w = raw[16];
                w[i * 4] = 255; w[i * 4 + 1] = 0; w[i * 4 + 2] = 0; w[i * 4 + 3] = 0;
            }
            foreach (int s in new[] { 17, 21 })
                if (p.Slots.ContainsKey(s)) Array.Clear(raw[s], i * p.Slots[s].Size, p.Slots[s].Size);
        }

        class Kind
        {
            public Grid Grid; public List<int> Bone = new List<int>(); public List<double> Pts = new List<double>();
        }

        class Ctx
        {
            public List<string> Names; public Dictionary<string, Kind> Kinds = new Dictionary<string, Kind>(); public bool[] Moving; public int Still;
            public Action<string> Log;
            public Dictionary<int, int> Uses = new Dictionary<int, int>();          // bone -> the game car's vertices on it
            public List<Bone> Bones;
            // The bone that carries the game car's own panel of that name: the bone itself when vertices of the car
            // hang on it, else the one below it with the most (bonnet_mesh under bonnet). The game gives no place to
            // a bone nothing of the car hangs on, and a piece bound to one is not drawn.
            public int Carrier(string name)
            {
                int bone = Names.IndexOf(name);
                if (bone < 0 || Uses.ContainsKey(bone)) return bone;
                int best = -1;
                foreach (var kv in Uses)
                {
                    bool under = false;
                    for (int b = kv.Key, hops = 0; b >= 0 && b < Bones.Count && hops < 8; b = Bones[b].Parent, hops++) if (b == bone) { under = true; break; }
                    if (under && (best < 0 || kv.Value > Uses[best])) best = kv.Key;
                }
                return best;
            }
            public bool IsMoving(int b) { return b >= 0 && b < Moving.Length && Moving[b]; }
        }

        // Replaces a part's vertices and triangles with the pieces'.
        static void Fill(Part p, List<Piece> pieces, Ctx ctx)
        {
            int total = pieces.Sum(q => q.Verts);
            var pts = new double[total * 3]; var nrm = new double[total * 3];
            var tris = new int[pieces.Sum(q => q.T.Length)];
            var start = new int[pieces.Count];
            int at = 0, tat = 0;
            for (int k = 0; k < pieces.Count; k++)
            {
                Piece q = pieces[k];
                start[k] = at;
                Buffer.BlockCopy(q.P, 0, pts, at * 3 * 8, q.P.Length * 8);
                double[] n = q.N ?? Normals.OfFaces(q.P, q.T);
                Buffer.BlockCopy(n, 0, nrm, at * 3 * 8, n.Length * 8);
                for (int i = 0; i < q.T.Length; i++) tris[tat + i] = q.T[i] + at;
                at += q.Verts; tat += q.T.Length;
            }
            double[] stock = p.Points;
            Grid grid = p.Count > 0 ? new Grid(stock) : null;
            var near = new int[total];
            if (grid != null)
                for (int i = 0; i < total; i++) near[i] = grid.Nearest(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]);
            // among stock vertices at one place, the one whose normal is nearest
            double[] sn = StockNormals(p);
            if (grid != null && sn != null)
                for (int i = 0; i < total; i++)
                {
                    List<int> tie = grid.Ties(near[i]);
                    if (tie.Count < 2) continue;
                    int pick = tie[0]; double bestScore = double.MaxValue;
                    foreach (int t in tie)
                    {
                        double sc = 0.0 - (sn[t * 3] * nrm[i * 3] + sn[t * 3 + 1] * nrm[i * 3 + 1] + sn[t * 3 + 2] * nrm[i * 3 + 2]);
                        if (sc < bestScore) { bestScore = sc; pick = t; }
                    }
                    near[i] = pick;
                }
            // bones. A piece marked rigid moves as one piece on the bone of that kind (door, boot, bonnet) nearest to
            // most of its points, or on the bone it names; other vertices may not take a moving part's bone.
            var skin = new HashSet<int>(new[] { 16, 17, 20, 21 }.Where(p.Slots.ContainsKey));
            var forced = new Dictionary<int, int>();
            var nearSkin = new Dictionary<int, int>();
            if (ctx != null && skin.Count > 0)
            {
                for (int k = 0; k < pieces.Count; k++)
                {
                    Piece q = pieces[k];
                    if (string.IsNullOrEmpty(q.Rigid)) continue;
                    int bone = -1;
                    if (q.Rigid.StartsWith("bone:"))
                    {
                        bone = ctx.Carrier(q.Rigid.Substring(5));
                        if (bone < 0) continue;
                    }
                    else
                    {
                        Kind g;
                        if (!ctx.Kinds.TryGetValue(q.Rigid, out g)) continue;
                        var votes = new Dictionary<int, int>(); var order = new List<int>();
                        int step = Math.Max(1, q.Verts / 300);
                        for (int i = 0; i < q.Verts; i += step)
                        {
                            int v = start[k] + i;
                            int b = g.Bone[g.Grid.Nearest(pts[v * 3], pts[v * 3 + 1], pts[v * 3 + 2])];
                            if (!votes.ContainsKey(b)) { votes[b] = 0; order.Add(b); }
                            votes[b]++;
                        }
                        foreach (int b in order) if (bone < 0 || votes[b] > votes[bone]) bone = b;
                    }
                    if (ctx.Log != null) ctx.Log("   " + q.Name + " -> " + ctx.Names[bone]);
                    for (int i = 0; i < q.Verts; i++) forced[start[k] + i] = bone;
                }
                int[] bonesNow = p.BonesAny();
                if (bonesNow != null && grid != null)
                {
                    var allowed = new List<int>();
                    for (int k = 0; k < p.Count; k++) if (!ctx.IsMoving(bonesNow[k])) allowed.Add(k);
                    Grid agrid = null;
                    if (allowed.Count > 0)
                    {
                        var ap = new double[allowed.Count * 3];
                        for (int k = 0; k < allowed.Count; k++) { ap[k * 3] = stock[allowed[k] * 3]; ap[k * 3 + 1] = stock[allowed[k] * 3 + 1]; ap[k * 3 + 2] = stock[allowed[k] * 3 + 2]; }
                        agrid = new Grid(ap);
                    }
                    for (int i = 0; i < total; i++)
                    {
                        if (forced.ContainsKey(i) || !ctx.IsMoving(bonesNow[near[i]])) continue;
                        if (agrid != null) nearSkin[i] = allowed[agrid.Nearest(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2])];
                        else forced[i] = ctx.Still;
                    }
                }
            }
            var raw = new Dictionary<int, byte[]>();
            foreach (var kv in p.Slots)
            {
                int size = kv.Value.Size;
                byte[] old = p.Raw[kv.Key];
                var b = new byte[total * size];
                bool sk = skin.Contains(kv.Key);
                if (grid != null)
                    for (int i = 0; i < total; i++)
                    {
                        int src = near[i], alt;
                        if (sk && nearSkin.TryGetValue(i, out alt)) src = alt;
                        Buffer.BlockCopy(old, src * size, b, i * size, size);
                    }
                raw[kv.Key] = b;
            }
            if (skin.Contains(20)) foreach (var kv in forced) SetBone(p, raw, kv.Key, kv.Value);
            // position
            Slot ps = p.Slots[0];
            if (ps.Size == 8 && ps.Fmt == 0x10)
            {
                byte[] head;
                raw[0] = Zft.PackPositions(pts, out head);
                var h = (byte[])p.Header.Clone();
                Buffer.BlockCopy(head, 0, h, 0x60, 0x20);
                p.Header = h;
            }
            else if (ps.Size == 12 && ps.Fmt == 6)
            {
                var b = new byte[total * 12];
                for (int i = 0; i < total * 3; i++) Zft.PutF(b, i * 4, pts[i]);
                raw[0] = b;
            }
            // normal
            if (p.Slots.ContainsKey(4) && p.Slots[4].Size == 4 && p.Slots[4].Fmt == 0x29)
            {
                byte[] b = raw[4];
                for (int i = 0; i < total; i++)
                    Zft.Put32(b, i * 4, OctWord(nrm[i * 3], nrm[i * 3 + 1], nrm[i * 3 + 2], BitConverter.ToUInt32(b, i * 4)));
            }
            p.Raw = raw; p.Points = pts; p.Tris = tris; p.Count = total; p.Changed = true;
        }

        // The car file: the game car's own, with the parts the pieces name replaced, the parts in keep left as
        // they are, and the others emptied. Returns the bytes of a loose resource's body and the new location record.
        public static byte[] Build(byte[] d, int virt, ref byte[] rsc, List<Piece> pieces, HashSet<string> keep, List<FlatSpec> flat,
                                   Action<string> log, out double[] boxLo, out double[] boxHi, out int used)
        {
            var r = new Res(d, virt);
            int dr = Zft.Drawable(r);
            var names = Zft.Bones(r, dr).Select(b => b.Name).ToList();
            var geoms = Zft.AllGeometries(r, dr);
            var stock = geoms.Select(g => new KeyValuePair<Geometry, Part>(g, Part.Read(r, g))).ToList();
            var ctx = new Ctx { Names = names, Log = log, Bones = Zft.Bones(r, dr) };
            foreach (var gp in stock)
            {
                int[] bb = gp.Value.BonesAny();
                if (bb == null) continue;
                foreach (int b in bb) { int n; ctx.Uses.TryGetValue(b, out n); ctx.Uses[b] = n + 1; }
            }
            var kinds = new[] { new[] { "door", @"^door_[dp]side_[fr]$" }, new[] { "boot", @"^boot(_?mesh)?$" }, new[] { "bonnet", @"^bonnet(_?mesh)?$" } };
            foreach (var kr in kinds)
            {
                var kind = new Kind();
                var rx = new Regex(kr[1]);
                foreach (var gp in stock)
                {
                    int[] bb = gp.Value.BonesAny();
                    if (bb == null) continue;
                    for (int k = 0; k < gp.Value.Count; k++)
                    {
                        if (bb[k] >= names.Count || !rx.IsMatch(names[bb[k]])) continue;
                        kind.Pts.Add(gp.Value.Points[k * 3]); kind.Pts.Add(gp.Value.Points[k * 3 + 1]); kind.Pts.Add(gp.Value.Points[k * 3 + 2]);
                        kind.Bone.Add(bb[k]);
                    }
                }
                if (kind.Bone.Count == 0) continue;
                kind.Grid = new Grid(kind.Pts.ToArray());
                ctx.Kinds[kr[0]] = kind;
            }
            // Bones that move in the game: only a piece that is that panel may hang on one. The rest of the body takes
            // the bone of the nearest vertex that stands still, or it would open with a door, turn with the steering
            // wheel or travel with a wheel (and go with it when the wheels are moved to the model's axles).
            var moving = new Regex(@"^(door_[dp]side_[fr]|door_extra_.*|doorcard_.*|boot(_?mesh)?|window_[lr][fr]|steering.*|wiper.*|gas|brake|clutch|shifter.*|handbrake|sunvisor.*|needle.*|wheel_.*|hub_.*|suspension_.*|sus_.*)$");
            var bonnet = new Regex(@"^bonnet(_?mesh)?$");
            bool ownBonnet = pieces.Any(q => q.Rigid != null && q.Rigid.Contains("bonnet"));
            ctx.Moving = new bool[names.Count];
            int[][] axleRoots = Zft.AxleRoots(ctx.Bones);
            for (int i = 0; i < names.Count; i++)
                ctx.Moving[i] = moving.IsMatch(names[i]) || (ownBonnet && bonnet.IsMatch(names[i]))
                    || (axleRoots != null && (Zft.UnderAny(ctx.Bones, i, axleRoots[0]) || Zft.UnderAny(ctx.Bones, i, axleRoots[1])));
            ctx.Still = Math.Max(0, names.IndexOf("bodyshell"));
            // flat texture places: every vertex of those parts takes the texture coordinates of one stock vertex (the
            // one of part From nearest a point): one plain spot of the texture
            var flatOf = new Dictionary<string, Dictionary<int, byte[]>>();
            foreach (var spec in flat)
            {
                Part sp = null;
                foreach (var gp in stock) if (gp.Key.Key == spec.From) { sp = gp.Value; break; }
                if (sp == null || sp.Count == 0) continue;
                int best = 0; double bd = double.MaxValue;
                for (int i = 0; i < sp.Count; i++)
                {
                    double dd = 0;
                    for (int a = 0; a < 3; a++) { double e = sp.Points[i * 3 + a] - spec.At[a]; dd += e * e; }
                    if (dd < bd) { bd = dd; best = i; }
                }
                var one = new Dictionary<int, byte[]>();
                foreach (int s in new[] { 24, 25, 28, 29, 30, 31 })
                    if (sp.Slots.ContainsKey(s))
                    {
                        var b = new byte[sp.Slots[s].Size];
                        Buffer.BlockCopy(sp.Raw[s], best * b.Length, b, 0, b.Length);
                        one[s] = b;
                    }
                foreach (string t in spec.Targets) flatOf[t] = one;
                if (log != null) log(string.Format(" flat texture place from part {0} at {1:0.00} {2:0.00} {3:0.00}", spec.From, sp.Points[best * 3], sp.Points[best * 3 + 1], sp.Points[best * 3 + 2]));
            }
            var byPart = new Dictionary<string, List<Piece>>();
            foreach (var q in pieces)
            {
                if (q.Part == null || q.T.Length == 0) continue;
                if (!byPart.ContainsKey(q.Part)) byPart[q.Part] = new List<Piece>();
                byPart[q.Part].Add(q);
            }
            used = 0;
            foreach (var gp in stock)
            {
                string key = gp.Key.Key; Part p = gp.Value;
                List<Piece> mine;
                if (byPart.TryGetValue(key, out mine))
                {
                    if (log != null) log(" part " + key);
                    Fill(p, mine, ctx);
                    used++;
                    Dictionary<int, byte[]> fl;
                    if (flatOf.TryGetValue(key, out fl))
                        foreach (var sb in fl)
                        {
                            if (!p.Slots.ContainsKey(sb.Key) || p.Slots[sb.Key].Size != sb.Value.Length) continue;
                            var all = new byte[sb.Value.Length * p.Count];
                            for (int i = 0; i < p.Count; i++) Buffer.BlockCopy(sb.Value, 0, all, i * sb.Value.Length, sb.Value.Length);
                            p.Raw[sb.Key] = all;
                        }
                }
                else if (!keep.Contains(key)) p.Clear();
            }
            foreach (var gp in stock)                    // an empty part keeps one hidden triangle: the game's lists stay whole
            {
                Part p = gp.Value;
                if (p.Count != 0) continue;
                p.Points = new double[9];
                foreach (var kv in p.Slots) p.Raw[kv.Key] = new byte[kv.Value.Size * 3];
                if (p.Slots[0].Size == 8)
                {
                    byte[] head;
                    p.Raw[0] = Zft.PackPositions(p.Points, out head);
                    var h = (byte[])p.Header.Clone();
                    Buffer.BlockCopy(head, 0, h, 0x60, 0x20);
                    p.Header = h;
                }
                p.Tris = new[] { 0, 1, 2 };
                p.Count = 3;
            }
            return Zft.Rebuild(d, virt, ref rsc, stock, out boxLo, out boxHi);
        }
    }

    static class Normals
    {
        // Vertex normals from the faces around each vertex.
        public static double[] OfFaces(double[] P, int[] T)
        {
            var acc = new double[P.Length];
            for (int t = 0; t + 2 < T.Length; t += 3)
            {
                int a = T[t], b = T[t + 1], c = T[t + 2];
                double ux = P[b * 3] - P[a * 3], uy = P[b * 3 + 1] - P[a * 3 + 1], uz = P[b * 3 + 2] - P[a * 3 + 2];
                double wx = P[c * 3] - P[a * 3], wy = P[c * 3 + 1] - P[a * 3 + 1], wz = P[c * 3 + 2] - P[a * 3 + 2];
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                foreach (int i in new[] { a, b, c }) { acc[i * 3] += nx; acc[i * 3 + 1] += ny; acc[i * 3 + 2] += nz; }
            }
            CarModel.Normalise(acc);
            return acc;
        }
    }
}
