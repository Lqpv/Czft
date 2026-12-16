// Rpf9.cs: reader for the game's RPF9 archives (Xbox Series 1.0.2.1).
// Keys and cipher tables are read from the user's own game executable at run time; nothing of the game is stored
// here. Format notes: vicerpf docs/FORMAT.md (MIT, Ethan Aldrich).
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Czft
{
    static class Hashes
    {
        static ulong Rotl(ulong x, int r) { return (x << r) | (x >> (64 - r)); }

        static ulong Fmix(ulong k)
        {
            k ^= k >> 33; k *= 0xff51afd7ed558ccdUL; k ^= k >> 33; k *= 0xc4ceb9fe1a85ec53UL;
            return k ^ (k >> 33);
        }

        // The archives' 64-bit name hash (MurmurHash3 x64 128, the two halves added), of the lower-case name.
        public static ulong Name64(string s)
        {
            byte[] data = Encoding.UTF8.GetBytes(s.ToLowerInvariant());
            const ulong c1 = 0x87c37b91114253d5UL, c2 = 0x4cf5ad432745937fUL;
            ulong h1 = 0, h2 = 0;
            int blocks = data.Length / 16;
            for (int i = 0; i < blocks; i++)
            {
                ulong k1 = BitConverter.ToUInt64(data, i * 16), k2 = BitConverter.ToUInt64(data, i * 16 + 8);
                h1 ^= Rotl(k1 * c1, 31) * c2;
                h1 = (Rotl(h1, 27) + h2) * 5 + 0x52dce729;
                h2 ^= Rotl(k2 * c2, 33) * c1;
                h2 = (Rotl(h2, 31) + h1) * 5 + 0x38495ab5;
            }
            int tail = data.Length - blocks * 16;
            ulong t1 = 0, t2 = 0;
            for (int i = 0; i < tail && i < 8; i++) t1 |= (ulong)data[blocks * 16 + i] << (8 * i);
            for (int i = 8; i < tail; i++) t2 |= (ulong)data[blocks * 16 + i] << (8 * (i - 8));
            if (tail > 8) h2 ^= Rotl(t2 * c2, 33) * c1;
            if (tail > 0) h1 ^= Rotl(t1 * c1, 31) * c2;
            h1 ^= (ulong)data.Length; h2 ^= (ulong)data.Length;
            h1 += h2; h2 += h1;
            h1 = Fmix(h1); h2 = Fmix(h2);
            return h1 + h2;
        }
    }

    class CipherKey
    {
        public uint Magic; public uint[] Rk = new uint[60]; public byte[][] Fin = new byte[16][];
        public CipherKey(byte[] rd, int o)
        {
            Magic = BitConverter.ToUInt32(rd, o);
            for (int i = 0; i < 60; i++) Rk[i] = BitConverter.ToUInt32(rd, o + 4 + i * 4);
            for (int t = 0; t < 16; t++) { Fin[t] = new byte[256]; Buffer.BlockCopy(rd, o + 244 + t * 256, Fin[t], 0, 256); }
        }
    }

    class CipherTables
    {
        public byte[][] Inb = new byte[16][]; public uint[][] T = new uint[16][];
        public CipherTables(byte[] rd, int o)
        {
            for (int i = 0; i < 16; i++)
            {
                Inb[i] = new byte[256]; Buffer.BlockCopy(rd, o + i * 256, Inb[i], 0, 256);
                T[i] = new uint[256]; Buffer.BlockCopy(rd, o + 0x1000 + i * 1024, T[i], 0, 1024);
            }
        }
    }

    static class Cipher
    {
        public const uint MagicDec = 0x4E3B9B8E, MagicEnc = 0x2718CE5D;

        public static void Rounds(byte[] block, int bo, CipherKey key, CipherTables ts, bool dec, byte[] dst)
        {
            var s = new uint[4]; var n = new uint[4];
            for (int w = 0; w < 4; w++)
                s[w] = ((uint)ts.Inb[4 * w][block[bo + 4 * w]] << 24 | (uint)ts.Inb[4 * w + 1][block[bo + 4 * w + 1]] << 16
                      | (uint)ts.Inb[4 * w + 2][block[bo + 4 * w + 2]] << 8 | ts.Inb[4 * w + 3][block[bo + 4 * w + 3]]) ^ key.Rk[w];
            int mul = dec ? 13 : 5, sign = dec ? 3 : 1;
            int k = 4;
            for (int round = 0; round < 13; round++)
            {
                for (int c = 0; c < 4; c++)
                {
                    uint acc = key.Rk[k + c];
                    for (int r = 0; r < 4; r++)
                        acc ^= ts.T[(4 * c + mul * r) % 16][(s[(c + sign * r) % 4] >> (24 - 8 * r)) & 0xFF];
                    n[c] = acc;
                }
                var sw = s; s = n; n = sw;
                k += 4;
            }
            for (int i = 0; i < 16; i++)
            {
                int c = i / 4, r = i % 4;
                dst[i] = key.Fin[i][(s[(c + sign * r) % 4] >> (24 - 8 * r)) & 0xFF];
            }
        }

        // In place, over whole 16-byte blocks of buf[at .. at + len).
        public static void CbcDecrypt(CipherTables ts, CipherKey key, byte[] iv, byte[] buf, int at, int len)
        {
            var prev = (byte[])iv.Clone(); var c = new byte[16]; var p = new byte[16];
            for (int o = at; o + 16 <= at + len; o += 16)
            {
                Buffer.BlockCopy(buf, o, c, 0, 16);
                Rounds(c, 0, key, ts, true, p);
                for (int i = 0; i < 16; i++) buf[o + i] = (byte)(p[i] ^ prev[i]);
                var sw = prev; prev = c; c = sw;
            }
        }

        public static List<int[]> Stripes(int length, long head, long enc, long skip, long tail)
        {
            head = Math.Min(head, length);
            long end = length >= tail ? Math.Max(length - tail, head) : head;
            var res = new List<int[]>();
            if (head > 0) res.Add(new[] { 0, (int)head });
            long pos = head;
            while (enc > 0 && pos < end)
            {
                res.Add(new[] { (int)pos, (int)Math.Min(pos + enc, end) });
                pos += enc + skip;
            }
            if (end < length) res.Add(new[] { (int)end, length });
            return res;
        }

        public static void CtrStripes(CipherTables ts, CipherKey key, byte[] iv, byte[] data, int at, int len, long[] st)
        {
            var ctr = new byte[16]; var ks = new byte[16];
            foreach (var ab in Stripes(len, st[0], st[1], st[2], st[3]))
            {
                int pos = ab[0];
                while (pos < ab[1])
                {
                    // the counter: the IV as one big-endian number, plus the block number
                    ulong add = (ulong)(pos / 16);
                    Buffer.BlockCopy(iv, 0, ctr, 0, 16);
                    for (int i = 15; i >= 0 && add != 0; i--) { add += ctr[i]; ctr[i] = (byte)add; add >>= 8; }
                    Rounds(ctr, 0, key, ts, false, ks);
                    int end = Math.Min(ab[1], (pos / 16 + 1) * 16);
                    for (int p = pos; p < end; p++) data[at + p] ^= ks[p % 16];
                    pos = end;
                }
            }
        }
    }

    // The game executable's read-only data: where the keys and the cipher tables are (found once, then kept in a file).
    class GameExe
    {
        const int BlobLen = 4340;
        public byte[] Rd; public ulong Va;
        readonly string cache;
        Dictionary<string, object> info;
        readonly Dictionary<uint, CipherKey> keys = new Dictionary<uint, CipherKey>();
        List<int> sets = new List<int>();
        CipherTables dec, enc;
        readonly Dictionary<int, byte[]> ivs = new Dictionary<int, byte[]>();
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public GameExe(string path, string cacheFile)
        {
            cache = cacheFile;
            long size = new FileInfo(path).Length;
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var head = new byte[0x1000];
                f.Read(head, 0, head.Length);
                int pe = BitConverter.ToInt32(head, 0x3C);
                int nsec = BitConverter.ToUInt16(head, pe + 6), opt = BitConverter.ToUInt16(head, pe + 20);
                ulong imageBase = BitConverter.ToUInt64(head, pe + 24 + 24);
                bool found = false;
                for (int i = 0; i < nsec; i++)
                {
                    int s = pe + 24 + opt + i * 40;
                    if (Encoding.ASCII.GetString(head, s, 6) != ".rdata") continue;
                    uint va = BitConverter.ToUInt32(head, s + 12), rsize = BitConverter.ToUInt32(head, s + 16), raw = BitConverter.ToUInt32(head, s + 20);
                    Rd = new byte[rsize];
                    f.Position = raw;
                    int got = 0;
                    while (got < Rd.Length) { int n = f.Read(Rd, got, Rd.Length - got); if (n <= 0) break; got += n; }
                    Va = imageBase + va;
                    found = true;
                    break;
                }
                if (!found) throw new Failure("ملف اللعبة game_scarlett_master.exe مو المتوقع (ما فيه .rdata)");
            }
            info = null;
            try
            {
                if (cache != null && File.Exists(cache))
                {
                    info = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(cache));
                    if (!info.ContainsKey("size") || Convert.ToInt64(info["size"]) != size) info = null;
                }
            }
            catch { info = null; }
            if (info == null)
            {
                info = Scan();
                info["size"] = size;
                Save();
            }
            foreach (var kv in (Dictionary<string, object>)info["keys"]) keys[uint.Parse(kv.Key)] = new CipherKey(Rd, Convert.ToInt32(kv.Value));
            sets = ((IEnumerable)info["sets"]).Cast<object>().Select(Convert.ToInt32).ToList();
            if (info.ContainsKey("dec")) dec = new CipherTables(Rd, Convert.ToInt32(info["dec"]));
            if (info.ContainsKey("enc")) enc = new CipherTables(Rd, Convert.ToInt32(info["enc"]));
            if (info.ContainsKey("ivs"))
                foreach (var kv in (Dictionary<string, object>)info["ivs"]) ivs[int.Parse(kv.Key)] = Hex((string)kv.Value);
        }

        static byte[] Hex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }

        void Save()
        {
            if (cache == null) return;
            try { Directory.CreateDirectory(Path.GetDirectoryName(cache)); File.WriteAllText(cache, Json.Serialize(info)); } catch { }
        }

        static int Find(byte[] hay, byte[] needle, int from)
        {
            int last = hay.Length - needle.Length;
            byte b0 = needle[0];
            for (int i = from; i <= last; i++)
            {
                if (hay[i] != b0) continue;
                int k = 1;
                while (k < needle.Length && hay[i + k] == needle[k]) k++;
                if (k == needle.Length) return i;
            }
            return -1;
        }

        Dictionary<string, object> Scan()
        {
            var found = new Dictionary<string, object>();
            foreach (uint magic in new[] { Cipher.MagicDec, Cipher.MagicEnc })
            {
                byte[] pat = BitConverter.GetBytes(magic);
                int o = Find(Rd, pat, 0);
                while (o >= 0)
                {
                    // a key record { tag, blob va, length } points here
                    var rec = new byte[16];
                    Buffer.BlockCopy(BitConverter.GetBytes(Va + (ulong)o), 0, rec, 0, 8);
                    Buffer.BlockCopy(BitConverter.GetBytes((ulong)BlobLen), 0, rec, 8, 8);
                    int r = Find(Rd, rec, 0);
                    while (r >= 0)
                    {
                        if (r >= 8 && r % 8 == 0)
                        {
                            ulong tag = BitConverter.ToUInt64(Rd, r - 8);
                            if ((tag & 0xFFFFFF) == 0 && ((tag >> 24) & 0xFF) == 2) found[(tag >> 32).ToString()] = o;
                        }
                        r = Find(Rd, rec, r + 1);
                    }
                    o = Find(Rd, pat, o + 1);
                }
            }
            if (!found.ContainsKey(0x10000001.ToString())) throw new Failure("ما لقيت مفاتيح الأرشيف في ملف اللعبة: تأكد إنها نسخة Xbox 1.0.2.1");
            var list = new List<object>();
            int at = 0, n = Rd.Length;
            var seen = new bool[256];
            while (at + 0x1000 + 16 * 1024 <= n)
            {
                bool all = true;
                for (int row = 0; row < 16 && all; row++)
                {
                    Array.Clear(seen, 0, 256);
                    for (int i = 0; i < 256; i++)
                    {
                        byte b = Rd[at + row * 256 + i];
                        if (seen[b]) { all = false; break; }
                        seen[b] = true;
                    }
                }
                if (all) { list.Add(at); at += 0x1000; } else at += 16;
            }
            var res = new Dictionary<string, object>();
            res["keys"] = found; res["sets"] = list;
            return res;
        }

        public CipherKey Key(uint id, uint magic)
        {
            CipherKey k;
            if (!keys.TryGetValue(id, out k) || k.Magic != magic) throw new Failure("مفتاح الأرشيف " + id.ToString("X8") + " مو موجود في ملف اللعبة");
            return k;
        }

        public CipherTables Dec() { return dec; }

        public byte[] TocIv(int type, CipherKey key, byte[] c0)
        {
            byte[] iv;
            if (ivs.TryGetValue(type, out iv)) return iv;
            var cands = info.ContainsKey("dec") ? new List<int> { Convert.ToInt32(info["dec"]) } : sets;
            var d = new byte[16]; var zero = new byte[16];
            foreach (int o in cands)
            {
                var ts = new CipherTables(Rd, o);
                Buffer.BlockCopy(c0, 0, d, 0, 16);
                Cipher.CbcDecrypt(ts, key, zero, d, 0, 16);
                for (int q = 0; q + 16 <= Rd.Length - 16; q += 16)
                {
                    // the plain first block: two small ids, zeros, a small offset
                    if ((d[2] ^ Rd[q + 2]) != 0 || (d[3] ^ Rd[q + 3]) != 0 || (d[4] ^ Rd[q + 4]) != 0 || (d[5] ^ Rd[q + 5]) != 0
                        || (d[6] ^ Rd[q + 6]) != 0 || (d[7] ^ Rd[q + 7]) != 0 || (d[10] ^ Rd[q + 10]) != 0 || (d[11] ^ Rd[q + 11]) != 0) continue;
                    int id0 = (d[0] ^ Rd[q]) | (d[1] ^ Rd[q + 1]) << 8, id1 = (d[8] ^ Rd[q + 8]) | (d[9] ^ Rd[q + 9]) << 8;
                    uint off1 = (uint)((d[12] ^ Rd[q + 12]) | (d[13] ^ Rd[q + 13]) << 8 | (d[14] ^ Rd[q + 14]) << 16 | (d[15] ^ Rd[q + 15]) << 24);
                    if (id0 >= 1 && id0 <= 32 && id1 >= 1 && id1 <= 32 && off1 > 0 && off1 < 0x1000 && off1 % 8 == 0)
                    {
                        info["dec"] = o; dec = ts;
                        iv = new byte[16]; Buffer.BlockCopy(Rd, q, iv, 0, 16);
                        ivs[type] = iv;
                        Dictionary<string, object> m = info.ContainsKey("ivs") ? (Dictionary<string, object>)info["ivs"] : new Dictionary<string, object>();
                        m[type.ToString()] = BitConverter.ToString(iv).Replace("-", "").ToLowerInvariant();
                        info["ivs"] = m;
                        Save();
                        return iv;
                    }
                }
            }
            throw new Failure("ما انفتح فهرس أرشيف اللعبة (نوع التشفير " + type + ")");
        }

        public CipherTables Enc(Func<CipherTables, bool> probe)
        {
            if (enc == null && probe != null)
                foreach (int o in sets)
                {
                    var ts = new CipherTables(Rd, o);
                    if (!probe(ts)) continue;
                    enc = ts; info["enc"] = o; Save();
                    break;
                }
            return enc;
        }
    }

    class RpfEntry
    {
        public ulong Name; public long Offset, Stored, Size; public int Virt, Fmt; public int? Type;
        public byte[] Rsc;                     // the 20-byte location record of a resource
        public uint CipherKey; public byte[] CipherIv; public long[] CipherStripes;
        public List<long[]> Chunks = new List<long[]>();       // stored, pad, size, codec
    }

    class Rpf9
    {
        const ulong ColCipher = 0x286030A358A789FBUL, ColLoc = 0x33F70DFAF2C50989UL, ColLocRsc = 0xBA180AFB232D1B4BUL,
                    ColLocAlt = 0x4EAA16DD829995BCUL, ColName = 0x73BCB72DCE74F11FUL, ColChunks = 0xE0C12D7A5D4884C5UL;

        readonly GameExe exe; readonly FileStream file; readonly long basePos;
        public readonly List<RpfEntry> Entries = new List<RpfEntry>();
        readonly Dictionary<ulong, RpfEntry> byName = new Dictionary<ulong, RpfEntry>();
        int tocEnd, ndir, blen, ncol, ntr, count, w, crypt, dlen;

        public Rpf9(GameExe exe, FileStream file, long basePos)
        {
            this.exe = exe; this.file = file; this.basePos = basePos;
            byte[] h = ReadAt(basePos, 0x40);
            if (h[0] != '9' || h[1] != 'F' || h[2] != 'P' || h[3] != 'R') throw new Failure("ملف اللعبة مو أرشيف RPF9");
            int size = BitConverter.ToInt32(h, 4);
            tocEnd = BitConverter.ToInt32(h, 8);
            ndir = BitConverter.ToUInt16(h, 0x1A);
            blen = BitConverter.ToInt32(h, 0x1C);
            ncol = BitConverter.ToUInt16(h, 0x20); ntr = BitConverter.ToUInt16(h, 0x22);
            count = BitConverter.ToInt32(h, 0x24);
            w = h[0x2C]; crypt = h[0x2E];
            dlen = BitConverter.ToInt32(h, 0x30);
            byte[] buf = ReadAt(basePos, size);
            Decrypt(buf);
            Parse(buf);
        }

        byte[] ReadAt(long at, long n)
        {
            if (n < 0 || n > int.MaxValue - 64 || at + n > file.Length) throw new Failure("ملف اللعبة ناقص أو خربان (الأرشيف أقصر من المكتوب)");
            var b = new byte[n];
            lock (file)
            {
                file.Position = at;
                int got = 0;
                while (got < n) { int k = file.Read(b, got, (int)n - got); if (k <= 0) break; got += k; }
            }
            return b;
        }

        static int Align(int x, int a) { return (x + a - 1) / a * a; }

        void Decrypt(byte[] buf)
        {
            if (crypt == 0) return;
            int type = crypt >> 1;
            uint kid = type == 4 ? 0x10000001u : type == 1 ? 1u : 0;
            if (kid == 0) throw new Failure("نوع تشفير الأرشيف ما أعرفه");
            var k = exe.Key(kid, Cipher.MagicDec);
            var c0 = new byte[16]; Buffer.BlockCopy(buf, 0x40, c0, 0, 16);
            byte[] iv = exe.TocIv(type, k, c0);
            int aEnd = 0x40 + Align(ndir * 8, 16);
            int abEnd = aEnd + blen - dlen;
            Cipher.CbcDecrypt(exe.Dec(), k, iv, buf, 0x40, abEnd - 0x40);
            for (int i = 0; i < ndir; i++)
            {
                if (BitConverter.ToUInt16(buf, 0x40 + i * 8) != 1) continue;
                int at = aEnd + BitConverter.ToInt32(buf, 0x40 + i * 8 + 4);
                uint kid2 = BitConverter.ToUInt32(buf, at);
                var iv2 = new byte[16]; Buffer.BlockCopy(buf, at + 6, iv2, 0, 16);
                var k2 = exe.Key(kid2, Cipher.MagicDec);
                Cipher.CbcDecrypt(exe.Dec(), k2, iv2, buf, abEnd, tocEnd - abEnd);
                Cipher.CbcDecrypt(exe.Dec(), k2, iv2, buf, tocEnd, buf.Length - tocEnd);
                break;
            }
        }

        static long[] ChunkDesc(ulong d, int fmt)
        {
            ulong lo = d & 0xFFFFFFFF, hi = d >> 32, top = d >> 56;
            if (fmt == 2)
            {
                long pad = (long)((hi >> 26) & 0xF), total = (long)((d >> 28) & 0xFFFFFF0);
                return new[] { total - pad, pad, (long)((lo & 0xFFFFFF) << 4), (long)(top >> 6) };
            }
            if (fmt == 3)
            {
                long stored = 0x10000 - (long)((d >> 16) & 0xFFFF);
                return new[] { stored, (long)((d >> 16) & 0xF), 0x10000 - (long)(lo & 0xFFFF), (long)((top >> 4) & 3) };
            }
            if (fmt == 4)
            {
                long pad = (long)((hi >> 20) & 0xF), total = (long)((d >> 24) & 0xFFFFFF0);
                return new[] { total - pad, pad, (long)(lo & 0xFFFFFFF), (long)(top & 3) };
            }
            throw new Failure("جدول قطع ما أعرفه في الأرشيف (" + fmt + ")");
        }

        void Parse(byte[] buf)
        {
            int desc = Align(0x40 + Align(ndir * 8, 16) + blen, 16);
            int idx = Align(desc + ncol * 24, w);
            int nmain = ncol - ntr;
            int data = Align(idx + nmain * count * w, 8);
            int tidx = Align(tocEnd, w);
            int tdata = Align(tidx + ntr * count * w, 8);
            var colHash = new ulong[ncol]; var colOff = new int[ncol]; var colSize = new int[ncol];
            var pos = new Dictionary<ulong, int>();
            for (int j = 0; j < ncol; j++)
            {
                colHash[j] = BitConverter.ToUInt64(buf, desc + j * 24);
                colOff[j] = BitConverter.ToInt32(buf, desc + j * 24 + 12);
                colSize[j] = BitConverter.ToUInt16(buf, desc + j * 24 + 16);
                pos[colHash[j]] = j;
            }
            long nul = (1L << (8 * w)) - 1;
            Func<int, int, int> value = (e, j) =>
            {
                if (j < 0) return -1;
                int o, vb;
                if (j < nmain) { o = idx + (e * nmain + j) * w; vb = data; }
                else { o = tidx + (e * ntr + (j - nmain)) * w; vb = tdata; }
                long i = w == 1 ? buf[o] : w == 2 ? BitConverter.ToUInt16(buf, o) : BitConverter.ToUInt32(buf, o);
                if (i == nul) return -1;
                return vb + colOff[j] + (int)i * colSize[j];
            };
            Func<ulong, int> col = hsh => { int j; return pos.TryGetValue(hsh, out j) ? j : -1; };
            int jn = col(ColName), jc = col(ColCipher), jk = col(ColChunks), jl = col(ColLoc), jr = col(ColLocRsc), ja = col(ColLocAlt);
            for (int e = 0; e < count; e++)
            {
                var en = new RpfEntry();
                int o = value(e, jr), ty;
                if (o >= 0)
                {
                    uint u0 = BitConverter.ToUInt32(buf, o), u1 = BitConverter.ToUInt32(buf, o + 4), u2 = BitConverter.ToUInt32(buf, o + 8), u3 = BitConverter.ToUInt32(buf, o + 12);
                    en.Virt = (int)(u0 & 0x7FFFFFF0);
                    en.Offset = (long)u3 << 4; en.Stored = (long)u2 << 4; en.Size = (long)(u1 & 0xFFFFFFF0) + en.Virt; ty = buf[o + 0x10];
                    en.Rsc = new byte[20]; Buffer.BlockCopy(buf, o, en.Rsc, 0, 20);
                }
                else if ((o = value(e, jl)) >= 0)
                {
                    ulong q0 = BitConverter.ToUInt64(buf, o), q1 = BitConverter.ToUInt64(buf, o + 8), q2 = BitConverter.ToUInt64(buf, o + 16);
                    en.Offset = (long)(q0 & 0xFFFFFFFFFFUL) << 4; en.Stored = (long)(q1 & 0xFFFFFFFFFFUL) << 4; en.Size = (long)(q2 & 0xFFFFFFFFFFFUL); ty = buf[o + 5];
                }
                else
                {
                    o = value(e, ja);
                    if (o < 0) continue;
                    en.Offset = (long)BitConverter.ToUInt32(buf, o + 4) << 4; en.Stored = (long)BitConverter.ToUInt32(buf, o) << 4;
                    en.Size = (long)(BitConverter.ToUInt64(buf, o + 8) & 0xFFFFFFFFFFFFUL); ty = buf[o + 0xE];
                }
                en.Type = ty == 0xFF ? (int?)null : ty;
                o = value(e, jn);
                en.Name = o >= 0 ? BitConverter.ToUInt64(buf, o) : (ulong)e;
                o = value(e, jc);
                if (o >= 0)
                {
                    en.CipherKey = BitConverter.ToUInt32(buf, o);
                    en.CipherIv = new byte[16]; Buffer.BlockCopy(buf, o + 6, en.CipherIv, 0, 16);
                    en.CipherStripes = new long[4];
                    for (int i = 0; i < 4; i++) en.CipherStripes[i] = (long)BitConverter.ToUInt64(buf, o + 0x18 + i * 8);
                }
                o = value(e, jk);
                if (o >= 0)
                {
                    int rel = BitConverter.ToInt32(buf, o), n = BitConverter.ToUInt16(buf, o + 4);
                    en.Fmt = buf[o + 7];
                    for (int i = 0; i < n; i++) en.Chunks.Add(ChunkDesc(BitConverter.ToUInt64(buf, o + rel + i * 8), en.Fmt));
                }
                Entries.Add(en);
                byName[en.Name] = en;
            }
        }

        public RpfEntry Find(string name)
        {
            RpfEntry e;
            return byName.TryGetValue(Hashes.Name64(name), out e) ? e : null;
        }

        public Rpf9 Nested(RpfEntry e) { return new Rpf9(exe, file, basePos + e.Offset); }

        static byte[] Inflate(byte[] data, int at, int len, long size, bool zlibHead)
        {
            if (zlibHead) { at += 2; len -= 2; }
            var res = new byte[size];
            using (var z = new DeflateStream(new MemoryStream(data, at, len), CompressionMode.Decompress))
            {
                int got = 0;
                while (got < size) { int k = z.Read(res, got, (int)size - got); if (k <= 0) break; got += k; }
                if (got != size) throw new Failure("ملف من الأرشيف انفك بحجم غير المكتوب");
            }
            return res;
        }

        public byte[] Read(RpfEntry e)
        {
            byte[] data = ReadAt(basePos + e.Offset, e.Stored);
            long chunked = 0;
            foreach (var c in e.Chunks) chunked += c[0] + c[1];
            int pos = e.Chunks.Count > 0 ? (int)(data.Length - chunked) : 0;
            if (e.CipherIv != null)
            {
                var key = exe.Key(e.CipherKey, Cipher.MagicEnc);
                Func<CipherTables, bool> probe = ts =>
                {
                    if (e.Chunks.Count == 0 || e.Chunks[0][3] != 3) return false;
                    int n = (int)Math.Min(e.Chunks[0][0], 0x400);
                    var d = new byte[n]; Buffer.BlockCopy(data, pos, d, 0, n);
                    Cipher.CtrStripes(ts, key, e.CipherIv, d, 0, n, new long[] { n, 0, 0, 0 });
                    return d[0] == 0x78 && (d[1] == 0xda || d[1] == 0x9c || d[1] == 0x01 || d[1] == 0x5e);
                };
                var tables = exe.Enc(probe);
                if (tables == null) throw new Failure("جداول تشفير ملفات اللعبة ما انعرفت");
                Cipher.CtrStripes(tables, key, e.CipherIv, data, pos, data.Length - pos, e.CipherStripes);
            }
            if (e.Chunks.Count == 0)
            {
                if (e.Size > e.Stored) return Inflate(data, 0, data.Length, e.Size, false);
                var plain = new byte[e.Size]; Buffer.BlockCopy(data, 0, plain, 0, (int)e.Size);
                return plain;
            }
            var res = new MemoryStream();
            foreach (var c in e.Chunks)
            {
                if (c[3] == 0) res.Write(data, pos, (int)c[2]);
                else if (c[3] == 3) { byte[] d = Inflate(data, pos, (int)c[0], c[2], true); res.Write(d, 0, d.Length); }
                else throw new Failure("ضغط ما أعرفه في ملف من الأرشيف (" + c[3] + ")");
                pos += (int)(c[0] + c[1]);
            }
            return res.ToArray();
        }
    }
}
