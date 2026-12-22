# build.ps1 —— 用系统自带 .NET Framework 4.8.1 的 csc.exe 编译（本机无 .NET SDK）
# 解析 GAC 引用 → 编译 src\*.cs → 输出 dist\ToolCaddy.exe
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition
$src  = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
if (!(Test-Path $dist)) { New-Item -ItemType Directory -Path $dist | Out-Null }

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $csc)) { throw "csc.exe not found: $csc" }

function Find-Gac([string]$name) {
    $bases = @(
        'C:\Windows\Microsoft.NET\assembly\GAC_MSIL',
        'C:\Windows\Microsoft.NET\assembly\GAC_32',
        'C:\Windows\Microsoft.NET\assembly\GAC_64'
    )
    foreach ($b in $bases) {
        $dir = Join-Path $b $name
        if (Test-Path $dir) {
            $dll = Get-ChildItem -Path $dir -Recurse -Filter ("$name.dll") -ErrorAction SilentlyContinue |
                   Select-Object -First 1
            if ($dll) { return $dll.FullName }
        }
    }
    return $null
}

$names = @('System','System.Core','System.Xml','System.Drawing','System.Windows.Forms',
           'WindowsBase','PresentationCore','PresentationFramework','System.Xaml')

$cscArgs = @('/nologo','/noconfig','/target:winexe','/platform:x86','/optimize+')
$out = Join-Path $dist 'ToolCaddy.exe'
$cscArgs += ('/out:' + $out)

# 图标：① /win32icon 让 exe 文件本身（资源管理器 / 任务栏）带上图标；
#       ② /resource 把同一个 .ico 作为托管资源打进 exe，供 WPF 设 Window.Icon（标题栏）
$ico = Join-Path $root 'toolcaddy_icon.ico'
if (Test-Path $ico) {
    $cscArgs += ('/win32icon:' + $ico)
    $cscArgs += ('/resource:' + $ico + ',toolcaddy_icon.ico')
    Write-Host ("  icon {0}" -f $ico)
} else {
    Write-Host ("  WARN: toolcaddy_icon.ico not found -> exe will have no icon")
}

# 应用清单：PerMonitorV2 DPI 感知 + asInvoker（不要管理员）+ 支持的 OS（上线方案 P0-2.4）
$mf = Join-Path $root 'app.manifest'
if (Test-Path $mf) {
    $cscArgs += ('/win32manifest:' + $mf)
    Write-Host ("  manifest {0}" -f $mf)
} else {
    Write-Host ("  WARN: app.manifest not found -> 运行时按系统 DPI 虚拟化（高分屏会发虚）")
}

# 内置默认配置：首次运行释放到 exe 同目录（上线方案 P0-2.1）
# 资源逻辑名固定为 default.toml，Config.DefaultToml() 按这个名字取。
$defToml = Join-Path $src 'default.toml'
if (Test-Path $defToml) {
    $cscArgs += ('/resource:' + $defToml + ',default.toml')
    Write-Host ("  default config {0}" -f $defToml)
} else {
    Write-Host ("  WARN: src\default.toml not found -> 首次运行会得到空配置")
}

foreach ($n in $names) {
    $p = Find-Gac $n
    if (-not $p) { throw "GAC assembly not found: $n" }
    Write-Host ("  ref {0,-24} {1}" -f $n, $p)
    $cscArgs += ('/r:' + $p)
}

$srcFiles = Get-ChildItem -Path $src -Filter '*.cs' | Sort-Object Name
if ($srcFiles.Count -eq 0) { throw "no source files in $src" }
foreach ($f in $srcFiles) { $cscArgs += $f.FullName }

Write-Host ("Compiling {0} source file(s) -> {1}" -f $srcFiles.Count, $out)
& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw ("compile failed, csc exit code = " + $LASTEXITCODE) }

$fi = Get-Item $out
Write-Host ("OK: {0}" -f $out)
Write-Host ("Size: {0} bytes" -f $fi.Length)
exit 0