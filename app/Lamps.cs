// Lamps.cs: the model's lamps on the game car's lamps.
// A lamp of the game glows by the bone its vertices hang on: what hangs on brakelight_l glows when the car brakes,
// on reversinglight_l when it reverses, and so on, and the light a lamp throws comes from where that bone stands.
// So a lamp of the model has to hang on the game car's bone for the same lamp (not on the bone of whatever lamp of
// the game car happens to be nearest: tail lamps that blink as indicators), and that bone has to stand at the
// model's lamp (else the light comes out of the bodywork where the game car's lamp was).
// A model made for GTA V tells its lamps by the bone each piece hangs on (headlight_l, taillight_r,
// reversinglight_l, indicator_lf ...), which is the start of the piece's name here. Its tail lamp is its brake lamp
// too when it has no brake lamp of its own: half of it then hangs on the tail bone and half on the brake bone.
// A bone under a door, the boot or the bonnet is not taken for a lamp on the body: the lamp would swing open with
// it. That lamp does not glow, but the bone is still moved, so its light comes from the right place.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Czft
{
    static class Lamps
    {
        // head, stop, rev, ind, fog: the kind of lamp a bone of that name is, or null.
        public static string Kind(string bone)
        {
            if (bone == null) return null;
            if (bone.EndsWith("_glass")) bone = bone.Substring(0, bone.Length - 6);
            if (bone.StartsWith("headlightcase")) return null;
            if (bone.StartsWith("headlight")) return "head";
            if (bone.StartsWith("taillight") || bone.StartsWith("brakelight")) return "stop";
            if (bone.StartsWith("reversinglight")) return "rev";
            if (bone.StartsWith("indicator")) return "ind";
            if (bone.StartsWith("foglight")) return "fog";
            return null;
        }

        public static bool Glows(Piece q) { return q.Role == "lightinner" || q.Role == "lens" || q.Role == "emissive"; }

        // The lamp bone of the model a piece hangs on, or null.
        public static string BoneOf(Piece q)
        {
            // (a lamp drawn as trim with the model's own picture of it does not glow itself, but is still the lamp
            // its lights start from)
            if (!Glows(q) && q.Role != "trim") return null;
            string n = q.Name ?? "";
            int dot = n.IndexOf('.');
            if (dot >= 0) n = n.Substring(0, dot);
            return Kind(n) != null ? n : null;
        }

        static string Word(string bone) { int u = bone.IndexOf('_'); return u < 0 ? bone : bone.Substring(0, u); }
        static string Tail(string bone) { int u = bone.IndexOf('_'); return u < 0 ? "" : bone.Substring(u); }

        // The game car's bones a lamp of the model may hang on, the best first.
        public static string[] Wanted(string bone, bool glass)
        {
            var w = new List<string> { bone };
            string word = Word(bone), tail = Tail(bone);
            if (word == "taillight") w.Add("brakelight" + tail);
            else if (word == "brakelight") w.Add("taillight" + tail);
            else if (bone == "headlight_l") w.Add("headlight_hi_l");
            else if (bone == "headlight_r") w.Add("headlight_hi_r");
            else if (bone == "indicator_lf") w.Add("indicator_lm");
            else if (bone == "indicator_rf") w.Add("indicator_rm");
            // (a lamp's glass is named either way: headlight_l_glass, taillight_glass_l)
            return glass ? w.SelectMany(x => new[] { x + "_glass", Word(x) + "_glass" + Tail(x) }).Distinct().ToArray() : w.ToArray();
        }

        // The light a lamp throws. A car's record (CarRecord.cs) lists its lights in 64-byte rows: the place (three
        // numbers and the first again), the way it shines, its up, two names of what it shines with, the kind of
        // light, a flag. The places are the game car's lamps: left there, the light of a brake lamp starts inside
        // the new body where the game car's lamp was, and its pattern shows on the bodywork. Each light of a
        // lamp goes to the model's lamp of that kind on that side, just outside its face.
        public class LightPlan
        {
            public Dictionary<string, Box3> Model;                                           // the model's lamps, by its lamp bone
            public Dictionary<string, double[]> Bones = new Dictionary<string, double[]>();  // the game car's lamp bones, where they stood
            public List<Piece> Pieces;                                                       // the whole model, as fitted
            public List<double[]> PlateLamps = new List<double[]>();                         // the plate lamps that moved: where each stood, and by how much
            public Action<string> Log;
        }

        // The model's outermost face before (or behind) a lamp: a lamp's own piece is often set back behind a cover
        // or a frame, and a light that starts behind those shines out through the gaps around them.
        static double Outside(LightPlan plan, Box3 lamp, bool front)
        {
            double y = front ? lamp.Hi[1] : lamp.Lo[1];
            if (plan.Pieces == null) return y;
            double face = y;
            foreach (Piece q in plan.Pieces)
                for (int i = 0; i < q.Verts; i++)
                {
                    double px = q.P[i * 3], py = q.P[i * 3 + 1], pz = q.P[i * 3 + 2];
                    if (px < lamp.Lo[0] - 0.03 || px > lamp.Hi[0] + 0.03 || pz < lamp.Lo[2] - 0.03 || pz > lamp.Hi[2] + 0.03) continue;
                    if (front ? (py > y && py < face + 0.3) : (py < y && py > face - 0.3)) y = py;
                }
            return y;
        }
        public static LightPlan Plan;
        public const uint LightRow = 0x689f5ca3;
        const uint Reversing = 0x179ee099;

        static Box3 ModelLamp(Dictionary<string, Box3> model, string kind, string word, char side, bool front)
        {
            Box3 best = null; int rank = 0;
            foreach (var kv in model)
            {
                if (Kind(kv.Key) != kind || kv.Value.Count == 0) continue;
                double cx = (kv.Value.Lo[0] + kv.Value.Hi[0]) / 2, cy = (kv.Value.Lo[1] + kv.Value.Hi[1]) / 2;
                if (Side(cx) != side || (cy > 0) != front) continue;
                int r = Word(kv.Key) == word ? 2 : 1;
                if (r > rank) { best = new Box3(); rank = r; }
                if (r == rank) best.Add(kv.Value);
            }
            return best;
        }

        public static int MoveLights(CarRecord rec)
        {
            LightPlan plan = Plan;
            if (plan == null || plan.Model == null || plan.Model.Count == 0) return 0;
            int moved = 0;
            byte[] d = rec.Image;
            foreach (int at in rec.ElementsOf(LightRow))
            {
                double x = BitConverter.ToSingle(d, at), y = BitConverter.ToSingle(d, at + 4), z = BitConverter.ToSingle(d, at + 8);
                if (x == 0 && y == 0 && z == 0) continue;
                // the light of a plate lamp goes with its lamp
                double[] pl = plan.PlateLamps.FirstOrDefault(q => Math.Sqrt((q[0] - x) * (q[0] - x) + (q[1] - y) * (q[1] - y) + (q[2] - z) * (q[2] - z)) < 0.12);
                if (pl != null)
                {
                    Zft.PutF(d, at, x + pl[3]); Zft.PutF(d, at + 4, y + pl[4]); Zft.PutF(d, at + 8, z + pl[5]); Zft.PutF(d, at + 12, x + pl[3]);
                    moved++;
                    if (plan.Log != null) plan.Log(string.Format(" light of a plate lamp: {0:0.000} {1:0.000} {2:0.000} -> {3:0.000} {4:0.000} {5:0.000}", x, y, z, x + pl[3], y + pl[4], z + pl[5]));
                    continue;
                }
                // the lamp it is the light of: the game car's nearest lamp bone
                string bone = null; double near = 0.2;
                bool reversing = BitConverter.ToUInt32(d, at + 56) == Reversing;
                foreach (var kv in plan.Bones)
                {
                    double dist = Math.Sqrt((kv.Value[0] - x) * (kv.Value[0] - x) + (kv.Value[1] - y) * (kv.Value[1] - y) + (kv.Value[2] - z) * (kv.Value[2] - z));
                    if (reversing && Kind(kv.Key) == "rev") dist -= 0.1;
                    if (dist < near) { near = dist; bone = kv.Key; }
                }
                if (bone == null) continue;
                Box3 lamp = ModelLamp(plan.Model, Kind(bone), Word(bone), Side(x), y > 0);
                if (lamp == null) continue;
                double nx = (lamp.Lo[0] + lamp.Hi[0]) / 2, ny = y > 0 ? Outside(plan, lamp, true) + 0.02 : Outside(plan, lamp, false) - 0.02, nz = (lamp.Lo[2] + lamp.Hi[2]) / 2;
                Zft.PutF(d, at, nx); Zft.PutF(d, at + 4, ny); Zft.PutF(d, at + 8, nz); Zft.PutF(d, at + 12, nx);
                moved++;
                if (plan.Log != null) plan.Log(string.Format(" light of {0}: {1:0.000} {2:0.000} {3:0.000} -> {4:0.000} {5:0.000} {6:0.000}", bone, x, y, z, nx, ny, nz));
            }
            return moved;
        }

        // The game car's glowing strips (NewCar.cs: rows of x, y, z and how far along) set on the model's lamps. A
        // strip is a run of rows close to each other; it belongs to the game car's lamp bone nearest to it. It is
        // made as big as the model's lamp of that kind on that side and laid flat just outside it. A strip of a
        // lamp the model has not (a bar across the boot, a lamp on a mirror), and the lone points, are left out.
        public static byte[] Strips(byte[] rows)
        {
            LightPlan plan = Plan;
            if (plan == null || plan.Model == null || plan.Model.Count == 0 || rows == null || rows.Length < 16) return null;
            // the model's own lamp faces glow with their picture: nothing of the game car's is laid over them
            if (plan.Pieces != null && plan.Pieces.Any(q => q.Role == "emissive" && q.Image >= 0 && BoneOf(q) != null)) return null;
            int n = rows.Length / 16;
            var runs = new List<int[]>();
            int from = 0;
            for (int i = 1; i <= n; i++)
            {
                bool cut = i == n;
                if (!cut)
                {
                    double dx = BitConverter.ToSingle(rows, i * 16) - BitConverter.ToSingle(rows, i * 16 - 16), dy = BitConverter.ToSingle(rows, i * 16 + 4) - BitConverter.ToSingle(rows, i * 16 - 12),
                        dz = BitConverter.ToSingle(rows, i * 16 + 8) - BitConverter.ToSingle(rows, i * 16 - 8);
                    cut = Math.Sqrt(dx * dx + dy * dy + dz * dz) > 0.15;
                }
                if (cut) { runs.Add(new[] { from, i }); from = i; }
            }
            var res = new List<byte>();
            foreach (int[] run in runs)
            {
                if (run[1] - run[0] < 8) continue;
                var box = new Box3();
                for (int i = run[0]; i < run[1]; i++) box.Add(BitConverter.ToSingle(rows, i * 16), BitConverter.ToSingle(rows, i * 16 + 4), BitConverter.ToSingle(rows, i * 16 + 8));
                double cx = (box.Lo[0] + box.Hi[0]) / 2, cy = (box.Lo[1] + box.Hi[1]) / 2, cz = (box.Lo[2] + box.Hi[2]) / 2;
                string bone = null; double near = 0.35;
                foreach (var kv in plan.Bones)
                {
                    double dist = Math.Sqrt((kv.Value[0] - cx) * (kv.Value[0] - cx) + (kv.Value[1] - cy) * (kv.Value[1] - cy) + (kv.Value[2] - cz) * (kv.Value[2] - cz));
                    if (dist < near) { near = dist; bone = kv.Key; }
                }
                if (bone == null || Side(cx) == 'm' || Tail(bone).StartsWith("_m") || Tail(bone).EndsWith("m")) continue;
                bool front = cy > 0;
                if (front) continue;            // (only the rear ones for now: a strip over a head lamp's face has not been tried)
                Box3 lamp = ModelLamp(plan.Model, Kind(bone), Word(bone), Side(cx), front);
                if (lamp == null) continue;
                double w = Math.Max(box.Hi[0] - box.Lo[0], 0.01), h = Math.Max(box.Hi[2] - box.Lo[2], 0.01);
                double k = Math.Min((lamp.Hi[0] - lamp.Lo[0]) / w, (lamp.Hi[2] - lamp.Lo[2]) / h);
                if (k <= 0) continue;
                k = Math.Min(k, 1.5);
                double lx = (lamp.Lo[0] + lamp.Hi[0]) / 2, lz = (lamp.Lo[2] + lamp.Hi[2]) / 2, ly = front ? Outside(plan, lamp, true) + 0.015 : Outside(plan, lamp, false) - 0.015;
                for (int i = run[0]; i < run[1]; i++)
                {
                    res.AddRange(BitConverter.GetBytes((float)(lx + (BitConverter.ToSingle(rows, i * 16) - cx) * k)));
                    res.AddRange(BitConverter.GetBytes((float)ly));
                    res.AddRange(BitConverter.GetBytes((float)(lz + (BitConverter.ToSingle(rows, i * 16 + 8) - cz) * k)));
                    res.AddRange(BitConverter.GetBytes(BitConverter.ToSingle(rows, i * 16 + 12)));
                }
                if (plan.Log != null) plan.Log(string.Format(" strip of {0}: {1} points -> {2:0.000} {3:0.000} {4:0.000}, {5:0.00} of its size", bone, run[1] - run[0], lx, ly, lz, k));
            }
            return res.ToArray();
        }

        static char Side(double x) { return x < -0.12 ? 'l' : x > 0.12 ? 'r' : 'm'; }

        // Where each lamp bone of the game car goes: the middle of the model's lamp of that kind on that side and
        // end of the car. A bone the model has no lamp for stays.
        public static Dictionary<string, double[]> Targets(List<Bone> bones, Panels panels, Action<string> log)
        {
            var res = new Dictionary<string, double[]>();
            if (panels == null || panels.Lamp.Count == 0) return res;
            foreach (Bone b in bones)
            {
                string kind = Kind(b.Name);
                if (kind == null || res.ContainsKey(b.Name)) continue;
                // a lamp on a door or a mirror stays with it
                bool onDoor = false;
                for (int up = b.Parent, hops = 0; up >= 0 && up < bones.Count && hops < 12; up = bones[up].Parent, hops++)
                    if (bones[up].Name.StartsWith("door_") || bones[up].Name.StartsWith("mirror")) { onDoor = true; break; }
                if (onDoor) continue;
                string core = b.Name.EndsWith("_glass") ? b.Name.Substring(0, b.Name.Length - 6) : b.Name;
                Box3 best = null; int rank = 0;
                foreach (var kv in panels.Lamp)
                {
                    if (Kind(kv.Key) != kind || kv.Value.Count == 0) continue;
                    double cx = (kv.Value.Lo[0] + kv.Value.Hi[0]) / 2, cy = (kv.Value.Lo[1] + kv.Value.Hi[1]) / 2;
                    if (Side(cx) != Side(b.Pos[0]) || (cy > 0) != (b.Pos[1] > 0)) continue;
                    int r = Word(kv.Key) == Word(core) ? 2 : 1;
                    if (r > rank) { best = new Box3(); rank = r; }
                    if (r == rank) best.Add(kv.Value);
                }
                if (best == null) continue;
                double[] to = { (best.Lo[0] + best.Hi[0]) / 2, (best.Lo[1] + best.Hi[1]) / 2, (best.Lo[2] + best.Hi[2]) / 2 };
                double far = Math.Sqrt((to[0] - b.Pos[0]) * (to[0] - b.Pos[0]) + (to[1] - b.Pos[1]) * (to[1] - b.Pos[1]) + (to[2] - b.Pos[2]) * (to[2] - b.Pos[2]));
                if (far < 0.01) continue;
                res[b.Name] = to;
                if (log != null) log(string.Format(" lamp {0}: {1:0.000} {2:0.000} {3:0.000} -> {4:0.000} {5:0.000} {6:0.000}", b.Name, b.Pos[0], b.Pos[1], b.Pos[2], to[0], to[1], to[2]));
            }
            return res;
        }
    }
}
