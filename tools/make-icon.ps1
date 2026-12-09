# diskLabel 图标生成器 —— 编译 tools\make-icon.cs 并生成 app.ico
#
# 用法：
#   pwsh -File .\tools\make-icon.ps1                  # 生成 app.ico + _design\icon-256.png
#   pwsh -File .\tools\make-icon.ps1 -Preview         # 另存 _design\icon_preview.png（各尺寸在深浅背景上的对照）
#   pwsh -File .\tools\make-icon.ps1 -Sizes 16,32,48  # 只出指定尺寸
#
# 设计：深蓝圆角底 + 白色盘贴（就是打印机打的那种光盘贴纸），盘贴上保留中心两圈
#       （内孔 ⌀ + 内圈 ⌀ —— 正是排版要躲开的那两个圈）和三行印上去的文字。

param(
    [switch]$Preview,
    [int[]]$Sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
)

$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "找不到 csc.exe: $csc" }

$appDir    = Split-Path -Parent $PSScriptRoot
$csPath    = Join-Path $PSScriptRoot 'make-icon.cs'
$icoPath   = Join-Path $appDir 'app.ico'
$designDir = Join-Path $appDir '_design'
$work      = Join-Path 'D:\tmp' ('make-icon-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $work -Force | Out-Null
$exe = Join-Path $work 'make-icon.exe'

& $csc /nologo /target:exe /optimize+ /utf8output "/out:$exe" $csPath `
    /r:System.Drawing.dll 2>&1 | Out-String | Write-Host
if (-not (Test-Path $exe)) { throw '图标生成器编译失败' }

$sizeArg = ($Sizes | Sort-Object) -join ','
$prevArg = if ($Preview) { '1' } else { '0' }
& $exe $icoPath $designDir $prevArg $sizeArg
if ($LASTEXITCODE -ne 0) { throw "图标生成失败，退出码 $LASTEXITCODE" }

$fi = Get-Item $icoPath
Write-Host ("{0}  {1:N0} 字节  {2}" -f $fi.Name, $fi.Length, $fi.LastWriteTime)
Write-Host ("预览图: {0}" -f (Join-Path $designDir 'icon-256.png'))
if ($Preview) { Write-Host ("对照图: {0}" -f (Join-Path $designDir 'icon_preview.png')) }

Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
