// 直接跟 Windows 打交道的小工具：別的程式放在哪裡、連結資料夾真正的位置、建立桌面捷徑

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IsaacModManager
{
    static class Proc
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder s, ref int n);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int kind, IntPtr buf, int size, out int need);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetFinalPathNameByHandle(SafeFileHandle h, StringBuilder s, uint n, uint flags);

        const int LimitedInfo = 0x1000; // 只要最低的權限，用系統管理員身分開的程式也查得到

        // 程式檔的位置。查不到是 null；剛好已經關掉的是空字串
        public static string PathOf(int pid)
        {
            IntPtr h = OpenProcess(LimitedInfo, false, pid);
            if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87 ? "" : null;
            try
            {
                var s = new StringBuilder(4096);
                int n = s.Capacity;
                return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        // 整行命令列；查不到就是 null
        public static string ArgsOf(int pid)
        {
            const int CommandLine = 60;
            IntPtr h = OpenProcess(LimitedInfo, false, pid), buf = IntPtr.Zero;
            if (h == IntPtr.Zero) return null;
            try
            {
                int need;
                NtQueryInformationProcess(h, CommandLine, IntPtr.Zero, 0, out need);
                if (need < IntPtr.Size * 2 || need > 200000) return null;
                buf = Marshal.AllocHGlobal(need);
                if (NtQueryInformationProcess(h, CommandLine, buf, need, out need) != 0) return null;
                // UNICODE_STRING：前兩個位元組是長度，對齊之後是文字的位置
                int len = Marshal.ReadInt16(buf) & 0xFFFF;
                IntPtr text = Marshal.ReadIntPtr(buf, IntPtr.Size);
                return text == IntPtr.Zero ? "" : Marshal.PtrToStringUni(text, len / 2);
            }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                CloseHandle(h);
            }
        }

        // 走過連結資料夾之後真正的位置；查不到就照原樣
        public static string RealPath(string p)
        {
            const uint ShareAll = 7, OpenExisting = 3, AllowFolder = 0x02000000;
            using (var h = CreateFile(p, 0, ShareAll, IntPtr.Zero, OpenExisting, AllowFolder, IntPtr.Zero))
            {
                if (h.IsInvalid) return p;
                var s = new StringBuilder(4096);
                uint n = GetFinalPathNameByHandle(h, s, (uint)s.Capacity, 0);
                if (n == 0 || n >= s.Capacity) return p;
                string r = s.ToString();
                return r.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + r.Substring(8) : r.StartsWith(@"\\?\") ? r.Substring(4) : r;
            }
        }
    }

    // 常見的 WScript.Shell 存不了系統語言以外的字（韓文、表情符號），所以直接用 Windows 的捷徑介面
    static class Shortcut
    {
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, IntPtr find, int flags);
            void GetIDList(out IntPtr p);
            void SetIDList(IntPtr p);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short k);
            void SetHotkey(short k);
            void GetShowCmd(out int c);
            void SetShowCmd(int c);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, out int i);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, int reserved);
            void Resolve(IntPtr h, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        public static void Create(string file, string target, string args, string workDir, string icon, string note)
        {
            var l = (IShellLinkW)new ShellLink();
            try
            {
                l.SetPath(target);
                l.SetArguments(args);
                l.SetWorkingDirectory(workDir);
                l.SetIconLocation(icon, 0);
                l.SetDescription(note);
                ((IPersistFile)l).Save(file, true);
            }
            finally { Marshal.ReleaseComObject(l); }
        }
    }
}
