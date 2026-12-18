// Cage.cs: the game's crash cage, and a vertex's own place in it.
// The far file of a car (<car>.zft) holds a cage: nodes joined into cells of eight corners, in separate groups (one
// round the whole body, one for each door, the bonnet, the boot, a bumper, a wing ...). Every vertex of the car's
// files says in slot 33 where it is: a cell and three fractions along the cell's edges, and then it bends with
// that cell when the car is hit; or a bone and its own place, and then it only rides that bone. The game moves a
// vertex by as much as its point of the cage moved, so a record that names another place than the vertex's own
// moves it with the wrong piece of the cage: the panel tears into spikes on the first knock. So every new vertex
// gets its own record, worked out here.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;

namespace Czft
{
    class Cage
    {
        // A vertex this near (metres) the cells of its bone lies in them (the game's own cars leave some vertices
        // up to 4 cm off); one further out is where the model is larger than the game car, and it takes the nearest
        // point of those cells: it bends with what is nearest to it, so a panel never tears from the body.
        public const double Near = 0.025;

        public double[][] Nodes;          // x y z
        public int[][] Corner;            // a cell's eight nodes, in the order of the weights of At
        public int[] Group;               // the group each cell is in
        public int Groups;
        double[][] lo, hi;                // each cell's box

        public int Count { get { return Corner.Length; } }

        // The cage of a car's far file; null when the file has none.
        public static Cage Read(Res r)
        {
            int c = r.Ptr(0xA0);
            if (c < 0 || c + 0x70 > r.D.Length) return null;
            int nn = r.U16(c + 0x48), nc = r.U16(c + 0x68), np = r.Ptr(c + 0x40), cp = r.Ptr(c + 0x60);
            if (nn == 0 || nc == 0 || np < 0 || cp < 0 || np + nn * 12 > r.D.Length || cp + nc * 32 > r.D.Length) return null;
            var cage = new Cage { Nodes = new double[nn][], Corner = new int[nc][], Group = new int[nc], lo = new double[nc][], hi = new double[nc][] };
            for (int i = 0; i < nn; i++) cage.Nodes[i] = new double[] { r.F32(np + i * 12), r.F32(np + i * 12 + 4), r.F32(np + i * 12 + 8) };
            int[] order = { 0, 4, 2, 6, 1, 5, 3, 7 };
            var links = new int[nc][];
            for (int i = 0; i < nc; i++)
            {
                int at = cp + i * 32;
                var co = new int[8];
                for (int k = 0; k < 8; k++)
                {
                    co[k] = r.U16(at + order[k] * 2);
                    if (co[k] >= nn) return null;
                }
                cage.Corner[i] = co;
                links[i] = new int[6];
                for (int k = 0; k < 6; k++) links[i][k] = r.U16(at + 16 + k * 2);
                var l = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; var h = new[] { double.MinValue, double.MinValue, double.MinValue };
                foreach (int n in co)
                    for (int a = 0; a < 3; a++) { l[a] = Math.Min(l[a], cage.Nodes[n][a]); h[a] = Math.Max(h[a], cage.Nodes[n][a]); }
                cage.lo[i] = l; cage.hi[i] = h;
                cage.Group[i] = -1;
            }
            // cells that touch (each names its six neighbours) make one group
            var stack = new Stack<int>();
            for (int i = 0; i < nc; i++)
            {
                if (cage.Group[i] >= 0) continue;
                cage.Group[i] = cage.Groups; stack.Push(i);
                while (stack.Count > 0)
                {
                    int a = stack.Pop();
                    foreach (int b in links[a])
                        if (b < nc && cage.Group[b] < 0) { cage.Group[b] = cage.Groups; stack.Push(b); }
                    // a neighbour may name this cell without being named back
                    for (int b = 0; b < nc; b++)
                        if (cage.Group[b] < 0 && Array.IndexOf(links[b], a) >= 0) { cage.Group[b] = cage.Groups; stack.Push(b); }
                }
                cage.Groups++;
            }
            return cage;
        }

        // The cells of each group.
        public List<int>[] Cells()
        {
            var res = new List<int>[Groups];
            for (int g = 0; g < Groups; g++) res[g] = new List<int>();
            for (int c = 0; c < Count; c++) res[Group[c]].Add(c);
            return res;
        }

        static void Weights(double u, double v, double w, double[] ws)
        {
            ws[0] = (1 - u) * (1 - v) * (1 - w); ws[1] = u * (1 - v) * (1 - w); ws[2] = (1 - u) * v * (1 - w); ws[3] = u * v * (1 - w);
            ws[4] = (1 - u) * (1 - v) * w; ws[5] = u * (1 - v) * w; ws[6] = (1 - u) * v * w; ws[7] = u * v * w;
        }

        // The point of a cell at three fractions.
        public void At(int cell, double u, double v, double w, double[] res)
        {
            var ws = new double[8];
            Weights(u, v, w, ws);
            int[] co = Corner[cell];
            for (int a = 0; a < 3; a++)
            {
                double s = 0;
                for (int k = 0; k < 8; k++) s += ws[k] * Nodes[co[k]][a];
                res[a] = s;
            }
        }

        // The fractions of the point of a cell nearest to (x, y, z), each kept between 0 and 1; returns how far
        // that point is from (x, y, z).
        public double Solve(int cell, double x, double y, double z, double[] uvw)
        {
            int[] co = Corner[cell];
            double u = 0.5, v = 0.5, w = 0.5;
            var ws = new double[8]; var f = new double[3]; var J = new double[9];
            double[] p = { x, y, z };
            for (int it = 0; it < 16; it++)
            {
                Weights(u, v, w, ws);
                double[] du = { -(1 - v) * (1 - w), (1 - v) * (1 - w), -v * (1 - w), v * (1 - w), -(1 - v) * w, (1 - v) * w, -v * w, v * w };
                double[] dv = { -(1 - u) * (1 - w), -u * (1 - w), (1 - u) * (1 - w), u * (1 - w), -(1 - u) * w, -u * w, (1 - u) * w, u * w };
                double[] dw = { -(1 - u) * (1 - v), -u * (1 - v), -(1 - u) * v, -u * v, (1 - u) * (1 - v), u * (1 - v), (1 - u) * v, u * v };
                for (int a = 0; a < 3; a++)
                {
                    double s = 0, ju = 0, jv = 0, jw = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        double n = Nodes[co[k]][a];
                        s += ws[k] * n; ju += du[k] * n; jv += dv[k] * n; jw += dw[k] * n;
                    }
                    f[a] = s - p[a]; J[a * 3] = ju; J[a * 3 + 1] = jv; J[a * 3 + 2] = jw;
                }
                double det = J[0] * (J[4] * J[8] - J[5] * J[7]) - J[1] * (J[3] * J[8] - J[5] * J[6]) + J[2] * (J[3] * J[7] - J[4] * J[6]);
                if (Math.Abs(det) < 1e-12) break;
                double su = -((J[4] * J[8] - J[5] * J[7]) * f[0] + (J[2] * J[7] - J[1] * J[8]) * f[1] + (J[1] * J[5] - J[2] * J[4]) * f[2]) / det;
                double sv = -((J[5] * J[6] - J[3] * J[8]) * f[0] + (J[0] * J[8] - J[2] * J[6]) * f[1] + (J[2] * J[3] - J[0] * J[5]) * f[2]) / det;
                double sw = -((J[3] * J[7] - J[4] * J[6]) * f[0] + (J[1] * J[6] - J[0] * J[7]) * f[1] + (J[0] * J[4] - J[1] * J[3]) * f[2]) / det;
                u = Math.Min(1, Math.Max(0, u + su)); v = Math.Min(1, Math.Max(0, v + sv)); w = Math.Min(1, Math.Max(0, w + sw));
                if (Math.Abs(su) < 1e-6 && Math.Abs(sv) < 1e-6 && Math.Abs(sw) < 1e-6) break;
            }
            uvw[0] = u; uvw[1] = v; uvw[2] = w;
            At(cell, u, v, w, f);
            return Math.Sqrt((f[0] - x) * (f[0] - x) + (f[1] - y) * (f[1] - y) + (f[2] - z) * (f[2] - z));
        }

        // The cell of the list whose nearest point is nearest to (x, y, z), with its fractions and the distance.
        public int Best(double x, double y, double z, List<int> cells, double[] uvw, out double err)
        {
            var order = new List<KeyValuePair<double, int>>(cells.Count);
            foreach (int c in cells)
            {
                double dx = Math.Max(0, Math.Max(lo[c][0] - x, x - hi[c][0])), dy = Math.Max(0, Math.Max(lo[c][1] - y, y - hi[c][1])), dz = Math.Max(0, Math.Max(lo[c][2] - z, z - hi[c][2]));
                order.Add(new KeyValuePair<double, int>(Math.Sqrt(dx * dx + dy * dy + dz * dz), c));
            }
            order.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));
            int best = -1; err = double.MaxValue;
            var t = new double[3];
            for (int i = 0; i < order.Count && i < 10; i++)
            {
                if (best >= 0 && order[i].Key > err) break;          // nothing in a box that far can be nearer
                double e = Solve(order[i].Value, x, y, z, t);
                if (e < err) { err = e; best = order[i].Value; uvw[0] = t[0]; uvw[1] = t[1]; uvw[2] = t[2]; }
                if (err < 1e-4) break;
            }
            return best;
        }

        static ulong Word(double v) { return (ulong)Math.Min(65535, Math.Max(0, Math.Round(v))); }

        // Slot 33 of a vertex that bends with a cell.
        public static ulong InCell(int cell, double[] uvw)
        {
            return (ulong)(uint)cell | Word(uvw[0] * 65535) << 16 | Word(uvw[1] * 65535) << 32 | Word(uvw[2] * 65535) << 48;
        }

        // Slot 33 of a vertex that rides a bone: the bone, and the vertex's own place (8192 for a metre round 32768).
        public static ulong OnBone(int bone, double x, double y, double z)
        {
            return (ulong)(uint)(0x8000 | bone) | Word(32768 + 8192 * x) << 16 | Word(32768 + 8192 * y) << 32 | Word(32768 + 8192 * z) << 48;
        }

        // How far a record puts its vertex from (x, y, z); -1 for a record that names no cell of this cage.
        public double Off(ulong record, double x, double y, double z)
        {
            int c = (int)(record & 0xFFFF);
            double a = (record >> 16) & 0xFFFF, b = (record >> 32) & 0xFFFF, w = (record >> 48) & 0xFFFF;
            var q = new double[3];
            if (c >= 0x8000) { q[0] = (a - 32768) / 8192; q[1] = (b - 32768) / 8192; q[2] = (w - 32768) / 8192; }
            else if (c < Count) At(c, a / 65535, b / 65535, w / 65535, q);
            else return -1;
            return Math.Sqrt((q[0] - x) * (q[0] - x) + (q[1] - y) * (q[1] - y) + (q[2] - z) * (q[2] - z));
        }
    }
}
