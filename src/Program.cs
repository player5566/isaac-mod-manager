// 進入點：命令列參數、只開一個視窗、桌面捷徑的「直接切換組合」

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("以撒模組管理器")]
[assembly: AssemblyVersion("3.2.0.0")]

namespace IsaacModManager
{
    public class Options
    {
        public string ModsDir, Snapshot, SnapConfig, Select, ApplyPreset, Log, Theme;
        public bool Offline, Quiet;
        public int Wait = 1000;

        public static Options Parse(string[] a)
        {
            var o = new Options();
            for (int i = 0; i < a.Length; i++)
            {
                string k = a[i].ToLowerInvariant(), v = i + 1 < a.Length ? a[i + 1] : null;
                if (k == "--offline") { o.Offline = true; continue; }
                if (k == "--quiet") { o.Quiet = true; continue; }
                i++;
                if (k == "--apply-preset") o.ApplyPreset = v;
                else if (k == "--mods") o.ModsDir = v;
                else if (k == "--log") o.Log = v;
                // 以下是測試截圖用
                else if (k == "--snapshot") { o.Snapshot = v; o.Offline = true; }
                else if (k == "--snap-config") o.SnapConfig = v;
                else if (k == "--select") o.Select = v;
                else if (k == "--theme") o.Theme = v;
                else if (k == "--wait") int.TryParse(v, out o.Wait);
                else i--;
            }
            return o;
        }

        // Windows 命令列的引號規則：名稱裡有 " 或結尾是 \ 也不會壞掉
        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char c in s)
            {
                if (c == '\\') { bs++; continue; }
                sb.Append('\\', c == '"' ? bs * 2 + 1 : bs).Append(c);
                bs = 0;
            }
            return sb.Append('\\', bs * 2).Append('"').ToString();
        }
    }

    static class Program
    {
        const string AppName = "以撒模組管理器";

        [STAThread]
        static void Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // TLS 1.2 / 1.3
            var opt = Options.Parse(args);
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            // 更新時舊版若還開著，會被改名成 ModManager.old.exe，這裡順手清掉
            try { File.Delete(Path.Combine(dir, "ModManager.old.exe")); } catch { }

            // 只開一個視窗：開第二次時把原本的叫到前面，免得兩個視窗互相蓋掉對方存的東西
            string id = "IsaacModManager-" + (opt.ApplyPreset != null || opt.Snapshot != null ? "tmp" + System.Diagnostics.Process.GetCurrentProcess().Id : "") + dir.ToLowerInvariant().Aggregate(17u, (h, c) => unchecked(h * 31 + c));
            bool mine;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, id, out mine))
            {
                if (!mine) { wake.Set(); return; }

                Store st;
                bool window = opt.ApplyPreset == null && opt.Snapshot == null;
                try { st = new Store(dir, opt.ModsDir, window ? AskGame : (Func<string>)null, window); }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    Show(opt, "讀取模組失敗：\n\n" + ex.Message, MessageBoxIcon.Error);
                    return;
                }
                if (opt.ApplyPreset != null) { ApplyPresetCli(st, opt); return; }

                bool showing = false;
                Application.ThreadException += (s, e) =>
                {
                    st.Log("error.log", e.Exception + "\r\n");
                    if (showing || opt.Snapshot != null) return; // 同一時間只跳一個錯誤視窗，避免關不掉
                    showing = true;
                    Show(opt, "出錯了（詳細內容記在 ModManager\\error.log）：\n\n" + e.Exception.Message, MessageBoxIcon.Error);
                    showing = false;
                };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => st.Log("error.log", e.ExceptionObject + "\r\n");

                var form = new MainForm(st, opt);
                var reg = ThreadPool.RegisterWaitForSingleObject(wake, (o, t) =>
                {
                    try { form.BeginInvoke((Action)(() => { if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal; form.Activate(); Native.SetForegroundWindow(form.Handle); })); } catch { }
                }, null, -1, false);
                Application.Run(form);
                reg.Unregister(null);
            }
        }

        // 自動找不到遊戲時才會出現
        static string AskGame()
        {
            Dlg.Init();
            Theme.Set(true);
            string text = "找不到以撒裝在哪裡。\n管理器旁邊和 Steam 的遊戲庫都找過了。\n\n請選擇遊戲資料夾，就是裡面有 " + Locate.GameExe + " 的那個。";
            while (Dlg.Choose(null, text, "選擇資料夾…", "結束") == 0)
                using (var d = new FolderBrowserDialog { Description = "選擇以撒的遊戲資料夾（裡面有 " + Locate.GameExe + "）", ShowNewFolderButton = false })
                {
                    if (d.ShowDialog() != DialogResult.OK) continue;
                    string g = Locate.FromPick(d.SelectedPath);
                    if (g != null) return g;
                    text = "這裡沒有 " + Locate.GameExe + "：\n" + d.SelectedPath + "\n\n在 Steam 的以撒上按右鍵 → 管理 → 瀏覽本機檔案，打開的就是遊戲資料夾。";
                }
            return null;
        }

        static void Show(Options opt, string msg, MessageBoxIcon icon)
        {
            if (opt.Log != null) File.WriteAllText(opt.Log, msg, new UTF8Encoding(false));
            if (!opt.Quiet) MessageBox.Show(msg, AppName, MessageBoxButtons.OK, icon);
        }

        // 桌面捷徑用：不開視窗，直接切換組合
        static void ApplyPresetCli(Store st, Options opt)
        {
            string msg;
            var p = st.FindPreset(opt.ApplyPreset);
            if (p == null) msg = "找不到組合「" + opt.ApplyPreset + "」，可能被改名或刪掉了。";
            else
            {
                string name = p.Name;
                int missing = st.LoadPresetInto(p), done;
                var errs = st.Apply(out done);
                msg = (errs.Count == 0 ? "已切換成「" : "沒有完全切換成「") + name + "」：現在開啟 " + st.Mods.Count(m => m.OnDisk) + " 個模組（這次改了 " + done + " 個）。";
                if (missing > 0) msg += "\n組合裡有 " + missing + " 個模組已經不在 mods 資料夾。";
                int prob = st.Mods.Count(st.HasProblem);
                if (prob > 0) msg += "\n注意：有 " + prob + " 個模組的前置有問題，打開管理器看「前置有問題」。";
                int rgon = st.Mods.Count(m => m.Want && st.LacksRgon(m));
                if (rgon > 0) msg += "\n注意：有 " + rgon + " 個模組需要懺悔龍（REPENTOGON），但遊戲還沒安裝它。";
                if (errs.Count > 0) msg += "\n有 " + errs.Count + " 個沒改成功：\n" + string.Join("\n", errs.Take(12));
                if (Store.GameRunning()) msg += "\n\n遊戲正開著，要整個關掉再開才會生效。";
            }
            Show(opt, msg, MessageBoxIcon.Information);
        }
    }
}
