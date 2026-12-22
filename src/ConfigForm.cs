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
            if (i != s.Length) throw new FormatException("後面還有多餘的內容");
            return n;
        }

        [ThreadStatic] static int depth;

        // 太多層會讓程式直接當掉（StackOverflow 接不住），先擋下來
        static JNode Val(string s, ref int i)
        {
            if (++depth > 400) throw new FormatException("巢狀太多層");
            var n = Val2(s, ref i);
            depth--;
            return n;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static char Peek(string s, int i)
        {
            if (i >= s.Length) throw new FormatException("檔案不完整");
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
                    if (Peek(s, i) != ':') throw new FormatException("少了冒號");
                    i++;
                    o.Props.Add(new KeyValuePair<string, JNode>(k, Val(s, ref i)));
                    Ws(s, ref i);
                    char d = Peek(s, i++);
                    if (d == ',') continue;
                    if (d == '}') return o;
                    throw new FormatException("物件格式錯誤");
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
                    throw new FormatException("清單格式錯誤");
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
                throw new FormatException("看不懂的值（位置 " + st + "）");
            return new JNode { Kind = 'n', Num = raw };
        }

        static bool Lit(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) == 0) { i += word.Length; return true; }
            return false;
        }

        static string Str(string s, ref int i)
        {
            if (Peek(s, i) != '"') throw new FormatException("應該是文字");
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
                        if (i + 4 > s.Length) throw new FormatException("檔案不完整");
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
            if (n.Kind == 'a' && n.Items.Count == 0) return "（空清單）";
            if (n.Kind == 'o' && n.Props.Count == 0) return "（空）";
            string s = Write(n);
            return s.Length > 120 ? s.Substring(0, 117) + "…" : s;
        }
    }

    // 一個存檔檔案：讀取、儲存、備份、還原（沒有介面，方便測試）
    public class SaveFile
    {
        public readonly string File, BackupDir;
        public JNode Root;
        byte[] loaded;
        const int Keep = 20;

        public SaveFile(string file, string backupDir) { File = file; BackupDir = backupDir; }

        public void Load()
        {
            Root = null;
            loaded = System.IO.File.ReadAllBytes(File);
            string text;
            // 嚴格解碼：有不是 UTF-8 的內容就不給編輯，不然存回去會把那些字變成亂碼
            try { text = new UTF8Encoding(false, true).GetString(loaded); }
            catch (ArgumentException) { throw new FormatException("裡面有不是文字的資料"); }
            var r = Json.Parse(text);
            if (!r.IsContainer) throw new FormatException("裡面沒有設定項目");
            Root = r;
        }

        // 打開視窗之後，檔案有沒有被別人（通常是遊戲）改過
        public bool ChangedOutside() { return !System.IO.File.ReadAllBytes(File).SequenceEqual(loaded); }

        public void Save()
        {
            if (ChangedOutside()) throw new InvalidOperationException("存檔在打開之後被改過了");
            Backup();
            Store.WriteAtomic(File, Json.Write(Root), null);
            loaded = System.IO.File.ReadAllBytes(File);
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
            System.IO.File.Copy(File, Path.Combine(BackupDir, Prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")), true);
            foreach (var old in Backups().Skip(Keep)) try { System.IO.File.Delete(old); } catch { }
        }

        // 還原前先把現在的樣子也備份起來，這樣還原錯了還能再換回來
        public void Restore(string backup)
        {
            byte[] data = System.IO.File.ReadAllBytes(backup);
            Backup();
            string tmp = File + ".tmp";
            System.IO.File.WriteAllBytes(tmp, data);
            System.IO.File.Replace(tmp, File, null, true);
        }

        public static string When(string backup)
        {
            DateTime t;
            string s = backup.Substring(backup.LastIndexOf('.') + 1);
            if (s.Length >= 15 && DateTime.TryParseExact(s.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t.ToString("yyyy/MM/dd HH:mm:ss");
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
        FlatButton bSave, bRestore;

        List<string> files;
        SaveFile save;
        bool dirty, loading;
        readonly HashSet<JNode> changed = new HashSet<JNode>();

        class Leaf
        {
            public JNode Node;
            public string Key, Path, Full;
        }

        int Px(double v) { return (int)Math.Round(v * S); }

        public ConfigForm(Store store, Mod m, string dir, Font normal, Font bold, float scale)
        {
            st = store; mod = m; dataDir = dir; fN = normal; fB = bold; S = scale;
            Text = "模組設定 — " + st.DisplayName(m);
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
            find = new SearchBox("搜尋設定名稱或內容…", fN, Px(250), Px(6)) { Margin = new Padding(Px(8), Px(4), Px(8), Px(3)) };
            top.Controls.AddRange(new Control[] { bSlot, find, Btn("開啟存檔資料夾", () => { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + dataDir + "\""); } catch { } }) });

            var tip = new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = Px(48), ForeColor = Theme.Warn, UseMnemonic = false,
                Padding = new Padding(Px(12), Px(4), Px(12), 0),
                Text = "這裡改的是模組的存檔（存檔 1～3 對應遊戲的三個存檔欄位），要先關掉遊戲才能儲存。\n裡面也可能混著遊戲進度，看不懂的值不要亂改。每次儲存前都會自動備份，可以用「還原備份」換回來。"
            };

            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = Px(8), TabStop = false };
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
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "設定名稱", ReadOnly = true, Width = Px(320) });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "value", HeaderText = "值", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "type", HeaderText = "類型", ReadOnly = true, Width = Px(70) });
            foreach (DataGridViewColumn col in grid.Columns) col.SortMode = DataGridViewColumnSortMode.NotSortable;
            split.Panel2.Controls.Add(grid);

            var bot = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 4, Padding = new Padding(Px(12), Px(8), Px(10), Px(10)) };
            bot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) bot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblState = new Label { Dock = DockStyle.Fill, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
            bRestore = Btn("還原備份", ShowBackups);
            bRestore.Drop = true;
            bSave = Btn("儲存", () => Commit());
            bSave.Look = Look.Primary;
            var bClose = Btn("關閉", Close);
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
            find.Box.TextChanged += (s, e) => FillGrid();
            tv.AfterSelect += (s, e) => { if (!loading) FillGrid(); };
            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                else if (grid.IsCurrentCellDirty) bSave.Enabled = true; // 還在打字時就要能按「儲存」
            };
            grid.CellValidating += OnCellValidating;
            grid.CellValueChanged += OnCellValueChanged;
            grid.DataError += (s, e) => { e.ThrowException = false; };
            FormClosing += (s, e) =>
            {
                // 正在編輯的格子填了不合法的數字時，也要關得掉視窗
                bool typing = grid.IsCurrentCellDirty;
                e.Cancel = false;
                if (typing && !grid.EndEdit()) grid.CancelEdit();
                if (dirty && !Dlg.Confirm(this, "有改過的設定還沒儲存，要直接關閉嗎？", "放棄並關閉")) e.Cancel = true;
            };
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.S) { Commit(); e.Handled = e.SuppressKeyPress = true; } };

            files = Directory.GetFiles(dataDir, "save*.dat").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            LoadFile(files.OrderByDescending(f => File.GetLastWriteTime(f)).First());
        }

        FlatButton Btn(string text, Action act)
        {
            var b = Dlg.Button(text);
            b.Click += (s, e) => act();
            return b;
        }

        static string SlotName(string f)
        {
            return "存檔 " + Path.GetFileNameWithoutExtension(f).Substring(4) + "　最後修改 " + File.GetLastWriteTime(f).ToString("yyyy/MM/dd HH:mm");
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
            Drop(bSlot, files.Select(f => new ToolStripMenuItem(SlotName(f), null, (s, e) =>
            {
                if (f == save.File || dirty && !Dlg.Confirm(this, "有改過的設定還沒儲存，切換存檔會放棄它們。", "放棄並切換")) return;
                LoadFile(f);
            }) { Checked = f == save.File }));
        }

        void ShowBackups()
        {
            Drop(bRestore, save.Backups().Select(b => new ToolStripMenuItem(SaveFile.When(b), null, (s, e) => RestoreBackup(b))));
        }

        void LoadFile(string file)
        {
            save = new SaveFile(file, Path.Combine(st.ToolDir, "backups", Path.GetFileName(dataDir)));
            dirty = false;
            changed.Clear();
            loading = true;
            tv.Nodes.Clear();
            grid.Rows.Clear();
            bSlot.Text = SlotName(file);
            try
            {
                save.Load();
                var n = new TreeNode("（全部）") { Tag = save.Root };
                AddChildren(n, save.Root);
                tv.Nodes.Add(n);
                n.Expand();
                foreach (TreeNode c in n.Nodes) if (c.Nodes.Count <= 12) c.Expand();
                tv.SelectedNode = n;
                SetState(Store.GameRunning() ? "遊戲正在開著：可以看，但要關掉遊戲才能儲存。" : "改完按「儲存」（Ctrl+S），下次開遊戲生效。", false);
            }
            catch (FormatException ex) { SetState("這個存檔不是一般的設定格式（" + ex.Message + "），沒辦法用表格編輯。", true); }
            catch (Exception ex) { SetState("讀不到存檔：" + ex.Message, true); }
            loading = false;
            FillGrid();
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
            foreach (var l in leaves)
            {
                int r = grid.Rows.Add();
                var row = grid.Rows[r];
                row.Tag = l;
                row.Cells[0].Value = l.Path;
                row.Cells[0].ToolTipText = l.Full ?? l.Path;
                var n = l.Node;
                if (n.Kind == 'b')
                {
                    row.Cells[1] = new DataGridViewCheckBoxCell { Value = n.Bool };
                    row.Cells[2].Value = "開關";
                }
                else if (n.Kind == 'n') { row.Cells[1].Value = n.Num; row.Cells[2].Value = "數字"; }
                else if (n.Kind == 's') { row.Cells[1].Value = n.Str; row.Cells[2].Value = "文字"; }
                else
                {
                    row.Cells[1].Value = n.Kind == 'z' ? "（空值）" : Json.Short(n);
                    row.Cells[1].ReadOnly = true;
                    row.Cells[1].Style.ForeColor = Theme.Sub;
                    row.Cells[2].Value = n.Kind == 'z' ? "空值" : "清單";
                }
                if (changed.Contains(n)) MarkRow(row);
            }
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
            row.Cells[1].ErrorText = ok ? "" : "這裡要填數字";
            if (ok) return;
            e.Cancel = true;
            SetState("「" + l.Key + "」要填數字。按 Esc 可以取消這次輸入。", true);
        }

        void OnCellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (loading || e.RowIndex < 0 || e.ColumnIndex != 1) return;
            var row = grid.Rows[e.RowIndex];
            var l = row.Tag as Leaf;
            if (l == null) return;
            var n = l.Node;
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
            changed.Add(n);
            MarkRow(row);
            dirty = true;
            UpdateButtons();
            SetState("改了 " + changed.Count + " 項，還沒儲存。", false);
        }

        void UpdateButtons()
        {
            bSave.Enabled = dirty && save.Root != null;
            bRestore.Enabled = save.Backups().Count > 0;
            Text = (dirty ? "* " : "") + "模組設定 — " + st.DisplayName(mod);
        }

        void SetState(string s, bool warn)
        {
            lblState.Text = s;
            lblState.ForeColor = warn ? Theme.Bad : Theme.Sub;
        }

        bool GameBlocks()
        {
            if (!Store.GameRunning()) return false;
            Dlg.Tell(this, "遊戲正在開著。\n遊戲開著時改存檔會被遊戲蓋回去，請先把遊戲整個關掉再按一次。");
            return true;
        }

        void Commit()
        {
            // 先把還在編輯的那一格收進來，再看有沒有東西要存
            if (!grid.EndEdit() || !dirty || save.Root == null || GameBlocks()) return;
            try
            {
                if (save.ChangedOutside())
                {
                    if (Dlg.Confirm(this, "這個存檔在你打開視窗之後被改過了（通常是中途玩過遊戲）。\n直接儲存會把新的遊戲進度蓋掉，所以要先重新讀取，再改一次。", "重新讀取")) LoadFile(save.File);
                    return;
                }
                save.Save();
                dirty = false;
                changed.Clear();
                bSlot.Text = SlotName(save.File);
                // 只清掉「改過」的標記，不重建表格，才不會跳回最上面
                foreach (DataGridViewRow row in grid.Rows) { row.DefaultCellStyle.ForeColor = Color.Empty; row.DefaultCellStyle.Font = null; }
                UpdateButtons();
                SetState("已儲存，下次開遊戲生效。原本的內容已經備份，可以用「還原備份」換回來。", false);
            }
            catch (Exception ex) { Dlg.Tell(this, "儲存失敗：" + ex.Message); }
        }

        void RestoreBackup(string b)
        {
            string when = SaveFile.When(b);
            if (!Dlg.Confirm(this, "要把這個存檔還原成 " + when + " 的樣子嗎？\n現在的內容會先備份起來，還原錯了可以再換回來。" + (dirty ? "\n（還沒儲存的修改會被放棄）" : ""), "還原") || GameBlocks()) return;
            try
            {
                save.Restore(b);
                LoadFile(save.File);
                SetState("已還原成 " + when + " 的內容。", false);
            }
            catch (Exception ex) { Dlg.Tell(this, "還原失敗：" + ex.Message); }
        }
    }
}
