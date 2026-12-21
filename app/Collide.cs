// The collision shape of the game car, fitted to the new body.
//
// A car's file holds its collision as a list of convex pieces, each on a bone (physics: root+0x10 -> +0x20 the
// composite; its pieces ptr(+0x70), their places ptr(+0x78), its tree ptr(+0xA0)). The pieces on the bones "chassis"
// and "chassis_lowlod" are the body: a cab, a roof, pillars, the floor of a pickup's bed. Left alone they stay the
// game car's shape under a body of another shape: an estate put on a pickup has nothing behind its cab, and other
// cars drive into it there.
//
// Which pieces count (measured in the game, reversing into a parked car and logging both cars' places): cars and
// the world are stopped by the "chassis_lowlod" pieces only. Moving the rear of every "chassis" piece 1.9 m back
// changed nothing, moving the rear of the low "chassis_lowlod" piece did. The "chassis" pieces are the fine shape
// (shots, people). A pickup's "chassis_lowlod" ends at the back of its cab: behind it only the wheels stop a car,
// and a tree goes in between them. So the "chassis_lowlod" pieces are stretched over the model's whole length here.
//
// Nothing is added or taken away here: the pieces keep their points, triangles and order, and only the points move.
//   along the car   the ends and the axles of the game car's shape go to the model's
//   upward          each piece's own top goes to the model's top above it, its bottom stays
//   sideways        by the model's width against the shape's; a piece that was raised a lot (a bed's floor that
//                   became the back of an estate) is widened to the model's sides at each height
// After that each piece's box, its packing, its lists of outermost points, and the tree of boxes over all the
// pieces are worked out again. Weights and centres of mass are not touched: the car drives as it did.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Czft
{
    class Collide
    {
        const double Slice = 0.1;

        // what the build fits the shape to; null leaves the game car's shape
        public static Collide Plan;
        public static double[] Extra = new double[4];

        readonly Dictionary<int, double> top = new Dictionary<int, double>();
        readonly Dictionary<long, double> side = new Dictionary<long, double>();
        double lo = double.MaxValue, hi = double.MinValue, half;
        double rearFrom, rearTo, frontFrom, frontTo;
        int first, last;

        // The model as it stands on the game car: its painted body and glass give the top and the sides, all of it
        // the two ends. The game car's axles and where its wheels are moved to (the same when they are not moved).
        public static Collide Of(List<Piece> pieces, double frontFrom, double rearFrom, double frontTo, double rearTo)
        {
            var c = new Collide { frontFrom = frontFrom, rearFrom = rearFrom, frontTo = frontTo, rearTo = rearTo };
            foreach (Piece p in pieces)
            {
                if (p.Role == "wheel" || p.Role == "drop" || p.Role == "interior" || p.Role == "seats" || p.Role == "doorinner") continue;
                bool shell = p.Role == "paint" || p.Role == "paintdoor" || p.Role == "glass";
                for (int i = 0; i < p.Verts; i++)
                {
                    double x = Math.Abs(p.P[i * 3]), y = p.P[i * 3 + 1], z = p.P[i * 3 + 2];
                    if (y < c.lo) c.lo = y;
                    if (y > c.hi) c.hi = y;
                    if (shell) c.Put(x, y, z);
                }
                // a flat roof has few points: the faces between them count as well
                for (int t = 0; shell && t + 2 < p.T.Length; t += 3)
                {
                    int i0 = p.T[t] * 3, i1 = p.T[t + 1] * 3, i2 = p.T[t + 2] * 3;
                    double longest = 0;
                    for (int a = 0; a < 3; a++)
                        longest = Math.Max(longest, Math.Max(Math.Abs(p.P[i0 + a] - p.P[i1 + a]), Math.Max(Math.Abs(p.P[i0 + a] - p.P[i2 + a]), Math.Abs(p.P[i1 + a] - p.P[i2 + a]))));
                    int n = Math.Min(40, (int)Math.Ceiling(longest / (Slice / 2)));
                    for (int u = 0; n > 1 && u <= n; u++)
                        for (int v = 0; u + v <= n; v++)
                        {
                            double fu = (double)u / n, fv = (double)v / n, fw = 1 - fu - fv;
                            c.Put(Math.Abs(p.P[i0] * fw + p.P[i1] * fu + p.P[i2] * fv), p.P[i0 + 1] * fw + p.P[i1 + 1] * fu + p.P[i2 + 1] * fv, p.P[i0 + 2] * fw + p.P[i1 + 2] * fu + p.P[i2 + 2] * fv);
                        }
                }
            }
            if (c.top.Count < 10 || c.half < 0.3) return null;
            c.first = c.top.Keys.Min(); c.last = c.top.Keys.Max();
            // the user's own changes: the front and the rear further out, wider, higher (metres, or less than nothing)
            c.hi += Extra[0]; c.lo -= Extra[1]; c.half = Math.Max(0.3, c.half + Extra[2]);
            if (Extra[2] != 0) foreach (long k in c.side.Keys.ToList()) c.side[k] = Math.Max(0.1, c.side[k] + Extra[2]);
            if (Extra[3] != 0) foreach (int k in c.top.Keys.ToList()) c.top[k] += Extra[3];
            return c;
        }

        void Put(double x, double y, double z)
        {
            double was; int k = (int)Math.Floor(y / Slice);
            if (!top.TryGetValue(k, out was) || z > was) top[k] = z;
            long cell = Cell(k, (int)Math.Floor(z / Slice));
            if (!side.TryGetValue(cell, out was) || x > was) side[cell] = x;
            if (x > half) half = x;
        }

        static long Cell(int ky, int kz) { return ((long)ky << 20) ^ (uint)(kz + 4096); }

        static double At(Dictionary<int, double> rows, int first, int last, double y)
        {
            // between the middles of two slices; a slice with nothing takes its nearest neighbour's
            double f = y / Slice - 0.5; int k = (int)Math.Floor(f); double t = f - k;
            return Row(rows, first, last, k) * (1 - t) + Row(rows, first, last, k + 1) * t;
        }

        static double Row(Dictionary<int, double> rows, int first, int last, int k)
        {
            k = Math.Max(first, Math.Min(last, k));
            double v;
            for (int d = 0; d <= last - first; d++)
            {
                if (rows.TryGetValue(k - d, out v)) return v;
                if (rows.TryGetValue(k + d, out v)) return v;
            }
            return 0;
        }

        // the model's half width at this place along the car and this height
        double Side(double y, double z)
        {
            int ky = Math.Max(first, Math.Min(last, (int)Math.Floor(y / Slice))), kz = (int)Math.Floor(z / Slice);
            double v;
            // at this height first, a little along the car either way; then lower and higher
            for (int d = 0; d < 8; d++)
                for (int e = 0; e < 4; e++)
                {
                    if (side.TryGetValue(Cell(ky - e, kz - d), out v)) return v;
                    if (side.TryGetValue(Cell(ky + e, kz - d), out v)) return v;
                    if (side.TryGetValue(Cell(ky - e, kz + d), out v)) return v;
                    if (side.TryGetValue(Cell(ky + e, kz + d), out v)) return v;
                }
            return half;
        }

        class Shape
        {
            public int At, Child, Count, Small;
            public double[] T = new double[3];
            public double[] P, S;                                   // its points and its drawn-in points, in the car
            public int[] Tris;
            public Dictionary<int, double> Top = new Dictionary<int, double>();
            public int First, Last;
            public double Bottom = double.MaxValue, Half, Mid, Lift;
            public bool Body;
        }

        public static void Apply(byte[] data, int virt, Collide plan, Action<string> log)
        {
            if (plan == null) return;
            var r = new Res(data, virt);
            int arch = r.Ptr(0x10), co = arch < 0 ? -1 : r.Ptr(arch + 0x20);
            int groups = r.Ptr(0x20), kids = r.Ptr(0x28);
            if (co < 0 || groups < 0 || kids < 0) return;
            int list = r.Ptr(co + 0x70), places = r.Ptr(co + 0x78), tree = r.Ptr(co + 0xA0);
            if (list < 0 || places < 0 || tree < 0) return;
            List<Bone> bones = Zft.Bones(r, Zft.Drawable(r));
            int groupCount = r.U16(0x34), kidCount = r.U16(0x36), all = r.U16(co + 0x98);
            var shapes = new List<Shape>();
            for (int c = 0; c < kidCount; c++)
            {
                int o = kids + c * 0x50, g = r.U16(o + 0x48), ci = r.U16(o + 0x4A);
                if (g >= groupCount || ci >= all) continue;
                int bone = r.U16(groups + g * 0x70 + 0x10);
                if (bone >= bones.Count) continue;
                string name = bones[bone].Name;
                if (name != "chassis" && name != "chassis_lowlod") continue;
                int b = r.Ptr(list + 8 * ci), m = places + ci * 0x40;
                if (b < 0 || data[b + 0x10] != 4) continue;
                if (Math.Abs(r.F32(m) - 1) > 1e-4 || Math.Abs(r.F32(m + 0x14) - 1) > 1e-4 || Math.Abs(r.F32(m + 0x28) - 1) > 1e-4) continue;
                var s = new Shape { At = b, Child = ci, Count = (int)r.U32(b + 0xD0), Small = (int)r.U32(b + 0x84), Body = name == "chassis" };
                int vp = r.Ptr(b + 0xB0), sp = r.Ptr(b + 0x78), pp = r.Ptr(b + 0x88), polys = (int)r.U32(b + 0xD4);
                if (vp < 0 || s.Count < 4 || s.Count > 65535 || shapes.Any(x => x.At == b)) continue;
                for (int a = 0; a < 3; a++) s.T[a] = r.F32(m + 0x30 + 4 * a);
                s.P = Read(r, b, vp, s.Count, s.T);
                s.S = sp >= 0 && s.Small > 0 ? Read(r, b, sp, s.Small, s.T) : new double[0];
                var tris = new List<int>();
                for (int i = 0; pp >= 0 && i < polys; i++)
                {
                    int i0 = r.U16(pp + 16 * i + 4) & 0x7FFF, i1 = r.U16(pp + 16 * i + 6) & 0x7FFF, i2 = r.U16(pp + 16 * i + 8) & 0x7FFF;
                    if (i0 < s.Count && i1 < s.Count && i2 < s.Count) { tris.Add(i0); tris.Add(i1); tris.Add(i2); }
                }
                s.Tris = tris.ToArray();
                shapes.Add(s);
            }
            if (!shapes.Any(s => s.Body)) return;

            // the game car's shape: its two ends and its width
            double from = double.MaxValue, to = double.MinValue, wide = 0;
            foreach (Shape s in shapes.Where(x => x.Body))
                for (int i = 0; i < s.Count; i++)
                {
                    from = Math.Min(from, s.P[i * 3 + 1]); to = Math.Max(to, s.P[i * 3 + 1]);
                    wide = Math.Max(wide, Math.Abs(s.P[i * 3]));
                }
            if (wide < 0.3 || to - from < 1) return;
            double sx = Math.Max(0.7, Math.Min(1.4, plan.half / wide));
            // along the car: the ends and the axles, in order; without that order only the ends
            var kx = new List<double> { from, plan.rearFrom, plan.frontFrom, to };
            var ky = new List<double> { plan.lo, plan.rearTo, plan.frontTo, plan.hi };
            bool order = true;
            for (int i = 1; i < 4; i++) if (kx[i] - kx[i - 1] < 0.2 || ky[i] - ky[i - 1] < 0.2) order = false;
            if (!order) { kx = new List<double> { from, to }; ky = new List<double> { plan.lo, plan.hi }; }
            Func<double, double> along = y =>
            {
                int i = 1;
                while (i < kx.Count - 1 && y > kx[i]) i++;
                return ky[i - 1] + (y - kx[i - 1]) * (ky[i] - ky[i - 1]) / (kx[i] - kx[i - 1]);
            };

            // The far pieces ("chassis_lowlod") are what stops cars and walls. Where they end well short of the game
            // car's end (the bed of a pickup) their own end goes to the model's end, so the body is solid all along.
            double lowFrom = double.MaxValue, lowTo = double.MinValue;
            foreach (Shape s in shapes.Where(x => !x.Body))
                for (int i = 0; i < s.Count; i++) { lowFrom = Math.Min(lowFrom, s.P[i * 3 + 1]); lowTo = Math.Max(lowTo, s.P[i * 3 + 1]); }
            Func<double, double> alongLow = along;
            // Only their end wall moves: the points at that end go to the model's end, the rest stay where the
            // game car's shape puts them, so the cab keeps its place and the piece reaches back from it.
            bool backOpen = lowTo - lowFrom > 1 && lowFrom - from > 0.4, frontOpen = lowTo - lowFrom > 1 && to - lowTo > 0.4;
            if (backOpen || frontOpen)
                alongLow = y =>
                {
                    if (backOpen && y < lowFrom + 0.25) return plan.lo + (y - lowFrom);
                    if (frontOpen && y > lowTo - 0.25) return plan.hi - (lowTo - y);
                    return along(y);
                };
            // the body's top just inside an end (the very end is a bumper's edge)
            Func<double, double> topLow = y =>
            {
                double t = plan.TopAt(y);
                if (backOpen && y < plan.lo + 0.2) t = Math.Max(t, Math.Max(plan.TopAt(y + 0.15), plan.TopAt(y + 0.3)));
                if (frontOpen && y > plan.hi - 0.2) t = Math.Max(t, Math.Max(plan.TopAt(y - 0.15), plan.TopAt(y - 0.3)));
                return t;
            };

            int raised = 0; Tight = 0; TightWhich = "";
            double widest = 0;
            foreach (Shape s in shapes) for (int i = 0; i < s.Count; i++) widest = Math.Max(widest, Math.Abs(s.P[i * 3]));
            foreach (Shape s0 in shapes)
            {
                Shape s = s0;
                Func<double, double> along0 = along;
                Func<double, double> map = s.Body ? along0 : alongLow;
                // the piece's own top along the car, from its triangles
                Action<double, double> put = (y, z) =>
                {
                    int k = (int)Math.Floor(y / Slice); double was;
                    if (!s.Top.TryGetValue(k, out was) || z > was) s.Top[k] = z;
                };
                for (int i = 0; i < s.Count; i++)
                {
                    put(s.P[i * 3 + 1], s.P[i * 3 + 2]);
                    s.Bottom = Math.Min(s.Bottom, s.P[i * 3 + 2]);
                    s.Half = Math.Max(s.Half, Math.Abs(s.P[i * 3])); s.Mid += s.P[i * 3] / s.Count;
                }
                for (int t = 0; t + 2 < s.Tris.Length; t += 3)
                {
                    int a = s.Tris[t] * 3, b = s.Tris[t + 1] * 3, c = s.Tris[t + 2] * 3;
                    double longest = Math.Max(Math.Abs(s.P[a + 1] - s.P[b + 1]), Math.Max(Math.Abs(s.P[a + 1] - s.P[c + 1]), Math.Abs(s.P[b + 1] - s.P[c + 1])));
                    int n = Math.Min(60, (int)Math.Ceiling(longest / (Slice / 2)));
                    for (int u = 0; u <= n; u++)
                        for (int v = 0; u + v <= n; v++)
                        {
                            double fu = n == 0 ? 0 : (double)u / n, fv = n == 0 ? 0 : (double)v / n, fw = 1 - fu - fv;
                            put(s.P[a + 1] * fw + s.P[b + 1] * fu + s.P[c + 1] * fv, s.P[a + 2] * fw + s.P[b + 2] * fu + s.P[c + 2] * fv);
                        }
                }
                s.First = s.Top.Keys.Min(); s.Last = s.Top.Keys.Max();
                var lifts = new List<double>();
                foreach (var kv in s.Top) lifts.Add(plan.TopAt(map((kv.Key + 0.5) * Slice)) - kv.Value);
                lifts.Sort();
                s.Lift = lifts.Average();
                // a piece far under the body all along itself (the floor of a pickup's bed under an estate's back)
                // fills the body there: it is widened to the body's sides as well
                bool fill = s.Lift > 0.5 && lifts[lifts.Count / 10] > 0.3 && Math.Abs(s.Mid) < 0.1 && s.Half > 0.2;
                // and so does a narrow far piece far under the body (a pickup's floor between its wheels, the only
                // thing that stops a wall behind the cab): the whole back of the body is solid then
                if (!s.Body && s.Lift > 0.5 && Math.Abs(s.Mid) < 0.1 && s.Half > 0.2 && s.Half < 0.65 * widest) fill = true;
                // It goes up as one block, to the body's top over its length and to the body's width a little over
                // half way up: each axis on its own, so which of its points are outermost stays as it was.
                double roof = 0, width = sx * s.Half;
                if (fill)
                {
                    raised++;
                    var tops = new List<double>(); var sides = new List<double>();
                    for (int k = s.First; k <= s.Last; k++) tops.Add(plan.TopAt(map((k + 0.5) * Slice)));
                    tops.Sort(); roof = tops[(int)(tops.Count * 0.9)];
                    for (int k = s.First; k <= s.Last; k++) sides.Add(plan.Side(map((k + 0.5) * Slice), s.Bottom + 0.6 * (roof - s.Bottom)));
                    sides.Sort(); width = Math.Max(0.3, sides[sides.Count / 2] - 0.03);
                }
                double ownTop = s.Top.Values.Max();
                Func<double[], int, int> move = (p, i) =>
                {
                    double x = p[i * 3], y = p[i * 3 + 1], z = p[i * 3 + 2];
                    if (fill)
                    {
                        p[i * 3] = x / s.Half * width; p[i * 3 + 1] = map(y);
                        p[i * 3 + 2] = ownTop - s.Bottom < 0.03 ? z : s.Bottom + (z - s.Bottom) * Math.Max(1, (roof - s.Bottom) / (ownTop - s.Bottom));
                        return 0;
                    }
                    double own = Math.Max(z, At(s.Top, s.First, s.Last, y)), y2 = map(y);
                    double lift = Math.Max(-1.0, Math.Min(2.0, (s.Body ? plan.TopAt(y2) : topLow(y2)) - own));
                    double w = own - s.Bottom < 0.03 ? (z >= own - 0.01 ? 1 : 0) : Math.Max(0, Math.Min(1, (z - s.Bottom) / (own - s.Bottom)));
                    double z2 = Math.Max(z + lift * w, Math.Min(z, s.Bottom + 0.03));
                    p[i * 3] = x * sx;
                    p[i * 3 + 1] = y2; p[i * 3 + 2] = z2;
                    return 0;
                };
                var before = BoxOf(s.P, s.Count);
                double[] old = (double[])s.P.Clone();
                for (int i = 0; i < s.Count; i++) move(s.P, i);
                // the drawn-in points go with their own points, as far in as they were
                if (s.Small == s.Count)
                    for (int i = 0; i < s.Count * 3; i++) s.S[i] += s.P[i] - old[i];
                else
                    for (int i = 0; i < s.Small; i++) move(s.S, i);
                Write(r, s, old, before);
            }
            Tree(r, co, tree, list, places, all);
            if (log != null) log(string.Format("   collision: {0} body pieces fitted to the model ({1} raised to fill it), ends {2:0.00}..{3:0.00} -> {4:0.00}..{5:0.00}, width x{6:0.00}{7}",
                shapes.Count, raised, from, to, along(from), along(to), sx, Tight > 0 ? string.Format("; {0} keep their old lists of outermost points ({1} )", Tight, TightWhich) : ""));
        }

        static Box3 BoxOf(double[] p, int count)
        {
            var b = new Box3();
            for (int i = 0; i < count; i++) b.Add(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]);
            return b;
        }

        // The collision pieces of a file as the window draws them: the body's in one colour, those of the parts
        // that open or break off (doors, bonnet, bumpers) in another. Flat faces, see-through.
        public static List<Solid> Solids(byte[] data, int virt)
        {
            var res = new List<Solid>();
            var r = new Res(data, virt);
            int arch = r.Ptr(0x10), co = arch < 0 ? -1 : r.Ptr(arch + 0x20);
            int groups = r.Ptr(0x20), kids = r.Ptr(0x28);
            if (co < 0 || groups < 0 || kids < 0) return res;
            int list = r.Ptr(co + 0x70), places = r.Ptr(co + 0x78);
            if (list < 0 || places < 0) return res;
            List<Bone> bones = Zft.Bones(r, Zft.Drawable(r));
            int groupCount = r.U16(0x34), kidCount = r.U16(0x36), all = r.U16(co + 0x98);
            var seen = new HashSet<int>();
            for (int c = 0; c < kidCount; c++)
            {
                int o = kids + c * 0x50, g = r.U16(o + 0x48), ci = r.U16(o + 0x4A);
                if (g >= groupCount || ci >= all) continue;
                int bone = r.U16(groups + g * 0x70 + 0x10);
                if (bone >= bones.Count) continue;
                string name = bones[bone].Name;
                if (name == "chassis") continue;                        // the fine shape (shots, people): cars and walls meet "chassis_lowlod"
                int b = r.Ptr(list + 8 * ci), m = places + ci * 0x40;
                if (b < 0 || data[b + 0x10] != 4 || !seen.Add(b)) continue;
                if (Math.Abs(r.F32(m) - 1) > 1e-3 || Math.Abs(r.F32(m + 0x14) - 1) > 1e-3 || Math.Abs(r.F32(m + 0x28) - 1) > 1e-3) continue;
                int count = (int)r.U32(b + 0xD0), vp = r.Ptr(b + 0xB0), pp = r.Ptr(b + 0x88), polys = (int)r.U32(b + 0xD4);
                if (vp < 0 || pp < 0 || count < 3) continue;
                var t = new double[3];
                for (int a = 0; a < 3; a++) t[a] = r.F32(m + 0x30 + 4 * a);
                double[] pts = Read(r, b, vp, count, t);
                var P = new List<double>(); var N = new List<double>(); var T = new List<int>();
                for (int i = 0; i < polys; i++)
                {
                    int i0 = r.U16(pp + 16 * i + 4) & 0x7FFF, i1 = r.U16(pp + 16 * i + 6) & 0x7FFF, i2 = r.U16(pp + 16 * i + 8) & 0x7FFF;
                    if (i0 >= count || i1 >= count || i2 >= count) continue;
                    double ux = pts[i1 * 3] - pts[i0 * 3], uy = pts[i1 * 3 + 1] - pts[i0 * 3 + 1], uz = pts[i1 * 3 + 2] - pts[i0 * 3 + 2];
                    double vx = pts[i2 * 3] - pts[i0 * 3], vy = pts[i2 * 3 + 1] - pts[i0 * 3 + 1], vz = pts[i2 * 3 + 2] - pts[i0 * 3 + 2];
                    double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (len < 1e-12) continue;
                    foreach (int k in new[] { i0, i1, i2 })
                    {
                        T.Add(P.Count / 3);
                        P.Add(pts[k * 3]); P.Add(pts[k * 3 + 1]); P.Add(pts[k * 3 + 2]);
                        N.Add(nx / len); N.Add(ny / len); N.Add(nz / len);
                    }
                }
                if (T.Count == 0) continue;
                bool body = name == "chassis_lowlod";
                res.Add(new Solid { Colour = body ? System.Drawing.Color.FromArgb(150, 60, 220, 120) : System.Drawing.Color.FromArgb(150, 70, 150, 240), P = P.ToArray(), N = N.ToArray(), T = T.ToArray() });
            }
            return res;
        }

        double TopAt(double y) { return At(top, first, last, y); }

        static double[] Read(Res r, int b, int at, int count, double[] t)
        {
            var p = new double[count * 3];
            for (int i = 0; i < count; i++)
                for (int a = 0; a < 3; a++)
                    p[i * 3 + a] = BitConverter.ToInt16(r.D, at + i * 6 + a * 2) * (double)r.F32(b + 0x90 + 4 * a) + r.F32(b + 0xA0 + 4 * a) + t[a];
            return p;
        }

        // The piece's points packed again around their new middle, its box and reach, and its lists of outermost
        // points (one for each of the eight corners' directions, of the drawn-in points: a point is in a list when no
        // other point is at least as far out along all three axes).
        static void Write(Res r, Shape s, double[] old, Box3 before)
        {
            byte[] d = r.D; int b = s.At;
            var now = BoxOf(s.P, s.Count); var both = BoxOf(s.P, s.Count);
            for (int i = 0; i < s.Small; i++) both.Add(s.S[i * 3], s.S[i * 3 + 1], s.S[i * 3 + 2]);
            var mid = new double[3]; var q = new double[3];
            for (int a = 0; a < 3; a++)
            {
                mid[a] = (both.Lo[a] + both.Hi[a]) / 2 - s.T[a];
                q[a] = Math.Max(1e-7, (both.Hi[a] - both.Lo[a]) / 2 / 32767);
            }
            int vp = r.Ptr(b + 0xB0), sp = r.Ptr(b + 0x78);
            var small = new short[s.Small * 3];
            for (int a = 0; a < 3; a++)
            {
                for (int i = 0; i < s.Count; i++) Zft.Put16(d, vp + i * 6 + a * 2, Pack(s.P[i * 3 + a] - s.T[a], mid[a], q[a]));
                for (int i = 0; i < s.Small; i++)
                {
                    small[i * 3 + a] = Pack(s.S[i * 3 + a] - s.T[a], mid[a], q[a]);
                    Zft.Put16(d, sp + i * 6 + a * 2, small[i * 3 + a]);
                }
            }
            // the box stood a little outside the points: it does again, by as much on each side
            var oldLo = new double[3]; var oldHi = new double[3]; var centre = new double[3];
            for (int a = 0; a < 3; a++) { oldHi[a] = r.F32(b + 0x20 + 4 * a) + s.T[a]; oldLo[a] = r.F32(b + 0x30 + 4 * a) + s.T[a]; centre[a] = r.F32(b + 0x40 + 4 * a) + s.T[a]; }
            double reach = 0, reachNow = 0;
            var shift = new double[3];
            for (int i = 0; i < s.Count; i++) for (int a = 0; a < 3; a++) shift[a] += (s.P[i * 3 + a] - old[i * 3 + a]) / s.Count;
            for (int i = 0; i < s.Count; i++)
            {
                double was = 0, isNow = 0;
                for (int a = 0; a < 3; a++)
                {
                    was += (old[i * 3 + a] - centre[a]) * (old[i * 3 + a] - centre[a]);
                    isNow += (s.P[i * 3 + a] - centre[a] - shift[a]) * (s.P[i * 3 + a] - centre[a] - shift[a]);
                }
                reach = Math.Max(reach, Math.Sqrt(was)); reachNow = Math.Max(reachNow, Math.Sqrt(isNow));
            }
            Zft.PutF(d, b + 0x14, reachNow + Math.Max(0, Math.Min(0.1, r.F32(b + 0x14) - reach)));
            for (int a = 0; a < 3; a++)
            {
                Zft.PutF(d, b + 0x20 + 4 * a, now.Hi[a] + Math.Max(0, Math.Min(0.1, oldHi[a] - before.Hi[a])) - s.T[a]);
                Zft.PutF(d, b + 0x30 + 4 * a, now.Lo[a] - Math.Max(0, Math.Min(0.1, before.Lo[a] - oldLo[a])) - s.T[a]);
                Zft.PutF(d, b + 0x40 + 4 * a, centre[a] + shift[a] - s.T[a]);
                Zft.PutF(d, b + 0x90 + 4 * a, q[a]);
                Zft.PutF(d, b + 0xA0 + 4 * a, mid[a]);
            }
            int counts = r.Ptr(b + 0xC0), lists = r.Ptr(b + 0xC8);
            if (counts < 0 || lists < 0 || s.Small != s.Count) return;
            // the eight lists lie one after another: they are laid again in the same room, when they fit in it
            int start = int.MaxValue, end = 0;
            var mine = new List<int>[8];
            for (int k = 0; k < 8; k++)
            {
                int at = r.Ptr(lists + 8 * k), room = (int)r.U32(counts + 4 * k);
                if (at < 0) return;
                start = Math.Min(start, at); end = Math.Max(end, at + 4 * room);
                int sa = (k & 1) != 0 ? -1 : 1, sb = (k & 2) != 0 ? -1 : 1, sc = (k & 4) != 0 ? -1 : 1;
                mine[k] = new List<int>();
                for (int i = 0; i < s.Small; i++)
                {
                    bool beaten = false;
                    for (int j = 0; j < s.Small && !beaten; j++)
                    {
                        if (j == i) continue;
                        bool same = small[j * 3] == small[i * 3] && small[j * 3 + 1] == small[i * 3 + 1] && small[j * 3 + 2] == small[i * 3 + 2];
                        if (sa * small[j * 3] >= sa * small[i * 3] && sb * small[j * 3 + 1] >= sb * small[i * 3 + 1] && sc * small[j * 3 + 2] >= sc * small[i * 3 + 2] && (!same || j < i)) beaten = true;
                    }
                    if (!beaten) mine[k].Add(i);
                }
            }
            if (mine.Sum(m => m.Count) * 4 > end - start)
            {
                // no room for every such point: only those that are the outermost one in some direction of their
                // corner, looked for over many directions
                for (int k = 0; k < 8; k++)
                {
                    int sa = (k & 1) != 0 ? -1 : 1, sb = (k & 2) != 0 ? -1 : 1, sc = (k & 4) != 0 ? -1 : 1;
                    var seen = new SortedSet<int>();
                    const int Steps = 24;
                    for (int u = 0; u <= Steps; u++)
                        for (int v = 0; u + v <= Steps; v++)
                        {
                            double da = sa * (double)u / Steps * q[0], db = sb * (double)v / Steps * q[1], dc = sc * (double)(Steps - u - v) / Steps * q[2];
                            // of several equally far out, one that is already in the list, else the first
                            double best = double.MinValue; int which = -1; bool have = false;
                            foreach (int i in mine[k])
                            {
                                double far = small[i * 3] * da + small[i * 3 + 1] * db + small[i * 3 + 2] * dc;
                                bool known = seen.Contains(i);
                                if (far > best + 1e-9 || (far > best - 1e-9 && known && !have)) { best = Math.Max(best, far); which = i; have = known; }
                            }
                            if (which >= 0) seen.Add(which);
                        }
                    mine[k] = seen.ToList();
                }
                if (mine.Sum(m => m.Count) * 4 > end - start) { Tight++; TightWhich += string.Format(" {0}:{1}>{2}", s.Child, mine.Sum(m => m.Count), (end - start) / 4); return; }
            }
            int to = start;
            for (int k = 0; k < 8; k++)
            {
                Zft.Put32(d, counts + 4 * k, (uint)mine[k].Count);
                Zft.Put64(d, lists + 8 * k, Res.VBase + (ulong)to);
                foreach (int i in mine[k]) { Zft.Put32(d, to, (uint)i); to += 4; }
            }
        }

        static int Tight; static string TightWhich = "";

        static short Pack(double v, double mid, double q) { return (short)Math.Max(-32767, Math.Min(32767, Math.Round((v - mid) / q))); }

        // The tree over the pieces: 16-byte nodes, a packed box and either a piece (third byte 1) or the number of
        // nodes it spans. Each leaf takes its piece's box again, each other node the boxes under it, and the packing
        // is set anew around the whole. The whole is the composite's own box too.
        static void Tree(Res r, int co, int tree, int list, int places, int all)
        {
            byte[] d = r.D;
            int nodes = r.Ptr(tree + 0x50), count = (int)r.U32(tree + 0x58);
            if (nodes < 0 || count < 1 || count > 4096) return;
            var lo = new double[count][]; var hi = new double[count][];
            for (int i = 0; i < count; i++)
            {
                lo[i] = new double[3]; hi[i] = new double[3];
                int n = nodes + 16 * i;
                for (int a = 0; a < 3; a++)
                {
                    lo[i][a] = BitConverter.ToInt16(d, n + 2 * a) * (double)r.F32(tree + 0x40 + 4 * a) + r.F32(tree + 0x20 + 4 * a);
                    hi[i][a] = BitConverter.ToInt16(d, n + 6 + 2 * a) * (double)r.F32(tree + 0x40 + 4 * a) + r.F32(tree + 0x20 + 4 * a);
                }
                if (d[n + 14] != 1) continue;
                int ci = r.U16(n + 12), b = ci < all ? r.Ptr(list + 8 * ci) : -1, m = places + ci * 0x40;
                if (b < 0 || Math.Abs(r.F32(m) - 1) > 1e-4 || Math.Abs(r.F32(m + 0x14) - 1) > 1e-4 || Math.Abs(r.F32(m + 0x28) - 1) > 1e-4) continue;
                for (int a = 0; a < 3; a++)
                {
                    hi[i][a] = r.F32(b + 0x20 + 4 * a) + r.F32(m + 0x30 + 4 * a);
                    lo[i][a] = r.F32(b + 0x30 + 4 * a) + r.F32(m + 0x30 + 4 * a);
                }
            }
            for (int i = count - 1; i >= 0; i--)
            {
                int n = nodes + 16 * i;
                if (d[n + 14] == 1) continue;
                int span = r.U16(n + 12);
                for (int a = 0; a < 3; a++) { lo[i][a] = double.MaxValue; hi[i][a] = double.MinValue; }
                for (int j = i + 1; j < Math.Min(count, i + span); j++)
                {
                    if (d[nodes + 16 * j + 14] != 1) continue;
                    for (int a = 0; a < 3; a++) { lo[i][a] = Math.Min(lo[i][a], lo[j][a]); hi[i][a] = Math.Max(hi[i][a], hi[j][a]); }
                }
            }
            var mid = new double[3]; var q = new double[3]; double reach = 0;
            for (int a = 0; a < 3; a++)
            {
                mid[a] = (lo[0][a] + hi[0][a]) / 2;
                q[a] = Math.Max(1e-7, (hi[0][a] - lo[0][a]) / 2 / 32767);
                reach += (hi[0][a] - lo[0][a]) * (hi[0][a] - lo[0][a]) / 4;
                Zft.PutF(d, tree + 4 * a, lo[0][a]); Zft.PutF(d, tree + 0x10 + 4 * a, hi[0][a]);
                Zft.PutF(d, tree + 0x20 + 4 * a, mid[a]); Zft.PutF(d, tree + 0x30 + 4 * a, 1 / q[a]); Zft.PutF(d, tree + 0x40 + 4 * a, q[a]);
                Zft.PutF(d, co + 0x20 + 4 * a, hi[0][a]); Zft.PutF(d, co + 0x30 + 4 * a, lo[0][a]); Zft.PutF(d, co + 0x40 + 4 * a, mid[a]);
            }
            Zft.PutF(d, co + 0x14, Math.Sqrt(reach));
            for (int i = 0; i < count; i++)
                for (int a = 0; a < 3; a++)
                {
                    Zft.Put16(d, nodes + 16 * i + 2 * a, (short)Math.Max(-32768, Math.Min(32767, Math.Floor((lo[i][a] - mid[a]) / q[a]))));
                    Zft.Put16(d, nodes + 16 * i + 6 + 2 * a, (short)Math.Max(-32768, Math.Min(32767, Math.Ceiling((hi[i][a] - mid[a]) / q[a]))));
                }
        }
    }
}
