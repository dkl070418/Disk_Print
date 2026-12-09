# 编译 diskLabel（用系统自带 .NET Framework 4.8 的 csc.exe，无需安装 SDK）
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "找不到 csc.exe: $csc" }

Get-Process diskLabel -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300
$out  = Join-Path $root 'diskLabel.exe'
$srcs = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
if ($srcs.Count -eq 0) { throw 'src 目录下没有 .cs 文件' }

$refs = @(
  'System.dll',
  'System.Core.dll',
  'System.Drawing.dll',
  'System.Windows.Forms.dll',
  'System.Web.Extensions.dll',
  'System.IO.Compression.dll',
  'System.IO.Compression.FileSystem.dll'
) | ForEach-Object { '/r:' + $_ }

# 图标：/win32icon 让 exe 在资源管理器里带图标；/resource 让程序自己取到多尺寸 ico（标题栏/任务栏不糊）
$ico = Join-Path $root 'app.ico'
if (-not (Test-Path $ico)) {
  Write-Host "没有 app.ico，先跑 tools\make-icon.ps1 生成" -ForegroundColor Yellow
  & (Join-Path 'H:\Software\PowerShell-7.6.7-win-x64' 'pwsh.exe') -NoLogo -NoProfile -File (Join-Path $root 'tools\make-icon.ps1')
  if (-not (Test-Path $ico)) { throw 'app.ico 生成失败' }
}
$iconArgs = @("/win32icon:$ico", "/resource:$ico,diskLabel.ico")

Write-Host "编译 $($srcs.Count) 个源文件 -> $out"
& $csc /nologo /target:winexe /optimize+ /platform:anycpu /utf8output "/out:$out" $refs $iconArgs $srcs
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$fi = Get-Item $out
Write-Host ("编译成功: {0}  ({1:N0} 字节, {2})" -f $fi.Name, $fi.Length, $fi.LastWriteTime)

