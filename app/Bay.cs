// Bay.cs: the game car's engine room under the model's bonnet.
// The game car's engine and what stands around it stay in the car (they are among the parts that are kept), as
// high as the game car's bonnet lets them be. Under a lower bonnet their top would stand out of it. So:
//   the engine itself (what hangs under the bone "engineblock") goes down as one piece, by as much as the
//     model's bonnet is lower than the game car's and a little more (the bone is moved: Hinge.cs);
//   what stands still around it (hoses, bottles, the battery: vertices on the body's own bones) is pressed down:
//     under the model's bonnet, the top 30 cm of the room is brought under the bonnet, the higher the more.
// The user may add a change of their own to both (Extra: metres further down, less than zero is up), and sees it
// in the window's picture before the car is built: the picture and the car are worked out by the same lines here.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Czft
{
    class BayPlan
    {
        public double Auto;             // the engine's own change of height (zero or less): what the bonnets ask for
        public double Roof, Floor;      // the room's top is brought under Roof; nothing at or under Floor moves
        public Box3 Bonnet;             // the model's bonnet
        public bool[] Skip, Carried;    // a bone: not of the room; under the engine's bone

        // A vertex's kind: 0 stays, 1 goes with the engine, 2 is pressed down with the room.
        public byte[] Kinds(Part p, int[] bb)
        {
            var k = new byte[p.Count];
            for (int i = 0; i < p.Count; i++)
            {
                int b = bb[i];
                if (b < 0 || b >= Skip.Length) continue;
                if (Carried[b]) { k[i] = 1; continue; }
                double x = p.Points[i * 3], y = p.Points[i * 3 + 1];
                if (!Skip[b] && x > Bonnet.Lo[0] && x < Bonnet.Hi[0] && y > Bonnet.Lo[1] && y < Bonnet.Hi[1]) k[i] = 2;
            }
            return k;
        }

        // How high the room goes in this part.
        public static double Top(Part p, byte[] kinds)
        {
            double top = double.MinValue;
            for (int i = 0; i < p.Count; i++) if (kinds[i] == 2) top = Math.Max(top, p.Points[i * 3 + 2]);
            return top;
        }
    }

    static class Bay
    {
        public const string Engine = "engineblock";
        public const double Least = -0.10, Most = 0.25;     // the user's own change, metres
        public static double Extra;                         // metres further down (the user's own)
        public static bool Carry = true;                    // false: the engine's bone cannot move, it is pressed like the rest

        static readonly Regex Out = new Regex(@"^(Interior|bonnet.*|door_.*|boot.*|wheel_.*|hub_.*|axle_.*|sus.*|steer.*|camber_.*|spacer_.*|window_.*|wiper.*|mirror.*)$", RegexOptions.IgnoreCase);
        static readonly Regex BonnetBone = new Regex(@"^bonnet(_?mesh)?$");

        // A kept part is kept for the game car's machinery (engine, frame, axles, exhaust). It may hold pieces of
        // the game car's body as well (the windscreen's frame and wipers, a bumper, the grille, the bonnet's
        // lining): those would show beside the model's own, so their triangles are left out. Null: none are.
        static readonly Regex Body = new Regex(@"^(bodyshell|bumper_.*|bonnet.*|boot.*|wing_.*|door_[dp]side_[fr]|quarter.*|roof.*|grill.*|windscreen.*|window_.*|wiper.*|mirror.*|headlight.*|taillight.*|indicator.*)$", RegexOptions.IgnoreCase);
        // What the user took out by hand: names of groups of the game car's pieces (Group below).
        public static HashSet<string> Dropped = new HashSet<string>();

        // Pieces go by the bone they hang on; the four wheels' and the two sides' copies of a thing are one group.
        static readonly Regex SideEnd = new Regex(@"_(lf|rf|lr|rr|lm|rm|l|r|dside_[fr]|pside_[fr])$", RegexOptions.IgnoreCase);
        public static string Group(string bone)
        {
            string n = SideEnd.Replace(bone ?? "", "").ToLowerInvariant();
            // the usual machinery goes by what it is, whatever the car calls its pieces
            if (Regex.IsMatch(n, @"^(engine|deform_skinbone|radiator)")) return "engine";
            if (n.StartsWith("exhaust")) return "exhaust";
            if (n == "chassis" || n == "frame") return "chassis";
            if (Regex.IsMatch(n, @"^(shock|link|strut|spacer_sus|steer_|sus|spring|arb|damper|truck_shock|leaf|coil|wishbone)")) return "suspension";
            if (Regex.IsMatch(n, @"^(axle|hub|spacer_wheel|spacer_driveshaft|wheel_turn|brakedisc|caliper|diff|driveshaft|drive_shaft|prop|transmission|gearbox)")) return "axles";
            if (n.StartsWith("skidplate")) return "skid";
            if (n.StartsWith("fuel_tank")) return "tank";
            if (Regex.IsMatch(n, @"^(interior|steeringcolumn|steeringwheel|gas|brake|clutch|doorcard|seat|dash|handbrake|gear)")) return "cabin";
            return n;
        }

        // A group is cut into its separate pieces (triangles that touch), so the user can take out one pillar and
        // keep the floor: the large ones are numbered "group:1", "group:2".., the crumbs are "group:0". `next`
        // carries the numbers on from part to part. One name for each triangle of `tris`.
        public static string[] PieceKeys(Part sp, int[] tris, int[] bb, List<Bone> bones, Dictionary<string, int> next)
        {
            int n = tris.Length / 3;
            var group = new string[n];
            var root = new int[n];
            for (int t = 0; t < n; t++)
            {
                int b = bb == null ? -1 : TriBone(bb, tris, t * 3);
                group[t] = b >= 0 && b < bones.Count ? Group(bones[b].Name) : "other";
                root[t] = t;
            }
            Func<int, int> find = null;
            find = a => { while (root[a] != a) { root[a] = root[root[a]]; a = root[a]; } return a; };
            var at = new Dictionary<string, int>();                 // a place and a group -> a triangle there
            for (int t = 0; t < n; t++)
                for (int k = 0; k < 3; k++)
                {
                    int v = tris[t * 3 + k] * 3;
                    string place = group[t] + "|" + Math.Round(sp.Points[v] * 500) + "," + Math.Round(sp.Points[v + 1] * 500) + "," + Math.Round(sp.Points[v + 2] * 500);
                    int other;
                    if (at.TryGetValue(place, out other)) root[find(t)] = find(other); else at[place] = t;
                }
            var size = new Dictionary<int, int>();
            for (int t = 0; t < n; t++) { int r = find(t), c; size.TryGetValue(r, out c); size[r] = c + 1; }
            var name = new Dictionary<int, string>();
            foreach (var g in group.Distinct().ToList())
            {
                int from; next.TryGetValue(g, out from);
                var big = size.Where(e => group[e.Key] == g && e.Value >= 24).OrderByDescending(e => e.Value).ThenBy(e => e.Key).Take(40).ToList();
                foreach (var e in big) name[e.Key] = g + ":" + (++from);
                next[g] = from;
            }
            var keys = new string[n];
            for (int t = 0; t < n; t++) { string k; keys[t] = name.TryGetValue(find(t), out k) ? k : group[t] + ":0"; }
            return keys;
        }

        // The pieces as the last picture had them (pieces.bin in the work folder): every point of each, so a
        // triangle of any of the car's three files finds the piece it belongs to by where it is.
        static Dictionary<string, Dictionary<long, string>> pieceAt;
        static long CellOf(double x, double y, double z) { return ((long)Math.Floor(x / 0.05) + 4096) << 40 | ((long)Math.Floor(y / 0.05) + 4096) << 20 | ((long)Math.Floor(z / 0.05) + 4096); }

        public static void SavePieces(string path, Dictionary<string, List<double>> points)
        {
            using (var w = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write)))
            {
                w.Write(points.Count);
                foreach (var kv in points)
                {
                    w.Write(kv.Key);
                    var cells = new HashSet<long>();
                    for (int i = 0; i + 2 < kv.Value.Count; i += 3) cells.Add(CellOf(kv.Value[i], kv.Value[i + 1], kv.Value[i + 2]));
                    w.Write(cells.Count);
                    foreach (long c in cells) w.Write(c);
                }
            }
        }

        public static void LoadPieces(string path)
        {
            pieceAt = null;
            if (!Dropped.Any(d => d.Contains(":")) || !File.Exists(path)) return;
            pieceAt = new Dictionary<string, Dictionary<long, string>>();
            using (var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read)))
            {
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    string key = r.ReadString(); int cells = r.ReadInt32();
                    string g = key.Substring(0, key.IndexOf(':'));
                    Dictionary<long, string> map;
                    if (!pieceAt.TryGetValue(g, out map)) pieceAt[g] = map = new Dictionary<long, string>();
                    // a cell two pieces share goes to the one taken out last of all: a kept piece keeps its triangles
                    for (int c = 0; c < cells; c++) { long cell = r.ReadInt64(); string was; if (!map.TryGetValue(cell, out was) || Dropped.Contains(was)) map[cell] = key; }
                }
            }
        }

        // Is this triangle of the group in a piece the user took out?
        static bool PieceGone(string g, double[] P, int a, int b, int c)
        {
            Dictionary<long, string> map;
            if (pieceAt == null || !pieceAt.TryGetValue(g, out map)) return false;
            foreach (int v in new[] { a, b, c })
                for (int reach = 0; reach <= 2; reach++)
                {
                    string found = null; bool kept = false;
                    for (int dx = -reach; dx <= reach; dx++) for (int dy = -reach; dy <= reach; dy++) for (int dz = -reach; dz <= reach; dz++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz))) != reach) continue;
                        string key;
                        if (!map.TryGetValue(CellOf(P[v * 3] + dx * 0.05, P[v * 3 + 1] + dy * 0.05, P[v * 3 + 2] + dz * 0.05), out key)) continue;
                        if (Dropped.Contains(key)) found = key; else kept = true;
                    }
                    if (kept) return false;
                    if (found != null) return true;
                }
            return false;
        }

        // the bone most of a triangle's corners hang on (its first corner's when all three differ)
        public static int TriBone(int[] bb, int[] tris, int t)
        {
            int a = bb[tris[t]], b = bb[tris[t + 1]], c = bb[tris[t + 2]];
            return b == c ? b : a;
        }

        public static int[] Machinery(Part p, List<Bone> bones)
        {
            if (p.Count == 0 || p.Tris == null) return null;
            int[] bb = p.BonesAny();
            if (bb == null) return null;
            var body = new bool[bones.Count];
            for (int b = 0; b < bones.Count; b++) body[b] = Body.IsMatch(bones[b].Name);
            var res = new List<int>(p.Tris.Length);
            for (int t = 0; t + 2 < p.Tris.Length; t += 3)
            {
                int n = 0;
                for (int k = 0; k < 3; k++) { int b = bb[p.Tris[t + k]]; if (b >= 0 && b < body.Length && body[b]) n++; }
                if (n >= 2) continue;
                res.Add(p.Tris[t]); res.Add(p.Tris[t + 1]); res.Add(p.Tris[t + 2]);
            }
            int[] left = res.Count == p.Tris.Length || res.Count == 0 ? p.Tris : res.ToArray();
            if (Dropped.Count > 0)
            {
                var kept = new List<int>(left.Length);
                for (int t = 0; t + 2 < left.Length; t += 3)
                {
                    int b = TriBone(bb, left, t);
                    string g = b >= 0 && b < bones.Count ? Group(bones[b].Name) : "other";
                    if (Dropped.Contains(g) || PieceGone(g, p.Points, left[t], left[t + 1], left[t + 2])) continue;
                    kept.Add(left[t]); kept.Add(left[t + 1]); kept.Add(left[t + 2]);
                }
                left = kept.ToArray();
            }
            return left.Length == p.Tris.Length ? null : left;
        }

        // Null when the model brings no bonnet of its own, or the game car has none.
        public static BayPlan Plan(IEnumerable<Part> stock, List<Bone> bones, List<Piece> pieces)
        {
            var m = new Box3(); var s = new Box3();
            foreach (var q in pieces)
                if (q.Rigid != null && q.Rigid.Contains("bonnet"))
                    for (int i = 0; i < q.Verts; i++) m.Add(q.P[i * 3], q.P[i * 3 + 1], q.P[i * 3 + 2]);
            if (m.Count < 30) return null;
            int n = bones.Count;
            var plan = new BayPlan { Bonnet = m, Skip = new bool[n], Carried = new bool[n] };
            var lid = new bool[n];
            for (int b = 0; b < n; b++)
                for (int up = b, hops = 0; up >= 0 && hops < 32; up = bones[up].Parent, hops++)
                {
                    if (bones[up].Name == Engine) plan.Carried[b] = true;
                    if (Out.IsMatch(bones[up].Name)) plan.Skip[b] = true;
                    if (BonnetBone.IsMatch(bones[up].Name)) lid[b] = true;
                }
            foreach (Part p in stock)
            {
                if (p.Count == 0 || p.Points == null) continue;
                int[] bb = p.BonesAny();
                if (bb == null) continue;
                for (int i = 0; i < p.Count; i++)
                    if (bb[i] >= 0 && bb[i] < n && lid[bb[i]]) s.Add(p.Points[i * 3], p.Points[i * 3 + 1], p.Points[i * 3 + 2]);
            }
            if (s.Count == 0) return null;
            double auto = m.Hi[2] - s.Hi[2] - 0.02;
            plan.Auto = auto < -0.03 && auto >= -0.5 ? auto : 0;
            plan.Roof = m.Hi[2] - 0.05; plan.Floor = plan.Roof - 0.30;
            return plan;
        }

        // The engine's whole change of height.
        public static double Drop(BayPlan plan, double extra) { return plan.Auto - extra; }

        // Where a vertex of a kept part stands in the end. top: BayPlan.Top of its part. moved: the engine's
        // vertices are told as moved (the picture), or left to their bone (the car's file).
        public static double Z(BayPlan plan, byte kind, double z, double top, double extra, bool moved)
        {
            if (kind == 1 && Carry) return moved ? z + Drop(plan, extra) : z;
            if (kind == 0 || z <= plan.Floor) return z;
            double roof = Math.Max(plan.Floor + 0.02, plan.Roof - extra);
            // the engine, when its bone cannot move, is pressed against its own top
            double t = kind == 1 ? Math.Max(top, z) : top;
            if (t <= roof) return z;
            return plan.Floor + (z - plan.Floor) * (roof - plan.Floor) / (t - plan.Floor);
        }

        // A kept part's points with the room pressed down, or null when nothing of it moves.
        public static double[] Press(Part p, BayPlan plan)
        {
            if (plan == null || p.Count == 0 || p.Points == null) return null;
            int[] bb = p.BonesAny();
            if (bb == null) return null;
            byte[] kinds = plan.Kinds(p, bb);
            double top = BayPlan.Top(p, kinds);
            double[] pts = null;
            for (int i = 0; i < p.Count; i++)
            {
                double z = p.Points[i * 3 + 2], to = Z(plan, kinds[i], z, top, Extra, false);
                if (Math.Abs(to - z) < 1e-6) continue;
                if (pts == null) pts = (double[])p.Points.Clone();
                pts[i * 3 + 2] = to;
            }
            return pts;
        }

        // What the window needs to draw the kept parts with any change of the user's: the plan, and each drawn
        // part's top and kinds, in the order of the picture's first solids.
        public static void Save(string path, BayPlan plan, List<KeyValuePair<double, byte[]>> parts)
        {
            using (var w = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write)))
            {
                w.Write(0x31594142); w.Write(parts.Count);                      // "BAY1"
                w.Write(plan.Auto); w.Write(plan.Roof); w.Write(plan.Floor);
                foreach (var kv in parts) { w.Write(kv.Key); w.Write(kv.Value.Length); w.Write(kv.Value); }
            }
        }

        public static BayPlan Load(string path, List<KeyValuePair<double, byte[]>> parts)
        {
            using (var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read)))
            {
                if (r.ReadInt32() != 0x31594142) throw new Failure("ملف المعاينة قديم");
                int n = r.ReadInt32();
                var plan = new BayPlan { Auto = r.ReadDouble(), Roof = r.ReadDouble(), Floor = r.ReadDouble() };
                for (int i = 0; i < n; i++) { double top = r.ReadDouble(); int c = r.ReadInt32(); parts.Add(new KeyValuePair<double, byte[]>(top, r.ReadBytes(c))); }
                return plan;
            }
        }
    }
}
