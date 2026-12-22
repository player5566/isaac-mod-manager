// 找東西放在哪裡：以撒的遊戲資料夾、Steam、懺悔龍啟動器

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace IsaacModManager
{
    static class Locate
    {
        public const string GameExe = "isaac-ng.exe", LauncherExe = "REPENTOGONLauncher.exe";

        // 測試時會換掉，才不會找到使用者真正的 Steam 和桌面
        public static Func<List<string>> SteamRoots = FindSteam;
        public static Func<List<string>> UserDirs = () => new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };

        public static Func<string, List<string>> RootDirs = game => new List<string> { @"C:\", Path.GetPathRoot(game) };

        public static bool IsGame(string dir)
        {
            try { return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, GameExe)); } catch { return false; }
        }

        // 先看管理器旁邊，再看上次記住的位置，最後找 Steam 的每個遊戲庫（包含其他硬碟）
        // search = false：只看前兩個，不自己去找。沒有畫面的一鍵切換用這個，免得猜錯遊戲就動了模組
        public static string Game(string toolDir, string saved, bool search)
        {
            var parent = Directory.GetParent(toolDir);
            if (parent != null && IsGame(parent.FullName)) return parent.FullName;
            if (IsGame(saved)) return saved;
            if (!search) return null;
            return Libraries().Select(GameIn).FirstOrDefault(IsGame);
        }

        // 使用者可能選到遊戲資料夾裡的 mods、Repentogon，或是外面那一層
        public static string FromPick(string dir)
        {
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
                if (IsGame(d.FullName) && !d.Name.Equals("Repentogon", StringComparison.OrdinalIgnoreCase)) return d.FullName;
            string inside = Path.Combine(dir, "The Binding of Isaac Rebirth");
            return IsGame(inside) ? inside : null;
        }

        static string GameIn(string library)
        {
            try
            {
                string apps = Path.Combine(library, "steamapps"), acf = Path.Combine(apps, "appmanifest_250900.acf"), name = null;
                if (File.Exists(acf)) name = Values(ReadShared(acf), "installdir").FirstOrDefault();
                return Path.Combine(apps, "common", name ?? "The Binding of Isaac Rebirth");
            }
            catch { return null; }
        }

        static List<string> Libraries()
        {
            var l = new List<string>();
            foreach (var root in SteamRoots())
            {
                l.Add(root);
                foreach (var rel in new[] { @"steamapps\libraryfolders.vdf", @"config\libraryfolders.vdf" })
                    try
                    {
                        string p = Path.Combine(root, rel);
                        if (File.Exists(p)) l.AddRange(Values(ReadShared(p), "path"));
                    }
                    catch { }
            }
            return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static List<string> FindSteam()
        {
            var l = new List<string>();
            foreach (var k in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam|SteamPath", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam|InstallPath", @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam|InstallPath" })
                try
                {
                    var a = k.Split('|');
                    var v = Registry.GetValue(a[0], a[1], null) as string;
                    if (!string.IsNullOrEmpty(v)) l.Add(Path.GetFullPath(v));
                }
                catch { }
            return l.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
        }

        // Steam 可能正開著這些檔案，所以要允許共用
        public static string ReadShared(string p)
        {
            if (new FileInfo(p).Length > 60000000) return "";
            using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Encoding.UTF8)) return r.ReadToEnd();
        }

        // Steam 設定檔（VDF）裡某個欄位的所有值
        public static List<string> Values(string vdf, string key)
        {
            return Regex.Matches(vdf, "\"" + Regex.Escape(key) + "\"[ \\t]*\"((?:\\\\.|[^\"\\\\\\r\\n])*)\"", RegexOptions.IgnoreCase)
                .Cast<Match>().Select(m => Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")).ToList();
        }

        // ---------- 懺悔龍啟動器 ----------

        // Steam 啟動選項裡指定的啟動器位置（檔案不一定還在）；沒設定就是 null
        public static string LauncherInSteam(string gameDir)
        {
            var roots = new List<string>();
            try { roots.Add(Path.GetFullPath(Path.Combine(gameDir, @"..\..\.."))); } catch { }
            roots.AddRange(SteamRoots()); // 遊戲裝在別的硬碟時，設定還是在 Steam 自己的資料夾
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
                try
                {
                    var ud = new DirectoryInfo(Path.Combine(root, "userdata"));
                    if (!ud.Exists) continue;
                    foreach (var f in ud.GetDirectories().Select(d => new FileInfo(Path.Combine(d.FullName, @"config\localconfig.vdf"))).Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc))
                    {
                        string p = LauncherInText(ReadShared(f.FullName));
                        if (p != null) return p;
                    }
                }
                catch { }
            return null;
        }

        public static string LauncherInText(string vdf)
        {
            foreach (var v in Values(vdf, "LaunchOptions"))
            {
                var x = Regex.Match(v, @"[A-Za-z]:[\\/][^""<>|?*]*?REPENTOGONLauncher\.exe", RegexOptions.IgnoreCase);
                if (x.Success) return x.Value;
            }
            return null;
        }

        // 常見的放法：遊戲資料夾、桌面、下載，或它們裡面的一層資料夾
        public static string LauncherNearby(string gameDir)
        {
            // 官網建議放在硬碟根目錄的 REPENTOGONLauncher
            foreach (var root in RootDirs(gameDir))
                try { string p = Path.Combine(root, "REPENTOGONLauncher", LauncherExe); if (File.Exists(p)) return p; } catch { }
            foreach (var d in new[] { gameDir }.Concat(UserDirs()))
                try
                {
                    if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                    foreach (var x in new[] { d }.Concat(Directory.GetDirectories(d)))
                    {
                        string p = Path.Combine(x, LauncherExe);
                        if (File.Exists(p)) return p;
                    }
                }
                catch { }
            return null;
        }
    }
}
