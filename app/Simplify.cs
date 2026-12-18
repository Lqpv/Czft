// Simplify.cs: reduces a piece to fewer triangles (edge collapses ordered by the quadric error, each collapse
// moving one vertex onto its neighbour, so every vertex left is one of the model's own).
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;

namespace Czft
{
    static class Simplify
    {
        struct Key : IEquatable<Key>
        {
            public int X, Y, Z;
            public bool Equals(Key o) { return X == o.X && Y == o.Y && Z == o.Z; }
            public override int GetHashCode() { return unchecked(X * 73856093 ^ Y * 19349663 ^ Z * 83492791); }
        }

        struct Cand
        {
            public double Cost; public int U, V, Su, Sv;
        }

        class Heap
        {
            Cand[] a = new Cand[1024]; int n;
            public int Count { get { return n; } }
            public void Push(Cand c)
            {
                if (n == a.Length) Array.Resize(ref a, n * 2);
                int i = n++;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (a[p].Cost <= c.Cost) break;
                    a[i] = a[p]; i = p;
                }
                a[i] = c;
            }
            public Cand Pop()
            {
                Cand top = a[0], last = a[--n];
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1;
                    if (l >= n) break;
                    if (l + 1 < n && a[l + 1].Cost < a[l].Cost) l++;
                    if (a[l].Cost >= last.Cost) break;
                    a[i] = a[l]; i = l;
                }
                if (n > 0) a[i] = last;
                return top;
            }
        }

        // Leaves the piece with about `target` triangles (never more than it has).
        public static void Reduce(Piece p, int target)
        {
            int nt0 = p.Tris;
            if (target >= nt0 || nt0 < 8) return;
            if (target < 4) target = 4;
            // vertices at one place become one
            int nv0 = p.Verts;
            var weld = new int[nv0];
            var at = new Dictionary<Key, int>();
            var W = new List<double>();
            var first = new List<int>();                       // one original vertex of each welded one
            var nextSame = new int[nv0];                       // chain of the originals at one place
            for (int i = 0; i < nv0; i++)
            {
                var k = new Key { X = (int)Math.Round(p.P[i * 3] * 20000), Y = (int)Math.Round(p.P[i * 3 + 1] * 20000), Z = (int)Math.Round(p.P[i * 3 + 2] * 20000) };
                int w;
                if (!at.TryGetValue(k, out w))
                {
                    w = first.Count; at[k] = w;
                    first.Add(i); nextSame[i] = -1;
                    W.Add(p.P[i * 3]); W.Add(p.P[i * 3 + 1]); W.Add(p.P[i * 3 + 2]);
                }
                else { nextSame[i] = first[w]; first[w] = i; }
                weld[i] = w;
            }
            int nv = first.Count;
            double[] P = W.ToArray();
            var tri = new int[nt0 * 3]; var alive = new bool[nt0];
            var adj = new List<int>[nv];
            for (int i = 0; i < nv; i++) adj[i] = new List<int>(6);
            int live = 0;
            for (int t = 0; t < nt0; t++)
            {
                int a = weld[p.T[t * 3]], b = weld[p.T[t * 3 + 1]], c = weld[p.T[t * 3 + 2]];
                tri[t * 3] = a; tri[t * 3 + 1] = b; tri[t * 3 + 2] = c;
                if (a == b || b == c || a == c) continue;
                alive[t] = true; live++;
                adj[a].Add(t); adj[b].Add(t); adj[c].Add(t);
            }
            if (live <= target) return;
            // quadrics: the planes of the faces around each vertex, and a wall along every open edge
            var Q = new double[nv * 10];
            var edgeCount = new Dictionary<long, int>();
            for (int t = 0; t < nt0; t++)
            {
                if (!alive[t]) continue;
                int a = tri[t * 3], b = tri[t * 3 + 1], c = tri[t * 3 + 2];
                double nx, ny, nz;
                double area = Face(P, a, b, c, out nx, out ny, out nz);
                if (area > 1e-14)
                {
                    double d = -(nx * P[a * 3] + ny * P[a * 3 + 1] + nz * P[a * 3 + 2]);
                    AddPlane(Q, a, nx, ny, nz, d, area); AddPlane(Q, b, nx, ny, nz, d, area); AddPlane(Q, c, nx, ny, nz, d, area);
                }
                Count(edgeCount, a, b); Count(edgeCount, b, c); Count(edgeCount, c, a);
            }
            for (int t = 0; t < nt0; t++)
            {
                if (!alive[t]) continue;
                for (int e = 0; e < 3; e++)
                {
                    int a = tri[t * 3 + e], b = tri[t * 3 + (e + 1) % 3];
                    if (edgeCount[EdgeKey(a, b)] != 1) continue;
                    double nx, ny, nz;
                    double area = Face(P, tri[t * 3], tri[t * 3 + 1], tri[t * 3 + 2], out nx, out ny, out nz);
                    if (area <= 1e-14) continue;
                    double ex = P[b * 3] - P[a * 3], ey = P[b * 3 + 1] - P[a * 3 + 1], ez = P[b * 3 + 2] - P[a * 3 + 2];
                    double wx = ey * nz - ez * ny, wy = ez * nx - ex * nz, wz = ex * ny - ey * nx;
                    double l = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                    if (l < 1e-12) continue;
                    wx /= l; wy /= l; wz /= l;
                    double d = -(wx * P[a * 3] + wy * P[a * 3 + 1] + wz * P[a * 3 + 2]);
                    double weight = (ex * ex + ey * ey + ez * ez) * 20 + area * 20;
                    AddPlane(Q, a, wx, wy, wz, d, weight); AddPlane(Q, b, wx, wy, wz, d, weight);
                }
            }
            var ver = new int[nv]; var dead = new bool[nv];
            var heap = new Heap();
            var mark = new int[nv]; int stamp = 0;
            var ring = new List<int>(32); var ring2 = new List<int>(32);
            for (int u = 0; u < nv; u++)
            {
                Ring(u, adj, alive, tri, mark, ++stamp, ring);
                foreach (int v in ring) heap.Push(new Cand { Cost = Cost(Q, P, u, v), U = u, V = v });
            }
            while (live > target && heap.Count > 0)
            {
                Cand c = heap.Pop();
                int u = c.U, v = c.V;
                if (dead[u] || dead[v] || ver[u] != c.Su || ver[v] != c.Sv) continue;
                // the faces on the edge, the faces that would turn over, the vertices both ends share
                int shared = 0; bool bad = false;
                var lu = adj[u];
                for (int i = 0; i < lu.Count && !bad; i++)
                {
                    int t = lu[i];
                    if (!alive[t]) continue;
                    int a = tri[t * 3], b = tri[t * 3 + 1], d = tri[t * 3 + 2];
                    if (a == v || b == v || d == v) { shared++; continue; }
                    double nx, ny, nz, mx, my, mz;
                    double a0 = Face(P, a, b, d, out nx, out ny, out nz);
                    double a1 = Face(P, a == u ? v : a, b == u ? v : b, d == u ? v : d, out mx, out my, out mz);
                    if (a1 < 1e-14 || (a0 > 1e-14 && nx * mx + ny * my + nz * mz < 0.2)) bad = true;
                }
                if (bad || shared == 0) continue;
                Ring(u, adj, alive, tri, mark, ++stamp, ring);
                Ring(v, adj, alive, tri, mark, ++stamp, ring2);
                int common = 0;
                foreach (int x in ring) if (x != v && mark[x] == stamp) common++;
                if (common > shared) continue;                          // it would pinch the surface
                // an edge vertex only slides along the open edge
                if (shared != 1)
                {
                    bool border = false;
                    foreach (int x in ring) if (Shared(adj, alive, tri, u, x) == 1) { border = true; break; }
                    if (border) continue;
                }
                // collapse u onto v
                for (int i = 0; i < lu.Count; i++)
                {
                    int t = lu[i];
                    if (!alive[t]) continue;
                    if (tri[t * 3] == v || tri[t * 3 + 1] == v || tri[t * 3 + 2] == v) { alive[t] = false; live--; continue; }
                    for (int k = 0; k < 3; k++) if (tri[t * 3 + k] == u) tri[t * 3 + k] = v;
                    adj[v].Add(t);
                }
                lu.Clear();
                dead[u] = true;
                for (int k = 0; k < 10; k++) Q[v * 10 + k] += Q[u * 10 + k];
                ver[v]++;
                if (adj[v].Count > 64) adj[v].RemoveAll(t => !alive[t]);
                Ring(v, adj, alive, tri, mark, ++stamp, ring);
                foreach (int x in ring)
                {
                    heap.Push(new Cand { Cost = Cost(Q, P, x, v), U = x, V = v, Su = ver[x], Sv = ver[v] });
                    heap.Push(new Cand { Cost = Cost(Q, P, v, x), U = v, V = x, Su = ver[v], Sv = ver[x] });
                }
            }
            // the piece again: each corner takes the original vertex at its place whose normal suits the face best
            var newIndex = new Dictionary<int, int>();
            var oP = new List<double>(); var oN = p.N != null ? new List<double>() : null; var oT = new List<int>(live * 3);
            var oUV = p.UV != null ? new List<double>() : null;
            for (int t = 0; t < nt0; t++)
            {
                if (!alive[t]) continue;
                double nx, ny, nz;
                Face(P, tri[t * 3], tri[t * 3 + 1], tri[t * 3 + 2], out nx, out ny, out nz);
                for (int k = 0; k < 3; k++)
                {
                    int w = tri[t * 3 + k], pick = first[w];
                    int own = p.T[t * 3 + k];
                    if (p.UV != null && weld[own] == w) pick = own;        // the corner never moved: its own vertex, with its own place on the picture
                    else if (p.UV != null && nextSame[pick] >= 0)
                    {
                        // moved onto a neighbour: of the vertices there, the one nearest on the picture
                        double bestGap = double.MaxValue;
                        for (int o = first[w]; o >= 0; o = nextSame[o])
                        {
                            double du = p.UV[o * 2] - p.UV[own * 2], dv = p.UV[o * 2 + 1] - p.UV[own * 2 + 1], gap = du * du + dv * dv;
                            if (gap < bestGap) { bestGap = gap; pick = o; }
                        }
                    }
                    else if (p.N != null && nextSame[pick] >= 0)
                    {
                        double bestDot = -2;
                        for (int o = first[w]; o >= 0; o = nextSame[o])
                        {
                            double dot = p.N[o * 3] * nx + p.N[o * 3 + 1] * ny + p.N[o * 3 + 2] * nz;
                            if (dot > bestDot) { bestDot = dot; pick = o; }
                        }
                    }
                    int ni;
                    if (!newIndex.TryGetValue(pick, out ni))
                    {
                        ni = newIndex.Count; newIndex[pick] = ni;
                        oP.Add(p.P[pick * 3]); oP.Add(p.P[pick * 3 + 1]); oP.Add(p.P[pick * 3 + 2]);
                        if (oN != null) { oN.Add(p.N[pick * 3]); oN.Add(p.N[pick * 3 + 1]); oN.Add(p.N[pick * 3 + 2]); }
                        if (oUV != null) { oUV.Add(p.UV[pick * 2]); oUV.Add(p.UV[pick * 2 + 1]); }
                    }
                    oT.Add(ni);
                }
            }
            p.P = oP.ToArray(); p.N = oN != null ? oN.ToArray() : null; p.UV = oUV != null ? oUV.ToArray() : null; p.T = oT.ToArray();
        }

        static long EdgeKey(int a, int b) { return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; }

        static void Count(Dictionary<long, int> d, int a, int b)
        {
            long k = EdgeKey(a, b); int n;
            d.TryGetValue(k, out n);
            d[k] = n + 1;
        }

        // The unit normal of a face; returns its area.
        static double Face(double[] P, int a, int b, int c, out double nx, out double ny, out double nz)
        {
            double ux = P[b * 3] - P[a * 3], uy = P[b * 3 + 1] - P[a * 3 + 1], uz = P[b * 3 + 2] - P[a * 3 + 2];
            double wx = P[c * 3] - P[a * 3], wy = P[c * 3 + 1] - P[a * 3 + 1], wz = P[c * 3 + 2] - P[a * 3 + 2];
            nx = uy * wz - uz * wy; ny = uz * wx - ux * wz; nz = ux * wy - uy * wx;
            double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (l > 1e-20) { nx /= l; ny /= l; nz /= l; }
            return l / 2;
        }

        static void AddPlane(double[] Q, int v, double a, double b, double c, double d, double w)
        {
            int o = v * 10;
            Q[o] += w * a * a; Q[o + 1] += w * a * b; Q[o + 2] += w * a * c; Q[o + 3] += w * a * d;
            Q[o + 4] += w * b * b; Q[o + 5] += w * b * c; Q[o + 6] += w * b * d;
            Q[o + 7] += w * c * c; Q[o + 8] += w * c * d; Q[o + 9] += w * d * d;
        }

        // What it costs to move u onto v: both ends' planes, measured at v, and a little for the edge's length.
        static double Cost(double[] Q, double[] P, int u, int v)
        {
            double x = P[v * 3], y = P[v * 3 + 1], z = P[v * 3 + 2];
            int o = u * 10, q = v * 10;
            double e = 0;
            e += (Q[o] + Q[q]) * x * x + 2 * (Q[o + 1] + Q[q + 1]) * x * y + 2 * (Q[o + 2] + Q[q + 2]) * x * z + 2 * (Q[o + 3] + Q[q + 3]) * x;
            e += (Q[o + 4] + Q[q + 4]) * y * y + 2 * (Q[o + 5] + Q[q + 5]) * y * z + 2 * (Q[o + 6] + Q[q + 6]) * y;
            e += (Q[o + 7] + Q[q + 7]) * z * z + 2 * (Q[o + 8] + Q[q + 8]) * z + Q[o + 9] + Q[q + 9];
            double dx = P[u * 3] - x, dy = P[u * 3 + 1] - y, dz = P[u * 3 + 2] - z;
            return Math.Abs(e) + 1e-9 * (dx * dx + dy * dy + dz * dz);
        }

        static void Ring(int u, List<int>[] adj, bool[] alive, int[] tri, int[] mark, int stamp, List<int> ring)
        {
            ring.Clear();
            mark[u] = stamp;
            foreach (int t in adj[u])
            {
                if (!alive[t]) continue;
                for (int k = 0; k < 3; k++)
                {
                    int x = tri[t * 3 + k];
                    if (mark[x] != stamp) { mark[x] = stamp; ring.Add(x); }
                }
            }
        }

        static int Shared(List<int>[] adj, bool[] alive, int[] tri, int u, int x)
        {
            int n = 0;
            foreach (int t in adj[u])
                if (alive[t] && (tri[t * 3] == x || tri[t * 3 + 1] == x || tri[t * 3 + 2] == x)) n++;
            return n;
        }
    }
}
