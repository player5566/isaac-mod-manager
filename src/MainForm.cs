// 主視窗：版面、模組清單、資料夾、組合、套用。連線 Steam 的部分在 Online.cs。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IsaacModManager
{
    public partial class MainForm : Form
    {
        readonly Store st;
        readonly Options opt;
        readonly float S;
        readonly Font fN, fB, fTitle, fSmall;

        FlatButton bPreset, bSwitch, bSavePreset, bPresetMenu, bTools, bTheme, bPlay;
        FlatButton bOpenDir, bWorkshop, bCustom, bFixDeps, bGetMissing, bRgon, bOptional, bConfig;
        FlatButton btnApply, btnDiscard, btnUndo;
        FlatButton[] chips;
        FlatButton bSort;
        SplitContainer split1, split2;
        SmoothTree tree;
        SmoothList lv;
        SearchBox search;
        PictureBox pic;
        CopyText lblName, lblSub;
        Label lblCount, lblHint, lblNet;
        RichTextBox info;

        readonly Dictionary<string, Bitmap> thumbs = new Dictionary<string, Bitmap>();
        readonly Dictionary<string, string> nodeLabels = new Dictionary<string, string>();
        HashSet<string> problems = new HashSet<string>();
        string curKey = "all", curPreset, picFor, infoSig;
        int status, hot = -1, dropGap = -1, scrollTick;
        string sortKey = "name";
        bool sortRev, ready, busy, keepScroll;
        Dictionary<string, int> orderIndex;
        Mod detailMod;
        TreeNode dragHover;
        Timer liveTimer;
        int menusOpen;

        // 代號、選單上的字、對應的欄位（-1 = 沒有）
        static readonly object[][] SortModes = {
            new object[] { "name", "名稱", 0 },
            new object[] { "on", "開關狀態", 1 },
            new object[] { "updated", "上次更新", 4 },
            new object[] { "added", "加入時間", 4 },
            new object[] { "deps", "前置狀態", 2 },
            new object[] { "folder", "資料夾", 3 },
            new object[] { "custom", "自訂順序", -1 },
        };

        static readonly string[][] TagMap = {
            new[] { "角色", "Player Characters" },
            new[] { "音樂", "Music", "Audio" },
            new[] { "樓層與房間", "Floors", "Rooms" },
            new[] { "敵人與 Boss", "Enemies", "Bosses" },
            new[] { "道具", "Items", "Active Items", "Trinkets", "Familiars", "Cards", "Pills", "Pickups" },
            new[] { "挑戰", "Challenges" },
            new[] { "畫面與音效", "Graphics", "Shaders", "Sound Effects", "Babies" },
            new[] { "小調整", "Tweaks", "Removals", "Hazards" },
        };

        int Px(double v) { return (int)Math.Round(v * S); }

        // 測試截圖時視窗放在螢幕外，也不要搶走焦點
        protected override bool ShowWithoutActivation { get { return opt.Snapshot != null; } }

        public MainForm(Store store, Options options)
        {
            st = store;
            opt = options;
            Dlg.Init();
            S = Dlg.S;
            fN = Dlg.Font;
            fB = new Font("Microsoft JhengHei UI", 10f, FontStyle.Bold);
            fTitle = new Font("Microsoft JhengHei UI", 14f, FontStyle.Bold);
            fSmall = new Font("Microsoft JhengHei UI", 8.75f);
            Theme.Set((opt.Theme ?? st.Settings.Theme) != "light");
            ToolStripManager.Renderer = Theme.Renderer;

            Text = "以撒模組管理器";
            Font = fN;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            int w = st.Settings.WindowWidth > 0 ? st.Settings.WindowWidth : Px(1320);
            int h = st.Settings.WindowHeight > 0 ? st.Settings.WindowHeight : Px(820);
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(w, wa.Width), Math.Min(h, wa.Height));
            MinimumSize = new Size(Math.Min(Px(1040), wa.Width), Math.Min(Px(600), wa.Height));
            if (opt.Snapshot != null) { StartPosition = FormStartPosition.Manual; Location = new Point(-20000, 0); ShowInTaskbar = false; }
            else if (st.Settings.Maximized) WindowState = FormWindowState.Maximized;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            if (SortModes.Any(x => (string)x[0] == st.Settings.Sort)) { sortKey = st.Settings.Sort; sortRev = st.Settings.SortReverse; }
            BuildUi();
            Theme.Apply(this);

            Load += (s, e) =>
            {
                split1.SplitterDistance = Px(225);
                split2.SplitterDistance = Math.Max(Px(300), split2.Width - Px(350));
                FitColumns();
            };
            Shown += OnShown;
            Activated += (s, e) => { if (ready) SyncNow(); };
            FormClosing += OnClosing;
            KeyDown += OnKey;

            int news = st.UpdateNews();
            SafeSaveSettings();
            RebuildTree();
            PickDefaultPreset();
            RefreshList();
            LoadIcons(st.Mods);
            if (st.LoadWarning != null) SetHint(st.LoadWarning);
            else if (news > 0) SetHint("上次開啟之後有 " + news + " 個模組是新加入或更新過的，左邊「最近更新」可以看。");
            else SetHint(Store.GameRunning() ? "遊戲正在開著：改完要整個關掉再開才會生效。" : "點開關選好模組，再按「套用變更」（Ctrl+S）。把模組拖到左邊就能分類。");
        }

        // ---------- 版面 ----------

        void BuildUi()
        {
            // 上方：組合在左，工具在右
            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 1, Padding = new Padding(Px(10), Px(10), Px(10), Px(8)) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bPreset = Btn("", () => ShowMenu(bPreset, PresetListMenu()));
            bPreset.Drop = bPreset.Fill = true;
            bPreset.Width = Px(270);
            bPreset.Font = fB;
            bSwitch = Btn("切換成這個組合", () => LoadSelectedPreset(true));
            bSavePreset = Btn("存成新組合…", SaveNewPreset);
            bPresetMenu = Btn("組合管理", () => ShowMenu(bPresetMenu, PresetMenu()));
            bPresetMenu.Drop = true;
            bTools = Btn("工具", () => ShowMenu(bTools, ToolsMenu()));
            bTools.Drop = true;
            bTheme = Btn("", ToggleTheme);
            bPlay = Btn("▶  開始遊戲", Play);
            bPlay.Look = Look.Primary;
            bPlay.Font = fB;
            top.Controls.Add(Flow(bPreset, bSwitch, bSavePreset, bPresetMenu), 0, 0);
            top.Controls.Add(Flow(bTools, bTheme, bPlay), 2, 0);

            split1 = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = Px(8), TabStop = false };
            split2 = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, SplitterWidth = Px(8), TabStop = false };
            split1.Panel1.Padding = new Padding(Px(10), 0, 0, 0);
            split2.Panel2.Padding = new Padding(0, 0, Px(10), 0);
            split1.Panel2.Controls.Add(split2);

            // 左：資料夾
            tree = new SmoothTree
            {
                Dock = DockStyle.Fill, Font = fN, HideSelection = false, ShowLines = false, ShowRootLines = false, ShowPlusMinus = false,
                FullRowSelect = true, ItemHeight = Px(34), AllowDrop = true, DrawMode = TreeViewDrawMode.OwnerDrawAll, BorderStyle = BorderStyle.None
            };
            var tip = new Label { Text = "右鍵：新增資料夾、自動分類", Dock = DockStyle.Bottom, Font = fSmall, AutoSize = false, Height = Px(26), TextAlign = ContentAlignment.MiddleLeft, Tag = "sub" };
            split1.Panel1.Controls.Add(tree);
            split1.Panel1.Controls.Add(tip);
            tree.DrawNode += DrawNode;
            tree.AfterSelect += (s, e) => { if (e.Node != null && !busy) { curKey = e.Node.Name; RefreshList(); } };
            tree.NodeMouseClick += (s, e) => { if (e.Button == MouseButtons.Right) tree.SelectedNode = e.Node; };
            tree.DragOver += OnTreeDragOver;
            tree.DragDrop += OnTreeDragDrop;
            tree.DragLeave += (s, e) => SetDragHover(null);
            BuildTreeMenu();

            // 中：搜尋、篩選、清單
            var mid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            mid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            mid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            search = new SearchBox("搜尋名稱、備註…  (Ctrl+F)", fN, Px(205), Px(6)) { Margin = new Padding(0, Px(3), Px(8), Px(3)) };
            search.Box.TextChanged += (s, e) => RefreshList();
            chips = new[] { "全部", "開啟", "關閉", "未套用" }.Select((t, i) =>
            {
                var c = Btn(t, () => SetStatus(i));
                c.Look = Look.Chip;
                c.Padding = new Padding(Px(9), Px(3), Px(9), Px(3));
                c.Margin = new Padding(Px(2), Px(5), Px(2), Px(3));
                return c;
            }).ToArray();
            chips[0].On = true;
            var bAll = Btn("這一頁", () => { });
            bAll.Drop = true;
            bAll.Click += (s, e) => ShowMenu(bAll, MakeMenu(Item("全部勾選", () => SetMods(Listed(), true)), Item("全部取消", () => SetMods(Listed(), false))));
            bSort = Btn("", () => ShowMenu(bSort, SortMenu()));
            bSort.Drop = true;
            var bar = Flow(new Control[] { search }.Concat(chips).Concat(new[] { bAll, bSort }).ToArray());
            bar.Dock = DockStyle.Fill;
            bar.WrapContents = true;
            bar.Margin = new Padding(0, 0, 0, Px(4));

            lv = new SmoothList
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, OwnerDraw = true,
                BorderStyle = BorderStyle.None, Font = fN, Margin = Padding.Empty,
                SmallImageList = new ImageList { ImageSize = new Size(1, Px(40)) } // 只用來撐開每一列的高度
            };
            lv.Columns.Add("模組", Px(360));
            lv.Columns.Add("狀態", Px(76));
            lv.Columns.Add("前置", Px(114));
            lv.Columns.Add("資料夾", Px(90));
            lv.Columns.Add("上次更新", Px(94));
            ShowSort();
            lv.DrawColumnHeader += DrawHeader;
            lv.DrawItem += (s, e) => DrawRow(e.Graphics, e.Item, e.Bounds);
            // 系統會在背景上多疊一層自己的選取顏色，所以畫到第一格時整列再畫一次蓋掉
            lv.DrawSubItem += (s, e) => { if (e.ColumnIndex == 0) DrawRow(e.Graphics, e.Item, e.Item.Bounds); };
            lv.SelectedIndexChanged += (s, e) => { if (!busy && lv.SelectedItems.Count > 0) ShowDetails((Mod)lv.SelectedItems[0].Tag); };
            lv.ColumnClick += (s, e) =>
            {
                if (SortCol == e.Column) SetSort(sortKey, !sortRev);
                else SetSort((string)SortModes.First(x => (int)x[2] == e.Column)[0], false);
            };
            lv.ColumnWidthChanging += (s, e) => { e.Cancel = true; e.NewWidth = lv.Columns[e.ColumnIndex].Width; };
            lv.Resize += (s, e) => FitColumns();
            lv.MouseDown += OnListMouseDown;
            lv.MouseMove += (s, e) => { var it = lv.GetItemAt(Px(4), e.Y); SetHot(it == null ? -1 : it.Index); };
            lv.MouseLeave += (s, e) => SetHot(-1);
            lv.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Space && !e.Control) { var sel = SelectedMods(); if (sel.Count > 0) SetMods(sel, !sel[0].Want); e.Handled = e.SuppressKeyPress = true; }
                else if (e.Alt && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)) { NudgeMods(e.KeyCode == Keys.Up ? -1 : 1); e.Handled = e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.C) { CopyNames(SelectedMods()); e.Handled = e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.A) { lv.BeginUpdate(); foreach (ListViewItem it in lv.Items) it.Selected = true; lv.EndUpdate(); e.Handled = e.SuppressKeyPress = true; }
            };
            lv.ItemDrag += (s, e) =>
            {
                var folders = SelectedMods().Select(m => m.Folder).ToArray();
                if (folders.Length > 0) lv.DoDragDrop(new DataObject("ModFolders", folders), DragDropEffects.Move);
                SetDropGap(-1);
            };
            lv.AllowDrop = true;
            lv.DragOver += OnListDragOver;
            lv.DragDrop += OnListDragDrop;
            lv.DragLeave += (s, e) => SetDropGap(-1);
            var lvMenu = MakeMenu();
            lvMenu.Opening += (s, e) => { if (SelectedMods().Count == 0) { e.Cancel = true; return; } FillModMenu(lvMenu); e.Cancel = false; };
            lv.ContextMenuStrip = lvMenu;
            mid.Controls.Add(bar, 0, 0);
            mid.Controls.Add(lv, 0, 1);
            split2.Panel1.Controls.Add(mid);

            // 右：模組資訊
            var det = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            det.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(190)));
            for (int i = 0; i < 3; i++) det.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            det.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, Px(2), 0, Px(6)), Tag = "panel" };
            lblName = new CopyText(fTitle, Px(335), Px(80)) { Margin = new Padding(Px(2), 0, 0, Px(2)) };
            lblSub = new CopyText(fSmall, Px(335), Px(110)) { Margin = new Padding(Px(2), 0, 0, Px(6)), Tag = "sub" };
            bConfig = Btn("⚙ 模組設定…", () => OpenConfig(detailMod));
            bFixDeps = Btn("開啟缺的前置", FixDeps);
            bFixDeps.Tint = () => Theme.Warn;
            bGetMissing = Btn("去訂閱缺的前置", GetMissing);
            bGetMissing.Tint = () => Theme.Bad;
            bRgon = Btn("安裝懺悔龍…", OpenRgonSite);
            bRgon.Tint = () => Theme.Bad;
            bOpenDir = Btn("資料夾", () => OpenFolder(detailMod.Dir));
            bWorkshop = Btn("工作坊", () => OpenWorkshop(detailMod.WorkshopId));
            bCustom = Btn("名稱／備註…", () => EditCustom(detailMod));
            bOptional = Btn("可選前置…", () => EditOptional(detailMod));
            var btns = Flow(bConfig, bFixDeps, bRgon, bGetMissing, bOpenDir, bWorkshop, bCustom, bOptional);
            btns.Dock = DockStyle.Fill;
            btns.WrapContents = true;
            btns.Margin = new Padding(0, 0, 0, Px(6));
            foreach (Control c in btns.Controls) c.Margin = new Padding(0, 0, Px(6), Px(6));
            var card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(10), Px(8), Px(2), Px(8)), Margin = Padding.Empty, Tag = "panel" };
            info = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, Font = fN, LanguageOption = RichTextBoxLanguageOptions.UIFonts, TabStop = false };
            card.Controls.Add(info);
            foreach (var t in new TextBoxBase[] { lblName, lblSub, info }) t.ContextMenuStrip = CopyMenu(t);
            det.Controls.Add(pic, 0, 0);
            det.Controls.Add(lblName, 0, 1);
            det.Controls.Add(lblSub, 0, 2);
            det.Controls.Add(btns, 0, 3);
            det.Controls.Add(card, 0, 4);
            split2.Panel2.Controls.Add(det);

            // 下方：狀態列。連線進度另外放一格，才不會把其他訊息蓋掉
            var bot = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 3, RowCount = 1, Padding = new Padding(Px(12), Px(8), Px(10), Px(10)) };
            bot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lblCount = new Label { AutoSize = true, Font = fB, Anchor = AnchorStyles.Left, UseMnemonic = false };
            var mids = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(Px(12), 0, Px(8), 0), Height = Px(40) };
            mids.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            mids.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lblHint = new Label { Dock = DockStyle.Fill, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = Padding.Empty, Tag = "sub" };
            lblNet = new Label { Dock = DockStyle.Fill, Font = fSmall, UseMnemonic = false, AutoSize = false, Height = Px(17), AutoEllipsis = true, Margin = Padding.Empty, Visible = false, Tag = "sub" };
            mids.Controls.Add(lblHint, 0, 0);
            mids.Controls.Add(lblNet, 0, 1);
            btnUndo = Btn("復原上次套用", Undo);
            btnDiscard = Btn("放棄變更", () => { foreach (var m in st.Mods) m.Want = m.OnDisk; Restyle(); SetHint("已放棄未套用的變更。"); });
            btnApply = Btn("套用變更", () => DoApply());
            btnApply.Look = Look.Primary;
            btnApply.Font = fB;
            bot.Controls.Add(lblCount, 0, 0);
            bot.Controls.Add(mids, 1, 0);
            bot.Controls.Add(Flow(btnUndo, btnDiscard, btnApply), 2, 0);

            Controls.Add(split1);
            Controls.Add(bot);
            Controls.Add(top);
            Recolor();
        }

        FlatButton Btn(string text, Action act)
        {
            var b = Dlg.Button(text);
            b.Click += (s, e) => act();
            return b;
        }

        static FlowLayoutPanel Flow(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false };
            f.Controls.AddRange(cs);
            return f;
        }

        static ToolStripMenuItem Item(string text, Action act, bool enabled = true)
        {
            return new ToolStripMenuItem(text.Replace("&", "&&"), null, (s, e) => act()) { Enabled = enabled };
        }

        ContextMenuStrip MakeMenu(params ToolStripItem[] items)
        {
            var m = new ContextMenuStrip { Font = fN };
            m.Opened += (s, e) => menusOpen++;
            m.Closed += (s, e) => menusOpen--;
            m.Items.AddRange(items);
            return m;
        }

        // 測試時會換掉，免得蓋掉使用者剪貼簿裡的東西
        public static Action<string> ToClipboard = s => Clipboard.SetDataObject(s, true, 5, 60);

        void Copy(string text, string what)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { ToClipboard(text); SetHint("已複製" + what + "。"); }
            catch (Exception) { SetHint("剪貼簿正被別的程式佔用，再試一次。"); }
        }

        void CopyNames(List<Mod> mods)
        {
            if (mods.Count == 0) return;
            Copy(string.Join("\r\n", mods.Select(st.DisplayName)), mods.Count == 1 ? "「" + st.DisplayName(mods[0]) + "」" : " " + mods.Count + " 個模組的名稱");
        }

        ContextMenuStrip CopyMenu(TextBoxBase t)
        {
            var menu = MakeMenu(new ToolStripMenuItem("複製"));
            menu.Opening += (s, e) => menu.Items[0].Text = t.SelectionLength > 0 ? "複製選取的字" : "全部複製";
            menu.Items[0].Click += (s, e) => Copy((t.SelectionLength > 0 ? t.SelectedText : t.Text).Replace("\r", "").Replace("\n", "\r\n"), t.SelectionLength > 0 ? "選取的字" : "文字");
            return menu;
        }

        void ShowMenu(Control under, ContextMenuStrip menu)
        {
            menu.Closed += (s, e) => BeginInvoke((Action)menu.Dispose);
            menu.Show(under, new Point(0, under.Height + Px(2)));
        }

        // 灰色小字和主題按鈕上的字，換主題時要跟著變
        void Recolor()
        {
            Action<Control> walk = null;
            walk = c =>
            {
                if ((c.Tag as string) == "sub") c.ForeColor = Theme.Sub;
                foreach (Control x in c.Controls) walk(x);
            };
            walk(this);
            bTheme.Text = Theme.Dark ? "淺色模式" : "深色模式";
        }

        void ToggleTheme()
        {
            Theme.Set(!Theme.Dark);
            st.Settings.Theme = Theme.Dark ? "dark" : "light";
            SafeSaveSettings();
            Theme.Apply(this);
            Recolor();
            infoSig = null;
            Restyle();
        }

        void SetHint(string s) { lblHint.Text = s; }

        void SafeSaveSettings()
        {
            if (opt.Snapshot != null) return;
            try { st.SaveSettings(); } catch (Exception ex) { if (lblHint != null) SetHint("設定存檔失敗：" + ex.Message); }
        }

        bool SafeSavePresets()
        {
            try { st.SavePresets(); return true; }
            catch (Exception ex) { Dlg.Tell(this, "組合存檔失敗：" + ex.Message); return false; }
        }

        // ---------- 畫清單 ----------

        void FitColumns()
        {
            if (lv == null || lv.Columns.Count == 0) return;
            int rest = 0;
            for (int i = 1; i < lv.Columns.Count; i++) rest += lv.Columns[i].Width;
            int w = Math.Max(Px(180), lv.ClientSize.Width - rest);
            if (lv.Columns[0].Width != w) lv.Columns[0].Width = w;
        }

        const TextFormatFlags TF = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

        void DrawHeader(object s, DrawListViewColumnHeaderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.Bounds);
            string t = e.Header.Text + (SortCol == e.ColumnIndex ? (SortUp ? "  ▲" : "  ▼") : "");
            var r = new Rectangle(e.Bounds.X + Px(e.ColumnIndex == 0 ? 12 : 4), e.Bounds.Y, e.Bounds.Width - Px(8), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, t, fSmall, r, Theme.Sub, TF);
        }

        void SetHot(int i)
        {
            if (i == hot) return;
            int old = hot;
            hot = i;
            if (old >= 0 && old < lv.Items.Count) lv.Invalidate(lv.Items[old].Bounds);
            if (i >= 0) lv.Invalidate(lv.Items[i].Bounds);
        }

        void DrawRow(Graphics g, ListViewItem it, Rectangle b0)
        {
            var m = it.Tag as Mod;
            if (m == null || b0.Height == 0) return;
            var r = new Rectangle(b0.X, b0.Y, Math.Max(b0.Width, lv.ClientSize.Width), b0.Height);
            using (var b = new SolidBrush(it.Selected ? Theme.Select : it.Index == hot ? Theme.Hover : Theme.Panel)) g.FillRectangle(b, r);
            using (var p = new Pen(Theme.Mix(Theme.Panel, Theme.Border, 0.4))) g.DrawLine(p, r.X + Px(12), r.Bottom - 1, r.Right, r.Bottom - 1);

            bool pend = m.Want != m.OnDisk;
            int th = Px(17), x = r.X + Px(12);
            Gfx.Toggle(g, new Rectangle(x, r.Y + (r.Height - th) / 2, Px(31), th), m.Want, pend);
            x += Px(41);
            int ic = ThumbSize;
            Bitmap bmp;
            if (thumbs.TryGetValue(m.Folder, out bmp))
            {
                var ir = new Rectangle(x, r.Y + (r.Height - ic) / 2, ic, ic);
                g.DrawImage(bmp, ir);
                if (!m.Want) using (var b = new SolidBrush(Color.FromArgb(120, Theme.Panel))) g.FillRectangle(b, ir);
            }
            x += ic + Px(10);

            int c0 = r.X + lv.Columns[0].Width;
            string news = st.NewsOf(m), note = st.NoteOf(m);
            string sub = note != "" ? note : (m.IsWorkshopFolder ? "工作坊" : "本機") + (m.Version != null ? " · " + m.Version : "") + (st.DisplayName(m) != m.OrigName ? " · " + m.OrigName : "");
            int half = r.Height / 2;
            TextRenderer.DrawText(g, st.DisplayName(m), m.Want ? fB : fN, new Rectangle(x, r.Y + Px(2), c0 - x - Px(6), half), m.Want ? Theme.Text : Theme.Sub, TF);
            var sr = new Rectangle(x, r.Y + half - Px(1), c0 - x - Px(6), half - Px(2));
            if (news != null)
            {
                string tag = news == Store.NewMark ? "★ 新加入" : "★ 已更新";
                TextRenderer.DrawText(g, tag, fSmall, sr, Theme.Info, TF);
                int tw = TextRenderer.MeasureText(tag, fSmall).Width;
                sr = new Rectangle(sr.X + tw, sr.Y, Math.Max(1, sr.Width - tw), sr.Height);
            }
            TextRenderer.DrawText(g, sub, fSmall, sr, Theme.Mix(Theme.Sub, Theme.Panel, 0.15), TF);

            Color c = pend ? (m.Want ? Theme.Info : Theme.Bad) : m.Want ? Theme.Ok : Theme.Sub;
            Cell(g, r, 1, pend ? (m.Want ? "→ 將開啟" : "→ 將關閉") : m.Want ? "開啟" : "關閉", c, pend ? fB : fN);
            string dep = DepText(m, out c);
            Cell(g, r, 2, dep, c, fN);
            string f = st.FolderOf(m);
            Cell(g, r, 3, f == "" ? "—" : f, Theme.Sub, fN);
            var d = sortKey == "added" ? m.Added : m.Updated;
            Cell(g, r, 4, d == DateTime.MinValue ? "—" : d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Theme.Sub, fSmall);

            // 拖曳排序時，標出會放到哪裡
            if (dropGap >= 0 && (dropGap == it.Index || dropGap == it.Index + 1))
                using (var b = new SolidBrush(Theme.Info)) g.FillRectangle(b, r.X, dropGap == it.Index ? r.Y : r.Bottom - Px(2), r.Width, Px(2));
        }

        void Cell(Graphics g, Rectangle row, int col, string text, Color color, Font font)
        {
            int x = row.X;
            for (int i = 0; i < col; i++) x += lv.Columns[i].Width;
            TextRenderer.DrawText(g, text, font, new Rectangle(x + Px(4), row.Y, lv.Columns[col].Width - Px(8), row.Height), color, TF);
        }

        int ThumbSize { get { return Px(32); } }

        string DepText(Mod m, out Color color)
        {
            color = Theme.Sub;
            if (m.WorkshopId == null) return "";
            if (st.TwinsOf(m).Count > 0) { color = Theme.Bad; return "✖ 開了兩份"; }
            var reqs = st.ReqsOf(m);
            if (reqs == null) return st.NeedsCheck(m) ? "還沒查" : "";
            if (reqs.Count == 0) return "";
            int missing = reqs.Count(r => r.Bad && r.State == 2), off = reqs.Count(r => r.Bad && r.State == 1), must = reqs.Count(r => !r.Optional);
            if (!m.Want) return must > 0 ? "需要 " + must + " 個" : "";
            if (st.LacksRgon(m)) { color = Theme.Bad; return "✖ 需要懺悔龍"; }
            if (missing > 0) { color = Theme.Bad; return "✖ 沒訂閱 " + missing + " 個"; }
            if (off > 0) { color = Theme.Warn; return "⚠ 沒開 " + off + " 個"; }
            color = Theme.Ok;
            return "✓ 都有";
        }

        int DepRank(Mod m)
        {
            if (st.HasProblem(m)) return 0;
            var r = st.ReqsOf(m);
            return r == null ? 3 : r.Count == 0 ? 2 : 1;
        }

        // ---------- 清單內容 ----------

        List<Mod> SelectedMods() { return lv.SelectedItems.Cast<ListViewItem>().Select(i => (Mod)i.Tag).ToList(); }
        List<Mod> Listed() { return lv.Items.Cast<ListViewItem>().Select(i => (Mod)i.Tag).ToList(); }

        bool InNode(Mod m, string key)
        {
            if (key == "uncat") return st.FolderOf(m) == "";
            if (key == "local") return !m.IsWorkshopFolder;
            if (key == "problem") return problems.Contains(m.Folder);
            if (key == "news") return st.NewsOf(m) != null;
            if (key.StartsWith("f:")) return st.FolderOf(m) == key.Substring(2);
            return true;
        }

        bool IsVisible(Mod m)
        {
            if (!InNode(m, curKey)) return false;
            if (status == 1 && !m.Want || status == 2 && m.Want || status == 3 && m.Want == m.OnDisk) return false;
            string all = st.DisplayName(m) + "\n" + m.OrigName + "\n" + m.Folder + "\n" + st.NoteOf(m) + "\n" + st.FolderOf(m);
            // 用空白隔開的每個字都要符合
            return search.Box.Text.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries).All(q => all.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        int CompareMods(Mod a, Mod b)
        {
            int r = 0;
            if (sortKey == "custom") return orderIndex[a.Folder].CompareTo(orderIndex[b.Folder]);
            if (sortKey == "on") r = b.Want.CompareTo(a.Want);
            else if (sortKey == "deps") r = DepRank(a).CompareTo(DepRank(b));
            else if (sortKey == "updated") r = b.Updated.CompareTo(a.Updated);
            else if (sortKey == "added") r = b.Added.CompareTo(a.Added);
            else if (sortKey == "folder")
            {
                string x = st.FolderOf(a), y = st.FolderOf(b);
                r = x == y ? 0 : x == "" ? 1 : y == "" ? -1 : st.Settings.Folders.IndexOf(x).CompareTo(st.Settings.Folders.IndexOf(y));
            }
            if (r != 0) return sortRev ? -r : r;
            r = string.Compare(st.DisplayName(a), st.DisplayName(b), StringComparison.CurrentCultureIgnoreCase);
            if (r == 0) r = string.CompareOrdinal(a.Folder, b.Folder);
            return sortKey == "name" && sortRev ? -r : r;
        }

        // ---------- 排序 ----------

        int SortCol { get { return (int)SortModes.First(x => (string)x[0] == sortKey)[2]; } }
        // 日期預設是新的在前，所以箭頭方向跟其他欄相反
        bool SortUp { get { return sortRev == (sortKey == "updated" || sortKey == "added"); } }

        void ShowSort()
        {
            bSort.Text = "排序：" + SortModes.First(x => (string)x[0] == sortKey)[1];
            lv.Columns[4].Text = sortKey == "added" ? "加入時間" : "上次更新";
        }

        void SetSort(string key, bool rev)
        {
            // 第一次用自訂順序時，從現在看到的排列開始調，不用從頭排
            if (key == "custom" && st.Settings.Order == null) st.Settings.Order = CurrentOrder();
            sortKey = key;
            sortRev = rev && key != "custom";
            st.Settings.Sort = sortKey;
            st.Settings.SortReverse = sortRev;
            SafeSaveSettings();
            ShowSort();
            RefreshList();
            if (lv.Items.Count > 0) lv.EnsureVisible(0);
            if (key == "custom") SetHint("自訂順序：直接上下拖曳模組就能排，或選好後按 Alt+↑、Alt+↓。");
        }

        List<string> CurrentOrder()
        {
            orderIndex = st.OrderIndex();
            var l = st.Mods.ToList();
            l.Sort(CompareMods);
            return l.Select(m => m.Folder).ToList();
        }

        ContextMenuStrip SortMenu()
        {
            var menu = MakeMenu();
            foreach (var x in SortModes)
            {
                string k = (string)x[0];
                if (k == "custom") menu.Items.Add(new ToolStripSeparator());
                var it = Item((string)x[1] + (k == "custom" ? "（自己拖曳）" : ""), () => SetSort(k, false));
                it.Checked = k == sortKey;
                menu.Items.Add(it);
            }
            if (sortKey != "custom" && st.Settings.Order != null)
                menu.Items.Add(Item("用現在的排列重設自訂順序…", () =>
                {
                    if (!Dlg.Confirm(this, "要用現在看到的排列蓋掉你原本排好的自訂順序嗎？", "蓋掉")) return;
                    st.Settings.Order = CurrentOrder();
                    SetSort("custom", false);
                }));
            menu.Items.Add(new ToolStripSeparator());
            string rev = sortKey == "updated" || sortKey == "added" ? "舊的在前" : "順序反過來";
            var ri = Item(rev, () => SetSort(sortKey, !sortRev), sortKey != "custom");
            ri.Checked = sortRev;
            menu.Items.Add(ri);
            return menu;
        }

        // 把選取的模組放到第 gap 個空隙（0 = 最上面）。畫面有篩選時，只跟看得到的模組比位置。
        void MoveToGap(List<Mod> mods, int gap)
        {
            var all = Listed();
            var set = new HashSet<Mod>(mods);
            var moved = all.Where(set.Contains).Select(m => m.Folder).ToList();
            var next = all.Skip(gap).FirstOrDefault(m => !set.Contains(m));
            var prev = all.Take(gap).LastOrDefault(m => !set.Contains(m));
            if (moved.Count == 0 || next == null && prev == null) return;
            // 有上一個就跟著上一個，這樣在資料夾裡拖到最後時不會跑太遠
            if (prev != null) st.MoveInOrder(moved, prev.Folder, true); else st.MoveInOrder(moved, next.Folder, false);
            SafeSaveSettings();
            keepScroll = true;
            try { RefreshList(); } finally { keepScroll = false; }
            if (lv.SelectedItems.Count > 0)
            {
                lv.SelectedItems[0].Focused = true;
                lv.SelectedItems[lv.SelectedItems.Count - 1].EnsureVisible();
                lv.SelectedItems[0].EnsureVisible();
            }
        }

        void NudgeMods(int dir)
        {
            if (sortKey != "custom") { SetHint("要調整順序，先把「排序」改成「自訂順序」。"); return; }
            var idx = lv.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();
            if (idx.Count == 0) return;
            int gap = dir < 0 ? idx[0] - 1 : idx[idx.Count - 1] + 2;
            if (gap < 0 || gap > lv.Items.Count) return;
            MoveToGap(SelectedMods(), gap);
        }

        void SetDropGap(int g)
        {
            if (g == dropGap) return;
            dropGap = g;
            lv.Invalidate();
        }

        void OnListDragOver(object sender, DragEventArgs e)
        {
            e.Effect = DragDropEffects.None;
            if (!e.Data.GetDataPresent("ModFolders")) return;
            if (sortKey != "custom") { SetHint("想自己排順序的話，先把「排序」改成「自訂順序」。拖到左邊的資料夾則是分類。"); return; }
            if (lv.Items.Count == 0) return;
            int y = lv.PointToClient(new Point(e.X, e.Y)).Y;
            // 拖到上下邊緣時自動捲動
            int top = lv.TopItem != null ? lv.TopItem.Index : 0, rowH = lv.Items[0].Bounds.Height, head = lv.Items[top].Bounds.Y;
            if (Environment.TickCount - scrollTick > 70)
            {
                int to = y < head + rowH / 2 ? top - 1 : y > lv.ClientSize.Height - rowH / 2 ? top + (lv.ClientSize.Height - head) / rowH : -1;
                if (to >= 0 && to < lv.Items.Count) { lv.EnsureVisible(to); scrollTick = Environment.TickCount; }
            }
            var it = lv.GetItemAt(Px(4), y);
            SetDropGap(it == null ? (y < head ? top : lv.Items.Count) : y < it.Bounds.Y + it.Bounds.Height / 2 ? it.Index : it.Index + 1);
            e.Effect = DragDropEffects.Move;
        }

        void OnListDragDrop(object sender, DragEventArgs e)
        {
            int gap = dropGap;
            SetDropGap(-1);
            var folders = e.Data.GetData("ModFolders") as string[];
            if (gap < 0 || folders == null || sortKey != "custom") return;
            MoveToGap(st.Mods.Where(m => folders.Contains(m.Folder)).ToList(), gap);
        }

        void FindProblems() { problems = new HashSet<string>(st.Mods.Where(st.HasProblem).Select(m => m.Folder)); }

        void SetStatus(int i)
        {
            status = i;
            for (int k = 0; k < chips.Length; k++) chips[k].On = k == i;
            RefreshList();
        }

        void RefreshList()
        {
            FindProblems();
            var sel = new HashSet<string>(SelectedMods().Select(m => m.Folder));
            string topItem = lv.TopItem != null ? ((Mod)lv.TopItem.Tag).Folder : null;
            int topIndex = lv.TopItem != null ? lv.TopItem.Index : 0;
            var list = st.Mods.Where(IsVisible).ToList();
            orderIndex = st.OrderIndex();
            list.Sort(CompareMods);
            busy = true;
            hot = -1;
            lv.BeginUpdate();
            lv.Items.Clear();
            lv.Items.AddRange(list.Select(m => new ListViewItem(st.DisplayName(m)) { Tag = m, Selected = sel.Contains(m.Folder) }).ToArray());
            lv.EndUpdate();
            FitColumns();
            // 平常跟著原本最上面那個模組走；手動排序時停在原地，不然拖動最上面那列會整個跳走
            int back = keepScroll ? Math.Min(topIndex, list.Count - 1) : list.FindIndex(m => m.Folder == topItem);
            if (back > 0) try { lv.TopItem = lv.Items[back]; } catch { }
            busy = false;
            Restyle();
        }

        // 只有狀態變了、清單成員沒變時用這個，比重建快很多，也不會跳動
        void Restyle()
        {
            FindProblems();
            lv.Invalidate();
            UpdateCounts();
            if (detailMod != null && !st.Mods.Contains(detailMod)) st.ByFolder.TryGetValue(detailMod.Folder, out detailMod);
            if (detailMod == null && st.Mods.Count > 0) detailMod = lv.Items.Count > 0 ? (Mod)lv.Items[0].Tag : st.Mods[0];
            if (detailMod != null) ShowDetails(detailMod);
        }

        void UpdateCounts()
        {
            int chg = st.ChangedCount();
            lblCount.Text = "開啟 " + st.Mods.Count(m => m.Want) + " / " + st.Mods.Count + (chg > 0 ? "　未套用 " + chg : "");
            lblCount.ForeColor = chg > 0 ? Theme.Info : Theme.Text;
            btnApply.Enabled = btnDiscard.Enabled = chg > 0;
            btnApply.Text = chg > 0 ? "套用 " + chg + " 個變更" : "套用變更";
            btnUndo.Enabled = chg == 0 && st.FindPreset(Store.AutoBackupName) != null && !st.IsCurrent(st.FindPreset(Store.AutoBackupName));
            var p = SelectedPreset();
            bPreset.Text = p == null ? (st.Presets.presets.Any(x => x.Name != Store.AutoBackupName) ? "選一個組合" : "還沒有組合") : (st.IsCurrent(p) ? "● " : "") + p.Name;
            bSwitch.Enabled = p != null;
            tree.Invalidate();
        }

        void OnListMouseDown(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var it = lv.GetItemAt(Px(4), e.Y);
            if (it == null || e.X - it.Bounds.X > Px(48)) return;
            var m = (Mod)it.Tag;
            SetMods(new List<Mod> { m }, !m.Want);
        }

        // 所有「開／關」都走這裡，前置和警告的處理才會一致
        void SetMods(List<Mod> list, bool on)
        {
            if (list.Count == 0) return;
            var before = list.Select(m => m.Want).ToList();
            foreach (var m in list) m.Want = on;
            if (on && AskRgon(list.Where((m, i) => !before[i] && st.LacksRgon(m)).ToList(), "先不裝，照樣勾選") == 2)
            {
                for (int i = 0; i < list.Count; i++) if (st.LacksRgon(list[i])) list[i].Want = before[i];
                list = list.Where(m => m.Want).ToList();
                if (list.Count == 0) { Restyle(); SetHint("沒有勾選。裝好懺悔龍之後再開就可以了。"); return; }
            }
            var added = on && st.Settings.AutoEnableDeps ? st.EnableDepsOf(list) : new List<Mod>();
            string who = list.Count == 1 ? "「" + st.DisplayName(list[0]) + "」" : list.Count + " 個模組";
            string hint = (on ? "已勾選" : "已取消") + who;
            if (added.Count > 0) hint += "，一併開啟前置：" + Names(added);
            var twins = on ? list.SelectMany(st.TwinsOf).Distinct().ToList() : new List<Mod>();
            if (twins.Count > 0) hint = "注意：" + who + "同時開了兩份（" + Names(twins) + "），只留一份比較安全。";
            if (!on)
            {
                var broken = list.SelectMany(st.BrokenBy).Distinct().ToList();
                if (broken.Count > 0) hint = "注意：" + Names(broken) + " 需要" + who + "，關掉可能會出錯。";
            }
            Restyle();
            SetHint(hint);
        }

        // ---------- 需要懺悔龍的模組 ----------

        const string RgonSite = "https://repentogon.com/install_zh.html";
        bool rgonOk;      // 這次開著管理器時，使用者已經知道了，不用每勾一個都問
        bool rgonWaiting; // 開過官網，等他裝好

        const string RgonAfter = "裝好之後：\n・管理器不用重開，會自己發現\n・遊戲如果開著，要整個關掉，再按「開始遊戲」\n・電腦不用重開";

        void OpenRgonSite()
        {
            rgonWaiting = rgonOk = true;
            try { StartProc(RgonSite, ""); SetHint("已打開懺悔龍的安裝說明。裝好後管理器會自己發現，不用重開。"); }
            catch (Exception ex) { SetHint("打不開網頁：" + ex.Message + "　網址：" + RgonSite); }
        }

        // 有模組需要懺悔龍，但遊戲沒裝。回傳 0 = 去官網了、1 = 不管它、2 = 取消
        int AskRgon(List<Mod> need, string anyway)
        {
            if (need.Count == 0 || rgonOk) return 1;
            string who = need.Count == 1 ? "「" + st.DisplayName(need[0]) + "」" : "這些模組：\n" + Lines(need.Select(m => "・" + st.DisplayName(m)).ToList()) + "\n\n";
            int a = Dlg.Choose(this, who + "需要懺悔龍（REPENTOGON），但遊戲還沒安裝它，直接玩可能會出錯。\n懺悔龍要用它自己的啟動器安裝，只訂閱工作坊沒有用。\n\n" + RgonAfter, "打開官網安裝說明", anyway, "取消");
            if (a == 0) OpenRgonSite();
            else if (a == 1) rgonOk = true;
            return a;
        }

        // 剛發現懺悔龍裝好了
        void RgonReady()
        {
            // 安裝用的啟動器多半還開著，順便記住它在哪，之後「開始遊戲」就找得到
            string p = Launcher.RunningPath();
            if (p != null) { st.Settings.LauncherPath = p; st.Settings.NoLauncher = false; SafeSaveSettings(); }
            SetHint("發現懺悔龍裝好了。" + RgonNext());
        }

        static string RgonNext()
        {
            return Store.GameRunning() ? "遊戲正開著，要整個關掉，再按「開始遊戲」才會有懺悔龍。" : "管理器不用重開，直接按「開始遊戲」就可以了。";
        }

        string Names(List<Mod> l) { return string.Join("、", l.Take(4).Select(st.DisplayName)) + (l.Count > 4 ? " 等 " + l.Count + " 個" : ""); }

        // ---------- 資料夾樹 ----------

        void RebuildTree()
        {
            FindProblems();
            busy = true;
            tree.BeginUpdate();
            tree.Nodes.Clear();
            nodeLabels.Clear();
            AddNode("all", "全部模組", 0);
            AddNode("news", "最近更新", 5);
            AddNode("problem", "前置有問題", 4);
            AddNode("local", "本機（自己做的）", 3);
            foreach (var f in st.Settings.Folders) AddNode("f:" + f, f, 2);
            AddNode("uncat", "未分類", 1);
            var n = tree.Nodes[curKey] ?? tree.Nodes["all"];
            curKey = n.Name;
            tree.SelectedNode = n;
            tree.EndUpdate();
            busy = false;
        }

        void AddNode(string key, string label, int img)
        {
            tree.Nodes.Add(key, label).Tag = img;
            nodeLabels[key] = label;
        }

        void DrawNode(object s, DrawTreeNodeEventArgs e)
        {
            if (e.Bounds.Height == 0) return;
            var n = e.Node;
            var g = e.Graphics;
            var r = new Rectangle(0, e.Bounds.Y, tree.ClientSize.Width, tree.ItemHeight);
            using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, r);
            bool sel = n == tree.SelectedNode, drag = n == dragHover;
            if (sel || drag)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Gfx.Rounded(new Rectangle(Px(4), r.Y + Px(2), r.Width - Px(9), r.Height - Px(4)), Px(5)))
                using (var b = new SolidBrush(drag ? Theme.Mix(Theme.Panel, Theme.Info, 0.35) : Theme.Select)) g.FillPath(b, p);
                g.SmoothingMode = SmoothingMode.Default;
            }
            int ic = Px(17);
            Gfx.TreeIcon(g, (int)n.Tag, new Rectangle(Px(13), r.Y + (r.Height - ic) / 2, ic, ic));
            var ms = st.Mods.Where(m => InNode(m, n.Name)).ToList();
            bool alert = n.Name == "problem" || n.Name == "news";
            string cnt = alert ? (ms.Count > 0 ? ms.Count.ToString() : "") : ms.Count(m => m.Want) + "/" + ms.Count;
            int cw = TextRenderer.MeasureText(cnt, fSmall).Width;
            Color cc = alert ? (n.Name == "problem" ? Theme.Warn : Theme.Info) : Theme.Sub;
            TextRenderer.DrawText(g, cnt, fSmall, new Rectangle(r.Width - cw - Px(10), r.Y, cw + 2, r.Height), cc, TF);
            TextRenderer.DrawText(g, n.Text, sel ? fB : fN, new Rectangle(Px(37), r.Y, r.Width - Px(50) - cw, r.Height), alert && ms.Count == 0 ? Theme.Sub : Theme.Text, TF);
        }

        void BuildTreeMenu()
        {
            var menu = MakeMenu();
            menu.Opening += (s, e) =>
            {
                var n = tree.SelectedNode;
                bool isF = n != null && n.Name.StartsWith("f:");
                menu.Items.Clear();
                menu.Items.Add(Item("新增資料夾…", () => NewFolder()));
                menu.Items.Add(Item("重新命名…", RenameFolder, isF));
                menu.Items.Add(Item("刪除資料夾", DeleteFolder, isF));
                menu.Items.Add(Item("往上移", () => MoveFolder(-1), isF));
                menu.Items.Add(Item("往下移", () => MoveFolder(1), isF));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(Item("這裡全部開啟", () => SetMods(st.Mods.Where(m => InNode(m, n.Name)).ToList(), true), n != null));
                menu.Items.Add(Item("這裡全部關閉", () => SetMods(st.Mods.Where(m => InNode(m, n.Name)).ToList(), false), n != null));
                menu.Items.Add(new ToolStripSeparator());
                if (curKey == "news") menu.Items.Add(Item("全部標成看過了", ClearNews, st.Settings.News.Count > 0));
                menu.Items.Add(Item("依工作坊標籤自動分類未分類的模組…", () => { var _ = AutoClassify(); }));
                e.Cancel = false;
            };
            tree.ContextMenuStrip = menu;
        }

        void ClearNews()
        {
            st.Settings.News.Clear();
            SafeSaveSettings();
            RefreshList();
        }

        string NewFolder()
        {
            var r = Dlg.Ask(this, "新增資料夾", new[] { "資料夾名稱：" }, new[] { "" });
            if (r == null || r[0] == "") return null;
            if (st.Settings.Folders.Contains(r[0])) { Dlg.Tell(this, "已經有「" + r[0] + "」這個資料夾了。"); return r[0]; }
            st.Settings.Folders.Add(r[0]);
            SafeSaveSettings();
            RebuildTree();
            Restyle();
            SetHint("已新增資料夾「" + r[0] + "」。把模組拖進去，或在模組上按右鍵 →「移到資料夾」。");
            return r[0];
        }

        string CurFolder() { return curKey.StartsWith("f:") ? curKey.Substring(2) : null; }

        void RenameFolder()
        {
            string old = CurFolder();
            if (old == null) return;
            var r = Dlg.Ask(this, "重新命名資料夾", new[] { "新的名稱：" }, new[] { old });
            if (r == null || r[0] == "" || r[0] == old) return;
            if (st.Settings.Folders.Contains(r[0])) { Dlg.Tell(this, "已經有「" + r[0] + "」這個資料夾了。"); return; }
            st.Settings.Folders[st.Settings.Folders.IndexOf(old)] = r[0];
            foreach (var k in st.Settings.Assign.Keys.ToList()) if (st.Settings.Assign[k] == old) st.Settings.Assign[k] = r[0];
            SafeSaveSettings();
            curKey = "f:" + r[0];
            RebuildTree();
            RefreshList();
        }

        void DeleteFolder()
        {
            string name = CurFolder();
            if (name == null || !Dlg.Confirm(this, "刪除資料夾「" + name + "」？\n裡面的模組會回到「未分類」，模組本身不會被刪除。", "刪除資料夾")) return;
            st.Settings.Folders.Remove(name);
            foreach (var k in st.Settings.Assign.Keys.ToList()) if (st.Settings.Assign[k] == name) st.Settings.Assign.Remove(k);
            SafeSaveSettings();
            curKey = "all";
            RebuildTree();
            RefreshList();
        }

        void MoveFolder(int dir)
        {
            string name = CurFolder();
            var fs = st.Settings.Folders;
            int i = fs.IndexOf(name), j = i + dir;
            if (i < 0 || j < 0 || j >= fs.Count) return;
            fs[i] = fs[j];
            fs[j] = name;
            SafeSaveSettings();
            RebuildTree();
        }

        void AssignMods(ICollection<string> folders, string target)
        {
            foreach (var f in folders)
                if (target == "") st.Settings.Assign.Remove(f); else st.Settings.Assign[f] = target;
            SafeSaveSettings();
            RefreshList();
            SetHint("已把 " + folders.Count + " 個模組移到「" + (target == "" ? "未分類" : target) + "」。");
        }

        void SetDragHover(TreeNode n)
        {
            if (dragHover == n) return;
            dragHover = n;
            tree.Invalidate();
        }

        void OnTreeDragOver(object sender, DragEventArgs e)
        {
            var n = tree.GetNodeAt(tree.PointToClient(new Point(e.X, e.Y)));
            bool ok = e.Data.GetDataPresent("ModFolders") && n != null && (n.Name == "uncat" || n.Name.StartsWith("f:"));
            e.Effect = ok ? DragDropEffects.Move : DragDropEffects.None;
            SetDragHover(ok ? n : null);
        }

        void OnTreeDragDrop(object sender, DragEventArgs e)
        {
            var n = dragHover;
            SetDragHover(null);
            var folders = e.Data.GetData("ModFolders") as string[];
            if (n == null || folders == null) return;
            AssignMods(folders, n.Name == "uncat" ? "" : n.Name.Substring(2));
        }

        async Task AutoClassify()
        {
            var targets = st.Mods.Where(m => st.FolderOf(m) == "").ToList();
            if (targets.Count == 0) { Dlg.Tell(this, "沒有未分類的模組。"); return; }
            if (!Dlg.Confirm(this, "要把 " + targets.Count + " 個「未分類」的模組依工作坊標籤自動分到資料夾嗎？\n已經分好的模組不會被動到，之後也可以再拖動調整。", "自動分類")) return;
            var noTags = targets.Where(m => m.WorkshopId != null && (st.EntryOf(m) == null || st.EntryOf(m).Tags == null)).Select(m => m.WorkshopId).Distinct().ToList();
            if (noTags.Count > 0 && !opt.Offline)
            {
                SetHint("正在向 Steam 讀取分類標籤…");
                try { await FetchDetails(noTags); st.SaveDeps(); } catch { }
                if (IsDisposed) return;
            }
            var count = Classify(targets.Where(m => st.FolderOf(m) == ""));
            SafeSaveSettings();
            RebuildTree();
            RefreshList();
            SetHint("已分類：" + string.Join("、", count.OrderByDescending(k => k.Value).Select(k => k.Key + " " + k.Value)));
        }

        Dictionary<string, int> Classify(IEnumerable<Mod> targets)
        {
            var libRe = new Regex(@"lib\b|lib_|api\b|library|\blib", RegexOptions.IgnoreCase);
            var count = new Dictionary<string, int>();
            foreach (var m in targets.ToList())
            {
                var e = st.EntryOf(m);
                var tags = e != null && e.Tags != null ? e.Tags : new List<string>();
                string f;
                if (st.DependentsOf(m).Count > 0 || libRe.IsMatch(m.OrigName) || libRe.IsMatch(m.Folder)) f = "前置模組";
                else if (!m.IsWorkshopFolder) f = "自己做的";
                else f = TagMap.Where(row => row.Skip(1).Any(tags.Contains)).Select(row => row[0]).FirstOrDefault() ?? "其他";
                if (!st.Settings.Folders.Contains(f)) st.Settings.Folders.Add(f);
                st.Settings.Assign[m.Folder] = f;
                int c;
                count.TryGetValue(f, out c);
                count[f] = c + 1;
            }
            return count;
        }

        // ---------- 模組右鍵選單 ----------

        void FillModMenu(ContextMenuStrip menu)
        {
            menu.Items.Clear();
            var sel = SelectedMods();
            var folders = sel.Select(m => m.Folder).ToArray();
            string n = sel.Count > 1 ? "這 " + sel.Count + " 個" : "";
            menu.Items.Add(Item("開啟" + n, () => SetMods(sel, true)));
            menu.Items.Add(Item("關閉" + n, () => SetMods(sel, false)));
            menu.Items.Add(new ToolStripSeparator());
            var move = new ToolStripMenuItem("移到資料夾");
            foreach (var f in st.Settings.Folders) { string ff = f; move.DropDownItems.Add(Item(f, () => AssignMods(folders, ff))); }
            move.DropDownItems.Add(Item("未分類", () => AssignMods(folders, "")));
            move.DropDownItems.Add(new ToolStripSeparator());
            move.DropDownItems.Add(Item("新資料夾…", () => { string x = NewFolder(); if (x != null) AssignMods(folders, x); }));
            menu.Items.Add(move);
            menu.Items.Add(Item(sel.Count > 1 ? "複製這 " + sel.Count + " 個的名稱（Ctrl+C）" : "複製名稱（Ctrl+C）", () => CopyNames(sel)));
            if (sortKey == "custom")
            {
                var ord = new ToolStripMenuItem("調整順序");
                ord.DropDownItems.Add(Item("移到最上面", () => MoveToGap(sel, 0)));
                ord.DropDownItems.Add(Item("往上移（Alt+↑）", () => NudgeMods(-1)));
                ord.DropDownItems.Add(Item("往下移（Alt+↓）", () => NudgeMods(1)));
                ord.DropDownItems.Add(Item("移到最下面", () => MoveToGap(sel, lv.Items.Count)));
                menu.Items.Add(ord);
            }
            if (sel.Any(m => m.WorkshopId != null))
                menu.Items.Add(Item("重新檢查前置（連線 Steam）", () => { var _ = CheckOnline(sel); }, !checking && !opt.Offline));
            if (sel.Any(m => st.NewsOf(m) != null))
                menu.Items.Add(Item("標成看過了", () => { foreach (var f in folders) st.Settings.News.Remove(f); SafeSaveSettings(); RefreshList(); }));
            if (sel.Count != 1) return;
            var one = sel[0];
            menu.Items.Add(new ToolStripSeparator());
            if (st.DataDirOf(one) != null) menu.Items.Add(Item("⚙ 模組設定…", () => OpenConfig(one)));
            else foreach (var t in TargetsOf(one)) { var target = t; menu.Items.Add(Item("⚙「" + st.DisplayName(t) + "」的設定…", () => OpenConfig(target, one))); }
            menu.Items.Add(Item("自訂名稱／備註…", () => EditCustom(one)));
            menu.Items.Add(Item("開啟模組資料夾", () => OpenFolder(one.Dir)));
            if (one.WorkshopId != null) menu.Items.Add(Item("開啟工作坊頁面", () => OpenWorkshop(one.WorkshopId)));
        }

        void EditCustom(Mod m)
        {
            string cur;
            st.Settings.CustomNames.TryGetValue(m.Folder, out cur);
            var r = Dlg.Ask(this, "自訂名稱／備註", new[] { "顯示名稱（留空 = 用原本的「" + m.OrigName + "」）：", "備註：" }, new[] { cur, st.NoteOf(m) });
            if (r == null) return;
            if (r[0] == "" || r[0] == m.OrigName) st.Settings.CustomNames.Remove(m.Folder); else st.Settings.CustomNames[m.Folder] = r[0];
            if (r[1] == "") st.Settings.Notes.Remove(m.Folder); else st.Settings.Notes[m.Folder] = r[1];
            SafeSaveSettings();
            RefreshList();
        }

        static void OpenFolder(string dir) { try { Process.Start("explorer.exe", "\"" + dir + "\""); } catch { } }

        static void OpenWorkshop(string id)
        {
            if (id == null || !Regex.IsMatch(id, "^[0-9]+$")) return;
            try { Process.Start("steam://url/CommunityFilePage/" + id); }
            catch { try { Process.Start("https://steamcommunity.com/sharedfiles/filedetails/?id=" + id); } catch { } }
        }

        // ---------- 右邊資訊 ----------

        void ShowDetails(Mod m)
        {
            detailMod = m;
            string pk = m.Folder + "|" + m.ThumbFile;
            if (picFor != pk)
            {
                picFor = pk;
                var old = pic.Image;
                pic.Image = Gfx.LoadCopy(m.ThumbFile) ?? Gfx.Placeholder(st.DisplayName(m), m.Folder, Px(150));
                if (old != null) old.Dispose();
            }
            lblName.Show(st.DisplayName(m));
            var sub = new List<string>();
            if (st.DisplayName(m) != m.OrigName) sub.Add("原名：" + m.OrigName);
            sub.Add((m.IsWorkshopFolder ? "工作坊模組" : "本機模組") + (m.Version != null ? "　版本 " + m.Version : ""));
            sub.Add("資料夾：" + m.Folder);
            lblSub.Show(string.Join("\n", sub));

            var reqs = st.ReqsOf(m);
            ShowInfo(m, reqs);
            bWorkshop.Visible = m.WorkshopId != null;
            bFixDeps.Visible = reqs != null && reqs.Any(r => r.Bad && r.State == 1);
            bGetMissing.Visible = reqs != null && reqs.Any(r => r.Bad && r.State == 2);
            bRgon.Visible = reqs != null && reqs.Any(r => r.State == 4);
            bOptional.Visible = reqs != null && reqs.Any(r => r.State != 3);
            ShowConfigButton(m);
        }

        // ---------- 漢化模組：自己沒有設定，改的是別的模組的 ----------

        readonly Dictionary<string, List<string>> targets = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        List<Mod> TargetsOf(Mod m)
        {
            List<string> l;
            Mod x;
            return m == null || !targets.TryGetValue(m.Folder, out l) ? new List<Mod>() : l.Select(f => st.ByFolder.TryGetValue(f, out x) ? x : null).Where(t => t != null && st.DataDirOf(t) != null).ToList();
        }

        async void ShowConfigButton(Mod m)
        {
            bool own = st.DataDirOf(m) != null;
            bConfig.Visible = own || TargetsOf(m).Count > 0;
            if (own || targets.ContainsKey(m.Folder) || !Companions.LooksLike(m)) return;
            // 要翻模組的程式碼，放到背景做；同一個模組只查一次
            targets[m.Folder] = new List<string>();
            var all = st.Mods.ToList();
            List<string> found = null;
            try { found = await Task.Run(() => Companions.TargetsOf(m, all, x => st.DataDirOf(x) != null).Select(x => x.Folder).ToList()); }
            catch { }
            if (IsDisposed || found == null) return;
            targets[m.Folder] = found;
            if (detailMod != null && string.Equals(detailMod.Folder, m.Folder, StringComparison.OrdinalIgnoreCase)) bConfig.Visible = st.DataDirOf(detailMod) != null || TargetsOf(detailMod).Count > 0;
        }

        void ShowInfo(Mod m, List<ReqStatus> reqs)
        {
            var seg = new List<Tuple<string, Color, bool>>();
            Action<string, Color, bool> add = (t, c, b) => seg.Add(Tuple.Create(t + "\n", c, b));
            string news = st.NewsOf(m), note = st.NoteOf(m);
            if (note != "") { add("備註", Theme.Sub, true); add(note + "\n", Theme.Text, false); }
            if (news == Store.NewMark) add("★ 新加入的模組\n", Theme.Info, true);
            else if (news != null)
            {
                add("★ 最近更新過（" + news + "）", Theme.Info, true);
                add(m.IsWorkshopFolder ? "如果你改過它的檔案，這次更新可能已經蓋掉了。\n" : "", Theme.Sub, false);
            }
            var twins = st.TwinsOf(m);
            if (twins.Count > 0) add("✗ 同一個模組開了兩份：" + Names(twins) + "\n　建議只留一份。\n", Theme.Bad, true);
            if (m.WorkshopId != null)
            {
                add("前置模組", Theme.Sub, true);
                if (reqs == null) add(st.NeedsCheck(m) ? "還沒檢查，連上 Steam 後會自動查。" : "工作坊上查不到這個模組。", Theme.Sub, false);
                else if (reqs.Count == 0) add("不需要其他模組。", Theme.Sub, false);
                else foreach (var r in reqs)
                {
                    string opt = r.Optional ? "可選，" : "";
                    if (r.State == 0) add("✓ " + r.Title + "（" + opt + "已開啟）", Theme.Ok, false);
                    else if (r.State == 3) add("✓ REPENTOGON 懺悔龍（" + opt + "遊戲已安裝）", Theme.Ok, false);
                    else if (r.Optional) add("○ " + r.Title + "（可選，" + (r.State == 1 ? "沒開" : r.State == 4 ? "遊戲還沒安裝" : "沒訂閱") + "）", Theme.Sub, false);
                    else if (r.State == 1) add("⚠ " + r.Title + "（有安裝但沒開）", Theme.Warn, false);
                    else add("✗ " + r.Title + (r.State == 4 ? "（遊戲還沒安裝）" : "（沒訂閱）"), Theme.Bad, false);
                }
            }
            var needers = st.DependentsOf(m);
            if (needers.Count > 0)
            {
                add("\n需要它的模組（" + needers.Count + "）", Theme.Sub, true);
                foreach (var x in needers.OrderByDescending(x => x.Want)) add((x.Want ? "● " : "○ ") + st.DisplayName(x), x.Want ? Theme.Text : Theme.Sub, false);
            }
            string desc = CleanBbcode(m.Description);
            if (desc != "") { add("\n說明", Theme.Sub, true); add(desc, Theme.Text, false); }

            // 內容沒變就不重寫，不然捲到一半會跳回最上面
            string sig = m.Folder + "\0" + string.Concat(seg.Select(x => x.Item1 + x.Item2.ToArgb()));
            if (sig == infoSig) return;
            infoSig = sig;
            Native.SendMessage(info.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); // 先停止重畫
            info.Clear();
            foreach (var x in seg)
            {
                info.SelectionStart = info.TextLength;
                info.SelectionColor = x.Item2;
                info.SelectionFont = x.Item3 ? fB : fN;
                info.AppendText(x.Item1);
            }
            info.Select(0, 0);
            info.ScrollToCaret();
            Native.SendMessage(info.Handle, 0x000B, (IntPtr)1, IntPtr.Zero);
            info.Invalidate();
        }

        void FixDeps()
        {
            detailMod.Want = true;
            var added = st.EnableDepsOf(new[] { detailMod });
            Restyle();
            SetHint("已勾選前置：" + Names(added) + "。記得按「套用變更」。");
        }

        void GetMissing()
        {
            foreach (var r in st.ReqsOf(detailMod).Where(x => x.Bad && x.State == 2).Take(5)) OpenWorkshop(r.Id);
            SetHint("訂閱完、等 Steam 下載好，切回這個視窗就會自動出現。");
        }

        void EditOptional(Mod m)
        {
            var reqs = st.ReqsOf(m);
            if (reqs == null || reqs.Count == 0) return;
            using (var f = Dlg.Shell("可選前置 — " + st.DisplayName(m)))
            {
                var tl = new TableLayoutPanel { AutoSize = true, ColumnCount = 1 };
                tl.Controls.Add(new Label { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(Px(440), 0), Margin = Padding.Empty, Text = "勾起來的前置會當成「可選」：照樣顯示，\n但沒開也不會警告，也不會被自動開啟。" });
                var box = new Panel { Width = Px(440), Padding = new Padding(Px(10), Px(8), Px(4), Px(8)), Margin = new Padding(0, Px(12), 0, 0), Tag = "panel" };
                var clb = new CheckedListBox { CheckOnClick = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, IntegralHeight = false };
                foreach (var r in reqs) clb.Items.Add(r.Title ?? r.Id, r.Optional);
                box.Controls.Add(clb);
                box.Height = box.Padding.Vertical + (fN.Height + Px(5)) * Math.Min(8, reqs.Count);
                tl.Controls.Add(box);
                var ok = Dlg.Button("確定", Look.Primary);
                var cancel = Dlg.Button("取消");
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                tl.Controls.Add(Dlg.Row(cancel, ok));
                f.Controls.Add(tl);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                Theme.Apply(f);
                if (f.ShowDialog(this) != DialogResult.OK) return;
                var ids = reqs.Where((r, i) => clb.GetItemChecked(i)).Select(r => r.Id).ToList();
                st.SetOptional(m, ids);
                SafeSaveSettings();
                Restyle();
                SetHint(ids.Count > 0 ? "已把 " + ids.Count + " 個前置標成可選。" : "已取消可選標記。");
            }
        }

        void OpenConfig(Mod m, Mod via = null)
        {
            string dir = st.DataDirOf(m);
            var to = dir == null ? TargetsOf(m) : null;
            if (to != null && to.Count == 1) { OpenConfig(to[0], m); return; }
            if (to != null && to.Count > 1)
            {
                var menu = new ContextMenuStrip { Font = fN };
                foreach (var t in to) { var target = t; menu.Items.Add(new ToolStripMenuItem(("「" + st.DisplayName(t) + "」的設定…").Replace("&", "&&"), null, (s, e) => OpenConfig(target, m))); }
                menu.Closed += (s, e) => BeginInvoke((Action)menu.Dispose);
                menu.Show(bConfig, new Point(0, bConfig.Height));
                return;
            }
            if (dir == null) { Dlg.Tell(this, "「" + st.DisplayName(m) + "」沒有設定存檔。\n可能這個模組沒有設定，或是還沒在遊戲裡開過。"); return; }
            using (var f = new ConfigForm(st, m, dir, fN, fB, S) { Via = via }) f.ShowDialog(this);
        }

        static readonly Regex reImg = new Regex(@"\[img\][\s\S]*?\[/img\]|\[previewyoutube=[^\]]*\][\s\S]*?\[/previewyoutube\]", RegexOptions.IgnoreCase);
        static readonly Regex reTag = new Regex(@"\[/?(h1|h2|h3|b|i|u|s|strike|spoiler|noparse|hr|list|olist|quote|code|table|tr|th|td|url|img|previewyoutube|\*)(=[^\]]*)?\]", RegexOptions.IgnoreCase);

        static string CleanBbcode(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length > 20000) s = s.Substring(0, 20000) + "…";
            s = reTag.Replace(reImg.Replace(s, ""), "").Replace("\r\n", "\n");
            s = Regex.Replace(s, @"[ \t]+\n", "\n");
            s = Regex.Replace(s, @"\n[ \t]{4,}", "\n　");
            return Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
        }

        // ---------- 圖示 ----------

        void LoadIcons(IEnumerable<Mod> list)
        {
            var jobs = list.Select(m => new { Key = m.Folder, File = m.ThumbFile, Name = st.DisplayName(m) }).ToList();
            int size = ThumbSize;
            var ui = TaskScheduler.FromCurrentSynchronizationContext();
            Task.Run(() => jobs.AsParallel().WithDegreeOfParallelism(2).Select(j =>
            {
                Bitmap icon = null;
                using (var src = Gfx.LoadCopy(j.File)) if (src != null) try { icon = Gfx.Fit(src, size); } catch { }
                return new KeyValuePair<string, Bitmap>(j.Key, icon ?? Gfx.Placeholder(j.Name, j.Key, size));
            }).ToList()).ContinueWith(t =>
            {
                if (t.IsFaulted || IsDisposed) return;
                foreach (var kv in t.Result)
                {
                    Bitmap old;
                    if (thumbs.TryGetValue(kv.Key, out old)) old.Dispose();
                    thumbs[kv.Key] = kv.Value;
                }
                lv.Invalidate();
            }, ui);
        }

        // ---------- 組合 ----------

        Preset SelectedPreset() { return curPreset == null ? null : st.FindPreset(curPreset); }

        void PickDefaultPreset()
        {
            if (SelectedPreset() != null) return;
            var real = st.Presets.presets.Where(p => p.Name != Store.AutoBackupName).ToList();
            var pick = real.FirstOrDefault(st.IsCurrent) ?? real.FirstOrDefault();
            curPreset = pick == null ? null : pick.Name;
        }

        ContextMenuStrip PresetListMenu()
        {
            var menu = MakeMenu();
            foreach (var p in st.Presets.presets.OrderBy(p => p.Name == Store.AutoBackupName))
            {
                var x = p;
                menu.Items.Add(new ToolStripMenuItem((p.Name + "　（" + p.Mods.Count + " 個）").Replace("&", "&&"), null, (s, e) =>
                {
                    curPreset = x.Name;
                    UpdateCounts();
                    SetHint(st.IsCurrent(x) ? "現在就是「" + x.Name + "」。" : "選了「" + x.Name + "」：" + Diff(x) + "。按「切換成這個組合」就會套用。");
                }) { Checked = st.IsCurrent(p) });
            }
            if (menu.Items.Count == 0) menu.Items.Add(Item("還沒有組合。先選好模組，再按「存成新組合…」", () => { }, false));
            return menu;
        }

        string Diff(Preset p)
        {
            var set = new HashSet<string>(p.Mods, StringComparer.OrdinalIgnoreCase);
            return "會開啟 " + st.Mods.Count(m => !m.OnDisk && set.Contains(m.Folder)) + " 個、關閉 " + st.Mods.Count(m => m.OnDisk && !set.Contains(m.Folder)) + " 個";
        }

        ContextMenuStrip PresetMenu()
        {
            bool has = SelectedPreset() != null, own = has && curPreset != Store.AutoBackupName;
            return MakeMenu(
                Item("只載入勾選，先不套用", () => LoadSelectedPreset(false), has),
                Item("用目前勾選覆蓋這個組合", OverwritePreset, own),
                Item("重新命名…", RenamePreset, own),
                Item("刪除這個組合", DeletePreset, own),
                new ToolStripSeparator(),
                Item("建立桌面捷徑（點兩下就切換成這個組合）", () => MakePresetShortcut(SelectedPreset().Name), has));
        }

        void LoadSelectedPreset(bool apply)
        {
            SyncNow();
            var p = SelectedPreset();
            if (p == null) return;
            var before = st.Mods.ToDictionary(m => m.Folder, m => m.Want);
            int missing = st.LoadPresetInto(p);
            string extra = missing > 0 ? "（其中 " + missing + " 個模組已經不在 mods 資料夾）" : "";
            RefreshList();
            if (!apply) SetHint("已載入「" + p.Name + "」" + extra + "，按「套用變更」才會真的改。");
            else if (st.ChangedCount() == 0) SetHint("現在的狀態已經跟「" + p.Name + "」一樣了。" + extra);
            else if (DoApply()) SetHint("已切換成「" + p.Name + "」。" + extra + lblHint.Text);
            else
            {
                // 中途取消：把勾選還原成切換前的樣子
                foreach (var m in st.Mods) { bool w; m.Want = before.TryGetValue(m.Folder, out w) ? w : m.OnDisk; }
                RefreshList();
                SetHint("沒有切換。");
            }
        }

        void SaveNewPreset()
        {
            st.RefreshPresets();
            var r = Dlg.Ask(this, "存成新組合", new[] { "幫這個組合取個名字（會存目前勾選的 " + st.Mods.Count(m => m.Want) + " 個模組）：" }, new[] { "" });
            if (r == null || r[0] == "") return;
            if (r[0] == Store.AutoBackupName) { Dlg.Tell(this, "這個名字是自動備份在用的，換一個吧。"); return; }
            if (st.FindPreset(r[0]) != null && !Dlg.Confirm(this, "已經有叫「" + r[0] + "」的組合了，要覆蓋嗎？", "覆蓋")) return;
            StorePreset(r[0]);
        }

        void StorePreset(string name)
        {
            st.SetPreset(name, st.Mods.Where(m => m.Want).Select(m => m.Folder).ToList());
            if (!SafeSavePresets()) return;
            curPreset = name;
            UpdateCounts();
            SetHint("已存好組合「" + name + "」（" + st.Mods.Count(m => m.Want) + " 個模組）。");
        }

        void OverwritePreset()
        {
            if (Dlg.Confirm(this, "要用目前勾選的 " + st.Mods.Count(m => m.Want) + " 個模組覆蓋「" + curPreset + "」嗎？", "覆蓋")) { st.RefreshPresets(); StorePreset(curPreset); }
        }

        void RenamePreset()
        {
            st.RefreshPresets();
            var p = SelectedPreset();
            if (p == null) return;
            var r = Dlg.Ask(this, "重新命名組合", new[] { "新的名字：" }, new[] { p.Name });
            if (r == null || r[0] == "" || r[0] == p.Name) return;
            if (st.FindPreset(r[0]) != null || r[0] == Store.AutoBackupName) { Dlg.Tell(this, "已經有叫「" + r[0] + "」的組合了。"); return; }
            string old = p.Name;
            p.Name = r[0];
            if (!SafeSavePresets()) return;
            curPreset = p.Name;
            UpdateCounts();
            SetHint("已改名成「" + p.Name + "」。");
            // 桌面捷徑認的是名字，改名後要跟著換，不然會變成「找不到組合」
            string lnk = ShortcutPath(old);
            if (File.Exists(lnk)) { try { File.Delete(lnk); } catch { } MakePresetShortcut(p.Name); }
        }

        void DeletePreset()
        {
            st.RefreshPresets();
            var p = SelectedPreset();
            string lnk = p == null ? "" : ShortcutPath(p.Name);
            if (p == null || !Dlg.Confirm(this, "確定要刪除組合「" + p.Name + "」嗎？\n只刪組合，不會動到模組。" + (File.Exists(lnk) ? "桌面上它的捷徑也會一起移除。" : ""), "刪除組合")) return;
            st.Presets.presets.Remove(p);
            if (!SafeSavePresets()) return;
            if (File.Exists(lnk)) try { File.Delete(lnk); } catch { }
            curPreset = null;
            PickDefaultPreset();
            UpdateCounts();
            SetHint("已刪除組合。");
        }

        public static string ShortcutDir; // 測試用：不要真的放到桌面

        static string ShortcutPath(string preset)
        {
            var bad = Path.GetInvalidFileNameChars();
            string safe = string.Concat(preset.Select(c => bad.Contains(c) ? '_' : c));
            return Path.Combine(ShortcutDir ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "以撒組合 - " + safe + ".lnk");
        }

        void MakePresetShortcut(string name)
        {
            try
            {
                string path = ShortcutPath(name);
                dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic lnk = sh.CreateShortcut(path);
                lnk.TargetPath = Application.ExecutablePath;
                lnk.Arguments = "--apply-preset " + Options.Quote(name);
                lnk.WorkingDirectory = st.ToolDir;
                string exe = Path.Combine(st.GameDir, "isaac-ng.exe");
                lnk.IconLocation = (File.Exists(exe) ? exe : Application.ExecutablePath) + ",0";
                lnk.Description = "切換成以撒模組組合";
                lnk.Save();
                SetHint("桌面多了「" + Path.GetFileNameWithoutExtension(path) + "」，點兩下就會直接切換成這個組合。");
            }
            catch (Exception ex) { Dlg.Tell(this, "建立捷徑失敗：" + ex.Message); }
        }

        // ---------- 套用、復原、開遊戲 ----------

        bool DoApply()
        {
            SyncNow();
            if (st.ChangedCount() == 0) return false;
            var off = new List<string>();
            var miss = new List<string>();
            var rgon = st.Mods.Where(m => m.Want && st.LacksRgon(m)).ToList();
            if (AskRgon(rgon, "照樣套用") != 1) return false;
            foreach (var m in st.Mods.Where(x => x.Want))
                foreach (var r in (st.ReqsOf(m) ?? new List<ReqStatus>()).Where(x => x.Bad && x.State != 4))
                    (r.State == 1 ? off : miss).Add("・" + st.DisplayName(m) + " 需要「" + r.Title + "」");
            if (off.Count > 0)
            {
                int a = Dlg.Choose(this, "這些模組需要的前置沒開：\n\n" + Lines(off), "一併開啟再套用", "照樣套用", "取消");
                if (a == 2) return false;
                if (a == 0) st.EnableDepsOf(st.Mods.Where(x => x.Want).ToList());
            }
            if (miss.Count > 0 && !Dlg.Confirm(this, "這些模組需要的前置你沒有訂閱，開了可能會出錯：\n\n" + Lines(miss) + "\n\n（選那個模組，再按右邊的「去訂閱缺的前置」）", "還是要套用")) return false;
            int done;
            var errs = st.Apply(out done);
            RefreshList();
            if (errs.Count > 0) Dlg.Tell(this, "有 " + errs.Count + " 個沒改成功：\n\n" + Lines(errs));
            SetHint("已套用 " + done + " 個變更。" + (Store.GameRunning() ? "遊戲正開著，要整個關掉再開才會生效。" : "下次開遊戲就會生效。"));
            return true;
        }

        static string Lines(List<string> all, int max = 12)
        {
            var l = all.Distinct().ToList();
            return string.Join("\n", l.Take(max)) + (l.Count > max ? "\n…還有 " + (l.Count - max) + " 個" : "");
        }

        void Undo()
        {
            SyncNow();
            var p = st.FindPreset(Store.AutoBackupName);
            if (p == null || !Dlg.Confirm(this, "要回到上次套用之前的狀態嗎？\n" + Diff(p) + "。\n（復原之後再按一次，就會變回現在這樣）", "復原")) return;
            st.LoadPresetInto(new Preset { Name = p.Name, Mods = p.Mods.ToList() });
            if (DoApply()) SetHint("已復原。" + lblHint.Text);
            else Restyle();
        }

        ContextMenuStrip ToolsMenu()
        {
            var auto = Item("開模組時自動開啟它的前置", () => { st.Settings.AutoEnableDeps = !st.Settings.AutoEnableDeps; SafeSaveSettings(); });
            auto.Checked = st.Settings.AutoEnableDeps;
            int todo = st.Mods.Count(st.NeedsCheck);
            bool net = !checking && !opt.Offline;
            var sum = Item("啟動時顯示模組變動", () => { st.Settings.HideSummary = !st.Settings.HideSummary; SafeSaveSettings(); });
            sum.Checked = !st.Settings.HideSummary;
            var upd = Item("自動檢查管理器新版", () => { st.Settings.NoUpdateCheck = !st.Settings.NoUpdateCheck; SafeSaveSettings(); });
            upd.Checked = !st.Settings.NoUpdateCheck;
            return MakeMenu(
                auto,
                sum,
                upd,
                new ToolStripSeparator(),
                Item("檢查還沒查過的前置（" + todo + " 個）", () => { var _ = CheckOnline(null); }, net && todo > 0),
                Item("全部模組重查一次前置…", RecheckAll, net),
                Item("把「最近更新」全部標成看過了", ClearNews, st.Settings.News.Count > 0),
                new ToolStripSeparator(),
                Item("重新讀取 mods 資料夾", Reload),
                Item("指定懺悔龍啟動器的位置…", () => PickLauncher()),
                Item("開啟 mods 資料夾", () => OpenFolder(st.ModsDir)),
                Item("開啟管理器資料夾", () => OpenFolder(st.ToolDir)),
                new ToolStripSeparator(),
                Item("立刻檢查管理器新版（現在 " + Short(current) + "）", () => { var _ = CheckUpdate(true); }, !updateBusy));
        }

        void RecheckAll()
        {
            int n = st.Mods.Count(m => m.WorkshopId != null);
            if (Dlg.Confirm(this, "要把 " + n + " 個模組全部重查嗎？\nSteam 限制很嚴，大約查 20 個就會被擋幾分鐘，全部查完可能要半小時以上。\n只想更新一兩個的話，在模組上按右鍵 →「重新檢查前置」比較快。", "全部重查"))
            {
                var _ = CheckOnline(st.Mods.ToList());
            }
        }

        void Reload()
        {
            int chg = st.ChangedCount();
            if (chg > 0 && !Dlg.Confirm(this, "還有 " + chg + " 個變更沒套用，重新讀取會放棄它們。", "放棄並重新讀取")) return;
            targets.Clear();
            st.LoadMods();
            AfterReload();
            SetHint("已重新讀取 mods 資料夾（" + st.Mods.Count + " 個模組）。");
            ShowSummary(true);
        }

        // 列出上次看過摘要之後，更新、新增、移除了哪些模組。asked = 使用者自己按重新讀取，沒有變動也要說一聲
        void ShowSummary(bool asked)
        {
            var all = st.Settings.Changes.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            bool show = asked || all.Count > 0 && !st.Settings.HideSummary;
            if (all.Count > 0) { st.Settings.Changes.Clear(); SafeSaveSettings(); }
            if (!show) return;
            if (all.Count == 0) { Dlg.Tell(this, "模組沒有變動。\n沒有更新、新增或移除，現在一共 " + st.Mods.Count + " 個。"); return; }
            var up = all.Where(c => c.Old != null && c.New != null).Select(c => "・" + c.Name + "（" + Ver(c.Old) + " → " + Ver(c.New) + "）").ToList();
            var add = all.Where(c => c.Old == null).Select(c => "・" + c.Name).ToList();
            var gone = all.Where(c => c.New == null).Select(c => "・" + c.Name).ToList();
            string text = "更新 " + up.Count + " 個、新增 " + add.Count + " 個、移除 " + gone.Count + " 個模組。";
            foreach (var g in new[] { Tuple.Create("更新", up), Tuple.Create("新增", add), Tuple.Create("移除", gone) })
                if (g.Item2.Count > 0) text += "\n\n" + g.Item1 + "\n" + Lines(g.Item2, 8);
            if (up.Count + add.Count == 0) { Dlg.Tell(this, text); return; }
            if (Dlg.Choose(this, text, "看「最近更新」", "知道了") == 0) tree.SelectedNode = tree.Nodes["news"];
        }

        static string Ver(string v) { return v == "" ? "?" : v; }

        int AfterReload()
        {
            int news = st.UpdateNews();
            SafeSaveSettings();
            picFor = null;
            PickDefaultPreset();
            RefreshList();
            LoadIcons(st.Mods);
            if (!opt.Offline && st.Mods.Any(st.NeedsCheck)) { var _ = CheckOnline(null); }
            return news;
        }

        // 切回這個視窗時，跟硬碟對一次（遊戲裡的選單、桌面捷徑、Steam 都可能改過）
        void SyncNow()
        {
            try
            {
                var before = st.Mods.ToList();
                bool rgon = st.RgonInstalled, changed = st.SyncFromDisk();
                bool justInstalled = !rgon && st.RgonInstalled;
                if (rgon && !st.RgonInstalled) rgonOk = false; // 被移除了，之後要重新提醒
                if (changed) { targets.Clear(); ShowChanges(before); }
                if (justInstalled) RgonReady();
                // 他去裝懺悔龍了：等他回到這個視窗再告訴他，不要在他操作啟動器時跳出來
                if (rgonWaiting && st.RgonInstalled && InFront()) { rgonWaiting = false; Dlg.Tell(this, "懺悔龍裝好了。\n\n" + RgonNext()); }
            }
            catch (Exception ex) { SetHint("讀取 mods 資料夾時出錯：" + ex.Message); }
        }

        public static Func<IntPtr> Front = Native.GetForegroundWindow; // 測試時會換掉
        bool InFront() { return Front() == Handle; }

        void ShowChanges(List<Mod> before)
        {
            PickDefaultPreset();
            if (before.SequenceEqual(st.Mods)) { RefreshList(); return; }
            int news = AfterReload();
            if (st.Moved != null) SetHint("遊戲搬家了，已改用新的位置：" + st.Moved);
            else SetHint("mods 資料夾有變動，已自動更新清單（現在 " + st.Mods.Count + " 個模組）。" + (news > 0 ? "有 " + news + " 個新加入或更新過，看左邊「最近更新」。" : ""));
            st.Moved = null;
        }

        // ---------- 視窗事件 ----------

        void OnShown(object sender, EventArgs e)
        {
            ready = true;
            FitColumns();
            // 視窗一直開著時，每隔幾秒也對一次硬碟。正在操作（選單、對話框、按著滑鼠）時先不動
            liveTimer = new Timer { Interval = 4000 };
            liveTimer.Tick += (s, x) => { if (opt.Snapshot == null && WindowState != FormWindowState.Minimized && CanFocus && menusOpen == 0 && MouseButtons == MouseButtons.None) { SyncNow(); if (newVersion != null && playTimer == null && CanFocus && InFront()) OfferUpdate(newVersion); } };
            liveTimer.Start();
            if (lv.Items.Count > 0)
            {
                var target = lv.Items.Cast<ListViewItem>().FirstOrDefault(it => opt.Select != null && ((Mod)it.Tag).Folder.IndexOf(opt.Select, StringComparison.OrdinalIgnoreCase) >= 0) ?? lv.Items[0];
                target.Selected = target.Focused = true;
                target.EnsureVisible();
            }
            if (opt.Snapshot != null) { TakeSnapshots(); return; }
            lv.Focus();
            if (!opt.Offline && st.Mods.Any(st.NeedsCheck)) { var _ = CheckOnline(null); }
            BeginInvoke((Action)(() => ShowSummary(false))); // 等視窗畫好再跳
            var __ = CheckUpdate(false);
        }

        async void TakeSnapshots()
        {
            await Task.Delay(opt.Wait);
            Dlg.Snapshot(this, opt.Snapshot);
            Mod shown = detailMod, via = null;
            if (shown != null && st.DataDirOf(shown) == null && TargetsOf(shown).Count > 0) { via = shown; shown = TargetsOf(shown)[0]; }
            string dir = shown == null ? null : st.DataDirOf(shown);
            if (opt.SnapConfig != null && dir != null)
                using (var f = new ConfigForm(st, shown, dir, fN, fB, S) { Via = via, StartPosition = FormStartPosition.Manual, Location = Location })
                {
                    f.Show(this);
                    await Task.Delay(2600);
                    Dlg.Snapshot(f, opt.SnapConfig);
                }
            Environment.Exit(0);
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            int chg = st.ChangedCount();
            if (chg > 0 && e.CloseReason == CloseReason.UserClosing && !Dlg.Confirm(this, "還有 " + chg + " 個變更沒套用，要直接關閉嗎？", "關閉")) { e.Cancel = true; return; }
            st.Settings.Maximized = WindowState == FormWindowState.Maximized;
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            st.Settings.WindowWidth = b.Width;
            st.Settings.WindowHeight = b.Height;
            SafeSaveSettings();
            if (depsDirty) try { st.SaveDeps(); } catch { }
            if (playTimer != null) { playTimer.Dispose(); playTimer = null; Launcher.Unpin(); }
            if (liveTimer != null) liveTimer.Dispose();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.S) DoApply();
            else if (e.Control && e.KeyCode == Keys.F) { search.Box.Focus(); search.Box.SelectAll(); }
            else if (e.KeyCode == Keys.F5) Reload();
            else return;
            e.Handled = e.SuppressKeyPress = true;
        }
    }
}
