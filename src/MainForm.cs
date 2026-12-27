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
        FlatButton bOpenDir, bWorkshop, bCustom, bFixDeps, bGetMissing, bRgon, bOptional, bConfig, bShop;
        FlatButton btnApply, btnDiscard, btnUndo;
        FlatButton[] chips;
        FlatButton bSort;
        SplitContainer split1, split2;
        SmoothTree tree;
        SmoothList lv;
        SearchBox search;
        PictureBox pic;
        CopyText lblName, lblSub;
        Label lblCount, lblHint, lblNet, lblEmpty;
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
        int kindRun;             // 第幾輪判斷類型。清單又變了的話，舊的那一輪就不用了
        bool kindBusy, noMenu;
        Task kindTask = Task.FromResult(0); // 最近一輪判斷類型的工作

        // 代號、選單上的字、對應的欄位（-1 = 沒有）
        static readonly object[][] SortModes = {
            new object[] { "name", "名稱", 0 },
            new object[] { "on", "開關狀態", 1 },
            new object[] { "updated", "上次更新", 4 },
            new object[] { "added", "加入時間", 4 },
            new object[] { "deps", "前置狀態", 2 },
            new object[] { "folder", "資料夾", 3 },
            new object[] { "kind", "類型", -1 },
            new object[] { "custom", "自訂順序", -1 },
        };

        // 自動分類時，加新東西的模組放哪個資料夾：資料夾名稱、作者的標籤、從檔案裡看到加了什麼
        static readonly string[][] TagMap = {
            new[] { "角色", "Player Characters", "player" },
            new[] { "樓層與房間", "Floors|Rooms", "" },
            new[] { "敵人與 Boss", "Enemies|Bosses", "" },
            new[] { "道具", "Items|Active Items|Trinkets|Familiars|Cards|Pills|Pickups", "item|trinket|pocket" },
            new[] { "挑戰", "Challenges", "challenge" },
            new[] { "敵人與 Boss", "", "enemy|boss" },
            new[] { "樓層與房間", "", "rooms" },
        };

        int Px(double v) { return (int)Math.Round(v * S); }

        // 測試截圖時視窗放在螢幕外，也不要搶走焦點
        protected override bool ShowWithoutActivation { get { return opt.Snapshot != null; } }

        public MainForm(Store store, Options options)
        {
            st = store;
            opt = options;
            Launcher.Mine = st.InGame;
            Dlg.Init();
            S = Dlg.S;
            fN = Dlg.Font;
            fB = new Font(L.FontName, 10f, FontStyle.Bold);
            fTitle = new Font(L.FontName, 14f, FontStyle.Bold);
            fSmall = new Font(L.FontName, 8.75f);
            Theme.Set((opt.Theme ?? st.Settings.Theme) != "light");
            ToolStripManager.Renderer = Theme.Renderer;

            Text = L.T("以撒模組管理器");
            Font = fN;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(st.Settings.WindowWidth > 0 ? st.Settings.WindowWidth : Px(1320), st.Settings.WindowHeight > 0 ? st.Settings.WindowHeight : Px(820));
            MinimumSize = new Size(Px(1040), Px(600));
            var last = LastPlace(st.Settings, Size, Screen.AllScreens.Select(s => s.WorkingArea), Px(30));
            Dlg.Fit(this, last ?? Dlg.Area(null));
            if (last != null)
            {
                StartPosition = FormStartPosition.Manual;
                // 螢幕變小了的話往裡面挪，邊緣多留一點給 Windows 看不見的邊框
                var a = last.Value;
                int edge = Px(10), x = st.Settings.WindowX.Value, y = st.Settings.WindowY.Value;
                Location = new Point(Math.Max(a.Left - edge, Math.Min(x, a.Right - Width + edge)), Math.Max(a.Top, Math.Min(y, a.Bottom - Height + edge)));
            }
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
            string bad = SafeSaveSettings() ? null : lblHint.Text;
            RebuildTree();
            PickDefaultPreset();
            RefreshList();
            LoadIcons(st.Mods);
            if (st.LoadWarning != null || bad != null) SetHint(string.Join(" ", new[] { st.LoadWarning, bad }.Where(x => x != null)));
            else if (news > 0) SetHint(L.F("上次開啟之後有 {0} 個模組是新加入或更新過的，左邊「最近更新」可以看。", news));
            else SetHint(st.GameRunning() ? L.T("遊戲正在開著：改完要整個關掉再開才會生效。") : L.T("點開關選好模組，再按「套用變更」（Ctrl+S）。把模組拖到左邊就能分類。"));
        }

        // 上次關閉時所在的螢幕。那個螢幕可能已經拔掉了，所以標題列（高 bar）至少要有一段看得到、抓得到；沒有就回傳 null
        static Rectangle? LastPlace(Settings s, Size size, IEnumerable<Rectangle> screens, int bar)
        {
            if (s.WindowX == null || s.WindowY == null) return null;
            var title = new Rectangle(s.WindowX.Value, s.WindowY.Value, size.Width, bar);
            foreach (var a in screens)
            {
                var seen = Rectangle.Intersect(a, title);
                if (seen.Width >= bar * 4 && seen.Height >= bar / 2) return a;
            }
            return null;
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
            bSwitch = Btn(L.T("切換成這個組合"), () => LoadSelectedPreset(true));
            bSavePreset = Btn(L.T("存成新組合…"), () => SaveNewPreset());
            bPresetMenu = Btn(L.T("組合管理"), () => ShowMenu(bPresetMenu, PresetMenu()));
            bPresetMenu.Drop = true;
            bTools = Btn(L.T("工具"), () => ShowMenu(bTools, ToolsMenu()));
            bTools.Drop = true;
            bTheme = Btn("", ToggleTheme);
            bPlay = Btn(L.T("▶  開始遊戲"), Play);
            bPlay.Look = Look.Primary;
            bPlay.Font = fB;
            top.Controls.Add(Flow(bPreset, bSwitch, bSavePreset, bPresetMenu), 0, 0);
            top.Controls.Add(Flow(bTools, bTheme, bPlay), 2, 0);
            // 視窗窄或按鈕的字比較長（英文）時，先縮短組合選單，右邊的「工具」才不會被擋住
            var others = new Control[] { bSwitch, bSavePreset, bPresetMenu, bTools, bTheme, bPlay };
            Action fitTop = () =>
            {
                int room = top.ClientSize.Width - top.Padding.Horizontal - bPreset.Margin.Horizontal - others.Sum(c => c.Width + c.Margin.Horizontal);
                bPreset.Width = Math.Max(Px(110), Math.Min(Px(270), room));
            };
            top.SizeChanged += (s, e) => fitTop();
            foreach (var c in others) c.SizeChanged += (s, e) => fitTop();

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
            var tip = new Label { Text = L.T("右鍵：新增資料夾、自動分類"), Dock = DockStyle.Bottom, Font = fSmall, AutoSize = false, Height = Px(26), TextAlign = ContentAlignment.MiddleLeft, Tag = "sub" };
            split1.Panel1.Controls.Add(tree);
            split1.Panel1.Controls.Add(tip);
            tree.DrawNode += DrawNode;
            tree.AfterSelect += (s, e) => { if (e.Node != null && !busy) { curKey = e.Node.Name; RefreshList(); } };
            tree.NodeMouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                if (e.Node.Name == "kinds") noMenu = true; else tree.SelectedNode = e.Node;
            };
            // NodeMouseClick 用的是滑鼠現在的位置，不是點下去的位置，電腦一卡就可能算到別列
            tree.MouseDown += (s, e) =>
            {
                var n = tree.GetNodeAt(e.Location);
                if (e.Button == MouseButtons.Left && n != null && n.Name == "kinds") BeginInvoke((Action)ToggleKinds);
            };
            tree.BeforeSelect += (s, e) =>
            {
                // 「依類型」只是標題，不能選；用方向鍵走到它時直接跳過去
                if (e.Node.Name != "kinds") return;
                e.Cancel = true;
                if (e.Action != TreeViewAction.ByKeyboard) return;
                var to = tree.SelectedNode == null || tree.SelectedNode.Index < e.Node.Index ? e.Node.NextNode : e.Node.PrevNode;
                if (to != null) BeginInvoke((Action)(() => { if (to.TreeView != null) tree.SelectedNode = to; }));
            };
            tree.DragOver += OnTreeDragOver;
            tree.DragDrop += OnTreeDragDrop;
            tree.DragLeave += (s, e) => SetDragHover(null);
            BuildTreeMenu();

            // 中：搜尋、篩選、清單
            var mid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            mid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            mid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            search = new SearchBox(L.T("搜尋名稱、備註…  (Ctrl+F)"), fN, Px(205), Px(6)) { Margin = new Padding(0, Px(3), Px(8), Px(3)) };
            search.Box.TextChanged += (s, e) => RefreshList();
            chips = new[] { L.T("全部"), L.T("開啟"), L.T("關閉"), L.T("未套用") }.Select((t, i) =>
            {
                var c = Btn(t, () => SetStatus(i));
                c.Look = Look.Chip;
                c.Padding = new Padding(Px(9), Px(3), Px(9), Px(3));
                c.Margin = new Padding(Px(2), Px(5), Px(2), Px(3));
                return c;
            }).ToArray();
            chips[0].On = true;
            var bAll = Btn(L.T("這一頁"), () => { });
            bAll.Drop = true;
            bAll.Click += (s, e) => ShowMenu(bAll, MakeMenu(Item(L.T("全部勾選"), () => SetMods(Listed(), true)), Item(L.T("全部取消"), () => SetMods(Listed(), false))));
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
            foreach (var t in new[] { L.T("模組"), L.T("狀態"), L.T("前置"), L.T("資料夾"), L.T("上次更新") }) lv.Columns.Add(t, Px(90)); // 寬度由 FitColumns 決定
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
            // 清單是空的時候，蓋一段說明在標題下面
            lblEmpty = new Label { AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(Px(20), 0, Px(20), Px(60)), Tag = "panel", Visible = false };
            var box = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            box.Controls.Add(lblEmpty);
            box.Controls.Add(lv);
            lblEmpty.VisibleChanged += (s, e) => PlaceEmpty();
            box.Resize += (s, e) => PlaceEmpty();
            mid.Controls.Add(bar, 0, 0);
            mid.Controls.Add(box, 0, 1);
            split2.Panel1.Controls.Add(mid);

            // 右：模組資訊
            var det = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            det.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(190)));
            for (int i = 0; i < 3; i++) det.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            det.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            det.Resize += (s, e) => det.RowStyles[0].Height = Math.Max(Px(90), Math.Min(Px(190), det.Height * 34 / 100)); // 視窗矮的時候圖片縮小，留位置給下面的前置和說明
            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, Px(2), 0, Px(6)), Tag = "panel" };
            lblName = new CopyText(fTitle, Px(335), Px(80)) { Margin = new Padding(Px(2), 0, 0, Px(2)) };
            lblSub = new CopyText(fSmall, Px(335), Px(110)) { Margin = new Padding(Px(2), 0, 0, Px(6)), Tag = "sub" };
            bConfig = Btn(L.T("⚙ 模組設定…"), () => OpenConfig(detailMod));
            bFixDeps = Btn(L.T("開啟缺的前置"), FixDeps);
            bFixDeps.Tint = () => Theme.Warn;
            bGetMissing = Btn(L.T("去訂閱缺的前置"), GetMissing);
            bGetMissing.Tint = () => Theme.Bad;
            bRgon = Btn(L.T("安裝懺悔龍…"), OpenRgonSite);
            bRgon.Tint = () => Theme.Bad;
            bOpenDir = Btn(L.T("資料夾"), () => OpenFolder(detailMod.Dir));
            bWorkshop = Btn(L.T("工作坊"), () => OpenWorkshop(detailMod.WorkshopId));
            bCustom = Btn(L.T("名稱／備註…"), () => EditCustom(detailMod));
            bOptional = Btn(L.T("可選前置…"), () => EditOptional(detailMod));
            bShop = Btn(L.T("打開 Steam 工作坊"), OpenShop);
            bShop.Look = Look.Primary;
            bShop.Visible = false;
            var btns = Flow(bShop, bConfig, bFixDeps, bRgon, bGetMissing, bOpenDir, bWorkshop, bCustom, bOptional);
            btns.Dock = DockStyle.Fill;
            btns.WrapContents = true;
            btns.Margin = new Padding(0, 0, 0, Px(6));
            foreach (Control c in btns.Controls) c.Margin = new Padding(0, 0, Px(6), Px(6));
            var card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(10), Px(8), Px(2), Px(8)), Margin = Padding.Empty, Tag = "panel" };
            info = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, Font = fN, LanguageOption = RichTextBoxLanguageOptions.UIFonts, TabStop = false };
            card.Controls.Add(info);
            info.HandleCreated += (s, e) => Native.SendMessage(info.Handle, 0xD3, (IntPtr)2, (IntPtr)(Px(8) << 16)); // EM_SETMARGINS：右邊留白，字才不會貼到邊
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
            btnUndo = Btn(L.T("復原上次套用"), Undo);
            btnDiscard = Btn(L.T("放棄變更"), () => { foreach (var m in st.Mods) m.Want = m.OnDisk; Restyle(); SetHint(L.T("已放棄未套用的變更。")); });
            btnApply = Btn(L.T("套用變更"), () => DoApply());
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
            try { ToClipboard(text); SetHint(L.F("已複製{0}。", what)); }
            catch (Exception) { SetHint(L.T("剪貼簿正被別的程式佔用，再試一次。")); }
        }

        void CopyNames(List<Mod> mods)
        {
            if (mods.Count == 0) return;
            Copy(string.Join("\r\n", mods.Select(st.DisplayName)), mods.Count == 1 ? L.F("「{0}」", st.DisplayName(mods[0])) : L.F(" {0} 個模組的名稱", mods.Count));
        }

        ContextMenuStrip CopyMenu(TextBoxBase t)
        {
            var menu = MakeMenu(new ToolStripMenuItem(L.T("複製")));
            menu.Opening += (s, e) => menu.Items[0].Text = t.SelectionLength > 0 ? L.T("複製選取的字") : L.T("全部複製");
            menu.Items[0].Click += (s, e) => Copy((t.SelectionLength > 0 ? t.SelectedText : t.Text).Replace("\r", "").Replace("\n", "\r\n"), t.SelectionLength > 0 ? L.T("選取的字") : L.T("文字"));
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
            bTheme.Text = Theme.Dark ? L.T("淺色模式") : L.T("深色模式");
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

        bool SafeSaveSettings()
        {
            if (opt.Snapshot != null) return true;
            try { st.SaveSettings(); return true; }
            catch (Exception ex) { SetHint(L.F("設定存檔失敗：{0}", Store.Why(ex))); return false; }
        }

        // 改組合並存檔。存不進去就說明原因，組合維持原樣
        bool TryPresets(Action change)
        {
            try { change(); return true; }
            catch (Exception ex) { Dlg.Tell(this, L.F("組合存檔失敗：{0}", Store.Why(ex))); return false; }
        }

        // ---------- 畫清單 ----------

        static readonly int[] ColumnWidths = { 0, 76, 114, 90, 94 };

        void PlaceEmpty()
        {
            int y = lv.HeaderHeight;
            lblEmpty.SetBounds(0, y, lblEmpty.Parent.Width, Math.Max(0, lblEmpty.Parent.Height - y));
        }

        // 名稱那一欄用剩下的寬度，至少要看得到十幾個字。視窗窄的時候先收起「資料夾」，再收起日期；正在用來排序的那一欄最後才收
        void FitColumns()
        {
            if (lv == null || lv.Columns.Count == 0) return;
            int room = lv.ClientSize.Width;
            var w = ColumnWidths.Select(x => Px(x)).ToArray();
            foreach (int i in new[] { 3, 4 }.OrderBy(i => i == SortCol))
                if (room - w.Sum() < Px(230)) w[i] = 0;
            if (room - w.Sum() < Px(180) && SortCol != 1) w[1] = 0; // 還是太窄：左邊的開關本來就看得出有沒有開
            w[0] = Math.Max(Px(180), room - w.Sum());
            for (int i = 0; i < w.Length; i++) if (lv.Columns[i].Width != w[i]) lv.Columns[i].Width = w[i];
        }

        const TextFormatFlags TF = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

        void DrawHeader(object s, DrawListViewColumnHeaderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Bounds.Width == 0) return; // 收起來的欄位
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
            string sub = note != "" ? note : (m.IsWorkshopFolder ? L.T("工作坊") : L.T("本機")) + (m.Version != null ? " · " + m.Version : "") + (st.DisplayName(m) != m.OrigName ? " · " + m.OrigName : "");
            int half = r.Height / 2;
            TextRenderer.DrawText(g, st.DisplayName(m), m.Want ? fB : fN, new Rectangle(x, r.Y + Px(2), c0 - x - Px(6), half), m.Want ? Theme.Text : Theme.Sub, TF);
            var sr = new Rectangle(x, r.Y + half - Px(1), c0 - x - Px(6), half - Px(2));
            string kind = st.KindOf(m);
            if (kind != null) Lead(g, KindName(m), Theme.Kind(kind), ref sr);
            if (news != null) Lead(g, news == Store.NewMark ? L.T("★ 新加入") : L.T("★ 已更新"), Theme.Info, ref sr);
            TextRenderer.DrawText(g, sub, fSmall, sr, Theme.Mix(Theme.Sub, Theme.Panel, 0.15), TF);

            Color c = pend ? (m.Want ? Theme.Info : Theme.Bad) : m.Want ? Theme.Ok : Theme.Sub;
            Cell(g, r, 1, pend ? (m.Want ? L.T("→ 將開啟") : L.T("→ 將關閉")) : m.Want ? L.T("開啟") : L.T("關閉"), c, pend ? fB : fN);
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

        // 第二行開頭的小標示，畫完把剩下的位置往右縮
        void Lead(Graphics g, string text, Color color, ref Rectangle r)
        {
            TextRenderer.DrawText(g, text, fSmall, r, color, TF);
            int w = TextRenderer.MeasureText(g, text, fSmall, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            r = new Rectangle(r.X + w, r.Y, Math.Max(1, r.Width - w), r.Height);
        }

        void Cell(Graphics g, Rectangle row, int col, string text, Color color, Font font)
        {
            int x = row.X;
            if (lv.Columns[col].Width == 0) return; // 收起來的欄位
            for (int i = 0; i < col; i++) x += lv.Columns[i].Width;
            TextRenderer.DrawText(g, text, font, new Rectangle(x + Px(4), row.Y, lv.Columns[col].Width - Px(8), row.Height), color, TF);
        }

        int ThumbSize { get { return Px(32); } }

        string DepText(Mod m, out Color color)
        {
            color = Theme.Sub;
            if (m.WorkshopId == null) return "";
            if (st.TwinsOf(m).Count > 0) { color = Theme.Bad; return L.T("✖ 開了兩份"); }
            var reqs = st.ReqsOf(m);
            if (reqs == null) return st.NeedsCheck(m) ? L.T("還沒查") : "";
            if (reqs.Count == 0) return "";
            int missing = reqs.Count(r => r.Bad && r.State == 2), off = reqs.Count(r => r.Bad && r.State == 1), must = reqs.Count(r => !r.Optional);
            if (!m.Want) return must > 0 ? L.F("需要 {0} 個", must) : "";
            if (st.LacksRgon(m)) { color = Theme.Bad; return L.T("✖ 需要懺悔龍"); }
            if (missing > 0) { color = Theme.Bad; return L.F("✖ 沒訂閱 {0} 個", missing); }
            if (off > 0) { color = Theme.Warn; return L.F("⚠ 沒開 {0} 個", off); }
            color = Theme.Ok;
            return L.T("✓ 都有");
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
            if (key.StartsWith("k:")) return st.KindOf(m) == key.Substring(2);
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
            else if (sortKey == "kind")
            {
                int x = Array.IndexOf(Kinds.Codes, st.KindOf(a)), y = Array.IndexOf(Kinds.Codes, st.KindOf(b));
                r = (x < 0 ? 99 : x).CompareTo(y < 0 ? 99 : y);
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
            bSort.Text = L.F("排序：{0}", L.T((string)SortModes.First(x => (string)x[0] == sortKey)[1]));
            lv.Columns[4].Text = sortKey == "added" ? L.T("加入時間") : L.T("上次更新");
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
            if (key == "custom") SetHint(L.T("自訂順序：直接上下拖曳模組就能排，或選好後按 Alt+↑、Alt+↓。"));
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
                var it = Item(L.T((string)x[1]) + (k == "custom" ? L.T("（自己拖曳）") : ""), () => SetSort(k, false));
                it.Checked = k == sortKey;
                menu.Items.Add(it);
            }
            if (sortKey != "custom" && st.Settings.Order != null)
                menu.Items.Add(Item(L.T("用現在的排列重設自訂順序…"), () =>
                {
                    if (!Dlg.Confirm(this, L.T("要用現在看到的排列蓋掉你原本排好的自訂順序嗎？"), L.T("蓋掉"))) return;
                    st.Settings.Order = CurrentOrder();
                    SetSort("custom", false);
                }));
            menu.Items.Add(new ToolStripSeparator());
            string rev = sortKey == "updated" || sortKey == "added" ? L.T("舊的在前") : L.T("順序反過來");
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
            if (sortKey != "custom") { SetHint(L.T("要調整順序，先把「排序」改成「自訂順序」。")); return; }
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
            if (sortKey != "custom") { SetHint(L.T("想自己排順序的話，先把「排序」改成「自訂順序」。拖到左邊的資料夾則是分類。")); return; }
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
            if (list.Count == 0) lblEmpty.Text = EmptyText();
            lblEmpty.Visible = list.Count == 0;
            Restyle();
        }

        // 清單是空的：說明為什麼、可以怎麼做
        string EmptyText()
        {
            if (st.Mods.Count == 0) return L.T("還沒有模組。\n到 Steam 工作坊訂閱，等它下載好，再開一次遊戲，模組就會出現在這裡。");
            string q = search.Box.Text.Trim();
            if (q != "") return L.F("找不到符合「{0}」的模組。", q) + "\n" + (curKey != "all" || status != 0 ? L.T("現在只找了選到的分類和篩選，可以改成「全部模組」和「全部」再找。") : L.T("按 Esc 可以清掉搜尋。"));
            if (status == 1) return L.T("這裡沒有開著的模組。");
            if (status == 2) return L.T("這裡沒有關著的模組。");
            if (status == 3) return L.T("這裡沒有還沒套用的變更。");
            if (curKey == "news") return L.T("最近沒有新加入或更新過的模組。");
            if (curKey == "problem") return L.T("開著的模組，前置都沒有問題。");
            if (curKey == "local") return L.T("沒有本機模組。\n不是從工作坊來的模組會列在這裡。");
            if (curKey == "uncat") return L.T("所有模組都分好類了。");
            if (curKey.StartsWith("k:")) return kindBusy ? L.T("正在判斷模組的類型…") : L.F("沒有「{0}」這一類的模組。", Kinds.NameOf(curKey.Substring(2)));
            return L.T("這個資料夾是空的。\n把模組從清單拖到左邊的資料夾上，就會分進來。");
        }

        // 只有狀態變了、清單成員沒變時用這個，比重建快很多，也不會跳動
        void Restyle()
        {
            FindProblems();
            lv.Invalidate();
            UpdateCounts();
            if (detailMod != null && !st.Mods.Contains(detailMod)) st.ByFolder.TryGetValue(detailMod.Folder, out detailMod);
            if (detailMod == null && st.Mods.Count > 0) detailMod = lv.Items.Count > 0 ? (Mod)lv.Items[0].Tag : st.Mods[0];
            if (detailMod != null) ShowDetails(detailMod); else ShowNothing();
        }

        void UpdateCounts()
        {
            int chg = st.ChangedCount();
            lblCount.Text = L.F("開啟 {0} / {1}{2}", st.Mods.Count(m => m.Want), st.Mods.Count, chg > 0 ? L.F("　未套用 {0}", chg) : "");
            lblCount.ForeColor = chg > 0 ? Theme.Info : Theme.Text;
            btnApply.Enabled = btnDiscard.Enabled = chg > 0;
            btnApply.Text = chg > 0 ? L.F("套用 {0} 個變更", chg) : L.T("套用變更");
            btnUndo.Enabled = chg == 0 && st.FindPreset(Store.AutoBackupName) != null && !st.IsCurrentButNew(st.FindPreset(Store.AutoBackupName));
            var p = SelectedPreset();
            bPreset.Text = p == null ? (st.Presets.presets.Any(x => x.Name != Store.AutoBackupName) ? L.T("選一個組合") : L.T("還沒有組合")) : (st.IsCurrent(p) ? "● " : "") + Store.NameOf(p.Name);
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
            if (on && AskRgon(list.Where((m, i) => !before[i] && st.LacksRgon(m)).ToList(), L.T("先不裝，照樣勾選")) == 2)
            {
                for (int i = 0; i < list.Count; i++) if (st.LacksRgon(list[i])) list[i].Want = before[i];
                list = list.Where(m => m.Want).ToList();
                if (list.Count == 0) { Restyle(); SetHint(L.T("沒有勾選。裝好懺悔龍之後再開就可以了。")); return; }
            }
            var added = on && st.Settings.AutoEnableDeps ? st.EnableDepsOf(list) : new List<Mod>();
            string who = list.Count == 1 ? L.F("「{0}」", st.DisplayName(list[0])) : L.F("{0} 個模組", list.Count);
            string hint = (on ? L.T("已勾選") : L.T("已取消")) + who;
            if (added.Count > 0) hint += L.F("，一併開啟前置：{0}", Names(added));
            var twins = on ? list.SelectMany(st.TwinsOf).Distinct().ToList() : new List<Mod>();
            if (twins.Count > 0) hint = L.F("注意：{0}同時開了兩份（{1}），只留一份比較安全。", who, Names(twins));
            if (!on)
            {
                var broken = list.SelectMany(st.BrokenBy).Distinct().ToList();
                if (broken.Count > 0) hint = L.F("注意：{0} 需要{1}，關掉可能會出錯。", Names(broken), who);
            }
            Restyle();
            SetHint(hint);
        }

        // ---------- 需要懺悔龍的模組 ----------

        const string RgonSite = "https://repentogon.com/install_zh.html";
        bool rgonOk;      // 這次開著管理器時，使用者已經知道了，不用每勾一個都問
        bool rgonWaiting; // 開過官網，等他裝好

        static string RgonAfter { get { return L.T("裝好之後：\n・管理器不用重開，會自己發現\n・遊戲如果開著，要整個關掉，再按「開始遊戲」\n・電腦不用重開"); } }

        void OpenRgonSite()
        {
            rgonWaiting = rgonOk = true;
            try { StartProc(RgonSite, ""); SetHint(L.T("已打開懺悔龍的安裝說明。裝好後管理器會自己發現，不用重開。")); }
            catch (Exception ex) { SetHint(L.F("打不開網頁：{0}　網址：{1}", ex.Message, RgonSite)); }
        }

        void OpenShop()
        {
            const string web = "https://steamcommunity.com/app/250900/workshop/";
            try { try { StartProc("steam://url/SteamWorkshopPage/250900", ""); } catch { StartProc(web, ""); } }
            catch (Exception ex) { SetHint(L.F("打不開網頁：{0}　網址：{1}", ex.Message, web)); return; }
            SetHint(L.T("已打開工作坊。訂閱後要開一次遊戲，模組才會放進 mods 資料夾。"));
        }

        // 有模組需要懺悔龍，但遊戲沒裝。回傳 0 = 去官網了、1 = 不管它、2 = 取消
        int AskRgon(List<Mod> need, string anyway)
        {
            if (need.Count == 0 || rgonOk) return 1;
            string who = need.Count == 1 ? L.F("「{0}」", st.DisplayName(need[0])) : L.F("這些模組：\n{0}\n\n", Lines(need.Select(m => "・" + st.DisplayName(m)).ToList()));
            int a = Dlg.Choose(this, L.F("{0}需要懺悔龍（REPENTOGON），但遊戲還沒安裝它，直接玩可能會出錯。\n懺悔龍要用它自己的啟動器安裝，只訂閱工作坊沒有用。\n\n{1}", who, RgonAfter), L.T("打開官網安裝說明"), anyway, L.T("取消"));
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
            SetHint(L.F("發現懺悔龍裝好了。{0}", RgonNext()));
        }

        string RgonNext()
        {
            return st.GameRunning() ? L.T("遊戲正開著，要整個關掉，再按「開始遊戲」才會有懺悔龍。") : L.T("管理器不用重開，直接按「開始遊戲」就可以了。");
        }

        string Names(List<Mod> l) { return string.Join(L.T("、"), l.Take(4).Select(st.DisplayName)) + (l.Count > 4 ? L.F(" 等 {0} 個", l.Count) : ""); }

        // ---------- 資料夾樹 ----------

        void RebuildTree()
        {
            FindProblems();
            busy = true;
            tree.BeginUpdate();
            tree.Nodes.Clear();
            nodeLabels.Clear();
            AddNode("all", L.T("全部模組"), 0);
            AddNode("news", L.T("最近更新"), 5);
            AddNode("problem", L.T("前置有問題"), 4);
            AddNode("local", L.T("本機（自己做的）"), 3);
            foreach (var f in st.Settings.Folders) AddNode("f:" + f, f, 2);
            AddNode("uncat", L.T("未分類"), 1);
            AddNode("kinds", L.T("依類型（自動判斷）"), -1);
            if (!st.Settings.HideKinds) foreach (var k in Kinds.Codes) AddNode("k:" + k, Kinds.NameOf(k), -1);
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
            if (n.Name == "kinds") { DrawKindsTitle(g, n.Text, r); return; }
            bool sel = n == tree.SelectedNode, drag = n == dragHover;
            if (sel || drag)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Gfx.Rounded(new Rectangle(Px(4), r.Y + Px(2), r.Width - Px(9), r.Height - Px(4)), Px(5)))
                using (var b = new SolidBrush(drag ? Theme.Mix(Theme.Panel, Theme.Info, 0.35) : Theme.Select)) g.FillPath(b, p);
                g.SmoothingMode = SmoothingMode.Default;
            }
            int ic = Px(17);
            if (n.Name.StartsWith("k:"))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int d = Px(9);
                using (var b = new SolidBrush(Theme.Kind(n.Name.Substring(2)))) g.FillEllipse(b, Px(13) + (ic - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
                g.SmoothingMode = SmoothingMode.Default;
            }
            else Gfx.TreeIcon(g, (int)n.Tag, new Rectangle(Px(13), r.Y + (r.Height - ic) / 2, ic, ic));
            var ms = st.Mods.Where(m => InNode(m, n.Name)).ToList();
            bool alert = n.Name == "problem" || n.Name == "news";
            string cnt = alert ? (ms.Count > 0 ? ms.Count.ToString() : "") : ms.Count(m => m.Want) + "/" + ms.Count;
            int cw = TextRenderer.MeasureText(cnt, fSmall).Width;
            Color cc = alert ? (n.Name == "problem" ? Theme.Warn : Theme.Info) : Theme.Sub;
            TextRenderer.DrawText(g, cnt, fSmall, new Rectangle(r.Width - cw - Px(10), r.Y, cw + 2, r.Height), cc, TF);
            TextRenderer.DrawText(g, n.Text, sel ? fB : fN, new Rectangle(Px(37), r.Y, r.Width - Px(50) - cw, r.Height), alert && ms.Count == 0 ? Theme.Sub : Theme.Text, TF);
        }

        // 「依類型」那一列：分隔線、箭頭、小字。點一下收起來或打開
        void DrawKindsTitle(Graphics g, string text, Rectangle r)
        {
            using (var p = new Pen(Theme.Mix(Theme.Panel, Theme.Border, 0.6))) g.DrawLine(p, Px(12), r.Y + Px(3), r.Right - Px(12), r.Y + Px(3));
            float x = Px(21), y = r.Y + r.Height / 2f + Px(2), d = Px(4);
            var tri = st.Settings.HideKinds ? new[] { new PointF(x - d / 2, y - d), new PointF(x + d / 2, y), new PointF(x - d / 2, y + d) } : new[] { new PointF(x - d, y - d / 2), new PointF(x + d, y - d / 2), new PointF(x, y + d / 2) };
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.Sub)) g.FillPolygon(b, tri);
            g.SmoothingMode = SmoothingMode.Default;
            TextRenderer.DrawText(g, kindBusy ? L.T("正在判斷模組的類型…") : text, fSmall, new Rectangle(Px(37), r.Y + Px(3), r.Width - Px(47), r.Height - Px(3)), Theme.Sub, TF);
        }

        void ToggleKinds()
        {
            st.Settings.HideKinds = !st.Settings.HideKinds;
            SafeSaveSettings();
            string was = curKey;
            RebuildTree();
            if (curKey != was) RefreshList(); // 正在看的那一類收起來了，回到全部
            tree.Nodes[tree.Nodes.Count - 1].EnsureVisible();
        }

        void BuildTreeMenu()
        {
            var menu = MakeMenu();
            menu.Opening += (s, e) =>
            {
                if (noMenu) { noMenu = false; e.Cancel = true; return; }
                var n = tree.SelectedNode;
                bool isF = n != null && n.Name.StartsWith("f:");
                menu.Items.Clear();
                menu.Items.Add(Item(L.T("新增資料夾…"), () => NewFolder()));
                menu.Items.Add(Item(L.T("重新命名…"), RenameFolder, isF));
                menu.Items.Add(Item(L.T("刪除資料夾"), DeleteFolder, isF));
                menu.Items.Add(Item(L.T("往上移"), () => MoveFolder(-1), isF));
                menu.Items.Add(Item(L.T("往下移"), () => MoveFolder(1), isF));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(Item(L.T("這裡全部開啟"), () => SetMods(st.Mods.Where(m => InNode(m, n.Name)).ToList(), true), n != null));
                menu.Items.Add(Item(L.T("這裡全部關閉"), () => SetMods(st.Mods.Where(m => InNode(m, n.Name)).ToList(), false), n != null));
                menu.Items.Add(new ToolStripSeparator());
                if (curKey == "news") menu.Items.Add(Item(L.T("全部標成看過了"), ClearNews, st.Settings.News.Count > 0));
                menu.Items.Add(Item(L.T("自動分類未分類的模組…"), () => { var _ = AutoClassify(); }));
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
            var r = Dlg.Ask(this, L.T("新增資料夾"), new[] { L.T("資料夾名稱：") }, new[] { "" });
            if (r == null || r[0] == "") return null;
            if (st.Settings.Folders.Contains(r[0])) { Dlg.Tell(this, L.F("已經有「{0}」這個資料夾了。", r[0])); return r[0]; }
            st.Settings.Folders.Add(r[0]);
            SafeSaveSettings();
            RebuildTree();
            Restyle();
            SetHint(L.F("已新增資料夾「{0}」。把模組拖進去，或在模組上按右鍵 →「移到資料夾」。", r[0]));
            return r[0];
        }

        string CurFolder() { return curKey.StartsWith("f:") ? curKey.Substring(2) : null; }

        void RenameFolder()
        {
            string old = CurFolder();
            if (old == null) return;
            var r = Dlg.Ask(this, L.T("重新命名資料夾"), new[] { L.T("新的名稱：") }, new[] { old });
            if (r == null || r[0] == "" || r[0] == old) return;
            if (st.Settings.Folders.Contains(r[0])) { Dlg.Tell(this, L.F("已經有「{0}」這個資料夾了。", r[0])); return; }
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
            if (name == null || !Dlg.Sure(this, L.F("刪除資料夾「{0}」？\n裡面的模組會回到「未分類」，模組本身不會被刪除。", name), L.T("刪除資料夾"))) return;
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
            SetHint(L.F("已把 {0} 個模組移到「{1}」。", folders.Count, target == "" ? L.T("未分類") : target));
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
            bool ok = e.Data.GetDataPresent("ModFolders") && n != null && (n.Name == "uncat" || n.Name.StartsWith("f:") || n.Name.StartsWith("k:"));
            e.Effect = ok ? DragDropEffects.Move : DragDropEffects.None;
            SetDragHover(ok ? n : null);
        }

        void OnTreeDragDrop(object sender, DragEventArgs e)
        {
            var n = dragHover;
            SetDragHover(null);
            var folders = e.Data.GetData("ModFolders") as string[];
            if (n == null || folders == null) return;
            if (n.Name.StartsWith("k:")) SetKind(folders, n.Name.Substring(2));
            else AssignMods(folders, n.Name == "uncat" ? "" : n.Name.Substring(2));
        }

        async Task AutoClassify()
        {
            var targets = st.Mods.Where(m => st.FolderOf(m) == "").ToList();
            if (targets.Count == 0) { Dlg.Tell(this, L.T("沒有未分類的模組。")); return; }
            if (!Dlg.Confirm(this, L.F("要把 {0} 個「未分類」的模組自動分到資料夾嗎？\n會看模組的類型和作者的標籤來分。已經分好的不會被動到，之後也可以再拖動調整。", targets.Count), L.T("自動分類"))) return;
            // 還沒判斷完的先等它。等的時候清單又變了會換成新的一輪，要等到最後那一輪
            if (kindTask.IsCompleted) ScanKinds();
            Task t;
            do { t = kindTask; await t; } while (t != kindTask && !IsDisposed);
            if (IsDisposed) return;
            var count = Classify(targets.Where(m => st.Mods.Contains(m) && st.FolderOf(m) == ""));
            SafeSaveSettings();
            RebuildTree();
            RefreshList();
            SetHint(L.F("已分類：{0}", string.Join(L.T("、"), count.OrderByDescending(k => k.Value).Select(k => k.Key + " " + k.Value))));
        }

        Dictionary<string, int> Classify(IEnumerable<Mod> targets)
        {
            var count = new Dictionary<string, int>();
            foreach (var m in targets.ToList())
            {
                // 有好幾個名字的，後面是舊版用的：以前分過就沿用原本的資料夾。換過語言也一樣，不要再多開一個
                var names = FolderFor(m);
                string f = names.SelectMany(L.All).FirstOrDefault(st.Settings.Folders.Contains) ?? L.T(names[0]);
                if (!st.Settings.Folders.Contains(f)) st.Settings.Folders.Add(f);
                st.Settings.Assign[m.Folder] = f;
                int c;
                count.TryGetValue(f, out c);
                count[f] = c + 1;
            }
            return count;
        }

        // 自動分類要放進哪個資料夾
        string[] FolderFor(Mod m)
        {
            string k = st.KindOf(m);
            if (k == "lib" || st.DependentsOf(m).Count > 0) return new[] { "前置模組" };
            if (!m.IsWorkshopFolder) return new[] { "自己做的" };
            if (k == "text") return new[] { "翻譯" };
            if (k == "look") return new[] { "美化", "畫面與音效" };
            if (k == "sound") return new[] { "音樂音效", "音樂" };
            if (k == "func") return new[] { "功能", "小調整" };
            // 加新東西的再細分：先看作者的標籤，沒有就看它加了什麼
            var e = st.EntryOf(m);
            var tags = (e == null ? null : e.Tags) ?? m.Tags ?? new List<string>();
            var auto = st.AutoKind(m);
            var adds = (auto == null ? null : auto.Adds) ?? new Dictionary<string, int>();
            var row = TagMap.FirstOrDefault(r => r[1].Split('|').Any(tags.Contains)) ?? TagMap.FirstOrDefault(r => r[2].Split('|').Any(adds.ContainsKey));
            return new[] { row == null ? "其他" : row[0] };
        }

        // ---------- 模組類型 ----------

        // 在背景判斷還沒看過、或檔案變過的模組是哪一類。all = 全部重看（使用者按了重新讀取）
        void ScanKinds(bool all = false) { kindTask = RunKinds(all); }

        async Task RunKinds(bool all)
        {
            int run = ++kindRun;
            bool first = st.NoKindsYet;
            var old = st.Mods.ToDictionary(m => m, st.AutoKind);
            var todo = await Task.Run(() => old.Where(p => all || p.Value == null || p.Value.Stamp != Kinds.StampOf(p.Key)).Select(p => p.Key).ToList());
            if (IsDisposed || run != kindRun) return;
            kindBusy = todo.Count > 0;
            if (!kindBusy) return;
            // 分批做，模組很多時先判斷好的先顯示
            const int step = 40;
            for (int i = 0; i < todo.Count; i += step)
            {
                tree.Invalidate();
                var part = todo.Skip(i).Take(step).ToList();
                var found = await Task.Run(() => part.Select(Kinds.Look).ToList());
                if (IsDisposed || run != kindRun) return;
                for (int k = 0; k < part.Count; k++) st.SetAutoKind(part[k], found[k]);
                lv.Invalidate();
            }
            kindBusy = false;
            if (opt.Snapshot == null) st.SaveKinds();
            // 清單的內容或順序跟類型有關時才重排，不然只重畫，不打斷正在做的事
            if (sortKey == "kind" || curKey.StartsWith("k:")) RefreshList(); else Restyle();
            if (first && st.LoadWarning == null) SetHint(L.F("已經自動判斷 {0} 個模組的類型，左邊「依類型」可以分開看。分錯的話，在模組上按右鍵 →「類型」可以改。", st.Mods.Count(m => st.KindOf(m) != null)));
        }

        // 不確定的後面加問號
        string KindName(Mod m) { return Kinds.NameOf(st.KindOf(m)) + (st.KindSure(m) ? "" : L.T("？")); }

        // 為什麼判斷成這一類
        string KindWhy(Mod m)
        {
            if (st.OwnKind(m) != null) return L.T("你自己選的。");
            var k = st.AutoKind(m);
            if (!k.Sure) return (k.Why == "none" ? L.T("看不出來它改了什麼。") : L.T("不太確定，是看它的程式和作者的說明猜的。")) + "\n" + L.T("分錯的話，在模組上按右鍵 →「類型」可以改。");
            if (k.Why == "adds") return L.F("新增：{0}。", string.Join(L.T("、"), AddText.Where(a => k.Adds != null && k.Adds.ContainsKey(a[0])).Select(a => L.F(a[1], k.Adds[a[0]]))));
            string s;
            return L.T(WhyText.TryGetValue(k.Why ?? "", out s) ? s : WhyText["mix"]);
        }

        // 敵人和房間不寫數字：資料裡的一筆不等於一種敵人或一個房間
        static readonly string[][] AddText = {
            new[] { "item", "{0} 個道具" }, new[] { "trinket", "{0} 個飾品" }, new[] { "player", "{0} 個角色" }, new[] { "pocket", "{0} 個卡牌或藥丸" }, new[] { "challenge", "{0} 個挑戰" },
            new[] { "enemy", "敵人" }, new[] { "boss", "Boss" }, new[] { "rooms", "房間" },
        };

        static readonly Dictionary<string, string> WhyText = new Dictionary<string, string> {
            { "img", "只換圖片，不影響玩法。" },
            { "snd", "只換聲音，不影響玩法。" },
            { "font", "只換字型，不影響玩法。" },
            { "most", "大多是換圖片或聲音，也改了一點遊戲資料。" },
            { "data", "改了遊戲本來的資料，沒有加新東西。" },
            { "words", "只換遊戲裡的文字。" },
            { "text", "從名稱看得出是翻譯。" },
            { "lib", "給其他模組用的工具，自己多半沒有效果。" },
            { "mix", "看它的檔案、程式和作者的說明判斷的。" },
        };

        // kind 是 null 代表改回自動判斷
        void SetKind(ICollection<string> folders, string kind)
        {
            foreach (var f in folders) if (kind == null) st.Settings.Kinds.Remove(f); else st.Settings.Kinds[f] = kind;
            SafeSaveSettings();
            RefreshList();
            Mod one;
            string who = folders.Count == 1 && st.ByFolder.TryGetValue(folders.First(), out one) ? L.F("「{0}」", st.DisplayName(one)) : L.F("{0} 個模組", folders.Count);
            SetHint(kind == null ? L.F("{0}的類型已經改回自動判斷。", who) : L.F("已把{0}的類型改成「{1}」。", who, Kinds.NameOf(kind)));
        }

        ToolStripMenuItem KindMenu(List<Mod> sel)
        {
            var menu = new ToolStripMenuItem(L.T("類型"));
            var folders = sel.Select(m => m.Folder).ToArray();
            var own = sel.Select(st.OwnKind).Distinct().ToList();
            var auto = sel.Count == 1 ? st.AutoKind(sel[0]) : null;
            var it = Item(auto == null ? L.T("自動判斷") : L.F("自動判斷（{0}）", Kinds.NameOf(auto.Kind)), () => SetKind(folders, null));
            it.Checked = own.Count == 1 && own[0] == null;
            menu.DropDownItems.Add(it);
            menu.DropDownItems.Add(new ToolStripSeparator());
            foreach (var c in Kinds.Codes)
            {
                string code = c;
                it = Item(Kinds.NameOf(c), () => SetKind(folders, code));
                it.Checked = own.Count == 1 && own[0] == c;
                menu.DropDownItems.Add(it);
            }
            return menu;
        }

        // ---------- 模組右鍵選單 ----------

        void FillModMenu(ContextMenuStrip menu)
        {
            menu.Items.Clear();
            var sel = SelectedMods();
            var folders = sel.Select(m => m.Folder).ToArray();
            string n = sel.Count > 1 ? L.F("這 {0} 個", sel.Count) : "";
            menu.Items.Add(Item(L.F("開啟{0}", n), () => SetMods(sel, true)));
            menu.Items.Add(Item(L.F("關閉{0}", n), () => SetMods(sel, false)));
            menu.Items.Add(new ToolStripSeparator());
            var move = new ToolStripMenuItem(L.T("移到資料夾"));
            foreach (var f in st.Settings.Folders) { string ff = f; move.DropDownItems.Add(Item(f, () => AssignMods(folders, ff))); }
            move.DropDownItems.Add(Item(L.T("未分類"), () => AssignMods(folders, "")));
            move.DropDownItems.Add(new ToolStripSeparator());
            move.DropDownItems.Add(Item(L.T("新資料夾…"), () => { string x = NewFolder(); if (x != null) AssignMods(folders, x); }));
            menu.Items.Add(move);
            menu.Items.Add(KindMenu(sel));
            menu.Items.Add(Item(sel.Count > 1 ? L.F("複製這 {0} 個的名稱（Ctrl+C）", sel.Count) : L.T("複製名稱（Ctrl+C）"), () => CopyNames(sel)));
            if (sortKey == "custom")
            {
                var ord = new ToolStripMenuItem(L.T("調整順序"));
                ord.DropDownItems.Add(Item(L.T("移到最上面"), () => MoveToGap(sel, 0)));
                ord.DropDownItems.Add(Item(L.T("往上移（Alt+↑）"), () => NudgeMods(-1)));
                ord.DropDownItems.Add(Item(L.T("往下移（Alt+↓）"), () => NudgeMods(1)));
                ord.DropDownItems.Add(Item(L.T("移到最下面"), () => MoveToGap(sel, lv.Items.Count)));
                menu.Items.Add(ord);
            }
            if (sel.Any(m => m.WorkshopId != null))
                menu.Items.Add(Item(L.T("重新檢查前置（連線 Steam）"), () => { var _ = CheckOnline(sel); }, !checking && !opt.Offline));
            if (sel.Any(m => st.NewsOf(m) != null))
                menu.Items.Add(Item(L.T("標成看過了"), () => { foreach (var f in folders) st.Settings.News.Remove(f); SafeSaveSettings(); RefreshList(); }));
            if (sel.Count != 1) return;
            var one = sel[0];
            menu.Items.Add(new ToolStripSeparator());
            if (st.DataDirOf(one) != null) menu.Items.Add(Item(L.T("⚙ 模組設定…"), () => OpenConfig(one)));
            else foreach (var t in TargetsOf(one)) { var target = t; menu.Items.Add(Item(L.F("⚙「{0}」的設定…", st.DisplayName(t)), () => OpenConfig(target, one))); }
            menu.Items.Add(Item(L.T("自訂名稱／備註…"), () => EditCustom(one)));
            menu.Items.Add(Item(L.T("開啟模組資料夾"), () => OpenFolder(one.Dir)));
            if (one.WorkshopId != null) menu.Items.Add(Item(L.T("開啟工作坊頁面"), () => OpenWorkshop(one.WorkshopId)));
        }

        void EditCustom(Mod m)
        {
            string cur;
            st.Settings.CustomNames.TryGetValue(m.Folder, out cur);
            var r = Dlg.Ask(this, L.T("自訂名稱／備註"), new[] { L.F("顯示名稱（留空 = 用原本的「{0}」）：", m.OrigName), L.T("備註：") }, new[] { cur, st.NoteOf(m) });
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
            try { StartProc("steam://url/CommunityFilePage/" + id, ""); }
            catch { try { StartProc("https://steamcommunity.com/sharedfiles/filedetails/?id=" + id, ""); } catch { } }
        }

        // ---------- 右邊資訊 ----------

        // 一個模組都沒有：每顆按鈕都是針對某個模組的，全部收起來，換成怎麼開始
        void ShowNothing()
        {
            var old = pic.Image;
            pic.Image = null;
            if (old != null) old.Dispose();
            picFor = infoSig = null;
            lblName.Show(L.T("還沒有模組"));
            lblSub.Show("");
            foreach (var b in new[] { bConfig, bFixDeps, bRgon, bGetMissing, bOpenDir, bWorkshop, bCustom, bOptional }) b.Visible = false;
            bShop.Visible = true;
            info.Text = L.F("到 Steam 工作坊訂閱想要的模組，等 Steam 下載好，再開一次遊戲，模組就會出現在這裡。\n\n自己做的模組，把資料夾放進這裡就可以：\n{0}", st.ModsDir);
        }

        void ShowDetails(Mod m)
        {
            detailMod = m;
            bShop.Visible = false;
            bOpenDir.Visible = bCustom.Visible = true;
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
            if (st.DisplayName(m) != m.OrigName) sub.Add(L.F("原名：{0}", m.OrigName));
            sub.Add((m.IsWorkshopFolder ? L.T("工作坊模組") : L.T("本機模組")) + (m.Version != null ? L.F("　版本 {0}", m.Version) : ""));
            sub.Add(L.F("資料夾：{0}", m.Folder));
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
            if (note != "") { add(L.T("備註"), Theme.Sub, true); add(note + "\n", Theme.Text, false); }
            if (news == Store.NewMark) add(L.T("★ 新加入的模組\n"), Theme.Info, true);
            else if (news != null)
            {
                add(L.F("★ 最近更新過（{0}）", news), Theme.Info, true);
                add(m.IsWorkshopFolder ? L.T("如果你改過它的檔案，這次更新可能已經蓋掉了。\n") : "", Theme.Sub, false);
            }
            var twins = st.TwinsOf(m);
            if (twins.Count > 0) add(L.F("✗ 同一個模組開了兩份：{0}\n　建議只留一份。\n", Names(twins)), Theme.Bad, true);
            string kind = st.KindOf(m);
            if (kind != null) { add(L.F("類型：{0}", KindName(m)), Theme.Kind(kind), true); add(KindWhy(m) + "\n", Theme.Sub, false); }
            if (m.WorkshopId != null)
            {
                add(L.T("前置模組"), Theme.Sub, true);
                if (reqs == null) add(st.NeedsCheck(m) ? L.T("還沒檢查，連上 Steam 後會自動查。") : L.T("工作坊上查不到這個模組。"), Theme.Sub, false);
                else if (reqs.Count == 0) add(L.T("不需要其他模組。"), Theme.Sub, false);
                else foreach (var r in reqs)
                {
                    string opt = r.Optional ? L.T("可選，") : "";
                    if (r.State == 0) add(L.F("✓ {0}（{1}已開啟）", r.Title, opt), Theme.Ok, false);
                    else if (r.State == 3) add(L.F("✓ REPENTOGON 懺悔龍（{0}遊戲已安裝）", opt), Theme.Ok, false);
                    else if (r.Optional) add(L.F("○ {0}（可選，{1}）", r.Title, r.State == 1 ? L.T("沒開") : r.State == 4 ? L.T("遊戲還沒安裝") : L.T("沒訂閱")), Theme.Sub, false);
                    else if (r.State == 1) add(L.F("⚠ {0}（有安裝但沒開）", r.Title), Theme.Warn, false);
                    else add("✗ " + r.Title + (r.State == 4 ? L.T("（遊戲還沒安裝）") : L.T("（沒訂閱）")), Theme.Bad, false);
                }
            }
            var needers = st.DependentsOf(m);
            if (needers.Count > 0)
            {
                add(L.F("\n需要它的模組（{0}）", needers.Count), Theme.Sub, true);
                foreach (var x in needers.OrderByDescending(x => x.Want)) add((x.Want ? "● " : "○ ") + st.DisplayName(x), x.Want ? Theme.Text : Theme.Sub, false);
            }
            string desc = CleanBbcode(m.Description);
            if (desc != "") { add(L.T("\n說明"), Theme.Sub, true); add(desc, Theme.Text, false); }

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
            SetHint(L.F("已勾選前置：{0}。記得按「套用變更」。", Names(added)));
        }

        void GetMissing()
        {
            foreach (var r in st.ReqsOf(detailMod).Where(x => x.Bad && x.State == 2).Take(5)) OpenWorkshop(r.Id);
            SetHint(L.T("訂閱後等 Steam 下載好，再開一次遊戲，模組就會出現在這裡。"));
        }

        void EditOptional(Mod m)
        {
            var reqs = st.ReqsOf(m);
            if (reqs == null || reqs.Count == 0) return;
            using (var f = Dlg.Shell(L.F("可選前置 — {0}", st.DisplayName(m))))
            {
                var tl = Dlg.Stack();
                tl.Controls.Add(new Label { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(Px(440), 0), Margin = Padding.Empty, Text = L.T("勾起來的前置會當成「可選」：照樣顯示，\n但沒開也不會警告，也不會被自動開啟。") });
                var box = new Panel { Width = Px(440), Padding = new Padding(Px(10), Px(8), Px(4), Px(8)), Margin = new Padding(0, Px(12), 0, 0), Tag = "panel" };
                var clb = new CheckedListBox { CheckOnClick = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, IntegralHeight = false };
                foreach (var r in reqs) clb.Items.Add(r.Title ?? r.Id, r.Optional);
                box.Controls.Add(clb);
                box.Height = box.Padding.Vertical + (fN.Height + Px(5)) * Math.Min(8, reqs.Count);
                tl.Controls.Add(box);
                var ok = Dlg.Button(L.T("確定"), Look.Primary);
                var cancel = Dlg.Button(L.T("取消"));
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
                SetHint(ids.Count > 0 ? L.F("已把 {0} 個前置標成可選。", ids.Count) : L.T("已取消可選標記。"));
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
                foreach (var t in to) { var target = t; menu.Items.Add(new ToolStripMenuItem((L.F("「{0}」的設定…", st.DisplayName(t))).Replace("&", "&&"), null, (s, e) => OpenConfig(target, m))); }
                menu.Closed += (s, e) => BeginInvoke((Action)menu.Dispose);
                menu.Show(bConfig, new Point(0, bConfig.Height));
                return;
            }
            if (dir == null) { Dlg.Tell(this, L.F("「{0}」沒有設定存檔。\n可能這個模組沒有設定，或是還沒在遊戲裡開過。", st.DisplayName(m))); return; }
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
            s = Regex.Replace(s, @"\n[ \t]{4,}", L.T("\n　"));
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
                menu.Items.Add(new ToolStripMenuItem((L.F("{0}　（{1} 個）", Store.NameOf(p.Name), p.Mods.Count)).Replace("&", "&&"), null, (s, e) =>
                {
                    curPreset = x.Name;
                    UpdateCounts();
                    SetHint(st.IsCurrent(x) ? L.F("現在就是「{0}」。", Store.NameOf(x.Name)) : L.F("選了「{0}」：{1}。按「切換成這個組合」就會套用。", Store.NameOf(x.Name), Diff(x.Name == Store.AutoBackupName ? st.UndoTarget() : x)));
                }) { Checked = st.IsCurrent(p) });
            }
            if (menu.Items.Count == 0) menu.Items.Add(Item(L.T("還沒有組合。先選好模組，再按「存成新組合…」"), () => { }, false));
            return menu;
        }

        string Diff(Preset p)
        {
            var set = new HashSet<string>(p.Mods, StringComparer.OrdinalIgnoreCase);
            int ask = st.NewSince(p).Count(m => m.OnDisk);
            return L.F("會開啟 {0} 個、關閉 {1} 個", st.Mods.Count(m => !m.OnDisk && set.Contains(m.Folder)), st.Mods.Count(m => m.OnDisk && !set.Contains(m.Folder)) - ask)
                + (ask > 0 ? L.F("，後來才加入的 {0} 個會先問你", ask) : "");
        }

        ContextMenuStrip PresetMenu()
        {
            bool has = SelectedPreset() != null, own = has && curPreset != Store.AutoBackupName;
            return MakeMenu(
                Item(L.T("只載入勾選，先不套用"), () => LoadSelectedPreset(false), has),
                Item(L.T("用目前勾選覆蓋這個組合"), OverwritePreset, own),
                Item(L.T("重新命名…"), RenamePreset, own),
                Item(L.T("刪除這個組合"), DeletePreset, own),
                new ToolStripSeparator(),
                Item(L.T("複製分享代碼：這個組合"), SharePreset, own),
                Item(L.T("複製分享代碼：目前勾選的模組"), ShareTicked, st.Mods.Any(m => m.Want)),
                Item(L.T("貼上分享代碼…"), PasteCode),
                Item(L.T("看看還缺哪些模組…"), ShowMissing, has && st.MissingIds(SelectedPreset()).Count > 0),
                new ToolStripSeparator(),
                Item(L.T("建立桌面捷徑（點兩下就切換成這個組合）"), () => MakePresetShortcut(SelectedPreset().Name), has));
        }

        Dictionary<string, bool> Ticks() { return st.Mods.ToDictionary(m => m.Folder, m => m.Want); }

        void SetTicks(Dictionary<string, bool> was)
        {
            foreach (var m in st.Mods) { bool w; m.Want = was.TryGetValue(m.Folder, out w) ? w : m.OnDisk; }
            RefreshList();
        }

        // 存好組合之後才加入的模組：組合裡沒有它們，直接切換會默默關掉，所以先問。回傳 0 = 加進組合、1 = 關掉、2 = 取消
        internal static int AskNew(IWin32Window owner, Store st, Preset p, List<Mod> fresh)
        {
            if (fresh.Count == 0) return 1;
            return Dlg.Choose(owner, L.F("存好「{0}」之後才加入的 {1} 個模組現在開著：\n\n{2}\n\n要加進這個組合嗎？", p.Name, fresh.Count, Lines(fresh.Select(m => "・" + st.DisplayName(m)).ToList())),
                L.T("加進組合，繼續開著"), L.T("不加，關掉它們"), L.T("取消"));
        }

        void LoadSelectedPreset(bool apply)
        {
            SyncNow();
            var p = SelectedPreset();
            if (p == null) return;
            string name = p.Name, shown = Store.NameOf(name);
            bool undo = name == Store.AutoBackupName;
            var was = Ticks();

            // 正在調、還沒套用的勾選會被蓋掉
            int chg = st.ChangedCount();
            if (chg > 0 && !st.IsTicked(p))
            {
                int a = Dlg.Careful(this, L.F("還有 {0} 個變更沒套用，換成「{1}」會放棄它們。", chg, shown), L.T("放棄並切換"), L.T("先存成新組合…"), L.T("取消"));
                if (a == 1 && !SaveNewPreset()) return;
                if (a == 2) { SetHint(L.T("沒有切換。")); return; }
                curPreset = name;
                if ((p = SelectedPreset()) == null) return;
                foreach (var m in st.Mods) m.Want = m.OnDisk;
            }

            var fresh = undo ? new List<Mod>() : st.NewSince(p).Where(m => m.Want).ToList();
            int add = AskNew(this, st, p, fresh);
            if (add == 2) { SetTicks(was); SetHint(L.T("沒有切換。")); return; }
            int missing = st.LoadPresetInto(undo ? st.UndoTarget() : add == 0 ? new Preset { Name = name, Mods = p.Mods.Concat(fresh.Select(m => m.Folder)).ToList() } : p);
            string extra = missing > 0 ? L.F("（其中 {0} 個模組不在 mods 資料夾，還沒訂閱或已經移除）", missing) : "";
            RefreshList();
            bool same = st.ChangedCount() == 0;
            if (apply && !same && !DoApply())
            {
                // 中途取消，或一個都沒改成功：把勾選還原成切換前的樣子
                SetTicks(was);
                SetHint(L.T("沒有切換。"));
                return;
            }
            string did = lblHint.Text;
            TryPresets(() => st.SettleNew(name, fresh, add == 0));
            UpdateCounts();
            if (!apply) SetHint(L.F("已載入「{0}」{1}，按「套用變更」才會真的改。", shown, extra));
            else if (same) SetHint(L.F("現在的狀態已經跟「{0}」一樣了。{1}", shown, extra));
            else if (applyErrors > 0) SetHint(L.F("沒有完全切換成「{0}」：還有 {1} 個沒改成功。", shown, applyErrors));
            else SetHint(L.F("已切換成「{0}」。{1}{2}", shown, extra, did));
        }

        // 回傳 false 代表沒有存（取消或存檔失敗）
        bool SaveNewPreset()
        {
            st.RefreshPresets();
            var r = Dlg.Ask(this, L.T("存成新組合"), new[] { L.F("幫這個組合取個名字（會存目前勾選的 {0} 個模組）：", st.Mods.Count(m => m.Want)) }, new[] { "" });
            if (r == null || r[0] == "") return false;
            if (r[0] == Store.AutoBackupName) { Dlg.Tell(this, L.T("這個名字是自動備份在用的，換一個吧。")); return false; }
            if (st.FindPreset(r[0]) != null && !Dlg.Confirm(this, L.F("已經有叫「{0}」的組合了，要覆蓋嗎？", r[0]), L.T("覆蓋"))) return false;
            return StorePreset(r[0]);
        }

        bool StorePreset(string name)
        {
            if (!TryPresets(() => st.EditPresets(() => st.SetPreset(name, st.Mods.Where(m => m.Want).Select(m => m.Folder).ToList())))) return false;
            curPreset = name;
            UpdateCounts();
            SetHint(L.F("已存好組合「{0}」（{1} 個模組）。", name, st.Mods.Count(m => m.Want)));
            return true;
        }

        void OverwritePreset()
        {
            if (Dlg.Confirm(this, L.F("要用目前勾選的 {0} 個模組覆蓋「{1}」嗎？", st.Mods.Count(m => m.Want), curPreset), L.T("覆蓋"))) { st.RefreshPresets(); StorePreset(curPreset); }
        }

        void RenamePreset()
        {
            st.RefreshPresets();
            var p = SelectedPreset();
            if (p == null) return;
            var r = Dlg.Ask(this, L.T("重新命名組合"), new[] { L.T("新的名字：") }, new[] { p.Name });
            if (r == null || r[0] == "" || r[0] == p.Name) return;
            if (st.FindPreset(r[0]) != null || r[0] == Store.AutoBackupName) { Dlg.Tell(this, L.F("已經有叫「{0}」的組合了。", r[0])); return; }
            string old = p.Name, now = r[0];
            if (!TryPresets(() => st.EditPresets(() => st.FindPreset(old).Name = now))) return;
            curPreset = now;
            UpdateCounts();
            SetHint(L.F("已改名成「{0}」。", now));
            // 桌面捷徑認的是名字，改名後要跟著換，不然會變成「找不到組合」
            string lnk = ShortcutPath(old);
            if (File.Exists(lnk)) { try { File.Delete(lnk); } catch { } MakePresetShortcut(now); }
        }

        void DeletePreset()
        {
            st.RefreshPresets();
            var p = SelectedPreset();
            string lnk = p == null ? "" : ShortcutPath(p.Name);
            if (p == null || !Dlg.Sure(this, L.F("確定要刪除組合「{0}」嗎？\n只刪組合，不會動到模組。{1}", p.Name, File.Exists(lnk) ? L.T("桌面上它的捷徑也會一起移除。") : ""), L.T("刪除組合"))) return;
            string name = p.Name;
            if (!TryPresets(() => st.EditPresets(() => st.Presets.presets.RemoveAll(x => x.Name == name)))) return;
            if (File.Exists(lnk)) try { File.Delete(lnk); } catch { }
            curPreset = null;
            PickDefaultPreset();
            UpdateCounts();
            SetHint(L.T("已刪除組合。"));
        }

        public static string ShortcutDir; // 測試用：不要真的放到桌面

        static string ShortcutPath(string preset)
        {
            var bad = Path.GetInvalidFileNameChars();
            string safe = string.Concat(preset.Select(c => bad.Contains(c) ? '_' : c));
            if (safe.Length > 120) safe = safe.Substring(0, 120); // Windows 的路徑長度有限
            string dir = ShortcutDir ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            // 換語言之前建立的捷徑，檔名是那時候的語言
            var all = L.All("以撒組合 - {0}.lnk").Select(x => Path.Combine(dir, string.Format(x, safe))).ToList();
            return all.FirstOrDefault(File.Exists) ?? all[0];
        }

        void MakePresetShortcut(string name)
        {
            try
            {
                string path = ShortcutPath(name), exe = Path.Combine(st.GameDir, "isaac-ng.exe");
                Shortcut.Create(path, Application.ExecutablePath, "--apply-preset " + Options.Quote(name), st.ToolDir, File.Exists(exe) ? exe : Application.ExecutablePath, L.T("切換成以撒模組組合"));
                SetHint(L.F("桌面多了「{0}」，點兩下就會直接切換成這個組合。", Path.GetFileNameWithoutExtension(path)));
            }
            catch (Exception ex) { Dlg.Tell(this, L.F("建立捷徑失敗：{0}", Store.Why(ex))); }
        }

        // ---------- 套用、復原、開遊戲 ----------

        int applyErrors; // 上次套用有幾個沒改成功

        // 回傳 false 代表什麼都沒改（取消、沒有變更、或全部失敗）
        bool DoApply()
        {
            applyErrors = 0;
            SyncNow();
            if (st.ChangedCount() == 0) return false;
            var was = Ticks();
            var off = new List<string>();
            var miss = new List<string>();
            var rgon = st.Mods.Where(m => m.Want && st.LacksRgon(m)).ToList();
            if (AskRgon(rgon, L.T("照樣套用")) != 1) return false;
            foreach (var m in st.Mods.Where(x => x.Want))
                foreach (var r in (st.ReqsOf(m) ?? new List<ReqStatus>()).Where(x => x.Bad && x.State != 4))
                    (r.State == 1 ? off : miss).Add(L.F("・{0} 需要「{1}」", st.DisplayName(m), r.Title));
            if (off.Count > 0)
            {
                int a = Dlg.Choose(this, L.F("這些模組需要的前置沒開：\n\n{0}", Lines(off)), L.T("一併開啟再套用"), L.T("照樣套用"), L.T("取消"));
                if (a == 2) return false;
                if (a == 0) st.EnableDepsOf(st.Mods.Where(x => x.Want).ToList());
            }
            if (miss.Count > 0 && !Dlg.Confirm(this, L.F("這些模組需要的前置你沒有訂閱，開了可能會出錯：\n\n{0}\n\n（選那個模組，再按右邊的「去訂閱缺的前置」）", Lines(miss)), L.T("還是要套用"))) { SetTicks(was); return false; }
            int done;
            var errs = st.Apply(out done);
            applyErrors = errs.Count;
            RefreshList();
            if (done == 0)
            {
                if (errs.Count > 0) Dlg.Tell(this, L.F("沒有套用任何變更：\n\n{0}", Lines(errs)));
                SetHint(L.T("沒有套用任何變更。"));
                return false;
            }
            if (errs.Count > 0) Dlg.Tell(this, L.F("有 {0} 個沒改成功：\n\n{1}", errs.Count, Lines(errs)));
            SetHint(L.F("已套用 {0} 個變更。{1}", done, errs.Count > 0 ? L.F("還有 {0} 個沒改成功。", errs.Count) : st.GameRunning() ? L.T("遊戲正開著，要整個關掉再開才會生效。") : L.T("下次開遊戲就會生效。")));
            return true;
        }

        static string Lines(List<string> all, int max = 12)
        {
            var l = all.Distinct().ToList();
            return string.Join("\n", l.Take(max)) + (l.Count > max ? L.F("\n…還有 {0} 個", l.Count - max) : "");
        }

        void Undo()
        {
            SyncNow();
            var p = st.UndoTarget();
            if (p == null || !Dlg.Confirm(this, L.F("要回到上次套用之前的狀態嗎？\n{0}。\n（復原之後再按一次，就會變回現在這樣）", Diff(p)), L.T("復原"))) return;
            var was = Ticks();
            st.LoadPresetInto(p);
            if (!DoApply()) { SetTicks(was); SetHint(L.T("沒有復原。")); }
            else if (applyErrors > 0) SetHint(L.F("沒有完全復原：還有 {0} 個沒改成功。", applyErrors));
            else SetHint(L.F("已復原。{0}", lblHint.Text));
        }

        ContextMenuStrip ToolsMenu()
        {
            var auto = Item(L.T("開模組時自動開啟它的前置"), () => { st.Settings.AutoEnableDeps = !st.Settings.AutoEnableDeps; SafeSaveSettings(); });
            auto.Checked = st.Settings.AutoEnableDeps;
            int todo = st.Mods.Count(st.NeedsCheck);
            bool net = !checking && !opt.Offline;
            var sum = Item(L.T("啟動時顯示模組變動"), () => { st.Settings.HideSummary = !st.Settings.HideSummary; SafeSaveSettings(); });
            sum.Checked = !st.Settings.HideSummary;
            var upd = Item(L.T("自動檢查管理器新版"), () => { st.Settings.NoUpdateCheck = !st.Settings.NoUpdateCheck; SafeSaveSettings(); });
            upd.Checked = !st.Settings.NoUpdateCheck;
            var lang = new ToolStripMenuItem(L.En ? "Language / 語言" : L.T("語言") + " / Language");
            for (int i = 0; i < L.Codes.Length; i++)
            {
                string c = L.Codes[i];
                var it = Item(L.Names[i], () => SetLang(c));
                it.Checked = c == L.Code;
                lang.DropDownItems.Add(it);
            }
            return MakeMenu(
                lang,
                new ToolStripSeparator(),
                auto,
                sum,
                upd,
                new ToolStripSeparator(),
                Item(L.F("檢查還沒查過的前置（{0} 個）", todo), () => { var _ = CheckOnline(null); }, net && todo > 0),
                Item(L.T("全部模組重查一次前置…"), RecheckAll, net),
                Item(L.T("把「最近更新」全部標成看過了"), ClearNews, st.Settings.News.Count > 0),
                new ToolStripSeparator(),
                Item(L.T("重新讀取 mods 資料夾"), Reload),
                Item(L.T("指定懺悔龍啟動器的位置…"), () => PickLauncher()),
                Item(L.T("開啟 mods 資料夾"), () => OpenFolder(st.ModsDir)),
                Item(L.T("開啟管理器資料夾"), () => OpenFolder(st.ToolDir)),
                new ToolStripSeparator(),
                Item(L.F("立刻檢查管理器新版（現在 {0}）", Short(current)), () => { var _ = CheckUpdate(true); }, !updateBusy));
        }

        public bool Restart; // 換了語言，關掉後要重開

        void SetLang(string c)
        {
            if (c == L.Code) return;
            int chg = st.ChangedCount();
            if (chg > 0)
            {
                int a = Dlg.Choose(this, L.F("換語言要重開管理器，但還有 {0} 個變更沒套用。", chg), L.T("套用後換語言"), L.T("放棄變更"), L.T("取消"));
                if (a == 2 || a == 0 && (!DoApply() || st.ChangedCount() > 0)) return;
                if (a == 1) foreach (var m in st.Mods) m.Want = m.OnDisk;
            }
            string was = st.Settings.Lang;
            st.Settings.Lang = c;
            try { st.SaveSettings(); }
            catch (Exception ex) { st.Settings.Lang = was; Dlg.Tell(this, L.F("設定存檔失敗：{0}", Store.Why(ex))); return; }
            Restart = true;
            Close();
        }

        void RecheckAll()
        {
            int n = st.Mods.Count(m => m.WorkshopId != null);
            if (Dlg.Confirm(this, L.F("要把 {0} 個模組全部重查嗎？\nSteam 限制很嚴，大約查 20 個就會被擋幾分鐘，全部查完可能要半小時以上。\n只想更新一兩個的話，在模組上按右鍵 →「重新檢查前置」比較快。", n), L.T("全部重查")))
            {
                var _ = CheckOnline(st.Mods.ToList());
            }
        }

        void Reload()
        {
            int chg = st.ChangedCount();
            if (chg > 0 && !Dlg.Sure(this, L.F("還有 {0} 個變更沒套用，重新讀取會放棄它們。", chg), L.T("放棄並重新讀取"))) return;
            targets.Clear();
            st.LoadMods();
            AfterReload();
            ScanKinds(true);
            SetHint(L.F("已重新讀取 mods 資料夾（{0} 個模組）。", st.Mods.Count));
            ShowSummary(true);
        }

        // 列出上次看過摘要之後，更新、新增、移除了哪些模組。asked = 使用者自己按重新讀取，沒有變動也要說一聲
        void ShowSummary(bool asked)
        {
            var all = st.Settings.Changes.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            bool show = asked || all.Count > 0 && !st.Settings.HideSummary;
            if (all.Count > 0) { st.Settings.Changes.Clear(); SafeSaveSettings(); }
            if (!show) return;
            if (all.Count == 0) { Dlg.Tell(this, L.F("模組沒有變動。\n沒有更新、新增或移除，現在一共 {0} 個。", st.Mods.Count)); return; }
            var up = all.Where(c => c.Old != null && c.New != null).Select(c => L.F("・{0}（{1} → {2}）", c.Name, Ver(c.Old), Ver(c.New))).ToList();
            var add = all.Where(c => c.Old == null).Select(c => "・" + c.Name).ToList();
            var gone = all.Where(c => c.New == null).Select(c => "・" + c.Name).ToList();
            string text = L.F("更新 {0} 個、新增 {1} 個、移除 {2} 個模組。", up.Count, add.Count, gone.Count);
            foreach (var g in new[] { Tuple.Create(L.T("更新"), up), Tuple.Create(L.T("新增"), add), Tuple.Create(L.T("移除"), gone) })
                if (g.Item2.Count > 0) text += "\n\n" + g.Item1 + "\n" + Lines(g.Item2, 8);
            if (up.Count + add.Count == 0) { Dlg.Tell(this, text); return; }
            if (Dlg.Choose(this, text, L.T("看「最近更新」"), L.T("知道了")) == 0) tree.SelectedNode = tree.Nodes["news"];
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
            ScanKinds();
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
                if (rgonWaiting && st.RgonInstalled && InFront()) { rgonWaiting = false; Dlg.Tell(this, L.F("懺悔龍裝好了。\n\n{0}", RgonNext())); }
            }
            catch (Exception ex) { SetHint(L.F("讀取 mods 資料夾時出錯：{0}", ex.Message)); }
        }

        public static Func<IntPtr> Front = Native.GetForegroundWindow; // 測試時會換掉
        bool InFront() { return Front() == Handle; }

        void ShowChanges(List<Mod> before)
        {
            PickDefaultPreset();
            if (before.SequenceEqual(st.Mods)) { RefreshList(); return; }
            int news = AfterReload();
            if (st.Moved != null) SetHint(L.F("遊戲搬家了，已改用新的位置：{0}", st.Moved));
            else SetHint(L.F("mods 資料夾有變動，已自動更新清單（現在 {0} 個模組）。{1}", st.Mods.Count, news > 0 ? L.F("有 {0} 個新加入或更新過，看左邊「最近更新」。", news) : ""));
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
            ScanKinds();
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
            if (chg > 0 && e.CloseReason == CloseReason.UserClosing)
            {
                int a = Dlg.Choose(this, L.F("還有 {0} 個變更沒套用。", chg), L.T("套用後關閉"), L.T("不套用，直接關閉"), L.T("取消"));
                if (a == 2 || a == 0 && (!DoApply() || st.ChangedCount() > 0)) { e.Cancel = true; return; }
            }
            st.Settings.Maximized = WindowState == FormWindowState.Maximized;
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            st.Settings.WindowWidth = b.Width;
            st.Settings.WindowHeight = b.Height;
            st.Settings.WindowX = b.X;
            st.Settings.WindowY = b.Y;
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
