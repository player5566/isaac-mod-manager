// 以撒模組組合管理器 — 資料與邏輯（沒有介面）
// 原理：遊戲看模組資料夾裡有沒有 disable.it 決定開或關，這個工具只是幫你建立/刪除這個檔案。
// 資料檔（都在 exe 旁邊）：presets.json 組合、settings.json 資料夾/自訂名稱、deps.json 前置與標籤快取、cache\thumbs 下載的縮圖。
// 注意：模組的 metadata.xml、縮圖、說明都是別人寫的，一律當成不可信的資料處理。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;

namespace IsaacModManager
{
    public class Preset
    {
        public string Name { get; set; }
        public List<string> Mods { get; set; }
        public List<string> Known { get; set; } // 存這個組合時就有的所有模組。不在裡面的是後來才加入的，切換時要先問
    }

    public class PresetFile
    {
        public List<Preset> presets { get; set; }
    }

    public class Settings
    {
        public List<string> Folders { get; set; }
        public Dictionary<string, string> Assign { get; set; }
        public Dictionary<string, string> CustomNames { get; set; }
        public Dictionary<string, string> Notes { get; set; }
        public Dictionary<string, string> Kinds { get; set; } // 模組資料夾 → 使用者自己選的類型（沒有就用自動判斷的）
        public bool HideKinds { get; set; }                   // 左邊的「依類型」收起來了
        public Dictionary<string, List<string>> OptionalReqs { get; set; } // 模組資料夾 → 被標成「可選」的前置 ID
        public Dictionary<string, string> SeenVersions { get; set; }       // 模組資料夾 → 上次看到的版本
        public Dictionary<string, string> News { get; set; }               // 模組資料夾 → 「新加入」或「1.0 → 1.1」
        public bool AutoEnableDeps { get; set; }
        public string Theme { get; set; } // dark / light
        public string Lang { get; set; }  // zh-TW / zh-CN / en；空的代表還沒選過
        public string Sort { get; set; }  // name / on / updated / added / deps / folder / custom
        public bool SortReverse { get; set; }
        public string LauncherPath { get; set; } // 上次看到的懺悔龍啟動器
        public bool NoLauncher { get; set; }     // 使用者說不用啟動器，直接從 Steam 開
        public string GamePath { get; set; }     // 遊戲不在管理器旁邊時，記住它在哪
        public Dictionary<string, Change> Changes { get; set; } // 還沒在摘要視窗裡看過的變動
        public bool NoUpdateCheck { get; set; }  // 不要自動檢查管理器新版
        public string LastUpdateCheck { get; set; }
        public string SkipVersion { get; set; }  // 使用者說略過的版本
        public bool HideSummary { get; set; }    // 啟動時不要跳出摘要
        public List<string> Order { get; set; } // 自訂順序（模組資料夾）
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public int? WindowX { get; set; } // 上次的位置；沒有就放在螢幕中間
        public int? WindowY { get; set; }
        public bool Maximized { get; set; }
    }

    // 一個模組的變動。Old 是 null = 新增，New 是 null = 移除，都有 = 更新
    public class Change
    {
        public string Name { get; set; }
        public string Old { get; set; }
        public string New { get; set; }
    }

    public class ReqItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
    }

    public class DepEntry
    {
        public string Title { get; set; }
        public string PreviewUrl { get; set; }
        public List<string> Tags { get; set; }
        public List<ReqItem> Reqs { get; set; }
        public string Checked { get; set; }
        public string Failed { get; set; } // 工作坊查不到這個 ID 的時間，一陣子內不再查
    }

    public class DepCache
    {
        public Dictionary<string, DepEntry> Items { get; set; }
    }

    public class Mod
    {
        public string Folder, OrigName, Dir, WorkshopId, Version, Description, ThumbFile, DataName;
        public List<string> Tags; // 作者在 metadata.xml 勾的標籤
        public bool IsWorkshopFolder, OnDisk, Want;
        public DateTime MetaTime;       // metadata.xml 的修改時間，用來發現更新
        public DateTime Updated, Added; // 讀不到時是 DateTime.MinValue
        public string Flag { get { return Path.Combine(Dir, "disable.it"); } }
    }

    public class ReqStatus
    {
        public string Id, Title;
        public int State; // 0 已開 / 1 已安裝但沒開 / 2 沒訂閱 / 3 懺悔龍本體已裝 / 4 遊戲還沒裝懺悔龍
        public bool Optional; // 使用者標成「可選」：照樣顯示，但不提醒、不自動勾
        public bool Bad { get { return !Optional && (State == 1 || State == 2 || State == 4); } }
        public Mod Mod;
    }

    public partial class Store
    {
        public const string RgonId = "3127536138";
        public const string AutoBackupName = "（自動備份）上次套用前";
        public const string NewMark = "新加入";

        // 工作坊模組的資料夾結尾是「_工作坊編號」（以撒的都是 9 位數以上）。位數太少的多半是自己加的日期，例如「備份_20261225」
        static readonly Regex reTail = new Regex(@"_(\d{9,11})$", RegexOptions.CultureInvariant);
        public static string IdOf(string folder) { var m = reTail.Match(folder); return m.Success ? m.Groups[1].Value : null; }
        public static string BaseOf(string folder) { return reTail.Replace(folder, ""); }

        // 畫面上顯示的組合名稱：只有自動備份要翻譯，使用者自己取的一個字都不動
        public static string NameOf(string preset) { return preset == AutoBackupName ? L.T(preset) : preset; }

        public string ToolDir, GameDir, ModsDir, CacheDir;
        public List<Mod> Mods = new List<Mod>();
        public Dictionary<string, Mod> ByFolder = new Dictionary<string, Mod>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<Mod>> ById = new Dictionary<string, List<Mod>>(); // 同一個 ID 可能有兩份（工作坊原版 + 自己改的）
        public PresetFile Presets;
        public Settings Settings;
        public DepCache Deps;
        public bool RgonInstalled;
        public string Moved;       // 剛發現遊戲搬家時，新的位置
        readonly bool search;      // 可以自己到 Steam 遊戲庫找遊戲
        bool located;              // 遊戲位置是自動找到的，搬家時可以再找一次
        public string LoadWarning; // 資料檔壞掉、改用備份時給使用者看的說明

        readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        DateTime presetsStamp;
        static readonly string[] ThumbNames = { "thumb.png", "thumbnail.png", "preview.png", "icon.png", "logo.png", "cover.png", "thumb.jpg", "preview.jpg" };

        public Store(string toolDir, string modsDir) : this(toolDir, modsDir, null, false) { }

        // askGame：自動找不到遊戲時，請使用者自己選；回傳 null 代表不選了
        public Store(string toolDir, string modsDir, Func<string> askGame, bool search)
        {
            this.search = search;
            ToolDir = toolDir.TrimEnd('\\');
            CacheDir = Path.Combine(ToolDir, "cache");

            LoadPresets();

            bool first = !File.Exists(Path.Combine(ToolDir, "settings.json"));
            Settings = Load<Settings>("settings.json");
            if (first) Settings.AutoEnableDeps = true;
            if (Settings.Folders == null) Settings.Folders = new List<string>();
            if (Settings.Assign == null) Settings.Assign = new Dictionary<string, string>();
            if (Settings.CustomNames == null) Settings.CustomNames = new Dictionary<string, string>();
            if (Settings.Notes == null) Settings.Notes = new Dictionary<string, string>();
            if (Settings.Kinds == null) Settings.Kinds = new Dictionary<string, string>();
            if (Settings.OptionalReqs == null) Settings.OptionalReqs = new Dictionary<string, List<string>>();
            if (Settings.Changes == null) Settings.Changes = new Dictionary<string, Change>();
            if (Settings.News == null) Settings.News = new Dictionary<string, string>();

            Deps = Load<DepCache>("deps.json");
            if (Deps.Items == null) Deps.Items = new Dictionary<string, DepEntry>();
            LoadKinds();

            if (!string.IsNullOrEmpty(modsDir))
            {
                SetGame(Directory.GetParent(ToolDir).FullName);
                ModsDir = modsDir;
            }
            else
            {
                string g = Locate.Game(ToolDir, Settings.GamePath, search);
                if (g == null && askGame != null && (g = askGame()) == null) throw new OperationCanceledException();
                if (g == null) throw new DirectoryNotFoundException(L.T("找不到以撒裝在哪裡。打開管理器，它會請你選遊戲資料夾。"));
                located = true;
                SetGame(g);
            }
            LoadMods();
            FillKnown();
        }

        void SetGame(string dir)
        {
            GameDir = dir;
            ModsDir = Path.Combine(dir, "mods");
            RgonInstalled = HasRgon();
            var parent = Directory.GetParent(ToolDir);
            if (located) Settings.GamePath = parent != null && parent.FullName.Equals(dir, StringComparison.OrdinalIgnoreCase) ? null : dir;
        }

        bool HasRgon()
        {
            // 啟動器裝的在 Repentogon 資料夾；更早的版本直接放在遊戲資料夾，靠 dsound.dll 載入（只剩一個檔案就是移除後的殘留）
            return File.Exists(Path.Combine(GameDir, @"Repentogon\zhlREPENTOGON.dll"))
                || File.Exists(Path.Combine(GameDir, "zhlREPENTOGON.dll")) && File.Exists(Path.Combine(GameDir, "dsound.dll"));
        }

        // ---------- 讀寫資料檔 ----------

        // 讀不到（被別的程式佔用）和內容壞掉是兩回事：
        // 讀不到就直接報錯，絕對不能當成「空的」，不然下次存檔會把使用者的組合清光。
        T Load<T>(string name) where T : class, new()
        {
            string p = Path.Combine(ToolDir, name), bak = p + ".bak";
            if (!File.Exists(p) && !File.Exists(bak)) return new T();
            if (File.Exists(p))
            {
                T o = TryParse<T>(ReadRetry(p));
                if (o != null) return o;
                SetAside(p);
            }
            if (File.Exists(bak))
            {
                T o = TryParse<T>(ReadRetry(bak));
                if (o != null)
                {
                    // 馬上補回正式的檔案，不然每次啟動都會再警告一次、再多留一份壞掉的
                    if (!File.Exists(p)) try { File.Copy(bak, p); } catch { }
                    Warn(L.F("{0} 壞掉了，已改用上一次的備份。", name));
                    return o;
                }
                SetAside(bak);
            }
            Warn(L.F("{0} 壞掉了，而且沒有能用的備份，所以從空的開始（壞掉的檔案留在 ModManager 資料夾）。", name));
            return new T();
        }

        void Warn(string s) { LoadWarning = LoadWarning == null ? s : LoadWarning + " " + s; }

        // 存檔最常見的幾種失敗，用看得懂的話說；其他的照系統給的訊息
        public static string Why(Exception ex)
        {
            if (ex is UnauthorizedAccessException) return L.T("沒有權限寫入，或檔案被設成唯讀");
            int code = System.Runtime.InteropServices.Marshal.GetHRForException(ex) & 0xFFFF;
            if (ex is IOException && (code == 32 || code == 33)) return L.T("檔案正被別的程式使用");
            if (ex is IOException && (code == 39 || code == 112)) return L.T("磁碟空間不夠");
            return ex.Message;
        }

        // 壞掉的檔案換個名字留著，不刪掉
        static void SetAside(string p)
        {
            try { File.Move(p, p + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)); } catch { }
        }

        // 視窗打開之前就要知道語言，所以先單獨讀這一項；讀不到就當作還沒選
        public static string PeekLang(string toolDir)
        {
            foreach (var f in new[] { "settings.json", "settings.json.bak" })
                try
                {
                    var s = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Settings>(File.ReadAllText(Path.Combine(toolDir, f), Encoding.UTF8));
                    if (s != null) return L.Known(s.Lang) ? s.Lang : null;
                }
                catch { }
            return null;
        }

        T TryParse<T>(string text) where T : class
        {
            try { return js.Deserialize<T>(text); } catch { return null; }
        }

        static string ReadRetry(string p)
        {
            for (int i = 0; ; i++)
            {
                try { return File.ReadAllText(p, Encoding.UTF8); }
                catch (IOException ex)
                {
                    if (i >= 8) throw new IOException(L.F("{0} 被其他程式佔用，讀不到。請稍後再開一次。\n（{1}）", Path.GetFileName(p), ex.Message));
                    Thread.Sleep(100);
                }
            }
        }

        // 先寫到暫存檔再一次換掉，舊的留成 .bak；中途當掉也不會剩半個檔案
        public static void WriteAtomic(string p, string text, string bak) { WriteAtomic(p, new UTF8Encoding(false).GetBytes(text), bak); }

        public static void WriteAtomic(string p, byte[] data, string bak)
        {
            string tmp = p + ".tmp";
            File.WriteAllBytes(tmp, data);
            if (!File.Exists(p)) { File.Move(tmp, p); return; }
            for (int i = 0; ; i++)
            {
                try { File.Replace(tmp, p, bak, true); return; }
                catch (Exception ex)
                {
                    // 被佔用的話等一下再試；沒有權限再試也沒用。失敗了都不要留下暫存檔
                    if (i >= 5 || !(ex is IOException)) { try { File.Delete(tmp); } catch { } throw; }
                    Thread.Sleep(80);
                }
            }
        }

        void Save(string name, object o)
        {
            string p = Path.Combine(ToolDir, name);
            WriteAtomic(p, js.Serialize(o), p + ".bak");
        }

        DateTime PresetsTime()
        {
            string p = Path.Combine(ToolDir, "presets.json");
            return File.Exists(p) ? File.GetLastWriteTimeUtc(p) : DateTime.MinValue;
        }

        void LoadPresets()
        {
            presetsStamp = PresetsTime();
            Presets = Load<PresetFile>("presets.json");
            if (Presets.presets == null) Presets.presets = new List<Preset>();
            Presets.presets.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Name));
            foreach (var p in Presets.presets) p.Mods = (p.Mods ?? new List<string>()).Where(f => !string.IsNullOrEmpty(f)).ToList();
        }

        // 3.6.0 以前存的組合沒有記「當時有哪些模組」：在檔案最後一次寫入之前就有的，都當成當時就有
        void FillKnown()
        {
            foreach (var p in Presets.presets.Where(p => p.Known == null))
                p.Known = Mods.Where(m => m.Added.ToUniversalTime() <= presetsStamp).Select(m => m.Folder).ToList();
        }

        // 桌面捷徑可能在管理器開著時改過 presets.json，改之前先拿最新的
        public bool RefreshPresets()
        {
            if (PresetsTime() == presetsStamp) return false;
            LoadPresets();
            FillKnown();
            return true;
        }

        public void SavePresets() { Save("presets.json", Presets); presetsStamp = PresetsTime(); }

        // 改組合都走這裡。存不進去就整個還原，不然畫面上說失敗了，下次存檔卻又寫進去
        public void EditPresets(Action change)
        {
            var was = Presets.presets;
            Presets.presets = was.Select(p => new Preset { Name = p.Name, Mods = p.Mods, Known = p.Known }).ToList();
            try { change(); SavePresets(); }
            catch { Presets.presets = was; throw; }
        }

        public void SaveSettings() { Save("settings.json", Settings); }
        public void SaveDeps() { Save("deps.json", Deps); }

        // ---------- 讀模組 ----------

        List<string> ModDirs()
        {
            if (located && !Directory.Exists(ModsDir) && Locate.IsGame(GameDir)) return new List<string>(); // 遊戲在，只是還沒裝過模組
            return Directory.GetDirectories(ModsDir).Where(d => !Path.GetFileName(d).StartsWith(".")).ToList();
        }

        public void LoadMods()
        {
            var steamTimes = SteamTimes();
            var dirs = ModDirs();
            Mods.Clear(); ByFolder.Clear(); ById.Clear();
            foreach (var d in dirs)
            {
                string folder = Path.GetFileName(d);
                var m = new Mod { Folder = folder, Dir = d };
                m.OnDisk = !File.Exists(m.Flag);
                m.Want = m.OnDisk;
                string id = IdOf(folder);
                m.IsWorkshopFolder = id != null;
                ReadMetadata(m);
                if (m.WorkshopId == null) m.WorkshopId = id;
                if (string.IsNullOrWhiteSpace(m.OrigName)) m.OrigName = folder;
                m.ThumbFile = FindThumb(m);
                ReadDates(m, steamTimes);
                Mods.Add(m);
                ByFolder[folder] = m;
                if (m.WorkshopId != null)
                {
                    List<Mod> l;
                    if (!ById.TryGetValue(m.WorkshopId, out l)) ById[m.WorkshopId] = l = new List<Mod>();
                    l.Add(m);
                }
            }
        }

        // 遊戲裡的模組選單、桌面捷徑、Steam 都可能在管理器開著時動到模組。重新對一次硬碟，保留使用者還沒套用的勾選。
        public bool SyncFromDisk()
        {
            bool changed = RefreshPresets();
            if (located && !Locate.IsGame(GameDir))
            {
                // 遊戲被搬走了，再找一次。找不到就先維持原樣（可能只是 Steam 正在更新）
                string g = Locate.Game(ToolDir, null, search);
                if (g != null && !g.Equals(GameDir, StringComparison.OrdinalIgnoreCase)) { SetGame(g); Moved = g; }
            }
            bool rgon = HasRgon();
            if (rgon != RgonInstalled) { RgonInstalled = rgon; changed = true; }
            var names = new HashSet<string>(ModDirs().Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            if (Moved != null || names.Count != Mods.Count || Mods.Any(m => !names.Contains(m.Folder) || MetaChanged(m)))
            {
                var pending = Mods.Where(m => m.Want != m.OnDisk).ToDictionary(m => m.Folder, m => m.Want, StringComparer.OrdinalIgnoreCase);
                LoadMods();
                foreach (var m in Mods) { bool w; if (pending.TryGetValue(m.Folder, out w)) m.Want = w; }
                return true;
            }
            foreach (var m in Mods)
            {
                bool on = !File.Exists(m.Flag);
                if (on == m.OnDisk) continue;
                if (m.Want == m.OnDisk) m.Want = on;
                m.OnDisk = on;
                changed = true;
            }
            return changed;
        }

        // 剛寫到一半的先不讀，下一次再看
        static bool MetaChanged(Mod m)
        {
            var t = MetaTimeOf(m);
            if (t == m.MetaTime) return false;
            double age = (DateTime.UtcNow - t).TotalSeconds;
            return age < 0 || age > 2;
        }

        static DateTime MetaTimeOf(Mod m)
        {
            try { return File.GetLastWriteTimeUtc(Path.Combine(m.Dir, "metadata.xml")); } catch { return m.MetaTime; }
        }

        // Steam 自己記的「這個工作坊項目最後更新的時間」。讀不到也沒關係，會改看檔案日期。
        Dictionary<string, DateTime> SteamTimes()
        {
            var d = new Dictionary<string, DateTime>();
            try
            {
                string p = Path.GetFullPath(Path.Combine(GameDir, @"..\..\workshop\appworkshop_250900.acf"));
                if (!File.Exists(p) || new FileInfo(p).Length > 20000000) return d;
                string text;
                using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs)) text = r.ReadToEnd();
                foreach (Match x in Regex.Matches(text, "\"([0-9]{6,20})\"\\s*\\{[^{}]*?\"timeupdated\"\\s*\"([0-9]{1,10})\""))
                {
                    long sec = long.Parse(x.Groups[2].Value);
                    if (sec > 0) d[x.Groups[1].Value] = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(sec).ToLocalTime();
                }
            }
            catch { }
            return d;
        }

        static void ReadDates(Mod m, Dictionary<string, DateTime> steam)
        {
            try { m.Added = Directory.GetCreationTime(m.Dir); } catch { }
            try
            {
                if (m.IsWorkshopFolder)
                {
                    string meta = Path.Combine(m.Dir, "metadata.xml");
                    if (m.WorkshopId == null || !steam.TryGetValue(m.WorkshopId, out m.Updated)) m.Updated = File.Exists(meta) ? File.GetLastWriteTime(meta) : m.Added;
                }
                else
                {
                    m.Updated = NewestFile(new DirectoryInfo(m.Dir), 0);
                    if (m.Updated == DateTime.MinValue) m.Updated = m.Added;
                }
            }
            catch { }
        }

        // 自己做的模組沒有工作坊紀錄，看最後改過的檔案。開關用的 disable.it 和 .git 之類的不算。
        static DateTime NewestFile(DirectoryInfo dir, int depth)
        {
            var best = DateTime.MinValue;
            foreach (var f in dir.GetFiles())
                if (!f.Name.StartsWith(".") && !f.Name.Equals("disable.it", StringComparison.OrdinalIgnoreCase) && f.LastWriteTime > best) best = f.LastWriteTime;
            if (depth < 12)
                foreach (var d in dir.GetDirectories())
                {
                    if (d.Name.StartsWith(".") || (d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var t = NewestFile(d, depth + 1);
                    if (t > best) best = t;
                }
            return best;
        }

        // ---------- 自訂順序 ----------

        // 照自訂順序排好的所有模組；還沒排過的（例如剛訂閱的）放最後，照名稱排。
        public Dictionary<string, int> OrderIndex()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (Settings.Order != null) foreach (var f in Settings.Order) if (f != null && !d.ContainsKey(f)) d[f] = d.Count;
            foreach (var m in Mods.Where(m => !d.ContainsKey(m.Folder)).OrderBy(m => DisplayName(m), StringComparer.CurrentCultureIgnoreCase).ToList()) d[m.Folder] = d.Count;
            return d;
        }

        // 把 moved 搬到 anchor 的前面或後面。已經移除的模組留在名單裡，重新訂閱時還會在原位。
        public void MoveInOrder(List<string> moved, string anchor, bool after)
        {
            var set = new HashSet<string>(moved, StringComparer.OrdinalIgnoreCase);
            if (moved.Count == 0 || set.Contains(anchor)) return;
            var l = OrderIndex().OrderBy(k => k.Value).Select(k => k.Key).Where(k => !set.Contains(k)).ToList();
            int i = l.FindIndex(k => k.Equals(anchor, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            l.InsertRange(after ? i + 1 : i, moved);
            Settings.Order = l;
        }

        static void ReadMetadata(Mod m)
        {
            m.MetaTime = MetaTimeOf(m);
            string meta = Path.Combine(m.Dir, "metadata.xml");
            if (!File.Exists(meta)) return;
            try
            {
                // 不處理 DTD、不解析外部資源：不然惡意模組可以叫這個程式去讀電腦上的其他檔案或連到外面
                var set = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4000000 };
                var x = new XmlDocument { XmlResolver = null };
                using (var fs = File.OpenRead(meta))
                using (var r = XmlReader.Create(fs, set)) x.Load(r);
                m.OrigName = NodeText(x, "/metadata/name");
                string id = NodeText(x, "/metadata/id");
                if (id != null && Regex.IsMatch(id, @"^[0-9]{6,20}$")) m.WorkshopId = id;
                m.Version = NodeText(x, "/metadata/version");
                m.Description = NodeText(x, "/metadata/description");
                m.DataName = NodeText(x, "/metadata/directory");
                m.Tags = x.SelectNodes("/metadata/tag/@id").Cast<XmlNode>().Select(n => n.Value).ToList();
            }
            catch
            {
                try
                {
                    if (new FileInfo(meta).Length > 4000000) return;
                    var mt = Regex.Match(File.ReadAllText(meta), @"<name>\s*([^<&]+?)\s*</name>");
                    if (mt.Success) m.OrigName = mt.Groups[1].Value;
                }
                catch { }
            }
            if (m.OrigName != null) m.OrigName = Regex.Replace(m.OrigName, @"\s+", " ");
        }

        static string NodeText(XmlDocument x, string path)
        {
            var n = x.SelectSingleNode(path);
            if (n == null) return null;
            string s = n.InnerText.Trim();
            return s.Length == 0 ? null : s;
        }

        public string FindThumb(Mod m)
        {
            foreach (var n in ThumbNames)
            {
                string p = Path.Combine(m.Dir, n);
                if (File.Exists(p)) return p;
            }
            if (m.WorkshopId != null)
            {
                string c = Path.Combine(CacheDir, "thumbs", m.WorkshopId + ".jpg");
                if (File.Exists(c)) return c;
            }
            return null;
        }

        // ---------- 名稱、分類、最近更新 ----------

        public string DisplayName(Mod m)
        {
            string s;
            if (Settings.CustomNames.TryGetValue(m.Folder, out s) && !string.IsNullOrWhiteSpace(s)) return s;
            return m.OrigName;
        }

        public string NoteOf(Mod m)
        {
            string s;
            return Settings.Notes.TryGetValue(m.Folder, out s) ? s ?? "" : "";
        }

        public string FolderOf(Mod m)
        {
            string f;
            if (Settings.Assign.TryGetValue(m.Folder, out f) && Settings.Folders.Contains(f)) return f;
            return "";
        }

        // ---------- 模組類型 ----------

        // 自動判斷的結果。只是快取，讀不到或壞掉就重新判斷，不用提醒使用者
        readonly Dictionary<string, KindInfo> kinds = new Dictionary<string, KindInfo>(StringComparer.OrdinalIgnoreCase);
        string KindsFile { get { return Path.Combine(CacheDir, "kinds.json"); } }

        void LoadKinds()
        {
            try
            {
                if (NoKindsYet) return;
                var c = TryParse<KindCache>(ReadRetry(KindsFile));
                if (c == null || c.Rules != Kinds.Rules || c.Items == null) return;
                foreach (var p in c.Items) if (p.Value != null && Kinds.Known(p.Value.Kind)) kinds[p.Key] = p.Value;
            }
            catch { }
        }

        public void SaveKinds()
        {
            try
            {
                Directory.CreateDirectory(CacheDir);
                var c = new KindCache { Rules = Kinds.Rules, Items = Mods.Where(m => AutoKind(m) != null).ToDictionary(m => m.Folder, AutoKind) };
                WriteAtomic(KindsFile, js.Serialize(c), null);
            }
            catch { } // 存不了就下次再判斷一次
        }

        public bool NoKindsYet { get { return !File.Exists(KindsFile); } } // 第一次用這個功能
        public bool KindSure(Mod m) { var k = AutoKind(m); return OwnKind(m) != null || k != null && k.Sure; }
        public KindInfo AutoKind(Mod m) { KindInfo k; return kinds.TryGetValue(m.Folder, out k) ? k : null; }
        public void SetAutoKind(Mod m, KindInfo k) { if (k == null) kinds.Remove(m.Folder); else kinds[m.Folder] = k; }

        // 使用者自己選的優先。null = 還沒判斷
        public string KindOf(Mod m)
        {
            string own = OwnKind(m);
            var k = own == null ? AutoKind(m) : null;
            return own ?? (k == null ? null : k.Kind);
        }

        public string OwnKind(Mod m) { string s; return Settings.Kinds.TryGetValue(m.Folder, out s) && Kinds.Known(s) ? s : null; }

        public string NewsOf(Mod m)
        {
            string s;
            return Settings.News.TryGetValue(m.Folder, out s) ? s : null;
        }

        // 跟上次看到的版本比，找出新加入和更新過的模組。回傳這次新發現幾個。
        public int UpdateNews()
        {
            int found = 0;
            bool first = Settings.SeenVersions == null;
            if (first) Settings.SeenVersions = new Dictionary<string, string>();
            var seen = Settings.SeenVersions;
            foreach (var m in Mods)
            {
                string v = m.Version ?? "", old;
                if (!first && !seen.ContainsKey(m.Folder) && !AdoptOldName(m)) continue; // 組合存不下來，下次再試
                Change c;
                // 剛才不見、現在又回來了（Steam 更新時可能會先整個刪掉），當成同一個，不算新增
                if (!seen.ContainsKey(m.Folder) && Settings.Changes.TryGetValue(m.Folder, out c) && c.New == null) seen[m.Folder] = c.Old;
                if (!seen.TryGetValue(m.Folder, out old)) { if (!first) { Settings.News[m.Folder] = NewMark; Record(m.Folder, DisplayName(m), null, v); found++; } }
                else if (old != v)
                {
                    if (NewsOf(m) != NewMark) Settings.News[m.Folder] = (old == "" ? "?" : old) + " → " + (v == "" ? "?" : v);
                    found++;
                }
                if (old != null) Record(m.Folder, DisplayName(m), old, v);
                seen[m.Folder] = v;
            }
            foreach (var k in seen.Keys.Where(k => !ByFolder.ContainsKey(k)).ToList()) { Record(k, NameOfGone(k), seen[k], null); seen.Remove(k); }
            foreach (var k in Settings.News.Keys.Where(k => !ByFolder.ContainsKey(k)).ToList()) Settings.News.Remove(k);
            return found;
        }

        // 同一個模組在看摘要之前變了好幾次，合併成一筆；變回原樣就拿掉
        void Record(string folder, string name, string old, string now)
        {
            Change c;
            if (!Settings.Changes.TryGetValue(folder, out c)) c = new Change { Old = old };
            c.Name = name;
            c.New = now;
            if (c.Old == c.New) Settings.Changes.Remove(folder);
            else Settings.Changes[folder] = c;
        }

        // 已經不在的模組，盡量找個看得懂的名字
        string NameOfGone(string folder)
        {
            string s;
            if (Settings.CustomNames.TryGetValue(folder, out s) && !string.IsNullOrWhiteSpace(s)) return s;
            string id = IdOf(folder);
            DepEntry e;
            if (id != null && Deps.Items.TryGetValue(id, out e) && e != null && !string.IsNullOrWhiteSpace(e.Title)) return e.Title;
            return BaseOf(folder);
        }

        // 資料夾改名後（作者改了資料夾名稱，或只差大小寫），用結尾的工作坊編號認出是同一個，
        // 把分類、自訂名稱、組合裡的舊名字都換成新的。只處理第一次看到的資料夾，才不會搶走別份的設定。
        bool AdoptOldName(Mod m)
        {
            var seen = Settings.SeenVersions;
            var keys = seen.Keys.Concat(Settings.Assign.Keys).Concat(Settings.CustomNames.Keys).Concat(Settings.Notes.Keys).Concat(Settings.Kinds.Keys).Concat(Settings.OptionalReqs.Keys)
                .Concat(Settings.Order ?? new List<string>()).Concat(Presets.presets.SelectMany(p => p.Mods.Concat(p.Known ?? new List<string>()))).Where(k => k != null).Distinct();
            string tail = m.IsWorkshopFolder ? m.Folder.Substring(m.Folder.LastIndexOf('_')) : null;
            var olds = keys.Where(k => k != m.Folder && (k.Equals(m.Folder, StringComparison.OrdinalIgnoreCase) || tail != null && !ByFolder.ContainsKey(k) && k.EndsWith(tail, StringComparison.Ordinal))).ToList();
            if (olds.Count == 0) return true;

            var set = new HashSet<string>(olds);
            Func<List<string>, List<string>> swap = l => l == null ? null : l.Select(f => set.Contains(f) ? m.Folder : f).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (Presets.presets.Any(p => p.Mods.Any(set.Contains) || p.Known != null && p.Known.Any(set.Contains)))
                try { EditPresets(() => { foreach (var p in Presets.presets) { p.Mods = swap(p.Mods); p.Known = swap(p.Known); } }); }
                catch { return false; }
            foreach (var o in olds)
            {
                Rename(seen, o, m.Folder);
                Rename(Settings.Assign, o, m.Folder);
                Rename(Settings.CustomNames, o, m.Folder);
                Rename(Settings.Notes, o, m.Folder);
                Rename(Settings.Kinds, o, m.Folder);
                Rename(Settings.OptionalReqs, o, m.Folder);
                Rename(Settings.News, o, m.Folder);
                Rename(Settings.Changes, o, m.Folder);
            }
            if (Settings.Order != null) Settings.Order = Settings.Order.Select(f => f != null && set.Contains(f) ? m.Folder : f).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return true;
        }

        static void Rename<T>(Dictionary<string, T> d, string from, string to)
        {
            T v;
            if (!d.TryGetValue(from, out v)) return;
            d.Remove(from);
            if (!d.ContainsKey(to)) d[to] = v;
        }

        // ---------- 組合 ----------

        public Preset FindPreset(string name)
        {
            return Presets.presets.FirstOrDefault(p => p.Name == name);
        }

        public void SetPreset(string name, List<string> mods)
        {
            var p = FindPreset(name);
            if (p == null) Presets.presets.Add(p = new Preset { Name = name });
            p.Mods = mods;
            p.Known = Mods.Select(m => m.Folder).ToList();
        }

        // 存好這個組合之後才加入的模組
        public List<Mod> NewSince(Preset p)
        {
            if (p.Known == null) return new List<Mod>();
            var known = new HashSet<string>(p.Known.Concat(p.Mods), StringComparer.OrdinalIgnoreCase);
            return Mods.Where(m => !known.Contains(m.Folder)).ToList();
        }

        // 復原要回到的樣子：上次套用時的狀態，之後才加入的模組照現在這樣，不要順便關掉
        public Preset UndoTarget()
        {
            var p = FindPreset(AutoBackupName);
            return p == null ? null : new Preset { Name = p.Name, Mods = p.Mods.Concat(NewSince(p).Where(m => m.OnDisk).Select(m => m.Folder)).ToList() };
        }

        public int LoadPresetInto(Preset p)
        {
            var set = new HashSet<string>(p.Mods, StringComparer.OrdinalIgnoreCase);
            foreach (var m in Mods) m.Want = set.Contains(m.Folder);
            return p.Mods.Count(f => !ByFolder.ContainsKey(f));
        }

        // 現在硬碟上開著的模組，剛好就是這個組合嗎？
        public bool IsCurrent(Preset p) { return Matches(p, Mods, m => m.OnDisk); }

        // 同上，但後來才加入的模組不算（組合本來就不可能有它們）
        public bool IsCurrentButNew(Preset p) { return Matches(p, Mods.Except(NewSince(p)), m => m.OnDisk); }

        // 現在的勾選就是這個組合（後來才加入的不算），換過去不會弄丟使用者正在調的東西
        public bool IsTicked(Preset p) { return Matches(p, Mods.Except(NewSince(p)), m => m.Want); }

        static bool Matches(Preset p, IEnumerable<Mod> mods, Func<Mod, bool> on)
        {
            var set = new HashSet<string>(p.Mods, StringComparer.OrdinalIgnoreCase);
            return mods.All(m => on(m) == set.Contains(m.Folder));
        }

        // 問過使用者之後，記住後來加入的模組要不要算進這個組合，下次就不用再問
        public void SettleNew(string name, List<Mod> fresh, bool add)
        {
            if (fresh.Count == 0) return;
            var f = fresh.Select(m => m.Folder).ToList();
            EditPresets(() =>
            {
                var p = FindPreset(name);
                if (p == null) return;
                if (add) p.Mods = p.Mods.Concat(f).ToList();
                p.Known = (p.Known ?? new List<string>()).Concat(f).ToList();
            });
        }

        public int ChangedCount()
        {
            return Mods.Count(m => m.Want != m.OnDisk);
        }

        public List<string> Apply(out int done)
        {
            done = 0;
            var errs = new List<string>();
            SyncFromDisk();
            var changed = Mods.Where(m => m.Want != m.OnDisk).ToList();
            if (changed.Count == 0) return errs;
            // 套用前先把「現在硬碟上的狀態」存成自動備份，弄錯了可以載回來。備份存不下來就不要動模組。
            try { EditPresets(() => SetPreset(AutoBackupName, Mods.Where(m => m.OnDisk).Select(m => m.Folder).ToList())); }
            catch (Exception ex) { errs.Add(L.F("自動備份存不下來，所以沒有動任何模組：{0}", Why(ex))); return errs; }
            foreach (var m in changed)
            {
                try
                {
                    if (!m.Want) File.WriteAllBytes(m.Flag, new byte[0]);
                    else if (File.Exists(m.Flag))
                    {
                        File.SetAttributes(m.Flag, FileAttributes.Normal); // 唯讀的檔案不先改屬性會刪不掉
                        File.Delete(m.Flag);
                    }
                    m.OnDisk = m.Want;
                    done++;
                }
                catch (Exception ex)
                {
                    errs.Add(L.F("{0}：{1}", DisplayName(m), Why(ex)));
                }
            }
            return errs;
        }

        // ---------- 前置 ----------

        public DepEntry EntryOf(Mod m)
        {
            DepEntry e;
            if (m.WorkshopId == null || !Deps.Items.TryGetValue(m.WorkshopId, out e)) return null;
            return e;
        }

        static bool Within(string stamp, double days)
        {
            DateTime t;
            return TryStamp(stamp, out t) && (DateTime.Now - t).TotalDays <= days;
        }

        // 我們自己存的時間（2026-12-25T07:43:00）。一定要指定曆法，不然泰國、沙烏地的 Windows 會把年份看成另一種
        public static bool TryStamp(string s, out DateTime t)
        {
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out t);
        }

        public bool NeedsCheck(Mod m)
        {
            if (m.WorkshopId == null) return false;
            var e = EntryOf(m);
            if (e == null) return true;
            if (Within(e.Failed, 7)) return false;
            return e.Reqs == null || !Within(e.Checked, 30);
        }

        // 誰可以當這個前置：同一個 ID 有好幾份時（原版 + 自己改的），優先用已經勾選的那份
        Mod Provider(string id, Mod except)
        {
            List<Mod> l;
            if (id == null || !ById.TryGetValue(id, out l)) return null;
            return l.Where(x => x != except).OrderByDescending(x => x.Want).ThenByDescending(x => x.IsWorkshopFolder).FirstOrDefault();
        }

        // null = 還沒查過
        public List<ReqStatus> ReqsOf(Mod m)
        {
            var e = EntryOf(m);
            if (e == null || e.Reqs == null) return null;
            var list = new List<ReqStatus>();
            foreach (var r in e.Reqs)
            {
                if (r.Id == m.WorkshopId) continue;
                var s = new ReqStatus { Id = r.Id, Title = r.Title, State = 2 };
                // 懺悔龍只看遊戲有沒有真的裝好。工作坊那個只是安裝檔，有沒有訂閱、開不開都不算數
                Mod dep = r.Id == RgonId ? null : Provider(r.Id, m);
                if (r.Id == RgonId) { s.Title = L.T("REPENTOGON 懺悔龍"); s.State = RgonInstalled ? 3 : 4; }
                if (dep != null)
                {
                    s.Mod = dep;
                    s.Title = DisplayName(dep);
                    s.State = dep.Want ? 0 : 1;
                }
                s.Optional = IsOptional(m, r.Id);
                list.Add(s);
            }
            return list;
        }

        public bool IsOptional(Mod m, string reqId)
        {
            List<string> l;
            return reqId != null && Settings.OptionalReqs.TryGetValue(m.Folder, out l) && l != null && l.Contains(reqId);
        }

        public void SetOptional(Mod m, IEnumerable<string> reqIds)
        {
            var l = reqIds.ToList();
            if (l.Count == 0) Settings.OptionalReqs.Remove(m.Folder);
            else Settings.OptionalReqs[m.Folder] = l;
        }

        // hardOnly = 只算「必要」的（不含被標成可選的）
        public List<Mod> DependentsOf(Mod m, bool hardOnly = false)
        {
            var res = new List<Mod>();
            if (m.WorkshopId == null) return res;
            foreach (var x in Mods)
            {
                if (x == m || x.WorkshopId == m.WorkshopId) continue;
                var e = EntryOf(x);
                if (e != null && e.Reqs != null && e.Reqs.Any(r => r.Id == m.WorkshopId) && !(hardOnly && IsOptional(x, m.WorkshopId))) res.Add(x);
            }
            return res;
        }

        // 需要懺悔龍，但遊戲還沒裝
        public bool LacksRgon(Mod m)
        {
            var r = RgonInstalled ? null : ReqsOf(m);
            return r != null && r.Any(x => x.State == 4 && x.Bad);
        }

        // 關掉 m 之後，哪些開著的模組會真的缺前置（還有另一份開著就不算）
        public List<Mod> BrokenBy(Mod m)
        {
            if (m.WorkshopId == null || m.WorkshopId == RgonId) return new List<Mod>();
            if (ById[m.WorkshopId].Any(x => x != m && x.Want)) return new List<Mod>();
            return DependentsOf(m, true).Where(x => x.Want).ToList();
        }

        // 同一個模組同時開了兩份（例如工作坊原版和自己改的版本）
        public List<Mod> TwinsOf(Mod m)
        {
            List<Mod> l;
            if (!m.Want || m.WorkshopId == null || !ById.TryGetValue(m.WorkshopId, out l)) return new List<Mod>();
            return l.Where(x => x != m && x.Want).ToList();
        }

        public bool HasProblem(Mod m)
        {
            if (!m.Want) return false;
            if (TwinsOf(m).Count > 0) return true;
            var r = ReqsOf(m);
            return r != null && r.Any(x => x.Bad);
        }

        // 把需要的前置一路勾起來（前置的前置也算），回傳這次新勾的
        public List<Mod> EnableDepsOf(IEnumerable<Mod> roots)
        {
            var added = new List<Mod>();
            var queue = new Queue<Mod>(roots);
            while (queue.Count > 0)
            {
                var reqs = ReqsOf(queue.Dequeue());
                if (reqs == null) continue;
                foreach (var r in reqs)
                {
                    if (r.State == 1 && !r.Optional && r.Mod != null && !r.Mod.Want)
                    {
                        r.Mod.Want = true;
                        added.Add(r.Mod);
                        queue.Enqueue(r.Mod);
                    }
                }
            }
            return added;
        }

        // 模組設定存檔的資料夾：遊戲的 data\<metadata.xml 裡的 directory>，裡面有 save1~3.dat。通常等於模組資料夾去掉工作坊 ID
        public string DataDirOf(Mod m)
        {
            string dataRoot = Path.Combine(GameDir, "data");
            foreach (var n in new[] { m.DataName, BaseOf(m.Folder), m.Folder })
            {
                // DataName 是模組作者寫的：有怪字元或 ..\ 就不理它，免得指到 data 以外的地方
                if (string.IsNullOrWhiteSpace(n) || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n.Trim('.', ' ') == "") continue;
                string d = Path.Combine(dataRoot, n.ToLowerInvariant());
                try { if (Directory.Exists(d) && Directory.GetFiles(d, "save*.dat").Length > 0) return d; } catch { }
            }
            return null;
        }

        public static Func<bool> GameTest; // 測試用

        // 只算這一份遊戲（原版或懺悔龍）。電腦上可能還有另一份以撒正在跑，那個跟這裡的模組、存檔都沒關係
        public bool GameRunning()
        {
            if (GameTest != null) return GameTest();
            bool found = false;
            foreach (var p in Process.GetProcessesByName("isaac-ng"))
                using (p) found |= InGame(Proc.PathOf(p.Id));
            return found;
        }

        // 另一份正在跑的以撒放在哪裡；沒有就是 null
        public string OtherGame()
        {
            if (GameTest != null) return null;
            string found = null;
            foreach (var p in Process.GetProcessesByName("isaac-ng"))
                using (p) { string f = Proc.PathOf(p.Id); if (!string.IsNullOrEmpty(f) && !InGame(f)) found = f; }
            return found;
        }

        // 這個檔案是不是在這份遊戲的資料夾裡。看不出來（null）就當作是，寧可多擋一次也不要讓存檔被遊戲蓋掉
        public bool InGame(string file)
        {
            if (file == null) return true;
            // 遊戲放在連結資料夾（mklink /J）裡時，Windows 回報的是真正的位置，所以兩種寫法都要比
            return Under(GameDir, file) || Under(Proc.RealPath(GameDir), Proc.RealPath(file));
        }

        static bool Under(string dir, string file)
        {
            return file.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // 記錄檔：太大就從頭開始，不會無限長大
        public void Log(string file, string line)
        {
            try
            {
                string p = Path.Combine(ToolDir, file);
                if (File.Exists(p) && new FileInfo(p).Length > 300000) File.Delete(p);
                File.AppendAllText(p, DateTime.Now.ToString("s") + "  " + line + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
