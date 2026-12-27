// 進入點：命令列參數、只開一個視窗、桌面捷徑的「直接切換組合」

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("以撒模組管理器")]
[assembly: AssemblyVersion("3.8.0.0")]

namespace IsaacModManager
{
    public class Options
    {
        public string ModsDir, Snapshot, SnapConfig, Select, ApplyPreset, Log, Theme, Lang;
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
                else if (k == "--lang") o.Lang = v;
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
        static string AppName { get { return L.T("以撒模組管理器"); } }

        [STAThread]
        static void Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // Steam 和 GitHub 都支援 TLS 1.2。不要加 1.3：.NET 4.7.2 以前不認得，會丟例外，舊一點的 Windows 10 就整個打不開
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var opt = Options.Parse(args);
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            // 更新時舊版若還開著，會被改名成 ModManager.old.exe，這裡順手清掉
            try { File.Delete(Path.Combine(dir, "ModManager.old.exe")); } catch { }

            // 只開一個視窗：開第二次時把原本的叫到前面，免得兩個視窗互相蓋掉對方存的東西
            bool restart = false;
            string id = "IsaacModManager-" + (opt.ApplyPreset != null || opt.Snapshot != null ? "tmp" + System.Diagnostics.Process.GetCurrentProcess().Id : "") + dir.ToLowerInvariant().Aggregate(17u, (h, c) => unchecked(h * 31 + c));
            bool mine;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, id, out mine))
            {
                if (!mine) { wake.Set(); return; }
                var reg = ThreadPool.RegisterWaitForSingleObject(wake, (o, t) => BringUp(), null, -1, false);

                Store st;
                bool window = opt.ApplyPreset == null && opt.Snapshot == null;
                string lang = L.Known(opt.Lang) ? opt.Lang : Store.PeekLang(dir), picked = null;
                L.Set(lang ?? L.FromSystem());
                if (window && lang == null)
                {
                    Theme.Set(opt.Theme != "light");
                    picked = Dlg.PickLang(L.Code);
                    if (picked != null) { L.Set(picked); Dlg.Font = null; } // 字型跟著語言換
                }
                try { st = new Store(dir, opt.ModsDir, window ? AskGame : (Func<string>)null, window); }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    Show(opt, L.F("讀取模組失敗：\n\n{0}", ex.Message), MessageBoxIcon.Error);
                    return;
                }
                if (picked != null) st.Settings.Lang = picked; // 主視窗一開就會存檔
                if (opt.ApplyPreset != null) { ApplyPresetCli(st, opt); return; }

                bool showing = false;
                Application.ThreadException += (s, e) =>
                {
                    st.Log("error.log", e.Exception + "\r\n");
                    if (showing || opt.Snapshot != null) return; // 同一時間只跳一個錯誤視窗，避免關不掉
                    showing = true;
                    Show(opt, L.F("出錯了（詳細內容記在 ModManager\\error.log）：\n\n{0}", e.Exception.Message), MessageBoxIcon.Error);
                    showing = false;
                };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => st.Log("error.log", e.ExceptionObject + "\r\n");

                var form = new MainForm(st, opt);
                Application.Run(form);
                reg.Unregister(null);
                restart = form.Restart;
            }
            // 要等上面的「只開一個視窗」放開之後才能再開
            if (restart) System.Diagnostics.Process.Start(Application.ExecutablePath, string.Join(" ", args.Where((a, i) => a != "--lang" && (i == 0 || args[i - 1] != "--lang")).Select(Options.Quote)));
        }

        // 又開了一次管理器：把已經開著的叫到前面。可能正停在選語言或別的對話框，所以叫最後打開的那個視窗
        static void BringUp()
        {
            try
            {
                var first = Application.OpenForms.Cast<Form>().FirstOrDefault();
                if (first != null) first.BeginInvoke((Action)(() =>
                {
                    var all = Application.OpenForms.Cast<Form>().ToList();
                    foreach (var f in all.Where(f => f.WindowState == FormWindowState.Minimized)) Native.ShowWindow(f.Handle, 9); // 還原成縮小前的樣子
                    all[all.Count - 1].Activate();
                    Native.SetForegroundWindow(all[all.Count - 1].Handle);
                }));
            }
            catch { } // 剛好正在關閉
        }

        // 自動找不到遊戲時才會出現
        static string AskGame()
        {
            Dlg.Init();
            Theme.Set(true);
            string text = L.F("找不到以撒裝在哪裡。\n管理器旁邊和 Steam 的遊戲庫都找過了。\n\n請選擇遊戲資料夾，就是裡面有 {0} 的那個。", Locate.GameExe);
            while (Dlg.Choose(null, text, L.T("選擇資料夾…"), L.T("結束")) == 0)
                using (var d = new FolderBrowserDialog { Description = L.F("選擇以撒的遊戲資料夾（裡面有 {0}）", Locate.GameExe), ShowNewFolderButton = false })
                {
                    if (d.ShowDialog() != DialogResult.OK) continue;
                    string g = Locate.FromPick(d.SelectedPath);
                    if (g != null) return g;
                    text = L.F("這裡沒有 {0}：\n{1}\n\n在 Steam 的以撒上按右鍵 → 管理 → 瀏覽本機檔案，打開的就是遊戲資料夾。", Locate.GameExe, d.SelectedPath);
                }
            return null;
        }

        static void Show(Options opt, string msg, MessageBoxIcon icon)
        {
            if (opt.Log != null) File.WriteAllText(opt.Log, msg, new UTF8Encoding(false));
            if (opt.Quiet) return;
            if (Dlg.Auto != null) Dlg.Auto(msg, new string[0]);
            else MessageBox.Show(msg, AppName, MessageBoxButtons.OK, icon);
        }

        // 桌面捷徑用：不開視窗，直接切換組合
        static void ApplyPresetCli(Store st, Options opt)
        {
            string msg;
            var p = st.FindPreset(opt.ApplyPreset);
            if (p == null) msg = L.F("找不到組合「{0}」，可能被改名或刪掉了。", opt.ApplyPreset);
            else
            {
                string name = p.Name;
                bool undo = name == Store.AutoBackupName;
                var fresh = undo ? new List<Mod>() : st.NewSince(p).Where(m => m.OnDisk).ToList();
                int add = 1, done;
                if (fresh.Count > 0 && !opt.Quiet)
                {
                    Dlg.Init();
                    Theme.Set(st.Settings.Theme != "light");
                    add = MainForm.AskNew(null, st, p, fresh);
                    if (add == 2) return;
                }
                if (add == 0) p = new Preset { Name = name, Mods = p.Mods.Concat(fresh.Select(m => m.Folder)).ToList() };
                int missing = st.LoadPresetInto(undo ? st.UndoTarget() : p);
                var errs = st.Apply(out done);
                if (!opt.Quiet && (errs.Count == 0 || done > 0)) try { st.SettleNew(name, fresh, add == 0); } catch (Exception ex) { errs.Add(L.F("組合存檔失敗：{0}", Store.Why(ex))); }
                msg = L.F(errs.Count == 0 ? "已切換成「{0}」：現在開啟 {1} 個模組（這次改了 {2} 個）。" : "沒有完全切換成「{0}」：現在開啟 {1} 個模組（這次改了 {2} 個）。", Store.NameOf(name), st.Mods.Count(m => m.OnDisk), done);
                int off = fresh.Count(m => !m.OnDisk);
                if (off > 0) msg += L.F("\n存好組合之後才加入的 {0} 個模組已經關掉。", off);
                if (missing > 0) msg += L.F("\n組合裡有 {0} 個模組不在 mods 資料夾，還沒訂閱或已經移除。", missing);
                int prob = st.Mods.Count(st.HasProblem);
                if (prob > 0) msg += L.F("\n注意：有 {0} 個模組的前置有問題，打開管理器看「前置有問題」。", prob);
                int rgon = st.Mods.Count(m => m.Want && st.LacksRgon(m));
                if (rgon > 0) msg += L.F("\n注意：有 {0} 個模組需要懺悔龍（REPENTOGON），但遊戲還沒安裝它。", rgon);
                if (errs.Count > 0) msg += L.F("\n有 {0} 個沒改成功：\n{1}", errs.Count, string.Join("\n", errs.Take(12)));
                if (st.GameRunning()) msg += L.T("\n\n遊戲正開著，要整個關掉再開才會生效。");
            }
            Show(opt, msg, MessageBoxIcon.Information);
        }
    }
}
