using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ToolCaddy
{
    /// <summary>图标提取 + 按路径缓存（同步、在 UI 线程调用；结果冻结后复用）。</summary>
    public static class IconCache
    {
        private static readonly object Gate = new object();

        static IconCache()
        {
            // 抓 favicon 用：老 .NET Framework 默认可能只协商 TLS1.0，很多站点直接拒。
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // Tls12
            }
            catch { }
        }
        private static readonly Dictionary<string, ImageSource> Cache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        /// <summary>取目标路径的图标；取不到返回 null（调用方按“无图标”处理）。</summary>
        public static ImageSource Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (Gate)
            {
                ImageSource hit;
                if (Cache.TryGetValue(path, out hit)) return hit;
            }
            ImageSource src = null;
            try { src = Extract(path); }
            catch { src = null; }
            lock (Gate) { if (src != null) Cache[path] = src; }
            return src;
        }

        /// <summary>清空进程内图标缓存（更换 / 恢复图标源后必须调用才会重新解析）。</summary>
        public static void Clear()
        {
            lock (Gate) { Cache.Clear(); _folderTried = false; _folderIcon = null; }
        }

        /// <summary>
        /// 按用户指定的图标源解析图标：图片文件直接当图；exe/dll/ico 取内嵌图标；
        /// 都不行再回退到按目标路径的常规解析。缓存键加了前缀避免与路径缓存串味。
        /// </summary>
        public static ImageSource GetOverride(string iconPath)
        {
            if (string.IsNullOrEmpty(iconPath)) return null;
            string key = "\u0001" + iconPath;
            lock (Gate) { ImageSource hit; if (Cache.TryGetValue(key, out hit)) return hit; }
            ImageSource src = null;
            try
            {
                string ext = SafeExt(iconPath).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp"
                    || ext == ".gif" || ext == ".webp" || ext == ".ico")
                {
                    src = LoadImageFile(iconPath);
                }
                if (src == null && (ext == ".exe" || ext == ".dll" || ext == ".ico"))
                {
                    try
                    {
                        using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(iconPath))
                        {
                            if (ic != null) src = FromIcon(ic);
                        }
                    }
                    catch { }
                }
                if (src == null) src = Extract(iconPath);
            }
            catch { src = null; }
            lock (Gate) { if (src != null) Cache[key] = src; }
            return src;
        }

        public static ImageSource Extract(string path)
        {
            // 网址 → 读 Python 版磁盘上的 favicon 缓存（不联网）；没有就返回 null（不画空洞）
            if (Launch.IsUrl(path)) return UrlFavicon(path);

            // ★ 外壳虚拟项（此电脑 / 回收站 / 控制面板 / 开始菜单应用）：
            //   它没有文件系统路径，下面按路径查图标的分支全会失败 → 必须走 PIDL 那条链。
            //   与 Python 版 core/icons.py 的 _shell_item_icon 同款（用户报「拖进来的
            //   此电脑没图标」就是这里）。
            if (Launch.IsShellItem(path)) return ShellItemIcon(path);

            string target = path;
            bool isLnk = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
            if (isLnk)
            {
                string resolved = ResolveLnk(path);
                if (!string.IsNullOrEmpty(resolved)) target = resolved;
            }

            bool net = Launch.IsNetPath(path) || Launch.IsNetPath(target);

            // 网络路径：绝不触网 —— 判定「文件夹 / 文件」后按属性取图标
            // ★ 复刻 Python core/icons.py L6249-6279：UNC 不能做 isdir/isfile（不可达共享会卡十几秒），
            //   用「末尾有没有扩展名」启发式先给图标：没扩展名 → 文件夹图标（用户报「共享的文件夹没图标」
            //   正是因为旧实现一律按 FILE_ATTRIBUTE_NORMAL 取了通用白纸图标）；
            //   有扩展名 → 按扩展名取系统关联图标（SHGFI_USEFILEATTRIBUTES，一个网络包都不发）。
            if (net)
            {
                if (path.EndsWith("\\") || path.EndsWith("/")) return FolderIcon();
                bool isFile = LastSegment(target).IndexOf('.') >= 0;
                if (!isFile)
                {
                    ImageSource f = FolderIcon();
                    if (f != null) return f;
                }
                else
                {
                    ImageSource n = ShellIconByAttr(target, FILE_ATTRIBUTE_NORMAL);
                    if (n != null) return n;
                }
            }

            string ext = SafeExt(target).ToLowerInvariant();
            if (ext == ".exe" || ext == ".dll" || ext == ".ico")
            {
                // ★ 直接从文件资源里抽**大图**（PrivateExtractIcons 256/48…）——
                //   只用 ExtractAssociatedIcon 拿到的是 32px，按钮按 50px 显示时被硬放大
                //   → 用户报「Py 版图标很清晰、新版不清晰」。与 Python 版 _exe_icon_direct 同款。
                ImageSource hi = HighResFileIcon(target);
                if (hi != null) return hi;
                try
                {
                    using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(target))
                    {
                        if (ic != null) return FromIcon(ic);
                    }
                }
                catch { }
            }

            // 普通文件 / 文件夹：先要系统图像列表里的「超大 / JUMBO」图标（256px，清晰），
            // 拿不到再退回 SHGetFileInfo 的 32px LARGEICON。
            ImageSource jumbo = ShellJumboIcon(path, 0, false);
            if (jumbo != null) return jumbo;
            try
            {
                SHFILEINFO fi = new SHFILEINFO();
                IntPtr res = SHGetFileInfo(path, 0, ref fi, (uint)Marshal.SizeOf(fi),
                                           SHGFI_ICON | SHGFI_LARGEICON);
                if (res != IntPtr.Zero && fi.hIcon != IntPtr.Zero)
                {
                    try { return FromHIcon(fi.hIcon); }
                    finally { DestroyIcon(fi.hIcon); }
                }
            }
            catch { }

            // 兜底：关联图标
            if (ext == ".exe" || ext == ".dll" || ext == ".ico")
            {
                try
                {
                    using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(path))
                    {
                        if (ic != null) return FromIcon(ic);
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>按“扩展名 / 目录标志”取系统关联图标，不访问目标本身。</summary>
        private static ImageSource ShellIconByAttr(string path, uint attrs)
        {
            // 先要 256px 的大图（网络共享路径也能拿到各自后缀的真实图标，且零网络访问）
            ImageSource jumbo = ShellJumboIcon(path, attrs, true);
            if (jumbo != null) return jumbo;
            try
            {
                SHFILEINFO fi = new SHFILEINFO();
                IntPtr res = SHGetFileInfo(path, attrs, ref fi, (uint)Marshal.SizeOf(fi),
                                           SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES);
                if (res != IntPtr.Zero && fi.hIcon != IntPtr.Zero)
                {
                    try { return FromHIcon(fi.hIcon); }
                    finally { DestroyIcon(fi.hIcon); }
                }
            }
            catch { }
            return null;
        }

        private static ImageSource ShellIconByAttr(string path)
        {
            uint attrs = (path.EndsWith("\\") || path.EndsWith("/"))
                ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
            return ShellIconByAttr(path, attrs);
        }

        /// <summary>路径末尾的名字（纯字符串，末尾是分隔符 → ""）。等价 Python file_name_of。</summary>
        private static string LastSegment(string p)
        {
            string s = (p ?? "").Trim().Replace('/', '\\');
            if (s.Length == 0 || s.EndsWith("\\")) return "";
            int i = s.LastIndexOf('\\');
            return i >= 0 ? s.Substring(i + 1) : s;
        }

        private static ImageSource _folderIcon;
        private static bool _folderTried;

        /// <summary>
        /// 通用「文件夹」图标（**纯本地**，零网络访问）。等价 Python icons.generic_folder_icon：
        /// 拿本机一定存在的目录去问系统要当前主题的文件夹图标；本机都取不到时再用
        /// SHGFI_USEFILEATTRIBUTES + FILE_ATTRIBUTE_DIRECTORY 让外壳按「目录」给图标。
        /// </summary>
        private static ImageSource FolderIcon()
        {
            if (_folderTried) return _folderIcon;
            _folderTried = true;
            string[] cands = new string[] {
                Environment.GetEnvironmentVariable("SystemRoot"),
                Environment.GetEnvironmentVariable("windir"),
                "C:\\"
            };
            for (int i = 0; i < cands.Length; i++)
            {
                string c = cands[i];
                if (string.IsNullOrEmpty(c)) continue;
                try
                {
                    if (!System.IO.Directory.Exists(c)) continue;
                    SHFILEINFO fi = new SHFILEINFO();
                    IntPtr res = SHGetFileInfo(c, 0, ref fi, (uint)Marshal.SizeOf(fi),
                                               SHGFI_ICON | SHGFI_LARGEICON);
                    if (res != IntPtr.Zero && fi.hIcon != IntPtr.Zero)
                    {
                        try { _folderIcon = FromHIcon(fi.hIcon); }
                        finally { DestroyIcon(fi.hIcon); }
                        if (_folderIcon != null) return _folderIcon;
                    }
                }
                catch { }
            }
            _folderIcon = ShellIconByAttr("_folder_", FILE_ATTRIBUTE_DIRECTORY);
            return _folderIcon;
        }

        private static string SafeExt(string p)
        {
            try { return Path.GetExtension(p) ?? ""; }
            catch { return ""; }
        }

        // ══ 高清图标：PrivateExtractIcons / 系统图像列表 JUMBO ═══════════════════
        //
        // 【为什么】只用 SHGetFileInfo(SHGFI_LARGEICON) / ExtractAssociatedIcon 拿到的是
        //   32×32，按钮按 icon_size=50 显示时被硬放大 → 用户报「Py 版图标很清晰，新版不清晰」。
        //   Python 版走 priv_extract(256) + 系统图像列表 JUMBO(256)，所以清晰。

        /// <summary>直接从文件资源抽**最大可用**图标（256 → 48 → 32）。失败返回 null。</summary>
        private static ImageSource HighResFileIcon(string file)
        {
            int[] sizes = new int[] { 256, 48, 32 };
            for (int i = 0; i < sizes.Length; i++)
            {
                try
                {
                    IntPtr[] h = new IntPtr[1];
                    IntPtr[] id = new IntPtr[1];
                    uint n = PrivateExtractIcons(file, 0, sizes[i], sizes[i], h, id, 1, 0);
                    if (n == 0 || h[0] == IntPtr.Zero) continue;
                    try
                    {
                        ImageSource s = FromHIcon(h[0]);
                        if (s != null) return s;
                    }
                    finally { DestroyIcon(h[0]); }
                }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// 要系统图像列表里的「超大图标」（SHIL_JUMBO 256 → SHIL_EXTRALARGE 48）。
        /// 先问 SHGetFileInfo 要图标下标（SHGFI_SYSICONINDEX），再按 IImageList::GetIcon 取图。
        /// 失败返回 null（调用方退回 SHGetFileInfo 的 32px LARGEICON）。
        /// </summary>
        private static ImageSource ShellJumboIcon(string path, uint attrs, bool useFileAttrs)
        {
            try
            {
                SHFILEINFO fi = new SHFILEINFO();
                uint flags = SHGFI_SYSICONINDEX;
                if (useFileAttrs) flags |= SHGFI_USEFILEATTRIBUTES;
                IntPtr res = SHGetFileInfo(path, attrs, ref fi, (uint)Marshal.SizeOf(fi), flags);
                if (res == IntPtr.Zero || fi.iIcon < 0) return null;

                int[] order = new int[] { SHIL_JUMBO, SHIL_EXTRALARGE };
                for (int k = 0; k < order.Length; k++)
                {
                    IImageListNative il = null;
                    try
                    {
                        Guid iid = IID_IImageList;
                        if (SHGetImageList(order[k], ref iid, out il) != 0 || il == null) continue;
                        IntPtr h;
                        if (il.GetIcon(fi.iIcon, ILD_TRANSPARENT, out h) != 0 || h == IntPtr.Zero) continue;
                        try { return FromHIcon(h); }
                        finally { DestroyIcon(h); }
                    }
                    catch { }
                    finally { if (il != null) { try { Marshal.ReleaseComObject(il); } catch { } } }
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 外壳虚拟项（「::{CLSID}」/「shell:AppsFolder\…」）的图标 —— 资源管理器同款系统图标。
        /// 链路：SHParseDisplayName → SHGetFileInfoW(SHGFI_PIDL|SHGFI_SYSICONINDEX) → iIcon
        ///       → SHGetImageList(JUMBO/EXTRALARGE) → IImageList::GetIcon。
        /// 取不到返回 null（调用方按“无图标”处理）。
        /// </summary>
        private static ImageSource ShellItemIcon(string shellName)
        {
            IntPtr pidl = ShellItems.ParsePidl(shellName);
            if (pidl == IntPtr.Zero) return null;
            try
            {
                SHFILEINFO fi = new SHFILEINFO();
                IntPtr res = SHGetFileInfoPidl(pidl, 0, ref fi, (uint)Marshal.SizeOf(fi),
                                               SHGFI_PIDL | SHGFI_SYSICONINDEX);
                if (res == IntPtr.Zero || fi.iIcon < 0) return null;

                int[] order = new int[] { SHIL_JUMBO, SHIL_EXTRALARGE };
                for (int k = 0; k < order.Length; k++)
                {
                    IImageListNative il = null;
                    try
                    {
                        Guid iid = IID_IImageList;
                        if (SHGetImageList(order[k], ref iid, out il) != 0 || il == null) continue;
                        IntPtr h;
                        if (il.GetIcon(fi.iIcon, ILD_TRANSPARENT, out h) != 0 || h == IntPtr.Zero) continue;
                        try
                        {
                            ImageSource s = FromHIcon(h);
                            if (s != null) return s;
                        }
                        finally { DestroyIcon(h); }
                    }
                    catch { }
                    finally { if (il != null) { try { Marshal.ReleaseComObject(il); } catch { } } }
                }
            }
            catch { }
            finally { ShellItems.FreePidl(pidl); }
            return null;
        }

        private static ImageSource FromIcon(System.Drawing.Icon ic)
        {
            return FromHIcon(ic.Handle);
        }

        private static ImageSource FromHIcon(IntPtr hIcon)
        {
            BitmapSource bs = Imaging.CreateBitmapSourceFromHIcon(
                hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bs.Freeze();
            return bs;
        }

        private static string ResolveLnk(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return null;
                object sh = Activator.CreateInstance(t);
                if (sh == null) return null;
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                if (sc == null) return null;
                object tp = sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null);
                string s = tp as string;
                if (!string.IsNullOrEmpty(s)) return s;
            }
            catch { }
            return null;
        }

        // ── 网址 favicon：读 Python 版写在磁盘上的缓存，不联网 ────────────────
        private static string _configDir;

        /// <summary>启动时告知 TOML 所在目录，用于定位同级的 icon_cache。</summary>
        public static void SetConfigDir(string dir) { _configDir = dir; }

        private static string CacheDir()
        {
            // ① 解析出来的 TOML 同级目录下的 icon_cache（不存在就建：配置已迁到原生版
            //    程序目录，抓取的新 favicon 要落到这里，不能丢）
            if (!string.IsNullOrEmpty(_configDir))
            {
                try
                {
                    string p = Path.Combine(_configDir, "icon_cache");
                    if (!Directory.Exists(p)) Directory.CreateDirectory(p);
                    return p;
                }
                catch { }
            }
            // ② %APPDATA%\PC-DMIS ToolCaddy\icon_cache
            try
            {
                string p = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "PC-DMIS ToolCaddy", "icon_cache");
                if (!Directory.Exists(p)) Directory.CreateDirectory(p);
                return p;
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 网址 → 缓存文件名前缀：md5(netloc.lower() + path) 的小写十六进制前 24 位
        /// （与 Python 版 urlsplit 语义一致：netloc 含端口/用户信息，path 不含 ?query 与 #fragment）。
        /// </summary>
        public static string UrlCacheKey(string url)
        {
            string s = Launch.AsUrl(url);
            if (string.IsNullOrEmpty(s)) s = (url ?? "").Trim();
            string netloc = "", path = "";
            int i = s.IndexOf("://", StringComparison.Ordinal);
            if (i >= 0)
            {
                string rest = s.Substring(i + 3);
                int slash = rest.IndexOf('/');
                int frag = rest.IndexOf('#');
                int query = rest.IndexOf('?');
                int hostEnd = rest.Length;
                if (slash >= 0 && slash < hostEnd) hostEnd = slash;
                if (frag >= 0 && frag < hostEnd) hostEnd = frag;
                if (query >= 0 && query < hostEnd) hostEnd = query;
                netloc = rest.Substring(0, hostEnd);
                if (slash >= 0)
                {
                    int pathEnd = rest.Length;
                    if (frag >= 0 && frag > slash && frag < pathEnd) pathEnd = frag;
                    if (query >= 0 && query > slash && query < pathEnd) pathEnd = query;
                    path = rest.Substring(slash, pathEnd - slash);
                }
            }
            else
            {
                netloc = s;
            }
            string hex = Md5Hex(netloc.ToLowerInvariant() + path);
            return hex.Length >= 24 ? hex.Substring(0, 24) : hex;
        }

        /// <summary>
        /// 删掉某个目标路径对应的**磁盘**图标缓存（目前只有网址 favicon：<c>icon_cache\&lt;key&gt;.png|.ico</c>）。
        /// 供「删除此按钮」时顺手清理，避免 icon_cache 里堆一堆用不到的图标。返回删掉的文件数。
        /// </summary>
        public static int DropCached(string path)
        {
            int n = 0;
            try
            {
                if (string.IsNullOrEmpty(path) || !Launch.IsUrl(path)) return 0;
                string dir = CacheDir();
                if (string.IsNullOrEmpty(dir)) return 0;
                string key = UrlCacheKey(path);
                if (key.Length < 8) return 0;
                foreach (string f in Directory.GetFiles(dir, key + "*"))
                {
                    try { File.Delete(f); n++; } catch { }
                }
                if (n > 0)
                {
                    // 进程内缓存也一并丢掉：同一个会话里再建同名按钮会重新解析（否则喂的还是旧图）
                    lock (Gate)
                    {
                        List<string> keys = new List<string>();
                        foreach (KeyValuePair<string, ImageSource> kv in Cache)
                        {
                            string k = kv.Key.StartsWith("\u0001") ? kv.Key.Substring(1) : kv.Key;
                            if (string.Equals(k, path, StringComparison.OrdinalIgnoreCase)) keys.Add(kv.Key);
                        }
                        for (int i = 0; i < keys.Count; i++) Cache.Remove(keys[i]);
                    }
                }
            }
            catch { }
            return n;
        }

        private static ImageSource UrlFavicon(string url)
        {
            string dir = CacheDir();
            if (string.IsNullOrEmpty(dir)) return null;
            string key = UrlCacheKey(url);
            if (key.Length < 8) return null;
            try
            {
                string[] files = Directory.GetFiles(dir, key + "*");
                for (int i = 0; i < files.Length; i++)
                {
                    ImageSource img = LoadImageFile(files[i]);
                    if (img != null) return img;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// ★ 网址 favicon **异步抓取**（新按钮还没有缓存时用）。后台线程按
        /// Python 版三级策略（HTML &lt;link&gt; → /favicon.ico → Google S2）下载并
        /// 落盘到 icon_cache；完成后把磁盘上的新图片冻结成 ImageSource，
        /// 用 <paramref name="sync"/> 回调回主线程。调用的返回 ImageSource（可能是
        /// 稍后才会非 null 的占位）。失败静默（调用方维持原文字色块）。
        /// </summary>
        public static void FetchUrlFaviconAsync(string url, Action<ImageSource> sync)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(CacheDir())) return;
            Thread t = new Thread(delegate() { FetchUrlFaviconWorker(url, sync); });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>
        /// **阻塞**抓取网址 favicon 并落缓存（必须在后台线程调用）。返回是否成功抓到。
        /// 供「添加按钮」对话框的「抓取」用 —— 与 Python 版 fetch_url_meta 一样一次拿标题+图标。
        /// </summary>
        public static bool FetchUrlFaviconBlocking(string url)
        {
            try
            {
                if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(CacheDir())) return false;
                string fp = DownloadFavicon(url);
                if (string.IsNullOrEmpty(fp)) return false;
                return LoadImageFile(fp) != null;
            }
            catch { return false; }
        }

        private static void FetchUrlFaviconWorker(string url, Action<ImageSource> sync)
        {
            try
            {
                string fp = DownloadFavicon(url);
                if (string.IsNullOrEmpty(fp)) return;
                ImageSource img = LoadImageFile(fp);   // 冻结
                if (img != null && sync != null)
                    sync(img);
            }
            catch { }
        }

        private static string DownloadFavicon(string url)
        {
            string dir = CacheDir();
            string baseUrl = url.Trim();
            if (!baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "";

            byte[] page = null;
            try
            {
                using (WebClient wc = NewWebClient())
                    page = wc.DownloadData(baseUrl);
            }
            catch { }

            // 候选图标地址，按命中概率从高到低逐个试（与「网址图标地址获取」那套思路一致）：
            // ① 网页 HTML 里的 <link rel=…icon>（已补全成绝对地址）
            // ② 网页所在目录下的 favicon.ico（如 /sky-scopic/favicon.ico）
            // ③ 站点根的 /favicon.ico
            // ④ https://icon.horse/icon/<域名> —— 第三方兜底（与 Google S2 同性质，
            //    实测国内可直连；Google 那条经常连不上，所以放最后白白浪费一次超时）
            List<string> cands = new List<string>();
            if (page != null && page.Length > 0)
            {
                string html = "";
                try { html = Encoding.UTF8.GetString(page); } catch { }
                AddUnique(cands, ExtractIconUrl(html, baseUrl));
            }
            AddUnique(cands, JoinUrl(baseUrl, "favicon.ico"));
            AddUnique(cands, JoinUrl(baseUrl, "/favicon.ico"));
            string host = HostOf(baseUrl);
            if (host.Length > 0)
            {
                AddUnique(cands, "https://icon.horse/icon/" + host);
                AddUnique(cands, "https://www.google.com/s2/favicons?domain=" + host + "&sz=64");
            }

            string key = UrlCacheKey(baseUrl);
            for (int i = 0; i < cands.Count; i++)
            {
                Uri u = MakeUri(cands[i]);
                if (u == null) continue;
                string fp = TryDownloadIcon(u, dir, key);
                if (fp.Length > 0) return fp;
            }
            return "";
        }

        private static void AddUnique(List<string> list, string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(s);
        }

        /// <summary>相对地址 → 绝对地址（URL 语义与 Python 的 urljoin 一致）。</summary>
        private static string JoinUrl(string baseUrl, string rel)
        {
            try { return new Uri(new Uri(baseUrl), rel).ToString(); }
            catch { return ""; }
        }

        /// <summary>取主机名（含端口）：去掉 scheme / 路径 / query / fragment。</summary>
        private static string HostOf(string url)
        {
            try
            {
                int s = url.IndexOf("://", StringComparison.Ordinal);
                string rest = s >= 0 ? url.Substring(s + 3) : url;
                int cut = rest.Length;
                int slash = rest.IndexOf('/');
                int query = rest.IndexOf('?');
                int frag = rest.IndexOf('#');
                if (slash >= 0 && slash < cut) cut = slash;
                if (query >= 0 && query < cut) cut = query;
                if (frag >= 0 && frag < cut) cut = frag;
                return rest.Substring(0, cut);
            }
            catch { return ""; }
        }

        private static Uri MakeUri(string s)
        {
            try
            {
                string t = (s ?? "").Trim();
                if (t.Length == 0) return null;
                if (t.StartsWith("//")) t = "http:" + t;
                if (!t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    && !t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
                return new Uri(t);
            }
            catch { return null; }
        }

        private static string TryDownloadIcon(Uri uri, string dir, string key)
        {
            try
            {
                byte[] data;
                using (WebClient wc = NewWebClient())
                    data = wc.DownloadData(uri);
                if (data == null || data.Length < 16) return "";
                // ★ 按**魔数**判类型，不能只看 PNG：很多站点把 PNG/JPG/GIF 当 image/x-icon 发，
                //   一律存 .ico 会让 IconBitmapDecoder 解码失败 → 表现为「抓不到图标」。
                //   ICO 魔数 = 00 00 01 00；其余一律按 PNG 存（BitmapImage 读图片格式最宽容）。
                bool ico = data.Length > 4 && data[0] == 0 && data[1] == 0 && data[2] == 1 && data[3] == 0;
                string ext = ico ? ".ico" : ".png";
                string fp = Path.Combine(dir, key + ext);
                File.WriteAllBytes(fp, data);
                // 验证真能渲染（渲染不了就删，顺延下一候选）
                ImageSource img = LoadImageFile(fp);
                if (img == null) { try { File.Delete(fp); } catch { } return ""; }
                return fp;
            }
            catch { return ""; }
        }

        private static WebClient NewWebClient()
        {
            WebClient wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] =
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36";
            wc.Encoding = Encoding.UTF8;
            return wc;
        }

        private static string ExtractIconUrl(string html, string baseUrl)
        {
            // <link rel="icon"/"shortcut icon"/... href="...""> —— 第一个命中的
            int idx = 0;
            while (true)
            {
                idx = html.IndexOf("<link", idx, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return "";
                int end = html.IndexOf('>', idx);
                if (end < 0) return "";
                string tag = html.Substring(idx, end - idx + 1);
                idx = end + 1;
                if (tag.IndexOf("icon", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string href = "";
                int h = tag.IndexOf(" href", StringComparison.OrdinalIgnoreCase);
                if (h >= 0)
                {
                    int q = tag.IndexOf('=', h);
                    if (q >= 0)
                    {
                        char qc = tag[q + 1] == '"' ? '"' : (tag[q + 1] == '\'' ? '\'' : ' ');
                        int s = qc == ' ' ? q + 1 : q + 2;
                        int e = qc == ' ' ? tag.Length : tag.IndexOf(qc, s);
                        if (e > s) href = tag.Substring(s, e - s);
                    }
                }
                if (href.Length == 0) continue;
                // 补全相对地址
                // "//cdn.example.com/f.ico" → 按页面自身协议补 scheme（https 页面的图标极可能只允许 https）
                if (href.StartsWith("//"))
                    return (baseUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https:" : "http:") + href;
                if (!href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !href.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    try { return new Uri(new Uri(baseUrl), href).ToString(); }
                    catch { return href; }
                }
                return href;
            }
        }

        /// <summary>.ico 走 IconBitmapDecoder（BitmapImage 读 ico 不稳），.png 走 BitmapImage。</summary>
        private static ImageSource LoadImageFile(string file)
        {
            string ext = SafeExt(file).ToLowerInvariant();
            try
            {
                if (ext == ".ico")
                {
                    using (FileStream fs = File.OpenRead(file))
                    {
                        IconBitmapDecoder dec = new IconBitmapDecoder(
                            fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                        if (dec.Frames.Count == 0) return null;
                        BitmapSource bs = dec.Frames[0];
                        if (bs.CanFreeze) bs.Freeze();
                        return bs;
                    }
                }
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.None;
                bi.UriSource = new Uri(file, UriKind.Absolute);
                bi.EndInit();
                if (bi.CanFreeze) bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        // ── 纯托管 MD5（RFC 1321）────────────────────────────────────────────
        // 本机启用了 FIPS 策略，.NET 的 MD5.Create()/MD5CryptoServiceProvider 会直接抛
        // “not part of the Windows Platform FIPS validated cryptographic algorithms”，
        // 所以这里手写一份不调用任何系统加密 API 的实现。
        private static readonly uint[] Md5K = new uint[]
        {
            0xd76aa478, 0xe8c7b756, 0x242070db, 0xc1bdceee,
            0xf57c0faf, 0x4787c62a, 0xa8304613, 0xfd469501,
            0x698098d8, 0x8b44f7af, 0xffff5bb1, 0x895cd7be,
            0x6b901122, 0xfd987193, 0xa679438e, 0x49b40821,
            0xf61e2562, 0xc040b340, 0x265e5a51, 0xe9b6c7aa,
            0xd62f105d, 0x02441453, 0xd8a1e681, 0xe7d3fbc8,
            0x21e1cde6, 0xc33707d6, 0xf4d50d87, 0x455a14ed,
            0xa9e3e905, 0xfcefa3f8, 0x676f02d9, 0x8d2a4c8a,
            0xfffa3942, 0x8771f681, 0x6d9d6122, 0xfde5380c,
            0xa4beea44, 0x4bdecfa9, 0xf6bb4b60, 0xbebfbc70,
            0x289b7ec6, 0xeaa127fa, 0xd4ef3085, 0x04881d05,
            0xd9d4d039, 0xe6db99e5, 0x1fa27cf8, 0xc4ac5665,
            0xf4292244, 0x432aff97, 0xab9423a7, 0xfc93a039,
            0x655b59c3, 0x8f0ccc92, 0xffeff47d, 0x85845dd1,
            0x6fa87e4f, 0xfe2ce6e0, 0xa3014314, 0x4e0811a1,
            0xf7537e82, 0xbd3af235, 0x2ad7d2bb, 0xeb86d391
        };

        private static readonly int[] Md5S = new int[]
        {
            7,12,17,22, 7,12,17,22, 7,12,17,22, 7,12,17,22,
            5, 9,14,20, 5, 9,14,20, 5, 9,14,20, 5, 9,14,20,
            4,11,16,23, 4,11,16,23, 4,11,16,23, 4,11,16,23,
            6,10,15,21, 6,10,15,21, 6,10,15,21, 6,10,15,21
        };

        /// <summary>字符串（UTF-8）→ 32 位小写十六进制 MD5。</summary>
        public static string Md5Hex(string text)
        {
            byte[] digest = Md5(Encoding.UTF8.GetBytes(text ?? ""));
            StringBuilder sb = new StringBuilder(32);
            for (int i = 0; i < digest.Length; i++) sb.Append(digest[i].ToString("x2"));
            return sb.ToString();
        }

        private static byte[] Md5(byte[] msg)
        {
            int origLen = msg.Length;
            int newLen = origLen + 1;
            while (newLen % 64 != 56) newLen++;
            newLen += 8;
            byte[] buf = new byte[newLen];
            Array.Copy(msg, 0, buf, 0, origLen);
            buf[origLen] = 0x80;
            ulong bits = (ulong)origLen * 8UL;
            for (int i = 0; i < 8; i++) buf[newLen - 8 + i] = (byte)((bits >> (8 * i)) & 0xFF);

            uint a0 = 0x67452301, b0 = 0xefcdab89, c0 = 0x98badcfe, d0 = 0x10325476;
            uint[] m = new uint[16];

            for (int off = 0; off < newLen; off += 64)
            {
                for (int i = 0; i < 16; i++)
                {
                    int j = off + i * 4;
                    m[i] = (uint)(buf[j] | (buf[j + 1] << 8) | (buf[j + 2] << 16) | (buf[j + 3] << 24));
                }
                uint a = a0, b = b0, c = c0, d = d0;
                for (int i = 0; i < 64; i++)
                {
                    uint f;
                    int g;
                    if (i < 16) { f = (b & c) | (~b & d); g = i; }
                    else if (i < 32) { f = (d & b) | (~d & c); g = (5 * i + 1) % 16; }
                    else if (i < 48) { f = b ^ c ^ d; g = (3 * i + 5) % 16; }
                    else { f = c ^ (b | ~d); g = (7 * i) % 16; }
                    uint old = d;
                    d = c;
                    c = b;
                    f = f + a + Md5K[i] + m[g];
                    b = b + Rotl(f, Md5S[i]);
                    a = old;
                }
                a0 += a; b0 += b; c0 += c; d0 += d;
            }

            byte[] outb = new byte[16];
            WriteLE(outb, 0, a0);
            WriteLE(outb, 4, b0);
            WriteLE(outb, 8, c0);
            WriteLE(outb, 12, d0);
            return outb;
        }

        private static uint Rotl(uint x, int n) { return (x << n) | (x >> (32 - n)); }

        private static void WriteLE(byte[] dst, int off, uint v)
        {
            dst[off] = (byte)(v & 0xFF);
            dst[off + 1] = (byte)((v >> 8) & 0xFF);
            dst[off + 2] = (byte)((v >> 16) & 0xFF);
            dst[off + 3] = (byte)((v >> 24) & 0xFF);
        }

        private const uint SHGFI_ICON = 0x00000100;
        private const uint SHGFI_LARGEICON = 0x00000000;
        private const uint SHGFI_PIDL = 0x00000008;          // 第一个参数当 PIDL 用（外壳虚拟项）
        private const uint SHGFI_USEFILEATTRIBUTES = 0x00000010;
        private const uint SHGFI_SYSICONINDEX = 0x00004000;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

        private const int SHIL_EXTRALARGE = 0x2;   // 48×48
        private const int SHIL_JUMBO = 0x4;        // 256×256
        private const int ILD_TRANSPARENT = 0x00000001;

        private static readonly Guid IID_IImageList = new Guid("46eb5926-582e-4017-9fdf-e8998daa0950");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
            ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        /// <summary>SHGetFileInfoW 的 PIDL 版（配合 SHGFI_PIDL）—— 只给外壳虚拟项取图标用。</summary>
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
        private static extern IntPtr SHGetFileInfoPidl(IntPtr pidl, uint dwFileAttributes,
            ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        /// <summary>直接从文件资源抽指定尺寸图标。返回抽到的图标个数。
        /// ⚠ 导出名是 **user32.dll** 的 `PrivateExtractIconsW`（不是 shell32.dll 的
        ///   `PrivateExtractIcons`）——写成后者会抛 EntryPointNotFoundException，
        ///   被 catch 吞掉后静默回退 32px，用户看到的就是「图标一直不清晰」。
        ///   （Python 版 core/icons.py 也是从 user32 取的 `PrivateExtractIconsW`。）</summary>
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "PrivateExtractIconsW")]
        private static extern uint PrivateExtractIcons(
            string lpszFile, int nIconIndex, int cxIcon, int cyIcon,
            [Out] IntPtr[] phicon, [Out] IntPtr[] piconid, uint nIcons, uint flags);

        /// <summary>按图库类型取系统共享图像列表（SHIL_JUMBO / SHIL_EXTRALARGE）。</summary>
        [DllImport("shell32.dll", PreserveSig = true)]
        private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageListNative ppv);

        /// <summary>
        /// IImageList 的**精简**声明：只真正调用 GetIcon，但前面的方法必须按 vtable
        /// 顺序**占位声明**（commctrl.h：IImageList 继承 IUnknown，槽位如下）
        ///   0 QI 1 AddRef 2 Release | 3 Add 4 ReplaceIcon 5 SetOverlayImage
        ///   6 Replace 7 AddMasked 8 Draw 9 Remove | **10 GetIcon**
        /// 之前只写了 GetIcon 一个方法 → 它落在第 3 槽（Add）上，调用必然失败
        /// → JUMBO 大图永远取不到、静默回退 32px（这就是「图标不清晰」的另一半原因）。
        /// ⚠ 槽位写错会把进程打飞，这里只声明不调用，实际只用 GetIcon。
        /// </summary>
        [ComImport]
        [Guid("46eb5926-582e-4017-9fdf-e8998daa0950")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IImageListNative
        {
            [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, out int pi);
            [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, out int pi);
            [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
            [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
            [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, out int pi);
            [PreserveSig] int Draw(IntPtr pimldp, IntPtr hdc, int x, int y);
            [PreserveSig] int Remove(int i);
            [PreserveSig] int GetIcon(int i, int flags, out IntPtr phicon);
        }
    }
}