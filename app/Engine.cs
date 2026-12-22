// Engine.cs: the converter itself. Czft.exe runs it as a second copy of its own (Czft.exe --engine ...), so a long
// conversion never freezes the window.
//
//   --engine probe <model file>                    -> work folder, the model's measures, cars ranked
//   --engine prep  <work folder> <car> [--flip] [--stretch]
//                                                  -> the model fitted on that car, two preview pictures
//   --engine runner <runner's folder>               may cars go inside the game's archive on this runner? (Ready)
//   --engine build <work folder> [--install <runner's folder> [--archive]]
//                                                  -> <car>_hi.zft (and into the runner's mods\carloader; with
//                                                     --archive, inside the game's own levels.rpf: Install.cs)
//   --engine restore [--mods <runner's folder>]    -> the game's own levels.rpf back
//
// Prints @P <percent> <message> while it works, @R <json> at the end, @E <message> on a failure.
// Its files (game files read once, the work folders, settings.json) go in the data folder: CZFT_DATA, or data\
// beside the program.
// Copyright (c) 2026 Lqpv. See the LICENSE file.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Czft
{
    class Car
    {
        public string Name, Group; public double Wb, Track, FrontY, AxleZ; public double[] Lo, Hi; public int Doors;
        public double WheelR;               // the radius of its wheels, 0 when the list does not tell
        public double[] Seat;               // the driver's seat bone: y and z, or null
    }

    class PartInfo
    {
        public string Part, Local, Hash; public int Shader, Verts, Tris; public bool Skinned;      // Local: the key without its level
        public bool Uv;                                                                              // texture coordinates in a form Fill.cs writes
        public List<KeyValuePair<string, int>> BoneCount = new List<KeyValuePair<string, int>>();
    }

    class Stock
    {
        public string Name; public byte[] Data; public int Virt; public byte[] Rsc;
        public Res Res; public int Drawable; public List<KeyValuePair<Geometry, Part>> Parts;
    }

    static class Engine
    {
        internal static string App, Data, OutDir, WorkDir;
        static TextWriter stdout;
        // the plain shader of body, trim and cabin, and its stand-in in the levels of detail seen from further away
        static bool IsGeneric(string hash) { return hash == "4aa38282" || hash == "476ac73a"; }

        public static int Run(string[] argv)
        {
            stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            App = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            Data = Environment.GetEnvironmentVariable("CZFT_DATA");
            if (string.IsNullOrEmpty(Data)) Data = Path.Combine(App, "data");
            OutDir = Path.Combine(Data, "out"); WorkDir = Path.Combine(Data, "work");
            try
            {
                string cmd = argv.Length > 0 ? argv[0] : "";
                // --collide <front,rear,width,height in cm>: the user's own changes to the collision shape (Collide.cs)
                int cx = Array.IndexOf(argv, "--collide");
                if (cx >= 0 && cx + 1 < argv.Length)
                {
                    string[] w = argv[cx + 1].Split(',');
                    for (int a = 0; a < 4 && a < w.Length; a++)
                    {
                        double v;
                        if (double.TryParse(w[a], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) Collide.Extra[a] = Math.Max(-0.6, Math.Min(0.6, v / 100));
                    }
                }
                // --plate <x,y,z of the front plate, x,y,z of the rear one, in cm>: the user's own shift of the number plates
                int px = Array.IndexOf(argv, "--plate");
                if (px >= 0 && px + 1 < argv.Length)
                {
                    string[] w = argv[px + 1].Split(',');
                    for (int a = 0; a < 6 && a < w.Length; a++)
                    {
                        double v;
                        if (double.TryParse(w[a], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) PlateExtra[a] = Math.Max(-1.5, Math.Min(1.5, v / 100));
                    }
                }
                // --drop <a,b,...>: groups of the game car's kept pieces the user took out (Bay.Group)
                int dx = Array.IndexOf(argv, "--drop");
                if (dx >= 0 && dx + 1 < argv.Length) Bay.Dropped = new HashSet<string>(argv[dx + 1].ToLowerInvariant().Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                int zx = Array.IndexOf(argv, "--size");
                double pct;
                if (zx >= 0 && zx + 1 < argv.Length && double.TryParse(argv[zx + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pct))
                    Size = Math.Max(0.5, Math.Min(1.5, pct / 100));
                if (cmd == "probe" && argv.Length > 1) Probe(argv[1]);
                else if (cmd == "prep" && argv.Length > 2) Prep(argv[1], argv[2], argv.Contains("--flip"), argv.Contains("--stretch"), 1.0, false);
                else if (cmd == "hit" && argv.Length > 1)
                {
                    // hit <work folder>: only the collision shape's picture again, after the user changed it
                    var job = ReadJson(Path.Combine(argv[1], "job.json"));
                    double gf = Num(job["front_axle_y"]), gr = gf - Num(job["wheelbase"]);
                    double[] ax = job.ContainsKey("axles") ? Seq(job["axles"]).Select(Num).ToArray() : null;
                    Result(new Dictionary<string, object> { { "collide", WriteHit(argv[1], LoadStock(job["name"].ToString()), LoadMesh(Path.Combine(argv[1], "model.mesh")), gf, gr, ax != null ? ax[0] : gf, ax != null ? ax[1] : gr) } });
                }
                else if (cmd == "build" && argv.Length > 1)
                {
                    // --install <the runner's folder>: put the files in its mods. --mods <the same>: only look there
                    // for the pictures other converted cars have taken.
                    int i = Array.IndexOf(argv, "--install"), k = Array.IndexOf(argv, "--mods");
                    // --new <name>: a car of its own beside the game's (NewCar.cs), under that name or the nearest free one.
                    int n = Array.IndexOf(argv, "--new");
                    // --engine-drop <cm>: the user's own change to the height of the game car's engine (Bay.cs)
                    int ed = Array.IndexOf(argv, "--engine-drop");
                    double cm;
                    if (ed >= 0 && ed + 1 < argv.Length && double.TryParse(argv[ed + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out cm))
                        Bay.Extra = Math.Max(Bay.Least, Math.Min(Bay.Most, cm / 100));
                    // --over <new car's folder>: the new car made again takes that car's place
                    int ov = Array.IndexOf(argv, "--over");
                    if (ov >= 0 && ov + 1 < argv.Length) Over = argv[ov + 1].ToLowerInvariant();
                    // what the car was made with, kept beside it so the window can open it again as it was
                    foreach (string key in new[] { "--collide", "--drop", "--engine-drop", "--plate" })
                    {
                        int at = Array.IndexOf(argv, key);
                        if (at >= 0 && at + 1 < argv.Length) Made[key.Substring(2)] = argv[at + 1];
                    }
                    Build(argv[1], i >= 0 && i + 1 < argv.Length ? argv[i + 1] : null, k >= 0 && k + 1 < argv.Length ? argv[k + 1] : null, argv.Contains("--archive"),
                        n >= 0 && n + 1 < argv.Length ? argv[n + 1] : null);
                }
                else if (cmd == "unnew" && argv.Length > 2)
                {
                    // unnew <the runner's folder> <car>...: takes new cars out and writes the two tables again
                    var mods = Runners.ModsDirs(argv[1], "carloader.dll", true);
                    Say(30, "أحذف السيارة وأرتب جداول اللعبة");
                    NewCars.Remove(Game(), Data, mods, argv.Skip(2).Select(a => a.ToLowerInvariant()).ToList());
                    Say(100, "خلص");
                    Result(new Dictionary<string, object> { { "removed", argv.Skip(2).ToArray() } });
                }
                else if (cmd == "runner" && argv.Length > 1) { Ready(argv[1]); Result(new Dictionary<string, object> { { "ready", true } }); }
                else if (cmd == "restore")
                {
                    int k = Array.IndexOf(argv, "--mods");
                    Restore(k >= 0 && k + 1 < argv.Length ? argv[k + 1] : null);
                }
                else throw new Failure("أمر غير معروف");
                return 0;
            }
            catch (Failure e)
            {
                stdout.WriteLine("@E " + OneLine(e.Message));
                return 2;
            }
            catch (Exception e)
            {
                try { Console.Error.WriteLine(e.ToString()); } catch { }
                stdout.WriteLine("@E خطأ: " + OneLine(e.Message));
                return 1;
            }
        }

        static string OneLine(string s) { return s.Replace("\r\n", "  ").Replace("\n", "  "); }
        // The collision shape as the build will make it, for the window to show over the body. "" when it fails.
        static string WriteHit(string work, Stock stock, List<Piece> pieces, double gameFront, double gameRear, double front, double rear)
        {
            string path = Path.Combine(work, "collide.mesh");
            try
            {
                var data = (byte[])stock.Data.Clone();
                Collide.Apply(data, stock.Virt, Collide.Of(pieces, gameFront, gameRear, front, rear), null);
                Solid.Save(path, Collide.Solids(data, stock.Virt));
                return path;
            }
            catch { return ""; }
        }

        static void Say(int pct, string msg) { stdout.WriteLine("@P " + pct + " " + OneLine(msg)); }
        static void Result(object v) { stdout.WriteLine("@R " + Js().Serialize(v)); }

        // ---- JSON --------------------------------------------------------------------------------------------
        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static Dictionary<string, object> ReadJson(string path) { return Js().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8)); }
        static void WriteJson(string path, object v) { File.WriteAllText(path, Js().Serialize(v), new UTF8Encoding(false)); }
        static double Num(object v) { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
        static List<object> Seq(object v) { return v == null ? new List<object>() : ((IEnumerable)v).Cast<object>().ToList(); }
        static string Str(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) && v != null ? v.ToString() : ""; }

        // ---- Settings ------------------------------------------------------------------------------------------
        static Dictionary<string, object> Settings()
        {
            string path = Path.Combine(Data, "settings.json");
            return File.Exists(path) ? ReadJson(path) : new Dictionary<string, object>();
        }

        static string Game()
        {
            string game = Str(Settings(), "game");
            if (game == "" || !File.Exists(Path.Combine(game, "levels.rpf")))
                throw new Failure("ما لقيت ملفات اللعبة (levels.rpf و game_scarlett_master.exe): حدد مجلدها من الإعدادات");
            if (!File.Exists(Path.Combine(game, "game_scarlett_master.exe")))
                throw new Failure("ما لقيت game_scarlett_master.exe في مجلد ملفات اللعبة: حدده من الإعدادات");
            return game;
        }

        // ---- Game cars -------------------------------------------------------------------------------------------
        // The game's cars and their measures (cars.json, made by tools/measure.py; inside the program, or a file
        // beside it).
        internal static List<Car> Cars()
        {
            string text = null;
            foreach (string p in new[] { Path.Combine(App, "cars.json"), Path.Combine(App, "engine", "cars.json") })
                if (File.Exists(p)) { text = File.ReadAllText(p, Encoding.UTF8); break; }
            if (text == null)
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("cars.json"))
                {
                    if (s == null) throw new Failure("ما في قائمة سيارات (cars.json)");
                    text = new StreamReader(s, Encoding.UTF8).ReadToEnd();
                }
            var res = new List<Car>();
            foreach (object o in Seq(Js().DeserializeObject(text)))
            {
                var d = (Dictionary<string, object>)o;
                var box = Seq(d["box"]);
                res.Add(new Car
                {
                    Name = Str(d, "name"), Group = Str(d, "group"), Wb = Num(d["wb"]), Track = Num(d["track"]), FrontY = Num(d["front_y"]), AxleZ = Num(d["axle_z"]),
                    Lo = Seq(box[0]).Select(Num).ToArray(), Hi = Seq(box[1]).Select(Num).ToArray(), Doors = (int)Num(d["doors"]),
                    WheelR = d.ContainsKey("wheel_r") ? Num(d["wheel_r"]) : 0, Seat = d.ContainsKey("seat") ? Seq(d["seat"]).Select(Num).ToArray() : null
                });
            }
            return res;
        }

        static string HexOf(byte[] b) { var s = new StringBuilder(); foreach (byte x in b) s.Append(x.ToString("x2")); return s.ToString(); }
        static byte[] Unhex(string s) { var b = new byte[s.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16); return b; }

        // out\<car>_hi.zft.bin + .json (or the car's other files: suffix "" and "_mid"), read from the game files once.
        static string Extract(string game, Car car, string suffix = "_hi", bool must = true)
        {
            string name = car.Name + suffix;
            string bin = Path.Combine(OutDir, name + ".zft.bin"), meta = Path.Combine(OutDir, name + ".json");
            if (File.Exists(bin) && File.Exists(meta)) return name;
            Directory.CreateDirectory(Path.Combine(Data, "cache"));
            var exe = new GameExe(Path.Combine(game, "game_scarlett_master.exe"), Path.Combine(Data, "cache", "exe.json"));
            using (var f = new FileStream(Path.Combine(game, "levels.rpf"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var a = new Rpf9(exe, f, 0);
                RpfEntry ge = a.Find("levels/americas/vehicles/" + car.Group);
                if (ge == null) throw new Failure("ما لقيت مجموعة السيارات " + car.Group + " في ملفات اللعبة");
                Rpf9 v = a.Nested(ge);
                RpfEntry x = v.Find(name);
                if (x == null)
                {
                    if (!must) return null;
                    throw new Failure("ما لقيت ملف السيارة " + name + " في اللعبة");
                }
                Directory.CreateDirectory(OutDir);
                File.WriteAllBytes(bin, v.Read(x));
                WriteJson(meta, new Dictionary<string, object> { { "virt", x.Virt }, { "size", x.Size }, { "rsc", HexOf(x.Rsc) } });
            }
            return name;
        }

        public static readonly double[] PlateExtra = new double[6];

        internal static Stock LoadStock(string name)
        {
            var s = new Stock { Name = name };
            s.Data = File.ReadAllBytes(Path.Combine(OutDir, name + ".zft.bin"));
            var j = ReadJson(Path.Combine(OutDir, name + ".json"));
            s.Virt = (int)Num(j["virt"]); s.Rsc = Unhex(Str(j, "rsc"));
            s.Res = new Res(s.Data, s.Virt);
            s.Drawable = Zft.Drawable(s.Res);
            s.Parts = Zft.Geometries(s.Res, s.Drawable).Select(g => new KeyValuePair<Geometry, Part>(g, Part.Read(s.Res, g))).ToList();
            return s;
        }

        // One record a part of the game car: shader, size, and the bones most of its vertices hang on.
        static List<PartInfo> Parts(Stock s, int lod = 0)
        {
            var names = Zft.Bones(s.Res, s.Drawable).Select(b => b.Name).ToList();
            var res = new List<PartInfo>();
            var list = lod == 0 ? s.Parts : Zft.Geometries(s.Res, s.Drawable, lod).Select(x => new KeyValuePair<Geometry, Part>(x, Part.Read(s.Res, x))).ToList();
            foreach (var gp in list)
            {
                Geometry g = gp.Key; Part p = gp.Value;
                var info = new PartInfo { Part = g.Key, Local = g.Model + "." + g.Index, Hash = Zft.ShaderHash(s.Res, s.Drawable, g.Shader).ToString("x8"), Shader = g.Shader, Verts = p.Count, Tris = p.Tris.Length / 3 };
                int[] b = p.BonesAny();
                info.Skinned = b != null;
                info.Uv = Texturing.Holds(p);
                if (b != null)
                {
                    var count = new Dictionary<int, int>(); var order = new List<int>();
                    foreach (int k in b) { if (!count.ContainsKey(k)) { count[k] = 0; order.Add(k); } count[k]++; }
                    foreach (int k in order.OrderByDescending(k => count[k]).Take(40))        // a stable sort: ties keep their order
                        info.BoneCount.Add(new KeyValuePair<string, int>(k < names.Count ? names[k] : k.ToString(), count[k]));
                }
                res.Add(info);
            }
            return res;
        }

        // ---- Which part of the game car each role goes to ------------------------------------------------------------
        const string Mech = @"chassis|subframe|engine|link_|shock|fuel|axle|exhaust|hub|wishbone|strut|spring|diff|driveshaft|transmission|suspension";
        const string Interior = @"^(interior|steering.*|dash.*|gas|brake|clutch|shifter.*|sunvisor.*|mirror_mount|handbrake|gear.*)$";
        static readonly Dictionary<string, int> Caps = new Dictionary<string, int> {
            { "paint", 50000 }, { "paintdoor", 45000 }, { "trim", 45000 }, { "interior", 45000 }, { "seats", 25000 }, { "doorinner", 30000 },
            { "glass", 8000 }, { "lens", 12000 }, { "lightinner", 8000 }, { "emissive", 3000 }, { "decal", 6000 } };

        static int Count(PartInfo p, string rx) { return p.BoneCount.Where(b => Regex.IsMatch(b.Key, rx)).Sum(b => b.Value); }
        static double Share(PartInfo p, string rx)
        {
            int total = p.BoneCount.Sum(b => b.Value);
            return Count(p, rx) / (double)(total == 0 ? 1 : total);
        }

        static string Largest(IEnumerable<PartInfo> cands, Func<PartInfo, double> key)
        {
            PartInfo best = null; double bv = 0;
            foreach (var p in cands)
            {
                double v = key(p);
                if (best == null || v > bv) { best = p; bv = v; }
            }
            return best == null ? null : best.Part;
        }

        static void Plan(List<PartInfo> parts, out Dictionary<string, string> roles, out List<string> keep, out Dictionary<string, int> budget)
        {
            var by = parts.ToDictionary(p => p.Local);
            Func<PartInfo, double> tris = p => p.Tris;
            var r = new Dictionary<string, string>();
            r["glass"] = Largest(parts.Where(p => p.Hash == "fa9cc069"), tris);
            r["lens"] = Largest(parts.Where(p => p.Hash == "389206d1"), tris);
            r["lightinner"] = Largest(parts.Where(p => p.Hash == "03b27476"), tris);
            r["emissive"] = Largest(parts.Where(p => p.Hash == "29648098"), tris) ?? r["lightinner"];
            var gen = parts.Where(p => IsGeneric(p.Hash) && p.Skinned).ToList();
            const string body = @"^(bodyshell|bumper_.*|bonnet.*|boot.*|wing_.*|door_[dp]side_[fr]|quarter.*|roof.*)$";
            PartInfo paint = by.ContainsKey("1.0") && IsGeneric(by["1.0"].Hash) ? by["1.0"] : null;
            r["paint"] = paint != null ? paint.Part : Largest(gen, p => Count(p, body));
            PartInfo trim = by.ContainsKey("1.1") && IsGeneric(by["1.1"].Hash) ? by["1.1"] : null;
            r["trim"] = trim != null ? trim.Part : r["paint"];
            if (r["paint"] == null) throw new Failure("سيارة اللعبة هذي ما فيها قطعة هيكل أقدر أركب عليها: اختر سيارة ثانية");
            var used = new HashSet<string> { r["paint"], r["trim"] };
            var keepSet = new HashSet<string>(parts.Where(p => p.Hash == "4d2b05e7").Select(p => p.Part));
            foreach (var p in gen)
                if (!used.Contains(p.Part) && Share(p, Mech) > 0.35 && p.Tris > 5000) keepSet.Add(p.Part);
            var free = gen.Where(p => !used.Contains(p.Part) && !keepSet.Contains(p.Part)).ToList();
            r["interior"] = Largest(free.Where(p => Share(p, Interior) > 0.5), p => Count(p, Interior)) ?? r["trim"];
            r["seats"] = Largest(free.Where(p => Share(p, @"^seat_") > 0.5 && p.Part != r["interior"]), tris) ?? r["interior"];
            r["doorinner"] = Largest(free.Where(p => Share(p, @"^doorcard_") > 0.5 && p.Part != r["interior"] && p.Part != r["seats"]), tris) ?? r["interior"];
            r["paintdoor"] = Largest(free.Where(p => paint != null && p.Shader == paint.Shader && Share(p, @"^(door_|boot|bonnet)") > 0.4 && !r.Values.Contains(p.Part)), tris) ?? r["paint"];
            foreach (string k in r.Keys.ToList()) if (r[k] == null) r[k] = r["trim"];
            // Logos and lettering (see-through pictures laid over the body) take a part of the see-through material
            // the lights' covers draw with, when the game car has one whose material is not the covers' own. A car
            // without one has no role "decal": those pieces are left out.
            PartInfo lens = parts.FirstOrDefault(p => p.Part == r["lens"] && p.Hash == "389206d1");
            string decal = lens == null ? null : Largest(parts.Where(p => p.Hash == "389206d1" && p.Uv && p.Skinned && p.Shader != lens.Shader), tris);
            if (decal != null) r["decal"] = decal;
            budget = new Dictionary<string, int>();
            foreach (var kv in r)
            {
                int now;
                budget.TryGetValue(kv.Value, out now);
                budget[kv.Value] = Math.Min(55000, Math.Max(now, Caps[kv.Key]));
            }
            roles = r;
            keep = keepSet.OrderBy(k => k, StringComparer.Ordinal).ToList();
        }

        // ---- Steps -----------------------------------------------------------------------------------------------
        // The model's units to metres: the factor that puts its wheelbase where a car's is.
        // The user's own word on the model's size (--size, in hundredths): some models are drawn bigger than the car.
        static double Size = 1.0;

        static string Over;
        static readonly Dictionary<string, string> Made = new Dictionary<string, string>();

        // The lines that say how a car was made: its model's file, the game car, and the user's own settings.
        static string MadeLines(string work, Dictionary<string, object> job, string carName)
        {
            var sb = new StringBuilder();
            try { sb.Append("source=" + Str(ReadJson(Path.Combine(work, "probe_result.json")), "source") + "\r\n"); } catch { }
            sb.Append("car=" + carName + "\r\n");
            if (job.ContainsKey("flip") && (bool)job["flip"]) sb.Append("flip=1\r\n");
            if (job.ContainsKey("size")) sb.Append("size=" + ((int)Math.Round(Num(job["size"]) * 100)).ToString() + "\r\n");
            foreach (var kv in Made) sb.Append(kv.Key + "=" + kv.Value + "\r\n");
            return sb.ToString();
        }

        static double RealScale(double wb)
        {
            foreach (double f in new[] { 1, 0.01, 100, 0.0254, 0.3048, 0.1, 10, 0.001, 1000 })
                if (wb * f >= 1.8 && wb * f <= 4.8) return f;
            return 1;
        }

        static CarModel Open(string source, out Measures m)
        {
            CarModel model = CarModel.Load(source, Say);
            if (model.Pieces.Count == 0) throw new Failure("ما في الملف أي مجسم");
            m = Roles.Study(model);
            return model;
        }

        // The full path, in the form Windows takes when it is longer than the old 260 character limit (a mod unpacked
        // into a folder named after its whole download title gets there).
        internal static string Long(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\")) return path;
                string full = Path.GetFullPath(path);
                return full.Length >= 240 ? @"\\?\" + full : full;
            }
            catch { return path; }
        }

        static void Probe(string source)
        {
            Game();
            source = Long(source);
            if (!File.Exists(source))
                throw new Failure(source.Length >= 240 ? "مسار الملف طويل وما انفتح: انقل مجلد الموتر لمكان اسمه أقصر وجرب" : "الملف مو موجود");
            string stem = Regex.Replace(Path.GetFileNameWithoutExtension(source), @"[^A-Za-z0-9_-]", "_");
            if (stem.Length > 40) stem = stem.Substring(0, 40);
            if (stem == "") stem = "car";
            string work = Path.Combine(WorkDir, stem);
            Directory.CreateDirectory(work);
            Say(5, "أفتح الموتر");
            Measures m;
            CarModel model = Open(source, out m);
            Say(60, "أصنف القطع");
            var roles = new Dictionary<string, object>();
            int triangles = 0;
            foreach (var p in model.Pieces)
            {
                roles[p.Role] = (roles.ContainsKey(p.Role) ? (int)roles[p.Role] : 0) + p.Tris;
                triangles += p.Tris;
            }
            double f = RealScale(m.Wheelbase);
            double wb = m.Wheelbase * f * Size, track = m.Track * f * Size;
            int doors = Math.Max(0, m.Doors);
            var cars = Cars();
            if (cars.Count == 0) throw new Failure("ما في قائمة سيارات (cars.json)");
            // The game cars, best fit first: by the check every one of them gets (size against the car's own body,
            // which the new one collides as, its wheels against the model's arches, the driver's place, the doors),
            // then by how near the axles are, which the game's wheels are moved to anyway.
            Facts facts = Check.Measure(model, m, false, (model.Kind == "gta5" ? 1.0 : f) * Size);
            var judged = new Dictionary<string, List<Note>>();
            foreach (var c in cars) judged[c.Name] = Check.Fit(facts, c, Check.FrontY(facts, c), true);
            Func<Car, double> far = c => Check.Cost(judged[c.Name]) + 0.15 * Math.Abs(c.Wb - wb) + 0.15 * Math.Abs(c.Track - track);
            var ranked = cars.OrderBy(far).ToList();
            var res = new Dictionary<string, object> {
                { "work", work }, { "source", Path.GetFullPath(source) }, { "kind", model.Kind },
                { "wheelbase", Math.Round(wb, 3) }, { "track", Math.Round(track, 3) }, { "triangles", triangles },
                { "doors", doors }, { "roles", roles }, { "front_low", m.FrontLow }, { "front_known", model.FrontKnown },
                { "facts", new Dictionary<string, object> { { "radius", Math.Round(facts.Radius, 3) }, { "arch", double.IsNaN(facts.Arch) ? -1 : Math.Round(facts.Arch, 3) }, { "front", Math.Round(facts.FrontOver, 3) }, { "rear", Math.Round(facts.RearOver, 3) },
                    { "half_width", Math.Round(facts.HalfWidth, 3) }, { "rise", Math.Round(facts.Rise, 3) },
                    { "seat_back", double.IsNaN(facts.SeatBack) ? -1 : Math.Round(facts.SeatBack, 3) }, { "seat_up", double.IsNaN(facts.SeatUp) ? -1 : Math.Round(facts.SeatUp, 3) } } },
                { "cars", ranked.Select(c => new Dictionary<string, object> { { "name", c.Name }, { "group", c.Group }, { "wb", c.Wb }, { "track", c.Track },
                    { "doors", c.Doors }, { "diff", Math.Round(Math.Abs(c.Wb - wb), 3) }, { "level", Check.Grade(judged[c.Name]) },
                    { "why", string.Join("، ", judged[c.Name].Where(n => n.Level == Check.Bad || n.Level == Check.Warn).Select(n => Check.NameOf(n.Tag)).Distinct().ToArray()) } }).ToList() } };
            WriteJson(Path.Combine(work, "probe_result.json"), res);
            Say(100, "خلصت الفحص");
            Result(res);
        }

        static readonly Dictionary<string, Color> RoleColour = new Dictionary<string, Color> {
            { "paint", Color.FromArgb(226, 88, 34) }, { "paintdoor", Color.FromArgb(226, 88, 34) }, { "trim", Color.FromArgb(52, 53, 60) },
            { "glass", Color.FromArgb(130, 120, 160, 190) }, { "lens", Color.FromArgb(236, 238, 242) }, { "lightinner", Color.FromArgb(245, 245, 245) },
            { "emissive", Color.FromArgb(214, 48, 48) }, { "seats", Color.FromArgb(70, 66, 74) }, { "interior", Color.FromArgb(92, 88, 92) }, { "decal", Color.FromArgb(235, 235, 240) },
            { "doorinner", Color.FromArgb(92, 88, 92) } };

        // Two ways to put a model on a game car. The usual one keeps the model's own size and moves the game car's
        // wheels to the model's axles (the wheels' bones in the car's files). When the game car's skeleton is not
        // one whose wheels can be moved, or with --stretch, the model is resized so its wheelbase is the game car's.
        static void Prep(string work, string carName, bool flip, bool stretch, double scale, bool quiet)
        {
            string game = Game();
            Car car = Cars().FirstOrDefault(c => c.Name == carName);
            if (car == null) throw new Failure("السيارة " + carName + " مو في القائمة");
            string probeFile = Path.Combine(work, "probe_result.json");
            if (!File.Exists(probeFile)) throw new Failure("مجلد العمل ناقص: افتح الموتر من جديد");
            string source = Str(ReadJson(probeFile), "source");
            if (!File.Exists(source)) throw new Failure("ملف الموتر انحذف أو انتقل: افتحه من جديد");
            if (!quiet) Say(2, "أطلع ملف " + carName + " من اللعبة");
            string name = Extract(game, car);
            if (!quiet) Say(8, "أعرف قطع " + carName);
            Stock stock = LoadStock(name);
            Dictionary<string, string> roles; List<string> keep; Dictionary<string, int> budget;
            List<PartInfo> stockParts = Parts(stock);
            Plan(stockParts, out roles, out keep, out budget);
            foreach (string k in budget.Keys.ToList()) budget[k] = (int)(budget[k] * scale);
            if (!quiet) Say(14, "أفتح الموتر");
            Measures m;
            CarModel model = Open(source, out m);
            bool frontLow = m.FrontLow != flip;
            double[] F = flip ? m.RearAxle : m.FrontAxle;
            double[] stockAxles = stretch ? null : Zft.Axles(stock.Res, stock.Drawable);
            double s, frontY = car.FrontY, rearY = car.FrontY - car.Wb, frontHalf = car.Track / 2, rearHalf = car.Track / 2;
            if (stockAxles != null)
            {
                // the model's own size; its axles as near the game car's as the cabin allows
                s = (model.Kind == "gta5" ? 1.0 : RealScale(m.Wheelbase)) * Size;
                double wb = m.Wheelbase * s, between = (stockAxles[0] + stockAxles[1]) / 2;
                frontY = between + wb / 2;
                Bone seat = Zft.Bones(stock.Res, stock.Drawable).FirstOrDefault(b => b.Name == "seat_dside_f");
                if (!double.IsNaN(m.SeatY) && seat != null && !flip)
                {
                    // the front seats of both on one line, so the driver sits in the model's seat
                    double behind = (F[1] - m.SeatY) * (frontLow ? -1 : 1) * s;
                    if (behind > 0.3 * wb && behind < 0.8 * wb) frontY = seat.Pos[1] + behind;
                }
                rearY = frontY - wb;
                frontHalf = Math.Max(0.45, Math.Min(1.3, (flip ? m.TrackRear : m.TrackFront) * s / 2));
                rearHalf = Math.Max(0.45, Math.Min(1.3, (flip ? m.TrackFront : m.TrackRear) * s / 2));
            }
            else s = car.Wb / m.Wheelbase;                  // the model's wheelbase made the game car's
            double t = (frontLow ? -1 : 1) * s;
            Facts facts = Check.Measure(model, m, flip, s);
            List<Note> notes = Check.Fit(facts, car, frontY, model.Kind != "gta5");
            if (!quiet) Say(30, "أشيل العجلات وأركب المقاس");
            model.Transform(new[] { t, 0, 0, -t * F[0], 0, t, 0, -t * F[1] + frontY, 0, 0, s, -s * F[2] + car.AxleZ });
            var centres = new List<double[]>();
            foreach (int sign in new[] { -1, 1 })
            {
                centres.Add(new[] { sign * frontHalf, frontY, car.AxleZ });
                centres.Add(new[] { sign * rearHalf, rearY, car.AxleZ });
            }
            double zone = m.Radius * s * 1.15;
            var pieces = new List<Piece>();
            // where the model has its number plates (the largest plate piece at each end): the game hangs its own
            // plate on a bone of the car, which goes there
            var plates = new Dictionary<string, double[]>(); var plateSize = new Dictionary<string, int>();
            foreach (var p in model.Pieces)
            {
                if (p.Role == "drop" && p.Verts > 0 && Regex.IsMatch(p.Material ?? "", "licenseplate"))
                {
                    double px, py, pz; p.Centre(out px, out py, out pz);
                    string end = py > 0 ? "plate_f" : "plate_r"; int had;
                    if (!plateSize.TryGetValue(end, out had) || p.Tris > had) { plateSize[end] = p.Tris; plates[end] = new[] { Math.Round(px, 3), Math.Round(py, 3), Math.Round(pz, 3) }; }
                    // (a front plate sits on the car's middle line: a piece that holds more than the plate does not say where)
                    if (plates.ContainsKey("plate_f") && Math.Abs(plates["plate_f"][0]) > 0.25) plates["plate_f"][0] = 0;
                }
                if (p.Role == "wheel" || p.Role == "drop" || !roles.ContainsKey(p.Role) || p.Tris == 0) continue;
                if (zone > 0)
                {
                    int step = Math.Max(1, p.Verts / 400), picked = 0, inside = 0;
                    for (int i = 0; i < p.Verts; i += step)
                    {
                        picked++;
                        foreach (var c in centres)
                        {
                            double dx = p.P[i * 3] - c[0], dy = p.P[i * 3 + 1] - c[1], dz = p.P[i * 3 + 2] - c[2];
                            if (dx * dx + dy * dy + dz * dz < zone * zone) { inside++; break; }
                        }
                    }
                    if (inside >= 0.97 * picked) continue;
                }
                pieces.Add(p);
            }
            if (pieces.Count == 0) throw new Failure("ما بقى من الموتر شي بعد شيل العجلات: أسماء القطع ما انعرفت");
            // A model's lamps keep the game car's light material (the one that glows) while they fit its light part.
            // The lamps of the model's extras (light bars, spot lamps), and whatever is over that part's room, are
            // drawn as trim with the model's own pictures instead of being crushed into that one part.
            if (model.Kind == "gta5" && model.Pictures != null && roles.ContainsKey("trim"))
            {
                // A rear lamp of a GTA V model is a flat face with the lamp's picture on it and no red glass over it:
                // in the game car's light material it would be a grey face. It is drawn with its picture, and the
                // lights of that lamp still start from it.
                LampSheet = !(roles.ContainsKey("emissive") && roles.ContainsKey("lightinner") && roles["emissive"] != null && roles["emissive"] != roles["lightinner"]);
                bool glowPart = roles.ContainsKey("emissive") && roles.ContainsKey("lightinner") && roles["emissive"] != null && roles["emissive"] != roles["lightinner"];
                foreach (var p in pieces.Where(q => q.Role == "lightinner"))
                {
                    string n = p.Name ?? ""; int dot = n.IndexOf('.'); if (dot >= 0) n = n.Substring(0, dot);
                    string kind = Lamps.Kind(n);
                    bool rear = kind == "stop" || kind == "rev" || (kind == "ind" && (n.EndsWith("_lr") || n.EndsWith("_rr")));
                    // (a game car with no glowing-picture part: the face stays a lamp, and the lamp part itself takes the
                    // model's pictures, LampSheet)
                    if (rear && glowPart && p.UV != null && model.Pictures.ContainsKey(p.Texture ?? "")) p.Role = "emissive";
                }
                int room = (int)(Caps["lightinner"] * scale), held = 0;
                foreach (var p in pieces.Where(q => q.Role == "lightinner").OrderBy(q => q.Tris).ToList())
                {
                    bool extra = Regex.IsMatch(p.Bone ?? "", @"^(extra|misc)_");
                    if (!extra && held + p.Tris <= room) { held += p.Tris; continue; }
                    if (p.UV != null && model.Pictures.ContainsKey(p.Texture ?? "")) p.Role = "trim";
                    else if (!extra) held += p.Tris;
                }
                // A sheet of glass laid over a lamp (the lamp's cover in a GTA V model, part of its window glass) would
                // be drawn as a window: dark, and over the lamp's picture and its glow. It is left out; the lamp's own
                // face shows.
                var lampBoxes = new List<double[]>();
                foreach (var p in pieces.Where(q => q.Role == "lightinner" || q.Role == "emissive"))
                {
                    var bx = new[] { 1e9, 1e9, 1e9, -1e9, -1e9, -1e9 };
                    for (int i = 0; i < p.Verts; i++) for (int a3 = 0; a3 < 3; a3++) { bx[a3] = Math.Min(bx[a3], p.P[i * 3 + a3] - 0.06); bx[3 + a3] = Math.Max(bx[3 + a3], p.P[i * 3 + a3] + 0.06); }
                    // (one lamp, not a piece that holds the lamps of both sides or all round the car)
                    if (p.Verts > 0 && bx[3] - bx[0] < 0.9 && bx[4] - bx[1] < 0.9 && bx[5] - bx[2] < 0.9) lampBoxes.Add(bx);
                }
                int covers = pieces.RemoveAll(p =>
                {
                    if (p.Role != "glass" || p.Rigid != null || p.Verts == 0) return false;
                    int inside = 0;
                    for (int i = 0; i < p.Verts; i++)
                        if (lampBoxes.Any(bx => p.P[i * 3] >= bx[0] && p.P[i * 3] <= bx[3] && p.P[i * 3 + 1] >= bx[1] && p.P[i * 3 + 1] <= bx[4] && p.P[i * 3 + 2] >= bx[2] && p.P[i * 3 + 2] <= bx[5])) inside++;
                    if (inside >= 0.7 * p.Verts && !quiet) Console.Error.WriteLine("lamp cover: " + p.Name + " " + p.Tris);
                    return inside >= 0.7 * p.Verts;
                });
                if (covers > 0 && !quiet) Console.Error.WriteLine("lamp covers left out: " + covers);
            }
            if (!quiet) Say(36, "أنقل صور الموتر");
            bool pictures = Pictures(work, model, pieces);
            pieces.RemoveAll(p => p.Role == "decal" && p.Image < 0);       // a logo without its picture is a blank patch
            if (pictures) notes.Add(new Note { Level = Check.Good, Tag = "pictures" });
            else if (model.Kind == "gta5") notes.Add(new Note { Level = Check.Info, Tag = "pictures",
                Text = "صور الموتر: ما لقيت ملف صوره (.ytd) جنبه، فالتفاصيل والداخلية بتطلع بشكل سيارة اللعبة. حط الملف جنب الموتر وأعد" });
            if (!quiet) Say(40, "أوزع القطع وأخففها");
            var load = new Dictionary<string, int>();
            foreach (var p in pieces)
            {
                p.Part = roles[p.Role];
                if (p.Role == "interior" || p.Role == "seats") p.Rigid = null;
                load[p.Part] = (load.ContainsKey(p.Part) ? load[p.Part] : 0) + p.Tris;
            }
            if (pictures) Spread(pieces, stockParts, roles, keep, load, budget, scale);
            notes.AddRange(Parts(model, pieces, stock, car, load, budget, stockAxles == null,
                stockAxles != null && (facts.Radius > 0 && (Math.Abs(frontHalf - (flip ? m.TrackRear : m.TrackFront) * s / 2) > 1e-6 || Math.Abs(rearHalf - (flip ? m.TrackFront : m.TrackRear) * s / 2) > 1e-6))));
            int done = 0, all = pieces.Sum(p => p.Tris);
            foreach (var p in pieces)
            {
                int b = budget.ContainsKey(p.Part) ? budget[p.Part] : 20000;
                double ratio = Math.Min(1.0, b / (double)Math.Max(1, load[p.Part]));
                int before = p.Tris;
                if (ratio < 0.999) Simplify.Reduce(p, (int)(p.Tris * ratio));
                done += before;
                if (!quiet && before > 4000) Say(40 + (int)(30.0 * done / all), "أوزع القطع وأخففها");
            }
            SaveMesh(Path.Combine(work, "model.mesh"), pieces);
            var partTris = new Dictionary<string, object>();
            foreach (var p in pieces) partTris[p.Part] = (partTris.ContainsKey(p.Part) ? (int)partTris[p.Part] : 0) + p.Tris;
            WriteJson(Path.Combine(work, "parts.json"), partTris);
            var job = new Dictionary<string, object> {
                { "car", carName }, { "name", name }, { "wheelbase", car.Wb }, { "track", car.Track }, { "front_axle_y", car.FrontY }, { "axle_z", car.AxleZ },
                { "box", new[] { car.Lo, car.Hi } }, { "roles", roles }, { "keep", keep }, { "budget", budget }, { "flip", flip }, { "scale", scale }, { "stretch", stretch }, { "size", Size } };
            if (stockAxles != null) job["axles"] = new[] { frontY, rearY, frontHalf, rearHalf };
            // (a car that hangs a plate at an end and a model with none there: the plate starts where the game car's is)
            foreach (Bone pb in Zft.Bones(stock.Res, stock.Drawable))
                if ((pb.Name == "plate_f" || pb.Name == "plate_r") && !plates.ContainsKey(pb.Name)) plates[pb.Name] = new[] { Math.Round(pb.Pos[0], 3), Math.Round(pb.Pos[1], 3), Math.Round(pb.Pos[2], 3) };
                else if (pb.Name == "plate_f" || pb.Name == "plate_r") job[pb.Name + "_own"] = true;
            foreach (var kv in plates) job[kv.Key] = kv.Value;
            // where the model's own hinges are, now that it stands on the game car (Hinge.cs)
            if (model.Bones != null)
            {
                var hinges = new Dictionary<string, object>();
                foreach (var kv in model.Bones) if (Hinge.Hinged.IsMatch(kv.Key)) hinges[kv.Key] = kv.Value.Select(v => Math.Round(v, 4)).ToArray();
                if (hinges.Count > 0) job["bones"] = hinges;
            }
            WriteJson(Path.Combine(work, "job.json"), job);
            // (Check.Shape, the warning about a body standing over the game car's collision shape, is not asked any
            // more: the shape is fitted to the body, Collide.cs)
            if (quiet) return;
            // what the window draws: the new body in the colours of its roles, what stays of the game car, the game's
            // wheels where they will be and as large as they are, and the ground under them
            Say(75, "أجهز المعاينة");
            var solids = new List<Solid>();
            var kept = new HashSet<string>(keep);
            // what stays of the game car comes first, as it stands in the game car: the window lowers the engine
            // room itself (Bay.cs), by what the bonnets ask for and by the user's own change
            List<Bone> stockBones = Zft.Bones(stock.Res, stock.Drawable);
            BayPlan bay = Bay.Plan(stock.Parts.Select(gp => gp.Value), stockBones, pieces);
            var bayParts = new List<KeyValuePair<double, byte[]>>();
            // one solid for each group of pieces (Bay.Group) of each kept part, so the window can hide what the user
            // takes out; keptNames names them in the solids' order
            var keptNames = new List<string>();
            var pieceNumbers = new Dictionary<string, int>(); var piecePoints = new Dictionary<string, List<double>>();
            var droppedWas = Bay.Dropped;
            Bay.Dropped = new HashSet<string>();                    // the picture holds them all
            foreach (var gp in stock.Parts)
            {
                Part sp = gp.Value;
                if (sp.Count == 0 || !kept.Contains(gp.Key.Key)) continue;
                int[] tris = Bay.Machinery(sp, stockBones) ?? sp.Tris;
                double[] normals = Filler.StockNormals(sp) ?? Normals.OfFaces(sp.Points, sp.Tris);
                int[] bb = sp.BonesAny();
                byte[] kinds = bb == null || bay == null ? new byte[sp.Count] : bay.Kinds(sp, bb);
                double top = bay == null ? 0 : BayPlan.Top(sp, kinds);
                var groups = new Dictionary<string, List<int>>(); var order = new List<string>();
                string[] pieceKeys = Bay.PieceKeys(sp, tris, bb, stockBones, pieceNumbers);
                for (int ti = 0; ti + 2 < tris.Length; ti += 3)
                {
                    string g = pieceKeys[ti / 3];
                    if (!groups.ContainsKey(g)) { groups[g] = new List<int>(); order.Add(g); }
                    groups[g].Add(tris[ti]); groups[g].Add(tris[ti + 1]); groups[g].Add(tris[ti + 2]);
                }
                foreach (string g in order)
                {
                    var map = new Dictionary<int, int>(); var P = new List<double>(); var N = new List<double>(); var K = new List<byte>(); var T = new List<int>();
                    foreach (int v in groups[g])
                    {
                        int to;
                        if (!map.TryGetValue(v, out to))
                        {
                            map[v] = to = map.Count;
                            for (int a = 0; a < 3; a++) { P.Add(sp.Points[v * 3 + a]); N.Add(normals[v * 3 + a]); }
                            K.Add(kinds[v]);
                        }
                        T.Add(to);
                    }
                    solids.Add(new Solid { Colour = Color.FromArgb(58, 60, 68), P = P.ToArray(), N = N.ToArray(), T = T.ToArray() });
                    keptNames.Add(g);
                    if (!piecePoints.ContainsKey(g)) piecePoints[g] = new List<double>();
                    piecePoints[g].AddRange(P);
                    if (bay != null) bayParts.Add(new KeyValuePair<double, byte[]>(top, K.ToArray()));
                }
            }
            Bay.SavePieces(Path.Combine(work, "pieces.bin"), piecePoints);
            Bay.Dropped = droppedWas;
            // the whole game car as it is, for the window to show before the new body goes on it
            var whole = new List<Solid>();
            foreach (var gp in stock.Parts)
            {
                Part sp = gp.Value;
                if (sp.Count == 0 || sp.Tris == null || sp.Tris.Length == 0) continue;
                bool glass = roles.ContainsKey("glass") && roles["glass"] == gp.Key.Key;
                whole.Add(new Solid { Colour = glass ? Color.FromArgb(90, 150, 190, 220) : kept.Contains(gp.Key.Key) ? Color.FromArgb(120, 124, 138) : Color.FromArgb(176, 180, 194),
                    P = sp.Points, N = Filler.StockNormals(sp) ?? Normals.OfFaces(sp.Points, sp.Tris), T = sp.Tris });
            }
            string wholePath = Path.Combine(work, "stock.mesh");
            Solid.Save(wholePath, whole);
            string bayPath = Path.Combine(work, "bay.bin");
            if (bay != null) Bay.Save(bayPath, bay, bayParts); else if (File.Exists(bayPath)) File.Delete(bayPath);
            double wheel = car.WheelR > 0.2 ? car.WheelR : m.Radius * s > 0.2 && m.Radius * s < 0.7 ? m.Radius * s : 0.4;
            Note wheelNote = notes.FirstOrDefault(n => n.Tag == "wheels");
            Color rim = wheelNote == null || wheelNote.Level == Check.Good ? Color.FromArgb(168, 170, 178)
                : wheelNote.Level == Check.Bad ? Color.FromArgb(240, 84, 84) : Color.FromArgb(255, 186, 64);
            foreach (var c in centres) solids.AddRange(Wheel(c, wheel, rim));
            // a driver where the game puts one: on the game car's seat, whatever the new body is
            Bone seatBone = Zft.Bones(stock.Res, stock.Drawable).FirstOrDefault(b => b.Name == "seat_dside_f");
            if (seatBone != null)
            {
                Note driver = notes.FirstOrDefault(n => n.Tag == "driver");
                Color skin = driver == null || driver.Level == Check.Good ? Color.FromArgb(226, 206, 172)
                    : driver.Level == Check.Bad ? Color.FromArgb(240, 84, 84) : Color.FromArgb(255, 186, 64);
                double[] at = seatBone.Pos;
                solids.Add(Ball(new[] { at[0], at[1] + 0.02, at[2] + 0.63 }, new[] { 0.1, 0.11, 0.11 }, skin));         // head: its top 74 cm over the seat
                solids.Add(Ball(new[] { at[0], at[1] - 0.04, at[2] + 0.28 }, new[] { 0.19, 0.12, 0.27 }, skin));        // body
            }
            int modelFrom = solids.Count;                           // the new body's solids come last
            foreach (var p in pieces)
                solids.Add(new Solid { Colour = p.Fault ? Color.FromArgb(240, 70, 70) : RoleColour.ContainsKey(p.Role) ? RoleColour[p.Role] : Color.FromArgb(77, 230, 77),
                    P = p.P, N = p.N ?? Normals.OfFaces(p.P, p.T), T = p.T,
                    // the window draws it with its own picture, and the painted pieces in the colour picked there
                    UV = p.Fault || p.UV == null || p.OnSheet || p.Image < 0 ? null : p.UV.Select(v => (float)v).ToArray(), Tex = p.Fault ? -1 : p.Image,
                    Kind = p.Fault ? (byte)0 : p.Role == "paint" || p.Role == "paintdoor" ? Solid.Paint : p.Role == "glass" ? Solid.Glass
                        : p.Role == "lens" || p.Role == "lightinner" || p.Role == "emissive" ? Solid.Lamp : p.Role == "decal" ? Solid.Holes : (byte)0 });
            // the picture frames the bulk of the car: a thin aerial does not make it small
            double[] lo = new double[3], hi = new double[3];
            for (int a = 0; a < 3; a++)
            {
                var vals = new List<double>();
                foreach (var p in pieces)
                    for (int i = a; i < p.P.Length; i += 3 * Math.Max(1, p.Verts / 2000)) vals.Add(p.P[i]);
                vals.Sort();
                lo[a] = vals[(int)(vals.Count * 0.004)]; hi[a] = vals[(int)(vals.Count * 0.996)];
            }
            double ground = car.AxleZ - wheel;
            lo[2] = Math.Min(lo[2], ground);
            string viewPath = Path.Combine(work, "preview.mesh");
            Solid.Save(viewPath, solids);
            string hitPath = WriteHit(work, stock, pieces, car.FrontY, car.FrontY - car.Wb, stockAxles != null ? frontY : car.FrontY, stockAxles != null ? rearY : car.FrontY - car.Wb);
            Note sizeNote = notes.FirstOrDefault(n => n.Tag == "size");
            Say(100, "خلصت التجهيز");
            Result(new Dictionary<string, object> { { "view", viewPath }, { "bay", bay != null ? bayPath : "" }, { "collide", hitPath }, { "stock", wholePath }, { "kept", keptNames.ToArray() }, { "model_from", modelFrom }, { "frame", new[] { lo, hi } }, { "ground", ground },
                { "box", new[] { car.Lo, car.Hi } }, { "size", sizeNote == null ? Check.Good : sizeNote.Level },
                { "check", Check.Report(notes, carName) }, { "roles", roles }, { "keep", keep }, { "parts", partTris } });
        }

        static readonly Dictionary<string, string> RoleName = new Dictionary<string, string> {
            { "paint", "الهيكل" }, { "paintdoor", "الأبواب" }, { "trim", "البلاستيك والإكسسوارات" }, { "interior", "الداخلية" }, { "seats", "الكراسي" },
            { "doorinner", "بطانة الأبواب" }, { "glass", "الزجاج" }, { "lens", "الأنوار" }, { "lightinner", "الأنوار" }, { "emissive", "الأنوار" } };
        static readonly Dictionary<string, string> PanelName = new Dictionary<string, string> {
            { "door_dside_f", "باب السواق" }, { "door_pside_f", "باب الراكب" }, { "door_dside_r", "الباب الخلفي جهة السواق" },
            { "door_pside_r", "الباب الخلفي جهة الراكب" }, { "bonnet", "الكبوت" }, { "boot", "الشنطة" }, { "door", "الأبواب" } };

        // What the check can tell only with the game car's file open: what the model's pieces are, how much of their
        // detail the car's parts hold, and whether its doors, bonnet and boot have a bone of the car to move on.
        static List<Note> Parts(CarModel model, List<Piece> pieces, Stock stock, Car car, Dictionary<string, int> load, Dictionary<string, int> budget, bool stretched, bool clamped)
        {
            var notes = new List<Note>();
            int paint = pieces.Where(p => p.Role == "paint" || p.Role == "paintdoor").Sum(p => p.Tris), glass = pieces.Where(p => p.Role == "glass").Sum(p => p.Tris);
            if (paint == 0)
                notes.Add(new Note { Level = Check.Bad, Tag = "paint", Cost = 1, Text = "ما عرفت قطع الصبغ من أسماء الملف: الموتر يطلع كله بلون البلاستيك وما ياخذ لون الكراج" });
            else if (glass == 0)
                notes.Add(new Note { Level = Check.Warn, Tag = "paint", Cost = 0.3, Text = "ما عرفت الزجاج من أسماء الملف: القزاز يطلع مو شفاف" });
            else notes.Add(new Note { Level = Check.Good, Tag = "paint" });
            // detail: the part that loses the most
            string worst = null; double least = 1;
            foreach (var kv in load)
            {
                if (kv.Value < 3000) continue;
                double r = Math.Min(1.0, (budget.ContainsKey(kv.Key) ? budget[kv.Key] : 20000) / (double)kv.Value);
                if (r < least) { least = r; worst = kv.Key; }
            }
            if (least >= 0.12) notes.Add(new Note { Level = Check.Good, Tag = "detail" });
            else
            {
                // a part cut to a small share is a fault only when little is left of it: a cabin of half a million
                // triangles cut to 45 thousand still looks whole
                int left = budget.ContainsKey(worst) ? budget[worst] : 20000;
                string role = pieces.Where(p => p.Part == worst).GroupBy(p => p.Role).OrderByDescending(g => g.Sum(p => p.Tris)).First().Key;
                string what = RoleName.ContainsKey(role) ? RoleName[role] : "قطع";
                string level = left >= 30000 ? Check.Info : least < 0.04 ? Check.Bad : Check.Warn;
                notes.Add(new Note { Level = level, Tag = "detail", Cost = level == Check.Info ? 0 : 0.3 - least,
                    Text = what + " في الموتر ثقيلة (" + (load[worst] / 1000) + " ألف مثلث): تتخفف إلى " + (left / 1000) + " ألف"
                        + (level == Check.Info ? "، وما يبان إلا من قريب" : level == Check.Bad ? "، ويبان عليها" : "، وممكن يبان عليها") });
            }
            // doors, bonnet and boot: a piece that has no bone of the car to move on stays shut
            var bones = Zft.Bones(stock.Res, stock.Drawable);
            var used = new HashSet<int>();
            foreach (var gp in stock.Parts)
            {
                int[] bb = gp.Value.BonesAny();
                if (bb != null) foreach (int k in bb) used.Add(k);
            }
            Func<string, bool> carried = name =>
            {
                int bone = bones.FindIndex(x => x.Name == name);
                if (bone < 0) return false;
                foreach (int u in used)
                    for (int x = u, hops = 0; x >= 0 && x < bones.Count && hops < 8; x = bones[x].Parent, hops++) if (x == bone) return true;
                return false;
            };
            var shut = new List<string>(); bool front = false;
            foreach (var p in pieces)
            {
                if (string.IsNullOrEmpty(p.Rigid)) continue;
                string name = p.Rigid.StartsWith("bone:") ? p.Rigid.Substring(5) : p.Rigid;
                bool ok = p.Rigid.StartsWith("bone:") ? carried(name) || (Fitting.Window.IsMatch(name) && carried(Fitting.DoorOf(name)))
                    : name == "door" ? bones.Any(x => Regex.IsMatch(x.Name, @"^door_[dp]side_[fr]$") && carried(x.Name)) : carried(name) || carried(name + "_mesh");
                if (ok) continue;
                p.Fault = true;
                if (name == "door" || name.EndsWith("side_f")) front = true;
                string label = PanelName.ContainsKey(name) ? PanelName[name] : name;
                if (!shut.Contains(label)) shut.Add(label);
            }
            // a front door that stays shut is a fault; a rear door, the bonnet or the boot only worth saying
            if (shut.Count > 0)
                notes.Add(new Note { Level = front ? Check.Warn : Check.Info, Tag = "moving", Cost = 0.2 * shut.Count,
                    Text = "تبقى مسكّرة لأن ما لها مكان في " + car.Name + " (الأحمر في الصورة): " + string.Join("، ", shut.ToArray()) });
            else notes.Add(new Note { Level = Check.Good, Tag = "moving" });
            if (clamped)
                notes.Add(new Note { Level = Check.Warn, Tag = "wheels", Cost = 0.3, Text = "عرض عجلات الموتر برا اللي تتحمله اللعبة: العجلات ما تجي في مكانها بالضبط" });
            if (stretched)
                notes.Add(new Note { Level = Check.Warn, Tag = "size", Cost = 0.3, Text = "عجلات " + car.Name + " ما تنتقل: الموتر انمط على مقاسها بدل مقاسه الحقيقي" });
            if (!model.FrontKnown)
                notes.Add(new Note { Level = Check.Info, Tag = "front", Text = "الملف ما يقول وين قدام الموتر: إذا طلع مقلوب في الصورة اضغط «اقلب»" });
            return notes;
        }

        // A rounded lump: the driver's head, the driver's body.
        static Solid Ball(double[] c, double[] r, Color colour)
        {
            const int rings = 10, around = 16;
            var P = new List<double>(); var N = new List<double>(); var T = new List<int>();
            for (int i = 0; i <= rings; i++)
                for (int j = 0; j < around; j++)
                {
                    double a = Math.PI * i / rings, b = 2 * Math.PI * j / around;
                    double x = Math.Sin(a) * Math.Cos(b), y = Math.Sin(a) * Math.Sin(b), z = Math.Cos(a);
                    P.Add(c[0] + r[0] * x); P.Add(c[1] + r[1] * y); P.Add(c[2] + r[2] * z);
                    N.Add(x); N.Add(y); N.Add(z);
                }
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < around; j++)
                {
                    int a0 = i * around + j, a1 = i * around + (j + 1) % around, b0 = a0 + around, b1 = a1 + around;
                    T.AddRange(new[] { a0, b0, a1, a1, b0, b1 });
                }
            return new Solid { Colour = colour, P = P.ToArray(), N = N.ToArray(), T = T.ToArray() };
        }

        // A plain wheel, for the preview.
        static List<Solid> Wheel(double[] c, double radius, Color rim)
        {
            const int n = 32;
            var res = new List<Solid>();
            double half = radius * 0.32;
            foreach (double r in new[] { radius, radius * 0.62, radius * 0.16 })
            {
                var P = new List<double>(); var T = new List<int>();
                for (int i = 0; i < n; i++)
                    foreach (double dx in new[] { -half, half })
                    {
                        P.Add(c[0] + dx); P.Add(c[1] + r * Math.Cos(i * 2 * Math.PI / n)); P.Add(c[2] + r * Math.Sin(i * 2 * Math.PI / n));
                    }
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    T.AddRange(new[] { i * 2, j * 2, i * 2 + 1, j * 2, j * 2 + 1, i * 2 + 1 });
                    if (i > 0 && i < n - 1) { T.AddRange(new[] { 0, i * 2, j * 2 }); T.AddRange(new[] { 1, j * 2 + 1, i * 2 + 1 }); }
                }
                res.Add(new Solid { Colour = r == radius ? Color.FromArgb(30, 30, 34) : r > radius * 0.5 ? rim : Color.FromArgb(40, 40, 46), P = P.ToArray(), T = T.ToArray() });
                half *= 1.03;
            }
            return res;
        }

        // The fitted pieces, kept between the two steps.
        // ---- The model's own pictures ----------------------------------------------------------------------------
        // The roles drawn with the model's own pictures: all but the paint (it takes the garage's colour), the glass
        // and the lights (they keep the game's own materials).
        static readonly HashSet<string> PicturedRoles = new HashSet<string> { "trim", "interior", "seats", "doorinner", "emissive" };
        // The game car's lamp part is drawn with the model's pictures too (set when the model is fitted): its lamp
        // faces then show the model's lamps and light up by the game's own lamp material.
        static bool LampSheet;
        static class Pictured { public static bool Contains(string role) { return PicturedRoles.Contains(role) || (LampSheet && role == "lightinner"); } }

        // Gives every piece of those roles the number of the picture it draws with, and puts the pictures in the work
        // folder (tex\<number>.pic). A piece with no picture to read gets a small one of one colour: its texture's
        // mean colour, or a dark grey. False when the model brings no pictures (the parts keep the game's look).
        static bool Pictures(string work, CarModel model, List<Piece> pieces)
        {
            string dir = Path.Combine(work, "tex");
            if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, "*.pic")) File.Delete(f);
            if (model.Kind != "gta5" || model.Pictures == null) return false;
            Directory.CreateDirectory(dir);
            var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var plain = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            var list = new StringBuilder();              // tex\list.txt: what each number is, for looking into a conversion
            // how the model lays each picture over and over: its triangles, those that cover more than a turn and a
            // half of it, and those that cover more turns than the sheet gives a picture (Sheet's four)
            var laid = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pieces)
            {
                if (p.UV == null || !Pictured.Contains(p.Role) || string.IsNullOrEmpty(p.Texture)) continue;
                int[] n;
                if (!laid.TryGetValue(p.Texture, out n)) laid[p.Texture] = n = new int[3];
                for (int t = 0; t + 2 < p.T.Length; t += 3)
                {
                    double widest = 0;
                    for (int a = 0; a < 2; a++)
                    {
                        double x = p.UV[p.T[t] * 2 + a], y = p.UV[p.T[t + 1] * 2 + a], z = p.UV[p.T[t + 2] * 2 + a];
                        widest = Math.Max(widest, Math.Max(x, Math.Max(y, z)) - Math.Min(x, Math.Min(y, z)));
                    }
                    n[0]++;
                    if (widest > 1.5) n[1]++;
                    if (!(widest <= 4.08)) n[2]++;
                }
            }
            foreach (var p in pieces)
            {
                bool decal = p.Role == "decal";
                if (!decal && !Pictured.Contains(p.Role)) continue;
                string tex = p.Texture ?? "", key = null; Pic pic = null;
                Func<Pic> get;
                if (p.UV != null && tex != "" && (decal || !plain.ContainsKey(tex)) && model.Pictures.TryGetValue(tex, out get))
                {
                    // (a logo's picture keeps its see-through pixels; the others are made solid)
                    key = (decal ? "a:" : "t:") + tex;
                    if (!index.ContainsKey(key))
                    {
                        pic = get();
                        if (pic == null) { key = null; model.Pictures.Remove(tex); }
                        else
                        {
                            while (pic.W > 1024 || pic.H > 1024) pic = pic.Half();
                            if (!decal) pic.Solid();
                            // A picture of one colour needs no room on the sheet: its colour will do. So does a
                            // faint pattern laid over and over (a grain, a weave: every turn of it would take
                            // room from the pictures that show something), and a picture laid over more times
                            // than the sheet can give it.
                            double rough = decal ? 255 : pic.Rough();
                            int[] n;
                            if (!laid.TryGetValue(tex, out n)) n = new[] { 1, 0, 0 };
                            double often = n[1] / (double)Math.Max(1, n[0]), far = n[2] / (double)Math.Max(1, n[0]);
                            list.AppendLine(string.Format(CultureInfo.InvariantCulture, "   {0}: {1} x {2}, strays {3:0.0} from its mean colour, laid over and over by {4:0.00} of its triangles, too often by {5:0.00}", tex, pic.W, pic.H, rough, often, far));
                            if (!decal && (rough < 3.5 || far > 0.2 || (often > 0.3 && rough < 16))) { plain[tex] = pic.Mean(); key = null; pic = null; }
                        }
                    }
                }
                if (key == null && decal) continue;
                if (key == null)
                {
                    double[] c;
                    if (plain.TryGetValue(tex, out c)) { }
                    else if (tex == "" || model.Textures == null || !model.Textures.TryGetValue(tex, out c)) c = p.Role == "trim" ? new[] { 0.09, 0.09, 0.10 } : new[] { 0.13, 0.13, 0.14 };
                    key = string.Format("c:{0:0.00} {1:0.00} {2:0.00}", c[0], c[1], c[2]);
                    if (!index.ContainsKey(key)) pic = Pic.Colour(c[0], c[1], c[2]);
                }
                int at;
                if (!index.TryGetValue(key, out at))
                {
                    at = index.Count; index[key] = at;
                    pic.Save(Path.Combine(dir, at + ".pic"));
                    list.AppendLine(at + " " + key + " " + pic.W + " x " + pic.H);
                }
                p.Image = at;
            }
            File.WriteAllText(Path.Combine(dir, "list.txt"), list.ToString(), new UTF8Encoding(false));
            return index.Count > 0;
        }

        // Pieces drawn with the model's pictures are not tied to one part of the game car, as the others are by
        // their material. A part with more of them than it can hold hands whole pieces to the parts nothing else
        // uses, so less of their detail is cut away; and where they share a part with pieces of another kind (a game
        // car with no trim part of its own), they leave it.
        static void Spread(List<Piece> pieces, List<PartInfo> parts, Dictionary<string, string> roles, List<string> keep,
                           Dictionary<string, int> load, Dictionary<string, int> budget, double scale)
        {
            var taken = new HashSet<string>(roles.Values);
            foreach (string k in keep) taken.Add(k);
            var spare = new Queue<string>(parts.Where(p => IsGeneric(p.Hash) && p.Skinned && p.Uv && !taken.Contains(p.Part)).OrderByDescending(p => p.Verts).Select(p => p.Part));
            int cap = (int)(45000 * scale);
            foreach (string part in pieces.Where(p => p.Image >= 0 && p.Role != "decal").Select(p => p.Part).Distinct().ToList())
            {
                var mine = pieces.Where(p => p.Part == part && p.Image >= 0).OrderByDescending(p => p.Tris).ToList();
                int others = pieces.Where(p => p.Part == part && p.Image < 0).Sum(p => p.Tris), own = mine.Sum(p => p.Tris);
                int room = budget.ContainsKey(part) ? budget[part] : cap;
                bool mixed = others > 0;
                if (!mixed && own <= room) continue;
                // the parts they are dealt over: this one (unless shared), then free ones while the load asks for more
                var bins = new List<string>(); var size = new List<int>();
                if (!mixed) { bins.Add(part); size.Add(room); }
                int need = own - (mixed ? 0 : room);
                while (spare.Count > 0 && (bins.Count == 0 || need > 0) && bins.Count < mine.Count)
                {
                    bins.Add(spare.Dequeue()); size.Add(cap);
                    need -= cap;
                }
                if (bins.Count == 0 || (bins.Count == 1 && bins[0] == part)) continue;
                var held = new int[bins.Count];
                foreach (var p in mine)
                {
                    int best = 0;
                    for (int i = 1; i < bins.Count; i++) if (held[i] / (double)size[i] < held[best] / (double)size[best]) best = i;
                    held[best] += p.Tris;
                    p.Part = bins[best];
                }
                load[part] = others + (mixed ? 0 : held[0]);
                for (int i = mixed ? 0 : 1; i < bins.Count; i++) { load[bins[i]] = held[i]; budget[bins[i]] = size[i]; }
            }
        }

        static void SaveMesh(string path, List<Piece> pieces)
        {
            using (var w = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write), Encoding.UTF8))
            {
                w.Write(0x32465A43); w.Write(pieces.Count);
                foreach (var p in pieces)
                {
                    w.Write(p.Name ?? ""); w.Write(p.Part ?? ""); w.Write(p.Rigid ?? ""); w.Write(p.Role ?? "");
                    Blob(w, p.P, p.P.Length * 8);
                    w.Write(p.N != null);
                    if (p.N != null) Blob(w, p.N, p.N.Length * 8);
                    Blob(w, p.T, p.T.Length * 4);
                    w.Write(p.Image);
                    w.Write(p.UV != null);
                    if (p.UV != null) Blob(w, p.UV, p.UV.Length * 8);
                }
            }
        }

        static void Blob(BinaryWriter w, Array a, int bytes)
        {
            var b = new byte[bytes];
            Buffer.BlockCopy(a, 0, b, 0, bytes);
            w.Write(bytes); w.Write(b);
        }

        internal static List<Piece> LoadMesh(string path)
        {
            if (!File.Exists(path)) throw new Failure("مجلد العمل ناقص: جهّز الموتر من جديد");
            var res = new List<Piece>();
            using (var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read), Encoding.UTF8))
            {
                if (r.ReadInt32() != 0x32465A43) throw new Failure("ملف العمل قديم: جهّز الموتر من جديد");
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    var p = new Piece { Name = r.ReadString(), Part = r.ReadString(), Rigid = r.ReadString(), Role = r.ReadString() };
                    if (p.Rigid == "") p.Rigid = null;
                    byte[] b = r.ReadBytes(r.ReadInt32());
                    p.P = new double[b.Length / 8]; Buffer.BlockCopy(b, 0, p.P, 0, b.Length);
                    if (r.ReadBoolean())
                    {
                        b = r.ReadBytes(r.ReadInt32());
                        p.N = new double[b.Length / 8]; Buffer.BlockCopy(b, 0, p.N, 0, b.Length);
                    }
                    b = r.ReadBytes(r.ReadInt32());
                    p.T = new int[b.Length / 4]; Buffer.BlockCopy(b, 0, p.T, 0, b.Length);
                    p.Image = r.ReadInt32();
                    if (r.ReadBoolean())
                    {
                        b = r.ReadBytes(r.ReadInt32());
                        p.UV = new double[b.Length / 8]; Buffer.BlockCopy(b, 0, p.UV, 0, b.Length);
                    }
                    res.Add(p);
                }
            }
            return res;
        }

        static Piece Copy(Piece p)
        {
            return new Piece { Name = p.Name, Material = p.Material, Texture = p.Texture, Bone = p.Bone, Role = p.Role, Rigid = p.Rigid, Image = p.Image, OnSheet = p.OnSheet,
                               P = (double[])p.P.Clone(), N = p.N == null ? null : (double[])p.N.Clone(), UV = p.UV == null ? null : (double[])p.UV.Clone(), T = (int[])p.T.Clone() };
        }

        // One of the car's other files (name_mid: the car from a few metres, with a second level of detail inside;
        // name: the car from far away) with the new body in it, lighter the further the level, and the wheels' bones
        // moved. A level whose body part also holds the wheels (the far file) keeps the game's own shape. False when
        // nothing of the file changed.
        static bool Further(string name, string path, List<Piece> source, double[] axles, double midY, StringBuilder log, Texturing tex, Cage cage,
                            Dictionary<string, double[]> hinges)
        {
            double[] share = { 0.5, 0.12, 0.05, 0.03 };
            for (int tries = 0; ; tries++)
            {
                Stock o = LoadStock(name);
                bool moved = axles != null && Zft.MoveAxles(o.Data, o.Virt, axles[0], axles[1], axles[2], axles[3]);
                var pieces = new List<Piece>(); var keep = new HashSet<string>(); var flat = new List<FlatSpec>();
                for (int lod = 0; lod < 4; lod++)
                {
                    List<PartInfo> parts = Parts(o, lod);
                    if (parts.Count == 0) continue;
                    Dictionary<string, string> roles = null; List<string> kept = null; Dictionary<string, int> budget = null;
                    try { Plan(parts, out roles, out kept, out budget); } catch (Failure) { roles = null; }
                    PartInfo body = roles == null ? null : parts.First(p => p.Part == roles["paint"]);
                    if (body == null || Share(body, @"^wheel_") > 0.03)
                    {
                        foreach (var p in parts) keep.Add(p.Part);
                        continue;
                    }
                    foreach (string k in kept) keep.Add(k);
                    var mine = new List<Piece>(); var load = new Dictionary<string, int>();
                    foreach (var q in source)
                    {
                        if (q.Role == null || !roles.ContainsKey(q.Role)) continue;
                        Piece c = Copy(q);
                        c.Part = roles[c.Role];
                        mine.Add(c);
                        load[c.Part] = (load.ContainsKey(c.Part) ? load[c.Part] : 0) + c.Tris;
                    }
                    foreach (var c in mine)
                    {
                        double ratio = Math.Min(1.0, budget[c.Part] * share[lod] * Math.Pow(0.6, tries) / Math.Max(1, load[c.Part]));
                        if (ratio < 0.999) Simplify.Reduce(c, Math.Max(4, (int)(c.Tris * ratio)));
                        if (c.Tris > 0) pieces.Add(c);
                    }
                    flat.Add(new FlatSpec { Targets = new[] { roles["paint"], roles["paintdoor"] }.Distinct().ToArray(), From = roles["paint"], At = new[] { 0, Math.Round(midY, 3), 5 } });
                }
                if (pieces.Count == 0 && !moved && (hinges == null || hinges.Count == 0)) return false;
                try
                {
                    byte[] rsc = o.Rsc, data = o.Data; double[] blo, bhi; int used;
                    log.AppendLine("file " + name);
                    if (tex != null) tex.Parts = 0;
                    if (pieces.Count > 0) data = Filler.Build(o.Data, o.Virt, ref rsc, pieces, keep, flat, line => log.AppendLine(line), out blo, out bhi, out used, tex, cage);
                    else data = Filler.NoLamps(o.Data, o.Virt, ref rsc, line => log.AppendLine(line)) ?? data;
                    Hinge.Apply(data, o.Virt, hinges, line => log.AppendLine(line));
                    Collide.Apply(data, o.Virt, Collide.Plan, line => log.AppendLine(line));
                    Zft.WriteLoose(path, data, rsc);
                    return true;
                }
                catch (TooBig)
                {
                    if (tries >= 3) throw new Failure("التحويل وقف: شكل السيارة من بعيد أكبر من حد اللعبة حتى بعد التخفيف");
                }
            }
        }

        // The game's own levels.rpf back, as it was before the first car went inside it.
        // Writing inside the game's archive is only for a runner whose game was seen taking the loader's switch:
        // carloader.dll writes mods\carloader\archives-ok.txt at every start of the game when the game runs its
        // own code and the signature check is where it is known. On a runner that rebuilds the game's code the
        // switch does nothing, the game refuses the changed archive and does not start. Without the file the
        // new loader is put in mods (so one start of the game can tell) and nothing else is touched.
        static void Ready(string runner)
        {
            var all = Runners.ModsDirs(runner, "carloader.dll", true);
            if (all.Count == 0) throw new Failure("ما لقيت لانشر للعبة ولا مجلد mods في: " + runner);
            string dll = Path.Combine(App, "carloader.dll");
            if (!File.Exists(dll)) throw new Failure("ما لقيت carloader.dll جنب البرنامج");
            byte[] own = File.ReadAllBytes(dll);
            bool same = true;
            foreach (string mods in all)
            {
                string t = Path.Combine(mods, "carloader.dll");
                if (File.Exists(t) && File.ReadAllBytes(t).SequenceEqual(own)) continue;
                same = false;
                Directory.CreateDirectory(Path.Combine(mods, "carloader"));
                File.Copy(dll, t, true);
            }
            // the answer of an older loader is not this one's
            if (same && all.Any(m => File.Exists(Path.Combine(m, "carloader", "archives-ok.txt")))) return;
            foreach (string mods in all) { Directory.CreateDirectory(Path.Combine(mods, "carloader")); try { File.Delete(Path.Combine(mods, "carloader", "archives-ok.txt")); } catch { } }
            throw new Failure("ما قدرت أتأكد إن لانشرك يقبل ملف اللعبة المعدّل، فما لمست ملف اللعبة.\r\n\r\n"
                + "حطيت carloader.dll الجديد في مجلد المودات. شغّل اللعبة مرة وحدة لين تدخل العالم، سكّرها، وبعدها ارجع وفعّل الخيار.\r\n\r\n"
                + "إذا ما تفعّل بعدها فلانشرك ما يدعم هالطريقة (اللعبة فيه بترفض الملف المعدّل وما تشتغل): استخدم الطريقة العادية mods\\carloader.");
        }

        static void Restore(string known)
        {
            string game = Game();
            var cars = GameFiles.Cars(game);
            Say(30, "أرجّع ملف اللعبة الأصلي");
            GameFiles.Restore(game, null);
            if (known != null)
                foreach (string mods in Runners.ModsDirs(known, "carloader.dll", true))
                {
                    string dir = Path.Combine(mods, "carloader");
                    try { File.Delete(Path.Combine(dir, GameFiles.Marker)); } catch { }
                    // the pictures of a car that is the game's own again, unless its loose files are there too
                    foreach (string car in cars)
                        try
                        {
                            if (!new[] { ".zft", "_mid.zft", "_hi.zft" }.Any(s => File.Exists(Path.Combine(dir, car + s)))) File.Delete(Path.Combine(dir, car + ".ctex"));
                        }
                        catch { }
                }
            Say(100, "خلص");
            Result(new Dictionary<string, object> { { "restored", true }, { "cars", cars.ToArray() } });
        }

        static void Build(string work, string install, string known = null, bool archive = false, string asNew = null)
        {
            string jobFile = Path.Combine(work, "job.json");
            if (!File.Exists(jobFile)) throw new Failure("مجلد العمل ناقص: جهّز الموتر من جديد");
            var job = ReadJson(jobFile);
            string name = Str(job, "name"), carName = Str(job, "car");
            Bay.LoadPieces(Path.Combine(work, "pieces.bin"));
            string outFile = Path.Combine(work, name + ".zft");
            Say(10, "أحوّل إلى ملف اللعبة (يطول شوي)");
            var log = new StringBuilder();
            double[] axles = null; double flatY = 0;
            // The model's own pictures, when it brought any: one sheet for the car's three files, in place of a
            // picture of the game's that no other converted car in the game's mods folders has taken.
            var modsDirs = install == null ? new List<string>() : Runners.ModsDirs(install, "carloader.dll", true);
            var seen = install != null || known == null ? modsDirs : Runners.ModsDirs(known, "carloader.dll", true);
            // the crash cage every new vertex takes its place in: it is in the car's far file
            Car listed = Cars().FirstOrDefault(c => c.Name == carName);
            // A car of its own: its name is settled first, its pictures go by it.
            string newName = null;
            if (asNew != null)
            {
                if (install == null || archive) throw new Failure("السيارة الجديدة تتركّب في مجلد المودات بس: فعّل «ركّبها في اللعبة» وعطّل التركيب داخل ملف اللعبة");
                if (listed == null) throw new Failure("ما أعرف مجموعة هالسيارة في ملفات اللعبة: ما تنفع كأساس لسيارة جديدة");
                if (modsDirs.Count == 0) throw new Failure("ما لقيت لانشر للعبة ولا مجلد mods في: " + install);
                Say(5, "أختار اسم السيارة الجديدة");
                var taken = NewCars.Taken(Game(), Data, modsDirs, Cars().Select(c => c.Name), Over);
                newName = Over != null && Over.Length == carName.Length && !taken(Over) ? Over : NewCars.Fit(asNew, carName, taken);
            }
            string owner = newName ?? carName;
            Texturing tex = null; string sheetFile = Path.Combine(work, owner + ".ctex");
            string farName = listed == null ? null : Extract(Game(), listed, "", false);
            Cage cage = farName == null ? null : Cage.Read(LoadStock(farName).Res);
            if (cage == null) log.AppendLine("no crash cage found for this car: the new vertices keep the places of the game car's nearest ones");
            // The hinges move only when all three files of the car can be written: they must agree on every bone.
            bool three = farName != null && Extract(Game(), listed, "_mid", false) != null;
            Dictionary<string, double[]> ownBones = !job.ContainsKey("bones") ? null
                : ((Dictionary<string, object>)job["bones"]).ToDictionary(kv => kv.Key, kv => Seq(kv.Value).Select(Num).ToArray());
            Dictionary<string, double[]> hinges = null;
            for (int tries = 0; ; tries++)
            {
                var roles = (Dictionary<string, object>)job["roles"];
                string paint = roles["paint"].ToString(), paintdoor = roles["paintdoor"].ToString();
                var box = Seq(job["box"]);
                double midY = (Num(Seq(box[0])[1]) + Num(Seq(box[1])[1])) / 2;
                flatY = midY;
                var flat = new List<FlatSpec> { new FlatSpec { Targets = new[] { paint, paintdoor }.Distinct().ToArray(), From = paint, At = new[] { 0, Math.Round(midY, 3), 5 } } };
                var keep = new HashSet<string>(Seq(job["keep"]).Select(k => k.ToString()));
                axles = job.ContainsKey("axles") ? Seq(job["axles"]).Select(Num).ToArray() : null;
                Stock stock = LoadStock(name);
                List<Piece> pieces = LoadMesh(Path.Combine(work, "model.mesh"));
                tex = null;
                if (pieces.Any(p => p.Image >= 0))
                {
                    Say(12, "أرتب صور الموتر");
                    Sheet sheet = Sheet.Make(n => Pic.Load(Path.Combine(work, "tex", n + ".pic")), pieces);
                    if (sheet != null)
                    {
                        tex = new Texturing { Sheet = sheet, Carrier = Carriers.Pick(seen.Select(m => Path.Combine(m, "carloader")), owner).Name };
                        log.AppendLine(string.Format("pictures: {0} on the sheet ({1} made smaller, to {2:0} pixels a metre), in place of the game's {3:x16}", sheet.Count, sheet.Shrunk, sheet.Density, tex.Carrier));
                    }
                }
                try
                {
                    byte[] rsc = stock.Rsc; double[] lo, hi; int used;
                    if (axles != null && !Zft.MoveAxles(stock.Data, stock.Virt, axles[0], axles[1], axles[2], axles[3])) throw new Failure("عظام عجلات سيارة اللعبة ما انعرفت");
                    // the game car's collision shape goes to the new body's (Collide.cs)
                    {
                        double gameFront = Num(job["front_axle_y"]), gameRear = gameFront - Num(job["wheelbase"]);
                        Collide.Plan = Collide.Of(pieces, gameFront, gameRear, axles != null ? axles[0] : gameFront, axles != null ? axles[1] : gameRear);
                    }
                    var panels = new Panels();
                    // the engine's bone moves only with the hinges; without them the engine is pressed like the rest
                    Bay.Carry = three;
                    List<Bone> stockBones = Zft.Bones(stock.Res, stock.Drawable);
                    BayPlan bay = Bay.Plan(stock.Parts.Select(gp => gp.Value), stockBones, pieces);
                    byte[] data = Filler.Build(stock.Data, stock.Virt, ref rsc, pieces, keep, flat, line => log.AppendLine(line), out lo, out hi, out used, tex, cage, panels);
                    if (tex != null && tex.Parts == 0) tex = null;          // the game car has nothing to draw them with
                    hinges = three ? Hinge.Targets(Zft.Bones(stock.Res, stock.Drawable), panels, ownBones, line => log.AppendLine(line)) : null;
                    // the game car's lamp bones go to the model's lamps (Lamps.cs)
                    if (hinges != null) foreach (var kv in Lamps.Targets(stockBones, panels, line => log.AppendLine(line))) hinges[kv.Key] = kv.Value;
                    Lamps.Plan = new Lamps.LightPlan { Model = panels.Lamp, Pieces = pieces, Log = line => log.AppendLine(line) };
                    foreach (Bone b in stockBones) if (Lamps.Kind(b.Name) != null && !b.Name.EndsWith("_glass")) Lamps.Plan.Bones[b.Name] = b.Pos;
                    Bone engine = stockBones.FirstOrDefault(x => x.Name == Bay.Engine);
                    if (hinges != null && bay != null && engine != null && Math.Abs(Bay.Drop(bay, Bay.Extra)) > 0.004)
                    {
                        hinges[Bay.Engine] = new[] { engine.Pos[0], engine.Pos[1], engine.Pos[2] + Bay.Drop(bay, Bay.Extra) };
                        log.AppendLine(string.Format(" engine: {0:0.000} m lower ({1:0.000} for the model's bonnet, {2:0.000} asked for)", -Bay.Drop(bay, Bay.Extra), -bay.Auto, Bay.Extra));
                    }
                    // the number plates: at the model's own plates, plus what the user asked for
                    for (int e = 0; hinges != null && e < 2; e++)
                    {
                        string pn = e == 0 ? "plate_f" : "plate_r";
                        Bone pb = stockBones.FirstOrDefault(x => x.Name == pn);
                        bool asked = PlateExtra[e * 3] != 0 || PlateExtra[e * 3 + 1] != 0 || PlateExtra[e * 3 + 2] != 0;
                        if (pb == null || !job.ContainsKey(pn) || (!job.ContainsKey(pn + "_own") && !asked)) continue;
                        double[] at = job.ContainsKey(pn) ? Seq(job[pn]).Select(Num).ToArray() : pb.Pos;
                        hinges[pn] = new[] { at[0] + PlateExtra[e * 3], at[1] + PlateExtra[e * 3 + 1], at[2] + PlateExtra[e * 3 + 2] };
                        log.AppendLine(string.Format(" plate {0}: {1:0.000} {2:0.000} {3:0.000} -> {4:0.000} {5:0.000} {6:0.000}", pn, pb.Pos[0], pb.Pos[1], pb.Pos[2], hinges[pn][0], hinges[pn][1], hinges[pn][2]));
                        // the lamps that light the plate go with it (left behind they glow as white dots on the bodywork)
                        var by = new[] { hinges[pn][0] - pb.Pos[0], hinges[pn][1] - pb.Pos[1], hinges[pn][2] - pb.Pos[2] };
                        foreach (Bone lb in stockBones.Where(x => x.Name.StartsWith("platelight") && (x.Pos[1] > 0) == (pb.Pos[1] > 0)))
                        {
                            hinges[lb.Name] = new[] { lb.Pos[0] + by[0], lb.Pos[1] + by[1], lb.Pos[2] + by[2] };
                            if (!lb.Name.EndsWith("_glass")) Lamps.Plan.PlateLamps.Add(new[] { lb.Pos[0], lb.Pos[1], lb.Pos[2], by[0], by[1], by[2] });
                        }
                    }
                    Hinge.Apply(data, stock.Virt, hinges, line => log.AppendLine(line));
                    Collide.Apply(data, stock.Virt, Collide.Plan, line => log.AppendLine(line));
                    Say(90, "أكتب الملف");
                    Zft.WriteLoose(outFile, data, rsc);
                    break;
                }
                catch (TooBig e)
                {
                    if (tries >= 3) throw new Failure("التحويل وقف: قطعة أكبر من حد اللعبة حتى بعد التخفيف (" + e.Message + ")");
                    Say(10, "قطعة طلعت أكبر من حد اللعبة: أخففها أكثر وأعيد");
                    double scale = (job.ContainsKey("scale") ? Num(job["scale"]) : 1.0) * 0.7;
                    if (job.ContainsKey("size")) Size = Num(job["size"]);
                    Prep(work, carName, job.ContainsKey("flip") && (bool)job["flip"], job.ContainsKey("stretch") && (bool)job["stretch"], scale, true);
                    job = ReadJson(jobFile);
                    Bay.LoadPieces(Path.Combine(work, "pieces.bin"));
                }
            }
            // The car's other files: what the game draws when the car is not the player's own or is further away. They
            // get the same body, lighter, and the same wheel bones; without them the car turns back into the game's
            // own a few metres off.
            var files = new List<string> { outFile };
            if (tex != null)
            {
                Say(91, "أكتب صور الموتر");
                Carriers.Write(sheetFile, Carriers.All().First(c => c.Name == tex.Carrier), GameTex.Build(tex.Sheet.Picture));
                files.Add(sheetFile);
            }
            else if (File.Exists(sheetFile)) File.Delete(sheetFile);
            foreach (string suffix in new[] { "_mid", "" })
            {
                string other = listed == null ? null : Extract(Game(), listed, suffix, false);
                if (other == null) continue;
                Say(suffix == "_mid" ? 92 : 94, "أجهز شكل السيارة من بعيد");
                string path = Path.Combine(work, other + ".zft");
                if (Further(other, path, LoadMesh(Path.Combine(work, "model.mesh")), axles, flatY, log, tex, cage, hinges)) files.Add(path);
            }
            File.WriteAllText(Path.Combine(work, "build.log"), log.ToString(), new UTF8Encoding(false));
            var done = new Dictionary<string, object> { { "file", outFile }, { "size", new FileInfo(outFile).Length }, { "car", carName }, { "files", files.Select(Path.GetFileName).ToArray() } };
            if (newName != null)
            {
                Say(95, "أركبها كسيارة جديدة");
                string dll = Path.Combine(App, "carloader.dll");
                if (!File.Exists(dll)) throw new Failure("ما لقيت carloader.dll جنب البرنامج");
                // its three shapes: the converted ones, and the game car's own for one that was not made
                var models = new Dictionary<string, string>();
                foreach (string suffix in NewCars.Suffixes)
                {
                    string made = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), carName + suffix + ".zft", StringComparison.OrdinalIgnoreCase));
                    if (made == null)
                    {
                        string stockName = Extract(Game(), listed, suffix, false);
                        if (stockName == null) throw new Failure("ما لقيت ملف السيارة " + carName + suffix + " في اللعبة: ما تنفع كأساس لسيارة جديدة");
                        Stock st = LoadStock(stockName);
                        made = Path.Combine(work, "stock" + suffix + ".zft");
                        Zft.WriteLoose(made, st.Data, st.Rsc);
                        log.AppendLine("the game car's own file is used for " + carName + suffix);
                    }
                    models[suffix] = made;
                }
                string where;
                try { where = NewCars.Install(Game(), Data, modsDirs, listed, newName, asNew, models, tex != null ? sheetFile : null, s => log.AppendLine(s)); }
                finally { File.WriteAllText(Path.Combine(work, "build.log"), log.ToString(), new UTF8Encoding(false)); }
                foreach (string mods in modsDirs)
                {
                    string dllTarget = Path.Combine(mods, "carloader.dll");
                    if (!File.Exists(dllTarget) || !File.ReadAllBytes(dllTarget).SequenceEqual(File.ReadAllBytes(dll))) File.Copy(dll, dllTarget, true);
                }
                foreach (string mods in modsDirs)
                {
                    string info = Path.Combine(mods, "carloader", NewCars.Folder, newName, "car.txt");
                    if (File.Exists(info)) File.AppendAllText(info, MadeLines(work, ReadJson(jobFile), carName), new UTF8Encoding(false));
                }
                // made again on another game car: its name is another, the car it was goes
                if (Over != null && Over != newName) NewCars.Remove(Game(), Data, modsDirs, new[] { Over });
                done["installed"] = where; done["new"] = newName; done["hash"] = "0x" + Hashes.Name64(newName).ToString("X16");
            }
            else if (install != null)
            {
                Say(95, archive ? "أركبها داخل ملفات اللعبة" : "أركبها في اللعبة");
                // The runner's mods folder, whatever the runner is called (Runners.cs); each one, if there are two.
                var all = modsDirs;
                if (all.Count == 0) throw new Failure("ما لقيت لانشر للعبة ولا مجلد mods في: " + install);
                string dll = Path.Combine(App, "carloader.dll");
                if (!File.Exists(dll)) throw new Failure("ما لقيت carloader.dll جنب البرنامج");
                string target = null;
                var loose = files;
                if (archive)
                {
                    // The second way: the car's files inside the game's own archive (Install.cs). Its pictures
                    // still go through the loader, which also makes the game take the changed archive.
                    if (listed == null) throw new Failure("ما أعرف مجموعة هالسيارة في ملفات اللعبة: ركّبها بالطريقة العادية");
                    Ready(install);
                    var inside = files.Where(f => f.EndsWith(".zft", StringComparison.OrdinalIgnoreCase)).ToList();
                    try { target = GameFiles.Install(Game(), Data, listed.Group, carName, inside, s => log.AppendLine(s), s => Say(96, s)); }
                    finally { File.WriteAllText(Path.Combine(work, "build.log"), log.ToString(), new UTF8Encoding(false)); }
                    loose = files.Where(f => !inside.Contains(f)).ToList();
                }
                foreach (string mods in all)
                {
                    Directory.CreateDirectory(Path.Combine(mods, "carloader"));
                    if (target == null) target = Path.Combine(mods, "carloader", name + ".zft");
                    // the car's other files from an earlier conversion would keep its wheels moved, and its pictures
                    // would go on being handed to the game; loose files of a car now inside the archive would be
                    // handed to the game in place of the archive's
                    foreach (string suffix in new[] { ".zft", "_mid.zft", "_hi.zft", ".ctex" })
                    {
                        string old = Path.Combine(mods, "carloader", carName + suffix);
                        if (File.Exists(old) && !loose.Any(f => Path.GetFileName(f) == Path.GetFileName(old))) File.Delete(old);
                    }
                    foreach (string f in loose) File.Copy(f, Path.Combine(mods, "carloader", Path.GetFileName(f)), true);
                    if (!archive) File.WriteAllText(Path.Combine(mods, "carloader", carName + ".czft"), MadeLines(work, ReadJson(jobFile), carName), new UTF8Encoding(false));
                    if (archive)
                        File.WriteAllText(Path.Combine(mods, "carloader", GameFiles.Marker), "Czft put cars inside the game's own archive (levels.rpf).\r\n"
                            + "While this file is here carloader.dll makes the game take the changed archive. Czft removes it when it puts the game's own file back.\r\n", new UTF8Encoding(false));
                    string dllTarget = Path.Combine(mods, "carloader.dll");
                    if (!File.Exists(dllTarget) || !File.ReadAllBytes(dllTarget).SequenceEqual(File.ReadAllBytes(dll))) File.Copy(dll, dllTarget, true);
                }
                done["installed"] = target;
                if (archive) done["archive"] = true;
            }
            Say(100, "خلص");
            Result(done);
        }
    }
}
