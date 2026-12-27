// 分享代碼：把一份模組清單變成一串英文數字，別人貼上就能存成組合。
// 代碼裡只有清單名稱和工作坊編號，沒有設定、備註，也沒有本機模組的名字。貼進來的代碼一律當成不可信的資料。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IsaacModManager
{
    public class SharedList
    {
        public string Name = "";
        public List<string> Ids = new List<string>();
    }

    // 內容：名稱長度、名稱（UTF-8）、數量、排好的編號（只記跟前一個差多少）、CRC32。
    // 再每 8 個位元組換成 11 個英文數字。沒有符號，點兩下就能整串選起來，聊天軟體也不會當成格式或網址。
    public static class ShareCode
    {
        public const string Prefix = "ISAACMODS";
        public const int MaxIds = 2000, MaxName = 60;
        const string Abc = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
        static readonly int[] chars = { 0, 2, 3, 5, 6, 7, 9, 10, 11 }; // 幾個位元組要用幾個字
        static readonly Regex reCode = new Regex("(?<![0-9A-Za-z])" + Prefix + @"(\d)([0-9A-Za-z]*(?:\s+[0-9A-Za-z]+)*)", RegexOptions.CultureInvariant);

        public static bool Valid(string id) { return id != null && id != Store.RgonId && Regex.IsMatch(id, @"^[1-9][0-9]{8,10}\z"); }

        public static string CleanName(string s)
        {
            if (s == null) return "";
            // 控制字元和看不見的方向符號會讓畫面亂掉
            s = new string(s.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format && c != '\u2028' && c != '\u2029').ToArray()).Trim();
            if (s.Length > MaxName) s = s.Substring(0, char.IsHighSurrogate(s[MaxName - 1]) ? MaxName - 1 : MaxName).Trim();
            return s;
        }

        public static string Make(string name, IEnumerable<string> ids)
        {
            var b = new List<byte>();
            var n = Encoding.UTF8.GetBytes(CleanName(name));
            Put(b, n.Length);
            b.AddRange(n);
            var list = ids.Where(Valid).Select(long.Parse).Distinct().OrderBy(x => x).Take(MaxIds).ToList();
            Put(b, list.Count);
            long last = 0;
            foreach (long x in list) { Put(b, x - last); last = x; }
            uint crc = Crc(b, b.Count);
            for (int i = 0; i < 4; i++) b.Add((byte)(crc >> (8 * i)));
            return Prefix + "1" + Encode(b);
        }

        // 從一段文字裡找出代碼。找不到或壞掉就回傳 null，why 說明原因：none 沒有代碼 / broken 不完整 / newer 新版的代碼
        public static SharedList Read(string text, out string why)
        {
            why = "none";
            if (text == null) return null;
            if (text.Length > 60000) text = text.Substring(0, 60000);
            foreach (Match m in reCode.Matches(text))
            {
                if (m.Groups[1].Value != "1") { if (why == "none") why = "newer"; continue; }
                why = "broken";
                // 聊天軟體可能把長代碼折成好幾行，後面也可能緊接著別的英文，所以一段一段接起來試
                string s = "";
                foreach (var part in Regex.Split(m.Groups[2].Value, @"\s+").Take(300))
                {
                    s += part;
                    var r = Parse(s);
                    if (r != null) { why = null; return r; }
                }
            }
            return null;
        }

        static SharedList Parse(string s)
        {
            var b = Decode(s);
            if (b == null || b.Count < 6) return null;
            int end = b.Count - 4, at = 0;
            uint crc = 0;
            for (int i = 0; i < 4; i++) crc |= (uint)b[end + i] << (8 * i);
            if (crc != Crc(b, end)) return null;
            long len = Take(b, ref at, end);
            if (len < 0 || len > end - at) return null;
            var r = new SharedList { Name = CleanName(Encoding.UTF8.GetString(b.ToArray(), at, (int)len)) };
            at += (int)len;
            long count = Take(b, ref at, end), id = 0;
            if (count < 1 || count > MaxIds) return null;
            for (long i = 0; i < count; i++)
            {
                long d = Take(b, ref at, end);
                if (d <= 0) return null;
                id += d;
                if (id > 99999999999) return null;
                string t = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (Valid(t)) r.Ids.Add(t);
            }
            return at == end && r.Ids.Count > 0 ? r : null;
        }

        static void Put(List<byte> b, long v)
        {
            while (v >= 128) { b.Add((byte)(v & 127 | 128)); v >>= 7; }
            b.Add((byte)v);
        }

        static long Take(List<byte> b, ref int at, int end)
        {
            long v = 0;
            for (int shift = 0; shift < 42 && at < end; shift += 7)
            {
                byte x = b[at++];
                v |= (long)(x & 127) << shift;
                if (x < 128) return v;
            }
            return -1;
        }

        static uint Crc(List<byte> b, int count)
        {
            uint c = 0xFFFFFFFF;
            for (int i = 0; i < count; i++)
            {
                c ^= b[i];
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1;
            }
            return ~c;
        }

        static string Encode(List<byte> b)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < b.Count; i += 8)
            {
                int n = Math.Min(8, b.Count - i);
                ulong v = 0;
                for (int k = 0; k < n; k++) v = v << 8 | b[i + k];
                var c = new char[chars[n]];
                for (int k = c.Length - 1; k >= 0; k--) { c[k] = Abc[(int)(v % 62)]; v /= 62; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        static List<byte> Decode(string s)
        {
            var b = new List<byte>();
            for (int i = 0; i < s.Length; i += 11)
            {
                int len = Math.Min(11, s.Length - i), n = Array.IndexOf(chars, len);
                if (n <= 0) return null;
                decimal v = 0; // 11 個字可能超過 64 位元，用大一點的數字接，超過就是壞的
                for (int k = 0; k < len; k++)
                {
                    int d = Abc.IndexOf(s[i + k]);
                    if (d < 0) return null;
                    v = v * 62 + d;
                }
                if (v > ulong.MaxValue) return null;
                ulong u = (ulong)v;
                if (n < 8 && u >> (8 * n) != 0) return null;
                for (int k = n - 1; k >= 0; k--) b.Add((byte)(u >> (8 * k)));
            }
            return b;
        }
    }

    public partial class Store
    {
        // 這些模組的工作坊編號。local：不在工作坊的（別人拿不到）；edited：本機版，但工作坊有同編號的
        public List<string> ShareIds(IEnumerable<string> folders, List<string> local, List<string> edited)
        {
            var ids = new List<string>();
            foreach (var f in folders)
            {
                Mod m;
                ByFolder.TryGetValue(f, out m);
                string id = IdOf(f);
                if (id == RgonId || id == null && m != null && m.WorkshopId == RgonId) continue; // 懺悔龍不是靠訂閱裝的
                bool own = id == null;
                if (own && m != null) id = m.WorkshopId;
                if (!ShareCode.Valid(id)) { local.Add(m == null ? f : DisplayName(m)); continue; }
                if (own) edited.Add(DisplayName(m));
                if (!ids.Contains(id)) ids.Add(id);
            }
            return ids;
        }

        // 編號對應到這台電腦上的模組資料夾。還沒訂閱的先佔位，之後出現結尾是同一個編號的資料夾時，AdoptOldName 會自動換上去
        public string FolderFor(string id)
        {
            List<Mod> l;
            if (ById.TryGetValue(id, out l) && l.Count > 0) return l.OrderByDescending(m => m.OnDisk).ThenByDescending(m => m.IsWorkshopFolder).First().Folder;
            string old = Settings.SeenVersions == null ? null : Settings.SeenVersions.Keys.FirstOrDefault(k => IdOf(k) == id);
            return old ?? "mod_" + id;
        }

        // 組合裡還沒裝、但工作坊找得到的
        public List<string> MissingIds(Preset p)
        {
            return p.Mods.Where(f => !ByFolder.ContainsKey(f)).Select(IdOf).Where(id => ShareCode.Valid(id) && !ById.ContainsKey(id)).Distinct().ToList();
        }

        public string TitleOf(string id)
        {
            DepEntry e;
            return Deps.Items.TryGetValue(id, out e) && e != null && !string.IsNullOrWhiteSpace(e.Title) ? e.Title : L.F("工作坊編號 {0}", id);
        }

        public HashSet<string> IdsOnDisk()
        {
            try { return new HashSet<string>(ModDirs().Select(d => IdOf(Path.GetFileName(d))).Where(x => x != null)); }
            catch { return new HashSet<string>(ById.Keys); }
        }
    }

    public partial class MainForm
    {
        // 測試時會換掉，不去讀使用者的剪貼簿
        public static Func<string> FromClipboard = () => { try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { return ""; } };

        void ShareTicked()
        {
            SyncNow();
            var p = SelectedPreset();
            Share(p != null && p.Name != Store.AutoBackupName && st.IsTicked(p) ? p.Name : "", st.Mods.Where(m => m.Want).Select(m => m.Folder));
        }

        void SharePreset()
        {
            SyncNow();
            var p = SelectedPreset();
            if (p != null) Share(p.Name, p.Mods);
        }

        void Share(string name, IEnumerable<string> folders)
        {
            var local = new List<string>();
            var edited = new List<string>();
            var ids = st.ShareIds(folders, local, edited);
            string left = local.Count == 0 ? "" : L.F("\n\n這 {0} 個不在工作坊，別人拿不到，所以沒有放進去：\n{1}", local.Count, Lines(local.Select(x => "・" + x).ToList()));
            if (ids.Count == 0) { Dlg.Tell(this, L.T("沒有可以分享的工作坊模組。") + left); return; }
            if (ids.Count > ShareCode.MaxIds) { Dlg.Tell(this, L.F("模組太多了，一份代碼最多放 {0} 個。", ShareCode.MaxIds)); return; }
            try { ToClipboard(ShareCode.Make(name, ids)); }
            catch (Exception) { Dlg.Tell(this, L.T("剪貼簿正被別的程式佔用，再試一次。")); return; }
            if (edited.Count > 0) left += L.F("\n\n這 {0} 個你用的是本機版，別人會拿到工作坊上的版本：\n{1}", edited.Count, Lines(edited.Select(x => "・" + x).ToList()));
            Dlg.Tell(this, L.F("已複製分享代碼，裡面有 {0} 個模組。直接貼給別人就可以。\n\n對方在管理器按「組合管理」→「貼上分享代碼…」，就會多一個一樣的組合。\n模組的設定不會跟著分享。", ids.Count) + left);
            SetHint(L.F("已複製{0}。", L.T("分享代碼")));
        }

        string AskCode(string text)
        {
            string title = L.T("貼上分享代碼");
            if (Dlg.AutoText != null) { var r = Dlg.AutoText(title); return r == null ? null : r[0]; }
            using (var f = Dlg.Shell(title))
            {
                var tl = Dlg.Stack();
                tl.Controls.Add(new Label { Text = L.T("把別人給你的代碼貼在這裡。前後有其他文字也沒關係。"), AutoSize = true, UseMnemonic = false, MaximumSize = new Size(Dlg.Px(460), 0), Margin = new Padding(0, 0, 0, Dlg.Px(8)) });
                var box = new TextBox { Multiline = true, Font = Dlg.Font, Size = new Size(Dlg.Px(460), Dlg.Px(130)), ScrollBars = ScrollBars.Vertical, MaxLength = 60000, BorderStyle = BorderStyle.FixedSingle, Margin = Padding.Empty, Text = text };
                tl.Controls.Add(box);
                var ok = Dlg.Button(L.T("讀取代碼"), Look.Primary);
                var cancel = Dlg.Button(L.T("取消"));
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                tl.Controls.Add(Dlg.Row(cancel, ok));
                f.Controls.Add(tl);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                f.Shown += (s, e) => { if (text == "") box.Focus(); else ok.Focus(); };
                Theme.Apply(f);
                return f.ShowDialog(this) == DialogResult.OK ? box.Text : null;
            }
        }

        void PasteCode()
        {
            string why, text = FromClipboard() ?? "";
            if (ShareCode.Read(text, out why) == null) text = ""; // 剪貼簿裡不是代碼，不要把不相干的東西秀出來
            while (true)
            {
                text = AskCode(text);
                if (text == null || text.Trim() == "") return;
                var list = ShareCode.Read(text, out why);
                if (list != null) { TakeList(list); return; }
                Dlg.Tell(this, why == "newer" ? L.T("這是新版管理器產生的代碼，請先更新管理器。")
                    : why == "broken" ? L.T("代碼不完整，可能少複製到一段，或中間被改過。請對方重新複製一次。")
                    : L.F("裡面找不到分享代碼。代碼的開頭是 {0}。", ShareCode.Prefix));
                if (Dlg.AutoText != null) return;
            }
        }

        void TakeList(SharedList list)
        {
            SyncNow();
            st.RefreshPresets();
            var mods = list.Ids.Select(st.FolderFor).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var probe = new Preset { Mods = mods };
            int miss = st.MissingIds(probe).Count;
            string name = list.Name == "" || L.All(Store.AutoBackupName).Contains(list.Name) ? L.T("別人的模組清單") : list.Name, first = name;
            var same = st.FindPreset(name);
            if (same != null && new HashSet<string>(same.Mods, StringComparer.OrdinalIgnoreCase).SetEquals(mods))
            {
                curPreset = name;
                UpdateCounts();
                Dlg.Tell(this, L.F("你已經有一樣的組合「{0}」了。", name));
                if (miss > 0) ShowMissing();
                return;
            }
            for (int i = 2; st.FindPreset(name) != null; i++) name = first + " (" + i + ")";
            Func<bool> save = () =>
            {
                if (!TryPresets(() => st.EditPresets(() => st.SetPreset(name, mods)))) return false;
                curPreset = name;
                UpdateCounts();
                SetHint(L.F("已存好組合「{0}」（{1} 個模組）。", name, mods.Count) + L.T("按「切換成這個組合」就會套用。"));
                return true;
            };
            if (miss > 0 && Dlg.Auto == null)
            {
                // 一讀到就列出沒裝的是哪些，看完再決定要不要存
                using (var f = MissingForm(name, st.MissingIds(probe), list.Ids.Count, save)) f.ShowDialog(this);
                SyncNow();
                return;
            }
            if (!Dlg.Confirm(this, L.F("「{0}」裡有 {1} 個模組：你已經有 {2} 個，還缺 {3} 個。\n\n會存成新的組合，不會動到你現在開著的模組。", name, list.Ids.Count, list.Ids.Count - miss, miss), L.T("存成組合"))) return;
            if (save() && miss > 0) ShowMissing();
        }

        void ShowMissing()
        {
            var p = SelectedPreset();
            if (p == null) return;
            var ids = st.MissingIds(p);
            if (ids.Count == 0) { SetHint(L.F("「{0}」裡的模組都有了。", Store.NameOf(p.Name))); return; }
            if (Dlg.Auto != null) { Dlg.Auto("missing " + string.Join(",", ids), new string[0]); return; }
            using (var f = MissingForm(p.Name, ids, 0, null)) f.ShowDialog(this);
            SyncNow();
        }

        // 沒裝的模組清單。選一個、按按鈕就打開工作坊頁面，再自動移到下一個。
        // 有 save 代表剛讀完代碼、還沒存成組合（total = 代碼裡總共幾個）；存好之後同一個視窗換成說明怎麼補齊
        Form MissingForm(string preset, List<string> ids, int total, Func<bool> save)
        {
            var f = Dlg.Shell(save == null ? L.T("還缺的模組") : L.T("讀取分享代碼"));
            var tl = Dlg.Stack();
            int w = Dlg.Px(500), rowH = Dlg.Px(26);
            string how = L.F("組合「{0}」還缺 {1} 個模組。打開工作坊頁面，一個一個按訂閱。\n\n等 Steam 下載好，再開一次遊戲，模組就會自動補進這個組合。之後再按「切換成這個組合」。", Store.NameOf(preset), ids.Count);
            var top = new Label
            {
                Text = save == null ? how : L.F("「{0}」裡有 {1} 個模組，你已經有 {2} 個。\n下面這 {3} 個你沒有裝：", preset, total, total - ids.Count, ids.Count),
                AutoSize = true, UseMnemonic = false, MaximumSize = new Size(w, 0), Margin = new Padding(0, 0, 0, Dlg.Px(10))
            };
            tl.Controls.Add(top);
            var list = new SmoothList { View = View.Details, HeaderStyle = ColumnHeaderStyle.None, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, Font = Dlg.Font, Size = new Size(w, rowH * Math.Min(10, Math.Max(4, ids.Count)) + Dlg.Px(6)), Margin = Padding.Empty };
            int state = Dlg.Px(140);
            list.Columns.Add("", w - state - SystemInformation.VerticalScrollBarWidth - Dlg.Px(4));
            list.Columns.Add("", state);
            list.SmallImageList = new ImageList { ImageSize = new Size(1, rowH) }; // 只是用來撐開每一列的高度
            Func<string, bool> noName = id => { DepEntry d; return !st.Deps.Items.TryGetValue(id, out d) || d == null || string.IsNullOrWhiteSpace(d.Title); };
            var ask = ids.Where(noName).ToList();
            bool asking = !opt.Offline && ask.Count > 0;
            Func<string, string> title = id => asking && noName(id) ? L.F("正在查名稱…（{0}）", id) : st.TitleOf(id);
            var done = new HashSet<string>(); // 打開過頁面、已經有了、或工作坊找不到的
            foreach (var id in ids)
            {
                var it = new ListViewItem(new[] { title(id), L.T("沒有裝") }) { Tag = id, UseItemStyleForSubItems = false };
                it.SubItems[1].ForeColor = Theme.Bad;
                list.Items.Add(it);
            }
            tl.Controls.Add(list);
            var open = Dlg.Button(L.T("打開工作坊頁面"), Look.Primary);
            var close = Dlg.Button(L.T("關閉視窗"));
            var keep = Dlg.Button(L.T("存成組合"), Look.Primary);
            keep.Visible = save != null;
            if (save != null) open.Look = Look.Normal;
            keep.Click += (s, e) =>
            {
                if (!save()) return;
                keep.Visible = false;
                open.Look = Look.Primary;
                open.Invalidate();
                top.Text = how;
                f.Text = L.T("還缺的模組");
                open.Focus();
            };
            tl.Controls.Add(Dlg.Row(close, open, keep));
            f.Controls.Add(tl);
            f.CancelButton = close;
            close.Click += (s, e) => f.Close();

            Action<ListViewItem, string, Color> mark = (it, t, c) => { if (it.SubItems[1].Text != t) { it.SubItems[1].Text = t; it.SubItems[1].ForeColor = c; } };
            Action go = () =>
            {
                if (list.SelectedItems.Count == 0) return;
                var it = list.SelectedItems[0];
                OpenPage((string)it.Tag);
                if (done.Add((string)it.Tag)) mark(it, L.T("已打開頁面"), Theme.Sub);
                var next = list.Items.Cast<ListViewItem>().Skip(it.Index + 1).FirstOrDefault(x => !done.Contains((string)x.Tag));
                if (next != null) { next.Selected = next.Focused = true; next.EnsureVisible(); }
            };
            open.Click += (s, e) => go();
            list.ItemActivate += (s, e) => go();
            Action refresh = () =>
            {
                var have = st.IdsOnDisk();
                foreach (ListViewItem it in list.Items)
                {
                    string id = (string)it.Tag, t = title(id);
                    if (it.Text != t) it.Text = t;
                    if (have.Contains(id)) { done.Add(id); mark(it, L.T("✓ 有了"), Theme.Ok); }
                    else if (apiMissing.Contains(id)) { done.Add(id); mark(it, L.T("工作坊找不到"), Theme.Bad); }
                }
            };
            var timer = new System.Windows.Forms.Timer { Interval = 2000 };
            timer.Tick += (s, e) => refresh();
            f.Shown += async (s, e) =>
            {
                list.Items[0].Selected = list.Items[0].Focused = true;
                timer.Start();
                if (!asking) return;
                try { await FetchDetails(ask); depsDirty = true; } catch (Exception ex) { st.Log("net.log", L.F("GetPublishedFileDetails：{0}", ex.Message)); }
                asking = false;
                if (IsDisposed || f.IsDisposed) return;
                SaveDepsNow();
                refresh();
            };
            f.Disposed += (s, e) => { timer.Dispose(); if (list.SmallImageList != null) list.SmallImageList.Dispose(); };
            Theme.Apply(f);
            return f;
        }

        public static Action<string> OpenPage = OpenWorkshop; // 測試時會換掉，不要真的打開 Steam
    }
}
