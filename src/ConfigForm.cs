// 模組設定視窗：編輯遊戲 data\<模組>\saveN.dat（大部分模組用 JSON 存設定）
// 自己寫的 JSON 讀寫：沒改到的值原樣寫回（數字保留原本的寫法，例如 0.0），盡量不影響模組讀取。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace IsaacModManager
{
    public class JNode
    {
        public char Kind; // o 物件 / a 清單 / s 文字 / n 數字 / b 開關 / z 空值
        public List<KeyValuePair<string, JNode>> Props;
        public List<JNode> Items;
        public string Str, Num;
        public bool Bool;

        public bool IsContainer { get { return Kind == 'o' || Kind == 'a'; } }
    }

    public static class Json
    {
        public static JNode Parse(string s)
        {
            int i = 0;
            depth = 0;
            if (s.Length > 0 && s[0] == '\uFEFF') i = 1;
            var n = Val(s, ref i);
            Ws(s, ref i);
            if (i != s.Length) throw new FormatException(L.T("後面還有多餘的內容"));
            return n;
        }

        [ThreadStatic] static int depth;

        // 太多層會讓程式直接當掉（StackOverflow 接不住），先擋下來
        static JNode Val(string s, ref int i)
        {
            if (++depth > 400) throw new FormatException(L.T("巢狀太多層"));
            var n = Val2(s, ref i);
            depth--;
            return n;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static char Peek(string s, int i)
        {
            if (i >= s.Length) throw new FormatException(L.T("檔案不完整"));
            return s[i];
        }

        static JNode Val2(string s, ref int i)
        {
            Ws(s, ref i);
            char c = Peek(s, i);
            if (c == '{')
            {
                i++;
                var o = new JNode { Kind = 'o', Props = new List<KeyValuePair<string, JNode>>() };
                Ws(s, ref i);
                if (Peek(s, i) == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i);
                    string k = Str(s, ref i);
                    Ws(s, ref i);
                    if (Peek(s, i) != ':') throw new FormatException(L.T("少了冒號"));
                    i++;
                    o.Props.Add(new KeyValuePair<string, JNode>(k, Val(s, ref i)));
                    Ws(s, ref i);
                    char d = Peek(s, i++);
                    if (d == ',') continue;
                    if (d == '}') return o;
                    throw new FormatException(L.T("物件格式錯誤"));
                }
            }
            if (c == '[')
            {
                i++;
                var a = new JNode { Kind = 'a', Items = new List<JNode>() };
                Ws(s, ref i);
                if (Peek(s, i) == ']') { i++; return a; }
                while (true)
                {
                    a.Items.Add(Val(s, ref i));
                    Ws(s, ref i);
                    char d = Peek(s, i++);
                    if (d == ',') continue;
                    if (d == ']') return a;
                    throw new FormatException(L.T("清單格式錯誤"));
                }
            }
            if (c == '"') return new JNode { Kind = 's', Str = Str(s, ref i) };
            if (Lit(s, ref i, "true")) return new JNode { Kind = 'b', Bool = true };
            if (Lit(s, ref i, "false")) return new JNode { Kind = 'b', Bool = false };
            if (Lit(s, ref i, "null")) return new JNode { Kind = 'z' };
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            string raw = s.Substring(st, i - st);
            double dv;
            if (raw.Length == 0 || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dv))
                throw new FormatException(L.F("看不懂的值（位置 {0}）", st));
            return new JNode { Kind = 'n', Num = raw };
        }

        static bool Lit(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) == 0) { i += word.Length; return true; }
            return false;
        }

        static string Str(string s, ref int i)
        {
            if (Peek(s, i) != '"') throw new FormatException(L.T("應該是文字"));
            i++;
            var sb = new StringBuilder();
            while (true)
            {
                char c = Peek(s, i++);
                if (c == '"') break;
                if (c != '\\') { sb.Append(c); continue; }
                char e = Peek(s, i++);
                switch (e)
                {
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException(L.T("檔案不完整"));
                        sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16));
                        i += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
            return sb.ToString();
        }

        public static string Write(JNode n)
        {
            var sb = new StringBuilder();
            W(n, sb);
            return sb.ToString();
        }

        static void W(JNode n, StringBuilder sb)
        {
            switch (n.Kind)
            {
                case 'o':
                    sb.Append('{');
                    for (int i = 0; i < n.Props.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        Quote(n.Props[i].Key, sb);
                        sb.Append(':');
                        W(n.Props[i].Value, sb);
                    }
                    sb.Append('}');
                    break;
                case 'a':
                    sb.Append('[');
                    for (int i = 0; i < n.Items.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        W(n.Items[i], sb);
                    }
                    sb.Append(']');
                    break;
                case 's': Quote(n.Str, sb); break;
                case 'n': sb.Append(n.Num); break;
                case 'b': sb.Append(n.Bool ? "true" : "false"); break;
                default: sb.Append("null"); break;
            }
        }

        public static void Quote(string s, StringBuilder sb)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '/') sb.Append("\\/"); // 遊戲內建的 json 也是這樣寫
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }

        static readonly Regex reNum = new Regex(@"^(-?)(\d*)(?:\.(\d*))?([eE][+-]?\d+)?$");

        // 使用者打的數字 → 合法的 JSON 寫法。「.5」「5.」「+5」幫忙修正；「NaN」「Infinity」這種會弄壞存檔的一律不收（回傳 null）。
        public static string FixNumber(string t)
        {
            t = (t ?? "").Trim().Normalize(NormalizationForm.FormKC);
            if (t.StartsWith("+")) t = t.Substring(1);
            var m = reNum.Match(t);
            if (!m.Success || m.Groups[2].Value + m.Groups[3].Value == "") return null;
            string whole = m.Groups[2].Value.TrimStart('0');
            string r = m.Groups[1].Value + (whole == "" ? "0" : whole) + (m.Groups[3].Value != "" ? "." + m.Groups[3].Value : "") + m.Groups[4].Value;
            double d;
            return double.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsInfinity(d) ? r : null;
        }

        public static string Short(JNode n)
        {
            if (n.Kind == 'a' && n.Items.Count == 0) return L.T("（空清單）");
            if (n.Kind == 'o' && n.Props.Count == 0) return L.T("（空）");
            string s = Write(n);
            return s.Length > 120 ? s.Substring(0, 117) + "…" : s;
        }
    }

    // 一個存檔檔案：讀取、儲存、備份、還原（沒有介面，方便測試）
    public class SaveFile
    {
        public readonly string File, BackupDir;
        public JNode Root;
        public string[] Keys;       // 存檔只是一串數字時，每一格的代號（Guide.ListKeys）
        string[] parts;             // 那一串數字原本的樣子，存檔時只換有改的那幾格
        byte[] loaded;
        const int Keep = 20;

        public SaveFile(string file, string backupDir) { File = file; BackupDir = backupDir; }

        public void Load()
        {
            Root = null;
            parts = null;
            loaded = System.IO.File.ReadAllBytes(File);
            string text;
            // 嚴格解碼：有不是 UTF-8 的內容就不給編輯，不然存回去會把那些字變成亂碼
            try { text = new UTF8Encoding(false, true).GetString(loaded); }
            catch (ArgumentException) { throw new FormatException(L.T("裡面有不是文字的資料")); }
            if (Keys != null && ReadList(text)) return;
            var r = Json.Parse(text);
            if (!r.IsContainer) throw new FormatException(L.T("裡面沒有設定項目"));
            Root = r;
        }

        // 「1,\r\n0,\r\n33」：格數和內容完全對得上才認，免得把別的東西當成設定
        bool ReadList(string text)
        {
            var p = text.Split(',');
            if (p.Length != Keys.Length || p.Any(x => !Regex.IsMatch(x, @"^\s*-?\d+(\.\d+)?\s*$"))) return false;
            parts = p;
            Root = new JNode { Kind = 'o', Props = p.Select((x, i) => new KeyValuePair<string, JNode>(Keys[i], new JNode { Kind = 'n', Num = x.Trim() })).ToList() };
            return true;
        }

        public string Text()
        {
            if (parts == null) return Json.Write(Root);
            return string.Join(",", parts.Select((x, i) => { string old = x.Trim(); return x.Replace(old, Root.Props[i].Value.Num); }).ToArray());
        }

        // 打開視窗之後，檔案有沒有被別人（通常是遊戲）改過
        public bool ChangedOutside() { return !System.IO.File.ReadAllBytes(File).SequenceEqual(loaded); }

        public void Save()
        {
            if (ChangedOutside()) throw new InvalidOperationException(L.T("存檔在打開之後被改過了"));
            Backup();
            string text = Text();
            Store.WriteAtomic(File, text, null);
            loaded = System.IO.File.ReadAllBytes(File);
            if (parts != null) parts = text.Split(',');
        }

        string Prefix { get { return Path.GetFileName(File) + "."; } }

        public List<string> Backups()
        {
            if (!Directory.Exists(BackupDir)) return new List<string>();
            return Directory.GetFiles(BackupDir, Prefix + "*").OrderByDescending(f => f, StringComparer.Ordinal).ToList();
        }

        void Backup()
        {
            Directory.CreateDirectory(BackupDir);
            // 時間到毫秒，同一秒存兩次也不會互相蓋掉
            string b = Path.Combine(BackupDir, Prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture));
            System.IO.File.Copy(File, b, true);
            System.IO.File.SetAttributes(b, FileAttributes.Normal); // 存檔是唯讀的話，備份不要跟著唯讀，不然以後清不掉
            foreach (var old in Backups().Skip(Keep)) try { System.IO.File.Delete(old); } catch { }
        }

        // 還原前先把現在的樣子也備份起來，這樣還原錯了還能再換回來
        public void Restore(string backup)
        {
            byte[] data = System.IO.File.ReadAllBytes(backup);
            Backup();
            Store.WriteAtomic(File, data, null);
        }

        public static string When(string backup)
        {
            DateTime t;
            string s = backup.Substring(backup.LastIndexOf('.') + 1);
            if (s.Length >= 15 && DateTime.TryParseExact(s.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture);
            return s;
        }
    }

    public class ConfigForm : Form
    {
        readonly Store st;
        readonly Mod mod;
        readonly string dataDir;
        readonly float S;
        readonly Font fN, fB;

        FlatButton bSlot;
        SearchBox find;
        TreeView tv;
        DataGridView grid;
        Label lblState;
        FlatButton bSave, bRestore, bAdv;
        SplitContainer split;
        Label tip;
        HintList list;
        Guide guide;
        public Mod Via;             // 從漢化模組打開的：它自己沒有設定，改的是這個模組
        bool advanced, reading;
        int readId;

        List<string> files;
        SaveFile save;
        bool dirty, loading;
        readonly Timer typing = new Timer { Interval = 250 }; // 進階的項目可能有幾千列，打字停一下再找
        // 改過的項目 → 打開視窗時的值
        readonly Dictionary<JNode, string> changed = new Dictionary<JNode, string>();

        class Leaf
        {
            public JNode Node;
            public string Key, Path, Full;
        }

        int Px(double v) { return (int)Math.Round(v * S); }

        public ConfigForm(Store store, Mod m, string dir, Font normal, Font bold, float scale)
        {
            st = store; mod = m; dataDir = dir; fN = normal; fB = bold; S = scale;
            Text = L.F("模組設定 — {0}", st.DisplayName(m));
            Font = fN;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(Px(1000), Px(700));
            MinimumSize = new Size(Px(720), Px(450));
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(Px(10), Px(10), Px(10), Px(2)) };
            bSlot = Btn("", ShowSlots);
            bSlot.Drop = bSlot.Fill = true;
            bSlot.Width = Px(330);
            find = new SearchBox(L.T("搜尋設定名稱或內容…"), fN, Px(250), Px(6)) { Margin = new Padding(Px(8), Px(4), Px(8), Px(3)) };
            top.Controls.AddRange(new Control[] { bSlot, find, bAdv = Btn(L.T("進階"), () => SetMode(!advanced)), Btn(L.T("開啟存檔資料夾"), () => { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + dataDir + "\""); } catch { } }) });

            bAdv.Look = Look.Chip;
            tip = new Label { Dock = DockStyle.Top, AutoSize = false, Height = Px(48), UseMnemonic = false, Padding = new Padding(Px(12), Px(4), Px(12), 0) };

            split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = Px(8), TabStop = false };
            split.Panel1.Padding = new Padding(Px(10), 0, 0, 0);
            split.Panel2.Padding = new Padding(0, 0, Px(10), 0);
            tv = new TreeView { Dock = DockStyle.Fill, HideSelection = false, Font = fN, ItemHeight = Px(27), BorderStyle = BorderStyle.None, ShowLines = false, FullRowSelect = true };
            split.Panel1.Controls.Add(tv);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
                BorderStyle = BorderStyle.None, Font = fN, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, EditMode = DataGridViewEditMode.EditOnEnter,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            };
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(grid, true, null);
            grid.RowTemplate.Height = Px(30);
            grid.ColumnHeadersHeight = Px(30);
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = L.T("設定名稱"), ReadOnly = true, Width = Px(320) });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "value", HeaderText = L.T("值"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "type", HeaderText = L.T("類型"), ReadOnly = true, Width = Px(70) });
            foreach (DataGridViewColumn col in grid.Columns) col.SortMode = DataGridViewColumnSortMode.NotSortable;
            split.Panel2.Controls.Add(grid);
            list = new HintList(fN, fB, S)
            {
                Dock = DockStyle.Fill,
                IsChanged = n => changed.ContainsKey(n),
                OnEdit = (h, v) => Edit(h, v),
                OnUndo = h => { string v; if (changed.TryGetValue(h.Node, out v)) Edit(h, v); },
                OnReveal = h => { find.Box.Text = h.Path.Replace(".", " › "); SetMode(true); },
                OnError = e => SetState(e, true),
                OnTyping = () => bSave.Enabled = true
            };
            split.Panel2.Controls.Add(list);

            var bot = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 4, Padding = new Padding(Px(12), Px(8), Px(10), Px(10)) };
            bot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) bot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblState = new Label { Dock = DockStyle.Fill, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
            bRestore = Btn(L.T("還原備份"), ShowBackups);
            bRestore.Drop = true;
            bSave = Btn(L.T("儲存"), () => Commit());
            bSave.Look = Look.Primary;
            var bClose = Btn(L.En ? "Close" : L.T("關閉"), Close);
            bClose.CausesValidation = bRestore.CausesValidation = false;
            bot.Controls.Add(lblState, 0, 0);
            bot.Controls.Add(bRestore, 1, 0);
            bot.Controls.Add(bClose, 2, 0);
            bot.Controls.Add(bSave, 3, 0);

            Controls.Add(split);
            Controls.Add(tip);
            Controls.Add(top);
            Controls.Add(bot);
            Theme.Apply(this);
            grid.Columns["type"].DefaultCellStyle.ForeColor = Theme.Sub;

            Load += (s, e) => split.SplitterDistance = Px(230);
            typing.Tick += (s, e) => Fill();
            find.Box.TextChanged += (s, e) => { typing.Stop(); if (advanced) typing.Start(); else Fill(); };
            FormClosed += (s, e) => typing.Dispose();
            tv.AfterSelect += (s, e) => { if (!loading) Fill(); };
            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                else if (grid.IsCurrentCellDirty) bSave.Enabled = true; // 還在打字時就要能按「儲存」
            };
            ClientSizeChanged += (s, e) => FitTip();
            grid.CellValidating += OnCellValidating;
            grid.CellValueChanged += OnCellValueChanged;
            grid.DataError += (s, e) => { e.ThrowException = false; };
            FormClosing += (s, e) =>
            {
                // 正在編輯的格子填了不合法的數字時，也要關得掉視窗
                e.Cancel = false;
                if (!EndCell()) grid.CancelEdit();
                if (!list.EndEdit()) list.CancelEdit();
                e.Cancel = !CanLeave(L.T("儲存並關閉"), L.T("放棄並關閉"));
            };
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.S) { Commit(); e.Handled = e.SuppressKeyPress = true; } };

            files = Directory.GetFiles(dataDir, "save*.dat").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            SetMode(false);
            LoadFile(files.OrderByDescending(f => File.GetLastWriteTime(f)).First());
        }

        protected override void OnLoad(EventArgs e)
        {
            Dlg.Fit(this, Dlg.Area(Owner ?? (Control)this)); // 要在置中之前先縮好
            base.OnLoad(e);
        }

        // 還有沒存的修改時先問。回傳 false 代表留在這裡
        bool CanLeave(string saveText, string dropText)
        {
            if (!dirty) return true;
            if (st.GameRunning()) return Dlg.Careful(this, L.T("有改過的設定還沒儲存，但遊戲正開著，現在不能存。\n想留著的話按「取消」，把遊戲關掉再儲存。"), dropText, L.T("取消")) == 0;
            int a = Dlg.Choose(this, L.T("有改過的設定還沒儲存。"), saveText, L.T("不儲存"), L.T("取消"));
            return a == 1 || a == 0 && Commit();
        }

        // ---------- 一般 / 進階 ----------

        void SetMode(bool adv)
        {
            if (!list.EndEdit()) list.CancelEdit();
            if (!EndCell()) grid.CancelEdit();
            advanced = adv;
            bAdv.On = adv;
            grid.Visible = adv;
            list.Visible = !adv;
            tip.ForeColor = adv ? Theme.Warn : Theme.Sub;
            string from = adv ? "" : Credit();
            tip.Text = adv
                ? L.T("這裡是模組存檔的全部內容，名稱是作者寫程式用的代號，裡面也混著遊戲進度，看不懂的值不要亂改。\n每次儲存前都會自動備份，可以用「還原備份」換回來。")
                : L.F("這裡只列出找得到說明的設定，其他的請在遊戲裡調整。要先關掉遊戲才能儲存，改錯了可以用「還原備份」換回來。{0}", from == "" ? "" : "\n" + from);
            FitTip();
            if (save != null) { BuildTree(); Fill(); }
        }

        // 說明要幾行就給幾行的高度（英文比較長，視窗窄的時候也會多一行）
        void FitTip()
        {
            int w = Math.Max(Px(200), ClientSize.Width - tip.Padding.Horizontal);
            int h = TextRenderer.MeasureText(tip.Text, tip.Font, new Size(w, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
            tip.Height = tip.Padding.Top + h + Px(6);
        }

        // 說明中文名稱從哪來、是從哪個模組打開的
        string Credit()
        {
            var l = new List<string>();
            if (Via != null) l.Add(L.F("「{0}」改的就是這個模組的設定，所以直接打開這裡。", st.DisplayName(Via)));
            int own = guide == null || L.En ? 0 : guide.Items.Count(h => h.Own);
            if (own > 0) l.Add(L.F("{0}中文名稱是模組作者寫的。", own == guide.Items.Count ? "" : L.F("有 {0} 項的", own)));
            if (guide != null) foreach (var c in guide.Credits()) l.Add(L.F("有 {0} 項的中文名稱來自「{1}」。", c.Value, c.Key));
            return string.Join(L.T("　"), l.ToArray());
        }

        void Fill() { typing.Stop(); if (advanced) FillGrid(); else FillList(); }

        void BuildTree()
        {
            loading = true;
            tv.BeginUpdate();
            tv.Nodes.Clear();
            bool side = true;
            if (save.Root != null && advanced)
            {
                var n = new TreeNode(L.T("（全部）")) { Tag = save.Root };
                AddChildren(n, save.Root);
                tv.Nodes.Add(n);
                n.Expand();
                foreach (TreeNode c in n.Nodes) if (c.Nodes.Count <= 12) c.Expand();
                tv.SelectedNode = n;
            }
            else if (guide != null)
            {
                var groups = guide.Items.Select(h => h.Group).Distinct().ToList();
                tv.Nodes.Add(L.T("（全部）"));
                foreach (var g in groups) tv.Nodes.Add(new TreeNode(HintList.GroupName(g)) { Tag = g });
                tv.SelectedNode = tv.Nodes[0];
                side = groups.Count > 1;
            }
            else side = false;
            tv.EndUpdate();
            split.Panel1Collapsed = !side;
            split.Panel2.Padding = new Padding(side ? 0 : Px(10), 0, Px(10), 0);
            loading = false;
        }

        void FillList()
        {
            var all = guide == null ? new List<Hint>() : guide.Items;
            string q = find.Box.Text.Trim();
            string g = tv.SelectedNode == null ? null : tv.SelectedNode.Tag as string;
            IEnumerable<Hint> l = all;
            if (q != "") l = all.Where(h => (h.Label + "\n" + h.Help + "\n" + h.Group + "\n" + h.Path + "\n" + HintList.ShownValue(h)).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
            else if (g != null) l = all.Where(h => h.Group == g);
            list.Empty = reading ? L.T("正在讀這個模組的選單…") : save.Root == null ? L.F("這個存檔不是一般的設定格式，管理器讀不懂。\n\n{0}", WhereInGame())
                : all.Count > 0 ? L.F("沒有符合「{0}」的設定。", q)
                : L.F("這個模組沒有附管理器讀得懂的設定說明，所以沒辦法在這裡改。\n\n{0}\n\n真的需要的話，按上面的「進階」可以看存檔的原始內容。", WhereInGame());
            list.Show(l, q != "" || g == null && all.Select(h => h.Group).Distinct().Count() > 1);
        }

        string WhereInGame()
        {
            var w = new List<string>();
            if (guide != null && guide.HasMcm) w.Add(L.T("・Mod Config Menu：預設按 L 或 F10"));
            if (guide != null && guide.HasDss) w.Add(L.T("・捲軸選單（Dead Sea Scrolls）：預設按 C 或 F1"));
            if (guide != null && guide.HasImGui) w.Add(L.T("・懺悔龍選單：按 ~ 鍵（數字 1 左邊），在最上面那一排找模組的名字"));
            return w.Count == 0 ? L.T("請進遊戲看看模組有沒有自己的設定選單；很多模組本來就沒有設定。") : L.F("請在遊戲裡調整：\n{0}", string.Join("\n", w.ToArray()));
        }

        // 讀模組的程式碼要一點時間（大的模組約 2 秒），放到背景做
        async void ReadGuide()
        {
            int id = ++readId;
            var root = save.Root;
            var all = st.Mods.ToList();
            guide = null;
            reading = true;
            Guide g = null;
            try { g = await System.Threading.Tasks.Task.Run(() => Guide.Read(mod.Dir, mod.Folder, root ?? new JNode { Kind = 'o', Props = new List<KeyValuePair<string, JNode>>() }, root == null ? null : Companions.HelpersOf(mod, all))); }
            catch { } // 讀不懂就當作沒有說明，還是可以用進階
            if (id != readId || IsDisposed) return;
            guide = g;
            reading = false;
            if (!advanced) SetMode(false); // 順便更新上面的說明
            if (!dirty && g != null && g.Items.Count == 0 && !advanced) SetState("", false);
        }

        static string ValueOf(JNode n) { return n.Kind == 'b' ? (n.Bool ? "true" : "false") : n.Kind == 'n' ? n.Num : n.Str; }

        void Edit(Hint h, string v)
        {
            var n = h.Node;
            string old = ValueOf(n);
            if (v == old) return;
            if (n.Kind == 'b') n.Bool = v == "true";
            else if (n.Kind == 'n') { v = Json.FixNumber(v); if (v == null) return; n.Num = v; }
            else n.Str = v;
            Touch(n, old);
            list.Invalidate();
        }

        // 記下改過的項目；改回原本的值就不算改過
        void Touch(JNode n, string old)
        {
            if (!changed.ContainsKey(n)) changed[n] = old;
            if (changed[n] == ValueOf(n)) changed.Remove(n);
            dirty = changed.Count > 0;
            UpdateButtons();
            SetState(dirty ? L.F("改了 {0} 項，還沒儲存。", changed.Count) : L.T("沒有變更。"), false);
        }

        FlatButton Btn(string text, Action act)
        {
            var b = Dlg.Button(text);
            b.Click += (s, e) => act();
            return b;
        }

        static string SlotName(string f)
        {
            return L.F("存檔 {0}　最後修改 {1}", Path.GetFileNameWithoutExtension(f).Substring(4), File.GetLastWriteTime(f).ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture));
        }

        void Drop(Control under, IEnumerable<ToolStripItem> items)
        {
            var m = new ContextMenuStrip { Font = fN };
            m.Items.AddRange(items.ToArray());
            m.Closed += (s, e) => BeginInvoke((Action)m.Dispose);
            m.Show(under, new Point(0, under.Height + Px(2)));
        }

        void ShowSlots()
        {
            Drop(bSlot, files.Select(f => new ToolStripMenuItem(SlotName(f), null, (s, e) => SwitchSlot(f)) { Checked = f == save.File }));
        }

        void SwitchSlot(string f)
        {
            if (f == save.File) return;
            if (!EndCell() || !list.EndEdit()) return; // 還在編輯的那一格也算
            if (CanLeave(L.T("儲存並切換"), L.T("放棄並切換"))) LoadFile(f);
        }

        void ShowBackups()
        {
            Drop(bRestore, save.Backups().Select(b => new ToolStripMenuItem(SaveFile.When(b), null, (s, e) => RestoreBackup(b))));
        }

        void LoadFile(string file)
        {
            save = new SaveFile(file, Path.Combine(st.ToolDir, "backups", Path.GetFileName(dataDir))) { Keys = Guide.ListKeys(mod.Folder) };
            dirty = false;
            changed.Clear();
            loading = true;
            tv.Nodes.Clear();
            grid.Rows.Clear();
            list.CancelEdit();
            bSlot.Text = SlotName(file);
            try
            {
                save.Load();
                SetState(st.GameRunning() ? L.T("遊戲正在開著：可以看，但要關掉遊戲才能儲存。") : L.T("改完按「儲存」（Ctrl+S），下次開遊戲生效。"), false);
            }
            catch (FormatException ex) { SetState(L.F("這個存檔不是一般的設定格式（{0}），沒辦法在這裡編輯。", ex.Message), true); }
            catch (Exception ex) { SetState(L.F("讀不到存檔：{0}", ex.Message), true); }
            loading = false;
            ReadGuide();
            BuildTree();
            Fill();
            UpdateButtons();
        }

        static IEnumerable<KeyValuePair<string, JNode>> Children(JNode n)
        {
            if (n.Kind == 'o') return n.Props;
            if (n.Kind == 'a') return n.Items.Select((x, i) => new KeyValuePair<string, JNode>("[" + (i + 1) + "]", x));
            return Enumerable.Empty<KeyValuePair<string, JNode>>();
        }

        // 只有「裡面還有東西」的物件/清單才變成左邊的分類；單純的數字清單當成一個值
        static bool IsGroup(JNode n)
        {
            return n.IsContainer && Children(n).Any(c => c.Value.IsContainer || n.Kind == 'o');
        }

        void AddChildren(TreeNode tn, JNode n)
        {
            foreach (var c in Children(n))
            {
                if (!IsGroup(c.Value)) continue;
                var child = new TreeNode(c.Key) { Tag = c.Value };
                AddChildren(child, c.Value);
                tn.Nodes.Add(child);
            }
        }

        void CollectLeaves(JNode n, string path, List<Leaf> into, bool recursive)
        {
            foreach (var c in Children(n))
            {
                string p = path == "" ? c.Key : path + " › " + c.Key;
                if (IsGroup(c.Value)) { if (recursive) CollectLeaves(c.Value, p, into, true); }
                else into.Add(new Leaf { Node = c.Value, Key = c.Key, Path = p });
            }
        }

        string PathOf(TreeNode tn)
        {
            var parts = new List<string>();
            for (var t = tn; t != null && t.Parent != null; t = t.Parent) parts.Insert(0, t.Text);
            return string.Join(" › ", parts);
        }

        void FillGrid()
        {
            loading = true;
            grid.Rows.Clear();
            if (save.Root == null) { loading = false; return; }
            var leaves = new List<Leaf>();
            string q = find.Box.Text.Trim();
            if (q.Length > 0)
            {
                CollectLeaves(save.Root, "", leaves, true);
                leaves = leaves.Where(l => l.Path.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (l.Node.Kind == 's' && l.Node.Str.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            }
            else
            {
                // 選到的分類底下所有設定都列出來，名稱前面帶上子分類
                var tn = tv.SelectedNode;
                if (tn == null) { loading = false; return; }
                CollectLeaves((JNode)tn.Tag, "", leaves, true);
                string basePath = PathOf(tn);
                foreach (var l in leaves) l.Full = basePath == "" ? l.Path : basePath + " › " + l.Path;
            }
            // 先全部做好再一次放進表格，比一列一列加快很多
            var rows = new List<DataGridViewRow>();
            foreach (var l in leaves)
            {
                var row = (DataGridViewRow)grid.RowTemplate.Clone();
                row.CreateCells(grid);
                rows.Add(row);
                row.Tag = l;
                row.Cells[0].Value = l.Path;
                row.Cells[0].ToolTipText = l.Full ?? l.Path;
                var n = l.Node;
                if (n.Kind == 'b')
                {
                    row.Cells[1] = new DataGridViewCheckBoxCell { Value = n.Bool };
                    row.Cells[2].Value = L.T("開關");
                }
                else if (n.Kind == 'n') { row.Cells[1].Value = n.Num; row.Cells[2].Value = L.T("數字"); }
                else if (n.Kind == 's') { row.Cells[1].Value = n.Str; row.Cells[2].Value = L.T("文字"); }
                else
                {
                    row.Cells[1].Value = n.Kind == 'z' ? L.T("（空值）") : Json.Short(n);
                    row.Cells[1].ReadOnly = true;
                    row.Cells[1].Style.ForeColor = Theme.Sub;
                    row.Cells[2].Value = n.Kind == 'z' ? L.T("空值") : L.T("清單");
                }
                if (changed.ContainsKey(n)) MarkRow(row);
            }
            grid.Rows.AddRange(rows.ToArray());
            loading = false;
        }

        void MarkRow(DataGridViewRow row)
        {
            row.DefaultCellStyle.ForeColor = Theme.Info;
            row.DefaultCellStyle.Font = fB;
        }

        void OnCellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (loading || e.ColumnIndex != 1) return;
            var row = grid.Rows[e.RowIndex];
            var l = row.Tag as Leaf;
            if (l == null || l.Node.Kind != 'n' || !grid.IsCurrentCellDirty) return;
            bool ok = Json.FixNumber(Convert.ToString(e.FormattedValue)) != null;
            row.Cells[1].ErrorText = ok ? "" : L.T("這裡要填數字");
            if (ok) return;
            e.Cancel = true;
            SetState(L.F("「{0}」要填數字。按 Esc 可以取消這次輸入。", l.Key), true);
        }

        void OnCellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (loading || e.RowIndex < 0 || e.ColumnIndex != 1) return;
            var row = grid.Rows[e.RowIndex];
            var l = row.Tag as Leaf;
            if (l == null) return;
            var n = l.Node;
            string old = ValueOf(n);
            object v = row.Cells[1].Value;
            if (n.Kind == 'b')
            {
                bool nb = v is bool && (bool)v;
                if (nb == n.Bool) return;
                n.Bool = nb;
            }
            else if (n.Kind == 'n')
            {
                string t = Json.FixNumber(Convert.ToString(v));
                if (t == null || t == n.Num) return;
                n.Num = t;
                if (Convert.ToString(v) != t) { loading = true; row.Cells[1].Value = t; loading = false; }
            }
            else if (n.Kind == 's')
            {
                string t = Convert.ToString(v) ?? "";
                if (t == n.Str) return;
                n.Str = t;
            }
            else return;
            Touch(n, old);
            if (changed.ContainsKey(n)) MarkRow(row);
            else { row.DefaultCellStyle.ForeColor = Color.Empty; row.DefaultCellStyle.Font = null; }
        }

        void UpdateButtons()
        {
            bSave.Enabled = dirty && save.Root != null;
            bRestore.Enabled = save.Backups().Count > 0;
            Text = L.F("{0}模組設定 — {1}", dirty ? "* " : "", st.DisplayName(mod));
        }

        void SetState(string s, bool warn)
        {
            lblState.Text = s;
            lblState.ForeColor = warn ? Theme.Bad : Theme.Sub;
        }

        bool GameBlocks()
        {
            if (!st.GameRunning()) return false;
            Dlg.Tell(this, L.T("遊戲正在開著。\n遊戲開著時改存檔會被遊戲蓋回去，請先把遊戲整個關掉再按一次。"));
            return true;
        }

        // 把表格裡正在打的那一格收進來。數字不合法的話留在那一格，並說明原因
        bool EndCell()
        {
            var c = grid.CurrentCell;
            var l = c == null ? null : c.OwningRow.Tag as Leaf;
            if (l != null && l.Node.Kind == 'n' && grid.IsCurrentCellDirty && Json.FixNumber(Convert.ToString(c.EditedFormattedValue)) == null)
            {
                SetState(L.F("「{0}」要填數字。按 Esc 可以取消這次輸入。", l.Key), true);
                return false;
            }
            return grid.EndEdit();
        }

        // 回傳 true 代表真的存好了
        bool Commit()
        {
            // 先把還在編輯的那一格收進來，再看有沒有東西要存
            if (!EndCell() || !list.EndEdit() || !dirty || save.Root == null || GameBlocks()) return false;
            try
            {
                if (save.ChangedOutside())
                {
                    if (Dlg.Confirm(this, L.T("這個存檔在你打開視窗之後被改過了（通常是中途玩過遊戲）。\n直接儲存會把新的遊戲進度蓋掉，所以要先重新讀取，再改一次。"), L.T("重新讀取"))) LoadFile(save.File);
                    return false;
                }
                save.Save();
                dirty = false;
                changed.Clear();
                bSlot.Text = SlotName(save.File);
                list.Invalidate();
                // 只清掉「改過」的標記，不重建表格，才不會跳回最上面
                foreach (DataGridViewRow row in grid.Rows) { row.DefaultCellStyle.ForeColor = Color.Empty; row.DefaultCellStyle.Font = null; }
                UpdateButtons();
                SetState(L.T("已儲存，下次開遊戲生效。原本的內容已經備份，可以用「還原備份」換回來。"), false);
                return true;
            }
            catch (Exception ex) { Dlg.Tell(this, L.F("儲存失敗：{0}", Store.Why(ex))); return false; }
        }

        void RestoreBackup(string b)
        {
            string when = SaveFile.When(b);
            if (!Dlg.Confirm(this, L.F("要把這個存檔還原成 {0} 的樣子嗎？\n現在的內容會先備份起來，還原錯了可以再換回來。{1}", when, dirty ? L.T("\n（還沒儲存的修改會被放棄）") : ""), L.T("還原")) || GameBlocks()) return;
            try
            {
                save.Restore(b);
                LoadFile(save.File);
                SetState(L.F("已還原成 {0} 的內容。", when), false);
            }
            catch (Exception ex) { Dlg.Tell(this, L.F("還原失敗：{0}", Store.Why(ex))); }
        }
    }
}
