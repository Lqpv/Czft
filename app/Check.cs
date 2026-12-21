// Check.cs: tells, before anything is converted, how well a model will sit on a game car: its size against the car's
// (the game car's own body is what the new one collides as), the game's wheels against the model's arches, where
// the driver ends up, the doors, and how much detail is left. The same judgement marks every car of the list.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Czft
{
    // Level: "good", "warn", "bad", or "info". Tag: what it is about (size, wheels, driver, doors, detail, paint, moving, front).
    class Note
    {
        public string Level, Tag, Text; public double Cost;
    }

    // A model's measures in metres, with its front known: what the judgement needs of it.
    class Facts
    {
        public double Wb, Radius, FrontOver, RearOver, HalfWidth;
        public double Arch = double.NaN;            // the radius of the tighter wheel arch, when the body shows one
        public double Rise;                         // the roof over the axles
        public double SeatBack = double.NaN;        // the front seats behind the front axle, when the file tells
        public double SeatUp = double.NaN;          // and over the axles
        public int Doors;
        public bool Gta5;
    }

    static class Check
    {
        public const string Good = "good", Warn = "warn", Bad = "bad", Info = "info";       // info: said, and does not lower the verdict

        static List<double> Sample(CarModel model, Func<Piece, bool> take, Func<Piece, int, double> value)
        {
            var v = new List<double>();
            foreach (var p in model.Pieces)
            {
                if (!take(p)) continue;
                int step = Math.Max(1, p.Verts / 1500);
                for (int i = 0; i < p.Verts; i += step) v.Add(value(p, i));
            }
            v.Sort();
            return v;
        }

        static double At(List<double> sorted, double share)
        {
            return sorted.Count == 0 ? double.NaN : sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * share))];
        }

        // The model as it is in its file (before it is moved onto a car); s: its units to metres.
        public static Facts Measure(CarModel model, Measures m, bool flip, double s)
        {
            double[] F = flip ? m.RearAxle : m.FrontAxle, R = flip ? m.FrontAxle : m.RearAxle;
            double dir = (m.FrontLow != flip) ? -1 : 1;                 // which way along y the front is
            Func<Piece, bool> body = p => p.Role != "wheel" && p.Role != "drop" && p.Verts > 0;
            Func<Piece, bool> shell = p => p.Role == "paint" || p.Role == "paintdoor" || p.Role == "glass";
            var f = new Facts { Wb = m.Wheelbase * s, Radius = m.Radius * s, Doors = Math.Max(0, m.Doors), Gta5 = model.Kind == "gta5" };
            // by the bulk of the car: a thin aerial is not its length
            var ys = Sample(model, body, (p, i) => dir * (p.P[i * 3 + 1] - F[1]));
            f.FrontOver = At(ys, 0.996) * s;
            f.RearOver = -(At(ys, 0.004) + dir * (F[1] - R[1])) * s;
            var xs = Sample(model, body, (p, i) => p.P[i * 3]);
            f.HalfWidth = (At(xs, 0.996) - At(xs, 0.004)) / 2 * s;
            // the painted shell and the glass: a roof rack is not the roof
            var zs = Sample(model, shell, (p, i) => p.P[i * 3 + 2]);
            if (zs.Count < 200) zs = Sample(model, body, (p, i) => p.P[i * 3 + 2]);
            f.Rise = (At(zs, 0.99) - F[2]) * s;
            var arches = new List<double>();
            foreach (double[] axle in new[] { F, R })
            {
                double half = (axle == m.FrontAxle ? m.TrackFront : m.TrackRear) / 2;
                if (half <= 0) half = m.Track / 2;
                foreach (int side in new[] { -1, 1 })
                {
                    double a = ArchOf(model, axle[0] + side * half, axle[1], axle[2], side, s);
                    if (!double.IsNaN(a)) arches.Add(a);
                }
            }
            if (arches.Count >= 2) f.Arch = arches.Min();
            if (f.Radius > 0.2 && f.Arch < f.Radius) f.Arch = double.NaN;           // not an arch: the model's own wheel would not fit it
            if (!double.IsNaN(m.SeatY) && !flip)
            {
                f.SeatBack = dir * (F[1] - m.SeatY) * s;
                if (!double.IsNaN(m.SeatZ)) f.SeatUp = (m.SeatZ - F[2]) * s;
            }
            return f;
        }

        // The radius of the opening the body leaves over one wheel: the nearest the painted shell comes to the wheel's
        // centre (trim is left out: in a file with plain names it is also what sits inside the arch), looked at in every direction above the axle. NaN when the body shows no arch there.
        static double ArchOf(CarModel model, double cx, double cy, double cz, int side, double s)
        {
            const int sectors = 12;                 // 30 to 150 degrees over the axle
            foreach (bool shell in new[] { true, false })
            {
                var least = new double[sectors];
                for (int i = 0; i < sectors; i++) least[i] = double.MaxValue;
                foreach (var p in model.Pieces)
                {
                    if (shell ? p.Role != "paint" && p.Role != "paintdoor" : p.Role == "wheel" || p.Role == "drop" || p.Role == "glass") continue;
                    for (int i = 0; i < p.Verts; i++)
                    {
                        double out_ = (p.P[i * 3] - cx) * side * s, dy = (p.P[i * 3 + 1] - cy) * s, dz = (p.P[i * 3 + 2] - cz) * s;
                        if (out_ < -0.15 || out_ > 0.4 || dz <= 0.02 || dy > 1 || dy < -1 || dz > 1) continue;
                        double deg = Math.Atan2(dz, dy) * 180 / Math.PI;
                        if (deg < 30 || deg >= 150) continue;
                        double d = Math.Sqrt(dy * dy + dz * dz);
                        int k = (int)((deg - 30) / 10);
                        if (d > 0.2 && d < least[k]) least[k] = d;
                    }
                }
                var got = least.Where(v => v < 1.0).OrderBy(v => v).ToList();
                if (got.Count >= 8) return got[got.Count / 2];
            }
            return double.NaN;
        }

        // Is the model's own seat where a front seat can be? Then the two cars' seats are put on one line.
        public static bool SeatUsable(Facts f) { return !double.IsNaN(f.SeatBack) && f.SeatBack > 0.3 * f.Wb && f.SeatBack < 0.8 * f.Wb; }

        // Where the model's front axle goes on the car: its axles around the middle of the car's, or its front seats
        // on the car's, so the driver sits in the model's seat.
        public static double FrontY(Facts f, Car car)
        {
            if (SeatUsable(f) && car.Seat != null) return car.Seat[0] + f.SeatBack;
            return car.FrontY - car.Wb / 2 + f.Wb / 2;
        }

        static string Cm(double metres) { return Math.Round(Math.Abs(metres) * 100).ToString("0"); }

        // The judgement by measures alone. frontY: where the model's front axle is put on the car.
        public static List<Note> Fit(Facts f, Car car, double frontY, bool doorsByCount)
        {
            var notes = new List<Note>();
            // size: the game car's body stays what the new one collides as
            if (car.Lo != null && car.Hi != null && !double.IsNaN(f.FrontOver))
            {
                double front = frontY + f.FrontOver - car.Hi[1], rear = car.Lo[1] - (frontY - f.Wb - f.RearOver), side = f.HalfWidth - car.Hi[0];
                double worst = Math.Max(Math.Abs(front), Math.Abs(rear));
                string level = worst > 0.7 || Math.Abs(side) > 0.3 ? Bad : worst > 0.35 || Math.Abs(side) > 0.15 ? Warn : Good;
                var said = new List<string>();
                if (Math.Abs(front) > 0.35 || level != Good && said.Count == 0 && Math.Abs(side) <= 0.15 && Math.Abs(front) >= Math.Abs(rear)) said.Add((front > 0 ? "أطول" : "أقصر") + " " + Cm(front) + " سم من قدام");
                if (Math.Abs(rear) > 0.35) said.Add((rear > 0 ? "أطول" : "أقصر") + " " + Cm(rear) + " سم من ورا");
                if (Math.Abs(side) > 0.15) said.Add((side > 0 ? "أعرض" : "أضيق") + " " + Cm(side) + " سم من كل جنب");
                notes.Add(new Note { Level = level, Tag = "size", Cost = worst + 2 * Math.Abs(side),
                    Text = level == Good ? "المقاس قريب من " + car.Name + "، والصدام يطابق الشكل"
                        : "المقاس: الموتر " + string.Join(" و", said.ToArray()) + " عن " + car.Name + "، فالصدام ما يطابق شكله" });
            }
            // wheels: the game car keeps its own. Too large is told by the model's arches, too small by its own wheels
            // (a lifted truck leaves a wide gap over them by design).
            if (car.WheelR > 0.2 && (!double.IsNaN(f.Arch) || f.Radius > 0.2 && f.Radius < 0.8))
            {
                bool own = f.Radius > 0.2 && f.Radius < 0.8;
                double over = double.IsNaN(f.Arch) ? car.WheelR - f.Radius - 0.06 : car.WheelR - f.Arch;      // into the arch
                double under = own ? f.Radius - car.WheelR : 0;
                string level = over > 0.02 || under > 0.12 ? Bad : over > -0.01 || under > 0.06 ? Warn : Good;
                notes.Add(new Note { Level = level, Tag = "wheels", Cost = Math.Max(0, over + 0.01) * 6 + Math.Max(0, under - 0.03) * 4,
                    Text = level == Good ? "عجلات " + car.Name + " مقاسها يناسب فتحات الموتر"
                        : over > -0.01 ? "عجلات " + car.Name + " أكبر من فتحات الموتر (نص قطرها " + Cm(car.WheelR) + " سم والفتحة " + Cm(double.IsNaN(f.Arch) ? f.Radius + 0.06 : f.Arch) + "): تدخل في الرفرف"
                        : "عجلات " + car.Name + " أصغر من عجلات الموتر (قطرها أقل " + Cm(under * 2) + " سم): تبان صغيرة في الفتحات" });
            }
            // the driver: sits where the game car's seat is
            if (car.Seat != null)
            {
                double carUp = car.Seat[1] - car.AxleZ;
                if (!double.IsNaN(f.SeatUp) && SeatUsable(f))
                {
                    double d = carUp - f.SeatUp;
                    string level = Math.Abs(d) > 0.32 ? Bad : Math.Abs(d) > 0.18 ? Warn : Good;
                    notes.Add(new Note { Level = level, Tag = "driver", Cost = Math.Abs(d) * 2,
                        Text = level == Good ? "السواق يجي في كرسي الموتر"
                            : d > 0 ? "السواق يجلس أعلى من كرسي الموتر " + Cm(d) + " سم: راسه ممكن يطلع من السقف"
                            : "السواق يجلس أوطى من كرسي الموتر " + Cm(d) + " سم: يبان غاطس" });
                }
                else if (!double.IsNaN(f.Rise))
                {
                    double head = f.Rise - carUp, back = (frontY - car.Seat[0]) / Math.Max(0.1, f.Wb);
                    string level = head < 0.68 ? Bad : head < 0.76 || back < 0.25 || back > 0.75 ? Warn : Good;
                    notes.Add(new Note { Level = level, Tag = "driver", Cost = Math.Max(0, 0.76 - head) * 3 + (back < 0.25 || back > 0.75 ? 0.3 : 0),
                        Text = level == Good ? "السواق يجي في مكانه تحت السقف"
                            : head < 0.76 ? "سقف الموتر واطي على كرسي " + car.Name + ": راس السواق يطلع منه بحدود " + Cm(0.85 - head) + " سم"
                            : "كرسي " + car.Name + " ما يجي عند دركسون الموتر: السواق يطلع قدام أو ورا مكانه" });
                }
            }
            // doors
            if (doorsByCount && f.Doors >= 2)
            {
                int mine = f.Doors >= 4 ? 4 : 2;
                if (mine == 4 && car.Doors < 4)
                    notes.Add(new Note { Level = Warn, Tag = "doors", Cost = 0.3, Text = "الموتر 4 أبواب و " + car.Name + " بابين: الأبواب الخلفية ما تنفتح" });
                else if (mine == 2 && car.Doors >= 4)
                    notes.Add(new Note { Level = Info, Tag = "doors", Cost = 0.2, Text = car.Name + " 4 أبواب والموتر بابين: الركاب اللي ورا يدخلون من مكان ما فيه باب" });
                else notes.Add(new Note { Level = Good, Tag = "doors", Text = "الأبواب عددها مثل " + car.Name });
            }
            return notes;
        }

        public static string Grade(IEnumerable<Note> notes)
        {
            return notes.Any(n => n.Level == Bad) ? Bad : notes.Any(n => n.Level == Warn) ? Warn : Good;
        }

        // One number to rank the cars by: every fault counts, a bad one more than any sum of small ones.
        public static double Cost(IEnumerable<Note> notes)
        {
            return notes.Sum(n => (n.Level == Bad ? 10 : n.Level == Warn ? 1 : 0) + n.Cost);
        }

        // The new body collides as the game car does: its collision shape is not changed. Where the model stands
        // well over the game car's own body for a good length (an estate on a pickup's open bed, a van on a
        // saloon's boot), other cars drive into the model there. Looked at along the middle of the car, in slices.
        public static Note Shape(IEnumerable<Part> stock, List<Piece> pieces, string carName)
        {
            const double Slice = 0.25, Half = 0.45;
            var game = new Dictionary<int, double>(); var mine = new Dictionary<int, double>();
            foreach (Part p in stock)
            {
                if (p.Count == 0 || p.Points == null) continue;
                for (int i = 0; i < p.Count; i++)
                {
                    if (Math.Abs(p.Points[i * 3]) > Half) continue;
                    int k = (int)Math.Floor(p.Points[i * 3 + 1] / Slice); double z = p.Points[i * 3 + 2], was;
                    if (!game.TryGetValue(k, out was) || z > was) game[k] = z;
                }
            }
            foreach (Piece p in pieces)
                for (int i = 0; i < p.Verts; i++)
                {
                    if (Math.Abs(p.P[i * 3]) > Half) continue;
                    int k = (int)Math.Floor(p.P[i * 3 + 1] / Slice); double z = p.P[i * 3 + 2], was;
                    if (!mine.TryGetValue(k, out was) || z > was) mine[k] = z;
                }
            if (game.Count < 6 || mine.Count < 6) return null;
            int run = 0, longest = 0, at = 0;
            for (int k = game.Keys.Min(); k <= game.Keys.Max(); k++)
            {
                double g, m;
                if (game.TryGetValue(k, out g) && mine.TryGetValue(k, out m) && m - g > 0.35)
                {
                    run++;
                    if (run > longest) { longest = run; at = k; }
                }
                else run = 0;
            }
            double length = longest * Slice;
            if (length < 0.75) return new Note { Level = Good, Tag = "shape" };
            string where = (at - longest / 2.0) * Slice < 0 ? "ورا" : "قدام";
            return new Note { Level = Warn, Tag = "shape", Cost = 0.5 + length * 0.2,
                Text = string.Format("جسم الموتر أعلى من جسم {0} {1} بطول {2:0.0} م: السيارات بتدخل فيه هناك لأن الصدام يبقى صدام {0} (اختر سيارة شكلها أقرب)", carName, where, length) };
        }

        static readonly Dictionary<string, string> TagName = new Dictionary<string, string> {
            { "size", "المقاس" }, { "shape", "الصدام" }, { "wheels", "العجلات" }, { "driver", "السواق" }, { "doors", "الأبواب" }, { "detail", "التفاصيل" },
            { "paint", "الصبغ" }, { "moving", "القطع المتحركة" }, { "front", "الاتجاه" }, { "pictures", "صور الموتر" } };

        public static string NameOf(string tag) { string s; return TagName.TryGetValue(tag, out s) ? s : tag; }

        // What the window shows: the verdict, the faults worst first, and one line for all that is fine.
        public static Dictionary<string, object> Report(List<Note> notes, string car)
        {
            string grade = Grade(notes);
            var shown = notes.Where(n => n.Level != Good).OrderBy(n => n.Level == Bad ? 0 : n.Level == Warn ? 1 : 2).ThenByDescending(n => n.Cost)
                .Select(n => new Dictionary<string, object> { { "level", n.Level }, { "tag", n.Tag }, { "name", NameOf(n.Tag) }, { "text", n.Text } }).ToList();
            var fine = notes.Where(n => n.Level == Good).Select(n => NameOf(n.Tag)).Distinct().ToList();
            if (fine.Count > 0)
                shown.Add(new Dictionary<string, object> { { "level", Good }, { "tag", "fine" }, { "name", "" },
                    { "text", (shown.Count == 0 ? "" : "والباقي تمام: ") + string.Join("، ", fine.ToArray()) } });
            string title = grade == Good ? "تركب على " + car + " بجودة عالية"
                : grade == Warn ? "تركب على " + car + "، وفيها ملاحظات"
                : "ما تناسب " + car + ": جرّب سيارة عليها علامة خضراء";
            return new Dictionary<string, object> { { "grade", grade }, { "title", title }, { "notes", shown } };
        }
    }
}
