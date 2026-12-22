// Hinge.cs: the hinges of the doors, the bonnet and the boot, moved to where the model's own panels are.
// A panel of the model hangs on the game car's bone for it and turns about that bone when it opens. The bone
// stands where the game car's hinge is, and the model's door is rarely there: it would swing about a line beside
// its own edge. So the bone is moved: to the model's own hinge bone when the model brings one that sits where a
// hinge of this car could sit on that panel, else to the spot of the model's panel that the game car's hinge has
// on its own (a tailgate hinged at its foot stays hinged at its foot). Nothing else moves: the bones under it (a
// handle, a mirror, a number plate), the collision parts and every vertex stay where they stand, and only turn
// about the new line.
// A bone's place is written in several places of a car's three files, and all of them must agree:
//   the skeleton: the bone's place under its parent, twice (the bone list and the list of rest places), the
//     places of the bones straight under it, and the inverse of where it stands;
//   the collision parts on the bone: each one's place under it;
//   the crash list of the far file: where the bone stands, and which point of the crash cage it rides.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Czft
{
    class Box3
    {
        public double[] Lo = { double.MaxValue, double.MaxValue, double.MaxValue }, Hi = { double.MinValue, double.MinValue, double.MinValue };
        public int Count;

        public void Add(double x, double y, double z)
        {
            Lo[0] = Math.Min(Lo[0], x); Lo[1] = Math.Min(Lo[1], y); Lo[2] = Math.Min(Lo[2], z);
            Hi[0] = Math.Max(Hi[0], x); Hi[1] = Math.Max(Hi[1], y); Hi[2] = Math.Max(Hi[2], z);
            Count++;
        }
        public void Add(Box3 o)
        {
            if (o.Count == 0) return;
            for (int a = 0; a < 3; a++) { Lo[a] = Math.Min(Lo[a], o.Lo[a]); Hi[a] = Math.Max(Hi[a], o.Hi[a]); }
            Count += o.Count;
        }
    }

    // What hangs on each bone (by its number): the game car's own vertices, and the model's that were hung on it
    // as a panel (Fill.cs).
    class Panels
    {
        public Dictionary<int, Box3> Stock = new Dictionary<int, Box3>(), Model = new Dictionary<int, Box3>();
        // the model's lamps, by the lamp bone each hangs on in the model (Lamps.cs)
        public Dictionary<string, Box3> Lamp = new Dictionary<string, Box3>();

        public static void Add(Dictionary<int, Box3> to, int bone, double x, double y, double z)
        {
            Box3 b;
            if (!to.TryGetValue(bone, out b)) to[bone] = b = new Box3();
            b.Add(x, y, z);
        }
    }

    static class Hinge
    {
        public static readonly Regex Hinged = new Regex(@"^(door_[dp]side_[fr]|bonnet|boot)$");
        // The model's own hinge bone is believed when it lies this near (metres) the spot the game car's hinge
        // would have on the model's panel; a hinge is not moved further than Reach.
        const double Trust = 0.30, Reach = 1.5;

        static bool Under(List<Bone> bones, int b, int root)
        {
            for (int hops = 0; b >= 0 && hops < 64; b = bones[b].Parent, hops++) if (b == root) return true;
            return false;
        }

        static double Dist(double[] a, double[] b)
        {
            return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));
        }

        // Where each hinge bone should stand: bone name -> place. bones: the game car's, panels: what hangs on
        // them, own: the model's own bones by name (or null).
        // A panel reaches away from its hinge along one line (a door backwards, a bonnet forwards, a tailgate up)
        // and is thin along another; it turns about the third, and along that one the hinge stays where it is.
        public static Dictionary<string, double[]> Targets(List<Bone> bones, Panels panels, Dictionary<string, double[]> own, Action<string> log)
        {
            var res = new Dictionary<string, double[]>();
            for (int h = 0; h < bones.Count; h++)
            {
                if (!Hinged.IsMatch(bones[h].Name)) continue;
                Box3 s = new Box3(), m = new Box3();
                for (int b = 0; b < bones.Count; b++)
                {
                    if (!Under(bones, b, h)) continue;
                    Box3 x;
                    if (panels.Stock.TryGetValue(b, out x)) s.Add(x);
                    if (panels.Model.TryGetValue(b, out x)) m.Add(x);
                }
                if (m.Count < 30 || s.Count == 0) continue;
                double[] at = bones[h].Pos;
                int reach = 0, thin = -1;
                for (int a = 1; a < 3; a++) if (Math.Abs((s.Lo[a] + s.Hi[a]) / 2 - at[a]) > Math.Abs((s.Lo[reach] + s.Hi[reach]) / 2 - at[reach])) reach = a;
                for (int a = 0; a < 3; a++) if (a != reach && (thin < 0 || s.Hi[a] - s.Lo[a] < s.Hi[thin] - s.Lo[thin])) thin = a;
                int spin = 3 - reach - thin;
                // a few pieces of the model on this bone are not its panel
                if (m.Hi[reach] - m.Lo[reach] < 0.5 * (s.Hi[reach] - s.Lo[reach])) continue;
                // the same distance from the edge the panel starts at, and from its outer face (the top, or the
                // side away from the middle of the car)
                var like = new double[3];
                like[reach] = (s.Lo[reach] + s.Hi[reach]) / 2 > at[reach] ? m.Lo[reach] + (at[reach] - s.Lo[reach]) : m.Hi[reach] + (at[reach] - s.Hi[reach]);
                bool high = thin == 2 || (s.Lo[thin] + s.Hi[thin]) / 2 > 0;
                like[thin] = high ? m.Hi[thin] + (at[thin] - s.Hi[thin]) : m.Lo[thin] + (at[thin] - s.Lo[thin]);
                like[spin] = at[spin];
                double[] to = like, o;
                string how = "the spot of the model's panel that the game car's hinge has on its own";
                if (own != null && own.TryGetValue(bones[h].Name, out o))
                {
                    double off = Math.Sqrt((o[reach] - like[reach]) * (o[reach] - like[reach]) + (o[thin] - like[thin]) * (o[thin] - like[thin]));
                    if (off <= Trust)
                    {
                        to = new double[3];
                        to[reach] = o[reach]; to[thin] = o[thin]; to[spin] = at[spin];
                        how = string.Format("the model's own hinge, {0:0.00} m from that spot", off);
                    }
                    else how += string.Format("; the model's own hinge is {0:0.00} m from it and hinged another way", off);
                }
                double far = Dist(to, at);
                if (far < 0.005) continue;
                if (far > Reach)
                {
                    if (log != null) log(string.Format(" hinge {0}: left where it is, the model's panel is {1:0.00} m away", bones[h].Name, far));
                    continue;
                }
                res[bones[h].Name] = new[] { to[0], to[1], to[2] };
                if (log != null) log(string.Format(" hinge {0}: {1:0.000} {2:0.000} {3:0.000} -> {4:0.000} {5:0.000} {6:0.000} ({7})",
                    bones[h].Name, at[0], at[1], at[2], to[0], to[1], to[2], how));
            }
            return res;
        }

        // Moves the hinge bones of one of the car's files (its data, as built) to their places. All three files of
        // a car must get the same.
        public static void Apply(byte[] d, int virt, Dictionary<string, double[]> targets, Action<string> log)
        {
            if (targets == null || targets.Count == 0) return;
            var r = new Res(d, virt);
            int dr = Zft.Drawable(r), sk = r.Ptr(dr + 0x18);
            if (sk < 0) return;
            List<Bone> bones = Zft.Bones(r, dr);
            int n = bones.Count;
            var shift = new double[n][];
            var placed = new bool[n];           // the bone itself was put at a place (not carried there by the bone over it)
            int rest = r.Ptr(sk + 0x38), inverse = r.Ptr(sk + 0x30);
            foreach (var kv in targets)
            {
                int h = bones.FindIndex(b => b.Name == kv.Key);
                if (h < 0 || shift[h] != null) continue;
                if (kv.Key == Bay.Engine)
                {
                    // the engine (Bay.cs) is carried, not re-hung: the bone's place changes and nothing makes up for it, so the bones
                    // under it and every vertex on them go along
                    Local(r, dr, rest, bones, h, new[] { kv.Value[0] - bones[h].Pos[0], kv.Value[1] - bones[h].Pos[1], kv.Value[2] - bones[h].Pos[2] }, 1);
                    continue;
                }
                // a door hangs under a bone of its own for sagging, at the same place: the two move as one
                int root = h;
                while (bones[root].Parent >= 0 && bones[bones[root].Parent].Name.StartsWith("door_droop") && Dist(bones[bones[root].Parent].Pos, bones[h].Pos) < 1e-3
                       && shift[bones[root].Parent] == null) root = bones[root].Parent;
                double[] delta = { kv.Value[0] - bones[h].Pos[0], kv.Value[1] - bones[h].Pos[1], kv.Value[2] - bones[h].Pos[2] };
                for (int b = h; ; b = bones[b].Parent) { shift[b] = delta; if (b == root) break; }
                placed[root] = true;
                Local(r, dr, rest, bones, root, delta, 1);
            }
            // a door's window and the bone that winds it go with the door's bone: the game puts them under the door by
            // the car's own measure, not by what the skeleton says, so that measure must stay the car's own
            for (int b = 0; b < n; b++)
            {
                int par = bones[b].Parent;
                if (par >= 0 && shift[par] != null && shift[b] == null && bones[b].Name.StartsWith("window_")) shift[b] = shift[par];
            }
            // a bone straight under a moved one stays where it stands
            for (int b = 0; b < n; b++)
            {
                int par = bones[b].Parent;
                if (par >= 0 && shift[par] != null && (shift[b] == null || placed[b])) Local(r, dr, rest, bones, b, shift[par], -1);
            }
            if (shift.All(s => s == null)) return;
            // the inverse of where each moved bone stands: the turn stays, the place takes the shift
            if (inverse >= 0)
                for (int b = 0; b < n; b++)
                {
                    if (shift[b] == null) continue;
                    int o = inverse + 64 * b;
                    for (int a = 0; a < 3; a++)
                    {
                        double v = r.F32(o + 48 + 4 * a) - (r.F32(o + 4 * a) * shift[b][0] + r.F32(o + 16 + 4 * a) * shift[b][1] + r.F32(o + 32 + 4 * a) * shift[b][2]);
                        Zft.PutF(d, o + 48 + 4 * a, v);
                    }
                }
            Collision(r, bones, shift, log);
            Crash(r, shift, log);
        }

        // Adds a shift of the car's own axes (sign times) to a bone's place under its parent, in both lists.
        static void Local(Res r, int dr, int rest, List<Bone> bones, int bone, double[] shift, int sign)
        {
            double[] local = shift;
            int par = bones[bone].Parent;
            if (par >= 0)
            {
                double[] q = bones[par].Rot;
                local = Turn(new[] { -q[0], -q[1], -q[2], q[3] }, shift);
            }
            int at = Zft.BoneAt(r, dr, bone);
            for (int a = 0; a < 3; a++)
            {
                double v = r.F32(at + 0x10 + 4 * a) + sign * local[a];
                Zft.PutF(r.D, at + 0x10 + 4 * a, v);
                if (rest >= 0) Zft.PutF(r.D, rest + 64 * bone + 48 + 4 * a, v);
            }
        }

        static double[] Turn(double[] q, double[] v)
        {
            double x = q[0], y = q[1], z = q[2], w = q[3];
            double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
            return new[] { v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx) };
        }

        // The collision parts on the moved bones: each keeps the place it stands at, so its place under its bone
        // takes the bone's shift the other way.
        static void Collision(Res r, List<Bone> bones, double[][] shift, Action<string> log)
        {
            byte[] d = r.D;
            int groups = r.Ptr(0x20), kids = r.Ptr(0x28);
            if (r.Ptr(0x10) < 0 || groups < 0 || kids < 0) return;
            int groupCount = r.U16(0x34), kidCount = r.U16(0x36), kept = 0;
            for (int c = 0; c < kidCount; c++)
            {
                int o = kids + c * 0x50, g = r.U16(o + 0x48);
                if (g >= groupCount) continue;
                int bone = r.U16(groups + g * 0x70 + 0x10);
                if (bone >= shift.Length || shift[bone] == null) continue;
                double[] q = bones[bone].Rot;
                double[] back = Turn(new[] { -q[0], -q[1], -q[2], q[3] }, shift[bone]);
                for (int a = 0; a < 3; a++) Zft.PutF(d, o + 16 + 4 * a, r.F32(o + 16 + 4 * a) - back[a]);
                kept++;
            }
            if (log != null && kept > 0) log(string.Format("   collision: {0} parts on the moved bones keep their places", kept));
        }

        // The far file's crash list: where each moved bone stands, and the point of the crash cage it rides, looked
        // for among the cells of the group it rode before.
        static void Crash(Res r, double[][] shift, Action<string> log)
        {
            byte[] d = r.D;
            int c = r.Ptr(0xA0);
            if (c < 0 || c + 0x28 > d.Length || r.U32(c + 4) != shift.Length) return;
            int list = r.Ptr(c + 0x20);
            if (list < 0 || list + 48 * shift.Length > d.Length) return;
            Cage cage = Cage.Read(r);
            List<int>[] cells = cage == null ? null : cage.Cells();
            int bound = 0; double worst = 0;
            var uvw = new double[3];
            for (int b = 0; b < shift.Length; b++)
            {
                if (shift[b] == null) continue;
                int at = list + 48 * b;
                var p = new double[3];
                for (int a = 0; a < 3; a++) { p[a] = r.F32(at + 16 + 4 * a) + shift[b][a]; Zft.PutF(d, at + 16 + 4 * a, p[a]); }
                int cell = r.U16(at + 8);
                if (cell == 0xFFFF || cage == null || cell >= cage.Count) continue;
                double off;
                int best = cage.Best(p[0], p[1], p[2], cells[cage.Group[cell]], uvw, out off);
                if (best < 0) continue;
                Zft.Put16(d, at + 8, best);
                for (int a = 0; a < 3; a++) Zft.Put16(d, at + 10 + 2 * a, (int)Math.Min(65535, Math.Max(0, Math.Round(uvw[a] * 65535))));
                bound++; worst = Math.Max(worst, off);
                if (off > 0.01 && log != null) log(string.Format("   crash list: bone {0} stands {1:0.000} m outside the cells it rides", b, off));
            }
            if (log != null) log(string.Format("   crash list: {0} bones bound to the cage again, the furthest {1:0.000} m from its cells", bound, worst));
        }
    }
}
