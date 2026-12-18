// Install.cs: the second way to put a converted car in the game: inside the game's own archive (levels.rpf), in
// the place of the game car's files, the way car packs that rewrite the game's files do it. The first way (loose
// files in mods\carloader, the game's files untouched) stays the usual one.
//
// What is written, and how it is taken back:
//   - Before the first byte, a copy of what will change is kept in <game>\Czft-backup: the archive's table (the
//     only part of the game's own bytes that is ever overwritten) and the file's length.
//   - The vehicle archive the car is in (one per class, a few hundred MB) is copied to the end of levels.rpf with
//     room to spare, the car's new files are written after it, and its table there is changed to point at them.
//   - Last of all the table at the start of levels.rpf is changed to point at that copy. Until then the game's file
//     reads exactly as before.
//   - Restore writes the kept table back and cuts the file to its kept length: byte for byte the file it was.
//   - A file whose table is neither the kept one nor one written here (a game update, another tool) is left alone.
// The game checks a signature over every table, so a changed one is refused: carloader.dll turns that one check off
// while the file mods\carloader\archives.txt is there (Engine.cs writes it).
//
// Facts used (worked out on the game's files, and on what such packs leave in them): an entry's 20-byte place is
// { first block size | flags, second block size | flags, stored bytes / 16, offset / 16, type }; its data is 16 zero
// bytes and then zlib pieces, each padded to 16 bytes, the first block's pieces and then the second's, a block cut
// into its whole 64 KB part and the rest; a piece's 8 bytes are size / 16, (stored + pad) / 16 from bit 32, pad from
// bit 58, the codec (3) from bit 62; an entry's 8-byte check value is zero for a changed file.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Czft
{
    static class GameFiles
    {
        public const string BackupDir = "Czft-backup";
        // In mods\carloader while cars are inside the game's archive: carloader.dll goes by it.
        public const string Marker = "archives.txt";
        const string Archive = "levels.rpf";
        const long Spare = 128L << 20;

        class NewFile
        {
            public string Name; public RpfEntry Entry; public byte[] Plain, Stored; public uint U0, U1;
            public List<ulong> Pieces = new List<ulong>(); public long At = -1, Room;
        }

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static string StateFile(string game) { return Path.Combine(game, BackupDir, "state.json"); }
        static string TableFile(string game) { return Path.Combine(game, BackupDir, Archive + ".table"); }
        static long Long(object o) { return Convert.ToInt64(o); }
        static long Up(long x, long a) { return (x + a - 1) / a * a; }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static string Sha(byte[] b)
        {
            using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
        }

        // Whether the table now in the file is the game's own (kept) or one this program wrote: the state lists
        // every table it wrote, and says when a write was cut short.
        static bool Ours(Dictionary<string, object> st, byte[] kept, byte[] now)
        {
            if (Same(kept, now)) return true;
            if (st.ContainsKey("writing") && st["writing"] is bool && (bool)st["writing"]) return true;
            string sha = Sha(now);
            return st.ContainsKey("tables") && ((IEnumerable)st["tables"]).Cast<object>().Any(t => t.ToString() == sha);
        }

        static string Foreign(string dir)
        {
            return "ملف levels.rpf تغيّر من برّا البرنامج بعد التركيب (تحديث للعبة أو مود ثاني)، فما لمسته. إذا رجّعت ملف اللعبة الأصلي بنفسك احذف المجلد " + dir;
        }

        static void Save(string game, Dictionary<string, object> st) { File.WriteAllText(StateFile(game), Json().Serialize(st), new UTF8Encoding(false)); }

        // Whether a copy of the game's own table is kept, that is: whether the game's file is changed.
        public static bool Changed(string game)
        {
            try { return !string.IsNullOrEmpty(game) && File.Exists(StateFile(game)) && File.Exists(TableFile(game)); } catch { return false; }
        }

        // The cars put in the game's file so far.
        public static List<string> Cars(string game)
        {
            var res = new List<string>();
            try
            {
                if (!Changed(game)) return res;
                var st = Json().Deserialize<Dictionary<string, object>>(File.ReadAllText(StateFile(game), Encoding.UTF8));
                if (st.ContainsKey("cars")) foreach (object c in (IEnumerable)st["cars"]) res.Add(c.ToString());
            }
            catch { }
            return res;
        }

        static FileStream Open(string game)
        {
            string path = Path.Combine(game, Archive);
            try { return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read); }
            catch (UnauthorizedAccessException) { throw new Failure("ما قدرت أفتح levels.rpf للكتابة: الملف للقراءة فقط أو المجلد يحتاج صلاحية"); }
            catch (IOException) { throw new Failure("ملف اللعبة levels.rpf مفتوح في برنامج ثاني: سكّر اللعبة وجرب مرة ثانية"); }
        }

        static void ReadAt(FileStream f, long at, byte[] buf, int n)
        {
            f.Position = at;
            int got = 0;
            while (got < n) { int k = f.Read(buf, got, n - got); if (k <= 0) throw new Failure("ملف اللعبة levels.rpf أقصر من المتوقع"); got += k; }
        }

        static void WriteAt(FileStream f, long at, byte[] buf) { f.Position = at; f.Write(buf, 0, buf.Length); }

        static byte[] Zlib(byte[] d, int at, int n)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0x78); ms.WriteByte(0xDA);
            using (var z = new DeflateStream(ms, CompressionMode.Compress, true)) z.Write(d, at, n);
            uint a = 1, b = 0;
            for (int i = at; i < at + n; )
            {
                int end = Math.Min(at + n, i + 3800);               // the sums stay below 2^32 over this many bytes
                for (; i < end; i++) { a += d[i]; b += a; }
                a %= 65521; b %= 65521;
            }
            uint sum = b << 16 | a;
            ms.WriteByte((byte)(sum >> 24)); ms.WriteByte((byte)(sum >> 16)); ms.WriteByte((byte)(sum >> 8)); ms.WriteByte((byte)sum);
            return ms.ToArray();
        }

        // A block as the archive cuts it: its whole 64 KB part, then the rest.
        static List<int> Cut(int n)
        {
            var l = new List<int>();
            if ((n & ~0xFFFF) != 0) l.Add(n & ~0xFFFF);
            if ((n & 0xFFFF) != 0) l.Add(n & 0xFFFF);
            return l;
        }

        static void Put32(byte[] b, int at, uint v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, at, 4); }
        static void Put64(byte[] b, int at, ulong v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, at, 8); }

        // One loose car file (as Zft.WriteLoose makes it) as an entry of the archive `inner`.
        static NewFile Prepare(Rpf9 inner, string loose)
        {
            var n = new NewFile { Name = Path.GetFileNameWithoutExtension(loose) };
            byte[] all = File.ReadAllBytes(loose);
            if (all.Length < 32 || all[0] != 'R' || all[1] != 'S' || all[2] != 'C' || all[3] != '8') throw new Failure("الملف " + Path.GetFileName(loose) + " مو ملف سيارة من تحويل Czft");
            n.U0 = BitConverter.ToUInt32(all, 8); n.U1 = BitConverter.ToUInt32(all, 12);
            int virt = (int)(n.U0 & 0x7FFFFFF0), phys = all.Length - 16 - virt;
            RpfEntry e = n.Entry = inner.Find(n.Name);
            var odd = new Failure("ملف السيارة " + n.Name + " في أرشيف اللعبة مو بالشكل اللي أعرفه: ركّبها بالطريقة العادية (mods\\carloader)");
            if (e == null) throw new Failure("ما لقيت " + n.Name + " في أرشيف اللعبة");
            if (e.Rsc == null || !e.LocIsRsc || e.Type != 3 || e.Fmt != 2 || e.CipherIv != null || e.LocAt < 0 || e.ChunksAt < 0 || e.Chunks.Count < 2) throw odd;
            if (e.Chunks.Any(c => c[3] != 3) || BitConverter.ToUInt32(e.Rsc, 0) != n.U0) throw odd;
            if (e.Virt != virt || phys <= 0 || (phys & 15) != 0 || (n.U1 & 0xFFFFFFF0) != (uint)phys) throw odd;
            List<int> first = Cut(virt), second = Cut(phys);
            if (first.Count + second.Count > e.Chunks.Count)
            {
                // one piece too many for the entry's list: the second block grows to whole 64 KB (zeros at its end)
                phys = (phys + 0xFFFF) & ~0xFFFF;
                n.U1 = (uint)phys | (n.U1 & 0xF);
                second = Cut(phys);
            }
            if (first.Count + second.Count > e.Chunks.Count) throw odd;
            n.Plain = new byte[virt + phys];
            Buffer.BlockCopy(all, 16, n.Plain, 0, all.Length - 16);
            var ms = new MemoryStream();
            ms.Write(new byte[16], 0, 16);
            int at = 0;
            foreach (int size in first.Concat(second))
            {
                byte[] z = Zlib(n.Plain, at, size);
                int pad = (16 - z.Length % 16) % 16;
                ms.Write(z, 0, z.Length);
                if (pad > 0) ms.Write(new byte[pad], 0, pad);
                long stored = (z.Length + pad) >> 4;
                if ((size >> 4) >= 1 << 24 || stored >= 1 << 24) throw new Failure("الملف " + n.Name + " أكبر من اللي يشيله أرشيف اللعبة");
                n.Pieces.Add((ulong)(uint)(size >> 4) | (ulong)stored << 32 | (ulong)pad << 58 | 3UL << 62);
                at += size;
            }
            n.Stored = ms.ToArray();
            return n;
        }

        static void Copy(FileStream f, long from, long to, long count, Action<long> step)
        {
            var buf = new byte[8 << 20];
            for (long done = 0; done < count; )
            {
                int k = (int)Math.Min(buf.Length, count - done);
                ReadAt(f, from + done, buf, k);
                f.Position = to + done; f.Write(buf, 0, k);
                done += k;
                if (step != null) step(done);
            }
        }

        // Puts the loose car files (names as the game's entries: car, car_hi, car_mid) in the vehicle archive `group`
        // of the game's levels.rpf. Returns a line for the log.
        public static string Install(string game, string dataDir, string group, string car, IList<string> loose, Action<string> log, Action<string> say)
        {
            var exe = new GameExe(Path.Combine(game, "game_scarlett_master.exe"), Path.Combine(dataDir, "cache", "exe.json"));
            string dir = Path.Combine(game, BackupDir);
            using (FileStream f = Open(game))
            {
                var outer = new Rpf9(exe, f, 0);
                RpfEntry ge = outer.Find("levels/americas/vehicles/" + group);
                if (ge == null) throw new Failure("ما لقيت مجموعة السيارات " + group + " في ملفات اللعبة");
                if (ge.LocAt < 0 || ge.LocIsRsc || ge.Chunks.Count > 0 || ge.CipherIv != null || ge.Stored != ge.Size || (ge.Offset & 15) != 0)
                    throw new Failure("أرشيف السيارات " + group + " مو بالشكل اللي أعرفه: ركّبها بالطريقة العادية (mods\\carloader)");
                foreach (RpfEntry o in outer.Entries)
                    if (o != ge && (o.LocAt == ge.LocAt || (ge.CheckAt >= 0 && o.CheckAt == ge.CheckAt)))
                        throw new Failure("أرشيف السيارات " + group + " يشارك سجله مع ملف ثاني: ركّبها بالطريقة العادية (mods\\carloader)");
                Rpf9 inner = outer.Nested(ge);
                // The cipher run backwards must give the game's own bytes, or nothing is written at all.
                if (!Same(outer.Encrypt(outer.Toc), outer.Raw) || !Same(inner.Encrypt(inner.Toc), inner.Raw))
                    throw new Failure("فهرس أرشيف اللعبة ما انكتب مثل الأصلي في التجربة، فما غيّرت شي: ركّبها بالطريقة العادية (mods\\carloader)");

                if (say != null) say("أضغط ملفات الموتر");
                var news = loose.Select(l => Prepare(inner, l)).ToList();
                foreach (NewFile n in news)
                    foreach (RpfEntry o in inner.Entries)
                        if (o != n.Entry && (o.LocAt == n.Entry.LocAt || o.ChunksAt == n.Entry.ChunksAt || (n.Entry.CheckAt >= 0 && o.CheckAt == n.Entry.CheckAt)))
                            throw new Failure("ملف السيارة " + n.Name + " يشارك سجله مع ملف ثاني في أرشيف اللعبة: ركّبها بالطريقة العادية (mods\\carloader)");

                // What is kept of the game's own file, before its first change.
                Dictionary<string, object> st = null;
                if (File.Exists(StateFile(game)) && File.Exists(TableFile(game)))
                {
                    st = Json().Deserialize<Dictionary<string, object>>(File.ReadAllText(StateFile(game), Encoding.UTF8));
                    byte[] kept = File.ReadAllBytes(TableFile(game));
                    if (Sha(kept) != (string)st["sha"]) throw new Failure("النسخة المحفوظة من فهرس اللعبة في " + dir + " تالفة: ما أكتب فوقها. رجّع ملف levels.rpf الأصلي واحذف المجلد");
                    if (f.Length == Long(st["length"]) && Same(kept, outer.Raw)) st = null;                // the game's file is its own again
                    else if (f.Length < Long(st["length"]) || kept.Length != outer.Raw.Length || !Ours(st, kept, outer.Raw)) throw new Failure(Foreign(dir));
                }
                if (st == null)
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(TableFile(game), outer.Raw);
                    st = new Dictionary<string, object> { { "file", Archive }, { "length", f.Length }, { "sha", Sha(outer.Raw) },
                        { "groups", new Dictionary<string, object>() }, { "cars", new ArrayList() }, { "tables", new ArrayList() }, { "writing", false } };
                    Save(game, st);
                    File.WriteAllText(Path.Combine(dir, "README.txt"), "هنا يحفظ Czft اللي غيّره في levels.rpf (فهرس الأرشيف وطول الملف).\r\n"
                        + "لا تحذف هالمجلد طول ما فيه سيارات مركّبة داخل ملف اللعبة: البرنامج يحتاجه عشان يرجّع الملف الأصلي (الإعدادات > رجّع ملف اللعبة الأصلي).\r\n\r\n"
                        + "Czft keeps here what it changed in levels.rpf (the archive's table and the file's length).\r\n"
                        + "Do not delete this folder while cars are installed inside the game's files: Czft needs it to put the game's own file back.\r\n", new UTF8Encoding(true));
                    log(" game files: a copy of the table of " + Archive + " (" + outer.Raw.Length + " bytes) and its length (" + f.Length + ") kept in " + dir);
                }
                var groups = (Dictionary<string, object>)st["groups"];
                Dictionary<string, object> gs = groups.ContainsKey(group) ? (Dictionary<string, object>)groups[group] : null;
                if (gs != null && (Long(gs["offset"]) != ge.Offset || Long(gs["size"]) != ge.Stored)) gs = null;   // not where the table points any more
                var places = gs != null ? (Dictionary<string, object>)gs["files"] : new Dictionary<string, object>();
                long used = gs != null ? Long(gs["used"]) : Up(ge.Stored, 4096), need = 0;
                // The archive's list of names: the game's archives keep it after their last file, so a copy of it
                // follows the new files (the first one stays where it was).
                long namesAt = gs != null && gs.ContainsKey("names") ? Long(gs["names"]) : ge.Stored - inner.Names;
                int namesLen = inner.Names > 0 && inner.Names < 16 << 20 && namesAt > 0 && namesAt + inner.Names <= ge.Stored ? inner.Names : 0;
                byte[] names = new byte[namesLen];
                if (namesLen > 0) ReadAt(f, ge.Offset + namesAt, names, namesLen);
                foreach (NewFile n in news)
                {
                    if (places.ContainsKey(n.Name))
                    {
                        var p = ((IEnumerable)places[n.Name]).Cast<object>().Select(Long).ToArray();
                        if (n.Stored.Length <= p[1]) { n.At = p[0]; n.Room = p[1]; continue; }
                    }
                    n.Room = Up(n.Stored.Length + n.Stored.Length / 4 + 65536, 4096);
                    need += n.Room;
                }
                long namesRoom = Up(namesLen, 4096);

                long at = ge.Offset, size = ge.Stored;
                bool move = gs == null || used + need + namesRoom > size;
                if (move)
                {
                    long keep = gs != null ? used : ge.Stored, was = f.Length;
                    at = Up(was, 4096);
                    size = Up(keep + need + namesRoom + Spare, 1 << 20);
                    int last = outer.Names > 0 && outer.Names < 64 << 20 && outer.Names < was ? outer.Names : 0;
                    long free = 0;
                    try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(game))).AvailableFreeSpace; } catch { free = long.MaxValue; }
                    if (free < at - was + size + last + (64L << 20))
                        throw new Failure("ما فيه مساحة كافية على القرص: التركيب داخل ملفات اللعبة يحتاج " + ((size + last) >> 20) + " ميقا فاضية");
                    if (say != null) say("أنسخ أرشيف السيارات لآخر ملف اللعبة");
                    byte[] tail = new byte[last];
                    if (last > 0) ReadAt(f, was - last, tail, last);
                    f.SetLength(at + size + last);
                    Copy(f, ge.Offset, at, keep, null);
                    // the outer archive's list of names stays the last thing in the file, as it was
                    if (last > 0) WriteAt(f, at + size, tail);
                    used = Up(keep, 4096);
                    log(" game files: the archive " + group + " (" + keep + " bytes) copied to " + at + ", with room up to " + size + " bytes");
                }
                foreach (NewFile n in news)
                {
                    if (n.At < 0) { n.At = used; used += n.Room; }
                    if (n.At + n.Stored.Length > size || (n.At & 15) != 0) throw new Failure("حساب مكان الملف " + n.Name + " في الأرشيف طلع غلط، وما تغيّر فهرس اللعبة");
                    WriteAt(f, at + n.At, n.Stored);
                    places[n.Name] = new ArrayList { n.At, n.Room };
                    log(" game files: " + n.Name + " " + n.Plain.Length + " bytes, " + n.Stored.Length + " stored at " + n.At + " of the archive, in " + n.Pieces.Count + " pieces");
                }
                if (namesLen > 0)
                {
                    if (used + namesLen > size) throw new Failure("حساب مكان الأسماء في الأرشيف طلع غلط، وما تغيّر فهرس اللعبة");
                    WriteAt(f, at + used, names);
                    namesAt = used;
                }

                byte[] t = (byte[])inner.Toc.Clone();
                foreach (NewFile n in news)
                {
                    RpfEntry e = n.Entry;
                    Put32(t, e.LocAt + 4, n.U1);
                    Put32(t, e.LocAt + 8, (uint)(n.Stored.Length >> 4));
                    Put32(t, e.LocAt + 12, (uint)(n.At >> 4));
                    int list = e.ChunksAt + BitConverter.ToInt32(t, e.ChunksAt);
                    t[e.ChunksAt + 4] = (byte)n.Pieces.Count; t[e.ChunksAt + 5] = 0;
                    for (int i = 0; i < n.Pieces.Count; i++) Put64(t, list + i * 8, n.Pieces[i]);
                    if (e.CheckAt >= 0) Put64(t, e.CheckAt, 0);
                }
                WriteAt(f, at, inner.Encrypt(t));
                f.Flush(true);

                groups[group] = new Dictionary<string, object> { { "offset", at }, { "size", size }, { "used", used }, { "names", namesAt }, { "files", places } };
                var cars = ((IEnumerable)st["cars"]).Cast<object>().Select(c => c.ToString()).ToList();
                if (!cars.Contains(car)) cars.Add(car);
                st["cars"] = cars;
                Save(game, st);

                if (move)
                {
                    // the one change to the game's own bytes: its table now names the copy
                    byte[] ot = (byte[])outer.Toc.Clone();
                    int o = ge.LocAt;
                    Put64(ot, o, (BitConverter.ToUInt64(ot, o) & ~0xFFFFFFFFFFUL) | (ulong)(at >> 4));
                    Put64(ot, o + 8, (BitConverter.ToUInt64(ot, o + 8) & ~0xFFFFFFFFFFUL) | (ulong)(size >> 4));
                    Put64(ot, o + 16, (BitConverter.ToUInt64(ot, o + 16) & ~0xFFFFFFFFFFFUL) | (ulong)size);
                    if (ge.CheckAt >= 0) Put64(ot, ge.CheckAt, 0);
                    byte[] enc = outer.Encrypt(ot);
                    var tables = st.ContainsKey("tables") ? ((IEnumerable)st["tables"]).Cast<object>().Select(x => x.ToString()).ToList() : new List<string>();
                    tables.Add(Sha(enc));
                    st["tables"] = tables; st["writing"] = true;
                    Save(game, st);
                    WriteAt(f, 0, enc);
                    f.Flush(true);
                    st["writing"] = false;
                    Save(game, st);
                }

                // Read back the way the game will find them.
                if (say != null) say("أتأكد من الملفات داخل اللعبة");
                string wrong = null;
                try
                {
                    var o2 = new Rpf9(exe, f, 0);
                    RpfEntry g2 = o2.Find("levels/americas/vehicles/" + group);
                    Rpf9 i2 = o2.Nested(g2);
                    foreach (NewFile n in news)
                    {
                        RpfEntry e2 = i2.Find(n.Name);
                        if (e2 == null || !Same(i2.Read(e2), n.Plain)) { wrong = n.Name; break; }
                    }
                    if (wrong == null && i2.Entries.Count != inner.Entries.Count) wrong = group;
                }
                catch (Exception e) { wrong = e.Message; }
                if (wrong != null)
                {
                    f.Close();
                    Restore(game, log);
                    throw new Failure("الملفات ما انقرت صح بعد الكتابة (" + wrong + ")، فرجّعت ملف اللعبة مثل ما كان");
                }
                return Path.Combine(game, Archive);
            }
        }

        // The game's own file back: the kept table at its start, the file cut to its kept length.
        public static void Restore(string game, Action<string> log)
        {
            if (!Changed(game)) throw new Failure("ما فيه نسخة محفوظة من ملفات اللعبة في " + Path.Combine(game, BackupDir) + ": ملف اللعبة ما تغيّر من هالبرنامج");
            var st = Json().Deserialize<Dictionary<string, object>>(File.ReadAllText(StateFile(game), Encoding.UTF8));
            byte[] kept = File.ReadAllBytes(TableFile(game));
            if (Sha(kept) != (string)st["sha"]) throw new Failure("النسخة المحفوظة من فهرس اللعبة تالفة، فما كتبتها. رجّع ملف levels.rpf الأصلي من مصدره");
            long length = Long(st["length"]);
            using (FileStream f = Open(game))
            {
                var now = new byte[kept.Length];
                if (f.Length >= kept.Length) ReadAt(f, 0, now, now.Length);
                if (f.Length < length || !Ours(st, kept, now)) throw new Failure(Foreign(Path.Combine(game, BackupDir)));
                WriteAt(f, 0, kept);
                f.SetLength(length);
                f.Flush(true);
                var back = new byte[kept.Length];
                ReadAt(f, 0, back, back.Length);
                if (!Same(back, kept) || f.Length != length) throw new Failure("ملف اللعبة ما رجع مثل المحفوظ: جرب مرة ثانية واللعبة مسكّرة");
            }
            File.Delete(StateFile(game));
            File.Delete(TableFile(game));
            try { File.Delete(Path.Combine(game, BackupDir, "README.txt")); Directory.Delete(Path.Combine(game, BackupDir)); } catch { }
            if (log != null) log(" game files: " + Archive + " is the game's own again (" + length + " bytes)");
        }
    }
}
