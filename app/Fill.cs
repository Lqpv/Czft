// Fill.cs: puts the new model's pieces into the game car's parts and writes the car file.
// What a new vertex gets: its position and normal from the model; the rest (colours, texture coordinates, tangent's
// sign) from the nearest vertex of the game car's same part. Its bone comes from a vertex of the game car: for a
// door, bonnet or boot piece that panel's bone, for the rest of the body the bone of one that stands still and
// lies in the crash cage's group the bodyshell is in. Its place in the crash cage (slot 33) is then its own,
// worked out in the group of cells its bone uses (Cage.cs). A part drawn with the model's own pictures takes its
// texture coordinates from the model (Tex.cs).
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

        // The first bone of each vertex in a bone stream of that form; null for a form not known.
        static int[] MainBones(int size, byte[] b, int count)
        {
            var res = new int[count];
            if (size == 1) for (int i = 0; i < count; i++) res[i] = b[i];
            else if (size == 2) for (int i = 0; i < count; i++) res[i] = BitConverter.ToUInt16(b, i * 2);
            else if (size == 4) for (int i = 0; i < count; i++) res[i] = b[i * 4];
            else if (size == 8) for (int i = 0; i < count; i++) res[i] = BitConverter.ToUInt16(b, i * 8);
            else if (size == 16) for (int i = 0; i < count; i++) res[i] = (int)(BitConverter.ToUInt32(b, i * 16) & 0xFFF);
            else return null;
            return res;
        }

        // Binds vertex i to one bone alone, in whatever form the part keeps its bones. False: the form cannot name it.
        static bool SetBone(Part p, Dictionary<int, byte[]> raw, int i, int bone)
        {
            int size = p.Slots[20].Size;
            byte[] b = raw[20];
            if (size == 1) { if (bone > 255) return false; b[i] = (byte)bone; }
            else if (size == 2) Zft.Put16(b, i * 2, bone);
            else if (size == 4) { if (bone > 255) return false; b[i * 4] = (byte)bone; b[i * 4 + 1] = 0; b[i * 4 + 2] = 0; b[i * 4 + 3] = 0; }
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
            return true;
        }

        class Kind
        {
            public Grid Grid; public List<int> Bone = new List<int>(); public List<double> Pts = new List<double>();
        }

        // Vertices of the game car to take a bone and a place in the dent grid from.
        class Anchors
        {
            public List<int> Bone = new List<int>(); public List<double> Pts = new List<double>(); public List<ulong> Cell = new List<ulong>();
            Grid grid;
            public Grid Grid { get { if (grid == null && Bone.Count > 0) grid = new Grid(Pts.ToArray()); return grid; } }
            public void Add(double[] pts, int k, int bone, ulong cell)
            {
                Pts.Add(pts[k * 3]); Pts.Add(pts[k * 3 + 1]); Pts.Add(pts[k * 3 + 2]);
                Bone.Add(bone); Cell.Add(cell);
            }
        }

        class Ctx
        {
            public List<string> Names; public Dictionary<string, Kind> Kinds = new Dictionary<string, Kind>(); public bool[] Moving; public int Still;
            public Action<string> Log;
            // What a vertex is made of is a number it carries (slot 24). Some of the game car's numbers are its
            // lamps' own (red strip, reflector, lamp housing: they are found only at the lamps) and glow with the
            // lights. A body vertex of the model that stood near a lamp must not carry one: it takes the look of
            // the nearest vertex of the game car that is plain body.
            public HashSet<uint> LampLook = new HashSet<uint>(); public int LampLookFixed;
            public Dictionary<int, int> Uses = new Dictionary<int, int>();          // bone -> the game car's vertices on it
            public List<Bone> Bones;
            // The dent grid (slot 33: a cell's number, then the vertex's place in the cell): the cells the bodyshell
            // is in (null when the car has no such grid), the whole car's still vertices in those cells, and the
            // car's vertices bone by bone. A bumper, a wing or a skirt has cells of its own and can hang or fall
            // off; a triangle with one corner on such a bone and another on the body is pulled into a long spike
            // when it does, so nothing but a panel of its own may hang there.
            public HashSet<int> BodyCells;
            public Anchors Body = new Anchors();
            public Dictionary<int, Anchors> OfBone = new Dictionary<int, Anchors>();
            // The crash cage (null when the car has none), the cells of each of its groups, and for every bone the
            // group its vertices of the game car sit in. What was written: vertices in the cage, vertices riding.
            public Cage Cage; public List<int>[] CageCells; public Dictionary<int, int> GroupOf = new Dictionary<int, int>();
            public int InCage, Outside, Riding;
            // The lamp bones the model's own pieces hang on (Lamps.cs), and how many of its lamp vertices found the
            // game car's bone for their lamp.
            public HashSet<string> ModelLamps = new HashSet<string>();
            public int LampsOn, LampsOff;
            // The game car's bone for a lamp on the body: the first of the names that carries vertices of the car
            // and does not open or fall off with a door, the boot or the bonnet. -1: none.
            public int LampBone(string[] names)
            {
                foreach (string n in names)
                {
                    int bone = Names.IndexOf(n);
                    if (bone < 0 || !Uses.ContainsKey(bone)) continue;
                    bool loose = false;
                    for (int b = bone, hops = 0; b >= 0 && b < Bones.Count && hops < 12; b = Bones[b].Parent, hops++)
                        if (IsMoving(b) || Hinge.Hinged.IsMatch(Names[b]) || Names[b].StartsWith("door_") || Names[b].StartsWith("mirror")) { loose = true; break; }
                    if (!loose) return bone;
                }
                return -1;
            }
            // What hangs on each bone, for moving the hinges (Hinge.cs); null when nobody asks.
            public Panels Panels;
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
                    int[] pane = null; Grid paneGrid = null;
                    if (q.Rigid.StartsWith("bone:"))
                    {
                        string rn = q.Rigid.Substring(5);
                        bone = ctx.Carrier(rn);
                        if (Fitting.Window.IsMatch(rn))
                        {
                            // a door's window: the game car's window of that door, which winds down, and the look of its
                            // pane (the pane's own number: what breaks and what the door's switch moves); a car
                            // without one keeps the glass on the door
                            int[] now = p.BonesAny();
                            var idx = new List<int>();
                            if (bone >= 0 && now != null) for (int s = 0; s < p.Count; s++) if (now[s] == bone) idx.Add(s);
                            if (idx.Count == 0) bone = ctx.Carrier(Fitting.DoorOf(rn));
                            else
                            {
                                var lp = new double[idx.Count * 3];
                                for (int s = 0; s < idx.Count; s++) { lp[s * 3] = stock[idx[s] * 3]; lp[s * 3 + 1] = stock[idx[s] * 3 + 1]; lp[s * 3 + 2] = stock[idx[s] * 3 + 2]; }
                                pane = idx.ToArray(); paneGrid = new Grid(lp);
                            }
                        }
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
                    for (int i = 0; i < q.Verts; i++)
                    {
                        int v = start[k] + i;
                        forced[v] = bone;
                        if (paneGrid != null) near[v] = pane[paneGrid.Nearest(pts[v * 3], pts[v * 3 + 1], pts[v * 3 + 2])];
                        if (ctx.Panels != null) Panels.Add(ctx.Panels.Model, bone, pts[v * 3], pts[v * 3 + 1], pts[v * 3 + 2]);
                    }
                }
                int[] bonesNow = p.BonesAny();
                // A lamp of the model hangs on the game car's bone for that lamp, and takes its look from the game
                // car's vertices of that lamp, spread over the model's (Lamps.cs).
                var lampFrom = new Dictionary<int, KeyValuePair<int[], Grid>>();
                var lampBox = new Dictionary<int, Box3>();
                for (int k = 0; skin.Contains(20) && bonesNow != null && k < pieces.Count; k++)
                {
                    Piece q = pieces[k];
                    string own = string.IsNullOrEmpty(q.Rigid) ? Lamps.BoneOf(q) : null;
                    if (own == null) continue;
                    bool glass = q.Role == "lens";
                    var box = new Box3();
                    for (int i = 0; i < q.Verts; i++) box.Add(q.P[i * 3], q.P[i * 3 + 1], q.P[i * 3 + 2]);
                    if (ctx.Panels != null)
                    {
                        Box3 all;
                        if (!ctx.Panels.Lamp.TryGetValue(own, out all)) ctx.Panels.Lamp[own] = all = new Box3();
                        all.Add(box);
                    }
                    if (q.Role == "trim") continue;          // drawn with its picture: it stays on the body, the lights still go to it
                    int first = ctx.LampBone(Lamps.Wanted(own, glass)), second = -1;
                    // a tail lamp that is the brake lamp too
                    if (!glass && own.StartsWith("taillight_") && !ctx.ModelLamps.Contains("brakelight_" + own.Substring(10)))
                        second = ctx.LampBone(new[] { "brakelight_" + own.Substring(10) });
                    // a head lamp that is the high beam too (the game puts the dipped lamp out when the high beam is on)
                    else if (!glass && (own == "headlight_l" || own == "headlight_r") && !ctx.ModelLamps.Contains("headlight_hi_" + own.Substring(10)))
                        second = ctx.LampBone(new[] { "headlight_hi_" + own.Substring(10) });
                    if (first < 0)
                    {
                        // no bone of the car for it: it hangs on the body and does not glow for another lamp
                        if (!glass) for (int i = 0; i < q.Verts; i++) forced[start[k] + i] = ctx.Still;
                        // (a glass with no lamp glass of the car to look like is folded away: the lamp's own face shows)
                        else for (int i = 1; i < q.Verts; i++) { int v = start[k] + i, v0 = start[k]; pts[v * 3] = pts[v0 * 3]; pts[v * 3 + 1] = pts[v0 * 3 + 1]; pts[v * 3 + 2] = pts[v0 * 3 + 2]; }
                        ctx.LampsOff += q.Verts;
                        if (ctx.Log != null) ctx.Log("   lamp " + own + ": this car has no bone for it on the body");
                        continue;
                    }
                    if (second == first) second = -1;
                    int axis = box.Hi[0] - box.Lo[0] >= box.Hi[2] - box.Lo[2] ? 0 : 2;
                    double mid = (box.Lo[axis] + box.Hi[axis]) / 2;
                    if (ctx.Log != null) ctx.Log("   lamp " + own + " -> " + ctx.Names[first] + (second >= 0 ? " and " + ctx.Names[second] : ""));
                    for (int i = 0; i < q.Verts; i++)
                    {
                        int v = start[k] + i;
                        // (the half nearer the middle of the car brakes, the same on both sides)
                        int bone = second >= 0 && (axis == 0 ? Math.Abs(pts[v * 3]) < Math.Abs(mid) : pts[v * 3 + 2] < mid) ? second : first;
                        forced[v] = bone; ctx.LampsOn++;
                        KeyValuePair<int[], Grid> from;
                        if (!lampFrom.TryGetValue(bone, out from))
                        {
                            // the car's vertices of this lamp in this part, else of a lamp of its kind
                            var idx = new List<int>();
                            for (int s = 0; s < p.Count; s++) if (bonesNow[s] == bone) idx.Add(s);
                            // (a lamp's glass with none of this lamp's glass in the part would take another lamp's: a rear
                            // lamp under the smoked glass of the middle brake lamp. Left as none: the piece is folded away
                            // below and the lamp's own face shows)
                            if (idx.Count == 0 && !glass)
                                for (int s = 0; s < p.Count; s++)
                                    if (bonesNow[s] >= 0 && bonesNow[s] < ctx.Names.Count && Lamps.Kind(ctx.Names[bonesNow[s]]) == Lamps.Kind(ctx.Names[bone])
                                        && ctx.Names[bonesNow[s]].EndsWith("_glass") == glass) idx.Add(s);
                            Grid lg = null; var lb = new Box3();
                            if (idx.Count > 0)
                            {
                                var lp = new double[idx.Count * 3];
                                for (int s = 0; s < idx.Count; s++)
                                {
                                    lp[s * 3] = stock[idx[s] * 3]; lp[s * 3 + 1] = stock[idx[s] * 3 + 1]; lp[s * 3 + 2] = stock[idx[s] * 3 + 2];
                                    lb.Add(lp[s * 3], lp[s * 3 + 1], lp[s * 3 + 2]);
                                }
                                lg = new Grid(lp);
                            }
                            lampFrom[bone] = from = new KeyValuePair<int[], Grid>(idx.ToArray(), lg); lampBox[bone] = lb;
                        }
                        if (from.Value == null)
                        {
                            if (glass) { int v0 = start[k]; pts[v * 3] = pts[v0 * 3]; pts[v * 3 + 1] = pts[v0 * 3 + 1]; pts[v * 3 + 2] = pts[v0 * 3 + 2]; }
                            continue;
                        }
                        Box3 sb = lampBox[bone];
                        var m = new double[3];
                        for (int a = 0; a < 3; a++)
                        {
                            double wide = box.Hi[a] - box.Lo[a];
                            double t = wide > 1e-4 ? (pts[v * 3 + a] - box.Lo[a]) / wide : 0.5;
                            m[a] = sb.Lo[a] + t * (sb.Hi[a] - sb.Lo[a]);
                        }
                        near[v] = from.Key[from.Value.Nearest(m[0], m[1], m[2])];
                    }
                }
                if (ctx.BodyCells != null && skin.Contains(20)) { }        // bones and grid places are set together below
                else if (bonesNow != null && grid != null)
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
            if (ctx != null && ctx.LampLook.Count > 0 && grid != null && p.Slots.ContainsKey(24) && p.Slots[24].Size == 4)
            {
                var plain = new List<int>();
                for (int k = 0; k < p.Count; k++) if (!ctx.LampLook.Contains(BitConverter.ToUInt32(p.Raw[24], k * 4))) plain.Add(k);
                Grid pgrid = null;
                var look = new[] { 24, 25, 26, 28, 29, 30, 31 }.Where(p.Slots.ContainsKey).ToArray();
                for (int k = 0; k < pieces.Count && plain.Count > 0; k++)
                {
                    if (Lamps.Glows(pieces[k])) continue;
                    for (int i = start[k]; i < start[k] + pieces[k].Verts; i++)
                    {
                        if (!ctx.LampLook.Contains(BitConverter.ToUInt32(raw[24], i * 4))) continue;
                        if (pgrid == null)
                        {
                            var pp = new double[plain.Count * 3];
                            for (int j = 0; j < plain.Count; j++) { pp[j * 3] = stock[plain[j] * 3]; pp[j * 3 + 1] = stock[plain[j] * 3 + 1]; pp[j * 3 + 2] = stock[plain[j] * 3 + 2]; }
                            pgrid = new Grid(pp);
                        }
                        int src = plain[pgrid.Nearest(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2])];
                        foreach (int sl in look) Buffer.BlockCopy(p.Raw[sl], src * p.Slots[sl].Size, raw[sl], i * p.Slots[sl].Size, p.Slots[sl].Size);
                        ctx.LampLookFixed++;
                    }
                }
            }
            if (skin.Contains(20)) foreach (var kv in forced) SetBone(p, raw, kv.Key, kv.Value);
            if (ctx != null && ctx.BodyCells != null && skin.Contains(20))
            {
                bool cells = p.Slots.ContainsKey(33) && p.Slots[33].Size == 8;
                int[] bonesNow = p.BonesAny();
                // this part's own vertices that stand still in the bodyshell's cells (any that stand still, when the
                // part has no dent grid); a part with none takes the whole car's
                var inBody = new List<int>(); var still = new List<int>();
                if (bonesNow != null)
                    for (int k = 0; k < p.Count; k++)
                    {
                        if (ctx.IsMoving(bonesNow[k])) continue;
                        still.Add(k);
                        if (cells && ctx.BodyCells.Contains(BitConverter.ToUInt16(p.Raw[33], k * 8))) inBody.Add(k);
                    }
                List<int> own = cells ? inBody : still;
                Grid ogrid = null;
                if (own.Count > 0)
                {
                    var op = new double[own.Count * 3];
                    for (int k = 0; k < own.Count; k++) { op[k * 3] = stock[own[k] * 3]; op[k * 3 + 1] = stock[own[k] * 3 + 1]; op[k * 3 + 2] = stock[own[k] * 3 + 2]; }
                    ogrid = new Grid(op);
                }
                for (int i = 0; i < total; i++)
                {
                    double x = pts[i * 3], y = pts[i * 3 + 1], z = pts[i * 3 + 2];
                    int bone;
                    if (forced.TryGetValue(i, out bone))
                    {
                        Anchors on;
                        if (cells && ctx.OfBone.TryGetValue(bone, out on) && on.Grid != null) Zft.Put64(raw[33], i * 8, on.Cell[on.Grid.Nearest(x, y, z)]);
                    }
                    else if (ogrid != null)
                    {
                        int src = own[ogrid.Nearest(x, y, z)];
                        if (src == near[i]) continue;
                        foreach (int s in skin) Buffer.BlockCopy(p.Raw[s], src * p.Slots[s].Size, raw[s], i * p.Slots[s].Size, p.Slots[s].Size);
                        if (cells) Buffer.BlockCopy(p.Raw[33], src * 8, raw[33], i * 8, 8);
                    }
                    else if (ctx.Body.Grid != null)
                    {
                        int src = ctx.Body.Grid.Nearest(x, y, z);
                        if (SetBone(p, raw, i, ctx.Body.Bone[src]) && cells) Zft.Put64(raw[33], i * 8, ctx.Body.Cell[src]);
                    }
                }
            }
            // Every vertex's own place in the crash cage, in the group of cells its bone uses: the point it is at, or
            // the nearest point of those cells where the model reaches outside them. A vertex of a bone the cage
            // does not hold (a steering wheel, a wiper) rides that bone.
            if (ctx != null && ctx.Cage != null && skin.Contains(20) && p.Slots.ContainsKey(33) && p.Slots[33].Size == 8)
            {
                int[] bone = MainBones(p.Slots[20].Size, raw[20], total);
                var uvw = new double[3];
                for (int i = 0; bone != null && i < total; i++)
                {
                    int g, cell = -1; double off = 0;
                    if (ctx.GroupOf.TryGetValue(bone[i], out g)) cell = ctx.Cage.Best(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2], ctx.CageCells[g], uvw, out off);
                    if (cell >= 0)
                    {
                        Zft.Put64(raw[33], i * 8, Cage.InCell(cell, uvw));
                        if (off <= Cage.Near) ctx.InCage++; else ctx.Outside++;
                    }
                    else
                    {
                        Zft.Put64(raw[33], i * 8, Cage.OnBone(bone[i], pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]));
                        ctx.Riding++;
                    }
                }
            }
            // A part whose vertices name no bone is the body itself: each takes its place in the bodyshell's group
            // of cells. (Left with the place of the game car's nearest vertex, the far ends of a longer body held
            // on to cells in the middle of the car and did not dent.)
            else if (ctx != null && ctx.Cage != null && !p.Slots.ContainsKey(20) && p.Slots.ContainsKey(33) && p.Slots[33].Size == 8 && ctx.GroupOf.ContainsKey(ctx.Still))
            {
                List<int> body = ctx.CageCells[ctx.GroupOf[ctx.Still]];
                var uvw = new double[3];
                for (int i = 0; i < total; i++)
                {
                    double off;
                    int cell = ctx.Cage.Best(pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2], body, uvw, out off);
                    if (cell < 0) continue;
                    Zft.Put64(raw[33], i * 8, Cage.InCell(cell, uvw));
                    if (off <= Cage.Near) ctx.InCage++; else ctx.Outside++;
                }
            }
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

        // A kept part with the engine room pressed under the model's bonnet (Bay.cs).
        static void PressBay(Part p, BayPlan plan)
        {
            double[] pts = Bay.Press(p, plan);
            if (pts == null) return;
            Slot ps = p.Slots[0];
            if (ps.Size == 8 && ps.Fmt == 0x10)
            {
                byte[] head;
                p.Raw[0] = Zft.PackPositions(pts, out head);
                var h = (byte[])p.Header.Clone();
                Buffer.BlockCopy(head, 0, h, 0x60, 0x20);
                p.Header = h;
            }
            else if (ps.Size == 12 && ps.Fmt == 6)
            {
                var b = new byte[p.Count * 12];
                for (int i = 0; i < p.Count * 3; i++) Zft.PutF(b, i * 4, pts[i]);
                p.Raw[0] = b;
            }
            else return;
            p.Points = pts; p.Changed = true;
        }

        // The far file keeps the game car's shape, and the game draws that file's lamps from near too, over the
        // nearer files: the game car's lamps would glow on the new body, where the model has none. Its triangles
        // on lamp bones are taken out (the model's own lamps, in the nearer files, are what glows). Null when the
        // file has none.
        static readonly Regex LampBone = new Regex(@"(light|indicator)", RegexOptions.IgnoreCase);
        public static byte[] NoLamps(byte[] d, int virt, ref byte[] rsc, Action<string> log)
        {
            var r = new Res(d, virt);
            int dr = Zft.Drawable(r);
            var names = Zft.Bones(r, dr).Select(b => b.Name).ToList();
            var stock = Zft.AllGeometries(r, dr).Select(g => new KeyValuePair<Geometry, Part>(g, Part.Read(r, g))).ToList();
            int gone = 0;
            foreach (var gp in stock)
            {
                Part p = gp.Value;
                int[] bb = p.BonesAny();
                if (bb == null || p.Tris == null || p.Count == 0) continue;
                var left = new List<int>(p.Tris.Length);
                for (int t = 0; t + 2 < p.Tris.Length; t += 3)
                {
                    int n = 0;
                    for (int k = 0; k < 3; k++) { int b = bb[p.Tris[t + k]]; if (b >= 0 && b < names.Count && LampBone.IsMatch(names[b]) && !names[b].StartsWith("interior")) n++; }
                    if (n == 3) { gone++; continue; }
                    left.Add(p.Tris[t]); left.Add(p.Tris[t + 1]); left.Add(p.Tris[t + 2]);
                }
                if (left.Count == p.Tris.Length) continue;
                if (left.Count == 0) p.Clear(); else { p.Tris = left.ToArray(); p.Changed = true; }
            }
            if (gone == 0) return null;
            if (log != null) log(" the game car's lamps of this file: " + gone + " triangles taken out");
            double[] lo, hi;
            return Zft.Rebuild(d, virt, ref rsc, stock, out lo, out hi);
        }

        // The car file: the game car's own, with the parts the pieces name replaced, the parts in keep left as
        // they are, and the others emptied. Returns the bytes of a loose resource's body and the new location record.
        public static byte[] Build(byte[] d, int virt, ref byte[] rsc, List<Piece> pieces, HashSet<string> keep, List<FlatSpec> flat,
                                   Action<string> log, out double[] boxLo, out double[] boxHi, out int used, Texturing tex = null, Cage cage = null,
                                   Panels panels = null)
        {
            var r = new Res(d, virt);
            int dr = Zft.Drawable(r);
            var names = Zft.Bones(r, dr).Select(b => b.Name).ToList();
            var geoms = Zft.AllGeometries(r, dr);
            var stock = geoms.Select(g => new KeyValuePair<Geometry, Part>(g, Part.Read(r, g))).ToList();
            var ctx = new Ctx { Names = names, Log = log, Bones = Zft.Bones(r, dr), Panels = panels };
            LiverySurface livery = LiverySurface.Of(stock);
            string shotDir = Environment.GetEnvironmentVariable("CZFT_LIVERY_SHOT");
            List<double[]> shots = string.IsNullOrEmpty(shotDir) || livery == null ? null : new List<double[]>();
            if (shots != null) LiverySurface.Shot(System.IO.Path.Combine(shotDir, "game-" + stock.Count + ".png"), livery.Own());
            if (log != null && livery != null) log(" liveries: " + livery.Count + " triangles of the game car wear them");
            BayPlan bay = Bay.Plan(stock.Where(gp => gp.Key.Lod == 0).Select(gp => gp.Value), ctx.Bones, pieces);
            foreach (var gp in stock)
            {
                int[] bb = gp.Value.BonesAny();
                if (bb == null) continue;
                foreach (int b in bb) { int n; ctx.Uses.TryGetValue(b, out n); ctx.Uses[b] = n + 1; }
                if (panels != null && gp.Key.Lod == 0)
                    for (int k = 0; k < gp.Value.Count; k++) Panels.Add(panels.Stock, bb[k], gp.Value.Points[k * 3], gp.Value.Points[k * 3 + 1], gp.Value.Points[k * 3 + 2]);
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
            {
                // the numbers found at the lamps only: of the vertices carrying one, most stand within 4 cm of a
                // vertex on a lamp's bone
                const double cell = 0.04;
                var lit = new HashSet<long>();
                Func<double, double, double, long> key = (x, y, z) => ((long)Math.Floor(x / cell) + 4096) | ((long)Math.Floor(y / cell) + 4096) << 16 | ((long)Math.Floor(z / cell) + 4096) << 32;
                foreach (var gp in stock)
                {
                    Part sp = gp.Value;
                    int[] bb = sp.BonesAny();
                    if (bb == null || gp.Key.Lod != 0) continue;
                    for (int k = 0; k < sp.Count; k++)
                        if (bb[k] < names.Count && LampBone.IsMatch(names[bb[k]]) && !names[bb[k]].StartsWith("interior"))
                            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                                lit.Add(key(sp.Points[k * 3] + dx * cell, sp.Points[k * 3 + 1] + dy * cell, sp.Points[k * 3 + 2] + dz * cell));
                }
                var all = new Dictionary<uint, int>(); var close = new Dictionary<uint, int>();
                foreach (var gp in stock)
                {
                    Part sp = gp.Value;
                    uint sh = Zft.ShaderHash(r, dr, gp.Key.Shader);
                    if (gp.Key.Lod != 0 || sp.BonesAny() == null || !sp.Slots.ContainsKey(24) || sp.Slots[24].Size != 4) continue;
                    if (sh == 0x389206d1 || sh == 0xfa9cc069 || sh == 0x29648098) continue;
                    for (int k = 0; k < sp.Count; k++)
                    {
                        uint v = BitConverter.ToUInt32(sp.Raw[24], k * 4); int n;
                        all.TryGetValue(v, out n); all[v] = n + 1;
                        if (!lit.Contains(key(sp.Points[k * 3], sp.Points[k * 3 + 1], sp.Points[k * 3 + 2]))) continue;
                        close.TryGetValue(v, out n); close[v] = n + 1;
                    }
                }
                foreach (var kv in all) { int n; if (kv.Value >= 40 && close.TryGetValue(kv.Key, out n) && n * 10 >= kv.Value * 6) ctx.LampLook.Add(kv.Key); }
                if (log != null && ctx.LampLook.Count > 0) log(" the lamps' own looks: " + string.Join(" ", ctx.LampLook.Select(v => (v >> 24).ToString("x")).ToArray()));
            }
            foreach (Piece q in pieces) { string lamp = Lamps.BoneOf(q); if (lamp != null && q.Role != "lens") ctx.ModelLamps.Add(lamp); }
            // the dent grid: the bodyshell's cells, and the vertices to take a place in it from
            if (names.IndexOf("bodyshell") >= 0)
            {
                var bodyCells = new HashSet<int>();
                foreach (var gp in stock)
                {
                    Part sp = gp.Value;
                    int[] bb = sp.BonesAny();
                    if (bb == null || !sp.Slots.ContainsKey(33) || sp.Slots[33].Size != 8) continue;
                    for (int k = 0; k < sp.Count; k++) if (bb[k] == ctx.Still) bodyCells.Add(BitConverter.ToUInt16(sp.Raw[33], k * 8));
                }
                if (bodyCells.Count > 0)
                {
                    ctx.BodyCells = bodyCells;
                    foreach (var gp in stock)
                    {
                        Part sp = gp.Value;
                        int[] bb = sp.BonesAny();
                        if (bb == null || !sp.Slots.ContainsKey(33) || sp.Slots[33].Size != 8) continue;
                        for (int k = 0; k < sp.Count; k++)
                        {
                            ulong cell = BitConverter.ToUInt64(sp.Raw[33], k * 8);
                            Anchors on;
                            if (!ctx.OfBone.TryGetValue(bb[k], out on)) ctx.OfBone[bb[k]] = on = new Anchors();
                            on.Add(sp.Points, k, bb[k], cell);
                            if (!ctx.IsMoving(bb[k]) && bodyCells.Contains((int)(cell & 0xFFFF))) ctx.Body.Add(sp.Points, k, bb[k], cell);
                        }
                    }
                    if (log != null) log(string.Format(" dent grid: {0} cells of the bodyshell, {1} vertices to hold on to", bodyCells.Count, ctx.Body.Bone.Count));
                }
            }
            // the crash cage: the group of cells each bone's own vertices sit in (the one most of them name)
            if (cage != null)
            {
                var votes = new Dictionary<int, Dictionary<int, int>>();
                foreach (var gp in stock)
                {
                    Part sp = gp.Value;
                    int[] bb = sp.BonesAny();
                    if (bb == null || !sp.Slots.ContainsKey(33) || sp.Slots[33].Size != 8) continue;
                    for (int k = 0; k < sp.Count; k++)
                    {
                        int c = BitConverter.ToUInt16(sp.Raw[33], k * 8);
                        if (c >= cage.Count) continue;
                        Dictionary<int, int> v;
                        if (!votes.TryGetValue(bb[k], out v)) votes[bb[k]] = v = new Dictionary<int, int>();
                        int n; v.TryGetValue(cage.Group[c], out n); v[cage.Group[c]] = n + 1;
                    }
                }
                foreach (var kv in votes) ctx.GroupOf[kv.Key] = kv.Value.OrderByDescending(e => e.Value).ThenBy(e => e.Key).First().Key;
                ctx.Cage = cage; ctx.CageCells = cage.Cells();
                if (log != null) log(string.Format(" crash cage: {0} cells in {1} groups; {2} bones of this file sit in one", cage.Count, cage.Groups, ctx.GroupOf.Count));
            }
            // the model's own pictures: the material that draws a plain picture
            int sheetMat = -1;
            if (tex != null)
            {
                int sgAt = r.Ptr(dr + 0x10), n = sgAt < 0 ? 0 : r.U16(sgAt + 0x18);
                for (int i = 0; i < n && sheetMat < 0; i++) if (Zft.ShaderHash(r, dr, i) == Texturing.Plain) sheetMat = i;
                if (sheetMat < 0 && log != null) log(" no plain picture material in this file: the parts keep the game's own look");
            }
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
            // the game car's vertices of each panel that moves, part by part
            var panelAll = new Dictionary<string, List<int>>(); var panelPart = new Dictionary<string, Part>();
            foreach (var gp in stock)
            {
                Part sp = gp.Value; int[] bb = sp.BonesAny();
                if (bb == null || !sp.Slots.ContainsKey(24) || sp.Slots[24].Size != 4 || !Texturing.Generic(Zft.ShaderHash(r, dr, gp.Key.Shader))) continue;
                // (the outer skin has all four sets of coordinates; the door shuts and the trim, with other numbers, do not)
                if (!new[] { 28, 29, 30, 31 }.All(sp.Slots.ContainsKey)) continue;
                var of = new Dictionary<string, List<int>>();
                for (int k = 0; k < sp.Count; k++)
                {
                    if (bb[k] >= names.Count || !Fitting.Panel.IsMatch(names[bb[k]])) continue;
                    // (the panel's skin hangs on the hinge bone in one car and on its _mesh bone in another)
                    string pn = Fitting.PanelName(names[bb[k]]);
                    List<int> l; if (!of.TryGetValue(pn, out l)) of[pn] = l = new List<int>();
                    l.Add(k);
                }
                // (a panel of the model may be drawn by another part than the game car's own: the bonnet with the doors)
                // (of a panel only the vertices with the number most of it carries: a strip of trim along its foot has
                // another, and would paint a patch of the model's panel as trim)
                foreach (string pk in of.Keys.ToList())
                {
                    byte top = of[pk].GroupBy(k => sp.Raw[24][k * 4 + 3]).OrderByDescending(g => g.Count()).First().Key;
                    // (and of those, the ones whose other three bytes are not all zero: seen in the game, a panel's vertex
                    // with the number alone takes neither the panel's material nor a patterned paint job)
                    of[pk] = of[pk].Where(k => sp.Raw[24][k * 4 + 3] == top).ToList();
                }
                foreach (var e in of)
                    if (!panelAll.ContainsKey(e.Key) || panelAll[e.Key].Count < e.Value.Count)
                    {
                        // (kept apart: the part itself is filled anew below)
                        bool s25 = sp.Slots.ContainsKey(25) && sp.Slots[25].Size == 4;
                        var snap = new Part { Points = new double[e.Value.Count * 3] };
                        var r24 = new byte[e.Value.Count * 4]; var r25 = s25 ? new byte[e.Value.Count * 4] : null;
                        for (int k = 0; k < e.Value.Count; k++)
                        {
                            Array.Copy(sp.Points, e.Value[k] * 3, snap.Points, k * 3, 3);
                            Buffer.BlockCopy(sp.Raw[24], e.Value[k] * 4, r24, k * 4, 4);
                            if (s25) Buffer.BlockCopy(sp.Raw[25], e.Value[k] * 4, r25, k * 4, 4);
                        }
                        snap.Raw[24] = r24; if (s25) snap.Raw[25] = r25;
                        panelAll[e.Key] = Enumerable.Range(0, e.Value.Count).ToList(); panelPart[e.Key] = snap;
                    }
            }
            var byPart = new Dictionary<string, List<Piece>>();
            foreach (var q in pieces)
            {
                if (q.Part == null || q.T.Length == 0) continue;
                // a logo is its picture: without the sheet, or in a part that cannot hold its place on it, it is left out
                if (q.Role == "decal" && (tex == null || q.Image < 0 || !stock.Any(gp => gp.Key.Key == q.Part && Texturing.Holds(gp.Value)))) continue;
                if (!byPart.ContainsKey(q.Part)) byPart[q.Part] = new List<Piece>();
                byPart[q.Part].Add(q);
            }
            var drawn = new HashSet<int>();              // the materials that draw with the sheet in this file
            // A part can draw with one material only. Where pieces with pictures share a part with pieces without
            // (a game car with no trim part of its own puts trim in the paint's), those with pictures move to a part
            // of the same level that nothing else uses.
            if (sheetMat >= 0)
                foreach (string key in byPart.Keys.ToList())
                {
                    List<Piece> all = byPart[key];
                    if (all.All(q => q.Image >= 0) || !all.Any(q => q.Image >= 0)) continue;
                    Geometry from = stock.First(gp => gp.Key.Key == key).Key;
                    var spare = stock.Where(gp => gp.Key.Lod == from.Lod && !byPart.ContainsKey(gp.Key.Key) && !keep.Contains(gp.Key.Key) && Texturing.Holds(gp.Value)
                                                  && gp.Value.Slots.ContainsKey(20) && Texturing.Generic(Zft.ShaderHash(r, dr, gp.Key.Shader)))
                                     .OrderByDescending(gp => gp.Key.Model == from.Model).ThenByDescending(gp => gp.Value.Count).Select(gp => gp.Key.Key).FirstOrDefault();
                    if (spare == null) { if (log != null) log(" part " + key + " holds pieces with and without pictures and no part is free: they keep the game's look"); continue; }
                    byPart[spare] = all.Where(q => q.Image >= 0).ToList();
                    byPart[key] = all.Where(q => q.Image < 0).ToList();
                    foreach (var q in byPart[spare]) q.Part = spare;
                    if (log != null) log(" pieces with pictures move from part " + key + " to part " + spare);
                }
            used = 0;
            foreach (var gp in stock)
            {
                string key = gp.Key.Key; Part p = gp.Value;
                List<Piece> mine;
                if (byPart.TryGetValue(key, out mine))
                {
                    if (log != null) log(" part " + key);
                    if (log != null && Environment.GetEnvironmentVariable("CZFT_PIECES") != null)
                        foreach (var q in mine) log(string.Format("    piece {0} | {1} | {2} | bone {3} | rigid {4} | {5} tris | image {6}", q.Name, q.Role, q.Texture, q.Bone, q.Rigid, q.Tris, q.Image));
                    // drawn with the model's own pictures: every piece in it has one
                    bool logos = tex != null && mine.All(q => q.Role == "decal");
                    bool own = logos || (sheetMat >= 0 && Texturing.Holds(p) && mine.All(q => q.Image >= 0 && q.Role != "decal"));
                    // the model's lamp faces keep the part's glowing material, which takes the sheet as its picture and as what glows
                    uint shOf = Zft.ShaderHash(r, dr, gp.Key.Shader);
                    bool glow = own && !logos && ((mine.All(q => q.Role == "emissive") && shOf == Texturing.Glowing) || (mine.All(q => q.Role == "lightinner" || q.Role == "emissive") && shOf == Texturing.Lamp));
                    if (own) foreach (var q in mine) tex.Sheet.Apply(q);
                    Fill(p, mine, ctx);
                    used++;
                    if (own)
                    {
                        int size = p.Slots[28].Size, at = 0;
                        var uv = new byte[p.Count * size];
                        foreach (var q in mine)
                            for (int i = 0; i < q.Verts; i++, at++)
                            {
                                // two floats, or two 16-bit numbers with 8192 for one
                                if (size == 8) { Zft.PutF(uv, at * 8, q.UV[i * 2]); Zft.PutF(uv, at * 8 + 4, q.UV[i * 2 + 1]); }
                                else { Zft.Put16(uv, at * 4, (int)Math.Round(q.UV[i * 2] * 8192) & 0xFFFF); Zft.Put16(uv, at * 4 + 2, (int)Math.Round(q.UV[i * 2 + 1] * 8192) & 0xFFFF); }
                            }
                        p.Raw[28] = uv;
                        // the logos keep their part's see-through material; the rest take the plain picture one
                        if (!logos && !glow) Zft.Put16(d, r.Ptr(gp.Key.ModelAt + 0x20) + gp.Key.Index * 2, sheetMat);
                        drawn.Add(logos || glow ? gp.Key.Shader : sheetMat);
                        tex.Parts++;
                        if (log != null) log(logos ? "   the model's logos, drawn with its pictures" : glow ? "   the model's lamps, glowing with its pictures" : "   drawn with the model's pictures");
                        continue;
                    }
                    Dictionary<int, byte[]> fl;
                    if (flatOf.TryGetValue(key, out fl))
                        foreach (var sb in fl)
                        {
                            if (!p.Slots.ContainsKey(sb.Key) || p.Slots[sb.Key].Size != sb.Value.Length) continue;
                            var all = new byte[sb.Value.Length * p.Count];
                            for (int i = 0; i < p.Count; i++) Buffer.BlockCopy(sb.Value, 0, all, i * sb.Value.Length, sb.Value.Length);
                            p.Raw[sb.Key] = all;
                        }
                    bool twinPainted = true;       // vertices made twice at seams are all of the painted skin
                    if (livery != null && LiverySurface.Has(p))
                    {
                        int at = 0, laid = 0, twice = 0;
                        {
                            // (the roof first: the vertices made twice at seams then carry it too)
                            var skin = new bool[p.Count]; int sat = 0;
                            foreach (var q in mine) { if (q.Role == "paint" && q.Rigid == null) for (int i = 0; i < q.Verts && sat + i < skin.Length; i++) skin[sat + i] = true; sat += q.Verts; }
                            int roofed = livery.RoofByShape(p, skin);
                            if (log != null && roofed > 0) log("   roof: " + roofed + " vertices of the model's roof carry the roof's paint number");
                        }
                        foreach (var q in mine)
                        {
                            if (q.Role == "paint" || q.Role == "paintdoor")
                            {
                                // a panel with a paint number of its own takes its places from the game car's same panel:
                                // the number and the places go together (the boot's number with the bumper's places under
                                // it is painted plain)
                                int only = -1; Part pp;
                                if (q.Rigid != null && panelPart.TryGetValue(Fitting.PanelName(q.Rigid.StartsWith("bone:") ? q.Rigid.Substring(5) : q.Rigid), out pp)) only = pp.Raw[24][3];
                                twice += livery.Lay(p, at, q.Verts, only); laid += q.Verts;
                            }
                            at += q.Verts;
                        }
                        if (laid > 0) twice += LiverySurface.RoofEdges(p);
                        if (laid > 0 && shots != null) shots.AddRange(LiverySurface.Of(p));
                        if (log != null && laid > 0) log(string.Format("   liveries: {0} vertices take their place on the game car's livery pictures ({1} made twice at seams)", laid, twice));
                    }
                    // The bonnet, the boot and each door are painted on their own by the numbers their vertices carry
                    // (slots 24 and 25: the panel's number, and its zone). A vertex of the model on such a bone takes
                    // them from the game car's nearest vertex of that same panel, whatever panel lies nearest in space.
                    if (panelAll.Count > 0 && Texturing.Generic(Zft.ShaderHash(r, dr, gp.Key.Shader)) && p.Slots.ContainsKey(20) && p.Slots.ContainsKey(24) && p.Slots[24].Size == 4)
                    {
                        int[] nowBones = MainBones(p.Slots[20].Size, p.Raw[20], p.Count); int set = 0; var per = new Dictionary<string, int>();
                        // (only what is painted: the body's and the doors' skin)
                        var painted = new bool[p.Count]; int pat = 0;
                        foreach (var q in mine) { if (q.Role == "paint" || q.Role == "paintdoor") for (int i = 0; i < q.Verts; i++) painted[pat + i] = true; pat += q.Verts; }
                        for (int i = 0; nowBones != null && i < p.Count; i++)
                        {
                            List<int> of;
                            if (i < pat ? !painted[i] : !twinPainted) continue;
                            if (nowBones[i] >= names.Count || !Fitting.Panel.IsMatch(names[nowBones[i]]) || !panelAll.TryGetValue(Fitting.PanelName(names[nowBones[i]]), out of)) continue;
                            Part sp = panelPart[Fitting.PanelName(names[nowBones[i]])];
                            bool with25 = p.Slots.ContainsKey(25) && p.Slots[25].Size == 4 && sp.Raw.ContainsKey(25);
                            int best = of[0]; double bd = double.MaxValue;
                            foreach (int k in of)
                            {
                                double dx = sp.Points[k * 3] - p.Points[i * 3], dy = sp.Points[k * 3 + 1] - p.Points[i * 3 + 1], dz = sp.Points[k * 3 + 2] - p.Points[i * 3 + 2];
                                double dd = dx * dx + dy * dy + dz * dz;
                                if (dd < bd) { bd = dd; best = k; }
                            }
                            Buffer.BlockCopy(sp.Raw[24], best * 4, p.Raw[24], i * 4, 4);
                            if (with25) Buffer.BlockCopy(sp.Raw[25], best * 4, p.Raw[25], i * 4, 4);
                            set++;
                            string pnm = Fitting.PanelName(names[nowBones[i]]); int had; per.TryGetValue(pnm, out had); per[pnm] = had + 1;
                        }
                        if (log != null && set > 0) log("   panels: " + set + " vertices carry their own panel's paint numbers (" + string.Join(", ", per.Select(e => e.Key + " " + e.Value).ToArray()) + ")");
                    }
                }
                else if (!keep.Contains(key)) p.Clear();
                else
                {
                    int[] machinery = Bay.Machinery(p, ctx.Bones);
                    if (machinery != null)
                    {
                        if (log != null) log(string.Format(" kept part {0}: {1} triangles of the game car's body left out", key, (p.Tris.Length - machinery.Length) / 3));
                        p.Tris = machinery; p.Changed = true;
                    }
                    if (machinery != null && machinery.Length == 0) p.Clear();     // all of it was taken out
                    else PressBay(p, bay);
                }
            }
            if (tex != null && tex.Parts > 0)
            {
                // what the game car itself drew with those materials would show the sheet at its own places: emptied
                var mineNow = new HashSet<string>(byPart.Keys);
                foreach (var gp in stock)
                    if (drawn.Contains(gp.Key.Shader) && !mineNow.Contains(gp.Key.Key) && gp.Value.Count > 0) gp.Value.Clear();
                foreach (int m in drawn) Texturing.Point(d, r, dr, m, tex.Carrier);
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
            if (shots != null && shots.Count > 0) LiverySurface.Shot(System.IO.Path.Combine(shotDir, "model-" + stock.Count + ".png"), shots);
            if (ctx.Cage != null && log != null) log(string.Format(" crash cage: {0} new vertices in their bone's cells, {1} outside them and bound to the nearest point, {2} ride a bone the cage does not hold", ctx.InCage, ctx.Outside, ctx.Riding));
            if (log != null && ctx.LampLookFixed > 0) log(" body vertices that had taken a lamp's look: " + ctx.LampLookFixed + " (given the body's)");
            return Zft.Rebuild(d, virt, ref rsc, stock, out boxLo, out boxHi);
        }
    }

    static class Fitting
    {
        public static readonly Regex Window = new Regex(@"^window_[lr][fr]$");
        // The door a window is in (GTA V and the game name them alike: l = the driver's side).
        public static string DoorOf(string window) { return "door_" + (window[7] == 'l' ? "dside_" : "pside_") + window[8]; }
        public static string PanelName(string bone) { return bone.Replace("_mesh", ""); }
        // Panels the garage paints on their own: the bonnet, the boot and the doors.
        public static readonly Regex Panel = new Regex(@"^(bonnet(_?mesh)?|boot(_?mesh)?|door_[dp]side_[fr])$");
    }

    // The model's own pictures for a build: the sheet, and the game's picture it takes the place of.
    class Texturing
    {
        // The shader that draws one plain picture ("standard_vehicle"), and the names of its picture and of its
        // surface relief; the game's flat relief.
        public const uint Plain = 0x412da645, Diffuse = 0xc8e8c282, Bump = 0x1e77bf4c, Glowing = 0x29648098, Emissive = 0x8e0d63ee, Lamp = 0x03b27476;
        const ulong FlatBump = 0xad54f974b44dd962;
        public Sheet Sheet; public ulong Carrier;
        public int Parts;               // the parts drawn with the sheet in the file just built

        // The shaders of the game's all-purpose materials: their parts' vertices suit the plain picture shader too.
        public static bool Generic(uint shader) { return shader == 0x4aa38282 || shader == 0x476ac73a || shader == Plain; }
        // The part has texture coordinates in a form written here.
        public static bool Holds(Part p) { return p.Slots.ContainsKey(28) && (p.Slots[28].Size == 4 || p.Slots[28].Size == 8); }

        // Points a material's picture at the game's picture `carrier` and its relief at the flat one. A material:
        // +0x10 its texture records, +0x20 its list (byte +1: how many textures; from +8 pairs of a name and a
        // place in the records); a record's +0x30 is the texture's entry, whose +8 is the texture's name.
        public static void Point(byte[] d, Res r, int dr, int material, ulong carrier)
        {
            int sg = r.Ptr(dr + 0x10), sp = r.Ptr(sg + 0x10), m = r.Ptr(sp + material * 8);
            int records = r.Ptr(m + 0x10), list = r.Ptr(m + 0x20);
            if (records < 0 || list < 0) return;
            int n = r.U8(list + 1);
            for (int k = 0; k < n; k++)
            {
                uint name = r.U32(list + 8 + k * 8);
                if (name != Diffuse && name != Bump && name != Emissive) continue;
                int rec = r.Ptr(records + (int)r.U32(list + 12 + k * 8) * 2);
                int entry = rec < 0 ? -1 : r.Ptr(rec + 0x30);
                if (entry < 0) continue;
                Zft.Put64(d, entry + 8, name == Bump ? FlatBump : carrier);
            }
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
