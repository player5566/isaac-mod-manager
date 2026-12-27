// 介面共用的東西：主題顏色、圓角按鈕、對話框、小圖示

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IsaacModManager
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        public struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string app, string id);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] public static extern int SetPreferredAppMode(int mode);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    }

    public static class Theme
    {
        public static bool Dark = true;
        public static Color Bg, Panel, Card, Hover, Select, Border, Text, Sub, Accent, AccentHi, Ok, Warn, Bad, Info, Gold;
        public static readonly MenuRenderer Renderer = new MenuRenderer();

        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        // 模組類型的顏色，順序跟 Kinds.Codes 一樣。跟一般、滑過、選取三種背景的對比都夠
        static readonly int[] kindDark = { 0xE2B95B, 0x6FC3D6, 0xEE9CC6, 0x93CC7A, 0xBBA9F0, 0xB7ADB8 }, kindLight = { 0x865A00, 0x14687F, 0xA63878, 0x37701E, 0x6B4DB3, 0x6C6266 };
        public static Color Kind(string code) { int i = Array.IndexOf(Kinds.Codes, code); return i < 0 ? Sub : C((Dark ? kindDark : kindLight)[i]); }

        public static void Set(bool dark)
        {
            Dark = dark;
            if (dark)
            {
                Bg = C(0x1B181D); Panel = C(0x252129); Card = C(0x332D38); Hover = C(0x2D2832); Select = C(0x40343F); Border = C(0x4A4250);
                Text = C(0xEFEAE4); Sub = C(0xA79EA9); Accent = C(0xB93A42); AccentHi = C(0xD04A52);
                Ok = C(0x5CC48D); Warn = C(0xEDB04A); Bad = C(0xFF8272); Info = C(0x72B7FF); Gold = C(0xE2B95B);
            }
            else
            {
                Bg = C(0xF3EEE8); Panel = C(0xFFFDFA); Card = C(0xEAE3DB); Hover = C(0xF6F0E9); Select = C(0xF3DEDA); Border = C(0xD5CBC0);
                Text = C(0x2C2426); Sub = C(0x756B6A); Accent = C(0xA92F38); AccentHi = C(0xC23F48);
                Ok = C(0x1D7F4C); Warn = C(0x9A5F00); Bad = C(0xBE3426); Info = C(0x1766B0); Gold = C(0xD19A2A);
            }
            try { Native.SetPreferredAppMode(dark ? 2 : 3); } catch { }
        }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        static void Scrollbars(Control c)
        {
            if (c.IsHandleCreated) try { Native.SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : c is SmoothList ? null : "Explorer", null); } catch { }
        }

        static void OnHandle(object s, EventArgs e) { Scrollbars((Control)s); }

        // 把一整棵控制項套上目前的主題（切換主題時再呼叫一次就好）
        public static void Apply(Control c)
        {
            var f = c as Form;
            if (f != null)
            {
                f.BackColor = Bg; f.ForeColor = Text;
                f.HandleCreated -= OnForm; f.HandleCreated += OnForm;
                if (f.IsHandleCreated) OnForm(f, null);
            }
            else if (c is FlatButton) { }
            else if (c is DataGridView) Grid((DataGridView)c);
            else if (c is TextBoxBase || c is ListView || c is TreeView || c is CheckedListBox || (c.Tag as string) == "panel")
            {
                c.BackColor = c is CopyText ? Bg : Panel; c.ForeColor = (c.Tag as string) == "sub" ? Sub : Text;
            }
            else if (c is SplitContainer || c is Panel) { c.BackColor = Color.Empty; c.ForeColor = Color.Empty; }
            var sc = c as ScrollableControl;
            if (c is TextBoxBase || c is ListView || c is TreeView || c is CheckedListBox || c is ScrollBar || sc != null && sc.AutoScroll)
            {
                c.HandleCreated -= OnHandle; c.HandleCreated += OnHandle;
                Scrollbars(c);
            }
            foreach (Control x in c.Controls) Apply(x);
            c.Invalidate();
        }

        static void OnForm(object s, EventArgs e)
        {
            int v = Dark ? 1 : 0;
            try { Native.DwmSetWindowAttribute(((Form)s).Handle, 20, ref v, 4); } catch { }
        }

        static void Grid(DataGridView g)
        {
            g.EnableHeadersVisualStyles = false;
            g.BackgroundColor = Panel; g.GridColor = Border;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.ColumnHeadersDefaultCellStyle.BackColor = Card; g.ColumnHeadersDefaultCellStyle.ForeColor = Text;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Card; g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Text;
            g.DefaultCellStyle.BackColor = Panel; g.DefaultCellStyle.ForeColor = Text;
            g.DefaultCellStyle.SelectionBackColor = Select; g.DefaultCellStyle.SelectionForeColor = Text;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        }
    }

    public class MenuRenderer : ToolStripProfessionalRenderer
    {
        class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color MenuItemBorder { get { return Theme.Select; } }
            public override Color MenuItemSelected { get { return Theme.Select; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Panel; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Panel; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Panel; } }
            public override Color SeparatorDark { get { return Theme.Border; } }
            public override Color SeparatorLight { get { return Theme.Panel; } }
        }

        public MenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void InitializeItem(ToolStripItem item)
        {
            base.InitializeItem(item);
            if (item is ToolStripMenuItem) item.Padding = new Padding(0, Dlg.Px(3), 0, Dlg.Px(3));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Mix(Theme.Sub, Theme.Panel, 0.45);
            e.TextRectangle = new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height);
            e.TextFormat |= TextFormatFlags.VerticalCenter;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Theme.Sub; base.OnRenderArrow(e); }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Ok, Math.Max(2f, r.Width / 8f)))
                e.Graphics.DrawLines(p, new[] { new PointF(r.X + r.Width * 0.2f, r.Y + r.Height * 0.52f), new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.74f), new PointF(r.X + r.Width * 0.82f, r.Y + r.Height * 0.28f) });
            e.Graphics.SmoothingMode = SmoothingMode.Default;
        }
    }

    public enum Look { Normal, Primary, Chip }

    // 圓角按鈕。Chip 是可以「選中」的小標籤；Drop 會在右邊畫一個小箭頭。
    public class FlatButton : Button
    {
        public Look Look;
        public bool Drop, Fill;
        public Func<Color> Tint; // 文字顏色（跟著主題變）
        bool hot, down, on;

        public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        int Arrow { get { return Drop ? Font.Height : 0; } }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return new Size(Fill ? Width : t.Width + Padding.Horizontal + Arrow, t.Height + Padding.Vertical);
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color under = Parent == null ? Theme.Bg : Parent.BackColor;
            g.Clear(under);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = Theme.Card, fore = Tint != null ? Tint() : Theme.Text, edge = Theme.Border;
            if (Look == Look.Primary) { back = hot ? Theme.AccentHi : Theme.Accent; fore = Color.White; edge = back; }
            else if (Look == Look.Chip)
            {
                back = on ? Theme.Accent : hot ? Theme.Card : under;
                fore = on ? Color.White : Theme.Sub;
                edge = on ? Theme.Accent : Theme.Border;
            }
            else if (hot) back = Theme.Mix(Theme.Card, Theme.Text, 0.10);
            if (down) back = Theme.Mix(back, Color.Black, 0.15);
            if (!Enabled) { back = Theme.Mix(under, Theme.Card, 0.5); fore = Theme.Mix(Theme.Sub, under, 0.45); edge = back; }
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Gfx.Rounded(r, Look == Look.Chip ? Height / 2 - 1 : Math.Max(4, Height / 6)))
            {
                using (var b = new SolidBrush(back)) g.FillPath(b, p);
                using (var pen = new Pen(Focused && ShowFocusCues ? Theme.Info : edge)) g.DrawPath(pen, p);
            }
            var tr = new Rectangle(Padding.Left, 0, Width - Padding.Horizontal - Arrow, Height);
            TextRenderer.DrawText(g, Text, Font, tr, fore, Flags | (Drop || Fill ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter));
            if (Drop)
            {
                float cx = Width - Padding.Right - Arrow / 3f, cy = Height / 2f, k = Font.Height / 5f;
                using (var pen = new Pen(Enabled ? Theme.Sub : fore, Math.Max(1.5f, k / 2.5f)))
                    g.DrawLines(pen, new[] { new PointF(cx - k, cy - k / 2), new PointF(cx, cy + k / 2), new PointF(cx + k, cy - k / 2) });
            }
        }
    }

    // 看起來像一般文字，但可以用滑鼠選取、複製
    public class CopyText : TextBox
    {
        readonly int maxW, maxH;

        public CopyText(Font font, int maxWidth, int maxHeight)
        {
            maxW = maxWidth; maxH = maxHeight;
            Font = font;
            ReadOnly = Multiline = WordWrap = true;
            BorderStyle = BorderStyle.None;
            TabStop = false;
        }

        public void Show(string text)
        {
            text = text.Replace("\r", "").Replace("\n", "\r\n");
            if (Text == text && Width == maxW) return; // 沒變就不動，才不會把正在選取的字取消掉
            Text = text;
            int h = TextRenderer.MeasureText(text == "" ? " " : text, Font, new Size(maxW - Dlg.Px(4), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
            Size = new Size(maxW, Math.Min(maxH, h + 1));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.A) { SelectAll(); e.Handled = e.SuppressKeyPress = true; }
            base.OnKeyDown(e);
        }
    }

    // 有圓角外框的輸入框
    public class SearchBox : Panel
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None };
        readonly string cue;

        public SearchBox(string cueText, Font font, int width, int pad)
        {
            cue = cueText;
            DoubleBuffered = true;
            Tag = "panel";
            Font = font; Box.Font = font;
            Size = new Size(width, font.Height + pad * 2);
            Box.SetBounds(pad * 2, pad, width - pad * 4, font.Height);
            Box.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            Box.HandleCreated += (s, e) => Native.SendMessage(Box.Handle, 0x1501, (IntPtr)1, cue);
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && Box.Text != "") { Box.Text = ""; e.Handled = e.SuppressKeyPress = true; } };
            Click += (s, e) => Box.Focus();
            Controls.Add(Box);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent == null ? Theme.Bg : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Gfx.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Height / 6))
            {
                using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, p);
                using (var pen = new Pen(Box.Focused ? Theme.Accent : Theme.Border)) g.DrawPath(pen, p);
            }
        }
    }

    public class SmoothList : ListView
    {
        public SmoothList() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); }

        // 要照 Windows 的寫法分成兩層，64 位元時中間才會有正確的空格
        [StructLayout(LayoutKind.Sequential)] struct NotifyHeader { public IntPtr From, Id; public int Code; }
        [StructLayout(LayoutKind.Sequential)] struct CustomDraw { public NotifyHeader Head; public int Stage; public IntPtr Dc; }

        // 深色主題下，Windows 會在最後一列下面的空白處畫出欄位的分隔線。等它畫完，再把那塊空白塗回底色
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x204E) return; // WM_REFLECT + WM_NOTIFY
            var d = (CustomDraw)Marshal.PtrToStructure(m.LParam, typeof(CustomDraw));
            if (d.Head.Code != -12 || d.Head.From != Handle) return; // NM_CUSTOMDRAW
            if (d.Stage == 1) m.Result = (IntPtr)(m.Result.ToInt64() | 0x10); // 開始畫：請它畫完再通知一次
            else if (d.Stage == 2)
            {
                int y = Math.Max(HeaderHeight, Items.Count == 0 ? 0 : Items[Items.Count - 1].Bounds.Bottom);
                if (y < ClientSize.Height)
                    using (var g = Graphics.FromHdc(d.Dc))
                    using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 0, y, ClientSize.Width, ClientSize.Height - y);
            }
        }

        // 標題列有多高
        public int HeaderHeight
        {
            get
            {
                Native.RECT r;
                IntPtr h = Native.SendMessage(Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); // LVM_GETHEADER
                return h != IntPtr.Zero && Native.GetWindowRect(h, out r) ? r.Bottom - r.Top : 0;
            }
        }
    }

    public class SmoothTree : TreeView
    {
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SendMessage(Handle, 0x112C, (IntPtr)4, (IntPtr)4); // TVS_EX_DOUBLEBUFFER
        }
    }

    public static class Gfx
    {
        static readonly Color[] Palette = {
            Color.FromArgb(91, 110, 225), Color.FromArgb(205, 95, 70), Color.FromArgb(46, 150, 112),
            Color.FromArgb(160, 90, 190), Color.FromArgb(190, 135, 30), Color.FromArgb(55, 140, 190),
            Color.FromArgb(190, 75, 125), Color.FromArgb(110, 130, 90)
        };

        public static Bitmap LoadCopy(string file)
        {
            if (file == null || !File.Exists(file)) return null;
            try
            {
                if (new FileInfo(file).Length > 30 * 1024 * 1024) return null; // 縮圖不可能這麼大
                using (var ms = new MemoryStream(File.ReadAllBytes(file)))
                using (var img = Image.FromStream(ms, false, false))
                {
                    if ((long)img.Width * img.Height > 40000000) return null;
                    return new Bitmap(img);
                }
            }
            catch { return null; }
        }

        // 縮成正方形圓角小圖（置中裁切）
        public static Bitmap Fit(Image src, int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            using (var small = new Bitmap(size, size))
            {
                using (var h = Graphics.FromImage(small))
                {
                    h.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    h.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    double k = Math.Max((double)size / src.Width, (double)size / src.Height);
                    float w = (float)(src.Width * k), t = (float)(src.Height * k);
                    h.DrawImage(src, (size - w) / 2, (size - t) / 2, w, t);
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Rounded(new Rectangle(0, 0, size - 1, size - 1), size / 7))
                using (var b = new TextureBrush(small)) g.FillPath(b, p);
            }
            return bmp;
        }

        public static Bitmap Placeholder(string name, string key, int size)
        {
            var bmp = new Bitmap(size, size);
            int hash = 0;
            foreach (char c in key) hash = unchecked(hash * 31 + c);
            Color col = Palette[Math.Abs(hash % Palette.Length)];
            string letter = "?";
            foreach (char c in name ?? "")
                if (char.IsLetterOrDigit(c)) { letter = char.ToUpper(c).ToString(); break; }
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (var path = Rounded(new Rectangle(0, 0, size - 1, size - 1), size / 7))
                using (var b = new SolidBrush(col)) g.FillPath(b, path);
                using (var f = new Font(L.FontName, size * 0.42f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(letter, f, Brushes.White, new RectangleF(0, 0, size, size), sf);
            }
            return bmp;
        }

        public static GraphicsPath Rounded(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = Math.Max(2, rad * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Toggle(Graphics g, Rectangle r, bool on, bool pending)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Rounded(r, r.Height / 2))
            {
                using (var b = new SolidBrush(on ? (pending ? Theme.Info : Theme.Ok) : Theme.Card)) g.FillPath(b, p);
                using (var pen = new Pen(on ? (pending ? Theme.Info : Theme.Ok) : (pending ? Theme.Bad : Theme.Sub))) g.DrawPath(pen, p);
            }
            int k = r.Height - 6;
            using (var b = new SolidBrush(on ? (Theme.Dark ? Theme.Bg : Color.White) : (pending ? Theme.Bad : Theme.Sub)))
                g.FillEllipse(b, on ? r.Right - k - 3 : r.X + 3, r.Y + 3, k, k);
            g.SmoothingMode = old;
        }

        // 資料夾樹的小圖示：0 全部 1 未分類 2 資料夾 3 本機 4 前置問題 5 最近更新
        public static void TreeIcon(Graphics g, int kind, Rectangle r)
        {
            var old = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(r.X, r.Y);
            g.ScaleTransform(r.Width / 16f, r.Height / 16f);
            if (kind == 0)
            {
                using (var b = new SolidBrush(Theme.Accent))
                    for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) g.FillRectangle(b, 2 + i * 6.5f, 2 + j * 6.5f, 5.5f, 5.5f);
            }
            else if (kind == 1 || kind == 2)
            {
                Color c = kind == 2 ? Theme.Gold : Theme.Sub;
                using (var b = new SolidBrush(Theme.Mix(c, Color.Black, 0.18)))
                using (var b2 = new SolidBrush(c))
                {
                    g.FillRectangle(b, 1, 3, 6, 3);
                    g.FillRectangle(b, 1, 4.5f, 14, 9.5f);
                    g.FillRectangle(b2, 1, 6.5f, 14, 7.5f);
                }
            }
            else if (kind == 3)
            {
                using (var b = new SolidBrush(Theme.Ok))
                {
                    g.FillPolygon(b, new[] { new PointF(8, 1.5f), new PointF(15, 8), new PointF(1, 8) });
                    g.FillRectangle(b, 3, 7.5f, 10, 7);
                }
            }
            else if (kind == 4)
            {
                using (var b = new SolidBrush(Theme.Warn)) g.FillPolygon(b, new[] { new PointF(8, 1), new PointF(15.5f, 14.5f), new PointF(0.5f, 14.5f) });
                using (var b = new SolidBrush(Theme.Panel)) { g.FillRectangle(b, 7.1f, 5.5f, 1.8f, 4.5f); g.FillRectangle(b, 7.1f, 11.2f, 1.8f, 1.8f); }
            }
            else
            {
                var pts = new PointF[10];
                for (int i = 0; i < 10; i++)
                {
                    double a = -Math.PI / 2 + i * Math.PI / 5, q = i % 2 == 0 ? 7.5 : 3.2;
                    pts[i] = new PointF((float)(8 + q * Math.Cos(a)), (float)(8.3 + q * Math.Sin(a)));
                }
                using (var b = new SolidBrush(Theme.Info)) g.FillPolygon(b, pts);
            }
            g.Restore(old);
        }
    }

    // 跟主題一致的對話框
    public static class Dlg
    {
        public static Font Font;
        public static float S = 1;
        public static Func<string, string[], int> Auto; // 測試用：不跳視窗，直接回答
        public static Func<string, string[]> AutoText; // 測試用：輸入框直接填好

        public static int Px(double v) { return (int)Math.Round(v * S); }

        public static void Init()
        {
            if (Font != null) return;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) S = g.DpiX / 96f;
            Font = new Font(L.FontName, 10f);
        }

        public static FlatButton Button(string text, Look look = Look.Normal)
        {
            return new FlatButton { Text = text, Look = look, Font = Font, Padding = new Padding(Px(10), Px(5), Px(10), Px(5)), Margin = new Padding(Px(3)) };
        }

        public static Form Shell(string title)
        {
            var f = new Form
            {
                Text = title, Font = Font, AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ShowIcon = false, StartPosition = FormStartPosition.CenterParent,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(Px(18), Px(16), Px(18), Px(16))
            };
            // 沒有停靠的內容不會自己避開留白，要手動擺
            f.ControlAdded += (s, e) => { e.Control.Margin = Padding.Empty; e.Control.Location = new Point(f.Padding.Left, f.Padding.Top); };
            return f;
        }

        // 由上往下排。要設成可以縮小，不然預設至少 100 點高，短訊息的按鈕下面會空一截
        public static TableLayoutPanel Stack() { return new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 }; }

        public static FlowLayoutPanel Row(params Control[] rightToLeft)
        {
            var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, Px(16), 0, 0) };
            fl.Controls.AddRange(rightToLeft);
            return fl;
        }

        // 視窗所在螢幕扣掉工作列之後的範圍（測試時會換掉，模擬小螢幕）
        public static Func<IWin32Window, Rectangle> Area = owner =>
        {
            var c = owner as Control;
            return (c == null ? Screen.PrimaryScreen : Screen.FromControl(c)).WorkingArea;
        };

        // 視窗不能比螢幕大，不然小螢幕或放大 150% 時，最下面的按鈕會跑到畫面外
        public static void Fit(Form f, Rectangle area)
        {
            f.MinimumSize = new Size(Math.Min(f.MinimumSize.Width, area.Width), Math.Min(f.MinimumSize.Height, area.Height));
            f.Size = new Size(Math.Min(f.Width, area.Width), Math.Min(f.Height, area.Height));
        }

        // 回傳按了第幾個按鈕；關掉視窗或按 Esc 算最後一個（所以最後一個要放「取消」）
        public static int Choose(IWin32Window owner, string text, params string[] buttons) { return Show(owner, text, false, buttons); }

        // 會弄丟東西的用這個：按 Enter 預設是最後一個（取消），免得手滑
        public static int Careful(IWin32Window owner, string text, params string[] buttons) { return Show(owner, text, true, buttons); }

        static int Show(IWin32Window owner, string text, bool careful, string[] buttons)
        {
            if (Auto != null) return Auto(text, buttons);
            using (var f = Shell(L.T("以撒模組管理器")))
            {
                int res = buttons.Length - 1;
                var tl = Stack();
                var lab = new Label { Text = text, Font = Font, AutoSize = true, MaximumSize = new Size(Px(560), 0), MinimumSize = new Size(Px(260), 0), UseMnemonic = false, Margin = Padding.Empty };
                var size = lab.GetPreferredSize(new Size(Px(560), 0));
                int room = Area(owner).Height - Px(170); // 扣掉標題列、按鈕和留白
                if (size.Height <= room) tl.Controls.Add(lab);
                else
                {
                    // 字太多、螢幕放不下：文字自己捲動，按鈕一定看得到
                    var sc = new Panel { AutoScroll = true, Size = new Size(size.Width + SystemInformation.VerticalScrollBarWidth + Px(8), room), Margin = Padding.Empty };
                    sc.Controls.Add(lab);
                    tl.Controls.Add(sc);
                }
                var bs = buttons.Select((b, i) =>
                {
                    var x = Button(b, i == 0 ? Look.Primary : Look.Normal);
                    x.Click += (s, e) => { res = i; f.Close(); };
                    x.TabIndex = i;
                    return x;
                }).ToArray();
                tl.Controls.Add(Row(bs.Reverse().ToArray()));
                f.Controls.Add(tl);
                var def = careful ? bs[bs.Length - 1] : bs[0];
                f.AcceptButton = def;
                f.CancelButton = bs[bs.Length - 1];
                f.Shown += (s, e) => def.Focus();
                Theme.Apply(f);
                if (owner == null) { f.StartPosition = FormStartPosition.CenterScreen; f.ShowInTaskbar = true; }
                f.ShowDialog(owner);
                return res;
            }
        }

        public static void Tell(IWin32Window owner, string text) { Choose(owner, text, L.T("知道了")); }
        public static bool Confirm(IWin32Window owner, string text, string yes) { return Choose(owner, text, yes, L.T("取消")) == 0; }
        public static bool Sure(IWin32Window owner, string text, string yes) { return Careful(owner, text, yes, L.T("取消")) == 0; }

        // 第一次啟動時選語言。直接關掉就回傳 null，這次先用 guess，下次再問
        public static string PickLang(string guess)
        {
            const string text = "請選擇語言\n请选择语言\nChoose your language";
            var order = L.Codes.OrderBy(c => c == guess ? 0 : 1).ToArray();
            var names = order.Select(c => L.Names[Array.IndexOf(L.Codes, c)]).ToArray();
            if (Auto != null) { int n = Auto(text, names); return n < 0 ? null : order[n]; }
            using (var f = Shell("Isaac Mod Manager"))
            {
                string res = null;
                var tl = Stack();
                tl.Controls.Add(new Label { Text = text, AutoSize = true, MinimumSize = new Size(Px(300), 0), TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0, 0, 0, Px(12)) });
                for (int i = 0; i < order.Length; i++)
                {
                    string c = order[i];
                    var b = Button(names[i], i == 0 ? Look.Primary : Look.Normal);
                    b.AutoSize = false;
                    b.Size = new Size(Px(300), Px(42));
                    b.Margin = new Padding(0, Px(4), 0, Px(4));
                    b.TabIndex = i;
                    b.Click += (s, e) => { res = c; f.Close(); };
                    tl.Controls.Add(b);
                    if (i == 0) { f.AcceptButton = b; f.Shown += (s, e) => b.Focus(); }
                }
                tl.Controls.Add(new Label { Text = "之後可以在「工具」裡更換\n之后可以在“工具”里更换\nYou can change this later under Tools", AutoSize = true, MinimumSize = new Size(Px(300), 0), TextAlign = ContentAlignment.MiddleCenter, Tag = "sub", Margin = new Padding(0, Px(10), 0, 0) });
                f.Controls.Add(tl);
                f.KeyPreview = true;
                f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) f.Close(); };
                Theme.Apply(f);
                f.StartPosition = FormStartPosition.CenterScreen;
                f.ShowInTaskbar = true;
                f.ShowDialog();
                return res;
            }
        }

        public static string[] Ask(IWin32Window owner, string title, string[] prompts, string[] defs)
        {
            if (AutoText != null) return AutoText(title);
            using (var f = Shell(title))
            {
                var tl = Stack();
                var boxes = new SearchBox[prompts.Length];
                for (int i = 0; i < prompts.Length; i++)
                {
                    tl.Controls.Add(new Label { Text = prompts[i], AutoSize = true, UseMnemonic = false, MaximumSize = new Size(Px(420), 0), Margin = new Padding(0, i == 0 ? 0 : Px(12), 0, Px(6)) });
                    boxes[i] = new SearchBox("", Font, Px(420), Px(6)) { Margin = Padding.Empty };
                    boxes[i].Box.Text = defs[i] ?? "";
                    boxes[i].Box.MaxLength = 200;
                    tl.Controls.Add(boxes[i]);
                }
                var ok = Button(L.T("確定"), Look.Primary);
                var cancel = Button(L.T("取消"));
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                tl.Controls.Add(Row(cancel, ok));
                f.Controls.Add(tl);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                Theme.Apply(f);
                return f.ShowDialog(owner) == DialogResult.OK ? boxes.Select(b => b.Box.Text.Trim()).ToArray() : null;
            }
        }

        // 不碰使用者的螢幕，直接請視窗把自己畫到圖片上（測試截圖用）
        public static void Snapshot(Form f, string file)
        {
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr dc = g.GetHdc();
                    Native.PrintWindow(f.Handle, dc, 2);
                    g.ReleaseHdc(dc);
                }
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
