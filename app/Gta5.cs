// Gta5.cs: reads Grand Theft Auto V vehicle models (.yft / .ydr, PC), alone or from an open (not encrypted)
// RPF7 archive such as an add-on's dlc.rpf, and the plain colour of their textures (.ytd).
// Layout: the well known PC resource format (RSC7: two flag words, then a deflate stream holding the system block
// and the graphics block; pointers 0x50000000 + system offset, 0x60000000 + graphics offset).
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Czft
{
    // A decoded resource: the system block followed by the graphics block.
    class Rsc
    {
        public byte[] D; public int Virt; public uint Version;

        public static bool Is(byte[] file) { return file.Length > 16 && file[0] == 'R' && file[1] == 'S' && file[2] == 'C' && file[3] == '7'; }

        static long SizeOf(uint f)
        {
            long s = ((f >> 27) & 1) + (((f >> 26) & 1) << 1) + (((f >> 25) & 1) << 2) + (((f >> 24) & 1) << 3) + (((f >> 17) & 0x7F) << 4)
                   + (((f >> 11) & 0x3F) << 5) + (((f >> 7) & 0xF) << 6) + (((f >> 5) & 3) << 7) + (((f >> 4) & 1) << 8);
            return (0x200L << (int)(f & 0xF)) * s;
        }

        public static Rsc Open(byte[] file, uint sys = 0, uint gfx = 0)
        {
            int at = 0;
            var r = new Rsc();
            if (Is(file))
            {
                r.Version = BitConverter.ToUInt32(file, 4);
                sys = BitConverter.ToUInt32(file, 8); gfx = BitConverter.ToUInt32(file, 12);
                at = 16;
            }
            else if (sys == 0) throw new Failure("الملف مو ملف قراند 5 للكمبيوتر (RSC7)");
            long v = SizeOf(sys), g = SizeOf(gfx);
            if (v <= 0 || v + g > 0x30000000) throw new Failure("ملف قراند 5 خربان (الحجم)");
            r.Virt = (int)v;
            r.D = new byte[v + g];
            try
            {
                using (var z = new DeflateStream(new MemoryStream(file, at, file.Length - at), CompressionMode.Decompress))
                {
                    int got = 0;
                    while (got < r.D.Length)
                    {
                        int n = z.Read(r.D, got, r.D.Length - got);
                        if (n <= 0) break;
                        got += n;
                    }
                }
            }
            catch (Exception e) { throw new Failure("ملف قراند 5 ما انفك ضغطه: " + e.Message); }
            return r;
        }

        public int Off(ulong p)
        {
            if (p >= 0x50000000 && p < 0x50000000UL + (ulong)Virt) return (int)(p - 0x50000000);
            if (p >= 0x60000000 && p < 0x60000000UL + (ulong)(D.Length - Virt)) return Virt + (int)(p - 0x60000000);
            return -1;
        }
        public bool Ok(int o, int n) { return o >= 0 && n >= 0 && (long)o + n <= D.Length; }
        public int U8(int o) { return D[o]; }
        public int U16(int o) { return BitConverter.ToUInt16(D, o); }
        public int I16(int o) { return BitConverter.ToInt16(D, o); }
        public uint U32(int o) { return BitConverter.ToUInt32(D, o); }
        public ulong U64(int o) { return BitConverter.ToUInt64(D, o); }
        public float F32(int o) { return BitConverter.ToSingle(D, o); }
        public int Ptr(int o) { return Ok(o, 8) ? Off(U64(o)) : -1; }
        public string CStr(int o)
        {
            if (o < 0) return "";
            int e = o;
            while (e < D.Length && D[e] != 0 && e - o < 256) e++;
            return Encoding.GetEncoding(28591).GetString(D, o, e - o);
        }
    }

    static class Gta5
    {
        public static uint Joaat(string s)
        {
            uint h = 0;
            foreach (char c0 in s.ToLowerInvariant())
            {
                h += (byte)c0; h += h << 10; h ^= h >> 6;
            }
            h += h << 3; h ^= h >> 11; h += h << 15;
            return h;
        }

        static readonly string[] ShaderNames = ("vehicle_basic vehicle_badges vehicle_blurredrotor vehicle_blurredrotor_emissive vehicle_cloth vehicle_cloth2 "
            + "vehicle_cutout vehicle_dash_emissive vehicle_dash_emissive_opaque vehicle_decal vehicle_decal2 vehicle_detail vehicle_detail2 "
            + "vehicle_emissive_alpha vehicle_emissive_opaque vehicle_generic vehicle_interior vehicle_interior2 vehicle_licenseplate "
            + "vehicle_lightsemissive vehicle_lightsemissive_siren vehicle_mesh vehicle_mesh2_enveff vehicle_mesh_enveff vehicle_nosplash "
            + "vehicle_nowater vehicle_paint1 vehicle_paint1_enveff vehicle_paint2 vehicle_paint2_enveff vehicle_paint3 vehicle_paint3_enveff "
            + "vehicle_paint3_lvr vehicle_paint4 vehicle_paint4_emissive vehicle_paint4_enveff vehicle_paint5_enveff vehicle_paint6 "
            + "vehicle_paint6_enveff vehicle_paint7 vehicle_paint7_enveff vehicle_paint8 vehicle_paint9 vehicle_shuts vehicle_tire "
            + "vehicle_tire_emissive vehicle_track vehicle_track2 vehicle_track2_emissive vehicle_track_ammo vehicle_track_emissive "
            + "vehicle_track_siren vehicle_vehglass vehicle_vehglass_crack vehicle_vehglass_inner default normal normal_spec spec emissive "
            + "cutout decal glass normal_decal spec_decal normal_spec_decal emissive_alpha cutout_fence").Split(' ');
        static Dictionary<uint, string> shaderOf;

        static string Shader(uint hash)
        {
            if (shaderOf == null)
            {
                var d = new Dictionary<uint, string>();
                foreach (var n in ShaderNames) d[Joaat(n)] = n;
                shaderOf = d;
            }
            string s;
            return shaderOf.TryGetValue(hash, out s) ? s : hash.ToString("x8");
        }

        // The pictures file (.ytd) the user picked for a model: kept as "model path|ytd path" lines in the data folder,
        // so the engine (another run of this program) finds it too.
        static string PickedList
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("CZFT_DATA");
                if (string.IsNullOrEmpty(d)) d = Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location), "data");
                return Path.Combine(d, "pictures.txt");
            }
        }
        static string ModelKey(string model)
        {
            string full = Path.GetFullPath(model), stem = Path.GetFileNameWithoutExtension(full);
            if (stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase)) stem = stem.Substring(0, stem.Length - 3);
            return Path.Combine(Path.GetDirectoryName(full), stem).ToLowerInvariant();
        }
        public static string Picked(string model)
        {
            try
            {
                if (!File.Exists(PickedList)) return null;
                string key = ModelKey(model);
                foreach (string line in File.ReadAllLines(PickedList))
                {
                    int bar = line.IndexOf('|');
                    if (bar > 0 && line.Substring(0, bar) == key) return line.Substring(bar + 1);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
        public static void Pick(string model, string ytd)
        {
            string key = ModelKey(model);
            var lines = new List<string>();
            if (File.Exists(PickedList)) foreach (string line in File.ReadAllLines(PickedList)) if (!line.StartsWith(key + "|")) lines.Add(line);
            if (!string.IsNullOrEmpty(ytd)) lines.Add(key + "|" + Path.GetFullPath(ytd));
            Directory.CreateDirectory(Path.GetDirectoryName(PickedList));
            File.WriteAllLines(PickedList, lines.ToArray());
        }
        // The pictures file ReadFile would take for a model with nothing picked, or null.
        public static string Beside(string model)
        {
            string full = Path.GetFullPath(model), stem = Path.GetFileNameWithoutExtension(full);
            if (stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase)) stem = stem.Substring(0, stem.Length - 3);
            string tex = Path.Combine(Path.GetDirectoryName(full), stem + ".ytd");
            return File.Exists(tex) ? tex : null;
        }

        public static CarModel ReadFile(string path)
        {
            // the detailed model when the plain one was dropped: car.yft -> car_hi.yft beside it
            string dir = Path.GetDirectoryName(Path.GetFullPath(path)), stem = Path.GetFileNameWithoutExtension(path);
            if (!stem.EndsWith("_hi", StringComparison.OrdinalIgnoreCase))
            {
                string hi = Path.Combine(dir, stem + "_hi" + Path.GetExtension(path));
                if (File.Exists(hi)) path = hi;
            }
            else stem = stem.Substring(0, stem.Length - 3);
            // its pictures: car.ytd beside it, and car+hi.ytd (the same pictures, finer) when that is there too
            byte[] ytd = null, fine = null;
            string tex = Path.Combine(dir, stem + ".ytd"), texFine = Path.Combine(dir, stem + "+hi.ytd");
            // or the pictures file the user picked for this model, wherever it is and whatever its name
            string own = Picked(path);
            if (own != null && File.Exists(own))
            {
                tex = own;
                string o = Path.Combine(Path.GetDirectoryName(own), Path.GetFileNameWithoutExtension(own) + "+hi.ytd");
                if (File.Exists(o)) texFine = o;
            }
            if (File.Exists(tex)) ytd = File.ReadAllBytes(tex);
            if (File.Exists(texFine)) fine = File.ReadAllBytes(texFine);
            return Read(Rsc.Open(File.ReadAllBytes(path)), ytd != null && Rsc.Is(ytd) ? Rsc.Open(ytd) : null, fine != null && Rsc.Is(fine) ? Rsc.Open(fine) : null);
        }

        // ---- RPF7 (open archives only) ---------------------------------------------------------------------------
        class Entry
        {
            public string Path; public long At; public int Stored, Size; public bool Resource; public uint Sys, Gfx;
        }

        static void List(FileStream f, long basePos, string prefix, List<Entry> all, int depth)
        {
            var head = new byte[16];
            f.Position = basePos;
            if (f.Read(head, 0, 16) != 16 || BitConverter.ToUInt32(head, 0) != 0x52504637)
            {
                if (depth == 0) throw new Failure("الملف مو أرشيف قراند 5 (RPF7)");
                return;
            }
            int count = BitConverter.ToInt32(head, 4), names = BitConverter.ToInt32(head, 8);
            uint enc = BitConverter.ToUInt32(head, 12);
            if (enc != 0x4E45504F && enc != 0)
            {
                if (depth == 0) throw new Failure("الأرشيف مشفّر: افتحه ببرنامج OpenIV وطلّع منه ملفات السيارة (yft و ytd) وحطها هنا");
                return;
            }
            if (count <= 0 || count > 200000 || names <= 0 || names > 0x1000000) return;
            var toc = new byte[count * 16 + names];
            if (f.Read(toc, 0, toc.Length) != toc.Length) return;
            Func<int, string> name = o =>
            {
                int s = count * 16 + o, e = s;
                while (e < toc.Length && toc[e] != 0) e++;
                return s < toc.Length ? Encoding.UTF8.GetString(toc, s, e - s) : "";
            };
            // directories: entry 0 is the root; walk it
            var stack = new Stack<KeyValuePair<int, string>>();
            stack.Push(new KeyValuePair<int, string>(0, prefix));
            var seen = new HashSet<int>();
            while (stack.Count > 0)
            {
                var it = stack.Pop();
                int e = it.Key;
                if (e < 0 || e >= count || !seen.Add(e)) continue;
                if (BitConverter.ToUInt32(toc, e * 16 + 4) != 0x7FFFFF00) continue;
                int first = BitConverter.ToInt32(toc, e * 16 + 8), n = BitConverter.ToInt32(toc, e * 16 + 12);
                for (int i = first; i < first + n && i < count && i >= 0; i++)
                {
                    uint x = BitConverter.ToUInt32(toc, i * 16 + 4);
                    string nm = name(BitConverter.ToUInt16(toc, i * 16));
                    if (x == 0x7FFFFF00) { stack.Push(new KeyValuePair<int, string>(i, it.Value + nm + "/")); continue; }
                    var en = new Entry { Path = it.Value + nm };
                    if ((x & 0x80000000) == 0)
                    {
                        ulong b = BitConverter.ToUInt64(toc, i * 16);
                        en.Stored = (int)((b >> 16) & 0xFFFFFF);
                        en.At = basePos + (long)((b >> 40) & 0xFFFFFF) * 512;
                        en.Size = BitConverter.ToInt32(toc, i * 16 + 8);
                        if (BitConverter.ToUInt32(toc, i * 16 + 12) == 1) continue;          // an encrypted file
                        if (nm.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase))
                        {
                            if (en.Stored == 0 && depth < 4) { long keep = f.Position; List(f, en.At, en.Path + "/", all, depth + 1); f.Position = keep; }
                            continue;
                        }
                    }
                    else
                    {
                        en.Resource = true;
                        en.Stored = toc[i * 16 + 2] | toc[i * 16 + 3] << 8 | toc[i * 16 + 4] << 16;
                        en.At = basePos + (long)((toc[i * 16 + 5] | toc[i * 16 + 6] << 8 | toc[i * 16 + 7] << 16) & 0x7FFFFF) * 512;
                        en.Sys = BitConverter.ToUInt32(toc, i * 16 + 8); en.Gfx = BitConverter.ToUInt32(toc, i * 16 + 12);
                    }
                    all.Add(en);
                }
            }
        }

        static byte[] Take(FileStream f, Entry e)
        {
            int n = e.Stored;
            if (e.Resource && n == 0xFFFFFF)
            {
                var h = new byte[16];
                f.Position = e.At; f.Read(h, 0, 16);
                n = h[7] | h[14] << 8 | h[5] << 16 | h[2] << 24;
            }
            if (!e.Resource && n == 0) n = e.Size;
            if (n <= 0 || n > 0x40000000) throw new Failure("ملف داخل الأرشيف خربان: " + e.Path);
            var b = new byte[n];
            f.Position = e.At;
            int got = 0;
            while (got < n) { int k = f.Read(b, got, n - got); if (k <= 0) break; got += k; }
            return b;
        }

        public static CarModel ReadArchive(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var all = new List<Entry>();
                List(f, 0, "", all, 0);
                var models = all.Where(e => e.Resource && e.Path.EndsWith(".yft", StringComparison.OrdinalIgnoreCase)).ToList();
                if (models.Count == 0) throw new Failure("ما لقيت في الأرشيف ملف سيارة (yft)");
                // the detailed model of the biggest car
                Func<Entry, string> stem = e =>
                {
                    string s = Path.GetFileNameWithoutExtension(e.Path).ToLowerInvariant();
                    return s.EndsWith("_hi") ? s.Substring(0, s.Length - 3) : s;
                };
                var pick = models.OrderByDescending(e => e.Stored == 0xFFFFFF ? int.MaxValue : e.Stored).First();
                string car = stem(pick);
                var hi = models.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e.Path).ToLowerInvariant() == car + "_hi");
                if (hi != null) pick = hi;
                var tex = all.FirstOrDefault(e => e.Resource && Path.GetFileName(e.Path).ToLowerInvariant() == car + ".ytd");
                var texFine = all.FirstOrDefault(e => e.Resource && Path.GetFileName(e.Path).ToLowerInvariant() == car + "+hi.ytd");
                byte[] raw = Take(f, pick);
                Rsc ytd = null, fine = null;
                if (tex != null) { try { byte[] t = Take(f, tex); ytd = Rsc.Open(t, tex.Sys, tex.Gfx); } catch (Failure) { } }
                if (texFine != null) { try { byte[] t = Take(f, texFine); fine = Rsc.Open(t, texFine.Sys, texFine.Gfx); } catch (Failure) { } }
                return Read(Rsc.Open(raw, pick.Sys, pick.Gfx), ytd, fine);
            }
        }

        // ---- textures: a plain colour each ---------------------------------------------------------------------------
        // name -> r, g, b (0..1), alpha share of see-through texels
        public static Dictionary<string, double[]> Colours(Rsc r, int dict, Dictionary<string, Func<Pic>> pictures = null)
        {
            var res = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            if (r == null || dict < 0 || !r.Ok(dict, 0x40)) return res;
            int tp = r.Ptr(dict + 0x30), n = r.U16(dict + 0x38);
            if (tp < 0) return res;
            for (int i = 0; i < n && r.Ok(tp + i * 8, 8); i++)
            {
                int t = r.Ptr(tp + i * 8);
                if (t < 0 || !r.Ok(t, 0x80)) continue;
                string name = r.CStr(r.Ptr(t + 0x28));
                int w = r.U16(t + 0x50), h = r.U16(t + 0x52);
                uint fmt = r.U32(t + 0x58);
                int data = r.Ptr(t + 0x70);
                if (name == "" || data < 0 || w == 0 || h == 0) continue;
                double[] c = Colour(r, data, w, h, fmt);
                if (c != null) res[name] = c;
                if (c != null && pictures != null)
                {
                    int pw = w, ph = h, pd = data; uint pf = fmt; Rsc pr = r;
                    pictures[name] = () => Picture(pr, pd, pw, ph, pf);
                }
            }
            return res;
        }

        static double[] Colour(Rsc r, int data, int w, int h, uint fmt)
        {
            double R = 0, G = 0, B = 0, clear = 0; long n = 0;
            int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
            int step = Math.Max(1, bw * bh / 4096);
            if (fmt == 0x31545844 || fmt == 0x33545844 || fmt == 0x35545844)          // DXT1, DXT3, DXT5
            {
                int size = fmt == 0x31545844 ? 8 : 16;
                for (int i = 0; i < bw * bh; i += step)
                {
                    int o = data + i * size;
                    if (!r.Ok(o, size)) break;
                    int c = o + (size - 8);
                    int a = r.U16(c), b = r.U16(c + 2);
                    R += ((a >> 11) & 31) / 31.0 + ((b >> 11) & 31) / 31.0;
                    G += ((a >> 5) & 63) / 63.0 + ((b >> 5) & 63) / 63.0;
                    B += (a & 31) / 31.0 + (b & 31) / 31.0;
                    if (fmt == 0x35545844) clear += 1 - (r.D[o] + r.D[o + 1]) / 510.0;
                    else if (fmt == 0x33545844) { int s = 0; for (int k = 0; k < 8; k++) s += (r.D[o + k] & 15) + (r.D[o + k] >> 4); clear += 1 - s / 240.0; }
                    n += 2;
                }
                if (n == 0) return null;
                return new[] { R / n, G / n, B / n, clear / (n / 2) };
            }
            if (fmt == 21 || fmt == 22 || fmt == 32)                                    // A8R8G8B8, X8R8G8B8, A8B8G8R8
            {
                step = Math.Max(1, w * h / 8192);
                for (int i = 0; i < w * h; i += step)
                {
                    int o = data + i * 4;
                    if (!r.Ok(o, 4)) break;
                    double x = r.D[o] / 255.0, y = r.D[o + 1] / 255.0, z = r.D[o + 2] / 255.0;
                    if (fmt == 32) { R += x; G += y; B += z; } else { B += x; G += y; R += z; }
                    if (fmt != 22) clear += 1 - r.D[o + 3] / 255.0;
                    n++;
                }
                if (n == 0) return null;
                return new[] { R / n, G / n, B / n, clear / n };
            }
            return null;
        }

        // A texture's largest size as pixels (DXT1, DXT3, DXT5 and the plain 32-bit forms), or null.
        public static Pic Picture(Rsc r, int data, int w, int h, uint fmt)
        {
            if (w <= 0 || h <= 0 || w > 8192 || h > 8192) return null;
            var p = new Pic(w, h);
            if (fmt == 21 || fmt == 22 || fmt == 32)
            {
                if (!r.Ok(data, w * h * 4)) return null;
                for (int i = 0; i < w * h; i++)
                {
                    int o = data + i * 4;
                    if (fmt == 32) { p.D[i * 4] = r.D[o]; p.D[i * 4 + 2] = r.D[o + 2]; } else { p.D[i * 4] = r.D[o + 2]; p.D[i * 4 + 2] = r.D[o]; }
                    p.D[i * 4 + 1] = r.D[o + 1];
                    p.D[i * 4 + 3] = fmt == 22 ? (byte)255 : r.D[o + 3];
                }
                return p;
            }
            if (fmt != 0x31545844 && fmt != 0x33545844 && fmt != 0x35545844) return null;
            int size = fmt == 0x31545844 ? 8 : 16, bw = (w + 3) / 4, bh = (h + 3) / 4;
            if (!r.Ok(data, bw * bh * size)) return null;
            var col = new int[16]; var al = new int[8];
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    int o = data + (by * bw + bx) * size, c = o + size - 8;
                    int c0 = r.U16(c), c1 = r.U16(c + 2);
                    uint bits = r.U32(c + 4);
                    for (int k = 0; k < 2; k++)
                    {
                        int v = k == 0 ? c0 : c1, rr = v >> 11, gg = v >> 5 & 63, bb = v & 31;
                        col[k * 4] = rr << 3 | rr >> 2; col[k * 4 + 1] = gg << 2 | gg >> 4; col[k * 4 + 2] = bb << 3 | bb >> 2; col[k * 4 + 3] = 255;
                    }
                    bool four = size == 16 || c0 > c1;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        col[8 + ch] = four ? (2 * col[ch] + col[4 + ch]) / 3 : (col[ch] + col[4 + ch]) / 2;
                        col[12 + ch] = four ? (col[ch] + 2 * col[4 + ch]) / 3 : 0;
                    }
                    col[11] = 255; col[15] = four ? 255 : 0;
                    ulong abits = 0;
                    if (fmt == 0x35545844)
                    {
                        al[0] = r.D[o]; al[1] = r.D[o + 1];
                        for (int k = 2; k < 8; k++)
                            al[k] = al[0] > al[1] ? ((8 - k) * al[0] + (k - 1) * al[1]) / 7 : k < 6 ? ((6 - k) * al[0] + (k - 1) * al[1]) / 5 : k == 6 ? 0 : 255;
                        for (int k = 0; k < 6; k++) abits |= (ulong)r.D[o + 2 + k] << (8 * k);
                    }
                    for (int k = 0; k < 16; k++)
                    {
                        int x = bx * 4 + k % 4, y = by * 4 + k / 4;
                        if (x >= w || y >= h) continue;
                        int pick = (int)(bits >> (2 * k)) & 3, d = (y * w + x) * 4;
                        p.D[d] = (byte)col[pick * 4]; p.D[d + 1] = (byte)col[pick * 4 + 1]; p.D[d + 2] = (byte)col[pick * 4 + 2];
                        if (fmt == 0x31545844) p.D[d + 3] = (byte)col[pick * 4 + 3];
                        else if (fmt == 0x33545844) p.D[d + 3] = (byte)(((r.D[o + k / 2] >> (k % 2 * 4)) & 15) * 17);
                        else p.D[d + 3] = (byte)al[(int)(abits >> (3 * k)) & 7];
                    }
                }
            return p;
        }

        // ---- the model -----------------------------------------------------------------------------------------------
        static readonly int[] CompSize = { 0, 4, 4, 8, 0, 8, 12, 16, 4, 4, 4, 0, 0, 0, 0, 0 };

        public static CarModel Read(Rsc r, Rsc ytd, Rsc fine = null)
        {
            int dr = 0;
            if (r.Version != 165)                                   // a fragment: its drawable
            {
                dr = r.Ptr(0x30);
                if (dr < 0 || !r.Ok(dr, 0xB0)) throw new Failure("ملف yft ما فيه مجسم");
            }
            var m = new CarModel { Kind = "gta5", FrontKnown = true };
            // bones: names and places
            var names = new List<string>(); var pos = new List<double[]>(); var parents = new List<int>();
            int sk = r.Ptr(dr + 0x18);
            if (sk >= 0 && r.Ok(sk, 0x60))
            {
                int nb = r.U16(sk + 0x5E), bp = r.Ptr(sk + 0x20);
                var rot = new List<double[]>();
                for (int i = 0; i < nb && bp >= 0 && r.Ok(bp + i * 0x50, 0x50); i++)
                {
                    int b = bp + i * 0x50;
                    double[] q = { r.F32(b), r.F32(b + 4), r.F32(b + 8), r.F32(b + 12) };
                    double[] t = { r.F32(b + 0x10), r.F32(b + 0x14), r.F32(b + 0x18) };
                    int parent = r.I16(b + 0x32);
                    names.Add(r.CStr(r.Ptr(b + 0x38)).ToLowerInvariant());
                    parents.Add(parent);
                    if (parent >= 0 && parent < i)
                    {
                        double[] rt = QRot(rot[parent], t), pp = pos[parent];
                        pos.Add(new[] { pp[0] + rt[0], pp[1] + rt[1], pp[2] + rt[2] });
                        rot.Add(QMul(rot[parent], q));
                    }
                    else { pos.Add(t); rot.Add(q); }
                }
                boneRot = rot;
            }
            else boneRot = new List<double[]>();
            // shaders: kind and first texture
            var shaders = new List<string[]>();
            int sg = r.Ptr(dr + 0x10);
            var pictures = new Dictionary<string, Func<Pic>>(StringComparer.OrdinalIgnoreCase);
            var colours = ytd != null ? Colours(ytd, 0, pictures) : new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            if (fine != null) foreach (var kv in Colours(fine, 0, pictures)) colours[kv.Key] = kv.Value;       // the finer ones win
            if (sg >= 0 && r.Ok(sg, 0x20))
            {
                int own = r.Ptr(sg + 8);
                if (own >= 0) foreach (var kv in Colours(r, own, pictures)) colours[kv.Key] = kv.Value;
                int sp = r.Ptr(sg + 0x10), sn = r.U16(sg + 0x18);
                for (int i = 0; i < sn && sp >= 0 && r.Ok(sp + i * 8, 8); i++)
                {
                    int s = r.Ptr(sp + i * 8);
                    if (s < 0 || !r.Ok(s, 0x30)) { shaders.Add(new[] { "", "" }); continue; }
                    int pc = r.U8(s + 0x10), pp = r.Ptr(s);
                    string tex = "";
                    for (int k = 0; k < pc && pp >= 0 && r.Ok(pp + k * 16, 16); k++)
                    {
                        if (r.U8(pp + k * 16) != 0) continue;
                        int tp = r.Ptr(pp + k * 16 + 8);
                        if (tp < 0 || !r.Ok(tp, 0x30)) continue;
                        tex = r.CStr(r.Ptr(tp + 0x28));
                        break;
                    }
                    shaders.Add(new[] { Shader(r.U32(s + 8)), tex });
                }
            }
            m.Textures = colours;
            m.Pictures = pictures;
            int lp = -1;
            for (int lod = 0; lod < 4 && lp < 0; lod++) lp = r.Ptr(dr + 0x50 + lod * 8);
            if (lp < 0) throw new Failure("ملف قراند 5 ما فيه مجسم");
            int mp = r.Ptr(lp), mn = r.U16(lp + 8);
            var wheelZ = new Dictionary<string, double[]>();
            for (int i = 0; i < mn && mp >= 0 && r.Ok(mp + i * 8, 8); i++)
            {
                int mo = r.Ptr(mp + i * 8);
                if (mo < 0 || !r.Ok(mo, 0x30)) continue;
                int gp = r.Ptr(mo + 8), gn = r.U16(mo + 0x10), shm = r.Ptr(mo + 0x20);
                uint bind = r.U32(mo + 0x28);
                bool skin = ((bind >> 8) & 0xFF) != 0;
                int modelBone = (int)(bind >> 24);
                for (int k = 0; k < gn && gp >= 0 && r.Ok(gp + k * 8, 8); k++)
                {
                    int g = r.Ptr(gp + k * 8);
                    if (g < 0 || !r.Ok(g, 0x80)) continue;
                    int vb = r.Ptr(g + 0x18), ib = r.Ptr(g + 0x38);
                    if (vb < 0 || ib < 0 || !r.Ok(vb, 0x38) || !r.Ok(ib, 0x18)) continue;
                    int stride = r.U16(vb + 8), vc = (int)r.U32(vb + 0x18), vd = r.Ptr(vb + 0x10), decl = r.Ptr(vb + 0x30);
                    if (vd < 0) vd = r.Ptr(vb + 0x20);
                    int ic = (int)r.U32(ib + 8), ip = r.Ptr(ib + 0x10);
                    if (vd < 0 || ip < 0 || decl < 0 || stride <= 0 || vc <= 0 || ic < 3 || !r.Ok(vd, vc * stride) || !r.Ok(ip, ic * 2)) continue;
                    uint fl = r.U32(decl); ulong types = r.U64(decl + 8);
                    var off = new int[16]; var type = new int[16];
                    int o = 0;
                    for (int b = 0; b < 16; b++)
                    {
                        off[b] = -1;
                        if ((fl >> b & 1) == 0) continue;
                        type[b] = (int)((types >> (b * 4)) & 0xF);
                        off[b] = o; o += CompSize[type[b]];
                    }
                    if (o != stride || off[0] < 0 || type[0] != 6) continue;
                    int[] ids = null;
                    int idp = r.Ptr(g + 0x68), idn = r.U16(g + 0x72);
                    if (idp >= 0 && idn > 0 && r.Ok(idp, idn * 2)) { ids = new int[idn]; for (int q = 0; q < idn; q++) ids[q] = r.U16(idp + q * 2); }
                    string[] sh = shm >= 0 && r.Ok(shm + k * 2, 2) && r.U16(shm + k * 2) < shaders.Count ? shaders[r.U16(shm + k * 2)] : new[] { "", "" };
                    // bone of every vertex
                    var vbone = new int[vc];
                    bool hasIdx = skin && off[2] >= 0 && (type[2] == 9 || type[2] == 8);
                    for (int v = 0; v < vc; v++)
                    {
                        int bi = modelBone;
                        if (hasIdx)
                        {
                            bi = r.D[vd + v * stride + off[2] + (type[2] == 9 ? 2 : 0)];
                            if (ids != null) bi = bi < ids.Length ? ids[bi] : 0;
                        }
                        vbone[v] = bi < names.Count ? bi : -1;
                    }
                    bool nrm = off[3] >= 0 && type[3] == 6;
                    // the first texture coordinates: two floats, or two halves
                    bool uvs = off[6] >= 0 && (type[6] == 5 || type[6] == 1 || type[6] == 3 || type[6] == 6 || type[6] == 7);
                    // triangles by the bone of their first vertex
                    var groups = new Dictionary<int, List<int>>();
                    for (int t = 0; t + 2 < ic; t += 3)
                    {
                        int a = r.U16(ip + t * 2), b = r.U16(ip + t * 2 + 2), c = r.U16(ip + t * 2 + 4);
                        if (a >= vc || b >= vc || c >= vc || a == b || b == c || a == c) continue;
                        List<int> l;
                        if (!groups.TryGetValue(vbone[a], out l)) groups[vbone[a]] = l = new List<int>();
                        l.Add(a); l.Add(b); l.Add(c);
                    }
                    foreach (var kv in groups)
                    {
                        var map = new Dictionary<int, int>();
                        var P = new List<double>(); var N = new List<double>(); var UV = new List<double>();
                        var T = new int[kv.Value.Count];
                        bool local = !skin && kv.Key > 0 && kv.Key < boneRot.Count;                   // a model hung on a bone: its points are the bone's own
                        for (int q = 0; q < T.Length; q++)
                        {
                            int v = kv.Value[q], at;
                            if (!map.TryGetValue(v, out at))
                            {
                                at = map.Count; map[v] = at;
                                int vo = vd + v * stride;
                                double[] p = { r.F32(vo), r.F32(vo + 4), r.F32(vo + 8) };
                                double[] nn = nrm ? new double[] { r.F32(vo + off[3]), r.F32(vo + off[3] + 4), r.F32(vo + off[3] + 8) } : new double[] { 0, 0, 1 };
                                if (local)
                                {
                                    p = QRot(boneRot[kv.Key], p); nn = QRot(boneRot[kv.Key], nn);
                                    p[0] += pos[kv.Key][0]; p[1] += pos[kv.Key][1]; p[2] += pos[kv.Key][2];
                                }
                                P.AddRange(p); N.AddRange(nn);
                                if (uvs)
                                {
                                    int uo = vo + off[6];
                                    if (type[6] == 1 || type[6] == 3) { UV.Add(Half(r.U16(uo))); UV.Add(Half(r.U16(uo + 2))); }
                                    else { UV.Add(r.F32(uo)); UV.Add(r.F32(uo + 4)); }
                                }
                            }
                            T[q] = at;
                        }
                        string bone = kv.Key >= 0 ? names[kv.Key] : "";
                        var piece = new Piece { Name = bone + "." + sh[0] + "." + sh[1], Material = sh[0], Bone = bone, P = P.ToArray(), N = nrm ? N.ToArray() : null, T = T };
                        piece.Texture = sh[1];
                        if (uvs) piece.UV = UV.ToArray();
                        // what moves with a door, the bonnet or the boot: the bone itself or one above it
                        // (a door's window is its own: the game winds it down by its bone)
                        if (Fitting.Window.IsMatch(bone)) piece.Rigid = "bone:" + bone;
                        else
                        for (int up = kv.Key, hops = 0; up >= 0 && up < names.Count && hops < 8; up = parents[up], hops++)
                            if (MovingBone.IsMatch(names[up])) { piece.Rigid = "bone:" + names[up]; break; }
                        if (piece.N != null) CarModel.Normalise(piece.N);
                        m.Pieces.Add(piece);
                    }
                }
            }
            if (m.Pieces.Count == 0) throw new Failure("ما انقرى من ملف قراند 5 أي مجسم");
            // wheels from the bones
            string[] wn = { "wheel_lf", "wheel_rf", "wheel_lr", "wheel_rr" };
            if (wn.All(names.Contains))
            {
                m.Wheels = wn.Select(n => pos[names.IndexOf(n)]).ToArray();
                double lo = 1e30, hi = -1e30;
                foreach (var p in m.Pieces)
                    if (p.Bone == "wheel_lf" || p.Bone == "wheelmesh_lf")
                        for (int i = 2; i < p.P.Length; i += 3) { lo = Math.Min(lo, p.P[i]); hi = Math.Max(hi, p.P[i]); }
                m.Radius = hi > lo ? (hi - lo) / 2 : 0;
            }
            m.Bones = new Dictionary<string, double[]>();
            for (int i = 0; i < names.Count; i++) m.Bones[names[i]] = (double[])pos[i].Clone();
            var used = new HashSet<string>(m.Pieces.Select(p => p.Bone));
            m.Doors = new[] { "door_dside_f", "door_pside_f", "door_dside_r", "door_pside_r" }.Count(used.Contains);
            return m;
        }

        static List<double[]> boneRot;

        // A 16-bit float.
        static double Half(int h)
        {
            int e = h >> 10 & 31, m = h & 1023;
            double v = e == 0 ? m / 1024.0 * Math.Pow(2, -14) : e == 31 ? 0 : (1 + m / 1024.0) * Math.Pow(2, e - 15);
            return (h & 0x8000) != 0 ? -v : v;
        }
        static readonly System.Text.RegularExpressions.Regex MovingBone = new System.Text.RegularExpressions.Regex(@"^(door_[dp]side_[fr]|bonnet|boot)$");

        static double[] QRot(double[] q, double[] v)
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
    }
}
