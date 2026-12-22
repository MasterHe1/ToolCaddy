# pack.ps1 —— 编译 + 打包便携版 ZIP（含 SHA256 校验值与使用说明）
# 上线方案 P0-2.2 / 步骤 5：发行包里只放「干净默认配置」，显式剔除本机私人 toml 与 .bak。
#
# 产物：
#   dist\pack\ToolCaddy <版本>\  <-- 暂存目录（可手动翻看）
#   dist\ToolCaddy-<版本>-portable.zip
#   dist\SHA256.txt
#
# 用法：右键「使用 PowerShell 运行」，或  powershell -ExecutionPolicy Bypass -File pack.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition
$src  = Join-Path $root 'src'
$dist = Join-Path $root 'dist'

function Step([string]$t) { Write-Host ("`n=== {0} ===" -f $t) -ForegroundColor Cyan }

# ── 1) 先编译（复用 build.ps1）──────────────────────────────────────────────
Step '[1/6] 编译'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw ('build.ps1 失败，exit=' + $LASTEXITCODE) }

$exe = Join-Path $dist 'ToolCaddy.exe'
if (!(Test-Path $exe)) { throw "找不到编译产物：$exe" }

# ── 2) 从 exe 的文件属性取版本号（单一版本源，见 AssemblyInfo.cs）──────────
Step '[2/6] 读版本号'
$ver4 = (Get-Item $exe).VersionInfo.FileVersion       # 形如 5.9.16.0
if ([string]::IsNullOrWhiteSpace($ver4)) { throw 'exe 没有 FileVersion，请检查 src\AssemblyInfo.cs' }
$parts = $ver4.Split('.')
$ver = ($parts[0..2] -join '.')                        # 短版本 5.9.16（用于文件名/目录名）
Write-Host ("  文件版本 = {0}  ->  短版本 = {1}" -f $ver4, $ver)

# ── 3) 混淆（防反编译）───────────────────────────────────────────────────
# 用 ConfuserEx 对编译产物做重命名 / 常量加密 / 控制流混淆 / 反调试 / 反 ILDasm。
# · 找不到混淆器或没有工程文件就**优雅降级**：照常打包未混淆的 exe，只是提示一句。
# · 不启用 resources / compressor / anti tamper：前者会破坏内嵌资源名（程序用
#   GetManifestResourceStream("toolcaddy_icon.ico") 取图标），后两者容易触发杀软误报。
# · 混淆只能提高反编译门槛，不能真正阻止；发行包里仍带署名与授权说明。
Step '[3/6] 混淆（防反编译）'
$packExe = $exe                                       # 默认用未混淆的 exe
$crproj  = Join-Path $root 'toolcaddy.crproj'
$cli = $null
foreach ($cand in @($env:CONFUSEREX_CLI,
                    (Join-Path $root 'tools\ConfuserEx\Confuser.CLI.exe'))) {
    if ($cand -and (Test-Path $cand)) { $cli = $cand; break }
}
if (!$cli) {
    Write-Host '  ! 未找到 ConfuserEx（Confuser.CLI.exe）→ 本次打包使用未混淆的 exe。' -ForegroundColor Yellow
    Write-Host '    想启用混淆：设环境变量 CONFUSEREX_CLI，或把它放到 tools\ConfuserEx\' -ForegroundColor Yellow
} elseif (!(Test-Path $crproj)) {
    Write-Host ("  ! 未找到混淆工程文件：{0} → 本次打包使用未混淆的 exe。" -f $crproj) -ForegroundColor Yellow
} else {
    $obfDir = Join-Path $dist 'obf'
    if (Test-Path $obfDir) { Remove-Item $obfDir -Recurse -Force }
    Push-Location $root
    try {
        $log = & $cli -n 'toolcaddy.crproj' 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { Write-Host $log; throw ('混淆失败，exit=' + $LASTEXITCODE) }
    } finally { Pop-Location }
    $obfExe = Join-Path $obfDir 'ToolCaddy.exe'
    if (!(Test-Path $obfExe)) { throw "混淆没产出 exe：$obfExe" }
    $packExe = $obfExe
    Write-Host ("  混淆器     = {0}" -f $cli)
    Write-Host ("  → 混淆后   = {0}  ({1} KB，原 {2} KB)" -f `
        $packExe, [math]::Round((Get-Item $obfExe).Length / 1KB, 1), [math]::Round((Get-Item $exe).Length / 1KB, 1))
}

# ── 4) 暂存干净目录 ────────────────────────────────────────────────────────
Step '[4/6] 暂存发行目录'
$packRoot = Join-Path $dist 'pack'
$stage    = Join-Path $packRoot ('ToolCaddy ' + $ver)
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage | Out-Null

# ① 主程序（混淆可用时用混淆产物，见上面第 3 步）
Copy-Item $packExe (Join-Path $stage 'ToolCaddy.exe') -Force
Write-Host '  + ToolCaddy.exe'

# ② 干净默认配置：来自 src\default.toml，**绝不用 dist\ToolCaddy.toml**（那是本机私人配置）
$defToml = Join-Path $src 'default.toml'
if (!(Test-Path $defToml)) { throw "找不到默认配置模板：$defToml" }
Copy-Item $defToml (Join-Path $stage 'ToolCaddy.toml') -Force
Write-Host '  + ToolCaddy.toml   (来自 src\default.toml)'

# ③ 空图标缓存目录
New-Item -ItemType Directory -Path (Join-Path $stage 'icon_cache') | Out-Null
Write-Host '  + icon_cache\       (空目录)'

# ④ 使用说明
$readme = Join-Path $src 'portable_readme.txt'
if (!(Test-Path $readme)) { throw "找不到使用说明模板：$readme" }
Copy-Item $readme (Join-Path $stage '使用说明.txt') -Force
Write-Host '  + 使用说明.txt        (来自 src\portable_readme.txt)'

# ⑤ 授权说明（个人免费 / 禁止商业性盈利；发版必须带上署名与条款）
$lic = Join-Path $src '授权说明.txt'
if (!(Test-Path $lic)) { throw "找不到授权说明模板：$lic" }
Copy-Item $lic (Join-Path $stage '授权说明.txt') -Force
Write-Host '  + 授权说明.txt        (来自 src\授权说明.txt)'

# ── 5) 安全闸：发行包里的 toml 不许出现本机绝对路径 / 私人字段 ─────────────
Step '[5/6] 安全检查（私人路径 / 私人文件）'
$stageToml = Join-Path $stage 'ToolCaddy.toml'
# 匹配形如  path = 'E:\...  或  opener = 'C:\...   （盘符绝对路径）
$hits = Select-String -Path $stageToml -Pattern "(?m)^\s*(path|opener)\s*=\s*'[A-Za-z]:\\"
if ($hits) {
    Write-Host $hits
    throw '安全检查未通过：发行包的 ToolCaddy.toml 里含本机绝对路径，已中止打包。'
}
# 兜底：暂存目录里不得出现 .bak / 私人 json
$junk = Get-ChildItem $stage -Recurse -Force |
        Where-Object { $_.Name -like '*.bak' -or $_.Name -like '*.json' }
if ($junk) {
    $junk | ForEach-Object { Write-Host ('  ! ' + $_.FullName) }
    throw '安全检查未通过：暂存目录里出现了 .bak / json，已中止打包。'
}
Write-Host '  OK：无本机绝对路径、无 .bak、无私人 json'

# ── 6) 压缩 + SHA256 ───────────────────────────────────────────────────────
Step '[6/6] 压缩 + 校验值'
$zip = Join-Path $dist ('ToolCaddy-' + $ver + '-portable.zip')
if (Test-Path $zip) { Remove-Item $zip -Force }
# 压的是整个暂存目录 → 解压后自然多一层「ToolCaddy 5.9.16\」，不会散落一地文件
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$zipFi = Get-Item $zip
Write-Host ("  → {0}  ({1} KB)" -f $zipFi.FullName, [math]::Round($zipFi.Length / 1KB, 1))

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
$shaFile = Join-Path $dist 'SHA256.txt'
$line = '{0}  {1}' -f $hash, $zipFi.Name
Set-Content -Path $shaFile -Value $line -Encoding ASCII
Write-Host ("  → {0}" -f $shaFile)
Write-Host ("    {0}" -f $line)

Write-Host "`n打包完成。" -ForegroundColor Green
exit 0
