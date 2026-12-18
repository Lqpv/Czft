// Model.cs: a car model read from a file, in one common form (pieces of triangles, Z up, metres or the file's units).
// Readers: Wavefront OBJ, glTF / GLB, and Grand Theft Auto V vehicle models (.yft, also inside an add-on dlc.rpf).
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Czft
{
    class Failure : Exception
    {
        public Failure(string text) : base(text) { }
    }

    // One piece of the car: one object with one material.
    class Piece
    {
        public string Name = "", Material = "";
        public string Texture = "";         // the name of its first texture, when the file names one
        public string Bone;                 // the bone it hangs on in the source file, when the file says
        public string Role;                 // paint, trim, glass ... (Roles.cs), "wheel" and "drop" are left out
        public string Rigid;                // "door", "boot", "bonnet": moves as one piece on that kind of bone
        public string Part;                 // the game car's part it goes to ("1.0"), set when the car is fitted
        public bool Fault;                  // the check found something wrong with it on this car (red in the preview)
        public double[] P;                  // x y z a vertex
        public double[] N;                  // normals, or null
        public double[] UV;                 // u v a vertex: the file's own texture coordinates (v down), or null
        public int Image = -1;              // the picture it draws with (a number in the work folder's list), or -1
        public bool OnSheet;                // UV are already places on the car's sheet of pictures (Tex.cs)
        public int[] T;                     // three vertex numbers a triangle
        public int Tris { get { return T.Length / 3; } }
        public int Verts { get { return P.Length / 3; } }

        public void Centre(out double x, out double y, out double z)
        {
            x = y = z = 0;
            int n = Verts;
            if (n == 0) return;
            for (int i = 0; i < n; i++) { x += P[i * 3]; y += P[i * 3 + 1]; z += P[i * 3 + 2]; }
            x /= n; y /= n; z /= n;
        }
    }

    class CarModel
    {
        public readonly List<Piece> Pieces = new List<Piece>();
        public string Kind = "";            // "gta5", "gltf", "obj"
        // Wheel centres when the file itself tells them (left front, right front, left rear, right rear), +Y forward.
        public double[][] Wheels;
        public double Radius;
        public bool FrontKnown;             // the file says where the front is (+Y)
        public int Doors = -1;              // door count when the file tells it
        public Dictionary<string, double[]> Textures;   // texture name -> its plain colour r g b and the see-through share
        public Dictionary<string, Func<Pic>> Pictures;  // texture name -> its pixels, read when asked for
        public Dictionary<string, double[]> Bones;      // bone name -> its place, when the file has a skeleton

        public static CarModel Load(string path, Action<int, string> say)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".obj") return ObjFile.Read(path);
            if (ext == ".glb" || ext == ".gltf") return Gltf.Read(path);
            if (ext == ".yft" || ext == ".ydr") return Gta5.ReadFile(path);
            if (ext == ".rpf") return Gta5.ReadArchive(path);
            if (ext == ".blend" || ext == ".fbx")
                throw new Failure("ملفات " + ext + " ما تنقرى بدون بلندر: صدّر الموتر من بلندر بصيغة glb أو obj وحطه هنا");
            throw new Failure("نوع الملف ما ينقرى: " + ext + "\r\nالأنواع: glb، gltf، obj، وملفات قراند 5 (yft أو dlc.rpf)");
        }

        public void Box(out double[] lo, out double[] hi)
        {
            lo = new[] { 1e30, 1e30, 1e30 }; hi = new[] { -1e30, -1e30, -1e30 };
            foreach (var p in Pieces)
                for (int i = 0; i < p.P.Length; i++)
                {
                    int a = i % 3;
                    if (p.P[i] < lo[a]) lo[a] = p.P[i];
                    if (p.P[i] > hi[a]) hi[a] = p.P[i];
                }
        }

        // x' = m[0] x + m[1] y + m[2] z + m[3] ... (three rows of four); normals take the rows' turn only.
        public void Transform(double[] m)
        {
            foreach (var p in Pieces)
            {
                Apply(p.P, m, true);
                if (p.N != null) { Apply(p.N, m, false); Normalise(p.N); }
            }
            if (Bones != null) foreach (double[] b in Bones.Values) Apply(b, m, true);
        }

        public static void Apply(double[] v, double[] m, bool move)
        {
            for (int i = 0; i < v.Length; i += 3)
            {
                double x = v[i], y = v[i + 1], z = v[i + 2];
                v[i] = m[0] * x + m[1] * y + m[2] * z + (move ? m[3] : 0);
                v[i + 1] = m[4] * x + m[5] * y + m[6] * z + (move ? m[7] : 0);
                v[i + 2] = m[8] * x + m[9] * y + m[10] * z + (move ? m[11] : 0);
            }
        }

        public static void Normalise(double[] n)
        {
            for (int i = 0; i < n.Length; i += 3)
            {
                double l = Math.Sqrt(n[i] * n[i] + n[i + 1] * n[i + 1] + n[i + 2] * n[i + 2]);
                if (l > 1e-20) { n[i] /= l; n[i + 1] /= l; n[i + 2] /= l; }
                else { n[i] = 0; n[i + 1] = 0; n[i + 2] = 1; }
            }
        }
    }

    // ---- Wavefront OBJ ---------------------------------------------------------------------------------------
    static class ObjFile
    {
        class Build
        {
            public string Name, Material;
            public readonly Dictionary<long, int> Index = new Dictionary<long, int>();
            public readonly List<double> P = new List<double>(), N = new List<double>();
            public readonly List<int> T = new List<int>();
            public bool NoNormal;
        }

        public static CarModel Read(string path)
        {
            var v = new List<double>(); var vn = new List<double>();
            var builds = new List<Build>();
            var by = new Dictionary<string, Build>();
            Build cur = null;
            string obj = Path.GetFileNameWithoutExtension(path), mat = "";
            var inv = CultureInfo.InvariantCulture;
            var sep = new[] { ' ', '\t' };
            var face = new List<int>();
            foreach (var raw in File.ReadLines(path, Encoding.UTF8))
            {
                if (raw.Length < 2) continue;
                char c0 = raw[0];
                if (c0 == '#') continue;
                var t = raw.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length == 0) continue;
                string k = t[0];
                if (k == "v" && t.Length >= 4)
                {
                    v.Add(double.Parse(t[1], inv)); v.Add(double.Parse(t[2], inv)); v.Add(double.Parse(t[3], inv));
                }
                else if (k == "vn" && t.Length >= 4)
                {
                    vn.Add(double.Parse(t[1], inv)); vn.Add(double.Parse(t[2], inv)); vn.Add(double.Parse(t[3], inv));
                }
                else if (k == "o" || k == "g") { obj = string.Join(" ", t, 1, t.Length - 1); cur = null; }
                else if (k == "usemtl") { mat = t.Length > 1 ? string.Join(" ", t, 1, t.Length - 1) : ""; cur = null; }
                else if (k == "f" && t.Length >= 4)
                {
                    if (cur == null)
                    {
                        string key = obj + "\n" + mat;
                        if (!by.TryGetValue(key, out cur)) { cur = new Build { Name = obj, Material = mat }; by[key] = cur; builds.Add(cur); }
                    }
                    face.Clear();
                    for (int i = 1; i < t.Length; i++)
                    {
                        var p = t[i].Split('/');
                        int vi = int.Parse(p[0], inv);
                        int ni = p.Length > 2 && p[2].Length > 0 ? int.Parse(p[2], inv) : 0;
                        if (vi < 0) vi = v.Count / 3 + vi + 1;
                        if (ni < 0) ni = vn.Count / 3 + ni + 1;
                        if (vi < 1 || vi > v.Count / 3) continue;
                        if (ni > vn.Count / 3) ni = 0;
                        long ck = ((long)vi << 32) | (uint)ni;
                        int at;
                        if (!cur.Index.TryGetValue(ck, out at))
                        {
                            at = cur.P.Count / 3;
                            cur.Index[ck] = at;
                            cur.P.Add(v[vi * 3 - 3]); cur.P.Add(v[vi * 3 - 2]); cur.P.Add(v[vi * 3 - 1]);
                            if (ni > 0) { cur.N.Add(vn[ni * 3 - 3]); cur.N.Add(vn[ni * 3 - 2]); cur.N.Add(vn[ni * 3 - 1]); }
                            else { cur.N.Add(0); cur.N.Add(0); cur.N.Add(0); cur.NoNormal = true; }
                        }
                        face.Add(at);
                    }
                    for (int i = 1; i + 1 < face.Count; i++)
                    {
                        if (face[0] == face[i] || face[i] == face[i + 1] || face[0] == face[i + 1]) continue;
                        cur.T.Add(face[0]); cur.T.Add(face[i]); cur.T.Add(face[i + 1]);
                    }
                }
            }
            var m = new CarModel { Kind = "obj" };
            foreach (var b in builds)
            {
                if (b.T.Count == 0) continue;
                var piece = new Piece { Name = b.Name, Material = b.Material, P = b.P.ToArray(), N = b.NoNormal ? null : b.N.ToArray(), T = b.T.ToArray() };
                if (piece.N != null) CarModel.Normalise(piece.N);
                m.Pieces.Add(piece);
            }
            if (m.Pieces.Count == 0) throw new Failure("ما في الملف أي مجسم");
            // OBJ files are written Y up (Blender's own choice): x, y, z -> x, -z, y
            m.Transform(new double[] { 1, 0, 0, 0, 0, 0, -1, 0, 0, 1, 0, 0 });
            return m;
        }
    }

    // ---- glTF 2.0 (.glb, .gltf) ----------------------------------------------------------------------------------
    static class Gltf
    {
        public static CarModel Read(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            string text; byte[] bin = null;
            if (file.Length >= 12 && file[0] == 'g' && file[1] == 'l' && file[2] == 'T' && file[3] == 'F')
            {
                int at = 12; text = null;
                while (at + 8 <= file.Length)
                {
                    int len = BitConverter.ToInt32(file, at); uint type = BitConverter.ToUInt32(file, at + 4);
                    if (len < 0 || at + 8 + len > file.Length) break;
                    if (type == 0x4E4F534A) text = Encoding.UTF8.GetString(file, at + 8, len);
                    else if (type == 0x004E4942 && bin == null) { bin = new byte[len]; Buffer.BlockCopy(file, at + 8, bin, 0, len); }
                    at += 8 + ((len + 3) & ~3);
                }
                if (text == null) throw new Failure("ملف glb ناقص");
            }
            else text = Encoding.UTF8.GetString(file);
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };
            Dictionary<string, object> g;
            try { g = js.Deserialize<Dictionary<string, object>>(text); }
            catch (Exception e) { throw new Failure("ملف glTF ما انقرى: " + e.Message); }
            foreach (var ext in List(g, "extensionsRequired"))
            {
                string s = ext as string ?? "";
                if (s.Contains("draco") || s.Contains("meshopt"))
                    throw new Failure("الملف مضغوط (" + s + "): صدّره من بلندر بدون ضغط (Compression مطفي) وجرب مرة ثانية");
            }
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            var buffers = new List<byte[]>();
            foreach (var b in List(g, "buffers"))
            {
                var d = (Dictionary<string, object>)b;
                object uri;
                if (!d.TryGetValue("uri", out uri) || uri == null) { buffers.Add(bin ?? new byte[0]); continue; }
                string u = (string)uri;
                if (u.StartsWith("data:")) buffers.Add(Convert.FromBase64String(u.Substring(u.IndexOf(',') + 1)));
                else
                {
                    string f = Path.Combine(dir, Uri.UnescapeDataString(u));
                    if (!File.Exists(f)) throw new Failure("ملف glTF يحتاج الملف اللي جنبه: " + u);
                    buffers.Add(File.ReadAllBytes(f));
                }
            }
            var views = List(g, "bufferViews"); var accs = List(g, "accessors");
            var meshes = List(g, "meshes"); var nodes = List(g, "nodes"); var mats = List(g, "materials");
            var m = new CarModel { Kind = "gltf" };
            // every scene's roots (else every node without a parent)
            var roots = new List<int>();
            var scenes = List(g, "scenes");
            if (scenes.Count > 0)
            {
                int si = g.ContainsKey("scene") ? Convert.ToInt32(g["scene"]) : 0;
                if (si < 0 || si >= scenes.Count) si = 0;
                foreach (var n in List((Dictionary<string, object>)scenes[si], "nodes")) roots.Add(Convert.ToInt32(n));
            }
            else
            {
                var child = new HashSet<int>();
                foreach (var n in nodes) foreach (var c in List((Dictionary<string, object>)n, "children")) child.Add(Convert.ToInt32(c));
                for (int i = 0; i < nodes.Count; i++) if (!child.Contains(i)) roots.Add(i);
            }
            var id = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };
            var stack = new Stack<KeyValuePair<int, double[]>>();
            foreach (int r in roots) stack.Push(new KeyValuePair<int, double[]>(r, id));
            int guard = 0;
            while (stack.Count > 0 && guard++ < 1000000)
            {
                var it = stack.Pop();
                if (it.Key < 0 || it.Key >= nodes.Count) continue;
                var n = (Dictionary<string, object>)nodes[it.Key];
                double[] world = Mul(it.Value, Local(n));
                foreach (var c in List(n, "children")) stack.Push(new KeyValuePair<int, double[]>(Convert.ToInt32(c), world));
                if (!n.ContainsKey("mesh")) continue;
                int mi = Convert.ToInt32(n["mesh"]);
                if (mi < 0 || mi >= meshes.Count) continue;
                var mesh = (Dictionary<string, object>)meshes[mi];
                string name = Str(n, "name");
                if (name == "") name = Str(mesh, "name");
                foreach (var po in List(mesh, "primitives"))
                {
                    var prim = (Dictionary<string, object>)po;
                    int mode = prim.ContainsKey("mode") ? Convert.ToInt32(prim["mode"]) : 4;
                    if (mode < 4) continue;
                    var at = prim.ContainsKey("attributes") ? prim["attributes"] as Dictionary<string, object> : null;
                    if (at == null || !at.ContainsKey("POSITION")) continue;
                    double[] pos = Floats(accs, views, buffers, Convert.ToInt32(at["POSITION"]), 3);
                    double[] nrm = at.ContainsKey("NORMAL") ? Floats(accs, views, buffers, Convert.ToInt32(at["NORMAL"]), 3) : null;
                    if (nrm != null && nrm.Length != pos.Length) nrm = null;
                    int[] idx;
                    if (prim.ContainsKey("indices")) idx = Ints(accs, views, buffers, Convert.ToInt32(prim["indices"]));
                    else { idx = new int[pos.Length / 3]; for (int i = 0; i < idx.Length; i++) idx[i] = i; }
                    var tris = new List<int>();
                    int nv = pos.Length / 3;
                    if (mode == 4) for (int i = 0; i + 2 < idx.Length; i += 3) Tri(tris, idx[i], idx[i + 1], idx[i + 2], nv);
                    else if (mode == 5) for (int i = 0; i + 2 < idx.Length; i++) { if ((i & 1) == 0) Tri(tris, idx[i], idx[i + 1], idx[i + 2], nv); else Tri(tris, idx[i + 1], idx[i], idx[i + 2], nv); }
                    else if (mode == 6) for (int i = 1; i + 1 < idx.Length; i++) Tri(tris, idx[0], idx[i], idx[i + 1], nv);
                    if (tris.Count == 0) continue;
                    string mat = "";
                    if (prim.ContainsKey("material"))
                    {
                        int k = Convert.ToInt32(prim["material"]);
                        if (k >= 0 && k < mats.Count) mat = Str((Dictionary<string, object>)mats[k], "name");
                    }
                    CarModel.Apply(pos, world, true);
                    if (nrm != null) { CarModel.Apply(nrm, world, false); CarModel.Normalise(nrm); }
                    bool mirror = Det(world) < 0;
                    var T = tris.ToArray();
                    if (mirror) for (int i = 0; i < T.Length; i += 3) { int s = T[i + 1]; T[i + 1] = T[i + 2]; T[i + 2] = s; }
                    m.Pieces.Add(new Piece { Name = name, Material = mat, P = pos, N = nrm, T = T });
                }
            }
            if (m.Pieces.Count == 0) throw new Failure("ما في الملف أي مجسم");
            // glTF is Y up, -Z forward: x, y, z -> x, -z, y
            m.Transform(new double[] { 1, 0, 0, 0, 0, 0, -1, 0, 0, 1, 0, 0 });
            return m;
        }

        static void Tri(List<int> t, int a, int b, int c, int nv)
        {
            if (a == b || b == c || a == c || a < 0 || b < 0 || c < 0 || a >= nv || b >= nv || c >= nv) return;
            t.Add(a); t.Add(b); t.Add(c);
        }

        static List<object> List(Dictionary<string, object> d, string key)
        {
            object o;
            var res = new List<object>();
            if (d != null && d.TryGetValue(key, out o) && o is System.Collections.IEnumerable && !(o is string))
                foreach (var x in (System.Collections.IEnumerable)o) res.Add(x);
            return res;
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object o;
            return d != null && d.TryGetValue(key, out o) && o is string ? (string)o : "";
        }

        static double Det(double[] m)
        {
            return m[0] * (m[5] * m[10] - m[6] * m[9]) - m[1] * (m[4] * m[10] - m[6] * m[8]) + m[2] * (m[4] * m[9] - m[5] * m[8]);
        }

        // 3x4 row matrices: a * b (b first)
        static double[] Mul(double[] a, double[] b)
        {
            var r = new double[12];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 4; j++)
                    r[i * 4 + j] = a[i * 4] * b[j] + a[i * 4 + 1] * b[4 + j] + a[i * 4 + 2] * b[8 + j] + (j == 3 ? a[i * 4 + 3] : 0);
            }
            return r;
        }

        static double[] Local(Dictionary<string, object> n)
        {
            var mat = List(n, "matrix");
            if (mat.Count == 16)
            {
                var c = mat.Select(Convert.ToDouble).ToArray();          // column major
                return new[] { c[0], c[4], c[8], c[12], c[1], c[5], c[9], c[13], c[2], c[6], c[10], c[14] };
            }
            double[] t = { 0, 0, 0 }, q = { 0, 0, 0, 1 }, s = { 1, 1, 1 };
            var l = List(n, "translation"); if (l.Count == 3) t = l.Select(Convert.ToDouble).ToArray();
            l = List(n, "rotation"); if (l.Count == 4) q = l.Select(Convert.ToDouble).ToArray();
            l = List(n, "scale"); if (l.Count == 3) s = l.Select(Convert.ToDouble).ToArray();
            double x = q[0], y = q[1], z = q[2], w = q[3];
            return new[] {
                (1 - 2 * (y * y + z * z)) * s[0], 2 * (x * y - z * w) * s[1], 2 * (x * z + y * w) * s[2], t[0],
                2 * (x * y + z * w) * s[0], (1 - 2 * (x * x + z * z)) * s[1], 2 * (y * z - x * w) * s[2], t[1],
                2 * (x * z - y * w) * s[0], 2 * (y * z + x * w) * s[1], (1 - 2 * (x * x + y * y)) * s[2], t[2] };
        }

        class Acc
        {
            public byte[] Data; public int At, Stride, Count, Type, Width; public bool Norm;
        }

        static Acc Open(List<object> accs, List<object> views, List<byte[]> buffers, int index)
        {
            if (index < 0 || index >= accs.Count) throw new Failure("ملف glTF ناقص (accessor)");
            var a = (Dictionary<string, object>)accs[index];
            if (a.ContainsKey("sparse")) throw new Failure("ملف glTF فيه بيانات sparse: صدّره من بلندر من جديد");
            var r = new Acc();
            r.Type = Convert.ToInt32(a["componentType"]);
            r.Count = Convert.ToInt32(a["count"]);
            string type = Str(a, "type");
            r.Width = type == "SCALAR" ? 1 : type == "VEC2" ? 2 : type == "VEC3" ? 3 : type == "VEC4" ? 4 : type == "MAT4" ? 16 : 1;
            r.Norm = a.ContainsKey("normalized") && a["normalized"] is bool && (bool)a["normalized"];
            if (!a.ContainsKey("bufferView")) { r.Data = new byte[r.Count * r.Width * 4]; r.Stride = r.Width * Size(r.Type); return r; }
            int vi = Convert.ToInt32(a["bufferView"]);
            if (vi < 0 || vi >= views.Count) throw new Failure("ملف glTF ناقص (bufferView)");
            var v = (Dictionary<string, object>)views[vi];
            int bi = Convert.ToInt32(v["buffer"]);
            if (bi < 0 || bi >= buffers.Count) throw new Failure("ملف glTF ناقص (buffer)");
            r.Data = buffers[bi];
            r.At = (v.ContainsKey("byteOffset") ? Convert.ToInt32(v["byteOffset"]) : 0) + (a.ContainsKey("byteOffset") ? Convert.ToInt32(a["byteOffset"]) : 0);
            r.Stride = v.ContainsKey("byteStride") ? Convert.ToInt32(v["byteStride"]) : 0;
            if (r.Stride == 0) r.Stride = r.Width * Size(r.Type);
            if (r.Count > 0 && (long)r.At + (long)(r.Count - 1) * r.Stride + r.Width * Size(r.Type) > r.Data.Length) throw new Failure("ملف glTF ناقص (البيانات أقصر من المكتوب)");
            return r;
        }

        static int Size(int type) { return type == 5120 || type == 5121 ? 1 : type == 5122 || type == 5123 ? 2 : 4; }

        static double One(Acc a, int o)
        {
            switch (a.Type)
            {
                case 5126: return BitConverter.ToSingle(a.Data, o);
                case 5120: { double v = (sbyte)a.Data[o]; return a.Norm ? Math.Max(v / 127.0, -1) : v; }
                case 5121: return a.Norm ? a.Data[o] / 255.0 : a.Data[o];
                case 5122: { double v = BitConverter.ToInt16(a.Data, o); return a.Norm ? Math.Max(v / 32767.0, -1) : v; }
                case 5123: return a.Norm ? BitConverter.ToUInt16(a.Data, o) / 65535.0 : BitConverter.ToUInt16(a.Data, o);
                default: return BitConverter.ToUInt32(a.Data, o);
            }
        }

        static double[] Floats(List<object> accs, List<object> views, List<byte[]> buffers, int index, int width)
        {
            var a = Open(accs, views, buffers, index);
            var r = new double[a.Count * width];
            int sz = Size(a.Type);
            for (int i = 0; i < a.Count; i++)
                for (int k = 0; k < width && k < a.Width; k++) r[i * width + k] = One(a, a.At + i * a.Stride + k * sz);
            return r;
        }

        static int[] Ints(List<object> accs, List<object> views, List<byte[]> buffers, int index)
        {
            var a = Open(accs, views, buffers, index);
            var r = new int[a.Count];
            for (int i = 0; i < a.Count; i++)
            {
                int o = a.At + i * a.Stride;
                r[i] = a.Type == 5121 ? a.Data[o] : a.Type == 5123 ? BitConverter.ToUInt16(a.Data, o) : (int)BitConverter.ToUInt32(a.Data, o);
            }
            return r;
        }
    }
}
