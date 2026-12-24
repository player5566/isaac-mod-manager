// 介面語言：程式裡寫的是繁體中文原文，其他語言查對照表（lang-*.txt，編譯時包進 ModManager.exe）

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace IsaacModManager
{
    public static class L
    {
        public static readonly string[] Codes = { "zh-TW", "zh-CN", "en" };
        public static readonly string[] Names = { "繁體中文", "简体中文", "English" };

        static string code = "zh-TW";
        static Dictionary<string, string> map = new Dictionary<string, string>();

        public static string Code { get { return code; } }
        public static bool En { get { return code == "en"; } }
        public static bool Cn { get { return code == "zh-CN"; } }
        public static string FontName { get { return En ? "Segoe UI" : Cn ? "Microsoft YaHei UI" : "Microsoft JhengHei UI"; } }

        public static bool Known(string c) { return c != null && Codes.Contains(c); }

        public static void Set(string c)
        {
            if (!Known(c)) c = "zh-TW";
            map = c == "zh-TW" ? new Dictionary<string, string>() : Read("lang-" + c + ".txt");
            code = c;
        }

        // Windows 用哪種語言就先選哪種
        public static string FromSystem()
        {
            string n = CultureInfo.CurrentUICulture.Name;
            if (!n.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "en";
            return Regex.IsMatch(n, "Hant|TW|HK|MO", RegexOptions.IgnoreCase) ? "zh-TW" : "zh-CN";
        }

        public static string Resource(string name)
        {
            using (var s = typeof(L).Assembly.GetManifestResourceStream(name))
                return s == null ? "" : new StreamReader(s, Encoding.UTF8).ReadToEnd();
        }

        // 兩行一組：原文、譯文。換行寫成 \n；空行和 # 開頭的不算
        static Dictionary<string, string> Read(string name)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            string key = null;
            foreach (var raw in Resource(name).Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (key == null && (line == "" || line[0] == '#')) continue;
                line = line.Replace("\\n", "\n");
                if (key == null) { key = line; continue; }
                d[key] = line;
                key = null;
            }
            return d;
        }

        public static string T(string s)
        {
            string v;
            return map.TryGetValue(s, out v) ? v : s;
        }

        // 譯文可以寫 {0|mod|mods}：第 0 個值是 1 時用前面的，不然用後面的
        public static string F(string s, params object[] a)
        {
            string f = Regex.Replace(T(s), @"\{(\d)\|([^|{}]*)\|([^|{}]*)\}", m => Convert.ToString(a[int.Parse(m.Groups[1].Value)]) == "1" ? m.Groups[2].Value : m.Groups[3].Value);
            return string.Format(f, a);
        }

        // 同一句話的每種語言（檔名、資料夾名稱可能是換語言之前取的）
        public static List<string> All(string s)
        {
            var l = new List<string> { T(s), s };
            foreach (var c in Codes.Skip(1)) { string v; if (Read("lang-" + c + ".txt").TryGetValue(s, out v)) l.Add(v); }
            return l.Distinct().ToList();
        }

        // ---------- 模組作者寫的文字 ----------

        // 是不是使用者看得懂的語言
        public static bool Mine(string s) { return s != null && (En ? !Guide.HasHan(s) && s.Any(c => c < 128 && char.IsLetter(c)) : Guide.HasHan(s)); }

        // 換成使用者選的那種中文
        public static string Script(string s) { return En ? s : Cn ? ToSimplified(s) : Guide.ToTraditional(s); }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LCMapStringW")]
        static extern int LCMapString(int locale, uint flags, string src, int srcLen, StringBuilder dst, int dstLen);

        // 台灣的說法 → 大陸的說法（長的先換）
        static readonly string[] words =
        {
            "主控台", "控制台", "滑鼠", "鼠标", "選單", "菜单", "預設", "默认", "機率", "概率", "螢幕", "屏幕", "相容", "兼容", "存檔", "存档", "載入", "加载", "音訊", "音频", "字元", "字符", "資訊", "信息",
            "手把", "手柄", "影片", "视频", "效能", "性能", "可互動", "可交互", "日誌", "日志", "座標", "坐标", "圖示", "图标", "介面", "界面", "搜尋", "搜索", "指標", "指针", "欄位", "字段", "游標", "光标",
            "搖桿", "摇杆", "書籤", "书签", "設定", "设置", "模組", "模组", "資料夾", "文件夹", "視窗", "窗口", "程式碼", "代码", "程式", "程序", "訊息", "消息", "撿", "捡", "頭目", "Boss", "支援", "支持", "解析度", "分辨率",
            "全螢幕", "全屏", "開啟", "开启", "儲存", "保存", "數值", "数值", "品質", "品质", "除錯", "调试", "重新開始", "重新开始", "懺悔龍", "忏悔龙", "裡", "里",
            "捷徑", "快捷方式", "自訂", "自定义", "檔案", "文件", "網路", "网络", "連線", "连接", "十字鍵", "方向键", "數字鍵", "小键盘", "空白鍵", "空格键", "滑桿", "滑块",
            // 系統的轉換漏掉的字
            "後", "后", "乾", "干", "於", "于"
        };

        public static string ToSimplified(string s)
        {
            if (!Guide.HasHan(s)) return s;
            for (int i = 0; i < words.Length; i += 2) s = s.Replace(words[i], words[i + 1]);
            try
            {
                var sb = new StringBuilder(s.Length + 1);
                int n = LCMapString(0x0804, 0x02000000, s, s.Length, sb, s.Length);
                return n > 0 ? sb.ToString(0, Math.Min(n, sb.Length)) : s;
            }
            catch { return s; }
        }
    }
}
