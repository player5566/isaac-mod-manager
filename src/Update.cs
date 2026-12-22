// 檢查管理器自己有沒有新版。只問 GitHub 最新的版本號，不會自動下載或替換檔案。

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace IsaacModManager
{
    public partial class MainForm
    {
        const string UpdateApi = "https://api.github.com/repos/player5566/isaac-mod-manager/releases/latest";
        const string UpdatePage = "https://github.com/player5566/isaac-mod-manager/releases/latest";

        static Version current = Assembly.GetExecutingAssembly().GetName().Version; // 測試時會換掉
        bool updateBusy;
        string newVersion; // 查到新版，等使用者有空再跳出來

        // "v3.2.0" → 3.2.0；看不懂就是 null
        static Version ParseVersion(string s)
        {
            var m = Regex.Match(s ?? "", @"^v?(\d{1,6})\.(\d{1,6})(?:\.(\d{1,6}))?$");
            return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0) : null;
        }

        static string Short(Version v) { return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build); }

        bool UpdateDue()
        {
            DateTime last;
            if (st.Settings.NoUpdateCheck) return false;
            if (!DateTime.TryParse(st.Settings.LastUpdateCheck, out last)) return true;
            double h = (DateTime.Now - last).TotalHours;
            return h >= 20 || h < 0; // 時鐘被調過也照查
        }

        // asked = 使用者自己按的，查不到或已經最新也要回答
        async Task CheckUpdate(bool asked)
        {
            if (updateBusy || !asked && (opt.Offline || !UpdateDue())) return;
            updateBusy = true;
            Version found = null;
            string error = null;
            try
            {
                if (asked) SetHint("正在檢查管理器有沒有新版…");
                var resp = await http.GetAsync(UpdateApi);
                resp.EnsureSuccessStatusCode();
                var o = new JavaScriptSerializer().DeserializeObject(await resp.Content.ReadAsStringAsync()) as Dictionary<string, object>;
                object tag = null;
                if (o != null) o.TryGetValue("tag_name", out tag);
                found = ParseVersion(tag as string);
                if (found == null) error = "GitHub 回傳的內容看不懂";
            }
            catch (TaskCanceledException) { error = "連線太久沒有回應"; }
            catch (Exception ex) { error = (ex.InnerException ?? ex).Message; }
            finally { updateBusy = false; }
            if (IsDisposed) return;
            if (error != null)
            {
                st.Log("net.log", "檢查新版：" + error);
                if (asked) { SetHint(""); Dlg.Tell(this, "這次沒辦法檢查新版：\n" + error + "\n\n晚點再試，或直接到下載頁看：\n" + UpdatePage); }
                return;
            }
            st.Settings.LastUpdateCheck = DateTime.Now.ToString("s");
            SafeSaveSettings();
            bool newer = found > ParseVersion(Short(current));
            if (asked)
            {
                SetHint("");
                if (newer) OfferUpdate(Short(found));
                else Dlg.Tell(this, "已經是最新版（" + Short(current) + "）。");
            }
            else if (newer && Short(found) != st.Settings.SkipVersion) newVersion = Short(found);
        }

        void OfferUpdate(string v)
        {
            newVersion = null;
            int a = Dlg.Choose(this, "管理器有新版 " + v + "，你現在用的是 " + Short(current) + "。\n\n更新方法：下載新的 ModManager.exe，關掉管理器，再蓋掉舊的那個。\n組合和設定都會留著。", "打開下載頁", "略過這一版", "以後再說");
            if (a == 1) { st.Settings.SkipVersion = v; SafeSaveSettings(); SetHint("不會再提醒 " + v + "，等更新的版本出來再說。"); }
            if (a != 0) return;
            try { StartProc(UpdatePage, ""); SetHint("已打開下載頁。下載後先關掉管理器，再蓋掉舊的 ModManager.exe。"); }
            catch (Exception ex) { SetHint("打不開網頁：" + ex.Message + "　網址：" + UpdatePage); }
        }
    }
}
