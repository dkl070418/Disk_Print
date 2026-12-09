# 打一个成品包：编译 → dist\diskLabel-v<版本>\ → zip
#
# 用法：
#   pwsh -File .\tools\make-release.ps1                # 默认版本 1.0
#   pwsh -File .\tools\make-release.ps1 -Version 1.1
#
# 包里只放运行需要的东西：exe（图标已内嵌）+ 快速上手.txt + README.md + 图标预览.png。
# 配置不打包：首次运行会自动生成，默认值就是当前这版（⌀120 圆、已折入扫描偏差、微调 0/0）。

param([string]$Version = '1.0')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$pwsh7 = 'H:\Software\PowerShell-7.6.7-win-x64\pwsh.exe'

# 1. 编译
& $pwsh7 -NoLogo -NoProfile -File (Join-Path $root 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$exe = Join-Path $root 'diskLabel.exe'
if (-not (Test-Path $exe)) { throw "没有编出 diskLabel.exe" }
$vi = (Get-Item $exe).VersionInfo
Write-Host ("exe 版本: {0} / {1}" -f $vi.FileVersion, $vi.ProductVersion)

# 2. 组包
$name = "diskLabel-v$Version"
$dist = Join-Path $root (Join-Path 'dist' $name)
if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory -Path $dist -Force | Out-Null

Copy-Item $exe $dist -Force
foreach ($doc in @('快速上手.txt', 'README.md')) {
    $src = Join-Path $root $doc
    if (Test-Path $src) { Copy-Item $src $dist -Force }
}
$icon = Join-Path $root '_design\icon-256.png'
if (Test-Path $icon) { Copy-Item $icon (Join-Path $dist '图标预览.png') -Force }

# 3. 打包 zip
$zip = Join-Path $root ("dist\$name.zip")
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path (Join-Path $dist '*') -DestinationPath $zip -CompressionLevel Optimal

Write-Host ""
Write-Host "成品目录: $dist"
Get-ChildItem $dist | ForEach-Object { "  {0,-16} {1,10:N0} 字节" -f $_.Name, $_.Length }
$fi = Get-Item $zip
Write-Host ("压缩包: {0}  {1:N0} 字节  {2}" -f $fi.FullName, $fi.Length, $fi.LastWriteTime)
