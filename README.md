# ToolCaddy — Windows 桌面快捷启动器 / 快捷启动面板

ToolCaddy 是一个 **Windows 桌面快捷启动器（桌面启动面板）**：贴边停靠 · 全局热键 · 悬浮球 · 多分类图标网格，一个 exe 管起你常用的全部工具。用 C# + WPF 编写，便携免安装，适合把常用程序、各类工程软件与办公软件、文件夹和网址收进一个随手可呼出的快捷启动面板。

- 一句话：给 Windows 10 / 11 用的多按钮快捷启动器，按 `Ctrl+Shift+P` 随时呼出，点击即启动。
- English: ToolCaddy is a portable Windows 10/11 quick launcher (app launcher / desktop launcher / dock) written in C# + WPF — pin it to the screen edge, summon it with a hotkey, or click the floating ball.
- 技术栈：C# + WPF（.NET Framework 4.8，系统自带，免安装运行库）
- 当前版本：v1.0.1
- 作者：Master He
- 配置文件：`ToolCaddy.toml`（TOML 格式，和 exe 放同一目录）
- 运行平台：Windows 10 / Windows 11（x86，仅在这两个系统上实测）
- 适用关键词：Windows 快捷启动器 · 桌面启动面板 · 多按钮启动工具 · 桌面快捷启动 · 应用启动器 · 快捷方式管理器 · 便携绿色软件

> ⚠️ 本项目为**源码公开（source-available）**，不是 OSI 定义的开源软件。
> 授权条款为「个人免费、禁止商业性盈利」，详见 [`授权说明.txt`](授权说明.txt)。

## 功能特性

- **多按钮快捷启动面板**：按钮可指向 exe / bat / py / 任意文件 / 文件夹 / 网址 / 商店应用（`shell:AppsFolder\...`），点一下就启动。
- **多种添加方式**：管理界面添加、把文件或桌面图标直接拖进窗口、复制路径后 `Ctrl+V`。
- **分类与布局**：顶部标签栏切换分类；每个分类可独立选择图标网格（可调列数）或列表布局；支持手工摆放格子。
- **贴边停靠**：面板拖到屏幕边缘自动吸附，鼠标移开后自动隐藏成细条，碰到细条再弹出。
- **全局热键**：默认 `Ctrl+Shift+P` 在任意程序上方呼出 / 隐藏面板，可在设置中修改。
- **桌面悬浮球**：左键单击球在球所在位置弹出面板，可拖动、贴边缩小，超时自动收起；右键可关闭或调整。
- **系统托盘**：显示 / 隐藏、开关悬浮球、打开配置目录、开机自启、关于、退出；点关闭默认收进托盘。
- **网址图标自动获取**：网址按钮自动抓取 favicon 并缓存到 `icon_cache\`。
- **单按钮配色**：可为单个按钮设置渐变背景与文字颜色。
- **管理员启动 / 只读副本**：按钮可配置以管理员身份运行，或先复制到 `%TEMP%` 再以只读副本打开。
- **便携绿色**：不写注册表（仅「开机自启」会写 `HKCU\...\Run`），删掉文件夹即卸载。

## 下载

- 推荐到 **[Releases](https://github.com/MasterHe1/ToolCaddy/releases/latest)** 下载：`ToolCaddy-1.0.1-portable.zip`（附 `SHA256.txt`）
- 仓库 `dist/` 目录也保留了同一份便携版：
  - `dist/ToolCaddy-1.0.1-portable.zip` —— 解压后双击 `ToolCaddy.exe` 即可
  - `dist/SHA256.txt` —— 发行包 SHA-256 校验值

首次运行 SmartScreen 可能提示「Windows 已保护你的电脑」（未购买代码签名证书），点「更多信息 → 仍要运行」即可。

## 从源码编译

环境要求：Windows 10/11，系统自带 .NET Framework 4.8 的 `csc.exe`（无需安装 .NET SDK）。

```bat
:: 方式一：双击或在命令行运行
build.cmd

:: 方式二：直接调用脚本
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

产物输出到 `dist\ToolCaddy.exe`。

也可以安装 .NET SDK 后使用项目文件（`ToolCaddy.csproj`，面向 `net8.0-windows`、`x86`）：

```bat
dotnet build ToolCaddy.csproj
```

### 打包发行包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File pack.ps1
```

脚本会编译 →（可选）ConfuserEx 混淆 → 组装干净的 `ToolCaddy.toml`、使用说明与授权说明 → 安全校验（禁止夹带本机绝对路径）→ 生成 `dist\ToolCaddy-<版本>-portable.zip` 和 `SHA256.txt`。

混淆为可选步骤：把 `ConfuserEx` 的 `Confuser.CLI.exe` 放到 `tools\ConfuserEx\`，或用环境变量 `CONFUSEREX_CLI` 指向它；找不到时会自动跳过混淆，直接用未混淆的 exe 打包。

## 使用说明

详细的按键、快捷键、托盘、配置字段与常见问题见 [`src/portable_readme.txt`](src/portable_readme.txt)（打包时会被复制为发行包内的 `使用说明.txt`）。

快速上手：

1. 首次运行会在 exe 旁边生成 `ToolCaddy.toml`，内含记事本 / 计算器 / 画图 3 个示例按钮。
2. 点右上角「管理」→「添加按钮」增删改按钮，支持拖动排序。
3. 改配置文件前请先退出程序，否则程序退出时会覆盖你的修改。
4. 想恢复出厂设置：删除 `ToolCaddy.toml` 后重新启动。

### 配置文件示例

```toml
hotkey = 'ctrl+shift+p'
ball_enabled = true
ball_timeout = 3.0

[[custom_buttons]]
text = '记事本'
title = 'Windows 记事本'
path = 'notepad.exe'
category = '示例'
```

完整字段说明和默认模板见 [`src/default.toml`](src/default.toml)。

## 目录结构

```
├── src/                     C# 源码（18 个文件）与内置默认配置 / 说明模板
│   ├── MainWindow.cs        主窗口（面板、分类、布局）
│   ├── BallWindow.cs        桌面悬浮球
│   ├── SideDock.cs          贴边停靠
│   ├── Config.cs            配置读写与 TOML 解析
│   ├── IconCache.cs         图标提取与网址 favicon 缓存
│   ├── Launch.cs            启动目标程序 / 打开文件
│   ├── default.toml         出厂默认配置（编译时内嵌到 exe）
│   ├── portable_readme.txt  使用说明模板
│   └── 授权说明.txt          授权条款模板
├── dist/                    发行包（便携版 zip + SHA256；本机运行配置已忽略）
├── build.ps1 / build.cmd    用系统 csc.exe 编译
├── pack.ps1                 编译 + 混淆 + 打包发行包
├── ToolCaddy.csproj         .NET SDK 项目文件
├── toolcaddy.crproj         ConfuserEx 混淆工程（可选）
├── app.manifest             DPI 感知 / 权限 / 系统兼容清单
└── toolcaddy_icon.ico       程序图标
```

## 授权

详见 [`授权说明.txt`](授权说明.txt)（英文摘要：[`LICENSE`](LICENSE)）。摘要：

- ✅ 个人免费使用、复制到自己的多台电脑；
- ✅ 在不收费、不盈利的前提下转发完整原始发行包；
- ✅ 在办公电脑 / 公司内部作为日常效率工具使用；
- ❌ 禁止出售、出租、捆绑收费、付费下载等任何商业性盈利行为；
- ❌ 禁止删除或篡改作者署名、版本信息、关于窗口与授权说明；
- ❌ 禁止改名换图标后作为自己的作品发布。

商业使用请联系作者取得书面授权：583196090@QQ.COM

Copyright © 2026 Master He. All rights reserved.
