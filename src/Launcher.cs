// 開始遊戲：順著懺悔龍啟動器（REPENTOGONLauncher.exe）開。
// 啟動器關掉遊戲後會留在畫面上，這時 Steam 認為遊戲還在跑，再叫 Steam 開一次不會有反應，
// 所以改成直接按啟動器視窗上的「Launch game」。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace IsaacModManager
{
    static class Launcher
    {
        public static string ProcName = "REPENTOGONLauncher"; // 測試時會換掉，才不會碰到使用者開著的那個
        public static Func<string, bool> Mine = p => true;    // 這個檔案是不是在管理器管的那份遊戲裡（主視窗會設定）
        const string ButtonText = "Launch game";

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public class State
        {
            public bool Running;          // 啟動器的程式在跑
            public IntPtr Top, Button;    // 主視窗和「Launch game」按鈕，找不到就是 0
            public bool Ready;            // 按鈕現在可以按
            public bool Asking;           // 主視窗被另一個對話框擋住
        }

        static string Str(Func<IntPtr, StringBuilder, int, int> f, IntPtr h)
        {
            var s = new StringBuilder(256);
            f(h, s, s.Capacity);
            return s.ToString();
        }

        static HashSet<uint> Pids()
        {
            var r = new HashSet<uint>();
            foreach (var p in Process.GetProcessesByName(ProcName)) using (p) if (Ours(p.Id)) r.Add((uint)p.Id);
            return r;
        }

        // 開著的啟動器是給另一份以撒用的
        public static bool Foreign()
        {
            bool found = false;
            foreach (var p in Process.GetProcessesByName(ProcName)) using (p) found |= !Ours(p.Id);
            return found;
        }

        // 啟動器可以指定要開哪一份遊戲（--isaac="…"）。指定了別份的不能去按，不然會開錯遊戲
        static bool Ours(int pid)
        {
            var x = Regex.Match(Proc.ArgsOf(pid) ?? "", "--isaac[= ]+(?:\"([^\"]+)\"|(\\S.*?\\.exe))", RegexOptions.IgnoreCase);
            return !x.Success || Mine(x.Groups[1].Success ? x.Groups[1].Value : x.Groups[2].Value);
        }

        public static State Look()
        {
            var s = new State();
            var pids = Pids();
            s.Running = pids.Count > 0;
            if (!s.Running) return s;
            EnumWindows((h, l) =>
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
                IntPtr btn = IntPtr.Zero;
                EnumChildWindows(h, (c, m) =>
                {
                    if (Str(GetWindowText, c).Replace("&", "").Trim() != ButtonText || Str(GetClassName, c).IndexOf("button", StringComparison.OrdinalIgnoreCase) < 0) return true;
                    btn = c;
                    return false;
                }, IntPtr.Zero);
                if (btn != IntPtr.Zero)
                {
                    s.Top = h;
                    s.Button = btn;
                    s.Asking = !IsWindowEnabled(h);
                    s.Ready = !s.Asking && IsWindowVisible(btn) && IsWindowEnabled(btn);
                    return false;
                }
                if (s.Top == IntPtr.Zero && Str(GetWindowText, h) != "") s.Top = h;
                return true;
            }, IntPtr.Zero);
            return s;
        }

        // 等於使用者自己按那顆按鈕：WM_COMMAND + BN_CLICKED。不用搶滑鼠，也不管視窗有沒有被蓋住。
        public static bool Click(State s)
        {
            return s.Ready && PostMessage(GetParent(s.Button), 0x111, (IntPtr)(GetDlgCtrlID(s.Button) & 0xFFFF), s.Button);
        }

        public static void BringToFront(State s)
        {
            if (s.Top == IntPtr.Zero) return;
            if (IsIconic(s.Top)) ShowWindow(s.Top, 9);
            Native.SetForegroundWindow(s.Top);
        }

        static readonly HashSet<IntPtr> pinned = new HashSet<IntPtr>();

        // 啟動期間固定在最上面。只呼叫 SetForegroundWindow 不夠：從 Steam 開的時候 Windows 常常不准搶到前面。
        public static void Pin(State s)
        {
            if (s.Top == IntPtr.Zero || !pinned.Add(s.Top)) return;
            BringToFront(s);
            SetWindowPos(s.Top, (IntPtr)(-1), 0, 0, 0, 0, 0x4013); // TOPMOST；不移動、不改大小、不等對方回應
        }

        public static void Unpin()
        {
            var pids = Pids();
            foreach (var h in pinned)
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pids.Contains(pid)) SetWindowPos(h, (IntPtr)(-2), 0, 0, 0, 0, 0x4013); // 取消 TOPMOST
            }
            pinned.Clear();
        }

        // 開著的啟動器放在哪裡
        public static string RunningPath()
        {
            return Pids().Select(p => Proc.PathOf((int)p)).FirstOrDefault(p => !string.IsNullOrEmpty(p));
        }
    }

    public partial class MainForm
    {
        // 測試時會換掉，免得真的去開 Steam
        public static Action<string, string> StartProc = (file, args) =>
        {
            var i = new ProcessStartInfo(file, args) { UseShellExecute = true };
            if (args != "") i.WorkingDirectory = Path.GetDirectoryName(file);
            using (Process.Start(i)) { }
        };
        static int playTick = 400, playLimit = 180000;

        Timer playTimer;

        void Play()
        {
            if (playTimer != null) return;
            if (st.GameRunning()) { Dlg.Tell(this, L.T("遊戲已經開著了。\n改過模組的話，要先把遊戲整個關掉再開。")); return; }
            string other = st.OtherGame();
            if (other != null && Dlg.Choose(this, L.F("另一份以撒正開著：\n{0}\n\nSteam 可能不會讓你同時開第二份。", other), L.T("照樣開始"), L.T("取消")) == 1) return;
            if (st.ChangedCount() > 0)
            {
                int a = Dlg.Choose(this, L.F("還有 {0} 個變更沒套用。", st.ChangedCount()), L.T("套用後開始遊戲"), L.T("不套用，直接開始"), L.T("取消"));
                if (a == 2 || a == 0 && (!DoApply() || st.ChangedCount() > 0)) return;
            }
            if (AskRgon(st.Mods.Where(m => m.OnDisk && st.LacksRgon(m)).ToList(), L.T("照樣開原版")) != 1) return;
            try
            {
                bool open = Launcher.Look().Running;
                if (!open && Launcher.Foreign()) { Dlg.Tell(this, L.T("開著的懺悔龍啟動器是給另一份以撒用的。\n請先把它關掉，再按一次「開始遊戲」。")); return; }
                if (!open && !StartLauncher()) return;
                WatchLauncher();
            }
            catch (Exception ex) { StopPlay(L.F("沒辦法開始遊戲：{0}", ex.Message)); }
        }

        // 回傳 true = 啟動器會出現，接著等它的按鈕
        bool StartLauncher()
        {
            string inSteam = Locate.LauncherInSteam(st.GameDir), known = st.Settings.LauncherPath;
            if (inSteam != null && File.Exists(inSteam))
            {
                StartProc(SteamRun, ""); // 經過 Steam 開，Steam 介面和好友邀請才會正常
                return true;
            }
            if (!st.RgonInstalled)
            {
                StartProc(SteamRun, ""); // 沒裝懺悔龍就是開原版，不要去找啟動器
                SetHint(L.T("正在請 Steam 開啟遊戲…"));
                return false;
            }
            if (known == null || !File.Exists(known))
            {
                known = null;
                // 自己找到的先問一次，不要直接執行使用者沒指定過的程式
                string near = st.Settings.NoLauncher ? null : Locate.LauncherNearby(st.GameDir);
                if (near != null)
                {
                    int a = Dlg.Choose(this, L.F("找到懺悔龍啟動器：\n{0}\n\n以後按「開始遊戲」都用它開嗎？", near), L.T("用它開"), L.T("指定別的…"), L.T("取消"));
                    if (a == 2 || a == 1 && !PickLauncher()) return false;
                    if (a == 0) { st.Settings.LauncherPath = near; SafeSaveSettings(); }
                    known = st.Settings.LauncherPath;
                }
            }
            if (known == null && !st.Settings.NoLauncher)
            {
                string why = inSteam != null ? L.F("Steam 啟動選項指定的懺悔龍啟動器不見了：\n{0}", inSteam) : L.F("找不到懺悔龍啟動器（{0}）。", Locate.LauncherExe);
                int a = Dlg.Choose(this, L.F("{0}\n\n如果它在別的地方，可以自己指定位置。", why), L.T("指定位置…"), L.T("以後都直接從 Steam 開"), L.T("取消"));
                if (a == 2) return false;
                if (a == 0) { if (!PickLauncher()) return false; known = st.Settings.LauncherPath; }
                else { st.Settings.NoLauncher = true; SafeSaveSettings(); }
            }
            if (known != null)
            {
                StartProc(known, "--isaac=\"" + Path.Combine(st.GameDir, Locate.GameExe) + "\"");
                return true;
            }
            StartProc(SteamRun, "");
            SetHint(L.T("正在請 Steam 開啟遊戲…"));
            return false;
        }

        const string SteamRun = "steam://rungameid/250900";

        // 測試時會換掉，不跳選檔視窗
        public static Func<IWin32Window, string, string> AskFile = (owner, start) =>
        {
            using (var d = new OpenFileDialog { Title = L.T("選擇懺悔龍啟動器"), Filter = L.F("懺悔龍啟動器|{0}", Locate.LauncherExe), InitialDirectory = start })
                return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
        };

        bool PickLauncher()
        {
            string old = st.Settings.LauncherPath, p = AskFile(this, old != null && File.Exists(old) ? Path.GetDirectoryName(old) : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            if (p == null) return false;
            if (!Path.GetFileName(p).Equals(Locate.LauncherExe, StringComparison.OrdinalIgnoreCase)) { Dlg.Tell(this, L.F("這不是 {0}。", Locate.LauncherExe)); return false; }
            st.Settings.LauncherPath = p;
            st.Settings.NoLauncher = false;
            SafeSaveSettings();
            SetHint(L.F("已記住懺悔龍啟動器的位置：{0}", p));
            return true;
        }

        void WatchLauncher()
        {
            int start = Environment.TickCount, ready = 0, gone = 0;
            bool clicked = false, saved = false, seen = false;
            bPlay.Enabled = false;
            SetHint(L.T("正在開啟懺悔龍啟動器…"));
            playTimer = new Timer { Interval = playTick };
            playTimer.Tick += (s, e) =>
            {
                try
                {
                    if (st.GameRunning()) { StopPlay(L.T("遊戲開始了。")); return; }
                    var l = Launcher.Look();
                    if (Environment.TickCount - start > playLimit)
                    {
                        StopPlay(l.Running ? L.T("等太久了，看一下懺悔龍啟動器的視窗，直接在那裡按「Launch game」。") : L.T("啟動器一直沒有出現，再按一次「開始遊戲」試試。"));
                        if (l.Running) Launcher.BringToFront(l);
                        return;
                    }
                    if (!l.Running)
                    {
                        // 啟動器更新自己時會短暫關掉再開，所以多等幾次才當成真的關了
                        if (seen && ++gone * playTimer.Interval > 8000) StopPlay(L.T("懺悔龍啟動器關掉了，沒有開遊戲。"));
                        return;
                    }
                    seen = true;
                    gone = 0;
                    Launcher.Pin(l);
                    if (!saved)
                    {
                        saved = true;
                        string p = Launcher.RunningPath();
                        if (p != null && p != st.Settings.LauncherPath) { st.Settings.LauncherPath = p; st.Settings.NoLauncher = false; SafeSaveSettings(); }
                    }
                    if (l.Asking) { ready = 0; SetHint(L.T("懺悔龍啟動器跳出了視窗，先回答它，之後會接著開。")); return; }
                    if (clicked) return;
                    // 連續兩次都可以按才按，免得視窗還在準備
                    ready = l.Ready ? ready + 1 : 0;
                    if (ready < 2) return;
                    if (!Launcher.Click(l)) return;
                    clicked = true;
                    start = Environment.TickCount;
                    SetHint(L.T("已經請懺悔龍啟動器開遊戲。它會先更新模組，可能要等一下…"));
                }
                catch (Exception ex) { StopPlay(L.F("沒辦法開始遊戲：{0}", ex.Message)); }
            };
            playTimer.Start();
        }

        void StopPlay(string hint)
        {
            if (playTimer != null) { playTimer.Dispose(); playTimer = null; }
            Launcher.Unpin();
            bPlay.Enabled = true;
            SetHint(hint);
        }
    }
}
