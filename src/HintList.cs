// 看得懂的設定清單：左邊名稱和說明，右邊是開關、選單、數字或按鍵
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace IsaacModManager
{
    public class HintList : Panel
    {
        class Row
        {
            public Hint H;          // null 代表分類標題
            public string Title, Sub;
            public int Y, Height, TitleH, SubH;
        }

        public Func<JNode, bool> IsChanged = n => false;
        public Action<Hint, string> OnEdit = (h, v) => { };   // 使用者改了值
        public Action<Hint> OnUndo = h => { }, OnReveal = h => { };
        public Action<string> OnError = s => { };
        public Action OnTyping = () => { };
        public string Empty = "";       // 沒有東西可以列的時候顯示

        readonly Font fN, fB;
        readonly float S;
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, Visible = false, TextAlign = HorizontalAlignment.Center };
        List<Row> rows = new List<Row>();
        List<Hint> items = new List<Hint>();
        bool titles;
        int laidOut = -1, hover = -1, hotPart, cur = -1;
        Hint editing, capturing;

        int Px(double v) { return (int)Math.Round(v * S); }

        public HintList(Font normal, Font bold, float scale)
        {
            fN = normal; fB = bold; S = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            AutoScroll = true;
            box.Font = fN;
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { if (EndEdit()) Focus(); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape) { CancelEdit(); Focus(); e.Handled = e.SuppressKeyPress = true; }
            };
            box.TextChanged += (s, e) => { if (editing != null) OnTyping(); };
            box.LostFocus += (s, e) => { if (editing != null && !EndEdit()) CancelEdit(); };
            Controls.Add(box);
        }

        public void Show(IEnumerable<Hint> list, bool groupTitles)
        {
            CancelEdit();
            capturing = null;
            items = list.ToList();
            titles = groupTitles;
            hover = cur = -1;
            laidOut = -1;
            AutoScrollPosition = Point.Empty;
            Arrange();
            Invalidate();
        }

        public int Count { get { return items.Count; } }

        // ---------- 排版 ----------

        const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
        int CtlW { get { return Px(210); } }
        int TextW(int w) { return Math.Max(Px(120), w - CtlW - Px(52)); }

        static string SubText(Hint h)
        {
            string s = h.Help ?? "";
            if (IsNum(h) && h.Options == null && h.Special == null && h.Min != null && h.Max != null)
                s += L.F("{0}範圍：{1} 到 {2}", s == "" ? "" : "\n", Str(h.Min.Value), Str(h.Max.Value));
            return s;
        }

        static string Str(double d) { return d.ToString("0.####", CultureInfo.InvariantCulture); }

        void Arrange()
        {
            int w = ClientSize.Width;
            if (w == laidOut || w < 10) return;
            laidOut = w;
            rows = new List<Row>();
            int y = Px(4);
            string g = null;
            foreach (var h in items)
            {
                if (titles && h.Group != g)
                {
                    g = h.Group;
                    int th = fB.Height + Px(20);
                    rows.Add(new Row { Title = GroupName(g), Y = y, Height = th });
                    y += th;
                }
                var r = new Row { H = h, Title = h.Label, Sub = SubText(h), Y = y };
                int tw = TextW(w);
                r.TitleH = TextRenderer.MeasureText(r.Title, fB, new Size(tw, 9999), Wrap).Height;
                r.SubH = r.Sub == "" ? 0 : TextRenderer.MeasureText(r.Sub, fN, new Size(tw, 9999), Wrap).Height + Px(3);
                r.Height = Math.Max(Px(46), r.TitleH + r.SubH + Px(20));
                rows.Add(r);
                y += r.Height;
            }
            AutoScrollMinSize = new Size(0, y + Px(8));
            if (ClientSize.Width != w) { laidOut = -1; Arrange(); } // 捲軸出現會變窄
        }

        public static string GroupName(string g) { return string.IsNullOrEmpty(g) ? L.T("其他") : g; }

        protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); if (editing != null && !EndEdit()) CancelEdit(); Arrange(); Invalidate(); }
        protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); hover = -1; Invalidate(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { Native.SetWindowTheme(Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { } }

        Rectangle CtlRect(Row r)
        {
            int h = fN.Height + Px(12);
            return new Rectangle(ClientSize.Width - CtlW - Px(16), r.Y + AutoScrollPosition.Y + (r.Height - h) / 2, CtlW, h);
        }

        // 0 開關 1 選單 2 數字 3 文字 4 鍵盤按鍵
        static int KindOf(Hint h)
        {
            if (h.Node.Kind == 'b') return 0;
            if (h.Special == "@key" && IsNum(h)) return 4;
            if (h.Options != null || h.Special == "@pad" && IsNum(h)) return 1;
            return IsNum(h) ? 2 : 3;
        }

        static bool IsNum(Hint h) { return h.Node.Kind == 'n' || h.NumText; }
        static string Raw(Hint h) { return h.Node.Kind == 'b' ? (h.Node.Bool ? "true" : "false") : h.Node.Kind == 'n' ? h.Node.Num : h.Node.Str; }

        static List<KeyValuePair<string, string>> OptionsOf(Hint h) { return h.Options ?? Pad; }

        static bool Same(string a, string b)
        {
            double x, y;
            return a == b || double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out y) && x == y;
        }

        public static string ShownValue(Hint h)
        {
            string v = Raw(h);
            int k = KindOf(h);
            if (k == 0) return h.Node.Bool ? L.T("開") : L.T("關");
            if (k == 4) return KeyName(v);
            if (k == 1) foreach (var o in OptionsOf(h)) if (Same(o.Key, v)) return o.Value;
            return v;
        }

        // ---------- 畫面 ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Panel);
            if (items.Count == 0)
            {
                TextRenderer.DrawText(g, Empty, fN, new Rectangle(Px(36), Px(36), Math.Max(10, ClientSize.Width - Px(72)), Math.Max(10, ClientSize.Height - Px(40))), Theme.Sub, Wrap);
                return;
            }
            int dy = AutoScrollPosition.Y, w = ClientSize.Width;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                int y = r.Y + dy;
                if (y + r.Height < 0) continue;
                if (y > ClientSize.Height) break;
                if (r.H == null)
                {
                    TextRenderer.DrawText(g, r.Title, fB, new Rectangle(Px(12), y + Px(10), w - Px(24), fB.Height + Px(4)), Theme.Dark ? Theme.Gold : Theme.Warn, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                    continue;
                }
                bool changed = IsChanged(r.H.Node);
                if (i == hover || i == cur && Focused) using (var b = new SolidBrush(Theme.Hover)) g.FillRectangle(b, 0, y, w, r.Height - 1);
                if (changed) using (var b = new SolidBrush(Theme.Info)) g.FillRectangle(b, 0, y + Px(4), Px(3), r.Height - Px(9));
                using (var p = new Pen(Theme.Card)) g.DrawLine(p, Px(12), y + r.Height - 1, w - Px(12), y + r.Height - 1);
                int tw = TextW(w), top = y + (r.Height - r.TitleH - r.SubH) / 2;
                TextRenderer.DrawText(g, r.Title, fB, new Rectangle(Px(16), top, tw, r.TitleH), changed ? Theme.Info : Theme.Text, Wrap);
                if (r.Sub != "") TextRenderer.DrawText(g, r.Sub, fN, new Rectangle(Px(16), top + r.TitleH + Px(3), tw, r.SubH), Theme.Sub, Wrap);
                DrawValue(g, r, i == hover ? hotPart : 0, i == cur && Focused && ShowFocusCues);
            }
        }

        const TextFormatFlags Mid = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;

        void DrawValue(Graphics g, Row r, int hot, bool focus)
        {
            var c = CtlRect(r);
            int k = KindOf(r.H);
            string text = ShownValue(r.H);
            if (k == 0)
            {
                var t = new Rectangle(c.Right - Px(42), c.Y + (c.Height - Px(22)) / 2, Px(42), Px(22));
                Gfx.Toggle(g, t, r.H.Node.Bool, false);
                TextRenderer.DrawText(g, text, fN, new Rectangle(c.X, c.Y, c.Width - Px(52), c.Height), r.H.Node.Bool ? Theme.Text : Theme.Sub, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                if (focus) using (var p = new Pen(Theme.Info)) g.DrawRectangle(p, t.X - 3, t.Y - 3, t.Width + 6, t.Height + 6);
                return;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool active = editing == r.H || capturing == r.H;
            using (var p = Gfx.Rounded(new Rectangle(c.X, c.Y, c.Width - 1, c.Height - 1), Px(5)))
            {
                using (var b = new SolidBrush(active ? Theme.Bg : hot > 0 && k != 2 ? Theme.Mix(Theme.Card, Theme.Text, 0.1) : Theme.Card)) g.FillPath(b, p);
                using (var pen = new Pen(active ? Theme.Accent : focus ? Theme.Info : Theme.Border)) g.DrawPath(pen, p);
            }
            if (k == 2)
            {
                int b = c.Height;
                for (int s = 0; s < 2; s++)
                {
                    var q = new Rectangle(s == 0 ? c.X + 2 : c.Right - b - 2, c.Y + 2, b, c.Height - 4);
                    if (hot == (s == 0 ? 2 : 3)) using (var br = new SolidBrush(Theme.Mix(Theme.Card, Theme.Text, 0.14))) using (var p = Gfx.Rounded(new Rectangle(q.X, q.Y, q.Width - 1, q.Height - 1), Px(4))) g.FillPath(br, p);
                    using (var pen = new Pen(Theme.Text, Math.Max(1.5f, Px(1.6))))
                    {
                        float cx = q.X + q.Width / 2f, cy = q.Y + q.Height / 2f, d = Px(5);
                        g.DrawLine(pen, cx - d, cy, cx + d, cy);
                        if (s == 1) g.DrawLine(pen, cx, cy - d, cx, cy + d);
                    }
                }
                if (editing != r.H) TextRenderer.DrawText(g, text, fN, new Rectangle(c.X + b, c.Y, c.Width - 2 * b, c.Height), Theme.Text, Mid);
            }
            else if (k == 1)
            {
                TextRenderer.DrawText(g, text, fN, new Rectangle(c.X + Px(10), c.Y, c.Width - Px(36), c.Height), Theme.Text, (Mid & ~TextFormatFlags.HorizontalCenter) | TextFormatFlags.Left);
                float cx = c.Right - Px(16), cy = c.Y + c.Height / 2f, d = Px(4);
                using (var pen = new Pen(Theme.Sub, Math.Max(1.5f, Px(1.5)))) g.DrawLines(pen, new[] { new PointF(cx - d, cy - d / 2), new PointF(cx, cy + d / 2), new PointF(cx + d, cy - d / 2) });
            }
            else if (editing != r.H)
                TextRenderer.DrawText(g, capturing == r.H ? L.T("按一個鍵…（Esc 取消）") : text == "" ? L.T("（空白）") : text, fN, new Rectangle(c.X + Px(8), c.Y, c.Width - Px(16), c.Height), capturing == r.H ? Theme.Accent : text == "" ? Theme.Sub : Theme.Text, Mid);
            g.SmoothingMode = SmoothingMode.Default;
        }

        // ---------- 滑鼠 ----------

        int RowAt(int y)
        {
            y -= AutoScrollPosition.Y;
            for (int i = 0; i < rows.Count; i++) if (y >= rows[i].Y && y < rows[i].Y + rows[i].Height) return rows[i].H == null ? -1 : i;
            return -1;
        }

        // 0 不在控制項上 1 主要部分 2 減 3 加
        int PartAt(int i, Point p)
        {
            var c = CtlRect(rows[i]);
            if (KindOf(rows[i].H) == 0) c = new Rectangle(c.Right - Px(80), rows[i].Y + AutoScrollPosition.Y, Px(96), rows[i].Height);
            if (!c.Contains(p)) return 0;
            if (KindOf(rows[i].H) != 2) return 1;
            return p.X < c.X + c.Height ? 2 : p.X >= c.Right - c.Height ? 3 : 1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = RowAt(e.Y), part = i < 0 ? 0 : PartAt(i, e.Location);
            if (i == hover && part == hotPart) return;
            hover = i; hotPart = part;
            Cursor = part > 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; hotPart = 0; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
            capturing = null;
            int i = RowAt(e.Y);
            if (i < 0) { Invalidate(); return; }
            cur = i;
            if (e.Button == MouseButtons.Right) Menu(rows[i], e.Location);
            else if (e.Button == MouseButtons.Left)
            {
                int part = PartAt(i, e.Location);
                if (part == 1) Activate(rows[i]);
                else if (part > 1) StepBy(rows[i].H, part == 2 ? -1 : 1);
            }
            Invalidate();
        }

        void Popup(ContextMenuStrip m, Point at)
        {
            m.Closed += (s, e) => { if (IsHandleCreated) BeginInvoke((Action)m.Dispose); };
            m.Show(this, at);
        }

        void Menu(Row r, Point at)
        {
            var h = r.H;
            var m = new ContextMenuStrip { Font = fN };
            m.Items.Add(new ToolStripMenuItem(L.T("改回打開視窗時的值"), null, (s, e) => OnUndo(h)) { Enabled = IsChanged(h.Node) });
            if (KindOf(h) == 4) m.Items.Add(new ToolStripMenuItem(L.T("不設定按鍵"), null, (s, e) => OnEdit(h, "-1")));
            m.Items.Add(new ToolStripMenuItem(L.T("在「進階」裡找到它"), null, (s, e) => OnReveal(h)));
            Popup(m, at);
        }

        // ---------- 改值 ----------

        void Activate(Row r)
        {
            var h = r.H;
            int k = KindOf(h);
            if (k == 0) OnEdit(h, h.Node.Bool ? "false" : "true");
            else if (k == 1)
            {
                var m = new ContextMenuStrip { Font = fN };
                string v = Raw(h);
                var c = CtlRect(r);
                foreach (var o in OptionsOf(h))
                {
                    var val = o.Key;
                    m.Items.Add(new ToolStripMenuItem(o.Value.Replace("&", "&&"), null, (s, e) => OnEdit(h, val)) { Checked = Same(val, v) });
                }
                m.MinimumSize = new Size(c.Width, 0);
                Popup(m, new Point(c.X, c.Bottom + 2));
            }
            else if (k == 4) capturing = h;
            else BeginEdit(r);
            Invalidate();
        }

        static decimal Step(Hint h)
        {
            bool frac = Raw(h).IndexOfAny(new[] { '.', 'e', 'E' }) >= 0 || h.Min != null && h.Min % 1 != 0 || h.Max != null && h.Max % 1 != 0;
            double? range = h.Max - h.Min;
            if (range != null && range <= 1) return range <= 0.5 ? 0.01m : 0.05m;
            if (frac) return range == null || range <= 10 ? 0.1m : 1m;
            return range >= 200 ? 5m : 1m;
        }

        public void StepBy(Hint h, int dir)
        {
            decimal v;
            if (!IsNum(h) || !decimal.TryParse(Raw(h), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return;
            double before = (double)v;
            v += Step(h) * dir;
            // 本來就超出範圍的值不硬拉回來，只是不能再往外走
            if (h.Max != null && dir > 0 && (double)v > h.Max) { if (before >= h.Max) return; v = (decimal)h.Max.Value; }
            if (h.Min != null && dir < 0 && (double)v < h.Min) { if (before <= h.Min) return; v = (decimal)h.Min.Value; }
            OnEdit(h, v.ToString("0.############", CultureInfo.InvariantCulture));
        }

        void BeginEdit(Row r)
        {
            var c = CtlRect(r);
            int pad = KindOf(r.H) == 2 ? c.Height : Px(8);
            box.BackColor = Theme.Bg; box.ForeColor = Theme.Text;
            editing = null;
            box.Text = Raw(r.H);
            editing = r.H;
            box.SetBounds(c.X + pad, c.Y + (c.Height - box.PreferredHeight) / 2, c.Width - 2 * pad, box.PreferredHeight);
            box.Visible = true;
            box.Focus();
            box.SelectAll();
        }

        public bool Editing { get { return editing != null; } }

        // 把正在打的內容收進來；內容不對就說明原因，回傳 false
        public bool EndEdit()
        {
            if (editing == null) return true;
            var h = editing;
            string v = box.Text;
            if (IsNum(h))
            {
                string t = Json.FixNumber(v), was = Raw(h);
                double d;
                if (t == null || !double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { OnError(L.F("「{0}」要填數字。", h.Label)); return false; }
                if (!Same(t, was) && h.Whole && d % 1 != 0) { OnError(L.F("「{0}」要填整數。", h.Label)); return false; }
                if (!Same(t, was) && (h.Min != null && d < h.Min || h.Max != null && d > h.Max))
                {
                    OnError(L.F("「{0}」要在 {1}{2}。", h.Label, h.Min != null ? L.F("{0} 以上", Str(h.Min.Value)) : "", h.Max != null ? L.F("{0}{1} 以下", h.Min != null ? L.T("、") : "", Str(h.Max.Value)) : ""));
                    return false;
                }
                v = Same(t, was) ? was : t;
            }
            CancelEdit();
            if (v != Raw(h)) OnEdit(h, v);
            return true;
        }

        public void CancelEdit()
        {
            if (editing == null) return;
            editing = null;
            box.Visible = false;
            Invalidate();
        }

        // ---------- 鍵盤 ----------

        protected override bool IsInputKey(Keys k) { var c = k & Keys.KeyCode; return c == Keys.Up || c == Keys.Down || c == Keys.Left || c == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Modifiers != Keys.None) return;
            int d = e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Up ? -1 : 0;
            if (d != 0)
            {
                int i = cur + d;
                while (i >= 0 && i < rows.Count && rows[i].H == null) i += d;
                if (i >= 0 && i < rows.Count) { cur = i; Reveal(rows[i]); }
            }
            else if (cur >= 0 && cur < rows.Count && rows[cur].H != null && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) Activate(rows[cur]);
            else if (cur >= 0 && cur < rows.Count && rows[cur].H != null && KindOf(rows[cur].H) == 2 && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)) StepBy(rows[cur].H, e.KeyCode == Keys.Left ? -1 : 1);
            else return;
            e.Handled = e.SuppressKeyPress = true;
            Invalidate();
        }

        void Reveal(Row r)
        {
            int top = -AutoScrollPosition.Y;
            if (r.Y < top) AutoScrollPosition = new Point(0, r.Y - Px(30));
            else if (r.Y + r.Height > top + ClientSize.Height) AutoScrollPosition = new Point(0, r.Y + r.Height - ClientSize.Height + Px(4));
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); capturing = null; Invalidate(); }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (capturing == null) return base.ProcessCmdKey(ref msg, k);
            var h = capturing;
            capturing = null;
            Invalidate();
            if ((k & Keys.KeyCode) == Keys.Escape) return true;
            long l = msg.LParam.ToInt64();
            int code = KeyCode(k & Keys.KeyCode, (l >> 24 & 1) != 0, (int)(l >> 16 & 0xFF));
            if (code < 0) OnError(L.T("遊戲不支援這個按鍵，換一個試試。"));
            else OnEdit(h, code.ToString(CultureInfo.InvariantCulture));
            return true;
        }

        // ---------- 按鍵代碼（遊戲用的是 GLFW 的編號） ----------

        static readonly List<KeyValuePair<string, string>> Pad = new[]
        {
            "-1=不設定", "0=十字鍵 左", "1=十字鍵 右", "2=十字鍵 上", "3=十字鍵 下", "4=A（PS：✕）", "5=B（PS：○）", "6=X（PS：□）", "7=Y（PS：△）",
            "8=LB（L1）", "9=LT（L2）", "10=按下左搖桿", "11=RB（R1）", "12=RT（R2）", "13=按下右搖桿", "14=返回（Select）", "15=開始（Start）"
        }.Select(s => new KeyValuePair<string, string>(s.Substring(0, s.IndexOf('=')), L.T(s.Substring(s.IndexOf('=') + 1)))).ToList();

        static readonly Dictionary<int, string> names = new Dictionary<int, string>
        {
            { -1, "不設定" }, { 32, "空白鍵" }, { 39, "'" }, { 44, "," }, { 45, "-" }, { 46, "." }, { 47, "/" }, { 59, ";" }, { 61, "=" }, { 91, "[" }, { 92, "\\" }, { 93, "]" }, { 96, "`" },
            { 256, "Esc" }, { 257, "Enter" }, { 258, "Tab" }, { 259, "Backspace" }, { 260, "Insert" }, { 261, "Delete" }, { 262, "→" }, { 263, "←" }, { 264, "↓" }, { 265, "↑" },
            { 266, "Page Up" }, { 267, "Page Down" }, { 268, "Home" }, { 269, "End" }, { 280, "Caps Lock" }, { 281, "Scroll Lock" }, { 282, "Num Lock" }, { 283, "Print Screen" }, { 284, "Pause" },
            { 330, "數字鍵 ." }, { 331, "數字鍵 /" }, { 332, "數字鍵 *" }, { 333, "數字鍵 -" }, { 334, "數字鍵 +" }, { 335, "數字鍵 Enter" },
            { 340, "左 Shift" }, { 341, "左 Ctrl" }, { 342, "左 Alt" }, { 344, "右 Shift" }, { 345, "右 Ctrl" }, { 346, "右 Alt" }
        };

        public static string KeyName(string num)
        {
            double d;
            if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return num;
            int c = (int)d;
            string s;
            if (names.TryGetValue(c, out s)) return L.T(s);
            if (c >= 48 && c <= 57 || c >= 65 && c <= 90) return ((char)c).ToString();
            if (c >= 290 && c <= 314) return "F" + (c - 289);
            if (c >= 320 && c <= 329) return L.F("數字鍵 {0}", c - 320);
            return L.F("按鍵 {0}", num);
        }

        public static int KeyCode(Keys k, bool extended, int scan)
        {
            int c = (int)k;
            if (c >= 48 && c <= 57 || c >= 65 && c <= 90) return c;
            if (k >= Keys.F1 && k <= Keys.F24) return 290 + (k - Keys.F1);
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return 320 + (k - Keys.NumPad0);
            switch (k)
            {
                case Keys.Space: return 32;
                case Keys.OemQuotes: return 39;
                case Keys.Oemcomma: return 44;
                case Keys.OemMinus: return 45;
                case Keys.OemPeriod: return 46;
                case Keys.OemQuestion: return 47;
                case Keys.OemSemicolon: return 59;
                case Keys.Oemplus: return 61;
                case Keys.OemOpenBrackets: return 91;
                case Keys.OemPipe: return 92;
                case Keys.OemCloseBrackets: return 93;
                case Keys.Oemtilde: return 96;
                case Keys.Enter: return extended ? 335 : 257;
                case Keys.Tab: return 258;
                case Keys.Back: return 259;
                case Keys.Insert: return 260;
                case Keys.Delete: return 261;
                case Keys.Right: return 262;
                case Keys.Left: return 263;
                case Keys.Down: return 264;
                case Keys.Up: return 265;
                case Keys.PageUp: return 266;
                case Keys.PageDown: return 267;
                case Keys.Home: return 268;
                case Keys.End: return 269;
                case Keys.CapsLock: return 280;
                case Keys.Scroll: return 281;
                case Keys.NumLock: return 282;
                case Keys.Pause: return 284;
                case Keys.Decimal: return 330;
                case Keys.Divide: return 331;
                case Keys.Multiply: return 332;
                case Keys.Subtract: return 333;
                case Keys.Add: return 334;
                case Keys.ShiftKey: return scan == 0x36 ? 344 : 340;
                case Keys.ControlKey: return extended ? 345 : 341;
                case Keys.Menu: return extended ? 346 : 342;
            }
            return -1;
        }
    }
}
