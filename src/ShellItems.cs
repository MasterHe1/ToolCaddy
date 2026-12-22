using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace ToolCaddy
{
    /// <summary>
    /// Windows 外壳虚拟项（「此电脑」「回收站」「控制面板」「开始菜单里的应用」）的解析。
    /// 与 Python 版 polar_tool.py 的 _shellidlist_items / _pidl_to_target / _shell_display_name 一一对应。
    ///
    /// ★ 为什么需要：这类项**没有文件系统路径**，拖进来时外壳给的是
    ///   「Shell IDList Array」（CFSTR_SHELLIDLIST，内部是 CIDA 结构）而不是 CF_HDROP，
    ///   剪贴板同理 → 只认 FileDrop / 纯文本的实现会一路"拖了没反应 / 粘不进来"
    ///   （用户报的「电脑默认程序拖动和复制都不进来」就是这个）。
    /// </summary>
    public static class ShellItems
    {
        /// <summary>Windows 拖放/剪贴板里装外壳项 IDList 的格式名（CFSTR_SHELLIDLIST）。</summary>
        public const string IdListFormat = "Shell IDList Array";

        // SIGDN_* —— SHGetNameFromIDList 的取值（见 shellapi.h）
        private const int SigdnNormalDisplay = 0x00000000;             // 本地化显示名（"此电脑"）
        private const int SigdnDesktopAbsoluteParsing = unchecked((int)0x80028000);  // 可再次解析的名字（"::{CLSID}"）
        private const int MaxIdl = 256;

        // ══ 从拖放 / 剪贴板数据对象里取外壳 IDList ═══════════════════════════════

        /// <summary>取数据对象里的外壳 IDList 原始字节（CIDA）；没有返回 null。</summary>
        public static byte[] RawIdList(object data)
        {
            System.Windows.IDataObject d = data as System.Windows.IDataObject;
            if (d == null) return null;
            object o = null;
            try { if (d.GetDataPresent(IdListFormat)) o = d.GetData(IdListFormat); }
            catch { }
            // ★ 拖放（资源管理器 → 本程序）里 GetDataPresent 对未知格式有时会答 false
            //   （WPF 在拖放路径上的格式判定与剪贴板不完全一致）→ 不能只信它，
            //   再**直接取一次**；两次都拿不到才认为没有。
            if (o == null) { try { o = d.GetData(IdListFormat); } catch { } }
            return ToBytes(o);
        }

        /// <summary>
        /// 外壳 IDList → 可直接存进配置的目标串列表（保序去重）。
        ///
        /// CIDA 结构（Win32，全部小端）：
        ///   DWORD cidl;              // 子项个数
        ///   UINT  aoffset[cidl + 1]; // aoffset[0] = 父文件夹 PIDL 偏移，
        ///                            // aoffset[i+1] = 第 i 个子项 PIDL 偏移
        ///   … 若干 PIDL（每个自带 2 字节结尾 0）
        /// </summary>
        public static List<string> FromData(object data)
        {
            List<string> result = new List<string>();
            byte[] raw = RawIdList(data);
            if (raw == null || raw.Length < 16) return result;
            int cidl;
            try { cidl = (int)BitConverter.ToUInt32(raw, 0); }
            catch { return result; }
            if (cidl <= 0 || cidl > MaxIdl) return result;
            int need = 4 + 4 * (cidl + 1);
            if (raw.Length < need) return result;

            int[] offs = new int[cidl + 1];
            for (int i = 0; i <= cidl; i++)
            {
                offs[i] = (int)BitConverter.ToUInt32(raw, 4 + i * 4);
                if (offs[i] < need || offs[i] >= raw.Length) return result;
            }

            // ⚠ 必须让字节块活着：PIDL 是裸指针，缓冲区被 GC 掉就是野指针。
            //   还要**多留 16 个零字节** —— 外壳解析最后一个 PIDL 时会多读两字节找终止符，
            //   读到分配区外属未定义行为（真机表现是解析不出）。
            IntPtr buf = Marshal.AllocHGlobal(raw.Length + 16);
            try
            {
                Marshal.Copy(raw, 0, buf, raw.Length);
                byte[] pad = new byte[16];
                Marshal.Copy(pad, 0, At(buf, raw.Length), pad.Length);

                IntPtr parent = At(buf, offs[0]);
                for (int i = 0; i < cidl; i++)
                {
                    string v = PidlToTarget(parent, At(buf, offs[i + 1]));
                    if (v.Length > 0 && !Contains(result, v)) result.Add(v);
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(buf); }
            return result;
        }

        /// <summary>一对（父 / 子）PIDL → 可存进配置的目标串；解析不出返回 ""。</summary>
        private static string PidlToTarget(IntPtr parent, IntPtr child)
        {
            IntPtr full = IntPtr.Zero;
            bool combined = false;
            try
            {
                if (parent != IntPtr.Zero)
                {
                    full = ILCombine(parent, child);
                    combined = full != IntPtr.Zero;
                }
                if (full == IntPtr.Zero) full = child;   // 父为空（桌面根）时直接用子 PIDL

                StringBuilder sb = new StringBuilder(32768);
                if (SHGetPathFromIDListW(full, sb) && sb.Length > 0) return sb.ToString();

                IntPtr namePtr = IntPtr.Zero;
                try
                {
                    if (SHGetNameFromIDList(full, SigdnDesktopAbsoluteParsing, out namePtr) == 0
                        && namePtr != IntPtr.Zero)
                    {
                        string v = Marshal.PtrToStringUni(namePtr);
                        if (!string.IsNullOrEmpty(v)) return v;   // "::{CLSID}" / "shell:AppsFolder\…"
                    }
                }
                finally { if (namePtr != IntPtr.Zero) CoTaskMemFree(namePtr); }
            }
            catch { }
            finally
            {
                if (combined && full != IntPtr.Zero) { try { ILFree(full); } catch { } }
            }
            return "";
        }

        // ══ 名字 ↔ PIDL ↔ 路径 / 显示名 ═══════════════════════════════════════

        /// <summary>「shell:ProgramFiles」这类名字 → 真实文件系统路径；解析不出（UWP 等）返回 ""。</summary>
        public static string ResolveToPath(string shellName)
        {
            IntPtr pidl = ParsePidl(shellName);
            if (pidl == IntPtr.Zero) return "";
            try
            {
                StringBuilder sb = new StringBuilder(32768);
                if (SHGetPathFromIDListW(pidl, sb) && sb.Length > 0) return sb.ToString();
            }
            catch { }
            finally { FreePidl(pidl); }
            return "";
        }

        /// <summary>「::{20D04FE0-…}」/「shell:AppsFolder\…」→ 系统本地化显示名（「此电脑」「计算器」）。</summary>
        public static string DisplayName(string shellName)
        {
            IntPtr pidl = ParsePidl(shellName);
            if (pidl == IntPtr.Zero) return "";
            IntPtr namePtr = IntPtr.Zero;
            try
            {
                if (SHGetNameFromIDList(pidl, SigdnNormalDisplay, out namePtr) == 0 && namePtr != IntPtr.Zero)
                {
                    string v = Marshal.PtrToStringUni(namePtr);
                    if (!string.IsNullOrEmpty(v)) return v;
                }
            }
            catch { }
            finally
            {
                if (namePtr != IntPtr.Zero) CoTaskMemFree(namePtr);
                FreePidl(pidl);
            }
            return "";
        }

        /// <summary>名字 → PIDL（**调用方负责 <see cref="FreePidl"/>**）。失败返回 IntPtr.Zero。</summary>
        public static IntPtr ParsePidl(string shellName)
        {
            string n = (shellName ?? "").Trim();
            if (n.Length == 0) return IntPtr.Zero;
            try
            {
                IntPtr pidl = IntPtr.Zero;
                uint attrs = 0;
                int hr = SHParseDisplayName(n, IntPtr.Zero, out pidl, 0, out attrs);
                if (hr != 0 || pidl == IntPtr.Zero) return IntPtr.Zero;
                return pidl;
            }
            catch { return IntPtr.Zero; }
        }

        public static void FreePidl(IntPtr pidl)
        {
            if (pidl != IntPtr.Zero) { try { CoTaskMemFree(pidl); } catch { } }
        }

        // ══ 小工具 ═══════════════════════════════════════════════════════════
        private static IntPtr At(IntPtr p, int off) { return new IntPtr(p.ToInt64() + off); }

        private static byte[] ToBytes(object o)
        {
            if (o == null) return null;
            byte[] b = o as byte[];
            if (b != null) return b;
            System.IO.MemoryStream ms = o as System.IO.MemoryStream;
            if (ms != null) return ms.ToArray();
            System.IO.Stream s = o as System.IO.Stream;
            if (s != null)
            {
                try
                {
                    System.IO.MemoryStream m = new System.IO.MemoryStream();
                    byte[] tmp = new byte[8192];
                    int n;
                    while ((n = s.Read(tmp, 0, tmp.Length)) > 0) m.Write(tmp, 0, n);
                    return m.ToArray();
                }
                catch { return null; }
            }
            return null;
        }

        private static bool Contains(List<string> list, string v)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], v, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ══ P/Invoke ════════════════════════════════════════════════════════
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(string pszName, IntPtr pbc,
            out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetPathFromIDListW")]
        private static extern bool SHGetPathFromIDListW(IntPtr pidl, StringBuilder pszPath);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHGetNameFromIDList(IntPtr pidl, int sigdnName, out IntPtr ppszName);

        [DllImport("shell32.dll")]
        private static extern IntPtr ILCombine(IntPtr pidl1, IntPtr pidl2);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr pv);
    }
}
