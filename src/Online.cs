// 連線 Steam：查前置模組、分類標籤、補抓縮圖。抓回來的內容一律當成不可信的資料。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace IsaacModManager
{
    public class RateLimitException : Exception { public RateLimitException() : base("429 Too Many Requests") { } }
    public class NoPageException : Exception { public NoPageException(string m) : base(m) { } }

    public partial class MainForm
    {
        static HttpClient http = CreateHttp();
        static int[] backoff = { 60, 120, 240, 300 }; // 被擋時每次等幾秒
        static int gap = 3000;                         // 兩次查詢之間隔多久（毫秒）
        bool checking, recheck, depsDirty;
        readonly HashSet<string> apiMissing = new HashSet<string>(); // Steam API 說沒有的 ID

        static HttpClient CreateHttp()
        {
            var c = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate });
            c.Timeout = TimeSpan.FromSeconds(25);
            c.MaxResponseContentBufferSize = 12 * 1024 * 1024;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) IsaacModManager/" + typeof(Store).Assembly.GetName().Version.ToString(3));
            return c;
        }

        void Net(string s)
        {
            if (IsDisposed) return;
            lblNet.Text = s ?? "";
            lblNet.Visible = s != null;
        }

        // only = null：只查還沒查過或太舊的
        async Task CheckOnline(List<Mod> only)
        {
            if (checking) { recheck = true; return; }
            checking = true;
            try
            {
                do
                {
                    recheck = false;
                    await CheckRound(only);
                    only = null;
                } while (recheck && !IsDisposed);
            }
            catch (Exception ex)
            {
                st.Log("net.log", L.F("檢查中斷：{0} {1}", ex.GetType().Name, ex.Message));
                Net(L.F("這次沒辦法檢查前置：{0}", ex.Message));
            }
            finally { checking = false; }
        }

        async Task CheckRound(List<Mod> only)
        {
            // 先查現在開著的，再查關著的
            var ids = (only ?? st.Mods.Where(st.NeedsCheck)).Where(m => m.WorkshopId != null).OrderByDescending(m => m.Want).Select(m => m.WorkshopId).Distinct().ToList();
            if (ids.Count == 0) { Net(null); return; }
            Net(L.T("正在向 Steam 讀取模組資料…"));
            try { await FetchDetails(ids); depsDirty = true; } catch (Exception ex) { st.Log("net.log", L.F("GetPublishedFileDetails：{0}", ex.Message)); }
            if (IsDisposed) return;
            await DownloadMissingThumbs();

            // 工作坊網頁查太快會被擋（429）。被擋就等一陣子換查下一個；連續被擋太多次就收工，下次開啟再接著查。
            // （舊版會一直死等同一個，實際發生過卡住一個多小時。）
            var queue = new Queue<string>(ids);
            var tries = new Dictionary<string, int>();
            int done = 0, fail = 0, blocks = 0, netFails = 0;
            string stop = null;
            while (queue.Count > 0 && stop == null)
            {
                if (IsDisposed) return;
                string id = queue.Dequeue();
                Net(L.F("正在檢查前置模組… {0}/{1}（可以照常使用）", done + fail + 1, ids.Count));
                List<ReqItem> reqs = null;
                Exception err = null;
                try { reqs = await FetchReqs(id); } catch (Exception ex) { err = ex; }
                if (IsDisposed) return;
                if (err != null) st.Log("net.log", L.F("{0}：{1} {2}", id, err.GetType().Name, err.Message));

                if (err == null)
                {
                    var e = GetEntry(id);
                    e.Reqs = reqs;
                    e.Checked = DateTime.Now.ToString("s");
                    e.Failed = null;
                    depsDirty = true;
                    blocks = netFails = 0;
                    if (++done % 5 == 0) SaveDepsNow();
                }
                else if (err is RateLimitException)
                {
                    queue.Enqueue(id);
                    if (blocks >= backoff.Length) { stop = L.F("Steam 暫時不給查，還剩 {0} 個前置沒檢查，下次開啟會自動接著查。", queue.Count); break; }
                    for (int sec = backoff[blocks++]; sec > 0; sec--)
                    {
                        Net(L.F("前置檢查 {0}/{1}：Steam 要求暫停，{2}:{3} 後自動繼續（可以照常使用）", done, ids.Count, sec / 60, (sec % 60).ToString("00")));
                        await Task.Delay(1000);
                        if (IsDisposed) return;
                    }
                    continue;
                }
                else if (err is NoPageException && apiMissing.Contains(id))
                {
                    // 自己編的 ID 或已下架：不是網路問題，過幾天再說。原本查到的前置資料留著。
                    GetEntry(id).Failed = DateTime.Now.ToString("s");
                    depsDirty = true;
                    fail++;
                }
                else
                {
                    int n;
                    tries.TryGetValue(id, out n);
                    tries[id] = n + 1;
                    if (n < 1) queue.Enqueue(id); else fail++;
                    if (++netFails >= 5) stop = L.T("連不上 Steam，剩下的前置下次開啟再查。");
                }
                await Task.Delay(gap);
            }
            SaveDepsNow();
            if (IsDisposed) return;
            Net(stop);
            if (stop == null && done > 0) SetHint(L.F("前置檢查完成（{0} 個）{1}。", done, fail > 0 ? L.F("，{0} 個查不到", fail) : ""));
        }

        void SaveDepsNow()
        {
            if (IsDisposed || !depsDirty) return;
            try { st.SaveDeps(); depsDirty = false; } catch { }
            Restyle();
        }

        DepEntry GetEntry(string id)
        {
            DepEntry e;
            if (!st.Deps.Items.TryGetValue(id, out e)) st.Deps.Items[id] = e = new DepEntry();
            return e;
        }

        async Task FetchDetails(List<string> ids)
        {
            for (int start = 0; start < ids.Count; start += 100)
            {
                var batch = ids.Skip(start).Take(100).ToList();
                var form = new Dictionary<string, string> { { "itemcount", batch.Count.ToString() } };
                for (int i = 0; i < batch.Count; i++) form["publishedfileids[" + i + "]"] = batch[i];
                var resp = await http.PostAsync("https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/", new FormUrlEncodedContent(form));
                resp.EnsureSuccessStatusCode();
                ReadDetails(await resp.Content.ReadAsStringAsync());
            }
        }

        void ReadDetails(string json)
        {
            var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
            var r = Get(root, "response") as Dictionary<string, object>;
            var list = Get(r, "publishedfiledetails") as object[];
            if (list == null) return;
            foreach (var d in list.OfType<Dictionary<string, object>>())
            {
                string id = Convert.ToString(Get(d, "publishedfileid"));
                if (!Regex.IsMatch(id, "^[0-9]+$")) continue;
                var e = GetEntry(id);
                if (Convert.ToString(Get(d, "result")) != "1") { apiMissing.Add(id); if (e.Tags == null) e.Tags = new List<string>(); continue; }
                apiMissing.Remove(id);
                e.Title = Convert.ToString(Get(d, "title"));
                e.PreviewUrl = Convert.ToString(Get(d, "preview_url"));
                var tags = Get(d, "tags") as object[];
                e.Tags = tags == null ? new List<string>() : tags.OfType<Dictionary<string, object>>().Select(t => Convert.ToString(Get(t, "tag"))).ToList();
            }
        }

        static object Get(Dictionary<string, object> d, string k)
        {
            object o;
            return d != null && d.TryGetValue(k, out o) ? o : null;
        }

        static readonly Regex reReq = new Regex(@"filedetails/\?id=([0-9]+)""[^>]*>\s*<div class=""requiredItem"">\s*([\s\S]*?)\s*</div>");

        static async Task<List<ReqItem>> FetchReqs(string id)
        {
            var resp = await http.GetAsync("https://steamcommunity.com/sharedfiles/filedetails/?id=" + id);
            int code = (int)resp.StatusCode;
            if (code == 429) throw new RateLimitException();
            if (code == 404 || code == 403 || code == 500) throw new NoPageException("HTTP " + code);
            resp.EnsureSuccessStatusCode();
            return ParseReqs(id, await resp.Content.ReadAsStringAsync());
        }

        static List<ReqItem> ParseReqs(string id, string html)
        {
            // 錯誤頁也可能回 200。不是真正的模組頁面就不能當成「沒有前置」記下來。
            if (html.IndexOf("workshopItemTitle", StringComparison.Ordinal) < 0) throw new NoPageException(L.T("不是模組頁面"));
            var list = new List<ReqItem>();
            int i = html.IndexOf("id=\"RequiredItems\"", StringComparison.Ordinal);
            if (i < 0) return list;
            int j = html.IndexOf("<!-- created by -->", i, StringComparison.Ordinal);
            if (j < 0) j = Math.Min(html.Length, i + 30000);
            foreach (Match m in reReq.Matches(html.Substring(i, j - i)))
            {
                string rid = m.Groups[1].Value;
                if (rid == id || list.Any(x => x.Id == rid)) continue;
                list.Add(new ReqItem { Id = rid, Title = WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, @"\s+", " ").Trim()) });
            }
            return list;
        }

        async Task DownloadMissingThumbs()
        {
            var changed = new List<Mod>();
            foreach (var m in st.Mods.Where(x => x.ThumbFile == null && x.WorkshopId != null).ToList())
            {
                var e = st.EntryOf(m);
                Uri u;
                if (e == null || !Uri.TryCreate(e.PreviewUrl, UriKind.Absolute, out u) || u.Scheme != "https") continue;
                try
                {
                    byte[] bytes = await http.GetByteArrayAsync(e.PreviewUrl + (u.Query != "" ? "&" : "?") + "imw=256&imh=256&ima=fit&impolicy=Letterbox&letterbox=false");
                    string dir = Path.Combine(st.CacheDir, "thumbs");
                    Directory.CreateDirectory(dir);
                    string file = Path.Combine(dir, m.WorkshopId + ".jpg");
                    File.WriteAllBytes(file, bytes);
                    m.ThumbFile = file;
                    changed.Add(m);
                }
                catch { }
                if (IsDisposed) return;
            }
            if (changed.Count > 0) { LoadIcons(changed); Restyle(); }
        }
    }
}
