// 自動判斷模組是哪一類：新內容、功能、美化、音樂音效、翻譯、前置。
// 作者自己勾的標籤常常不準（例如道具說明 EID 標成「道具」），所以主要看檔案：新增了什麼、換了哪些圖片和聲音、
// 程式做了什麼；真的分不出來才用名稱、說明和標籤猜，並且標成「不確定」，使用者可以自己改。
// 跟讀設定一樣，只把檔案當文字讀，不會執行。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsaacModManager
{
    // 判斷結果，存在 cache\kinds.json
    public class KindInfo
    {
        public string Kind { get; set; }
        public bool Sure { get; set; }
        public string Why { get; set; }                   // 理由的代號，MainForm.KindWhy 會換成文字
        public Dictionary<string, int> Adds { get; set; } // 新增了什麼、各幾個
        public string Stamp { get; set; }                 // 檔案變過就要重新判斷
    }

    public class KindCache
    {
        public int Rules { get; set; }
        public Dictionary<string, KindInfo> Items { get; set; } // 模組資料夾 → 結果
    }

    // 從檔案裡看到的東西
    public class KindFacts
    {
        public string Name = "", Folder = "", Desc = "";
        public List<string> Tags = new List<string>();
        public Dictionary<string, int> N = new Dictionary<string, int>();
        public int this[string k] { get { int v; return N.TryGetValue(k, out v) ? v : 0; } }
        public void Add(string k, int n) { if (n != 0) N[k] = this[k] + n; }
    }

    public static class Kinds
    {
        public const int Rules = 1; // 規則改過就加一，舊的判斷結果會全部重來
        public static readonly string[] Codes = { "content", "func", "look", "sound", "text", "lib" };
        static readonly string[] names = { "新內容", "功能", "美化", "音樂音效", "翻譯", "前置工具" };

        public static bool Known(string code) { return Array.IndexOf(Codes, code) >= 0; }
        public static string NameOf(string code) { int i = Array.IndexOf(Codes, code); return i < 0 ? "" : L.T(names[i]); }

        // ---------- 看檔案 ----------

        const RegexOptions CI = RegexOptions.IgnoreCase;

        // 壞掉的檔案（例如一直沒有 > 的標籤）會讓比對花非常久，超過時間就放棄這個模組，Look 會當成讀不到
        static Regex Rx(string p, RegexOptions o = RegexOptions.None) { return new Regex(p, o | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(3)); }

        const int MaxLua = 400 * 1000, MaxLuaTotal = 2000 * 1000, MaxXml = 6000 * 1000;

        // 在程式裡找這些呼叫。play：會影響遊戲過程；text：在畫面上寫字；input：看按鍵；look：換外觀；sound：播聲音
        static readonly KeyValuePair<string, Regex>[] calls = new Dictionary<string, string>
        {
            { "play", @"Isaac\.Spawn\b|:Spawn\(|SpawnEntity\b|:AddCollectible\(|:RemoveCollectible\(|:AddTrinket\(|:TryRemoveTrinket\(|:Add(?:Max|Soul|Black|Eternal|Golden|Broken|Bone|Rotten)?Hearts\(|:AddCoins\(|:AddKeys\(|:AddBombs\(|:AddCard\(|:AddPill\(|:Use(?:ActiveItem|Card|Pill)\(|:TakeDamage\(|:Morph\(|:Kill\(\)|:Die\(\)|EvaluateItems|\.(?:Damage|MaxFireDelay|TearRange|MoveSpeed|Luck|HitPoints|MaxHitPoints)\s*=[^=]|RemoveCollectible\b|:Add(?:Poison|Freeze|Fear|Charmed|Slowing|Burn|Confusion)\(|:SetFullHearts|:Revive\(|ChangeRoom\(|StartRoomTransition\(|StartStageTransition\(|:SetStage\(|:FullCharge\(|:SetActiveCharge\(|MakeChampion\(|TryOpenDoor\(|MC_EVALUATE_CACHE|MC_ENTITY_TAKE_DMG|MC_(?:PRE_)?USE_ITEM|MC_(?:PRE|POST)_GET_COLLECTIBLE|MC_GET_CARD|MC_PRE_ROOM_ENTITY_SPAWN|MC_PRE_ENTITY_SPAWN|MC_PRE_NPC_UPDATE|MC_PRE_\w+_COLLISION|MC_PRE_SPAWN_CLEAN_AWARD|MC_GET_PILL_EFFECT" },
            { "text", @"RenderText\(|RenderScaledText\(|:DrawString\w*\(" },
            { "input", @"\bInput\.\w+\(|MC_INPUT_ACTION|IsActionTriggered|IsActionPressed|IsButtonPressed|IsButtonTriggered" },
            { "look", @":ReplaceSpritesheet\(|:SetColor\(|:PlayOverlay\(|:SetAnimation\(|:AddNullCostume\(|:TryRemoveNullCostume\(|:AddCostume\(|:LoadGraphics\(|\.SpriteScale|\.SpriteOffset|\.SplatColor|:Load\([^)\n]{0,80}\.anm2" },
            { "sound", @"SFXManager|MusicManager|GetSoundIdByName|GetMusicIdByName|:PlayMusic\(" },
        }.Select(p => new KeyValuePair<string, Regex>(p.Key, Rx(p.Value, RegexOptions.Compiled))).ToArray();

        static readonly Regex reAttr = Rx(@"([\w-]+)\s*=\s*(?:""([^""]*)""|'([^']*)')");
        static readonly Regex reItem = Rx(@"<(passive|active|familiar|trinket)\b([^>]*)>", CI);
        static readonly Regex rePlayer = Rx(@"<(player)\b([^>]*)>", CI);
        static readonly Regex reEntity = Rx(@"<(entity)\b([^>]*)>", CI);
        static readonly Regex rePocket = Rx(@"<(?:card|rune|pilleffect)\b", CI), reChallenge = Rx(@"<challenge\b", CI);

        static readonly string[] contentXml = { "items", "players", "pocketitems", "challenges", "entities2" };
        static readonly string[] adds = { "item", "trinket", "player", "pocket", "challenge", "enemy", "boss", "rooms" };

        static Dictionary<string, string> Attrs(string s)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in reAttr.Matches(s)) d[m.Groups[1].Value] = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            return d;
        }

        static double Num(Dictionary<string, string> a, string k)
        {
            string s;
            double v;
            return a.TryGetValue(k, out s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        static bool Hidden(Dictionary<string, string> a) { string s; return a.TryGetValue("hidden", out s) && s.Trim().Equals("true", StringComparison.OrdinalIgnoreCase); }

        // 去掉註解。不用 Regex：有開頭、沒結尾的註解很多時，它每一個都會從頭找到檔案最後，慢到像當掉
        static string NoLuaComments(string s)
        {
            var b = new StringBuilder(s.Length);
            var missing = new HashSet<string>(); // 後面已經沒有的結尾，不用再找
            int from = 0, i;
            while ((i = s.IndexOf("--", from, StringComparison.Ordinal)) >= 0)
            {
                b.Append(s, from, i - from).Append(' ');
                int q = i + 3, e = -1;
                if (i + 2 < s.Length && s[i + 2] == '[')
                {
                    while (q < s.Length && s[q] == '=') q++;
                    string close = "]" + new string('=', q - i - 3) + "]";
                    if (q < s.Length && s[q] == '[' && !missing.Contains(close))
                    {
                        e = s.IndexOf(close, q + 1, StringComparison.Ordinal);
                        if (e < 0) missing.Add(close); else e += close.Length;
                    }
                }
                if (e < 0) e = s.IndexOf('\n', i);
                from = e < 0 ? s.Length : e;
            }
            return b.Append(s, from, s.Length - from).ToString();
        }

        static string NoXmlComments(string s)
        {
            var b = new StringBuilder(s.Length);
            int from = 0, i, e;
            while ((i = s.IndexOf("<!--", from, StringComparison.Ordinal)) >= 0 && (e = s.IndexOf("-->", i + 4, StringComparison.Ordinal)) >= 0)
            {
                b.Append(s, from, i - from);
                from = e + 3;
            }
            return b.Append(s, from, s.Length - from).ToString();
        }

        // 沒有權限讀的回傳 null。被別的程式佔住（例如 Steam 正在更新）會丟出例外，這個模組下次再判斷，不能當成空檔案
        static string ReadText(string f, int max)
        {
            try
            {
                using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b = new byte[(int)Math.Min(max, s.Length)];
                    int n = 0, r;
                    while (n < b.Length && (r = s.Read(b, n, b.Length - n)) > 0) n += r;
                    return Encoding.UTF8.GetString(b, 0, n);
                }
            }
            catch (UnauthorizedAccessException) { return null; }
        }

        // 資料夾裡的所有檔案。不跟著捷徑（連結）走，也不看 .git 之類的隱藏資料夾
        static IEnumerable<FileInfo> Files(string dir)
        {
            var todo = new Stack<DirectoryInfo>();
            todo.Push(new DirectoryInfo(dir));
            while (todo.Count > 0)
            {
                var d = todo.Pop();
                FileInfo[] fs;
                DirectoryInfo[] ds;
                try { fs = d.GetFiles(); ds = d.GetDirectories(); }
                catch (UnauthorizedAccessException) { continue; }
                foreach (var f in fs) yield return f;
                foreach (var x in ds) if (x.Name[0] != '.' && (x.Attributes & FileAttributes.ReparsePoint) == 0) todo.Push(x);
            }
        }

        static bool IsRooms(FileInfo f) { string e = f.Extension.ToLowerInvariant(); return (e == ".stb" || e == ".xml") && f.DirectoryName.IndexOf(@"\rooms", StringComparison.OrdinalIgnoreCase) >= 0; }

        // content 資料夾：新增了哪些東西
        static KindFacts Content(string dir)
        {
            var n = new KindFacts();
            string[] xml;
            try { xml = Directory.GetFiles(dir, "*.xml"); } catch (UnauthorizedAccessException) { return n; }
            foreach (var f in xml)
            {
                string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                if (!contentXml.Contains(name)) continue;
                string s = NoXmlComments(ReadText(f, MaxXml) ?? "");
                if (name == "items") foreach (Match m in reItem.Matches(s)) { if (!Hidden(Attrs(m.Groups[2].Value))) n.Add(m.Groups[1].Value.Equals("trinket", StringComparison.OrdinalIgnoreCase) ? "trinket" : "item", 1); }
                if (name == "players") foreach (Match m in rePlayer.Matches(s)) { if (!Hidden(Attrs(m.Groups[2].Value))) n.Add("player", 1); }
                if (name == "pocketitems") n.Add("pocket", rePocket.Matches(s).Count);
                if (name == "challenges") n.Add("challenge", reChallenge.Matches(s).Count);
                if (name == "entities2") foreach (Match m in reEntity.Matches(s))
                {
                    // 2～9 和 1000 是眼淚、跟班、掉落物、特效之類的，不是敵人；不會打人也沒有血的多半是擺設
                    var a = Attrs(m.Groups[2].Value);
                    double id = Num(a, "id");
                    if (id >= 2 && id <= 9 || id == 1000) continue;
                    if (Num(a, "boss") > 0) n.Add("boss", 1);
                    else if (Num(a, "collisionDamage") > 0 && Num(a, "baseHP") > 0) n.Add("enemy", 1);
                }
            }
            string rooms = Path.Combine(dir, "rooms");
            if (Directory.Exists(rooms)) n.Add("rooms", Files(rooms).Count(IsRooms));
            return n;
        }

        public static KindFacts Read(Mod m)
        {
            var f = new KindFacts { Name = m.OrigName ?? "", Folder = Store.BaseOf(m.Folder), Desc = m.Description ?? "", Tags = m.Tags ?? new List<string>() };
            string root = new DirectoryInfo(m.Dir).FullName;
            foreach (var d in new DirectoryInfo(root).GetDirectories().Where(d => d.Name.StartsWith("content", StringComparison.OrdinalIgnoreCase)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                // content-repentogon 是額外加上去的；content-dlc3 之類是給別的版本用的同一批東西，不能加兩次
                var c = Content(d.FullName);
                bool more = d.Name.Equals("content", StringComparison.OrdinalIgnoreCase) || d.Name.IndexOf("repentogon", StringComparison.OrdinalIgnoreCase) >= 0;
                foreach (var k in adds) if (more) f.Add(k, c[k]); else f.N[k] = Math.Max(f[k], c[k]);
            }
            if (adds.Any(k => f[k] > 0)) return f; // 有新內容就夠了，不用再翻圖片和程式

            var lua = new List<FileInfo>();
            foreach (var x in Files(root))
            {
                string e = x.Extension.ToLowerInvariant();
                if (e == ".lua") { lua.Add(x); continue; }
                string rel = x.FullName.Substring(root.Length).TrimStart('\\').ToLowerInvariant();
                int cut = rel.IndexOf('\\');
                bool res = rel.StartsWith("resources") && cut > 0;
                if (!res && !(rel.StartsWith("content") && cut > 0)) continue;
                if (e == ".fnt" || rel.Contains(@"\font")) f.Add("font", 1);
                else if (e == ".png" || e == ".anm2" || e == ".ogv") f.Add("img", 1);
                else if (e == ".wav" || e == ".ogg" || e == ".mp3") f.Add("snd", 1);
                else if (e == ".sta") f.Add("words", 1);
                else if (res && IsRooms(x)) f.Add("data", 1);
                else if (res && e == ".xml" && rel.IndexOf('\\', cut + 1) < 0) f.Add(rel.EndsWith(@"\sounds.xml") || rel.EndsWith(@"\music.xml") ? "sndlist" : "data", 1);
            }
            int total = 0;
            foreach (var x in lua.OrderBy(x => x.FullName.Count(c => c == '\\')).ThenBy(x => x.FullName, StringComparer.OrdinalIgnoreCase))
            {
                f.Add("lua", 1);
                f.Add("luakb", (int)Math.Min(100000, x.Length / 1024));
                string s = x.Length > MaxLua || total + x.Length > MaxLuaTotal ? null : ReadText(x.FullName, MaxLua);
                if (s == null) { f.Add("skipped", 1); continue; }
                total += (int)x.Length;
                s = NoLuaComments(s);
                foreach (var c in calls) f.Add(c.Key, c.Value.Matches(s).Count);
                f.Add("hooks", s.Contains("AddCallback") || s.Contains("AddPriorityCallback") || s.Contains("include") || s.Contains("require") ? 1 : 0);
            }
            return f;
        }

        // ---------- 判斷 ----------

        class Words { public Regex Strong, Weak; }

        // 名稱和說明裡的字。Strong 一個算 1 分，Weak 算半分
        static readonly Dictionary<string, Words> words = new Dictionary<string, Words>
        {
            { "look", new Words {
                Strong = Rx(@"\b(?:re)?sprites?\b|\bre-?sprit\w*|\b(?:re)?textur\w*|\b(?:re)?skins?\b|\bcostumes?\b|\bcosmetics?\b|\bvisual(?:s|ly)?\b|\banimat\w+|\brecolou?r\w*|\bportraits?\b|\bfancy\b|\b3d\b|\bdanc(?:e|es|ing)\b|\bboogie\b|\baesthetic\w*|\bappearance\b|\bart ?style\b|\breactions?\b|\bjumpscares?\b|美化|贴图|貼圖|外观|外觀|皮肤|皮膚|立绘|立繪|动画|動畫|材质|材質|特效|跳舞|蹦迪|造型|服装|服裝|替换为|替換為|换成|換成|спрайт\w*|текстур\w*|анимаци\w*", CI),
                Weak = Rx(@"\bgraphics?\b|\beffects?\b|\bicons?\b|\bdesigns?\b|\blooks? (?:like|better|cooler|nicer)\b|\bcute\b|\bcolou?r(?:s|ed|ful)?\b|\breplac\w+|图标|圖示", CI) } },
            { "sound", new Words {
                Strong = Rx(@"\bsounds?\b|\bsfx\b|\bmusic\b|\bsoundtracks?\b|\bost\b|\bsongs?\b|\bjingles?\b|\bvoice(?:s|lines?)?\b|\bnarrator\b|\baudio\b|\bbgm\b|音效|音乐|音樂|配乐|配樂|语音|語音|声音|聲音|звук\w*|музык\w*", CI),
                Weak = Rx(@"\bthemes?\b|\btunes?\b|\bplays?\b", CI) } },
            { "func", new Words {
                Strong = Rx(@"\bdisplays?\b|\bcounters?\b|\bcounts?\b|\bchances?\b|\bindicators?\b|\btracker\b|\bperformance\b|\bfaster\b|\bspeed(?:s|ing)? ?up\b|\bteleport\w*|\bautomatic\w*|\bquality of life\b|\bqol\b|\brework\w*|\bbalanc\w*|\bhotkeys?\b|\bkeybinds?\b|\bpress\b|\bco-?op\b|\bmultiplayer\b|\bkeep track\b|\bminimap\b|\breminder\b|\binformation\b|\bsynerg\w+|\bcheat\w*|\bsandbox\b|\baccessibility\b|\binstantly?\b|显示|顯示|优化|優化|自动|自動|快速|传送|傳送|计数|計數|概率|機率|几率|提示|按键|按鍵|平衡|调整|調整|联机|連線|多人|信息|資訊", CI),
                Weak = Rx(@"\bshows?\b|\bfix(?:es|ed)?\b|\bbug ?fix\w*|\bconfigur\w+|\bsettings?\b|\bmenus?\b|\bhud\b|\bstats?\b|\bdescriptions?\b|\btweak\w*|\bdisabl\w+|\bremoves?\b|\bcontrols?\b|\blets? you\b|\ballows? you\b|\bhelps?\b|修复|修復|修正|设置|設定", CI) } },
        };

        // 玩家圈裡，「Unique 某某」「某某 for Good Items」「某某 over 某某」幾乎都是換外觀
        static readonly Regex reLookName = Rx(@"^\W*unique\b|\bfor good items?\b|\binstead of\b|\bover (?!curse|time)\w+", CI);
        static readonly Regex reText = Rx(@"汉化|漢化|翻译|翻譯|中文|简体|簡體|繁体|繁體|chinese|translat|traducci|traduç|traduc|traduz|traduction|übersetz|русификатор|перевод|русск|українськ|한글|한국어|번역|日本語|翻訳|español|castellano|português|français|deutsch|italiano|polski|türkçe|(?:^|[_ \-\[(])(?:zh|cn|chs|cht)(?:$|[_ \-\])])", CI);
        static readonly Regex reLib = Rx(@"(?i:\blib\b|lib\b|\bapi\b|framework|script extender|^\W*mod config menu)|[A-Za-z]API\b");
        static readonly Regex reLibrary = Rx(@"\blibrary\b", CI), reLibraryFor = Rx(@"\bAPI\b|\bmodd(?:ers?|ing)\b|other mods|dependency|\bfunctions\b", CI);
        static readonly Regex reMark = Rx(@"\[/?[a-z0-9*]+(?:=[^\]]*)?\]|https?://\S+", CI);

        static double Score(string k, string name, string desc)
        {
            var w = words[k];
            Func<Regex, double> kinds = r => r.Matches(desc).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).Distinct().Count();
            return Math.Min(3, kinds(w.Strong) + kinds(w.Weak) / 2) + (w.Strong.IsMatch(name) ? 2 : w.Weak.IsMatch(name) ? 1 : 0);
        }

        static KindInfo Is(string kind, string why, bool sure = true) { return new KindInfo { Kind = kind, Why = why, Sure = sure }; }

        public static KindInfo Judge(KindFacts f)
        {
            string name = f.Name.Replace('_', ' '), desc = reMark.Replace(f.Desc, " "); // 底線算字的一部分，不換掉的話 my_lib_v2 裡的 lib 不會被當成一個字
            if (desc.Length > 900) desc = desc.Substring(0, 900); // 後面多半是更新紀錄和感謝名單
            bool things = adds.Any(k => k != "rooms" && f[k] > 0);
            if (!things && (reLib.IsMatch(name) || reLibrary.IsMatch(name) && reLibraryFor.IsMatch(desc))) return Is("lib", "lib");
            if (things || f["rooms"] > 0)
            {
                var r = Is("content", "adds");
                r.Adds = adds.Where(k => f[k] > 0).ToDictionary(k => k, k => f[k]);
                return r;
            }
            if (reText.IsMatch(name) || reText.IsMatch(f.Folder)) return Is("text", "text");

            int img = f["img"], snd = f["snd"], play = f["play"];
            bool code = f["lua"] > 0 && (f["hooks"] > 0 || calls.Any(c => f[c.Key] > 0) || f["skipped"] > 0); // 只有登記名字的空殼不算
            if (!code)
            {
                bool data = f["data"] > 0;
                if (snd > 0 && snd >= img) return Is("sound", data ? "most" : "snd");
                if (f["words"] > 0 && img < 20) return Is("text", "words");
                if (img > 0) return Is("look", data ? "most" : "img");
                if (f["font"] > 0) return Is("look", "font");
                if (f["sndlist"] > 0) return Is("sound", "snd");
                if (data) return Is("func", "data");
                return Is("func", "none", false);
            }

            var s = new Dictionary<string, double> { { "look", Score("look", name, desc) }, { "sound", Score("sound", name, desc) }, { "func", Score("func", name, desc) } };
            bool pic = f.Tags.Contains("Graphics"), tweak = f.Tags.Contains("Tweaks");
            double kb = Math.Max(1, f["luakb"]);
            // 很多美化模組也會勾 Tweaks，兩個都勾就看不出來
            s["look"] += pic && !tweak ? 1.5 : pic ? 0.5 : 0;
            if (tweak && !pic) s["func"] += 1.5;
            if (f.Tags.Contains("Music") || f.Tags.Contains("Sound Effects")) s["sound"] += 1.5;
            if (reLookName.IsMatch(name)) s["look"] += 2.5;
            // 圖很多、程式很少：程式多半只是在換圖
            if (img >= snd && img / kb >= 0.3) s["look"] += img >= 10 ? 2.5 : img >= 3 ? 1 : 0;
            if (snd > 0 && snd >= img) s["sound"] += 3;
            s["func"] += play >= 20 ? 3 : play >= 4 ? 2 : play >= 2 ? 1 : 0;
            if (f["input"] >= 2) s["func"] += 1.5;
            if (f["text"] >= 2) s["func"] += 1;
            if (img + snd == 0) s["func"] += 2;
            if (f["look"] >= 4 && play < 2) s["look"] += 1;
            if (kb >= 60) s["func"] += 1;
            var o = s.OrderByDescending(p => p.Value).ToList(); // 同分時照上面的順序：美化、聲音、功能
            if (o[0].Value <= 0) return Is("func", "none", false);
            return Is(o[0].Key, "mix", o[0].Value - o[1].Value >= 1.5);
        }

        // ---------- 什麼時候要重看 ----------

        // 不能看模組資料夾本身的時間：開關模組會在裡面放 disable.it，每切換一次就要全部重看
        public static string StampOf(Mod m)
        {
            long h = 0;
            foreach (var p in new[] { "metadata.xml", "main.lua", "content", "resources" }.Concat(contentXml.Select(x => @"content\" + x + ".xml")))
                try { h = unchecked(h * 31 + File.GetLastWriteTimeUtc(Path.Combine(m.Dir, p)).Ticks); } catch { h++; }
            return m.Version + "|" + h.ToString("x");
        }

        // 讀不到就回傳 null，畫面上不寫類型，不亂猜
        public static KindInfo Look(Mod m)
        {
            try
            {
                string stamp = StampOf(m);
                var r = Judge(Read(m));
                r.Stamp = stamp;
                return r;
            }
            catch { return null; }
        }
    }
}
