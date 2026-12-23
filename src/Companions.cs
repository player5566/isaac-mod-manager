// 漢化模組、設定選單模組：自己沒有設定，專門替別的模組做中文名稱或設定選單。
// 這裡負責找出「誰在幫誰」：
//   ・打開原模組的設定時，借用它們寫的中文名稱
//   ・在漢化模組上也能打開原模組的設定
// 一樣只把 .lua 當文字讀，不會執行。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsaacModManager
{
    // 某個模組替原模組寫的選單檔案
    public class Helper
    {
        public Mod Mod;
        public string Name;
        public List<string> Texts = new List<string>();
        public HashSet<string> Roots;   // 原模組在程式裡叫什麼，例如 FiendFolio
    }

    public static class Companions
    {
        class Ident
        {
            public DateTime Time;
            public HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal), Globals = new HashSet<string>(StringComparer.Ordinal);
            public Regex Rx;
        }

        static readonly Dictionary<string, Ident> idents = new Dictionary<string, Ident>(StringComparer.OrdinalIgnoreCase);
        static readonly object gate = new object();

        static readonly Regex reLooks = new Regex(@"汉化|漢化|翻译|翻譯|中文|简体|簡體|繁体|繁體|设置|設定|chinese|translat|zh[_-]?(cn|tw)|[_ -](zh|cn|cht|chs)$|[_ -](zh|cn)[_ -]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex reMenu = new Regex(@"AddSetting|ImGui[.:]Add|UpdateCategory|RemoveCategory|SetCategoryNameTranslate", RegexOptions.CultureInvariant);
        // 很多模組都會提到這些共用的工具，提到不代表是在替它做選單
        static readonly HashSet<string> shared = new HashSet<string>(StringComparer.Ordinal)
        { "ModConfigMenu", "MCM", "StageAPI", "REPENTOGON", "CustomHealthAPI", "ImGuiMCM", "ImGui", "EID", "MinimapAPI", "Mod Config Menu", "Mod Config Menu Standalone", "Mod Config Menu (Standalone)", "External Item Descriptions" };
        static readonly HashSet<string> common = new HashSet<string>(StringComparer.Ordinal) { "Mod", "Game", "Isaac", "Config", "Settings", "Json", "JSON", "Main", "Data", "Version" };

        public static bool LooksLike(Mod m) { return reLooks.IsMatch(m.OrigName ?? "") || reLooks.IsMatch(Regex.Replace(m.Folder, @"_\d{6,}$", "")); }

        // 模組在程式裡登記的名字和全域變數名
        static Ident Of(Mod m)
        {
            string f = Path.Combine(m.Dir, "main.lua");
            DateTime time;
            try { time = File.GetLastWriteTimeUtc(f); } catch { time = DateTime.MinValue; }
            Ident id;
            lock (gate) if (idents.TryGetValue(m.Dir, out id) && id.Time == time) return id;
            id = new Ident { Time = time };
            string s = Head(f, 256 * 1024);
            foreach (Match x in Regex.Matches(s, @"RegisterMod\s*\(\s*(['""])(.{4,80}?)\1")) id.Names.Add(x.Groups[2].Value);
            foreach (Match x in Regex.Matches(s, @"^[ \t]*([A-Z]\w{3,})[ \t]*=[ \t]*(?:RegisterMod\b|[Mm]od[ \t]*\r?$|\1[ \t]+or\b)", RegexOptions.Multiline)) id.Globals.Add(x.Groups[1].Value);
            if ((m.OrigName ?? "").Length >= 5) id.Names.Add(m.OrigName);
            id.Globals.ExceptWith(common);
            var all = id.Names.Select(n => "['\"]" + Regex.Escape(n) + "['\"]").Concat(id.Globals.Select(g => @"\b" + g + @"\b")).ToArray();
            id.Rx = all.Length == 0 ? null : new Regex(string.Join("|", all), RegexOptions.CultureInvariant);
            lock (gate) idents[m.Dir] = id;
            return id;
        }

        static string Head(string f, int max)
        {
            try
            {
                using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var b = new byte[(int)Math.Min(max, s.Length)];
                    int n = 0, r;
                    while (n < b.Length && (r = s.Read(b, n, b.Length - n)) > 0) n += r;
                    return Encoding.UTF8.GetString(b, 0, n);
                }
            }
            catch { return ""; }
        }

        // 模組裡有選單的檔案
        static List<string> MenuTexts(Mod m)
        {
            var l = new List<string>();
            int total = 0;
            foreach (var f in Guide.LuaFiles(m.Dir))
            {
                try
                {
                    long len = new FileInfo(f).Length;
                    if (len > Guide.MaxFile || total + len > 12 * 1024 * 1024) continue;
                    total += (int)len;
                    string s = File.ReadAllText(f, Encoding.UTF8);
                    if (reMenu.IsMatch(s)) l.Add(s);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return l;
        }

        // 替 target 做選單或翻譯的模組。開著的優先。
        public static List<Helper> HelpersOf(Mod target, IEnumerable<Mod> all)
        {
            var r = new List<Helper>();
            var id = Of(target);
            if (id.Rx == null || Library(id)) return r;
            foreach (var m in all.Where(x => x != target && LooksLike(x)).OrderBy(x => File.Exists(x.Flag) ? 1 : 0).ThenBy(x => x.Folder, StringComparer.OrdinalIgnoreCase))
            {
                var t = MenuTexts(m).Where(s => id.Rx.IsMatch(s)).ToList();
                if (t.Count > 0) r.Add(new Helper { Mod = m, Name = m.OrigName, Texts = t, Roots = id.Globals });
            }
            return r;
        }

        static bool Library(Ident id) { return id.Names.Overlaps(shared) || id.Globals.Overlaps(shared); }

        // helper 改的是哪些模組的設定
        public static List<Mod> TargetsOf(Mod helper, IEnumerable<Mod> all, Func<Mod, bool> hasSave)
        {
            if (!LooksLike(helper)) return new List<Mod>();
            var t = MenuTexts(helper);
            if (t.Count == 0) return new List<Mod>();
            return all.Where(m => m != helper && hasSave(m)).Where(m => { var id = Of(m); return id.Rx != null && !Library(id) && t.Any(s => id.Rx.IsMatch(s)); }).ToList();
        }
    }
}
