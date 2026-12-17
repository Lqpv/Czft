// Czft.exe: finding the game's runner, whatever it is called. The runners of larp's family (larp and its
// many forks) all load the .dll files of a "mods" folder before the game starts; a fork keeps that part and
// changes the names. So a runner is told by what its program holds, not by its name: the switch that turns
// its mods off, "<NAME>_NO_MODS", and the pad reading the mod filters (the runner's launcher may hold the
// first, not the second). Its mods folder is the one beside the program, or the one a folder above when the
// program is in "bin" (the family reads both).
// Copyright (c) 2026 Lqpv. See the LICENSE file.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Czft
{
    static class Runners
    {
        static readonly byte[][] Marks = { Encoding.ASCII.GetBytes("_NO_MODS"), Encoding.ASCII.GetBytes("XInputGetState"), Encoding.ASCII.GetBytes("SDL_GetGamepad") };
        static readonly Dictionary<string, int> Known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // What the program is: 2 a runner of the family, 1 a program of the family that reads no pads (a
        // launcher), 0 neither. The answer is kept while the file stays as it is.
        public static int Kind(string file)
        {
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || info.Length < (1 << 20) || info.Length > (400L << 20)) return 0;
                string key = info.FullName + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
                int known;
                lock (Known) if (Known.TryGetValue(key, out known)) return known;
                bool[] held = Holds(info.FullName, Marks);
                known = !held[0] ? 0 : held[1] || held[2] ? 2 : 1;
                lock (Known) Known[key] = known;
                return known;
            }
            catch { return 0; }
        }

        public static bool IsRunner(string file) { return Kind(file) > 0; }

        // Which of the texts the file holds (read in pieces: a runner is tens of megabytes).
        static bool[] Holds(string file, byte[][] marks)
        {
            var held = new bool[marks.Length];
            int longest = marks.Max(m => m.Length);
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
            {
                var buf = new byte[(1 << 20) + longest];
                int kept = 0;
                while (true)
                {
                    int n = f.Read(buf, kept, buf.Length - kept);
                    if (n <= 0) return held;
                    int end = kept + n;
                    for (int k = 0; k < marks.Length; k++)
                    {
                        if (held[k]) continue;
                        byte[] mark = marks[k];
                        for (int i = 0; i + mark.Length <= end; i++)
                        {
                            if (buf[i] != mark[0]) continue;
                            int j = 1;
                            while (j < mark.Length && buf[i + j] == mark[j]) j++;
                            if (j == mark.Length) { held[k] = true; break; }
                        }
                    }
                    if (held.All(h => h)) return held;
                    kept = Math.Min(longest - 1, end);
                    Buffer.BlockCopy(buf, end - kept, buf, 0, kept);
                }
            }
        }

        // The runners' programs of a folder: those in its "bin", then those in the folder itself (the
        // launchers only when no runner is there).
        public static List<string> Programs(string dir)
        {
            var list = new List<string>();
            var others = new List<string>();
            if (string.IsNullOrEmpty(dir)) return list;
            foreach (var d in new[] { Path.Combine(dir, "bin"), dir })
            {
                string[] files;
                try { files = Directory.Exists(d) ? Directory.GetFiles(d, "*.exe") : new string[0]; } catch { continue; }
                foreach (var f in files)
                {
                    int kind = Kind(f);
                    if (kind == 2) list.Add(f); else if (kind == 1) others.Add(f);
                }
            }
            return list.Count > 0 ? list : others;
        }

        // The mods folder of a program in `exeDir` for the mod file `dll`: where the mod already is (both
        // places if it is in both), else the folder that is there (the one beside the program first), else
        // the one beside the program, which every runner of the family reads.
        static List<string> ModsOf(string exeDir, string dll)
        {
            string beside = Path.Combine(exeDir, "mods");
            string above = null;
            try
            {
                if (Path.GetFileName(exeDir.TrimEnd('\\', '/')).Equals("bin", StringComparison.OrdinalIgnoreCase))
                    above = Path.Combine(Path.GetDirectoryName(exeDir.TrimEnd('\\', '/')), "mods");
            }
            catch { }
            var both = new List<string> { beside };
            if (above != null) both.Add(above);
            var with = both.Where(m => File.Exists(Path.Combine(m, dll))).ToList();
            if (with.Count > 0) return with;
            if (Directory.Exists(beside)) return new List<string> { beside };
            if (above != null && Directory.Exists(above)) return new List<string> { above };
            return new List<string> { beside };
        }

        // The mods folders of the runners in a folder. `byHand`: the user picked the folder, so one whose
        // program is not known as a runner still counts when it has a mods folder (any other runner).
        public static List<string> ModsDirs(string dir, string dll, bool byHand)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(dir)) return list;
            try
            {
                foreach (var exe in Programs(dir))
                    foreach (var m in ModsOf(Path.GetDirectoryName(exe), dll))
                        if (!list.Contains(m, StringComparer.OrdinalIgnoreCase)) list.Add(m);
                if (list.Count == 0 && byHand)
                    foreach (var m in new[] { Path.Combine(dir, "bin", "mods"), Path.Combine(dir, "mods") })
                        if (Directory.Exists(m)) list.Add(m);
            }
            catch { }
            return list;
        }

        // The runners' names, as their programs are called.
        public static string Names(string dir)
        {
            var names = Programs(dir).Select(f => Path.GetFileNameWithoutExtension(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return names.Count == 0 ? "" : string.Join(" + ", names);
        }

        // A runner's folder under one of `starts` (four folders deep at most), or "". Only programs in a
        // "bin" folder or beside a "mods" folder are looked into, so a folder full of other programs costs
        // nothing.
        public static string Find(IEnumerable<string> starts)
        {
            foreach (var s in starts.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(s)) continue;
                string found = Here(s) ?? Search(s, 4);
                if (found != null) return found;
            }
            return "";
        }

        // `dir` when a runner's program is in it or in its "bin".
        public static string Here(string dir)
        {
            if (dir.IndexOf(@"\target\", StringComparison.OrdinalIgnoreCase) >= 0 || dir.IndexOf(@"\backups\", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            string bin = Path.Combine(dir, "bin");
            try
            {
                if (Directory.Exists(bin) && Directory.GetFiles(bin, "*.exe").Any(IsRunner)) return dir;
                if (Directory.Exists(Path.Combine(dir, "mods")) && Directory.GetFiles(dir, "*.exe").Any(IsRunner)) return dir;
            }
            catch { }
            return null;
        }

        static string Search(string dir, int depth)
        {
            if (depth < 0) return null;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch { return null; }
            foreach (var d in subs)
            {
                if (Path.GetFileName(d).Equals("bin", StringComparison.OrdinalIgnoreCase)) continue;
                string here = Here(d);
                if (here != null) return here;
            }
            foreach (var d in subs)
            {
                string f = Search(d, depth - 1);
                if (f != null) return f;
            }
            return null;
        }

        // Whether a runner of the folder is running now.
        public static bool Running(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            string under = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var exe in Programs(dir))
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                {
                    try
                    {
                        if (p.MainModule.FileName.StartsWith(under, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch { }
                }
            return false;
        }

        // The game's folder as the runner's own settings name it: a line of a small settings file in the
        // runner's folder (or its "bin") that is, or ends in, a folder `isGame` accepts.
        public static string GameDir(string dir, Func<string, bool> isGame)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            foreach (var d in new[] { dir, Path.Combine(dir, "bin") })
            {
                string[] files;
                try { files = Directory.Exists(d) ? Directory.GetFiles(d) : new string[0]; } catch { continue; }
                foreach (var f in files)
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".ini" && ext != ".txt" && ext != ".toml" && ext != ".cfg" && ext != ".conf" && ext != ".json") continue;
                    try
                    {
                        if (new FileInfo(f).Length > 256 * 1024) continue;
                        foreach (var raw in File.ReadLines(f))
                        {
                            string line = raw.Trim();
                            if (line.Length < 4 || line.Length > 600) continue;
                            // The whole line, then what follows its first "=" or ":" that is not a drive's.
                            var tries = new List<string> { line };
                            int eq = line.IndexOf('=');
                            if (eq > 0) tries.Add(line.Substring(eq + 1));
                            int colon = line.IndexOf(':');
                            if (colon > 1) tries.Add(line.Substring(colon + 1));
                            foreach (var t in tries)
                            {
                                string path = t.Trim().TrimEnd(',').Trim().Trim('"', '\'').Replace(@"\\", @"\").Replace('/', '\\');
                                if (path.Length < 4 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(path)) continue;
                                if (isGame(path)) return path;
                            }
                        }
                    }
                    catch { }
                }
            }
            return null;
        }
    }
}
