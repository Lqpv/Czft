// Zft.cs: reader and writer for the game's model resources (.zft fragments), decoded form.
// A decoded resource is its virtual block followed by its physical block. A pointer is a u64: 0x50000000 + offset
// into the virtual block, or 0x60000000 + offset into the physical one.
// Layout notes: vicerpf docs/FORMAT.md "Models" (MIT, Ethan Aldrich), checked here on real files.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Czft
{
    class Res
    {
        public const ulong VBase = 0x50000000, PBase = 0x60000000;
        public readonly byte[] D; public readonly int Virt, Phys;

        public Res(byte[] data, int virt) { D = data; Virt = virt; Phys = data.Length - virt; }

        public int Off(ulong p)
        {
            if (p >= VBase && p < VBase + (ulong)Virt) return (int)(p - VBase);
            if (p >= PBase && p < PBase + (ulong)Phys) return Virt + (int)(p - PBase);
            return -1;
        }
        public int U8(int o) { return D[o]; }
        public int U16(int o) { return BitConverter.ToUInt16(D, o); }
        public uint U32(int o) { return BitConverter.ToUInt32(D, o); }
        public ulong U64(int o) { return BitConverter.ToUInt64(D, o); }
        public float F32(int o) { return BitConverter.ToSingle(D, o); }
        public int Ptr(int o) { return o < 0 || o + 8 > D.Length ? -1 : Off(U64(o)); }
        public string CStr(int o)
        {
            int e = o;
            while (e < D.Length && D[e] != 0) e++;
            return Encoding.GetEncoding(28591).GetString(D, o, e - o);
        }
    }

    struct Slot
    {
        public int Off, Size, Fmt;
    }

    class Geometry
    {
        public int At, Vb, VData, VLen, DeclAt, Ml, MlBuf, MData, MLen;
        public int Model, Index, Shader, ModelAt, Lod;
        public readonly SortedDictionary<int, Slot> Decl = new SortedDictionary<int, Slot>();
        // "1.0" in the nearest level of detail, "L1:1.0" in the next ...
        public string Key { get { return (Lod == 0 ? "" : "L" + Lod + ":") + Model + "." + Index; } }
    }

    class Bone
    {
        public string Name; public int Parent; public double[] Pos, Rot;
    }

    static class Zft
    {
        static readonly int[][] Axes = { new[] { 2, 1, 0 }, new[] { 2, 0, 1 }, new[] { 0, 1, 2 } };

        // Buffer object: +0x08 u32 length in units, +0x0C u16 (low 12 bits: bytes a unit), +0x18 data.
        static void Buffer_(Res r, int o, out int data, out int len)
        {
            data = r.Ptr(o + 0x18);
            len = (int)r.U32(o + 8) * (r.U16(o + 0xC) & 0xFFF);
        }

        public static Geometry ReadGeometry(Res r, int o)
        {
            var g = new Geometry { At = o };
            g.Vb = r.Ptr(o + 0x08);
            Buffer_(r, g.Vb, out g.VData, out g.VLen);
            g.DeclAt = r.Ptr(g.Vb + 0x40);
            // 52 slots: u32 offsets at +0, u8 sizes at +0xD0, u8 formats at +0x104
            for (int s = 0; s < 52; s++)
            {
                int fmt = r.D[g.DeclAt + 0x104 + s];
                if (fmt != 0) g.Decl[s] = new Slot { Off = (int)r.U32(g.DeclAt + s * 4), Size = r.D[g.DeclAt + 0xD0 + s], Fmt = fmt };
            }
            g.Ml = r.Ptr(o + 0x40);
            g.MlBuf = r.Ptr(g.Ml);
            Buffer_(r, g.MlBuf, out g.MData, out g.MLen);
            return g;
        }

        public static int Drawable(Res r) { return r.Ptr(0x18); }

        // The geometries of a drawable's model list, in order.
        public static List<Geometry> Geometries(Res r, int dr, int lod = 0)
        {
            var res = new List<Geometry>();
            int lp = r.Ptr(dr + 0x50 + lod * 8);
            if (lp < 0) return res;
            int mp = r.Ptr(lp), n = r.U16(lp + 8);
            for (int i = 0; i < n; i++)
            {
                int m = r.Ptr(mp + i * 8);
                int gp = r.Ptr(m + 8), gn = r.U16(m + 0x10), sh = r.Ptr(m + 0x20);
                for (int k = 0; k < gn; k++)
                {
                    var g = ReadGeometry(r, r.Ptr(gp + k * 8));
                    g.Model = i; g.Index = k; g.Shader = r.U16(sh + k * 2); g.ModelAt = m; g.Lod = lod;
                    res.Add(g);
                }
            }
            return res;
        }

        // Every geometry of the file: all its levels of detail, in the file's order.
        public static List<Geometry> AllGeometries(Res r, int dr)
        {
            var res = new List<Geometry>();
            for (int lod = 0; lod < 4; lod++) res.AddRange(Geometries(r, dr, lod));
            return res;
        }

        public static uint ShaderHash(Res r, int dr, int shader)
        {
            int sg = r.Ptr(dr + 0x10), sp = r.Ptr(sg + 0x10);
            return r.U32(r.Ptr(sp + shader * 8));
        }

        static double[] QMulVec(double[] q, double[] v)
        {
            double x = q[0], y = q[1], z = q[2], w = q[3];
            double tx = 2 * (y * v[2] - z * v[1]), ty = 2 * (z * v[0] - x * v[2]), tz = 2 * (x * v[1] - y * v[0]);
            return new[] { v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx) };
        }

        static double[] QMul(double[] a, double[] b)
        {
            return new[] { a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
                           a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2] };
        }

        // The drawable's bones: name, parent, model-space position and rotation. BoneAt gives a bone's record.
        public static List<Bone> Bones(Res r, int dr)
        {
            var res = new List<Bone>();
            int sk = r.Ptr(dr + 0x18);
            if (sk < 0) return res;
            int n = r.U16(sk + 0x6C), bp = r.Ptr(sk + 0x28);
            for (int i = 0; i < n; i++)
            {
                int b = bp + i * 0x50;
                double[] q = { r.F32(b), r.F32(b + 4), r.F32(b + 8), r.F32(b + 12) };
                double[] t = { r.F32(b + 0x10), r.F32(b + 0x14), r.F32(b + 0x18) };
                int parent = BitConverter.ToInt16(r.D, b + 0x46);
                int np = r.Ptr(b + 0x30);
                var bone = new Bone { Name = np >= 0 ? r.CStr(np) : "", Parent = parent };
                if (parent >= 0 && parent < res.Count)
                {
                    var p = res[parent];
                    double[] rt = QMulVec(p.Rot, t);
                    bone.Pos = new[] { p.Pos[0] + rt[0], p.Pos[1] + rt[1], p.Pos[2] + rt[2] };
                    bone.Rot = QMul(p.Rot, q);
                }
                else { bone.Pos = t; bone.Rot = q; }
                res.Add(bone);
            }
            return res;
        }

        public static int BoneAt(Res r, int dr, int index)
        {
            int sk = r.Ptr(dr + 0x18);
            return r.Ptr(sk + 0x28) + index * 0x50;
        }

        static int Index(List<Bone> bones, string name)
        {
            for (int i = 0; i < bones.Count; i++) if (bones[i].Name == name) return i;
            return -1;
        }

        internal static bool Under(List<Bone> bones, int b, int root)
        {
            for (int hops = 0; b >= 0 && b < bones.Count && hops < 64; b = bones[b].Parent, hops++) if (b == root) return true;
            return false;
        }

        // The bones each axle hangs on, front then rear: for each wheel the bone right under the skeleton's first
        // bone that the wheel is below. One for both wheels on some cars (suspension_f, sus_classic_r), one a wheel
        // on others (sus_dw_modern_suv_lf ...). Null when the skeleton is not laid out that way.
        internal static int[][] AxleRoots(List<Bone> bones)
        {
            var res = new int[2][];
            string[][] wheels = { new[] { "wheel_lf", "wheel_rf" }, new[] { "wheel_lr", "wheel_rr" } };
            for (int a = 0; a < 2; a++)
            {
                var tops = new List<int>();
                foreach (string w in wheels[a])
                {
                    int top = Index(bones, w);
                    if (top < 0) return null;
                    for (int hops = 0; hops < 64 && bones[top].Parent > 0; hops++) top = bones[top].Parent;
                    if (bones[top].Parent != 0) return null;
                    if (!tops.Contains(top)) tops.Add(top);
                }
                res[a] = tops.ToArray();
            }
            return res[0].Intersect(res[1]).Any() ? null : res;
        }

        internal static bool UnderAny(List<Bone> bones, int b, int[] roots)
        {
            foreach (int root in roots) if (Under(bones, b, root)) return true;
            return false;
        }

        // The two axles of the game car as its skeleton has them: front y, rear y, front half track, rear half
        // track. Null when the skeleton is not laid out the way MoveAxles knows.
        public static double[] Axles(Res r, int dr)
        {
            var bones = Bones(r, dr);
            var res = new double[4];
            if (AxleRoots(bones) == null) return null;
            string[][] sets = { new[] { "wheel_lf", "wheel_rf" }, new[] { "wheel_lr", "wheel_rr" } };
            for (int a = 0; a < 2; a++)
            {
                int l = Index(bones, sets[a][0]), rr = Index(bones, sets[a][1]);
                double half = (bones[rr].Pos[0] - bones[l].Pos[0]) / 2;
                if (half < 0.2) return null;
                res[a] = (bones[l].Pos[1] + bones[rr].Pos[1]) / 2; res[2 + a] = half;
            }
            return res;
        }

        // Moves the wheels of the game car to where the new body has its own: every bone of an axle (the wheels,
        // hubs, shock ends ... all that hang under suspension_f or suspension_r) goes along the car with the axle
        // and out or in with the track. Only the bones' places change; the game takes the wheels from them.
        public static bool MoveAxles(byte[] d, int virt, double frontY, double rearY, double frontHalf, double rearHalf)
        {
            var r = new Res(d, virt);
            int dr = Drawable(r);
            double[] now = Axles(r, dr);
            if (now == null) return false;
            var bones = Bones(r, dr);
            var place = new Dictionary<int, double[]>();
            int[][] roots = AxleRoots(bones);
            double[] wantY = { frontY, rearY }, wantHalf = { frontHalf, rearHalf };
            for (int a = 0; a < 2; a++)
            {
                double dy = wantY[a] - now[a], xs = wantHalf[a] / now[2 + a];
                for (int b = 0; b < bones.Count; b++)
                    if (UnderAny(bones, b, roots[a])) place[b] = new[] { bones[b].Pos[0] * xs, bones[b].Pos[1] + dy, bones[b].Pos[2] };
            }
            foreach (var kv in place)
            {
                int p = bones[kv.Key].Parent;
                if (p < 0) continue;
                double[] pw = place.ContainsKey(p) ? place[p] : bones[p].Pos, q = bones[p].Rot;
                double[] local = QMulVec(new[] { -q[0], -q[1], -q[2], q[3] }, new[] { kv.Value[0] - pw[0], kv.Value[1] - pw[1], kv.Value[2] - pw[2] });
                int at = BoneAt(r, dr, kv.Key);
                PutF(d, at + 0x10, local[0]); PutF(d, at + 0x14, local[1]); PutF(d, at + 0x18, local[2]);
            }
            return true;
        }

        // ---- writing ---------------------------------------------------------------------------------------------
        // Packed positions (size 8, format 0x10): the stream, and the 0x20 bytes that go at +0x60 of the vertex data
        // (three offsets, the axis word, three scales, 4.0). The thinnest axis takes the 16-bit field.
        public static byte[] PackPositions(double[] pts, out byte[] head)
        {
            int n = pts.Length / 3;
            var lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; var hi = new[] { double.MinValue, double.MinValue, double.MinValue };
            for (int i = 0; i < n; i++)
                for (int a = 0; a < 3; a++) { double v = pts[i * 3 + a]; if (v < lo[a]) lo[a] = v; if (v > hi[a]) hi[a] = v; }
            double[] ext = { hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2] };
            int thin = 0;
            for (int a = 1; a < 3; a++) if (ext[a] < ext[thin]) thin = a;
            int[] axes = Axes[thin];
            double[] bits = { 0xFFFFFF, 0xFFFFFF, 0xFFFF };
            var sc = new double[3]; var of = new double[3];
            for (int i = 0; i < 3; i++)
            {
                sc[i] = (float)(Math.Max(ext[axes[i]], 1e-6) / bits[i]);
                of[i] = (float)lo[axes[i]];
            }
            var stream = new byte[n * 8];
            var f = new ulong[3];
            for (int k = 0; k < n; k++)
            {
                for (int i = 0; i < 3; i++)
                {
                    double q = Math.Round((pts[k * 3 + axes[i]] - of[i]) / sc[i], MidpointRounding.ToEven);
                    f[i] = (ulong)Math.Min(bits[i], Math.Max(0, q));
                }
                ulong word = (f[0] << 8) | (f[1] & 0xFF) | ((f[1] >> 8) << 32) | (f[2] << 48);
                Buffer.BlockCopy(BitConverter.GetBytes(word), 0, stream, k * 8, 8);
            }
            head = new byte[0x20];
            for (int i = 0; i < 3; i++)
            {
                Buffer.BlockCopy(BitConverter.GetBytes((float)of[i]), 0, head, i * 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes((float)sc[i]), 0, head, 0x10 + i * 4, 4);
            }
            Buffer.BlockCopy(BitConverter.GetBytes((uint)thin), 0, head, 0xC, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(4.0f), 0, head, 0x1C, 4);
            return stream;
        }

        static double HalfValue(int h)
        {
            int e = (h >> 10) & 31, m = h & 1023;
            if (e == 0) return m * Math.Pow(2, -24);
            return (1 + m / 1024.0) * Math.Pow(2, e - 15);
        }

        // The smallest half float not below x (x > 0), as its 16 bits.
        public static int HalfUp(double x)
        {
            int e = (int)Math.Floor(Math.Log(x, 2));
            int h;
            if (e < -14) h = 0;
            else if (e > 15) return 0x7BFF;
            else h = ((e + 15) << 10) | (int)Math.Max(0, Math.Min(1023, Math.Floor((x / Math.Pow(2, e) - 1) * 1024)));
            if (h > 0) h--;                                   // start at or below, then walk up
            while (h < 0x7BFF && HalfValue(h) < x) h++;
            return h;
        }

        // The 16-byte header of a loose resource file (the game's own builder 0x1428CED60): 'RSC8',
        // (phys & 0xF) + 0x1F00 + (virt & 0xF) * 16, then the two size words of the location.
        public static void WriteLoose(string path, byte[] data, byte[] rsc)
        {
            uint u0 = BitConverter.ToUInt32(rsc, 0), u1 = BitConverter.ToUInt32(rsc, 4);
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(f))
            {
                w.Write(Encoding.ASCII.GetBytes("RSC8"));
                w.Write((u1 & 0xF) + 0x1F00 + (u0 & 0xF) * 0x10);
                w.Write(u0); w.Write(u1);
                w.Write(data);
            }
        }

        class Item
        {
            public byte[] Bytes; public int PtrAt, LenAt;
        }

        // A new resource from an old one and its geometries' parts (every geometry of the file, in the file's order):
        // the virtual block patched, the physical block laid out again. Returns the decoded bytes; rsc becomes the
        // 20-byte location record with the new sizes.
        public static byte[] Rebuild(byte[] data, int virt, ref byte[] rsc, List<KeyValuePair<Geometry, Part>> parts, out double[] boxLo, out double[] boxHi)
        {
            var v = new byte[virt];
            Buffer.BlockCopy(data, 0, v, 0, virt);
            var r = new Res(data, virt);
            var items = new List<Item>();
            foreach (var gp in parts)
            {
                Geometry g = gp.Key; Part p = gp.Value;
                Dictionary<int, int> offs;
                byte[] blob = p.Blob(out offs);
                int nm, nt, nr;
                byte[] md = p.MeshletData(out nm, out nt, out nr);
                items.Add(new Item { Bytes = blob, PtrAt = g.Vb + 0x18, LenAt = g.Vb + 0x08 });
                items.Add(new Item { Bytes = md, PtrAt = g.MlBuf + 0x18, LenAt = g.MlBuf + 0x08 });
                foreach (var so in offs) Put32(v, g.DeclAt + so.Key * 4, (uint)so.Value);
                if (nt > 0xFFFF || nr > 0xFFFF) throw new TooBig(string.Format("a part holds at most 65,535 triangles and references ({0}, {1})", nt, nr));
                // count, triangles, flag, references, flag
                Put16(v, g.Ml + 8, nm); Put16(v, g.Ml + 10, nt); Put16(v, g.Ml + 13, nr);
            }
            items = items.OrderByDescending(it => it.Bytes.Length).ToList();        // a stable sort, as the first tool's
            // Pages: the size's whole 64 KiB, then the rest. Nothing may cross that line, so the small things that fit
            // in under 64 KiB go last, after padding.
            var tail = new List<Item>();
            int tailLen = 0;
            while (items.Count > 0 && tailLen + items[items.Count - 1].Bytes.Length + 16 < 0xF000)
            {
                var it = items[items.Count - 1];
                items.RemoveAt(items.Count - 1);
                tail.Insert(0, it);
                tailLen += it.Bytes.Length + Pad(it.Bytes.Length, 16);
            }
            var phys = new MemoryStream();
            Action<List<Item>> put = group =>
            {
                foreach (var it in group)
                {
                    Zero(phys, Pad((int)phys.Length, 16));
                    Put64(v, it.PtrAt, Res.PBase + (ulong)phys.Length);
                    int unit = BitConverter.ToUInt16(v, it.LenAt + 4) & 0xFFF;
                    if (unit == 0 || it.Bytes.Length % unit != 0) throw new Failure("حجم قطعة ما يطابق وحدة ملف اللعبة");
                    Put32(v, it.LenAt, (uint)(it.Bytes.Length / unit));
                    phys.Write(it.Bytes, 0, it.Bytes.Length);
                }
            };
            put(items);
            Zero(phys, Pad((int)phys.Length, 0x10000));
            put(tail);
            Zero(phys, Pad((int)phys.Length, 16));
            if (phys.Length % 0x10000 == 0) Zero(phys, 16);
            // bounds: each model's boxes (the whole, then one a geometry)
            var models = new List<int>(); var of = new Dictionary<int, List<KeyValuePair<Geometry, Part>>>();
            foreach (var gp in parts)
            {
                if (!of.ContainsKey(gp.Key.ModelAt)) { of[gp.Key.ModelAt] = new List<KeyValuePair<Geometry, Part>>(); models.Add(gp.Key.ModelAt); }
                of[gp.Key.ModelAt].Add(gp);
            }
            boxLo = new[] { 1e30, 1e30, 1e30 }; boxHi = new[] { -1e30, -1e30, -1e30 };
            foreach (int m in models)
            {
                int b = r.Ptr(m + 0x18), n = r.U16(m + 0x10);
                var boxes = new Dictionary<int, double[][]>();
                var lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; var hi = new[] { double.MinValue, double.MinValue, double.MinValue };
                bool changed = false;
                foreach (var gp in of[m])
                {
                    double[] l, h;
                    gp.Value.Box(out l, out h);
                    boxes[gp.Key.Index] = new[] { l, h };
                    for (int a = 0; a < 3; a++) { lo[a] = Math.Min(lo[a], l[a]); hi[a] = Math.Max(hi[a], h[a]); }
                    changed |= gp.Value.Changed;
                }
                for (int a = 0; a < 3; a++) { boxLo[a] = Math.Min(boxLo[a], lo[a]); boxHi[a] = Math.Max(boxHi[a], hi[a]); }
                if (!changed || b < 0) continue;
                var rows = new List<double[][]> { new[] { lo, hi } };
                if (n > 1) for (int i = 0; i < n; i++) rows.Add(boxes[i]);
                for (int i = 0; i < rows.Count; i++)
                {
                    double[] l = rows[i][0], h = rows[i][1];
                    float[] fl = { (float)l[0], (float)l[1], (float)l[2], (float)l[0], (float)h[0], (float)h[1], (float)h[2], (float)h[0] };
                    Buffer.BlockCopy(fl, 0, v, b + i * 32, 32);
                }
            }
            byte[] ph = phys.ToArray();
            var res = new byte[virt + ph.Length];
            Buffer.BlockCopy(v, 0, res, 0, virt);
            Buffer.BlockCopy(ph, 0, res, virt, ph.Length);
            uint u1 = BitConverter.ToUInt32(rsc, 4);
            var nrsc = (byte[])rsc.Clone();
            Put32(nrsc, 4, (uint)ph.Length | (u1 & 0xF));
            rsc = nrsc;
            int pm = r.Ptr(8);
            res[pm + 9] = (byte)((ph.Length & 0xFFFF) == 0 || ph.Length < 0x10000 ? 1 : 2);
            return res;
        }

        static int Pad(int len, int to) { return (to - len % to) % to; }
        static void Zero(MemoryStream s, int n) { if (n > 0) s.Write(new byte[n], 0, n); }
        public static void Put16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        public static void Put32(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        public static void Put64(byte[] b, int o, ulong v) { Put32(b, o, (uint)v); Put32(b, o + 4, (uint)(v >> 32)); }
        public static void PutF(byte[] b, int o, double v) { Buffer.BlockCopy(BitConverter.GetBytes((float)v), 0, b, o, 4); }
    }

    // A part that came out over one of the game's limits: the model is reduced further and tried again.
    class TooBig : Exception
    {
        public TooBig(string text) : base(text) { }
    }

    // A geometry in a form that can be changed and written back: its streams as bytes (one per slot, Count vertices
    // each), its triangles as vertex number triples, and its positions.
    class Part
    {
        public SortedDictionary<int, Slot> Slots;
        public int Count, MlFlags;
        public Dictionary<int, int[]> Head = new Dictionary<int, int[]>();      // slot -> (header entry, code)
        public Dictionary<int, byte[]> Raw = new Dictionary<int, byte[]>();
        public byte[] Header;
        public double[] Points;
        public int[] Tris;
        public bool Changed;

        static readonly int[][] Axes = { new[] { 2, 1, 0 }, new[] { 2, 0, 1 }, new[] { 0, 1, 2 } };

        public static Part Read(Res r, Geometry g)
        {
            var p = new Part { Slots = g.Decl };
            // A stream runs to the next one; each is padded to 4 bytes. The padding hides up to 3 bytes: the largest
            // count that fits all.
            var order = g.Decl.Keys.OrderBy(s => g.Decl[s].Off).ToList();
            int count = int.MaxValue;
            for (int i = 0; i < order.Count; i++)
            {
                Slot s = g.Decl[order[i]];
                int end = i + 1 < order.Count ? g.Decl[order[i + 1]].Off : g.VLen;
                count = Math.Min(count, (end - s.Off) / s.Size);
            }
            p.Count = count;
            for (int i = 0; i < 23; i++)
            {
                uint v = r.U32(g.VData + i * 4);
                if (v == 0) continue;
                int o = (int)(v >> 8) * 2;
                foreach (var kv in g.Decl) if (kv.Value.Off == o) p.Head[kv.Key] = new[] { i, (int)(v & 0xFF) };
            }
            foreach (var kv in g.Decl)
            {
                var b = new byte[count * kv.Value.Size];
                Buffer.BlockCopy(r.D, g.VData + kv.Value.Off, b, 0, b.Length);
                p.Raw[kv.Key] = b;
            }
            int first = g.Decl[0].Off;                                    // 0x80 packed, 0x60 floats
            p.Header = new byte[first];
            Buffer.BlockCopy(r.D, g.VData, p.Header, 0, first);
            p.Points = Positions(r, g, count);
            // meshlets: header, 16-byte records, triangles (vertex number triples), references
            int mb = g.MData;
            int mcount = r.U16(mb);
            p.MlFlags = r.U16(mb + 2);
            int ntri = (int)r.U32(mb + 4), nref = (int)r.U32(mb + 8);
            int triAt = mb + 12 + mcount * 16, refAt = triAt + ntri * 4;
            var firstRef = new int[mcount];
            for (int k = 0; k < mcount; k++) firstRef[k] = r.U16(mb + 12 + k * 16 + 4);
            // the triangles, grouped by meshlet in the meshlets' order
            var groups = new List<int>[mcount];
            for (int k = 0; k < mcount; k++) groups[k] = new List<int>();
            for (int i = 0; i < ntri; i++)
            {
                uint w = r.U32(triAt + i * 4);
                int k = (int)(w >> 21), bs = firstRef[k];
                groups[k].Add(r.U16(refAt + (bs + (int)(w & 0x7F)) * 2));
                groups[k].Add(r.U16(refAt + (bs + (int)((w >> 7) & 0x7F)) * 2));
                groups[k].Add(r.U16(refAt + (bs + (int)((w >> 14) & 0x7F)) * 2));
            }
            var tris = new List<int>(ntri * 3);
            foreach (var grp in groups) tris.AddRange(grp);
            p.Tris = tris.ToArray();
            return p;
        }

        static double[] Positions(Res r, Geometry g, int count)
        {
            Slot s = g.Decl[0];
            int bs = g.VData;
            var res = new double[count * 3];
            if (s.Size == 8 && s.Fmt == 0x10)
            {
                // offsets and scales go by field, not by axis
                double[] o3 = { r.F32(bs + 0x60), r.F32(bs + 0x64), r.F32(bs + 0x68) };
                int mode = (int)r.U32(bs + 0x6C);
                double[] s3 = { r.F32(bs + 0x70), r.F32(bs + 0x74), r.F32(bs + 0x78) };
                int[] ax = Axes[mode];
                for (int i = 0; i < count; i++)
                {
                    ulong w = r.U64(bs + s.Off + i * 8);
                    res[i * 3 + ax[0]] = ((w >> 8) & 0xFFFFFF) * s3[0] + o3[0];
                    res[i * 3 + ax[1]] = ((((w >> 32) & 0xFFFF) << 8) | (w & 0xFF)) * s3[1] + o3[1];
                    res[i * 3 + ax[2]] = (w >> 48) * s3[2] + o3[2];
                }
            }
            else if (s.Size == 12 && s.Fmt == 6)
            {
                for (int i = 0; i < count * 3; i++) res[i] = r.F32(bs + s.Off + i * 4);
            }
            else throw new Failure(string.Format("شكل نقاط ما أعرفه في سيارة اللعبة (الحجم {0} والنوع {1:x})", s.Size, s.Fmt));
            return res;
        }

        // The first bone number of each vertex, whatever the form, or null without bones.
        public int[] BonesAny()
        {
            if (!Slots.ContainsKey(20)) return null;
            int size = Slots[20].Size; byte[] raw = Raw[20];
            var res = new int[Count];
            if (size == 1) for (int i = 0; i < Count; i++) res[i] = raw[i];
            else if (size == 2) for (int i = 0; i < Count; i++) res[i] = BitConverter.ToUInt16(raw, i * 2);
            else if (size == 4) for (int i = 0; i < Count; i++) res[i] = raw[i * 4];
            else if (size == 8) for (int i = 0; i < Count; i++) res[i] = BitConverter.ToUInt16(raw, i * 8);
            else if (size == 16) for (int i = 0; i < Count; i++) res[i] = (int)(BitConverter.ToUInt32(raw, i * 16) & 0xFFF);
            else return null;
            return res;
        }

        // The one bone number of each vertex, or null when vertices are not bound to one bone.
        int[] BonesOne()
        {
            if (!Slots.ContainsKey(20) || (Slots[20].Size != 1 && Slots[20].Size != 2)) return null;
            return BonesAny();
        }

        // Leaves the part without triangles or vertices.
        public void Clear()
        {
            foreach (int s in Slots.Keys) Raw[s] = new byte[0];
            Points = new double[0]; Tris = new int[0]; Count = 0; Changed = true;
        }

        // The vertex data, and each slot's offset in it.
        public byte[] Blob(out Dictionary<int, int> offs)
        {
            var order = Slots.Keys.OrderBy(s => Slots[s].Off).ToList();
            var o = new MemoryStream();
            o.Write(Header, 0, Header.Length);
            offs = new Dictionary<int, int>();
            foreach (int s in order)
            {
                offs[s] = (int)o.Length;
                o.Write(Raw[s], 0, Raw[s].Length);
                int pad = (4 - (int)o.Length % 4) % 4;
                if (pad > 0) o.Write(new byte[pad], 0, pad);
            }
            byte[] res = o.ToArray();
            foreach (var kv in Head) Zft.Put32(res, kv.Value[0] * 4, (uint)((offs[kv.Key] / 2) << 8 | kv.Value[1]));
            return res;
        }

        // The meshlet data: groups of up to 128 triangles on up to 128 vertices, in the triangles' order.
        public byte[] MeshletData(out int meshlets, out int ntris, out int nrefs)
        {
            if (Count > 0x10000) throw new TooBig(string.Format("a part holds at most 65,536 vertices; this one has {0}", Count));
            var groupTris = new List<List<int>>(); var groupVerts = new List<List<int>>();
            var cur = new List<int>(); var verts = new List<int>();
            var local = new Dictionary<int, int>();
            var fresh = new List<int>(3);
            for (int t = 0; t < Tris.Length; t += 3)
            {
                fresh.Clear();
                for (int k = 0; k < 3; k++) { int v = Tris[t + k]; if (!local.ContainsKey(v) && !fresh.Contains(v)) fresh.Add(v); }
                if (cur.Count == 128 * 3 || local.Count + fresh.Count > 128)
                {
                    groupTris.Add(cur); groupVerts.Add(verts);
                    cur = new List<int>(); verts = new List<int>(); local = new Dictionary<int, int>();
                    fresh.Clear();
                    for (int k = 0; k < 3; k++) { int v = Tris[t + k]; if (!fresh.Contains(v)) fresh.Add(v); }
                }
                foreach (int v in fresh) { local[v] = local.Count; verts.Add(v); }
                cur.Add(local[Tris[t]]); cur.Add(local[Tris[t + 1]]); cur.Add(local[Tris[t + 2]]);
            }
            if (cur.Count > 0) { groupTris.Add(cur); groupVerts.Add(verts); }
            if (groupTris.Count > 2047) throw new TooBig(string.Format("a part holds at most 2,047 meshlets; this one needs {0}", groupTris.Count));
            int[] bones = BonesOne();
            var recs = new MemoryStream(); var words = new List<uint>(); var refs = new List<ushort>(); var tail = new List<ushort>();
            var bw = new BinaryWriter(recs);
            for (int k = 0; k < groupTris.Count; k++)
            {
                var vs = groupVerts[k]; var tr = groupTris[k];
                var lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; var hi = new[] { double.MinValue, double.MinValue, double.MinValue };
                foreach (int v in vs)
                    for (int a = 0; a < 3; a++) { double x = Points[v * 3 + a]; if (x < lo[a]) lo[a] = x; if (x > hi[a]) hi[a] = x; }
                var q = new int[3]; var c = new double[3];
                for (int a = 0; a < 3; a++)
                {
                    q[a] = (int)Math.Min(4095, Math.Max(0, Math.Round((lo[a] + hi[a]) / 2 * 16, MidpointRounding.ToEven) + 2048));
                    c[a] = (q[a] - 2048) / 16.0;
                }
                double rad = 0;
                foreach (int v in vs)
                {
                    double dx = Points[v * 3] - c[0], dy = Points[v * 3 + 1] - c[1], dz = Points[v * 3 + 2] - c[2];
                    double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d > rad) rad = d;
                }
                bw.Write((ushort)((vs.Count - 1) | (tr.Count / 3 - 1) << 7));
                bw.Write((ushort)Zft.HalfUp(rad * 1.001 + 1e-4));
                bw.Write((ushort)(refs.Count & 0xFFFF));
                bw.Write((ushort)(words.Count & 0xFFFF));
                bw.Write((uint)(q[0] | q[1] << 12));
                bw.Write((uint)q[2]);
                for (int i = 0; i < tr.Count; i += 3) words.Add((uint)(tr[i] | tr[i + 1] << 7 | tr[i + 2] << 14 | k << 21));
                foreach (int v in vs) refs.Add((ushort)v);
                if (bones != null)
                {
                    int one = bones[vs[0]]; bool same = true;
                    foreach (int v in vs) if (bones[v] != one) { same = false; break; }
                    tail.Add((ushort)(same ? one : 0xFFFF));
                }
                else tail.Add(0xFFFF);
            }
            var o = new MemoryStream(); var ow = new BinaryWriter(o);
            ow.Write((ushort)groupTris.Count); ow.Write((ushort)MlFlags); ow.Write((uint)words.Count); ow.Write((uint)refs.Count);
            ow.Write(recs.ToArray());
            foreach (uint w in words) ow.Write(w);
            foreach (ushort w in refs) ow.Write(w);
            if ((MlFlags & 0x4000) != 0) foreach (ushort w in tail) ow.Write(w);
            int pad = (16 - (int)o.Length % 16) % 16;
            if (pad > 0) ow.Write(new byte[pad]);
            meshlets = groupTris.Count; ntris = words.Count; nrefs = refs.Count;
            return o.ToArray();
        }

        public void Box(out double[] lo, out double[] hi)
        {
            lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; hi = new[] { double.MinValue, double.MinValue, double.MinValue };
            for (int i = 0; i < Points.Length; i++)
            {
                int a = i % 3;
                if (Points[i] < lo[a]) lo[a] = Points[i];
                if (Points[i] > hi[a]) hi[a] = Points[i];
            }
        }
    }
}
