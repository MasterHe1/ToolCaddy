// ══════════════════════════════════════════════════════════════════════════
//  程序集版本信息（上线方案 P0-2.3）
//
//  ★ 单一版本源：窗口标题里的「v1.0.0」是从 AssemblyVersion 读出来的（MainWindow.AppVersion），
//    打包脚本 pack.ps1 也从 exe 的文件属性取版本号做文件名 —— 以后发版只需要改这一个文件，
//    exe 属性、标题、发行包名、自动更新比对全部一致。
//  · AssemblyVersion / AssemblyFileVersion 必须是 4 段（Major.Minor.Build.Revision）。
//  · 这里的 Company / Copyright / Description 会出现在 exe 的「属性 → 详细信息」里，
//    是发行版的署名依据 —— 授权条款的正文见 src\授权说明.txt（打包时放进发行包）。
// ══════════════════════════════════════════════════════════════════════════
using System.Reflection;

[assembly: AssemblyTitle("ToolCaddy 多按钮快捷启动面板")]
[assembly: AssemblyProduct("ToolCaddy")]
[assembly: AssemblyDescription("贴边停靠 / 全局热键 / 悬浮球的多按钮快捷启动面板（便携版，个人免费）")]
[assembly: AssemblyCompany("Master He")]
[assembly: AssemblyCopyright("Copyright © 2026 Master He. 个人免费使用，禁止商业性盈利；商用请联系 583196090@QQ.COM 取得书面授权。")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
