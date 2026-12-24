// 設定說明：把模組存檔裡的代號（例如 Config.CoopFixes.join.enable）配上看得懂的名稱和說明。
// 來源有三種：
//   1. 模組自己的選單程式碼：Mod Config Menu、Dead Sea Scrolls、REPENTOGON 的 ImGui 選單。作者寫了中文就用作者的
//   2. 內附的中文說明 guide-zh.txt（常用模組，人工翻的），補作者沒寫中文的部分
//   3. 別的模組替它寫的中文選單（漢化模組，見 Companions.cs）
// 只把 .lua 當文字讀，不會執行裡面的任何東西。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace IsaacModManager
{
    public class Hint
    {
        public JNode Node;
        public string Path;                 // 存檔裡的代號，用「.」分層
        public string Label, Help = "", Group = "";
        public double? Min, Max;
        public List<KeyValuePair<string, string>> Options; // 存檔裡的值 → 顯示的名稱
        public int Order;
        public bool Translated, Inverted, Weak;
        public bool NumText;                // 模組把數字存成文字（"0.25"）
        public bool Whole;                  // 只能填整數
        public string From;                 // 中文名稱是哪個漢化模組寫的
        public bool Own;                    // 中文名稱是模組作者自己寫的
        public bool Flipped;                // 選單寫的意思跟存檔相反，名稱改過了
        public string RawHelp;              // 說明的原文，用來查作者的中文對照表
        public readonly List<string> Titles = new List<string>(); // 選單上的原文
        public string Tab;                  // 分頁的原文
        public string Special;              // "@key" 鍵盤按鍵、"@pad" 手把按鈕
    }

    public class Guide
    {
        public readonly List<Hint> Items = new List<Hint>();
        public bool HasMcm, HasDss, HasImGui;

        public static string Pct { get { return L.T("這裡填小數：0.25 就是 25%。"); } }
        public static string Conv { get { return L.T("這裡的數字跟遊戲選單顯示的算法不同，不確定就在遊戲裡改。"); } }

        class Leaf { public string[] Path; public JNode Node; }

        readonly Dictionary<string, List<Leaf>> byKey = new Dictionary<string, List<Leaf>>(StringComparer.Ordinal);
        readonly Dictionary<JNode, Hint> found = new Dictionary<JNode, Hint>();

        public const int MaxFile = 1500 * 1024;
        const int MaxTotal = 40 * 1024 * 1024;
        static readonly Regex reMenu = new Regex(@"ModConfigMenu|MCM|ImGui|DeadSeaScrolls|dssm|strset|[Ss]ettings?|[Cc]onfig", RegexOptions.CultureInvariant);
        static readonly Regex reProgress = new Regex(@"achiev|unlock|成就|解锁|解鎖", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // 遊戲進度、這一局的狀態：不是設定，整塊跳過
        static readonly Regex reState = new Regex(@"^(achievements?|unlocks?|.*Unlocks|temp|runState|RunData|hourglassBackup|HourglassCopies|game|LevelData|LevelInfo|PlayerItemInteractions|MenusPoppedUp|MenusNotified)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex reGeneric = new Regex(@"config|setting|save|data|persis|file|option|cfg|^self$|^mod$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex reNegKey = new Regex(@"^(Disable|Hide|Skip)|Disabled$", RegexOptions.CultureInvariant);
        static readonly Regex reNegLabel = new Regex(@"disabl|hid(e|den)|skip|\bno\b|don'?t|without|remov|禁|隱|隐|不|關|关|停用", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex reSettingsLike = new Regex(@"config|setting|option", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        readonly Dictionary<string, List<JNode>> titled = new Dictionary<string, List<JNode>>(StringComparer.OrdinalIgnoreCase); // 選單上的原文 → 哪一項
        Helper helper;      // 正在讀的是漢化模組

        // 模組自己附的中文對照表（給中文版 Mod Config Menu 用的）
        class Rule { public string Tab; public Regex From; public string To; }
        readonly List<Rule> rules = new List<Rule>();
        readonly Dictionary<string, string> infos = new Dictionary<string, string>(StringComparer.Ordinal), tabs = new Dictionary<string, string>(StringComparer.Ordinal);

        public void AddRule(string tab, string pattern, string to)
        {
            if (helper != null || !HasHan(to) || pattern.Length == 0 || pattern.Length > 200) return;
            // Lua 的比對寫法換成 Regex
            var sb = new StringBuilder();
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c == '%' && i + 1 < pattern.Length)
                {
                    char e = pattern[++i];
                    sb.Append(e == 'd' ? "[0-9]" : e == 's' ? @"\s" : e == 'a' ? "[A-Za-z]" : e == 'w' ? "[A-Za-z0-9]" : Regex.Escape(e.ToString()));
                }
                else if (c == '^' && i == 0 || c == '$' && i == pattern.Length - 1 || c == '.') sb.Append(c);
                else if ((c == '*' || c == '+' || c == '?') && i > 0) sb.Append(c);
                else sb.Append(Regex.Escape(c.ToString()));
            }
            try { rules.Add(new Rule { Tab = tab, From = new Regex(sb.ToString(), RegexOptions.CultureInvariant), To = to }); } catch (ArgumentException) { }
        }

        static string Flat(string s) { return Regex.Replace(s ?? "", @"\s+", " ").Trim(); }
        public void AddInfo(string en, string zh) { if (helper == null && HasHan(zh) && Flat(en).Length >= 6) infos[Flat(en)] = zh; }
        public void AddTab(string en, string zh) { if (helper == null && HasHan(zh) && !tabs.ContainsKey(en)) tabs[en] = zh; }

        string OwnTitle(string raw, string tab)
        {
            foreach (var s in new[] { raw, raw.TrimEnd(' ', ':') + ": " })
            {
                string r = s, used = "";
                foreach (var x in rules.Where(x => x.Tab == null || tab == null || x.Tab == tab))
                {
                    string n = x.From.Replace(r, x.To.Replace("$", "$$"));
                    if (n != r) used += x.To + " ";
                    r = n;
                }
                // 還有英文沒翻到的，寧可不用
                if (HasHan(r) && !Regex.Matches(r, "[A-Za-z]{3,}").Cast<Match>().Any(m => !used.Contains(m.Value))) return Clean(r);
            }
            return null;
        }

        string OwnHelp(string raw)
        {
            string s = Flat(raw);
            var hit = new List<KeyValuePair<int, string>>();
            foreach (var k in infos.Keys.OrderByDescending(x => x.Length))
            {
                int at = s.IndexOf(k, StringComparison.Ordinal);
                if (at < 0) continue;
                hit.Add(new KeyValuePair<int, string>(at, infos[k]));
                s = s.Substring(0, at) + new string('\u0001', k.Length) + s.Substring(at + k.Length);
            }
            return hit.Count == 0 ? "" : CleanHelp(string.Join("\n", hit.OrderBy(x => x.Key).Select(x => x.Value).ToArray()));
        }

        // 套用模組自己的對照表，並記下哪些名稱是作者寫的中文
        void OwnChinese()
        {
            foreach (var h in found.Values)
            {
                string key = h.Path.Substring(h.Path.LastIndexOf('.') + 1), v;
                if (!HasHan(h.Group) && h.Tab != null && tabs.TryGetValue(h.Tab, out v)) h.Group = Clean(v) ?? h.Group;
                if (h.Flipped) continue;
                if (!HasHan(h.Label) && rules.Count > 0) h.Label = h.Titles.Concat(new[] { key }).Select(x => OwnTitle(x, h.Tab)).FirstOrDefault(x => x != null) ?? h.Label;
                if (!HasHan(h.Help) && infos.Count > 0 && (v = OwnHelp(h.RawHelp)) != "") h.Help = v + (h.Help.EndsWith(Pct) ? "\n" + Pct : h.Help.EndsWith(Conv) ? "\n" + Conv : "");
                h.Own = HasHan(h.Label);
            }
        }
        public bool Foreign { get { return helper != null; } }

        // 漢化模組裡也會提到自己和別人的東西：要從原模組的名字開始寫的才算
        public bool Rooted(string first) { return helper == null || helper.Roots.Contains(first); }

        public Hint ByTitle(string title)
        {
            List<JNode> l;
            if (title == null || !titled.TryGetValue(title.Trim(), out l) || l.Count != 1) return null;
            return new Hint { Node = l[0], Path = found[l[0]].Path };
        }

        // 借用了哪些模組的中文，各幾項
        public List<KeyValuePair<string, int>> Credits() { return Items.Where(h => h.From != null).GroupBy(h => h.From).Select(x => new KeyValuePair<string, int>(x.Key, x.Count())).ToList(); }

        public static Guide Read(string modDir, string modFolder, JNode root, List<Helper> helpers)
        {
            var g = new Guide();
            g.Collect(root, new List<string>());
            if (g.byKey.Count > 0)
            {
                int total = 0;
                foreach (var f in LuaFiles(modDir))
                {
                    try
                    {
                        long len = new FileInfo(f).Length;
                        if (len > MaxFile || total + len > MaxTotal) continue;
                        total += (int)len;
                        string s = File.ReadAllText(f, Encoding.UTF8);
                        if (!reMenu.IsMatch(s)) continue;
                        // 選單函式庫本身不算「這個模組的選單」
                        g.HasMcm |= s.Contains("AddSetting");
                        g.HasDss |= s.Contains("strset") || s.Contains("dssmenucore");
                        g.HasImGui |= Regex.IsMatch(s, @"ImGui[.:]Add(Checkbox|Combobox|Slider|Input|Drag|Radio)");
                        new LuaMenu(g, s).Run();
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                if (L.En) foreach (var h in g.found.Values) h.Own = !h.Flipped && L.Mine(h.Label);
                else g.OwnChinese();
                // 漢化模組只有中文
                foreach (var h in L.En || helpers == null ? new List<Helper>() : helpers)
                {
                    g.helper = h;
                    foreach (var s in h.Texts) new LuaMenu(g, s).Run();
                }
                g.helper = null;
            }
            g.Translate(modFolder);
            var all = g.found.Values.Where(h => h.Label != null).ToList();
            // 同一個分類排在一起，沒有分類的放最後
            var first = all.GroupBy(h => h.Group).ToDictionary(x => x.Key, x => x.Key == "" ? int.MaxValue : x.Min(h => h.Order));
            g.Items.AddRange(all.OrderBy(h => first[h.Group]).ThenBy(h => h.Order));
            // 同一組裡名稱重複會分不出誰是誰，補上代號
            foreach (var same in g.Items.GroupBy(h => h.Group + "\n" + h.Label).Where(x => x.Count() > 1))
                foreach (var h in same) h.Label += L.F("（{0}）", LastParts(h.Path, 2));
            return g;
        }

        static string LastParts(string path, int n)
        {
            var p = path.Split('.');
            return string.Join(".", p.Skip(Math.Max(0, p.Length - n)).ToArray());
        }

        public static IEnumerable<string> LuaFiles(string dir)
        {
            var todo = new Stack<string>();
            todo.Push(dir);
            while (todo.Count > 0)
            {
                string d = todo.Pop();
                string[] files, dirs;
                try
                {
                    // 不跟著捷徑（連結）走，免得繞圈或跑到別的地方
                    if (d != dir && (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                    files = Directory.GetFiles(d, "*.lua");
                    dirs = Directory.GetDirectories(d);
                }
                catch { continue; }
                foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) yield return f;
                foreach (var x in dirs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase)) todo.Push(x);
            }
        }

        void Collect(JNode n, List<string> path)
        {
            if (path.Count > 12) return;
            if (n.Kind == 'o') foreach (var p in n.Props) Child(p.Key, p.Value, path);
            else if (n.Kind == 'a') for (int i = 0; i < n.Items.Count; i++) Child((i + 1).ToString(), n.Items[i], path);
        }

        void Child(string key, JNode n, List<string> path)
        {
            path.Add(key);
            if (n.IsContainer) { if (!reState.IsMatch(key)) Collect(n, path); }
            else if (n.Kind != 'z' && !char.IsDigit(key.Length > 0 ? key[0] : '0'))
            {
                List<Leaf> l;
                if (!byKey.TryGetValue(key, out l)) byKey[key] = l = new List<Leaf>();
                l.Add(new Leaf { Path = path.ToArray(), Node = n });
            }
            path.RemoveAt(path.Count - 1);
        }

        // 漢化模組只寫代號、沒寫是誰的：太短的代號（Language、Enabled）很多模組都有，不能猜
        public bool IsKey(string s) { return s != null && (helper == null || s.Length >= 10) && byKey.ContainsKey(s); }

        // 程式裡的寫法（例如 mod.Config.join.enable）→ 存檔裡的哪一項。分不出是哪一項就不要猜。
        Leaf Find(IList<string> chain)
        {
            List<Leaf> l;
            if (chain.Count == 0 || !byKey.TryGetValue(chain[chain.Count - 1], out l)) return null;
            int best = 0;
            var top = new List<Leaf>();
            foreach (var x in l)
            {
                int n = 0;
                while (n < chain.Count && n < x.Path.Length && string.Equals(chain[chain.Count - 1 - n], x.Path[x.Path.Length - 1 - n], n == 0 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) n++;
                // 前一層的名字對不起來（CoopHUD.display 和 CoopTreasure.display）就不是同一項
                int c = chain.Count - 1 - n, q = x.Path.Length - 1 - n;
                if (n == 0 || c > 0 && q >= 0 && !reGeneric.IsMatch(chain[c]) && !reGeneric.IsMatch(x.Path[q])) continue;
                if (n > best) { best = n; top.Clear(); }
                if (n == best) top.Add(x);
            }
            if (top.Count > 1) top = top.Where(x => x.Path.Take(x.Path.Length - 1).Any(p => reSettingsLike.IsMatch(p))).ToList();
            return top.Count == 1 ? top[0] : null;
        }

        public Hint Match(IList<string> chain)
        {
            var l = Find(chain);
            if (l == null) return null;
            return new Hint { Node = l.Node, Path = string.Join(".", l.Path) };
        }

        public void Add(Hint h)
        {
            if (h == null || h.Node == null) return;
            if (helper != null) h.From = helper.Name;
            else if (h.Label != null)
            {
                List<JNode> same;
                string raw = h.Label.Trim();
                if (!titled.TryGetValue(raw, out same)) titled[raw] = same = new List<JNode>();
                if (!same.Contains(h.Node)) same.Add(h.Node);
            }
            if (h.Label != null) h.Titles.Add(h.Label);
            h.RawHelp = h.Help;
            h.Tab = string.IsNullOrEmpty(h.Group) ? null : h.Group;
            h.Label = Clean(h.Label);
            if (helper != null && !HasHan(h.Label)) return; // 只借中文
            h.Help = CleanHelp(h.Help);
            h.Group = Clean(h.Group) ?? "";
            if (reProgress.IsMatch(h.Group)) return; // 成就、解鎖不是設定
            // 代號是「關掉某某」但選單寫「顯示某某」：開關的意思是反的，照代號寫才不會改錯
            string key = h.Path.Substring(h.Path.LastIndexOf('.') + 1);
            if (h.Node.Kind == 'b' && h.Label != null && (h.Inverted || reNegKey.IsMatch(key) && !reNegLabel.IsMatch(h.Label)))
            {
                h.Help = L.F("遊戲裡的選單寫成相反的「{0}」。", h.Label) + (h.Help == "" ? "" : "\n" + h.Help);
                h.Label = LuaMenu.Spaced(key);
                h.Flipped = true;
            }
            Hint old;
            if (!found.TryGetValue(h.Node, out old))
            {
                h.Order = 1000 + found.Count;
                found[h.Node] = h;
                return;
            }
            // 同一項在好幾個選單都有：缺的補上，中文的優先
            if (helper == null) { old.Titles.AddRange(h.Titles); if (old.RawHelp != h.RawHelp) old.RawHelp += " " + h.RawHelp; if (old.Tab == null) old.Tab = h.Tab; }
            if (h.Label != null && (old.Label == null || L.Mine(h.Label) && !L.Mine(old.Label))) { old.Label = h.Label; old.From = h.From; }
            // 換成中文說明時，填數字的提醒要留著
            string note = old.Help.EndsWith(Pct) ? Pct : old.Help.EndsWith(Conv) ? Conv : null;
            string body = note == null ? old.Help : old.Help.Substring(0, old.Help.Length - note.Length).Trim();
            if (h.Help != "" && (body == "" || L.Mine(h.Help) && !L.Mine(body))) old.Help = h.Help + (note != null && !h.Help.EndsWith(note) ? "\n" + note : "");
            if (old.Group == "" || L.Mine(h.Group) && !L.Mine(old.Group)) old.Group = h.Group;
            old.NumText |= h.NumText;
            if (old.Special == null) old.Special = h.Special;
            if (old.Weak && !h.Weak && h.Label != null) { old.Label = h.Label; old.Weak = false; }
            if (old.Options == null) old.Options = h.Options;
            if (old.Min == null) old.Min = h.Min;
            if (old.Max == null) old.Max = h.Max;
            // 兩個選單的編號對不起來（有的作者會寫錯）：選項名稱不可信，只留數字
            if (old.Options != null && old.Min != null && old.Options[0].Key != old.Min.Value.ToString(CultureInfo.InvariantCulture)) old.Options = null;
        }

        // ---------- 內附的中文說明 ----------
        // [資料夾名稱或工作坊編號 …]   一個模組
        // = 代號,代號,…   存檔只是一串沒有名稱的數字時，每一格各是什麼
        // # 分類
        // 代號 | 名稱 | 說明（\n 換行）| 選項（0=關,1=開 或 0..10）
        static string bundled;
        static bool simple;

        static string Bundled()
        {
            if (bundled == null) bundled = L.Resource(L.En ? "guide-en.txt" : "guide-zh.txt");
            if (L.Cn && !simple) { bundled = L.ToSimplified(bundled); simple = true; }
            return bundled;
        }

        void Translate(string folder) { Translate(folder, Bundled()); }

        static bool Section(string line, string folder)
        {
            var id = Regex.Match(folder, @"_(\d{6,})$");
            var names = line.Substring(1, line.Length - 2).ToLowerInvariant().Split(',').Select(x => x.Trim()).ToList();
            return names.Contains("*") || names.Contains(id.Success ? folder.Substring(0, id.Index) : folder) || id.Success && names.Contains(id.Groups[1].Value);
        }

        // 存檔是一串數字的模組：每一格的代號；其他模組回傳 null
        public static string[] ListKeys(string folder)
        {
            folder = folder.ToLowerInvariant();
            bool here = false;
            foreach (var raw in Bundled().Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]")) here = Section(line, folder);
                else if (here && line.StartsWith("=")) return line.Substring(1).Split(',').Select(x => x.Trim()).ToArray();
            }
            return null;
        }

        public void Translate(string folder, string text)
        {
            folder = folder.ToLowerInvariant();
            bool here = false, whole = false;
            string group = "";
            int order = 0;
            var mine = new List<KeyValuePair<Hint, string>>();
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line == "") continue;
                if (line[0] == '[' && line.EndsWith("]"))
                {
                    here = Section(line, folder);
                    whole = false;
                    group = "";
                    continue;
                }
                if (!here) continue;
                if (line[0] == '=') { whole = true; continue; }
                if (line[0] == '#') { group = line.Substring(1).Trim(); continue; }
                if (line[0] == '!') // 不要顯示的（玩笑設定、選單自己的設定）
                {
                    string head = line.Substring(1).Trim();
                    foreach (var k in found.Where(x => ("." + x.Value.Path + ".").Contains("." + head + ".")).Select(x => x.Key).ToList()) found.Remove(k);
                    continue;
                }
                var c = line.Split('|').Select(x => x.Trim()).ToArray();
                if (c.Length < 2) continue;
                var leaf = Find(c[0].Split('.'));
                if (leaf == null) continue;
                Hint h;
                if (!found.TryGetValue(leaf.Node, out h)) found[leaf.Node] = h = new Hint { Node = leaf.Node, Path = string.Join(".", leaf.Path) };
                // 說明裡「^」後面是填數字要知道的事，作者自己有寫說明也要留著
                string help = c.Length > 2 ? c[2].Replace("\\n", "\n") : "", must = "";
                int cut = help.IndexOf('^');
                if (cut >= 0) { must = help.Substring(cut + 1).Trim(); help = help.Substring(0, cut).Trim() + must; }
                bool keepHelp = h.Own && L.Mine(h.Help);
                if (!h.Own) { h.Label = c[1]; h.From = null; h.Translated = true; }
                if (!keepHelp) h.Help = help;
                else if (must != "") h.Help += "\n" + must;
                h.Whole = whole;
                h.Order = order++;
                mine.Add(new KeyValuePair<Hint, string>(h, group));
                if (c.Length < 4 || c[3] == "" || h.Own && h.Options != null && h.Options.All(x => L.Mine(x.Value))) continue;
                h.Options = null;
                h.Min = h.Max = null;
                if (c[3][0] == '@') { h.Special = c[3]; continue; }
                var range = Regex.Match(c[3], @"^(-?[\d.]+)\.\.(-?[\d.]+)$");
                if (range.Success) { h.Min = Num(range.Groups[1].Value); h.Max = Num(range.Groups[2].Value); }
                else h.Options = c[3].Split(',').Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2)
                    .Select(x => new KeyValuePair<string, string>(x[0].Trim(), x[1].Trim())).ToList();
            }
            // 分類也優先用作者的；作者只寫了一部分的話，混在一起會很亂，就用內附的
            bool own = mine.Count > 0 && mine.Count(x => x.Key.Own && L.Mine(x.Key.Group)) * 5 >= mine.Count * 4;
            // 查不到分類的項目，跟著同一組的其他項目走
            var near = mine.Where(x => L.Mine(x.Key.Group)).GroupBy(x => x.Value).ToDictionary(x => x.Key, x => x.GroupBy(y => y.Key.Group).OrderByDescending(y => y.Count()).First().Key);
            string to;
            foreach (var x in mine) if (!own || !L.Mine(x.Key.Group)) x.Key.Group = own && near.TryGetValue(x.Value, out to) ? to : x.Value;
        }

        public static double? Num(string s)
        {
            double d;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : (double?)null;
        }

        // ---------- 文字整理 ----------
        public static bool HasHan(string s) { return s != null && s.Any(c => c >= 0x4E00 && c <= 0x9FFF); }

        public static string Clean(string s)
        {
            if (s == null) return null;
            s = Regex.Replace(s, @"%[-\d.]*[a-zA-Z%]", " ");
            s = new string(s.Where(c => c >= ' ' && (c < 0xE000 || c > 0xF8FF)).ToArray()); // 選單用的圖示字
            s = Regex.Replace(s, @"\s+", " ").Trim().Trim('-', '=', '<', '>', '[', ']', '~', '*', ' ');
            s = Regex.Replace(s, @"\s*[:：]\s*[xX+\-#]?\s*$", "").Trim();
            if (s.Length < 2 && !HasHan(s) || s.Length > 90 || !s.Any(char.IsLetter)) return null;
            s = L.Script(s);
            return Capital(s);
        }

        // 檔名（log.txt）和代號不要改大小寫
        static string Capital(string s) { return char.IsLower(s[0]) && !Regex.IsMatch(s, @"^[a-z]+\.[a-z]") ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s; }

        static string CleanHelp(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            s = new string(s.Where(c => (c >= ' ' || c == '\n') && (c < 0xE000 || c > 0xF8FF)).ToArray());
            var lines = s.Split('\n').Select(x => Regex.Replace(x, @"\s+", " ").Trim()).Where(x => x != "").ToList();
            // 有些模組同一段說明放兩種語言
            if (lines.Any(L.Mine) && !lines.All(L.Mine)) lines = lines.Where(L.Mine).ToList();
            s = string.Join("\n", lines.ToArray());
            if (s.Length > 400) s = s.Substring(0, 398) + "…";
            s = Regex.Replace(s, @"[,;.\s]*\bdefault( is)?\s*$", "", RegexOptions.IgnoreCase); // 後面的值是程式算的，抓不到
            if (s.Contains("%") && Regex.IsMatch(s, @"%[-\d.]*[a-z]") || s.Count(char.IsLetter) < 4 && !HasHan(s) || !s.Contains(" ") && !HasHan(s)) return "";
            return Capital(L.Script(s));
        }

        // 逐字轉換轉不好的詞，順便換成台灣的說法
        static readonly string[] words =
        {
            "菜單", "選單", "控制臺", "控制台", "鼠標", "滑鼠", "設置", "設定", "默認", "預設", "概率", "機率", "几率", "機率", "幾率", "機率", "游戲", "遊戲", "屏幕", "螢幕", "兼容", "相容",
            "沖突", "衝突", "饑餓", "飢餓", "永恒", "永恆", "并給", "並給", "并且", "並且", "兩只", "兩隻", "裂口尸", "裂口屍", "存盤", "存檔", "加載", "載入", "音頻", "音訊", "字符", "字元", "信息", "資訊",
            "手柄", "手把", "按鈕鍵", "按鍵", "并", "並", "于", "於", "標簽", "標籤", "做視頻", "做影片", "視頻", "影片", "仿制", "仿製", "性能", "效能", "可交互", "可互動", "家里", "家裡", "夢里", "夢裡", "游魂", "遊魂", "游玩", "遊玩", "戰斗", "戰鬥", "決斗", "決鬥", "搏斗", "搏鬥", "范圍", "範圍", "干凈", "乾淨", "干等", "乾等", "么", "麼", "松開", "鬆開", "松手", "鬆手", "放松", "放鬆",
            "剩余", "剩餘", "多余", "多餘", "其余", "其餘", "重制", "重製", "制作", "製作", "復制", "複製", "關系", "關係", "特征", "特徵", "日志", "日誌", "坐標", "座標", "圖標", "圖示", "界面", "介面", "文本", "文字",
            "搜索", "搜尋", "居中", "置中", "懸停", "停留", "鼠標指針", "滑鼠指標", "指針", "指標", "當前", "目前", "字段", "欄位", "高亮", "標亮", "光標", "游標", "搖杆", "搖桿", "書簽", "書籤", "淡顯", "變淡", "里面", "裡面", "房間里", "房間裡", "控制台指令", "主控台指令"
        };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LCMapStringW")]
        static extern int LCMapString(int locale, uint flags, string src, int srcLen, StringBuilder dst, int dstLen);

        static string Map(string s, uint flag)
        {
            var sb = new StringBuilder(s.Length + 1);
            int n = LCMapString(0x0804, flag, s, s.Length, sb, s.Length);
            return n > 0 ? sb.ToString(0, Math.Min(n, sb.Length)) : s;
        }

        public static bool IsTraditional(string s) { try { return HasHan(s) && Map(s, 0x02000000) != s; } catch { return false; } }

        // 簡體 → 繁體（逐字）。已經是繁體的不動，免得「里」「后」這種字被改錯。
        public static string ToTraditional(string s)
        {
            if (!HasHan(s)) return s;
            s = s.Replace("幾率", "機率");
            try
            {
                if (Map(s, 0x02000000) != s) return s;
                string r = Map(s, 0x04000000);
                for (int i = 0; i < words.Length; i += 2) r = r.Replace(words[i], words[i + 1]);
                r = Regex.Replace(r, "(?<![公英海克米萬千鄰特])里(?![程克斯奧昂拉])", "裡");
                return Regex.Replace(r, "(?<![皇太王])后(?!妃)", "後");
            }
            catch { return s; }
        }
    }

    // 從一個 .lua 檔找出選單項目
    class LuaMenu
    {
        struct Tok { public char K; public string S; } // s 文字 / n 數字 / i 名稱 / p 符號

        readonly Guide g;
        readonly List<Tok> t = new List<Tok>();
        int[] match;
        readonly Dictionary<string, int> tables = new Dictionary<string, int>();      // 變數名 → 清單的「{」位置
        readonly Dictionary<string, string> titles = new Dictionary<string, string>(); // ImGui 分頁代號 → 標題
        readonly Dictionary<string, List<string>> alias = new Dictionary<string, List<string>>(StringComparer.Ordinal); // local cfg = mod.Config.CoopHUD
        readonly Dictionary<string, int> firsts = new Dictionary<string, int>();       // 「函式＋第一個參數」出現幾次；重複很多次的是分類，不是名稱
        readonly Dictionary<string, string> helps = new Dictionary<string, string>();  // ImGui 元件代號 → 說明
        readonly Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);  // 文字表：代號 = { zh = 中文, en = 英文 }
        readonly Dictionary<string, double?> consts = new Dictionary<string, double?>(StringComparer.Ordinal); // local MODE_A = 1；寫過不同的值就是 null
        readonly Dictionary<string, int> funcs = new Dictionary<string, int>(StringComparer.Ordinal);        // 函式名 → 「function」的位置

        public LuaMenu(Guide guide, string source) { g = guide; Lex(source); Pair(); }

        // ---------- 切成一個一個的字 ----------
        void Lex(string s)
        {
            int i = 0, n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c) || c == '\uFEFF') { i++; continue; }
                if (c == '-' && i + 1 < n && s[i + 1] == '-')
                {
                    int lv = i + 2 < n ? LongOpen(s, i + 2) : -1;
                    if (lv >= 0) { LongBody(s, i + 2, lv, out i); continue; }
                    while (i < n && s[i] != '\n') i++;
                    continue;
                }
                if (c == '"' || c == '\'') { t.Add(new Tok { K = 's', S = Quoted(s, ref i) }); continue; }
                if (c == '[')
                {
                    int lv = LongOpen(s, i);
                    if (lv >= 0) { t.Add(new Tok { K = 's', S = LongBody(s, i, lv, out i) }); continue; }
                }
                if (char.IsLetter(c) || c == '_')
                {
                    int b = i;
                    while (i < n && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    t.Add(new Tok { K = 'i', S = s.Substring(b, i - b) });
                    continue;
                }
                if (char.IsDigit(c) || c == '.' && i + 1 < n && char.IsDigit(s[i + 1]))
                {
                    int b = i;
                    while (i < n && (char.IsLetterOrDigit(s[i]) || s[i] == '.' && !(i + 1 < n && s[i + 1] == '.'))) i++;
                    t.Add(new Tok { K = 'n', S = s.Substring(b, i - b) });
                    if (i == b) i++;
                    continue;
                }
                if (c == '.' && i + 1 < n && s[i + 1] == '.')
                {
                    int b = i;
                    while (i < n && s[i] == '.' && i - b < 3) i++;
                    t.Add(new Tok { K = 'p', S = s.Substring(b, i - b) });
                    continue;
                }
                if ("=<>~".IndexOf(c) >= 0 && i + 1 < n && s[i + 1] == '=') { t.Add(new Tok { K = 'p', S = s.Substring(i, 2) }); i += 2; continue; }
                t.Add(new Tok { K = 'p', S = c.ToString() });
                i++;
            }
        }

        static int LongOpen(string s, int i)
        {
            if (s[i] != '[') return -1;
            int k = i + 1;
            while (k < s.Length && s[k] == '=') k++;
            return k < s.Length && s[k] == '[' ? k - i - 1 : -1;
        }

        static string LongBody(string s, int i, int lv, out int next)
        {
            int b = i + lv + 2;
            string close = "]" + new string('=', lv) + "]";
            int e = s.IndexOf(close, b, StringComparison.Ordinal);
            if (e < 0) { next = s.Length; return s.Substring(b); }
            next = e + close.Length;
            return s.Substring(b, e - b);
        }

        static string Quoted(string s, ref int i)
        {
            char q = s[i++];
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != q && s[i] != '\n')
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i++]); continue; }
                char e = s[i + 1];
                i += 2;
                if (e == 'n') sb.Append('\n');
                else if (e == 't') sb.Append(' ');
                else if (e == 'u' && i < s.Length && s[i] == '{')
                {
                    int close = s.IndexOf('}', i), cp;
                    if (close > 0 && close - i < 10 && int.TryParse(s.Substring(i + 1, close - i - 1), NumberStyles.HexNumber, null, out cp) && cp < 0x110000 && (cp < 0xD800 || cp > 0xDFFF)) sb.Append(char.ConvertFromUtf32(cp));
                    if (close > 0) i = close + 1;
                }
                else if (char.IsDigit(e)) { while (i < s.Length && char.IsDigit(s[i])) i++; }
                else if (e != '\r') sb.Append(e);
            }
            if (i < s.Length && s[i] == q) i++;
            return sb.ToString();
        }

        // 括號和 function…end 配對，這樣拆參數時才不會被裡面的逗號騙到
        void Pair()
        {
            match = new int[t.Count];
            var st = new Stack<int>();
            for (int i = 0; i < t.Count; i++)
            {
                match[i] = -1;
                string s = t[i].S;
                if (t[i].K == 'p' && (s == "(" || s == "{" || s == "[") || t[i].K == 'i' && (s == "function" || s == "if" || s == "do" || s == "repeat")) { st.Push(i); continue; }
                string open = null;
                if (t[i].K == 'p') open = s == ")" ? "(" : s == "}" ? "{" : s == "]" ? "[" : null;
                else if (t[i].K == 'i' && (s == "end" || s == "until")) open = "end";
                if (open == null) continue;
                // 語法有錯的檔案：丟掉配不起來的，盡量繼續
                while (st.Count > 0)
                {
                    int o = st.Pop();
                    bool ok = open == "end" ? t[o].K == 'i' : t[o].K == 'p' && t[o].S == open;
                    if (!ok) continue;
                    match[o] = i;
                    match[i] = o;
                    break;
                }
            }
        }

        bool Is(int i, string p) { return i >= 0 && i < t.Count && t[i].K == 'p' && t[i].S == p; }
        bool Word(int i, string w) { return i >= 0 && i < t.Count && t[i].K == 'i' && t[i].S == w; }

        struct Range { public int A, B; public Range(int a, int b) { A = a; B = b; } public int Len { get { return B - A; } } } // [A, B)

        List<Range> Split(int open)
        {
            var r = new List<Range>();
            int end = match[open];
            if (end < 0) return r;
            int b = open + 1;
            for (int i = open + 1; i < end; i++)
            {
                if (match[i] > i) { i = match[i]; continue; }
                if (!Is(i, ",") && !Is(i, ";")) continue;
                r.Add(new Range(b, i));
                b = i + 1;
            }
            if (b < end) r.Add(new Range(b, end));
            return r;
        }

        // { a = …, ["b"] = …, … } → 有名字的欄位，沒名字的放在 list
        Dictionary<string, Range> Fields(int open, List<Range> list)
        {
            var d = new Dictionary<string, Range>(StringComparer.Ordinal);
            foreach (var r in Split(open))
            {
                if (r.Len > 2 && t[r.A].K == 'i' && Is(r.A + 1, "=")) d[t[r.A].S] = new Range(r.A + 2, r.B);
                else if (r.Len > 4 && Is(r.A, "[") && t[r.A + 1].K == 's' && Is(r.A + 2, "]") && Is(r.A + 3, "=")) d[t[r.A + 1].S] = new Range(r.A + 4, r.B);
                else if (list != null && r.Len > 0 && !(Is(r.A, "[") && match[r.A] > 0 && Is(match[r.A] + 1, "="))) list.Add(r);
            }
            return d;
        }

        // ---------- 取文字 ----------
        static readonly HashSet<string> dull = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "on", "off", "true", "false", "enabled", "disabled", "enable", "disable", "yes", "no", "none", "auto", "是", "否", "开", "关", "開", "關", "开启", "关闭", "開啟", "關閉" };

        static bool Meaningful(string s)
        {
            string x = s.Trim().TrimEnd(':', '：').Trim();
            return x.Length > 1 && !dull.Contains(x) && x.Any(char.IsLetter) || Guide.HasHan(x) && !dull.Contains(x);
        }

        // Txt(lang, "代號")：文字放在另一張表裡
        string Text(int i) { string v; return texts.TryGetValue(t[i].S, out v) ? v : t[i].S; }

        List<string> Literals(Range r)
        {
            var l = new List<string>();
            for (int i = r.A; i < r.B; i++)
                if (t[i].K == 's' && !(Is(i - 1, "[") && Is(i + 1, "]")) && !Is(i - 1, "==") && !Is(i - 1, "~=") && Meaningful(Text(i))) l.Add(Text(i));
            return l.Any(L.Mine) ? l.Where(L.Mine).ToList() : l;
        }

        // 沒有空格、像程式代號的字（例如翻譯表的索引）不能拿來當名稱
        static bool CodeLike(string s)
        {
            s = s.Trim();
            return !Guide.HasHan(s) && !s.Contains(" ") && (s.Contains("_") || Regex.IsMatch(s, @"[a-z\d][A-Z]") || s.Contains("."));
        }

        // 漢化模組常寫成「簡體 and … or 繁體」：有繁體就用繁體，不要兩種接在一起
        string Best(Range r)
        {
            bool either = false;
            for (int i = r.A; i < r.B; i++) either |= Word(i, "or");
            if (!either) return Join(r);
            var l = Literals(r).Where(x => !CodeLike(x)).ToList();
            return (L.Cn ? l.FirstOrDefault(x => Guide.HasHan(x) && !Guide.IsTraditional(x)) : l.FirstOrDefault(Guide.IsTraditional)) ?? l.FirstOrDefault();
        }

        string First(Range r) { return Literals(r).FirstOrDefault(x => !CodeLike(x) && !Regex.IsMatch(x, "^(invalid|unknown|error|none|nil|on|off)$", RegexOptions.IgnoreCase)); }

        string Join(Range r)
        {
            var l = Literals(r).Where(x => !CodeLike(x)).ToList();
            return string.Join(" ", l.ToArray());
        }

        // 說明文字拆成好幾行時，單獨一行的 on / no 也要留著
        string JoinAll(Range r)
        {
            var l = new List<string>();
            for (int i = r.A; i < r.B; i++) if (t[i].K == 's' && !(Is(i - 1, "[") && Is(i + 1, "]")) && !Is(i - 1, "==") && Text(i).Any(char.IsLetter) && !CodeLike(Text(i))) l.Add(Text(i).Trim());
            if (l.Any(L.Mine)) l = l.Where(L.Mine).ToList();
            return string.Join(" ", l.ToArray());
        }

        string Key(Range r) { return r.Len == 1 && t[r.A].K == 's' && g.IsKey(t[r.A].S) ? t[r.A].S : null; }

        // 函式裡 return 後面的那一段（最後一個 return）；不是函式就原樣
        Range Returned(Range r)
        {
            if (!Word(r.A, "function")) return r;
            int last = -1;
            for (int i = r.A; i < r.B; i++) if (Word(i, "return")) last = i;
            if (last < 0) return new Range(r.B, r.B);
            int e = last + 1;
            while (e < r.B && !Word(e, "end") && !Word(e, "else") && !Word(e, "elseif") && !Is(e, ";")) e = match[e] > e ? match[e] + 1 : e + 1;
            return new Range(last + 1, Math.Min(e, r.B));
        }

        // a.b["c"].d → [a, b, c, d]
        List<string> Chain(int i, int end, out int next)
        {
            var c = new List<string> { t[i].S };
            i++;
            while (i < end)
            {
                if ((Is(i, ".") || Is(i, ":")) && i + 1 < end && t[i + 1].K == 'i') { c.Add(t[i + 1].S); i += 2; }
                else if (Is(i, "[") && Is(i + 2, "]") && (t[i + 1].K == 's' || t[i + 1].K == 'n')) { c.Add(t[i + 1].S); i += 3; }
                else if (Is(i, "(") && match[i] == i + 1) i += 2; // Settings().x
                else break;
            }
            next = i;
            return c;
        }

        Hint FindKey(Range r, out bool exact)
        {
            exact = false;
            for (int i = r.A; i < r.B;)
            {
                if (t[i].K != 'i') { i++; continue; }
                int n;
                var c = Chain(i, r.B, out n);
                List<string> full;
                for (int k = 0; k < 3 && alias.TryGetValue(c[0], out full) && full[0] != c[0]; k++) c = full.Concat(c.Skip(1)).ToList();
                var h = c.Count > 1 && g.Rooted(c[0]) ? g.Match(c) : null;
                if (h != null)
                {
                    // 整段就是「那個值」（或加上 or 預設值），範圍和選項才能直接套
                    exact = i == r.A && (n == r.B || Word(n, "or") && r.B - n <= 3);
                    h.Inverted = i == r.A + 1 && Word(r.A, "not") && n == r.B;
                    return h;
                }
                i = Math.Max(n, i + 1);
            }
            return null;
        }

        // 用函式拿設定的寫法：math.floor(tonumber(get_config("代號", "0.25")) * 100)
        Hint Getter(Range r, out double scale)
        {
            scale = 1;
            for (int i = r.A; i + 2 < r.B; i++)
            {
                if (t[i].K != 'i' || !Is(i + 1, "(") || match[i + 1] < 0 || match[i + 1] >= r.B || t[i + 2].K != 's' || !g.IsKey(t[i + 2].S) || !Is(i + 3, ",") && !Is(i + 3, ")")) continue;
                if (!Regex.IsMatch(t[i].S, "get|load|read|config|setting|option", RegexOptions.IgnoreCase)) continue;
                var h = g.Match(new[] { t[i + 2].S });
                if (h == null) return null;
                int ops = 0;
                for (int k = match[i + 1] + 1; k < r.B; k++)
                {
                    if (!Is(k, "*") && !Is(k, "/") && !Is(k, "+") && !Is(k, "-")) continue;
                    if (Is(k, "-") && (t[k - 1].K == 'i' && Word(k - 1, "or") || t[k - 1].K == 'p' && !Is(k - 1, ")") && !Is(k - 1, "]"))) continue; // 負號，不是減
                    ops++;
                    double? by = Is(k, "*") && k + 1 < r.B && t[k + 1].K == 'n' ? Guide.Num(t[k + 1].S) : null;
                    scale = by > 0 ? by.Value : 0;
                }
                if (ops > 1) scale = 0; // 算法太複雜，範圍不可信
                for (int k = r.A; k < i; k++) h.NumText |= Word(k, "tonumber");
                h.NumText &= h.Node.Kind == 's' && Json.FixNumber(h.Node.Str) != null;
                if (h.Node.Kind == 's' && (h.Node.Str == "true" || h.Node.Str == "false")) h.Options = Options(new[] { "false", "true" }, new[] { L.T("關"), L.T("開") });
                return h;
            }
            return null;
        }

        // { infoText = {…}, displayTable = … } 只取說明那一格，不要把選項名稱也接進來
        string Help(Range r)
        {
            if (!Is(r.A, "{")) return JoinAll(r);
            var f = Fields(r.A, null);
            string k = Pick(f, "infoText", "Info", "info", "help", "Help", "tooltip", "desc", "description", "strset");
            return k != null ? JoinAll(f[k]) : f.Count > 0 ? "" : JoinAll(r);
        }

        double? Value(Range r)
        {
            if (r.Len == 1 && t[r.A].K == 'n') return Guide.Num(t[r.A].S);
            double? c;
            if (r.Len == 1 && t[r.A].K == 'i' && consts.TryGetValue(t[r.A].S, out c)) return c;
            if (r.Len == 2 && Is(r.A, "-") && t[r.A + 1].K == 'n') return -Guide.Num(t[r.A + 1].S);
            return null;
        }

        double? Number(Dictionary<string, Range> f, params string[] names)
        {
            foreach (var n in names)
            {
                Range r;
                if (!f.TryGetValue(n, out r)) continue;
                var v = Value(r);
                if (v != null) return v;
            }
            return null;
        }

        // 全部都是文字的清單；給變數名稱時去找那個變數
        List<string> TextList(Range r)
        {
            int open = r.A;
            if (r.Len > 0 && t[r.A].K == 'i')
            {
                // 變數，或 options.choices 這種欄位
                int n;
                var c = Chain(r.A, r.B, out n);
                if (n != r.B || !tables.TryGetValue(c[c.Count - 1], out open)) return null;
            }
            if (r.Len < 1 || !Is(open, "{")) return null;
            var l = new List<string>();
            foreach (var x in Split(open))
            {
                if (x.Len != 1 || t[x.A].K != 's') return null;
                l.Add(t[x.A].S);
            }
            return l.Count > 1 ? l : null;
        }

        static List<KeyValuePair<string, string>> Options(IList<string> values, IList<string> names)
        {
            return names.Select((x, i) => new KeyValuePair<string, string>(values[i], Guide.Clean(x) ?? x.Trim())).ToList();
        }

        static List<string> Count(int from, int n) { return Enumerable.Range(from, n).Select(i => i.ToString()).ToList(); }

        static string Pick(Dictionary<string, Range> f, params string[] names) { return names.FirstOrDefault(f.ContainsKey); }

        // 顯示文字時用到的中文清單（MODE_LABELS_ZH[現在的值]）→ 每個值的名稱
        List<KeyValuePair<string, string>> Shown(Range r, double? min, double? max, int depth)
        {
            if (min == null || max == null || max - min < 1 || max - min > 20 || min % 1 != 0 || max % 1 != 0) return null;
            int lo = (int)min.Value, n = (int)(max.Value - min.Value) + 1;
            for (int i = r.A; i < r.B; i++)
            {
                if (t[i].K != 'i' || Is(i - 1, ".") || Is(i - 1, ":")) continue;
                int at;
                if (tables.TryGetValue(t[i].S, out at))
                {
                    var names = new string[n];
                    var parts = Split(at);
                    bool ok = parts.Count == n;
                    for (int k = 0; k < parts.Count && ok; k++)
                    {
                        var x = parts[k];
                        double? key = lo + k;
                        if (Is(x.A, "[") && Is(x.A + 2, "]") && Is(x.A + 3, "=")) { key = Value(new Range(x.A + 1, x.A + 2)); x = new Range(x.A + 4, x.B); }
                        ok = x.Len == 1 && t[x.A].K == 's' && (L.Mine(t[x.A].S) || Guide.HasHan(t[x.A].S)) && key >= lo && key < lo + n && names[(int)key.Value - lo] == null;
                        if (ok) names[(int)key.Value - lo] = t[x.A].S;
                    }
                    if (ok) return Options(Count(lo, n), names);
                }
                if (depth > 0 && Is(i + 1, "(") && funcs.TryGetValue(t[i].S, out at) && match[at] > at)
                {
                    var o = Shown(new Range(at + 1, match[at]), min, max, depth - 1);
                    if (o != null) return o;
                }
            }
            return null;
        }

        // 給中文版 Mod Config Menu 的對照表
        void OwnTable(int i)
        {
            var a = Split(i + 1);
            if (t[i].S.StartsWith("SetSubcategoryNameTranslate") && a.Count == 3)
            {
                if (a[1].Len == 1 && a[2].Len == 1 && t[a[1].A].K == 's' && t[a[2].A].K == 's') { g.AddTab(t[a[1].A].S, t[a[2].A].S); return; }
                // 名稱放在迴圈的清單裡：{ "Map", "地图" }
                for (int k = 0; k < t.Count; k++)
                    if (Is(k, "{") && match[k] == k + 4 && t[k + 1].K == 's' && Is(k + 2, ",") && t[k + 3].K == 's' && Regex.IsMatch(t[k + 1].S, @"^[A-Za-z][A-Za-z ]*$")) g.AddTab(t[k + 1].S, t[k + 3].S);
                return;
            }
            bool info = t[i].S == "TranslateOptionsInfoTextWithTable";
            if (!info && t[i].S != "TranslateOptionsDisplayWithTable" || a.Count != 3) return;
            int open = a[2].A;
            if (t[open].K == 'i' && (a[2].Len != 1 || !tables.TryGetValue(t[open].S, out open)) || !Is(open, "{")) return;
            string tab = a[1].Len == 1 && t[a[1].A].K == 's' ? t[a[1].A].S : null;
            var list = new List<Range>();
            foreach (var kv in Fields(open, list)) if (info && kv.Value.Len == 1 && t[kv.Value.A].K == 's') g.AddInfo(kv.Key, t[kv.Value.A].S);
            foreach (var x in list)
            {
                if (!Is(x.A, "{")) continue;
                var p = Split(x.A);
                if (p.Count == 2 && p[0].Len == 1 && p[1].Len == 1 && t[p[0].A].K == 's' && t[p[1].A].K == 's') if (!info) g.AddRule(tab, t[p[0].A].S, t[p[1].A].S);
            }
        }

        // ---------- 找選單 ----------
        public void Run()
        {
            for (int i = 0; i + 2 < t.Count; i++)
            {
                if (Word(i, "function") && match[i] > 0)
                {
                    if (t[i + 1].K == 'i' && Is(i + 2, "(")) funcs[t[i + 1].S] = i;
                    else if (i > 1 && Is(i - 1, "=") && t[i - 2].K == 'i') funcs[t[i - 2].S] = i;
                }
                if (t[i].K != 'i' || !Is(i + 1, "=")) continue;
                if (Is(i + 2, "{") && match[i + 2] > 0)
                {
                    tables[t[i].S] = i + 2;
                    var f = Fields(i + 2, null);
                    Range z;
                    if (f.Count < 5 && f.ContainsKey("zh") && f.TryGetValue(L.En ? "en" : "zh", out z) && z.Len == 1 && t[z.A].K == 's' && L.Mine(t[z.A].S)) texts[t[i].S] = t[z.A].S;
                }
                else if (Word(i - 1, "local") && t[i + 2].K == 'n')
                {
                    double? v = i + 3 < t.Count && t[i + 3].K == 'p' && "+-*/%^..".Contains(t[i + 3].S) ? null : Guide.Num(t[i + 2].S), was;
                    consts[t[i].S] = consts.TryGetValue(t[i].S, out was) && was != v ? null : v;
                }
            }
            for (int i = 0; i + 4 < t.Count; i++)
            {
                if (!Word(i, "local") || t[i + 1].K != 'i' || !Is(i + 2, "=") || t[i + 3].K != 'i') continue;
                int n;
                var c = Chain(i + 3, t.Count, out n);
                // 只收「就是另一個東西的簡稱」，後面還有運算的不算
                if (c.Count > 1 && (n >= t.Count || t[n].K == 'i' && t[n].S != "or" && t[n].S != "and" || Is(n, ";"))) alias[t[i + 1].S] = c;
            }
            for (int i = 0; i + 1 < t.Count; i++)
            {
                if (t[i].K != 'i' || !Is(i + 1, "(") || match[i + 1] < 0 || Word(i - 1, "function")) continue;
                if (t[i + 2].K == 's' && Is(i + 3, ",")) { string id = t[i].S + "\u0001" + t[i + 2].S; int n; firsts.TryGetValue(id, out n); firsts[id] = n + 1; }
                if (t[i].S.Contains("Translate")) OwnTable(i);
                if (t[i].S != "AddTab" && t[i].S != "SetHelpmarker") continue;
                var a = Split(i + 1);
                if (t[i].S == "AddTab" && a.Count >= 3) titles[Raw(a[1])] = First(a[2]);
                if (t[i].S == "SetHelpmarker" && a.Count >= 2) helps[Raw(a[0])] = Join(a[1]);
            }
            for (int i = 0; i < t.Count; i++)
            {
                if (Is(i, "{") && match[i] > 0) Table(i);
                else if (t[i].K == 'i' && Is(i + 1, "(") && match[i + 1] > 0 && !Definition(i)) Call(i);
            }
        }

        // 包住這一格的外面那個「{」
        int Outer(int open)
        {
            for (int i = open - 1; i >= 0; i--)
            {
                if (match[i] >= 0 && match[i] < i) { i = match[i]; continue; }
                if (Is(i, "{") && match[i] > open) return i;
            }
            return -1;
        }

        bool Definition(int i)
        {
            while (i > 1 && (Is(i - 1, ".") || Is(i - 1, ":"))) i -= 2;
            return Word(i - 1, "function");
        }

        string Raw(Range r)
        {
            var sb = new StringBuilder();
            for (int i = r.A; i < r.B; i++) sb.Append(t[i].S).Append('\u0001');
            return sb.ToString();
        }

        void Call(int i)
        {
            string name = t[i].S;
            var a = Split(i + 1);
            if (a.Count < 2) return;
            if (name == "AddSetting") { Mcm(a); return; }
            if (Is(i - 1, ".") && Word(i - 2, "ImGui") && Regex.IsMatch(name, "^Add(Checkbox|Combobox|Slider|Input|Drag|Radio)")) { ImGuiItem(name, a); return; }
            // 自製的小函式：MakeCheckBox(分頁, '代號', 名稱, 說明)、CreateSlider(名稱, '代號', …)
            for (int k = 0; k < a.Count; k++)
            {
                string key = Key(a[k]);
                if (key == null) continue;
                Hint h = g.Match(new[] { key });
                if (h == null) return;
                int next = k + 1, seen = 0;
                string label = next < a.Count && !Word(a[next].A, "function") && !Is(a[next].A, "{") ? First(a[next]) : null;
                string before = k > 0 && a[k - 1].Len == 1 ? First(a[k - 1]) : null;
                if (before != null && k == 1) firsts.TryGetValue(name + "\u0001" + before, out seen);
                if (before != null && seen < 2 && k + 1 < a.Count && (label == null || k > 1 && label.Length > before.Length && label.TrimEnd().EndsWith(".")))
                {
                    label = before;
                    next = k;
                    h.Weak = true;
                }
                if (label == null || g.IsKey(label.Trim())) return;
                h.Label = label;
                // 名稱後面第一段有文字的參數就是說明
                for (int j = next + 1; j < a.Count && h.Help == ""; j++)
                    if (!Word(a[j].A, "function") && !(Is(a[j].A, "{") && TextList(a[j]) != null && Join(a[j]).Length < 25)) h.Help = Help(a[j]);
                if (h.Node.Kind == 'n' && Regex.IsMatch(name, "number|slider|int|float", RegexOptions.IgnoreCase) && next + 2 < a.Count)
                {
                    double? lo = Value(a[next + 1]), hi = Value(a[next + 2]);
                    if (lo != null && hi > lo) { h.Min = lo; h.Max = hi; }
                }
                // { offText = "True", onText = "False" }：存檔是關的時候選單寫「是」，意思相反
                for (int j = i + 1; j < match[i + 1]; j++)
                    if (Word(j, "offText") && Is(j + 1, "=") && t[j + 2].K == 's' && Regex.IsMatch(t[j + 2].S, "^(true|on|yes|enabled?)$", RegexOptions.IgnoreCase)) h.Inverted = true;
                string title;
                if (k > 0 && titles.TryGetValue(Raw(a[0]), out title)) h.Group = title;
                else if (k > 0 && a[0].Len == 1 && t[a[0].A].K == 's' && t[a[0].A].S != label) h.Group = t[a[0].A].S;
                // 沒有標題的分頁，看變數名稱是不是成就
                if (k > 0 && a[0].Len == 1 && Regex.IsMatch(t[a[0].A].S, "achiev|unlock", RegexOptions.IgnoreCase)) return;
                g.Add(h);
                return;
            }
        }

        void Mcm(List<Range> a)
        {
            var last = a[a.Count - 1];
            if (!Is(last.A, "{")) return;
            var f = Fields(last.A, null);
            Range r;
            bool exact = false;
            Hint h = null;
            if (f.TryGetValue("CurrentSetting", out r))
            {
                h = FindKey(Returned(r), out exact);
                bool x;
                if (h == null) h = FindKey(r, out x);
            }
            if (h == null) return;
            if (f.TryGetValue("Display", out r))
            {
                h.Label = First(Returned(r));
                if (h.Label == null || dull.Contains(h.Label.Trim())) h.Label = Literals(r).FirstOrDefault(x => x.TrimEnd().EndsWith(":") && !CodeLike(x));
                // 名稱是代號（"MaxSpeed: "）：自己不好看，但作者的中文對照表會用到
                h.Titles.AddRange(Literals(Returned(r)).Take(1));
                // if 中文版 then return "爆炸: " end return "Explosion: "：前面那個 return 才是中文
                for (int i = r.A + 1; i < r.B && h.Label != null && !L.Mine(h.Label); i++)
                    if (t[i].K == 's' && Word(i - 1, "return") && L.Mine(t[i].S)) h.Label = t[i].S;
            }
            if (f.TryGetValue("Info", out r))
            {
                r = Returned(r);
                h.Help = JoinAll(r);
                // 每一格是一行
                if (Is(r.A, "{") && match[r.A] == r.B - 1 && L.Mine(h.Help)) h.Help = string.Join(L.En ? " " : "\n", Split(r.A).Select(JoinAll).Where(L.Mine).ToArray());
            }
            if (f.TryGetValue("Type", out r) && r.Len > 0) { string ty = t[r.B - 1].S; h.Special = ty == "KEYBIND_KEYBOARD" ? "@key" : ty == "KEYBIND_CONTROLLER" ? "@pad" : null; }
            if (a.Count >= 3 && a[1].Len == 1 && t[a[1].A].K == 's') h.Group = t[a[1].A].S;
            if (exact && h.Node.Kind == 'n')
            {
                h.Min = Number(f, "Minimum"); h.Max = Number(f, "Maximum");
                if (f.TryGetValue("Display", out r)) h.Options = Shown(r, h.Min, h.Max, 1);
            }
            g.Add(h);
        }

        void ImGuiItem(string name, List<Range> a)
        {
            if (a.Count < 4) return;
            Hint h = null;
            bool exact = false;
            // 最後的「現在的值」最準，其次才是按下去時改了什麼
            for (int k = a.Count - 1; k >= 3 && h == null; k--) { bool x; h = FindKey(a[k], out x); exact = x && !Word(a[k].A, "function"); }
            if (h == null) return;
            h.Label = First(a[2]);
            string v;
            if (helps.TryGetValue(Raw(a[1]), out v)) h.Help = v;
            if (titles.TryGetValue(Raw(a[0]), out v)) h.Group = v;
            var names = name == "AddCombobox" && a.Count > 4 ? TextList(a[4]) : null;
            if (names != null && exact && h.Node.Kind == 'n') h.Options = Options(Count(0, names.Count), names);
            g.Add(h);
        }

        static string conv { get { return Guide.Conv; } }

        void Table(int open)
        {
            var list = new List<Range>();
            var f = Fields(open, list);
            Range r;

            // 代號 = { zh = 名稱, infoZh = 說明 }
            foreach (var kv in f)
            {
                if (!g.IsKey(kv.Key) || !Is(kv.Value.A, "{") || match[kv.Value.A] != kv.Value.B - 1) continue;
                var sub = Fields(kv.Value.A, null);
                string l = Pick(sub, L.En ? "en" : "zh", "label", "Label", "name", "Name", "title", "zh", "en");
                var h = l == null ? null : g.Match(new[] { kv.Key });
                if (h == null || Key(sub[l]) != null) continue;
                h.Label = g.Foreign ? Best(sub[l]) : First(sub[l]);
                string d = Pick(sub, L.En ? "infoEn" : "infoZh", "help", "Help", "info", "Info", "desc", "description", "infoZh", "infoEn");
                if (d != null) h.Help = Join(sub[d]);
                if (h.Label != null) g.Add(h);
            }

            // 表.代號 = { zh = 名稱, infoZh = 說明 }
            if (f.ContainsKey("zh") && !Is(f["zh"].A, "{") && Is(open - 1, "=") && Is(open - 3, ".") && t[open - 2].K == 'i' && g.IsKey(t[open - 2].S) && Key(f["zh"]) == null)
            {
                var h = g.Match(new[] { t[open - 2].S });
                if (h != null && (h.Label = First(f[L.En && f.ContainsKey("en") ? "en" : "zh"])) != null)
                {
                    string d = Pick(f, L.En ? "infoEn" : "infoZh", "help", "info", "desc", "infoZh");
                    if (d != null) h.Help = Join(f[d]);
                    g.Add(h);
                }
                return;
            }

            // { "分頁", "代號", "說明" }
            if (f.Count == 0 && list.Count >= 2 && list.Count <= 6)
            {
                int k = list.FindIndex(x => Key(x) != null);
                if (k >= 0 && k + 1 < list.Count && list.Count(x => Key(x) != null) == 1)
                {
                    string text = First(list[k + 1]);
                    // { "代號", "選單上的名稱", "說明" }
                    if (k + 2 < list.Count && list[k + 1].Len == 1 && t[list[k + 1].A].K == 's' && CodeLike(t[list[k + 1].A].S) && (First(list[k + 2]) ?? "").Trim().Contains(" "))
                    {
                        var q = g.Match(new[] { Key(list[k]) });
                        if (q == null) return;
                        q.Titles.Add(t[list[k + 1].A].S);
                        q.Label = Spaced(t[list[k + 1].A].S);
                        q.Help = First(list[k + 2]);
                        g.Add(q);
                        return;
                    }
                    var h = text != null && text.Trim().Contains(" ") ? g.Match(new[] { Key(list[k]) }) : null;
                    if (h != null)
                    {
                        if (text.Length <= 40) h.Label = text; else { h.Label = Spaced(Key(list[k])); h.Help = text; }
                        if (k > 0 && list[0].Len == 1 && t[list[0].A].K == 's') h.Group = t[list[0].A].S;
                        g.Add(h);
                    }
                }
                return;
            }

            // 漢化模組的對照表：{ str = 選單原文, name = 中文, info = 說明 }
            if (g.Foreign)
            {
                string zh = f.ContainsKey("str") && f["str"].Len == 1 ? Pick(f, "name", "zh", "label", "text") : null;
                var o = zh == null ? null : g.ByTitle(t[f["str"].A].S);
                if (o != null)
                {
                    o.Label = Best(f[zh]);
                    string tip = Pick(f, "info", "help", "desc", "description", "tooltip");
                    if (tip != null) o.Help = Best(f[tip]);
                    int up = Outer(Outer(open));
                    var parent = up < 0 ? null : Fields(up, null);
                    string head = parent == null ? null : Pick(parent, "tab_name", "tab", "title", "name");
                    if (head != null) o.Group = Best(parent[head]);
                    g.Add(o);
                    return;
                }
            }

            // Dead Sea Scrolls：{ str = 名稱, choices = {…}, variable = …, load = function() return 設定 or 1 end }
            if (f.ContainsKey("str"))
            {
                Hint h = null;
                bool exact = false;
                if (f.TryGetValue("load", out r)) h = FindKey(Returned(r), out exact);
                if (h == null && f.TryGetValue("load", out r)) { bool x; h = FindKey(r, out x); }
                double scale = 1;
                if (h == null && f.TryGetValue("load", out r)) { h = Getter(Returned(r), out scale); exact = h != null; }
                if (h == null && f.TryGetValue("variable", out r) && Key(r) != null) h = g.Match(new[] { Key(r) });
                if (h == null) return;
                h.Label = First(f["str"]);
                if (h.Label == null) return;
                if (f.TryGetValue("tooltip", out r)) h.Help = JoinAll(r);
                if (f.TryGetValue("keybind", out r) && Word(r.A, "true")) h.Special = "@key";
                if (exact && h.Options == null && (h.Node.Kind == 'n' || h.NumText))
                {
                    var names = f.TryGetValue("choices", out r) ? TextList(r) : null;
                    if (names != null) h.Options = Options(Count(1, names.Count), names);
                    else if (scale > 0)
                    {
                        h.Min = Number(f, "min") / scale; h.Max = Number(f, "max") / scale;
                        if (scale == 100) h.Help = Regex.Replace(h.Help ?? "", @"\s+$", "") + "\n" + Guide.Pct;
                    }
                }
                if (exact && scale == 0 && h.Special == null) h.Help = (h.Help == "" ? "" : h.Help + "\n") + conv;
                g.Add(h);
                return;
            }

            // { key = "代號", label = 名稱, help = 說明, min =, max =, options = }
            string kf = Pick(f, "key", "Key", "KEY", "id", "ID", "variable", "option", "setting");
            if (kf == null || Key(f[kf]) == null) return;
            string lf = Pick(f, L.En ? "en" : "zh", "label", "Label", "name", "Name", "title", "text", "zh", "en");
            var m = lf == null ? null : g.Match(new[] { Key(f[kf]) });
            if (m == null) return;
            m.Label = First(f[lf]);
            if (m.Label == null) return;
            string hf = Pick(f, "help", "Help", "tooltip", "info", "Info", "desc", "description");
            if (hf != null) m.Help = Join(f[hf]);
            string sec = Pick(f, "section", "tab", "category");
            if (sec != null) m.Group = First(f[sec]) ?? "";
            string kind = f.TryGetValue("kind", out r) && r.Len == 1 ? t[r.A].S : "";
            if (m.Node.Kind == 'n') { m.Min = Number(f, "min", "Min"); m.Max = Number(f, "max", "Max"); }
            var opts = f.TryGetValue("options", out r) ? TextList(r) : null;
            if (opts != null && kind == "combo" && m.Node.Kind == 'n') m.Options = Options(Count(0, opts.Count), opts);
            var vals = f.TryGetValue("values", out r) ? TextList(r) : null;
            var shown = f.TryGetValue("names", out r) ? TextList(r) : null;
            if (vals != null && shown != null && vals.Count == shown.Count && m.Node.Kind == 's') m.Options = Options(vals, shown);
            g.Add(m);
        }

        // AllowNeighborRoom → Allow Neighbor Room
        public static string Spaced(string s) { return Regex.Replace(s.Replace('_', ' '), @"(?<=[a-z\d])(?=[A-Z])", " "); }
    }
}
