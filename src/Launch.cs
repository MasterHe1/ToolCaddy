using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ToolCaddy
{
    /// <summary>复刻 Python 版 _launch_program 的启动语义（不阻塞界面）。</summary>
    public static class Launch
    {
        private static readonly Regex WebScheme = new Regex(@"^(https?|ftp|ftps|file|mailto):", RegexOptions.IgnoreCase);
        private static readonly Regex IPv4Host = new Regex(@"^\d{1,3}(\.\d{1,3}){3}(:\d+)?(/.*)?$");
        private static readonly Regex ShellItem = new Regex(@"^shell:", RegexOptions.IgnoreCase);
        private static readonly Regex ClsidItem = new Regex(@"^::\{[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\}");

        public static bool IsUrl(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return false;
            string low = s.ToLowerInvariant();
            if (low.StartsWith("mailto:") || low.StartsWith("file:")) return true;
            if (WebScheme.IsMatch(s)) return true;
            if (low.StartsWith("www.")) return true;
            return IPv4Host.IsMatch(s);
        }

        public static string AsUrl(string s)
        {
            s = (s ?? "").Trim();
            if (!IsUrl(s)) return "";
            if (WebScheme.IsMatch(s) || s.ToLowerInvariant().StartsWith("mailto:") || s.ToLowerInvariant().StartsWith("file:"))
                return s;
            return "http://" + s;
        }

        public static bool IsNetPath(string s)
        {
            s = s ?? "";
            return s.StartsWith("\\\\") || s.StartsWith("//");
        }

        public static bool IsShellItem(string s)
        {
            s = (s ?? "").Trim();
            return ShellItem.IsMatch(s) || ClsidItem.IsMatch(s);
        }

        /// <summary>启动目标；返回是否成功发出启动请求（供操作日志记录成功/失败）。</summary>
        public static bool Run(CustomButton b)
        {
            LastError = "";
            try { return RunInner(b); }
            catch (System.ComponentModel.Win32Exception we)
            {
                // 1223 = 用户在 UAC 弹窗上点了「否」，这不是程序出错，要说清楚
                LastError = we.NativeErrorCode == 1223 ? "已取消管理员授权（UAC）" : we.Message;
                return false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>最近一次启动失败的原因（供操作日志显示）。</summary>
        public static string LastError = "";

        /// <summary>
        /// 纯文件名（不含目录分隔符）—— 如 <c>notepad.exe</c>、<c>calc.exe</c>。
        /// ★ 这类目标由 Windows 按 PATH / App Paths 解析，**本地预检必须跳过**：
        ///   <c>File.Exists("notepad.exe")</c> 是相对「当前工作目录」查的 → 恒为 false，
        ///   旧实现会把按钮直接判成打不开（用户报「默认的按钮打不开」就是这个）。
        ///   交给 ShellExecute 去解析（它认 PATH）。
        /// </summary>
        public static bool IsBareName(string p)
        {
            p = (p ?? "").Trim().Trim('"');
            if (p.Length == 0) return false;
            return p.IndexOf('\\') < 0 && p.IndexOf('/') < 0;
        }

        /// <summary>
        /// 纯文件名 → 按 PATH（外加 System32 / SysWOW64 / Windows 目录兜底）找到真实文件。
        /// 只给「打开文件位置」这类需要真实路径的功能用；启动本身仍交给 ShellExecute 解析。
        /// </summary>
        public static string ResolveOnPath(string name)
        {
            if (!IsBareName(name)) return null;
            string s = name.Trim().Trim('"');
            List<string> dirs = new List<string>();
            string path = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(path))
            {
                string[] parts = path.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    string d = parts[i].Trim().Trim('"');
                    if (d.Length > 0) dirs.Add(d);
                }
            }
            string windir = Environment.GetEnvironmentVariable("windir");
            if (string.IsNullOrEmpty(windir)) windir = "C:\\Windows";
            dirs.Add(System.IO.Path.Combine(windir, "System32"));
            dirs.Add(System.IO.Path.Combine(windir, "SysWOW64"));
            dirs.Add(windir);
            for (int i = 0; i < dirs.Count; i++)
            {
                try
                {
                    string f = System.IO.Path.Combine(dirs[i], s);
                    if (System.IO.File.Exists(f)) return f;
                }
                catch { }
            }
            return null;
        }

        private static bool RunInner(CustomButton b)
        {
            string path = b.Path;
            string args = b.Args ?? "";
            string opener = (b.Opener ?? "").Trim();
            string openerArgs = (b.OpenerArgs ?? "").Trim();

            string url = AsUrl(path);
            if (url.Length > 0)
            {
                // ★ 用户报「已经指定了程序，还弹窗要我选择程序」：
                //   旧实现一遇到网址就 ShellOpen(url) 交给系统默认浏览器 —— 「指定程序」
                //   被整段忽略，所以哪怕在编辑框里填了 chrome.exe 也毫无作用；而 Windows
                //   又因为 http 没有确定的默认项，会弹出「选择一个应用以打开此 http 链接」
                //   （用户发的第二张截图就是这个）。
                //   现在：选了「指定程序打开」就用那个程序打开这个网址，参数 = 网址本身。
                if (opener.Length > 0)
                {
                    if (!IsNetPath(opener) && !IsBareName(opener) && !File.Exists(opener)) return false;
                    string ua = "";
                    if (openerArgs.Length > 0) ua += openerArgs + " ";
                    ua += Quote(url);
                    StartDetached(opener, ua.Trim(), null, b.Admin);
                    return true;
                }
                ShellOpen(url, null, args, b.Admin);
                return true;
            }
            if (string.IsNullOrEmpty(path)) return false;

            if (IsShellItem(path))
            {
                if (path.StartsWith("::", StringComparison.Ordinal))
                    StartDetached("explorer.exe", path, null, b.Admin);
                else
                    ShellOpen(path, null, args, b.Admin);
                return true;
            }

            bool net = IsNetPath(path);
            bool bare = IsBareName(path);
            if (!net && !bare && !File.Exists(path) && !Directory.Exists(path)) return false;
            if (opener.Length > 0 && !IsNetPath(opener) && !IsBareName(opener) && !File.Exists(opener)) return false;

            bool netDir = path.EndsWith("\\") || path.EndsWith("/");
            if (opener.Length == 0 && (net || Directory.Exists(path)))
            {
                // ★ 网络路径原先一律在这里提前 return —— 于是「共享盘上的 Excel 勾了只读」
                //   根本没走到只读逻辑，只是被普通打开（用户报「WPS 打开 excel 只读没生效」
                //   就是这个：他两个勾只读的按钮路径都是 \\win-ubfdua3chs8\共享文件\…）。
                //   现在：只有「目录」或「没勾只读/管理员」才提前 return，文件+只读继续往下走。
                if (netDir || (!b.ReadOnly && !b.Admin))
                {
                    ShellOpen(path, null, args, b.Admin);
                    return true;
                }
            }

            try
            {
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                bool exeExt = ext == ".exe" || ext == ".bat" || ext == ".cmd"
                              || ext == ".com" || ext == ".lnk" || ext == ".py" || ext == ".pyw";

                if (opener.Length > 0)
                {
                    // opener [opener_args] [只读开关] [args] 目标
                    string oa = "";
                    if (openerArgs.Length > 0) oa += openerArgs + " ";
                    string tgt = path;
                    if (b.ReadOnly)
                    {
                        tgt = ApplyReadOnly(path);                                 // 勾了「副本」：复制一份到 %TEMP% 再开副本
                        if (SupportsSlashR(opener)) oa += "/r ";                   // Excel 再补一道原生开关
                        args = StripLegacySlashR(args);
                    }
                    if (args.Length > 0) oa += args + " ";
                    oa += Quote(tgt);
                    StartDetached(opener, oa.Trim(), DirOf(path), b.Admin);
                }
                else if (exeExt)
                {
                    if ((ext == ".py" || ext == ".pyw") && args.Length == 0)
                    {
                        ShellOpen(path, null, args, b.Admin);   // 交给系统关联（真正的解释器）
                        return true;
                    }
                    StartDetached(path, args, DirOf(path), b.Admin);
                }
                else
                {
                    // ★ 副本 / 管理员改走「直接启动关联程序」，不再用 ShellOpen 传参数。
                    //   原因：文件关联基本都走 DDE（Office 的关联是 [open("%1")]），
                    //   ShellExecute 附加的参数会被 DDE 丢掉，所以 /r 根本到不了 Excel —— 
                    //   这就是「勾了只读还是能改」的根因；
                    //   而管理员动词 runas 作用在文档上同样不可靠（要看关联怎么写）。
                    //   做法：先问 shell「这个扩展名默认拿什么程序开」（AssocQueryString），
                    //   再直接启动那个程序本身。
                    if (b.ReadOnly || b.Admin)
                    {
                        string prog = AssocExe(ext);
                        string tgt = path;
                        if (b.ReadOnly)
                        {
                            tgt = ApplyReadOnly(path);                       // 勾了「副本」：先复制出只读副本
                            args = StripLegacySlashR(args);
                        }
                        if (prog.Length > 0)
                        {
                            string ags = "";
                            if (b.ReadOnly && SupportsSlashR(prog)) ags += "/r ";   // Excel 再补一道原生开关
                            if (args.Length > 0) ags += args + " ";
                            ags += Quote(tgt);
                            StartDetached(prog, ags.Trim(), DirOf(path), b.Admin);
                            return true;
                        }
                        // ★ 解析不到关联程序也不能退回打开原文件：勾了「副本」就把副本交给 shell。
                        ShellOpen(tgt, DirOf(tgt), args, b.Admin);
                        return true;
                    }
                    ShellOpen(path, DirOf(path), args, b.Admin);
                }
                return true;
            }
            catch
            {
                try { ShellOpen(path, null, args, b.Admin); return true; }
                catch { return false; }
            }
        }

        /// <summary>
        /// 只读落地：**只读副本** —— 复制一份到 <c>%TEMP%\ToolCaddy_RO\</c>，只给副本打只读属性再打开。
        /// ★ 原文件不动：不改一个字节、不改属性（用户明确要求「不去碰原文件所有东西」）。
        /// ★ 为什么这样能只读：Excel / WPS 打开"带只读属性的文件"都会进只读会话
        ///   （实测 WPS：带只读属性 → 无 <c>~$</c> 锁文件；不带 → 生成 <c>~$</c> 锁文件、可编辑）。
        /// 复制失败（磁盘满 / 无读权限）时返回原路径 → 退化成普通打开。
        /// </summary>
        private static string ApplyReadOnly(string path)
        {
            string c = ReadOnlyCopy(path);
            return c.Length > 0 ? c : path;
        }

        /// <summary>
        /// 清掉老配置里残留的 <c>/r</c>。
        /// ★ 旧版「启动参数」框里让人手填 <c>/r</c> 当只读——那套本来就没生效（关联走 DDE 会丢参数），
        ///   现在只读改走只读副本，这个残留参数对 WPS 之类不认 <c>/r</c> 的程序会被当成
        ///   "要打开的文件名"而弹错，所以勾了只读时把它去掉。
        /// </summary>
        private static string StripLegacySlashR(string args)
        {
            if (string.IsNullOrEmpty(args)) return args;
            string[] parts = args.Split(' ');
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Equals("/r", StringComparison.OrdinalIgnoreCase)) continue;
                if (parts[i].Length == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 只读副本（只读的唯一实现，绝不碰原文件）：复制到
        /// <c>%TEMP%\ToolCaddy_RO\&lt;原路径哈希&gt;\</c>，只给副本打只读属性再打开。
        /// 原文件一个字节、一个属性都不动；缺点是相对引用的链接会按副本位置解析。
        /// 同一原文件复用同一目录，每次启动前先清掉旧副本（正被占用删不掉时就直接用现有副本）。
        /// </summary>
        private static string ReadOnlyCopy(string path)
        {
            try
            {
                if (!File.Exists(path)) return "";
                string name = System.IO.Path.GetFileName(path);
                if (string.IsNullOrEmpty(name)) return "";
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                                                    "ToolCaddy_RO", Hash8(path));
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string dst = System.IO.Path.Combine(dir, name);
                if (File.Exists(dst))
                {
                    try { File.SetAttributes(dst, FileAttributes.Normal); } catch { }
                    try { File.Delete(dst); } catch { return dst; }
                }
                File.Copy(path, dst, true);
                File.SetAttributes(dst, FileAttributes.ReadOnly);
                return dst;
            }
            catch { return ""; }
        }

        /// <summary>
        /// 路径 → 稳定的 16 位十六进制（做临时副本目录名用）。
        /// ★ 不能用 <c>System.Security.Cryptography.MD5</c>：本机启用了 FIPS 策略，
        ///   <c>MD5.Create()</c> 会抛「not part of the Windows Platform FIPS validated
        ///   cryptographic algorithms」（与 IconCache 里手写 MD5 是同一个原因），
        ///   所以这里用纯托管的 FNV-1a 双通道，零依赖。
        /// </summary>
        private static string Hash8(string s)
        {
            string k = (s ?? "").ToLowerInvariant();
            uint h1 = 2166136261u, h2 = 2166136261u;
            for (int i = 0; i < k.Length; i++)
            {
                h1 = (h1 ^ k[i]) * 16777619u;
                h2 = (h2 ^ (uint)(k[i] + i)) * 16777619u;
            }
            return h1.ToString("x8") + h2.ToString("x8");
        }

        /// <summary>
        /// 只对真正认 <c>/r</c> 的程序加这个开关。
        /// ★ 实测：Excel（EXCEL.EXE）的 <c>/r</c> 是微软文档化的"只读打开"，标题栏会显示
        ///   [只读] 且不产生 <c>~$</c> 锁文件；WPS 的 wps.exe / et.exe / etapp.exe
        ///   **忽略一切命令行只读开关**，所以它们一律走只读副本，不能塞 /r 充数。
        /// </summary>
        private static bool SupportsSlashR(string prog)
        {
            if (string.IsNullOrEmpty(prog)) return false;
            string n = prog;
            try { n = System.IO.Path.GetFileName(prog); } catch { }
            n = (n ?? "").Trim().ToLowerInvariant();
            return n == "excel.exe";
        }

        /// <summary>
        /// 问 shell：这个扩展名默认用哪个程序打开 → 返回该程序的路径（拿不到返回空串）。
        /// 走 shlwapi 的 <c>AssocQueryString(ASSOCSTR_EXECUTABLE)</c>，不碰注册表细节。
        /// </summary>
        private static string AssocExe(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return "";
            try
            {
                uint n = 0;
                AssocQueryString(ASSOCF_NONE, ASSOCSTR_EXECUTABLE, ext, null, null, ref n);
                if (n == 0 || n > 4096) return "";
                StringBuilder sb = new StringBuilder((int)n + 2);
                if (AssocQueryString(ASSOCF_NONE, ASSOCSTR_EXECUTABLE, ext, null, sb, ref n) != 0) return "";
                return sb.ToString().Trim();
            }
            catch { return ""; }
        }

        private const int ASSOCF_NONE = 0;
        private const int ASSOCSTR_EXECUTABLE = 2;

        // ★ 不要加 ExactSpelling：shlwapi 只导出 AssocQueryStringA / AssocQueryStringW，
        //   让 CLR 按 CharSet.Unicode 自动补 "W" 才找得到入口点。
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int AssocQueryString(int flags, int str, string pszAssoc, string pszExtra,
                                                   StringBuilder pszOut, ref uint pcchOut);

        private static string DirOf(string path)
        {
            try { return System.IO.Path.GetDirectoryName(path); }
            catch { return null; }
        }

        private static string Quote(string s)
        {
            if (s == null) return "";
            if (s.IndexOf(' ') >= 0 && !(s.StartsWith("\"") && s.EndsWith("\"")))
                return "\"" + s + "\"";
            return s;
        }

        /// <summary>「管理员权限」勾选 → 用 runas 动词启动（会弹 UAC 确认框）。</summary>
        private static void ApplyAdmin(ProcessStartInfo psi, bool admin)
        {
            if (!admin) return;
            psi.UseShellExecute = true;   // runas 只对 ShellExecute 生效
            psi.Verb = "runas";
        }

        /// <summary>交给 Windows shell 关联打开（≈ os.startfile），不产生控制台。</summary>
        private static void ShellOpen(string file, string workdir, string args, bool admin)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = file;
            psi.UseShellExecute = true;
            if (!string.IsNullOrEmpty(args)) psi.Arguments = args;
            if (!string.IsNullOrEmpty(workdir)) psi.WorkingDirectory = workdir;
            ApplyAdmin(psi, admin);
            Process.Start(psi);
        }

        /// <summary>直接启动程序（不带控制台窗口）。</summary>
        private static void StartDetached(string file, string args, string workdir, bool admin)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = file;
            psi.Arguments = args ?? "";
            psi.UseShellExecute = true;
            if (!string.IsNullOrEmpty(workdir)) psi.WorkingDirectory = workdir;
            ApplyAdmin(psi, admin);
            Process.Start(psi);
        }
    }
}