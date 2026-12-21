// CarRecord.cs: the game's vehicle records, and putting a new car inside the one record the game makes its cars from.
//
// A vehicle record ("0DRP" at +0x10; the same form for a car's own `vehicleinfo` or `lights` record and for the
// game's one record of all cars) is a memory image whose addresses start at 0x50000000:
//   +0x20  the number of the root block (1 = the first block)
//   +0x28  four addresses: the structure table, the enum table, the block table, a fourth table
//   +0x48  how many rows each has (16 bits each)
// Structure table: 32-byte rows { name (64 bits; its low half is what blocks carry), flags, address of its fields,
// size, -, number of fields }. A field is 16 bytes { name, offset, kind, -, -, the structure it is (kind 5) }.
// Block table: 16-byte rows { type, size in bytes, address }. A block is one array of its type: of a structure
// (type = the structure's short name) or of plain values, at most 1 MB, each element at a multiple of its size.
// Inside the data nothing is an address: a pointer is offset << 20 | (block number), block numbers from 1.
// The root is a structure with one array at +0x28 { count, capacity, pointer }: a list of pointers to the
// record's objects. Every object has its name (32 bits) at +8, and the game finds objects by name.
//
// The game makes its cars from the one record of all cars. So a new car goes inside it: every object of the new
// car's `vehicleinfo` and `lights` records is copied to the end of the block of its type (with all it points at),
// and a pointer to it is added to the root's list. Each copied object first gets a name of its own (no object is
// shared between two cars in the game's own record), changed wherever the car's records use it.
// The result is the old image as it was, then every block that grew written anew, then a new block table.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Czft
{
    class CarRecord
    {
        public const long Base = 0x50000000;
        // The car's own object: its +8 is a pointer to its name's text, not a name.
        public const uint CarObject = 0xe59aa857;
        const int BlockMax = 0x100000;

        public class Field { public uint Name; public int Offset; public int Kind; public uint Of; }
        public class Shape { public int Size; public Field[] Fields; }
        public class Block { public uint Type; public byte[] Data; public long At; public bool Grown; }

        public byte[] Image;
        public readonly Dictionary<uint, Shape> Shapes = new Dictionary<uint, Shape>();
        public readonly List<Block> Blocks = new List<Block>();
        int root;

        static Failure Bad(string what) { return new Failure("سجل من سجلات سيارات اللعبة مو بالصيغة المعروفة (" + what + ")"); }

        static int PlainSize(uint type)
        {
            switch (type)
            {
                case 0x1: case 0x10: case 0x11: return 1;
                case 0x15: case 0x4a: case 0x4d: return 4;
                case 0x7: case 0x17: case 0x4f: return 8;
                case 0x33: case 0x5c: return 16;
            }
            throw Bad("نوع جزء " + type.ToString("x"));
        }

        int At(long address, int need)
        {
            long a = address - Base;
            if (a < 0 || a + need > Image.Length) throw Bad("عنوان");
            return (int)a;
        }

        public CarRecord(byte[] image)
        {
            Image = image;
            if (image.Length < 0x60 || image[0x10] != '0' || image[0x11] != 'D' || image[0x12] != 'R' || image[0x13] != 'P') throw Bad("البداية");
            int shapes = BitConverter.ToUInt16(image, 0x48), blocks = BitConverter.ToUInt16(image, 0x4c);
            int st = At(BitConverter.ToInt64(image, 0x28), shapes * 32), bt = At(BitConverter.ToInt64(image, 0x38), blocks * 16);
            for (int i = 0; i < shapes; i++)
            {
                int r = st + i * 32;
                int n = BitConverter.ToUInt16(image, r + 30);
                var s = new Shape { Size = BitConverter.ToInt32(image, r + 24), Fields = new Field[n] };
                int f = n == 0 ? 0 : At(BitConverter.ToInt64(image, r + 16), n * 16);
                for (int k = 0; k < n; k++)
                    s.Fields[k] = new Field { Name = BitConverter.ToUInt32(image, f + k * 16), Offset = BitConverter.ToInt32(image, f + k * 16 + 4), Kind = image[f + k * 16 + 8], Of = BitConverter.ToUInt32(image, f + k * 16 + 12) };
                if (s.Size <= 0) throw Bad("حجم بنية");
                Shapes[BitConverter.ToUInt32(image, r)] = s;
            }
            for (int i = 0; i < blocks; i++)
            {
                int r = bt + i * 16;
                int size = BitConverter.ToInt32(image, r + 4);
                long at = BitConverter.ToInt64(image, r + 8) - Base;
                if (size < 0 || at < 0 || at + size > image.Length) throw Bad("جزء");
                Blocks.Add(new Block { Type = BitConverter.ToUInt32(image, r), At = at });
            }
            root = BitConverter.ToInt32(image, 0x20) - 1;
            if (root < 0 || root >= Blocks.Count || !Shapes.ContainsKey(Blocks[root].Type) || Shapes[Blocks[root].Type].Size < 0x38) throw Bad("الجذر");
        }

        int SizeOf(int block) { return BitConverter.ToInt32(Image, At(BitConverter.ToInt64(Image, 0x38), Blocks.Count * 16) + block * 16 + 4); }
        int ElementSize(uint type) { Shape s; return Shapes.TryGetValue(type, out s) ? s.Size : PlainSize(type); }

        // The record's objects: (block, offset inside it).
        public List<KeyValuePair<int, int>> Objects()
        {
            int r = (int)Blocks[root].At;
            int count = BitConverter.ToInt32(Image, r + 0x28);
            ulong p = BitConverter.ToUInt64(Image, r + 0x30);
            var res = new List<KeyValuePair<int, int>>();
            if (count == 0) return res;
            int lb = (int)(p & 0xFFFFF) - 1, off = (int)(p >> 20);
            if (lb < 0 || lb >= Blocks.Count || Blocks[lb].Type != 7 || off + count * 8 > SizeOf(lb)) throw Bad("قائمة الأشياء");
            for (int i = 0; i < count; i++)
            {
                ulong v = BitConverter.ToUInt64(Image, (int)Blocks[lb].At + off + i * 8);
                int b = (int)(v & 0xFFFFF) - 1, o = (int)(v >> 20);
                if (b < 0 || b >= Blocks.Count || !Shapes.ContainsKey(Blocks[b].Type) || o + Shapes[Blocks[b].Type].Size > SizeOf(b)) throw Bad("شي في القائمة");
                res.Add(new KeyValuePair<int, int>(b, o));
            }
            return res;
        }

        // Where each element of the blocks of one structure starts in the image.
        public List<int> ElementsOf(uint type)
        {
            var res = new List<int>();
            Shape s;
            if (!Shapes.TryGetValue(type, out s)) return res;
            for (int b = 0; b < Blocks.Count; b++)
            {
                if (Blocks[b].Type != type) continue;
                int n = SizeOf(b) / s.Size;
                for (int i = 0; i < n; i++) res.Add((int)Blocks[b].At + i * s.Size);
            }
            return res;
        }

        public uint NameOf(KeyValuePair<int, int> obj) { return BitConverter.ToUInt32(Image, (int)Blocks[obj.Key].At + obj.Value + 8); }
        public uint TypeOf(KeyValuePair<int, int> obj) { return Blocks[obj.Key].Type; }

        // The names of the record's objects that a new car must have for itself.
        public IEnumerable<uint> OwnNames(uint car)
        {
            foreach (var o in Objects())
            {
                uint n = NameOf(o);
                if (TypeOf(o) != CarObject && n >= 0x10000 && n != car) yield return n;
            }
        }

        // A car's own tuning parts with models (bumpers, roofs, bonnets, bull bars...) were shaped for the game
        // car's body. The game deals them out by weighted lists of {part, weight}; every such part in the lists
        // becomes the game's own "nothing here", and so does its name in the plain lists that fix the parts of
        // a look, so a car with another body comes without them. The one kind that every car has exactly once
        // (its base set) stays. Returns how many places changed.
        public const uint Part = 0x0caef606, PartRow = 0x6442e507, BaseSet = 0xd418625e, Nothing = 0x3adb3357;
        public int NoBodyParts()
        {
            Shape part;
            if (!Shapes.TryGetValue(Part, out part) || part.Size < 48) return 0;
            var withModels = new HashSet<uint>();
            foreach (var o in Objects())
            {
                if (TypeOf(o) != Part) continue;
                int at = (int)Blocks[o.Key].At + o.Value;
                if (BitConverter.ToUInt32(Image, at + 12) != BaseSet && BitConverter.ToInt32(Image, at + 32) > 0) withModels.Add(NameOf(o));
            }
            int n = 0;
            for (int b = 0; b < Blocks.Count; b++)
            {
                // the weighted rows, and the plain lists of names that fix a look's parts
                int step = Blocks[b].Type == PartRow ? 8 : Blocks[b].Type == 0x4a ? 4 : 0;
                if (step == 0) continue;
                int at = (int)Blocks[b].At, size = SizeOf(b);
                for (int i = 0; i + step <= size; i += step)
                    if (withModels.Contains(BitConverter.ToUInt32(Image, at + i))) { Buffer.BlockCopy(BitConverter.GetBytes(Nothing), 0, Image, at + i, 4); n++; }
            }
            return n;
        }

        // Changes names wherever the record's data has them (whole 32-bit words, at multiples of 4 in each block).
        public void Rename(Dictionary<uint, uint> names)
        {
            for (int b = 0; b < Blocks.Count; b++)
            {
                int at = (int)Blocks[b].At, size = SizeOf(b);
                for (int q = at; q + 4 <= at + size; q += 4)
                {
                    uint to;
                    if (names.TryGetValue(BitConverter.ToUInt32(Image, q), out to)) Buffer.BlockCopy(BitConverter.GetBytes(to), 0, Image, q, 4);
                }
            }
        }

        // ---- putting another record's objects inside this one ----

        void Open()
        {
            if (Blocks[0].Data != null) return;
            for (int b = 0; b < Blocks.Count; b++)
            {
                var d = new byte[SizeOf(b)];
                Buffer.BlockCopy(Image, (int)Blocks[b].At, d, 0, d.Length);
                Blocks[b].Data = d;
            }
        }

        ulong Put(uint type, byte[] data, int align)
        {
            int target = -1, off = 0;
            for (int i = Blocks.Count - 1; i >= 0; i--)
            {
                if (Blocks[i].Type != type) continue;
                off = (Blocks[i].Data.Length + align - 1) / align * align;
                if (off + data.Length <= BlockMax) target = i;
                break;
            }
            if (target < 0)
            {
                if (data.Length > BlockMax || Blocks.Count >= 0xFFFF0) throw new Failure("سجل السيارات امتلأ: ما يكفي لسيارة جديدة ثانية");
                Blocks.Add(new Block { Type = type, Data = new byte[0] }); target = Blocks.Count - 1; off = 0;
            }
            var b = Blocks[target];
            var grown = new byte[off + data.Length];
            Buffer.BlockCopy(b.Data, 0, grown, 0, b.Data.Length); Buffer.BlockCopy(data, 0, grown, off, data.Length);
            b.Data = grown; b.Grown = true;
            return (ulong)off << 20 | (uint)(target + 1);
        }

        class Copier
        {
            public CarRecord To, From;
            public readonly Dictionary<string, ulong> Done = new Dictionary<string, ulong>();

            void FixStruct(uint type, byte[] buf, int o)
            {
                foreach (Field f in From.Shapes[type].Fields)
                {
                    if (f.Name == 0x100 && f.Offset == 0) continue;   // an array's element kind, not a field
                    int at = o + f.Offset;
                    if (f.Kind == 5)
                    {
                        if (!From.Shapes.ContainsKey(f.Of)) throw Bad("بنية داخل بنية");
                        FixStruct(f.Of, buf, at);
                    }
                    else if (f.Kind == 92)
                    {
                        uint count = BitConverter.ToUInt32(buf, at), cap = BitConverter.ToUInt32(buf, at + 4);
                        ulong p = BitConverter.ToUInt64(buf, at + 8);
                        if (p != 0) Buffer.BlockCopy(BitConverter.GetBytes(Copy(p, (int)Math.Max(count, cap))), 0, buf, at + 8, 8);
                    }
                    else if (f.Kind == 82)
                    {
                        ulong p = BitConverter.ToUInt64(buf, at);
                        int n = Math.Max(BitConverter.ToUInt16(buf, at + 8), BitConverter.ToUInt16(buf, at + 10));
                        if (p != 0) Buffer.BlockCopy(BitConverter.GetBytes(Copy(p, n)), 0, buf, at, 8);
                    }
                    else if (f.Kind == 7 || f.Kind == 66)
                    {
                        ulong p = BitConverter.ToUInt64(buf, at);
                        if (p != 0) Buffer.BlockCopy(BitConverter.GetBytes(Copy(p, f.Kind == 7 ? 1 : -1)), 0, buf, at, 8);
                    }
                }
            }

            // Copies `n` elements (-1: a text up to its zero) from the other record; gives their pointer here.
            public ulong Copy(ulong p, int n)
            {
                string key = p.ToString("x") + ":" + n;
                ulong done;
                if (Done.TryGetValue(key, out done)) return done;
                int b = (int)(p & 0xFFFFF) - 1, off = (int)(p >> 20);
                if (b < 0 || b >= From.Blocks.Count) throw Bad("مؤشر");
                uint type = From.Blocks[b].Type;
                int es = From.ElementSize(type), at = (int)From.Blocks[b].At + off, size = From.SizeOf(b);
                if (n == -1)
                {
                    n = 1;
                    while (off + n <= size && From.Image[at + n - 1] != 0) n++;
                }
                if (n < 0 || n > BlockMax || off + (long)n * es > size) throw Bad("مصفوفة");
                var buf = new byte[n * es];
                Buffer.BlockCopy(From.Image, at, buf, 0, buf.Length);
                if (From.Shapes.ContainsKey(type))
                {
                    for (int k = 0; k < n; k++) FixStruct(type, buf, k * es);
                }
                else if (type == 0x7)
                {
                    for (int k = 0; k < n; k++)
                    {
                        ulong v = BitConverter.ToUInt64(buf, k * 8);
                        if (v != 0) Buffer.BlockCopy(BitConverter.GetBytes(Copy(v, 1)), 0, buf, k * 8, 8);
                    }
                }
                else if (type == 0x5c)
                {
                    for (int k = 0; k < n; k++)
                    {
                        uint count = BitConverter.ToUInt32(buf, k * 16), cap = BitConverter.ToUInt32(buf, k * 16 + 4);
                        ulong v = BitConverter.ToUInt64(buf, k * 16 + 8);
                        if (v != 0) Buffer.BlockCopy(BitConverter.GetBytes(Copy(v, (int)Math.Max(count, cap))), 0, buf, k * 16 + 8, 8);
                    }
                }
                ulong r = To.Put(type, buf, es);
                Done[key] = r;
                return r;
            }
        }

        readonly List<ulong> added = new List<ulong>();
        HashSet<ulong> have;

        // Adds every object of `other` (a car's own record) to this record. An object whose type and name are here
        // already is a mistake in the names: two things of one name would hide each other.
        public int Add(CarRecord other)
        {
            Open();
            foreach (var s in other.Shapes)
            {
                Shape mine;
                if (!Shapes.TryGetValue(s.Key, out mine) || mine.Size != s.Value.Size || mine.Fields.Length != s.Value.Fields.Length) throw Bad("بنية مو في السجل الكبير");
            }
            if (have == null)
            {
                have = new HashSet<ulong>();
                foreach (var o in Objects()) if (TypeOf(o) != CarObject) have.Add((ulong)TypeOf(o) << 32 | NameOf(o));
            }
            var copier = new Copier { To = this, From = other };
            int n = 0;
            foreach (var o in other.Objects())
            {
                uint type = other.TypeOf(o);
                if (type != CarObject && !have.Add((ulong)type << 32 | other.NameOf(o))) throw new Failure("اسم داخل سجل السيارة الجديدة موجود في اللعبة: غيّر اسم السيارة");
                added.Add(copier.Copy((ulong)o.Value << 20 | (uint)(o.Key + 1), 1));
                n++;
            }
            return n;
        }

        // The whole record again, with what was added.
        public byte[] Build()
        {
            Open();
            Block rb = Blocks[root];
            int count = BitConverter.ToInt32(rb.Data, 0x28);
            ulong p = BitConverter.ToUInt64(rb.Data, 0x30);
            int lb = (int)(p & 0xFFFFF) - 1;
            // the list is the whole of its block, so it grows where it is
            if (p >> 20 != 0 || lb < 0 || Blocks[lb].Type != 7 || Blocks[lb].Data.Length != count * 8 || (count + added.Count) * 8 > BlockMax) throw Bad("قائمة الأشياء: المكان");
            var list = new byte[(count + added.Count) * 8];
            Buffer.BlockCopy(Blocks[lb].Data, 0, list, 0, count * 8);
            for (int i = 0; i < added.Count; i++) Buffer.BlockCopy(BitConverter.GetBytes(added[i]), 0, list, (count + i) * 8, 8);
            Blocks[lb].Data = list; Blocks[lb].Grown = true;
            Buffer.BlockCopy(BitConverter.GetBytes(count + added.Count), 0, rb.Data, 0x28, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(count + added.Count), 0, rb.Data, 0x2c, 4);
            rb.Grown = true;

            var m = new MemoryStream();
            m.Write(Image, 0, Image.Length);
            foreach (Block b in Blocks)
            {
                if (!b.Grown) continue;
                while (m.Length % 16 != 0) m.WriteByte(0);
                b.At = m.Length; m.Write(b.Data, 0, b.Data.Length);
            }
            while (m.Length % 16 != 0) m.WriteByte(0);
            long table = m.Length;
            foreach (Block b in Blocks)
            {
                m.Write(BitConverter.GetBytes(b.Type), 0, 4); m.Write(BitConverter.GetBytes(b.Data.Length), 0, 4); m.Write(BitConverter.GetBytes(b.At + Base), 0, 8);
            }
            while (m.Length % 0x10000 != 0) m.WriteByte(0);
            byte[] res = m.ToArray();
            Buffer.BlockCopy(BitConverter.GetBytes(table + Base), 0, res, 0x38, 8);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)Blocks.Count), 0, res, 0x4c, 2);
            return res;
        }

        // A loose record file: "RSC8", the version word, the image's size, 3, then the image.
        public static void WriteLoose(string path, byte[] image)
        {
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(f))
            {
                w.Write(Encoding.ASCII.GetBytes("RSC8")); w.Write((uint)0x1F03); w.Write((uint)image.Length); w.Write((uint)3);
                w.Write(image);
            }
        }

        public static byte[] ReadLoose(string path)
        {
            byte[] d = File.ReadAllBytes(path);
            if (d.Length < 0x70 || d[0] != 'R' || d[1] != 'S' || d[2] != 'C' || d[3] != '8') throw new Failure("ملف سجل السيارة الجديدة تالف: " + path);
            var r = new byte[d.Length - 16]; Buffer.BlockCopy(d, 16, r, 0, r.Length); return r;
        }
    }
}
