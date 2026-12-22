// NewCar.cs: a converted car as a car of its own, beside the game's cars (nothing of the game's is replaced).
//
// The game knows a car by these things, and a new one needs all of them at once:
//   1. its five records (vehicleinfo, lights, hullinfo, handlinginfo, vehicleinfostr), named <car>/<record>. They
//      are the game car's own, with the car's name changed inside: its text, its 64-bit name hash and its 32-bit one.
//      The new name is as long as the game car's, so the text fits where it is. Every named thing inside them
//      gets a name of its own too.
//      The game makes its cars from one record of all cars and a list of their names (both in the records
//      archive), so the car's vehicleinfo and lights are put inside that record (CarRecord.cs) and its name in
//      the list; the other three records are asked of the game by carloader.
//   2. its three model files (<car>, <car>_hi, <car>_mid).
//   3. a row in the asset map of the vehicle archive it belongs to (an entry named like the archive itself):
//      without it the game stops soon after the world loads.
//   4. a row in the handling table (data/vehiclehandling in data.rpf): without it the game stops when the car is
//      spawned.
// The files go to mods\carloader\new (carloader's addon.rs says the layout, and hands them to the game). The
// tables, the list and the one record are written whole, from the game's own each time, with every new car in
// that folder.
//
// The two tables are "PSIN" files: "PSIN", the data's size (big-endian), the root's type and size, then one
// 16-byte line a block { 8 bytes 0xAA, type, size } closed by a 0x70 line; the root; the blocks, each from a
// multiple of 16; then the schema and names (kept as they are); last a "CHKS" block whose third word is the
// file's length (big-endian). A pointer is 64 bits: offset << 20 | block number (1 = the root, n + 2 = block n).
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Czft
{
    class Psin
    {
        public uint RootType; public byte[] Root;
        public readonly List<uint> Types = new List<uint>();
        public readonly List<byte[]> Blocks = new List<byte[]>();
        byte[] head8, closing, rest;

        static uint Be(byte[] d, int at) { return (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]); }
        static void PutBe(byte[] d, int at, uint v) { d[at] = (byte)(v >> 24); d[at + 1] = (byte)(v >> 16); d[at + 2] = (byte)(v >> 8); d[at + 3] = (byte)v; }
        static int Up(int x) { return (x + 15) / 16 * 16; }

        public Psin(byte[] d)
        {
            if (d.Length < 0x40 || d[0] != 'P' || d[1] != 'S' || d[2] != 'I' || d[3] != 'N') throw new Failure("ملف من ملفات اللعبة مو بالصيغة المعروفة (PSIN)");
            int psin = (int)Be(d, 4);
            RootType = BitConverter.ToUInt32(d, 8);
            int rootSize = BitConverter.ToInt32(d, 12);
            var sizes = new List<int>();
            int o = 0x10;
            while (o + 16 <= d.Length && Enumerable.Range(o, 8).All(i => d[i] == 0xAA))
            {
                Types.Add(BitConverter.ToUInt32(d, o + 8)); sizes.Add(BitConverter.ToInt32(d, o + 12)); o += 16;
            }
            if (Types.Count == 0 || Types[Types.Count - 1] != 0x70707070) throw new Failure("ملف من ملفات اللعبة مو بالصيغة المعروفة (PSIN: القائمة)");
            Types.RemoveAt(Types.Count - 1); sizes.RemoveAt(sizes.Count - 1);
            head8 = Part(d, 0, 8); closing = Part(d, o - 16, 16);
            Root = Part(d, o, rootSize);
            int p = o + rootSize;
            foreach (int size in sizes) { p = Up(p); Blocks.Add(Part(d, p, size)); p += size; }
            if (Up(p) != psin) throw new Failure("ملف من ملفات اللعبة مو بالصيغة المعروفة (PSIN: الحجم)");
            rest = Part(d, psin, d.Length - psin);
            if (rest.Length < 20 || Encoding.ASCII.GetString(rest, rest.Length - 20, 4) != "CHKS") throw new Failure("ملف من ملفات اللعبة مو بالصيغة المعروفة (PSIN: النهاية)");
        }

        static byte[] Part(byte[] d, int at, int n)
        {
            if (at < 0 || n < 0 || at + n > d.Length) throw new Failure("ملف من ملفات اللعبة مو بالصيغة المعروفة (PSIN: ناقص)");
            var r = new byte[n]; Buffer.BlockCopy(d, at, r, 0, n); return r;
        }

        public byte[] Build()
        {
            var m = new MemoryStream();
            m.Write(head8, 0, 8);
            m.Write(BitConverter.GetBytes(RootType), 0, 4); m.Write(BitConverter.GetBytes(Root.Length), 0, 4);
            for (int i = 0; i < Blocks.Count; i++)
            {
                for (int k = 0; k < 8; k++) m.WriteByte(0xAA);
                m.Write(BitConverter.GetBytes(Types[i]), 0, 4); m.Write(BitConverter.GetBytes(Blocks[i].Length), 0, 4);
            }
            m.Write(closing, 0, 16);
            m.Write(Root, 0, Root.Length);
            foreach (byte[] b in Blocks) { while (m.Length % 16 != 0) m.WriteByte(0); m.Write(b, 0, b.Length); }
            while (m.Length % 16 != 0) m.WriteByte(0);
            int psin = (int)m.Length;
            m.Write(rest, 0, rest.Length);
            byte[] res = m.ToArray();
            PutBe(res, 4, (uint)psin);
            PutBe(res, res.Length - 12, (uint)res.Length);
            return res;
        }

        public int Block(uint type)
        {
            int i = Types.IndexOf(type);
            if (i < 0 || Types.LastIndexOf(type) != i) throw new Failure("ملف من ملفات اللعبة مو مثل المعروف (PSIN: جزء " + type.ToString("x8") + ")");
            return i;
        }

        public static ulong Ptr(int block, int offset) { return (ulong)offset << 20 | (uint)block; }
        public static int BlockOf(ulong p) { return (int)(p & 0xFFFFF); }
        public static int OffsetOf(ulong p) { return (int)(p >> 20); }

        public byte[] Grow(int block, byte[] more)
        {
            byte[] b = block < 0 ? Root : Blocks[block];
            var r = new byte[b.Length + more.Length];
            Buffer.BlockCopy(b, 0, r, 0, b.Length); Buffer.BlockCopy(more, 0, r, b.Length, more.Length);
            if (block < 0) Root = r; else Blocks[block] = r;
            return r;
        }

        static void Check(bool ok, string what) { if (!ok) throw new Failure("ملف من ملفات اللعبة مو مثل المعروف (" + what + ")"); }
        static byte[] Words(params ulong[] v) { var r = new byte[v.Length * 8]; for (int i = 0; i < v.Length; i++) Buffer.BlockCopy(BitConverter.GetBytes(v[i]), 0, r, i * 8, 8); return r; }

        // A vehicle archive's asset map: rows of its own for the new car (the car, its model, its detail levels and
        // their names), copied from the game car's with the names changed; the rest stays shared with it.
        // `names`: the game car's file name hashes -> the new car's.
        // A car's glowing lamp strips: 16-byte rows (x, y, z, how far along the strip) the game draws by itself, in the
        // block of type 0x34; the car's model row has their count (twice) at +0x70 and their place at +0x78.
        public byte[] Leds(ulong car)
        {
            int bm = Block(0x35113883), bv = Block(0x34);
            byte[] models = Blocks[bm], rows = Blocks[bv];
            for (int i = 0; i + 0xb0 <= models.Length; i += 0xb0)
            {
                if (BitConverter.ToUInt64(models, i + 8) != car) continue;
                int n = BitConverter.ToInt32(models, i + 0x70);
                ulong p = BitConverter.ToUInt64(models, i + 0x78);
                if (n <= 0 || BlockOf(p) != bv + 2 || OffsetOf(p) + n * 16 > rows.Length) return new byte[0];
                return Part(rows, OffsetOf(p), n * 16);
            }
            return new byte[0];
        }

        public void AddCar(Dictionary<ulong, ulong> names, ulong donor, byte[] leds = null)
        {
            int bm = Block(0x35113883), bl = Block(0xa73568b2), bk = Block(0x4f), bp = Block(7), bt = Block(0x70a06c31);
            byte[] models = Blocks[bm], lods = Blocks[bl], keys = Blocks[bk];
            var car = Enumerable.Range(0, Root.Length / 0x38).Select(i => i * 0x38).Where(i => BitConverter.ToUInt64(Root, i + 8) == donor).ToList();
            var mod = Enumerable.Range(0, models.Length / 0xb0).Select(i => i * 0xb0).Where(i => BitConverter.ToUInt64(models, i + 8) == donor).ToList();
            Check(car.Count == 1 && mod.Count == 1, "خريطة الباقة: صف السيارة");
            ulong p = BitConverter.ToUInt64(models, mod[0] + 0x18);
            Check(BitConverter.ToUInt32(models, mod[0] + 0x10) == 1 && BlockOf(p) == bl + 2 && OffsetOf(p) + 0x18 <= lods.Length, "خريطة الباقة: مستويات التفاصيل");
            int lod = OffsetOf(p);
            int n = BitConverter.ToInt32(lods, lod + 8);
            p = BitConverter.ToUInt64(lods, lod + 0x10);
            Check(n > 0 && n < 16 && BlockOf(p) == bk + 2 && OffsetOf(p) + n * 8 <= keys.Length, "خريطة الباقة: أسماء الملفات");
            var old = Enumerable.Range(0, n).Select(i => BitConverter.ToUInt64(keys, OffsetOf(p) + i * 8)).ToArray();
            Check(old.All(names.ContainsKey) && old.Distinct().Count() == names.Count, "خريطة الباقة: ملفات السيارة");

            int newKeys = keys.Length; Grow(bk, Words(old.Select(k => names[k]).ToArray()));
            int newLod = lods.Length;
            var row = Part(lods, lod, 0x18); Buffer.BlockCopy(BitConverter.GetBytes(Ptr(bk + 2, newKeys)), 0, row, 0x10, 8); Grow(bl, row);
            int newMod = models.Length;
            row = Part(models, mod[0], 0xb0);
            Buffer.BlockCopy(BitConverter.GetBytes(names[donor]), 0, row, 8, 8); Buffer.BlockCopy(BitConverter.GetBytes(Ptr(bl + 2, newLod)), 0, row, 0x18, 8);
            // The row's list of points (count twice at +0x70, pointer at +0x78) is the game car's glowing lamp strips,
            // which the game draws by itself on whatever model the row names: the new car gets none of them, or
            // its own, the game car's strips set on the model's lamps (Lamps.Strips).
            Array.Clear(row, 0x70, 16);
            if (leds != null && leds.Length >= 16 && Types.IndexOf(0x34) >= 0)
            {
                int bv = Block(0x34), at = Blocks[bv].Length;
                Check(at % 16 == 0, "خريطة الباقة: نقاط الأنوار");
                Grow(bv, leds);
                Buffer.BlockCopy(BitConverter.GetBytes(leds.Length / 16), 0, row, 0x70, 4); Buffer.BlockCopy(BitConverter.GetBytes(leds.Length / 16), 0, row, 0x74, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(Ptr(bv + 2, at)), 0, row, 0x78, 8);
            }
            Grow(bm, row);
            int newCar = Root.Length;
            row = Part(Root, car[0], 0x38); Buffer.BlockCopy(BitConverter.GetBytes(names[donor]), 0, row, 8, 8); Grow(-1, row);
            // the list of every row there is, and how many
            byte[] top = Blocks[bt];
            int count = BitConverter.ToInt32(top, 0x28);
            Check(top.Length >= 0x38 && BitConverter.ToInt32(top, 0x2c) == count && BitConverter.ToUInt64(top, 0x30) == Ptr(bp + 2, 0) && count * 8 == Blocks[bp].Length, "خريطة الباقة: القائمة");
            Grow(bp, Words(Ptr(1, newCar), Ptr(bm + 2, newMod)));
            Buffer.BlockCopy(BitConverter.GetBytes(count + 2), 0, top, 0x28, 4); Buffer.BlockCopy(BitConverter.GetBytes(count + 2), 0, top, 0x2c, 4);
        }

        // The handling table: a row of its own for the new car's short name, sharing the game car's parts. The
        // list of rows is at the start of its block and cannot grow there, so it is written anew at the block's end.
        public void AddHandling(uint donor, uint name)
        {
            int br = Block(0x90779a14), bp = Block(7), bt = Block(0xc182020b);
            byte[] rows = Blocks[br], top = Blocks[bt];
            var at = Enumerable.Range(0, rows.Length / 0x48).Select(i => i * 0x48).Where(i => BitConverter.ToUInt32(rows, i + 8) == donor).ToList();
            Check(at.Count == 1, "جدول القيادة: صف السيارة");
            Check(!Enumerable.Range(0, rows.Length / 0x48).Any(i => BitConverter.ToUInt32(rows, i * 0x48 + 8) == name), "جدول القيادة: الاسم موجود");
            ulong p = BitConverter.ToUInt64(top, 0);
            int n = BitConverter.ToUInt16(top, 8);
            Check(top.Length >= 12 && BitConverter.ToUInt16(top, 10) == n && n < 0xFFF0 && BlockOf(p) == bp + 2 && OffsetOf(p) + n * 8 <= Blocks[bp].Length, "جدول القيادة: القائمة");
            byte[] list = Part(Blocks[bp], OffsetOf(p), n * 8);
            Check(Enumerable.Range(0, n).All(i => BlockOf(BitConverter.ToUInt64(list, i * 8)) == br + 2), "جدول القيادة: صفوف القائمة");
            var row = Part(rows, at[0], 0x48); Buffer.BlockCopy(BitConverter.GetBytes(name), 0, row, 8, 4);
            int newRow = rows.Length; Grow(br, row);
            if (Blocks[bp].Length % 8 != 0) Grow(bp, new byte[8 - Blocks[bp].Length % 8]);
            int newList = Blocks[bp].Length;
            Grow(bp, list); Grow(bp, Words(Ptr(br + 2, newRow)));
            Buffer.BlockCopy(BitConverter.GetBytes(Ptr(bp + 2, newList)), 0, top, 0, 8);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)(n + 1)), 0, top, 8, 2); Buffer.BlockCopy(BitConverter.GetBytes((ushort)(n + 1)), 0, top, 10, 2);
        }

        public bool HasHandling(uint name)
        {
            byte[] rows = Blocks[Block(0x90779a14)];
            return Enumerable.Range(0, rows.Length / 0x48).Any(i => BitConverter.ToUInt32(rows, i * 0x48 + 8) == name);
        }
    }

    class NewCarInfo { public string Name, Donor, Group, Title, Dir; public long Size; public Dictionary<string, string> Made = new Dictionary<string, string>(); }

    static class NewCars
    {
        public const string Folder = "new";
        public static readonly string[] Records = { "vehicleinfo", "lights", "hullinfo", "handlinginfo", "vehicleinfostr" };
        public static readonly string[] Suffixes = { "", "_hi", "_mid" };
        // The archive of the vehicles' records inside packs.rpf (its name hash).
        const ulong RecordsArchive = 0x323df7ea46ec4c21UL;
        // In it: the game's list of cars, and its one record of all cars.
        const ulong CarList = 0xfbdbcf412c1e487fUL, AllCars = 0x6c515f365f7bdf08UL;

        static bool NameChar(char c) { return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_'; }

        // The name the car gets in the game: what was asked, in the game's letters, made as long as the game car's
        // name (its records hold the name in a place of that length), and not one already there.
        public static string Fit(string wanted, string donor, Func<string, bool> taken)
        {
            var s = new StringBuilder();
            foreach (char c0 in (wanted ?? "").ToLowerInvariant()) { char c = c0 == ' ' || c0 == '-' ? '_' : c0; if (NameChar(c)) s.Append(c); }
            while (s.Length > 0 && !(s[0] >= 'a' && s[0] <= 'z')) s.Remove(0, 1);
            if (s.Length == 0) s.Append("car");
            int len = donor.Length;
            string name = s.Length > len ? s.ToString(0, len) : s.ToString().PadRight(len, '_');
            if (!taken(name)) return name;
            for (int i = 2; i < 1000; i++)
            {
                string d = i.ToString();
                if (d.Length >= len) break;
                string t = name.Substring(0, len - d.Length).TrimEnd('_').PadRight(len - d.Length, '_') + d;
                if (!taken(t)) return t;
            }
            throw new Failure("ما لقيت اسم فاضي للسيارة الجديدة: اختر اسم ثاني");
        }

        static byte[] ReadGame(string game, string dataDir, string archive, Func<Rpf9, Rpf9> inside, Func<Rpf9, RpfEntry> pick, string what)
        {
            Directory.CreateDirectory(Path.Combine(dataDir, "cache"));
            var exe = new GameExe(Path.Combine(game, "game_scarlett_master.exe"), Path.Combine(dataDir, "cache", "exe.json"));
            string file = Path.Combine(game, archive);
            if (!File.Exists(file)) throw new Failure("ما لقيت " + archive + " في مجلد ملفات اللعبة");
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Rpf9 a = inside(new Rpf9(exe, f, 0));
                RpfEntry e = a == null ? null : pick(a);
                if (e == null) throw new Failure("ما لقيت " + what + " في ملفات اللعبة");
                return a.Read(e);
            }
        }

        static byte[] GroupMap(string game, string dataDir, string group)
        {
            return ReadGame(game, dataDir, "levels.rpf", a => { RpfEntry g = a.Find("levels/americas/vehicles/" + group); return g == null ? null : a.Nested(g); },
                v => { RpfEntry e = v.Find(group); return e != null && e.Rsc == null ? e : null; }, "خريطة باقة السيارات " + group);
        }

        static byte[] Handling(string game, string dataDir)
        {
            return ReadGame(game, dataDir, "data.rpf", a => a, a => { RpfEntry e = a.Find("data/vehiclehandling"); return e != null && e.Rsc == null ? e : null; }, "جدول قيادة السيارات");
        }

        // The game car's five records with the car's name changed inside, as loose files in `dir`.
        static void WriteRecords(string game, string dataDir, string donor, string name, string dir)
        {
            if (name.Length != donor.Length) throw new Failure("اسم السيارة الجديدة لازم يكون بطول اسم سيارة اللعبة");
            Directory.CreateDirectory(Path.Combine(dataDir, "cache"));
            var exe = new GameExe(Path.Combine(game, "game_scarlett_master.exe"), Path.Combine(dataDir, "cache", "exe.json"));
            string file = Path.Combine(game, "packs.rpf");
            if (!File.Exists(file)) throw new Failure("ما لقيت packs.rpf في مجلد ملفات اللعبة");
            byte[] oldKey = BitConverter.GetBytes(Hashes.Name64(donor)), newKey = BitConverter.GetBytes(Hashes.Name64(name));
            byte[] oldShort = BitConverter.GetBytes(Gta5.Joaat(donor)), newShort = BitConverter.GetBytes(Gta5.Joaat(name));
            byte[] oldText = Encoding.ASCII.GetBytes(donor), newText = Encoding.ASCII.GetBytes(name);
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var packs = new Rpf9(exe, f, 0);
                RpfEntry ve = packs.Entries.FirstOrDefault(x => x.Name == RecordsArchive);
                if (ve == null) throw new Failure("ما لقيت سجلات السيارات في packs.rpf (نسخة لعبة ثانية؟)");
                Rpf9 v = packs.Nested(ve);
                var data = new List<byte[]>(); var rsc = new List<byte[]>();
                foreach (string record in Records)
                {
                    RpfEntry e = v.Find(donor + "/" + record);
                    if (e == null || e.Rsc == null) throw new Failure("ما لقيت سجل " + record + " لسيارة اللعبة " + donor);
                    byte[] d = v.Read(e);
                    int keys = 0, shorts = 0, texts = 0;
                    for (int i = 0; i + 8 <= d.Length; i++)
                        if (Same(d, i, oldKey)) { Buffer.BlockCopy(newKey, 0, d, i, 8); keys++; i += 7; }
                    for (int i = 0; i + 4 <= d.Length; i += 4)
                        if (Same(d, i, oldShort)) { Buffer.BlockCopy(newShort, 0, d, i, 4); shorts++; }
                    // the name as text: whole (not the tail of a longer word), whatever its capitals
                    for (int i = 0; i + oldText.Length < d.Length; i++)
                    {
                        if (d[i + oldText.Length] != 0 || (i > 0 && NameChar((char)(d[i - 1] | 0x20)) && d[i - 1] != 0)) continue;
                        bool same = true;
                        for (int k = 0; k < oldText.Length && same; k++) same = char.ToLowerInvariant((char)d[i + k]) == (char)oldText[k];
                        if (same) { Buffer.BlockCopy(newText, 0, d, i, newText.Length); texts++; }
                    }
                    if (record == "vehicleinfo" && (texts == 0 || keys == 0 || shorts == 0)) throw new Failure("سجل سيارة اللعبة " + donor + " مو مثل المعروف: ما تنفع كأساس لسيارة جديدة");
                    data.Add(d); rsc.Add(e.Rsc);
                }
                // Every named thing in the car's records gets a name of its own: the game finds things by name, so
                // with the game car's names it would find the game car's, and no two cars share one in the game.
                var main = new CarRecord(data[0]); var lights = new CarRecord(data[1]);
                main.NoBodyParts();   // the game car's bumpers, roofs and the like would sit on top of the new body
                Lamps.MoveLights(main);  // the light of its lamps comes from the model's lamps
                var renamed = new Dictionary<uint, uint>();
                uint car = BitConverter.ToUInt32(newShort, 0);
                foreach (uint h in main.OwnNames(car).Concat(lights.OwnNames(car)))
                    if (!renamed.ContainsKey(h)) renamed[h] = Gta5.Joaat(name + "_" + h.ToString("x8"));
                if (renamed.Count == 0) throw new Failure("سجل سيارة اللعبة " + donor + " مو مثل المعروف (ما فيه أسماء): ما تنفع كأساس لسيارة جديدة");
                for (int r = 0; r < Records.Length; r++)
                {
                    new CarRecord(data[r]).Rename(renamed);
                    Zft.WriteLoose(Path.Combine(dir, Records[r] + ".zmt"), data[r], rsc[r]);
                }
            }
        }

        // A record of the vehicle records archive by its name hash.
        static byte[] Record(string game, string dataDir, ulong name, bool resource, string what)
        {
            return ReadGame(game, dataDir, "packs.rpf", a => { RpfEntry ve = a.Entries.FirstOrDefault(x => x.Name == RecordsArchive); return ve == null ? null : a.Nested(ve); },
                v => { RpfEntry e = v.Entries.FirstOrDefault(x => x.Name == name); return e != null && (e.Rsc != null) == resource ? e : null; }, what);
        }

        // The game's list of cars with a name added: after the last of the cars' names (the list's other parts
        // follow it in the same block, so what points behind it moves on by one), and its short name at the end.
        static void ListCar(Psin list, string name)
        {
            const string what = "قائمة السيارات";
            if (list.Blocks.Count != 5 || list.Root.Length < 0x18 || list.Blocks[3].Length < 0x90 || list.Blocks[0].Length < 0x30) throw new Failure("ملف من ملفات اللعبة مو مثل المعروف (" + what + ")");
            byte[] head = list.Blocks[3];
            int count = BitConverter.ToInt32(head, 0x40);
            ulong p = BitConverter.ToUInt64(head, 0x48);
            int at = Psin.OffsetOf(p) + count * 16;
            if (Psin.BlockOf(p) != 3 || BitConverter.ToInt32(head, 0x44) != count || count <= 0 || at > list.Blocks[1].Length || list.Blocks[1].Length % 16 != 0) throw new Failure("ملف من ملفات اللعبة مو مثل المعروف (" + what + ": الأسماء)");
            var row = new byte[16];
            byte[] text = Encoding.ASCII.GetBytes(name);
            if (text.Length <= 15) { Buffer.BlockCopy(text, 0, row, 0, text.Length); row[15] = (byte)(0x80 + text.Length); }
            else
            {
                int off = list.Blocks[2].Length;
                list.Grow(2, text.Concat(new byte[] { 0 }).ToArray());
                Buffer.BlockCopy(BitConverter.GetBytes(Psin.Ptr(4, off)), 0, row, 0, 8);
                Buffer.BlockCopy(BitConverter.GetBytes((ushort)text.Length), 0, row, 8, 2); Buffer.BlockCopy(BitConverter.GetBytes((ushort)(text.Length + 1)), 0, row, 10, 2);
                row[12] = 1;
            }
            byte[] names = list.Blocks[1];
            var grown = new byte[names.Length + 16];
            Buffer.BlockCopy(names, 0, grown, 0, at); Buffer.BlockCopy(row, 0, grown, at, 16); Buffer.BlockCopy(names, at, grown, at + 16, names.Length - at);
            list.Blocks[1] = grown;
            Buffer.BlockCopy(BitConverter.GetBytes(count + 1), 0, head, 0x40, 4); Buffer.BlockCopy(BitConverter.GetBytes(count + 1), 0, head, 0x44, 4);
            // every pointer into the names block at or behind the new row
            foreach (byte[] b in new[] { list.Blocks[0], head })
                for (int q = 0; q + 8 <= b.Length; q += 8)
                {
                    ulong v = BitConverter.ToUInt64(b, q);
                    if (Psin.BlockOf(v) == 3 && v >> 40 == 0 && Psin.OffsetOf(v) >= at && Psin.OffsetOf(v) < names.Length && Psin.OffsetOf(v) % 16 == 0 && q >= 8 && BitConverter.ToUInt32(b, q - 8) == BitConverter.ToUInt32(b, q - 4) && BitConverter.ToUInt32(b, q - 8) != 0)
                        Buffer.BlockCopy(BitConverter.GetBytes(Psin.Ptr(3, Psin.OffsetOf(v) + 16)), 0, b, q, 8);
                }
            int shorts = BitConverter.ToInt32(list.Root, 8);
            ulong sp = BitConverter.ToUInt64(list.Root, 0x10);
            if (BitConverter.ToInt32(list.Root, 12) != shorts || Psin.BlockOf(sp) != 6 || Psin.OffsetOf(sp) != 0 || list.Blocks[4].Length != shorts * 4) throw new Failure("ملف من ملفات اللعبة مو مثل المعروف (" + what + ": الأسماء القصيرة)");
            list.Grow(4, BitConverter.GetBytes(Gta5.Joaat(name)));
            Buffer.BlockCopy(BitConverter.GetBytes(shorts + 1), 0, list.Root, 8, 4); Buffer.BlockCopy(BitConverter.GetBytes(shorts + 1), 0, list.Root, 12, 4);
        }

        // A model file with the game car's name inside it changed to the new car's (its own name and its file's
        // name, each a whole word: after a zero, before a zero, "_hi", "_mid" or ".#ft").
        static byte[] Named(byte[] d, string donor, string name)
        {
            byte[] from = Encoding.ASCII.GetBytes(donor), to = Encoding.ASCII.GetBytes(name);
            if (from.Length != to.Length) return d;
            string[] ends = { "\0", "_hi\0", "_mid\0", ".#ft\0", "_hi.#ft\0", "_mid.#ft\0" };
            for (int i = 17; i + from.Length + 10 < d.Length; i++)
            {
                if (d[i] != from[0] || d[i - 1] != 0 || !Same(d, i, from)) continue;
                int e = i + from.Length;
                if (ends.Any(x => Same(d, e, Encoding.ASCII.GetBytes(x)))) Buffer.BlockCopy(to, 0, d, i, to.Length);
            }
            return d;
        }

        static bool Same(byte[] d, int at, byte[] v) { for (int i = 0; i < v.Length; i++) if (d[at + i] != v[i]) return false; return true; }

        public static List<NewCarInfo> List(string modsDir)
        {
            var res = new List<NewCarInfo>();
            string root = Path.Combine(modsDir, "carloader", Folder);
            if (!Directory.Exists(root)) return res;
            foreach (string dir in Directory.GetDirectories(root))
            {
                string info = Path.Combine(dir, "car.txt");
                if (!File.Exists(info)) continue;
                var c = new NewCarInfo { Name = Path.GetFileName(dir).ToLowerInvariant(), Dir = dir };
                foreach (string line in File.ReadAllLines(info, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim();
                    if (k == "group") c.Group = val.ToLowerInvariant(); else if (k == "donor") c.Donor = val.ToLowerInvariant(); else if (k == "title") c.Title = val;
                    else c.Made[k] = val;
                }
                if (string.IsNullOrEmpty(c.Group) || string.IsNullOrEmpty(c.Donor)) continue;
                try { c.Size = Directory.GetFiles(dir).Sum(x => new FileInfo(x).Length); } catch { }
                res.Add(c);
            }
            return res.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        }

        // The tables, the list and the one record for the new cars now in a mods folder, from the game's own; none
        // left when no car is.
        public static void Tables(string game, string dataDir, string modsDir)
        {
            string root = Path.Combine(modsDir, "carloader", Folder);
            var cars = List(modsDir);
            var want = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            byte[] merged = null;
            if (cars.Count > 0)
            {
                var table = new Psin(Handling(game, dataDir));
                foreach (var c in cars) table.AddHandling(Gta5.Joaat(c.Donor), Gta5.Joaat(c.Name));
                want["vehiclehandling.zmt"] = table.Build();
                foreach (var g in cars.GroupBy(c => c.Group))
                {
                    var map = new Psin(GroupMap(game, dataDir, g.Key));
                    foreach (var c in g)
                    {
                        string ledFile = Path.Combine(root, c.Name, LedFile);
                        map.AddCar(Suffixes.ToDictionary(s => Hashes.Name64(c.Donor + s), s => Hashes.Name64(c.Name + s)), Hashes.Name64(c.Donor),
                            File.Exists(ledFile) ? File.ReadAllBytes(ledFile) : null);
                    }
                    want[g.Key + ".zmt"] = map.Build();
                }
                var list = new Psin(Record(game, dataDir, CarList, false, "قائمة سيارات اللعبة"));
                foreach (var c in cars) ListCar(list, c.Name);
                want["vehiclelist.zmt"] = list.Build();
                var all = new CarRecord(Record(game, dataDir, AllCars, true, "سجل سيارات اللعبة"));
                foreach (var c in cars)
                    foreach (string record in new[] { "vehicleinfo", "lights" })
                        all.Add(new CarRecord(CarRecord.ReadLoose(Path.Combine(c.Dir, record + ".zmt"))));
                merged = all.Build();
            }
            if (!Directory.Exists(root)) return;
            foreach (var w in want.ToList())
            {
                // whole or not at all: the game must never read half a table
                string to = Path.Combine(root, w.Key), tmp = to + ".tmp";
                File.WriteAllBytes(tmp, w.Value);
                if (File.Exists(to)) File.Delete(to);
                File.Move(tmp, to);
            }
            if (merged != null)
            {
                string to = Path.Combine(root, "merged.zmt"), tmp = to + ".tmp";
                CarRecord.WriteLoose(tmp, merged);
                if (File.Exists(to)) File.Delete(to);
                File.Move(tmp, to);
                want["merged.zmt"] = null;
            }
            foreach (string f in Directory.GetFiles(root, "*.zmt"))
                if (!want.ContainsKey(Path.GetFileName(f))) File.Delete(f);
            if (cars.Count == 0 && Directory.GetFileSystemEntries(root).Length == 0) Directory.Delete(root);
        }

        // Names a new car may not take: the game's cars (every row of its handling table) and the new cars there.
        public static Func<string, bool> Taken(string game, string dataDir, IEnumerable<string> modsDirs, IEnumerable<string> listed, string replacing)
        {
            var table = new Psin(Handling(game, dataDir));
            var names = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
            foreach (string mods in modsDirs) foreach (var c in List(mods)) if (c.Name != replacing) names.Add(c.Name);
            return n => names.Contains(n) || table.HasHandling(Gta5.Joaat(n));
        }

        // Puts a new car in every mods folder: `models` are its three loose model files by suffix ("", "_hi", "_mid"),
        // `pictures` its picture sheet or null.
        const string LedFile = "leds.bin";

        public static string Install(string game, string dataDir, List<string> modsDirs, Car donor, string name, string title,
            Dictionary<string, string> models, string pictures, Action<string> log)
        {
            if (Suffixes.Any(s => !models.ContainsKey(s) || !File.Exists(models[s]))) throw new Failure("ملفات الموتر الثلاثة ما اكتملت: ما أقدر أركّبه كسيارة جديدة");
            if (!new Psin(Handling(game, dataDir)).HasHandling(Gta5.Joaat(donor.Name)))
                throw new Failure("سيارة اللعبة " + donor.Name + " ما لها صف في جدول القيادة: اختر سيارة ثانية كأساس للسيارة الجديدة");
            string first = null;
            foreach (string mods in modsDirs)
            {
                string dir = Path.Combine(mods, "carloader", Folder, name);
                if ((dir + "\\" + name + "_hi.zft").Length > 230 || dir.Any(c => c > 126))
                    throw new Failure("مسار مجلد المودات طويل أو فيه حروف غير إنجليزية، واللعبة ما تقرأ منه سيارة جديدة:\r\n" + dir);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                foreach (string s in Suffixes) File.WriteAllBytes(Path.Combine(dir, name + s + ".zft"), Named(File.ReadAllBytes(models[s]), donor.Name, name));
                if (pictures != null) File.Copy(pictures, Path.Combine(dir, name + ".ctex"), true);
                WriteRecords(game, dataDir, donor.Name, name, dir);
                // the game car's glowing strips, set on this model's lamps: kept beside the car, for the map is made anew
                // with every car that is installed or taken out
                byte[] leds = Lamps.Strips(new Psin(GroupMap(game, dataDir, donor.Group)).Leds(Hashes.Name64(donor.Name)));
                if (leds != null && leds.Length > 0) File.WriteAllBytes(Path.Combine(dir, LedFile), leds);
                else if (File.Exists(Path.Combine(dir, LedFile))) File.Delete(Path.Combine(dir, LedFile));
                File.WriteAllText(Path.Combine(dir, "car.txt"), "group=" + donor.Group + "\r\ndonor=" + donor.Name + "\r\ntitle=" + (title ?? "").Replace("\r", " ").Replace("\n", " ") + "\r\n", new UTF8Encoding(false));
                Tables(game, dataDir, mods);
                log("new car " + name + " (from " + donor.Name + ", " + donor.Group + ") in " + dir);
                if (first == null) first = dir;
            }
            return first;
        }

        public static void Remove(string game, string dataDir, List<string> modsDirs, IEnumerable<string> names)
        {
            foreach (string mods in modsDirs)
            {
                foreach (string name in names)
                {
                    string dir = Path.Combine(mods, "carloader", Folder, name);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }
                Tables(game, dataDir, mods);
            }
        }
    }
}
