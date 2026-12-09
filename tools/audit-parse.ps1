# 光盘贴纸打印器 diskLabel —— 全量目录核对（不是随机抽样）
#
# 用法：
#   pwsh -File .\tools\audit-parse.ps1                     # 核对 3.完结项目 下全部四个分类
#   pwsh -File .\tools\audit-parse.ps1 -Category '#房建类项目'
#   pwsh -File .\tools\audit-parse.ps1 -Only '*一品尊府*','*花畔里*'
#   pwsh -File .\tools\audit-parse.ps1 -Structure            # 只看目录结构盘点
#
# 做法：把磁盘上的真实结构当成标准答案（号段目录名 = 号段，子目录名 = 项目名），
#       与 diskLabel.exe --parse-all --json 的结果逐项比对：
#       建设单位 / 项目名集合 / 号段集合 / 卷组数。
# 结果写入 tools\audit-parse-result.txt，退出码：全部通过 0，有 FAIL 1。

param(
    [string]$Root = '\\smx-3\扫描&汇总\3.完结项目',
    [string[]]$Category = @('#房建类项目', '#工业类项目', '#市政类项目'),
    [string[]]$Only = @(),
    [switch]$Structure,
    [switch]$NoResultFile
)

$ErrorActionPreference = 'Stop'
$appDir  = Split-Path -Parent $PSScriptRoot
$exe     = Join-Path $appDir 'diskLabel.exe'
$tmp     = Join-Path 'D:\tmp' ('audit-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$resultF = Join-Path $appDir 'tools\audit-parse-result.txt'
New-Item -ItemType Directory -Path $tmp -Force | Out-Null

$bomRe = [regex]'^\s*(\d{6,})\s*[-－—~]\s*(\d{6,})\s*$'

# -File 传数组时会被拼成一个字符串，这里兼容「逗号分隔」写法
$patterns = @()
foreach ($o in $Only) {
    foreach ($one in ($o -split ',')) {
        $t = $one.Trim().Trim("'").Trim('"')
        if ($t) { $patterns += $t }
    }
}
$Only = $patterns

function Split-Name([string]$name) {
    $n = $name -replace '[（(]\s*系列\s*[）)]\s*$', ''
    $i = $n.IndexOf(' ')
    if ($i -lt 0) { $i = $n.IndexOf([char]0x3000) }
    if ($i -gt 0) {
        return [pscustomobject]@{ Builder = $n.Substring(0, $i).Trim(); Project = $n.Substring($i + 1).Trim() }
    }
    return [pscustomobject]@{ Builder = ''; Project = $n.Trim() }
}

function Get-BomDirs([string]$path) {
    try { return @(Get-ChildItem -LiteralPath $path -Directory | Where-Object { $bomRe.IsMatch($_.Name) }) }
    catch { return @() }
}

function Get-MdbCount([string]$path) {
    try { return @(Get-ChildItem -LiteralPath $path -File -Filter *.mdb).Count } catch { return 0 }
}

function Has-CatalogJs([string]$path) {
    try {
        foreach ($f in Get-ChildItem -LiteralPath $path -File -Filter *.js) {
            $head = ''
            try { $head = [IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8) } catch { }
            if ($head.Length -gt 4000) { $head = $head.Substring(0, 4000) }
            if ($head -match '卷组目录表') { return $true }
        }
    } catch { }
    return $false
}

# 磁盘真实结构 → 标准答案
function Get-Truth([string]$path) {
    $name = Split-Path -Leaf $path
    $sn   = Split-Name $name
    $subs = @()
    try { $subs = @(Get-ChildItem -LiteralPath $path -Directory) } catch { }
    $subs = @($subs | Where-Object { $_.Name -notlike '声像档案*' })

    $direct = @($subs | Where-Object { $bomRe.IsMatch($_.Name) })
    if ($direct.Count -gt 0) {
        # 叶子刻盘目录：自己直接挂号段目录
        return [pscustomobject]@{
            Kind     = '叶子'
            Builder  = $sn.Builder
            Tasks    = @([pscustomobject]@{ Project = $sn.Project; Ranges = @($direct.Name); Mdb = (Get-MdbCount $path) })
            HasJs    = (Has-CatalogJs $path)
            Loose    = @()
        }
    }

    # 系列父目录：每个带号段目录/mdb 的子目录算一个刻盘任务
    $tasks = @(); $loose = @()
    foreach ($s in $subs) {
        $b = @(Get-BomDirs $s.FullName)
        $m = Get-MdbCount $s.FullName
        if ($b.Count -ge 1 -or $m -ge 1) {
            $sname = Split-Name $s.Name
            $proj = $sname.Project
            if ($proj.Length -eq 0) { $proj = $s.Name }
            $tasks += [pscustomobject]@{ Project = $proj; Ranges = @($b.Name); Mdb = $m; Builder = $sname.Builder }
        } else {
            $loose += $s.Name
        }
    }
    $builder = $sn.Builder
    if ($builder.Length -eq 0 -and $tasks.Count -gt 0) {
        $bs = @($tasks | ForEach-Object { $_.Builder } | Where-Object { $_.Length -gt 0 } | Select-Object -Unique)
        if ($bs.Count -eq 1) { $builder = $bs[0] }
    }
    return [pscustomobject]@{
        Kind    = if ($tasks.Count -gt 0) { '系列' } else { '无号段' }
        Builder = $builder
        Tasks   = $tasks
        HasJs   = (Has-CatalogJs $path)
        Loose   = $loose
    }
}

function Cmp-Set([string[]]$a, [string[]]$b) {
    $x = @($a | Where-Object { $_ } | Sort-Object)
    $y = @($b | Where-Object { $_ } | Sort-Object)
    return (($x -join '|') -eq ($y -join '|'))
}

# 把「1803735-1803763、1803764-1803778」这类文本展开成号码集合，用于判断号段是否真的全覆盖
function Expand-Ranges([string[]]$texts) {
    $set = New-Object 'System.Collections.Generic.HashSet[long]'
    $bad = New-Object System.Collections.Generic.List[string]
    foreach ($t in $texts) {
        if (-not $t) { continue }
        foreach ($part in ($t -split '、')) {
            $q = $part.Trim()
            if (-not $q) { continue }
            $m = [regex]::Match($q, '^(\d{4,})\s*[-－—~]\s*(\d{4,})$')
            if ($m.Success) {
                $s = [long]$m.Groups[1].Value; $e = [long]$m.Groups[2].Value
                if ($e -lt $s) { $tmp = $s; $s = $e; $e = $tmp }
                if (($e - $s) -gt 20000) { $bad.Add($q); continue }
                for ($i = $s; $i -le $e; $i++) { [void]$set.Add($i) }
                continue
            }
            $m2 = [regex]::Match($q, '^(\d{4,})$')
            if ($m2.Success) { [void]$set.Add([long]$m2.Groups[1].Value); continue }
            $bad.Add($q)
        }
    }
    return [pscustomobject]@{ Set = $set; Bad = @($bad) }
}

$lines   = New-Object System.Collections.Generic.List[string]
$fails   = New-Object System.Collections.Generic.List[string]
$stat    = [ordered]@{ folders = 0; leaf = 0; series = 0; noBom = 0; pass = 0; warn = 0; fail = 0; skipped = 0 }
$warns   = New-Object System.Collections.Generic.List[string]
$structRows = New-Object System.Collections.Generic.List[object]

function Emit([string]$s) { $lines.Add($s); if (-not $Structure) { Write-Host $s } }

Emit "diskLabel 目录核对  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
Emit "根目录: $Root"
Emit ""

foreach ($cat in $Category) {
    $catPath = Join-Path $Root $cat
    if (-not (Test-Path -LiteralPath $catPath)) { Emit "!! 分类不存在: $catPath"; continue }

    $jsonF = Join-Path $tmp ("parse-" + ($cat -replace '[^\w]', '') + ".json")
    & $exe --parse-all $catPath --json $jsonF 2>&1 | Out-Null
    if (-not (Test-Path -LiteralPath $jsonF)) { Emit "!! 解析失败: $cat"; continue }
    $parsed = Get-Content -LiteralPath $jsonF -Raw -Encoding UTF8 | ConvertFrom-Json
    $byName = @{}
    foreach ($p in $parsed) { $byName[$p.name] = $p }

    Emit ("=" * 78)
    Emit "分类: $cat   目录数: $($parsed.Count)"
    Emit ("=" * 78)

    foreach ($p in $parsed) {
        $path = $p.root
        if ($Only.Count -gt 0) {
            $hit = $false
            foreach ($o in $Only) { if ($p.name -like $o) { $hit = $true; break } }
            if (-not $hit) { continue }
        }
        $stat.folders++
        $t = Get-Truth $path
        switch ($t.Kind) { '叶子' { $stat.leaf++ } '系列' { $stat.series++ } default { $stat.noBom++ } }
        $structRows.Add([pscustomobject]@{
                Category = $cat; Name = $p.name; Kind = $t.Kind
                Tasks = $t.Tasks.Count; Js = $t.HasJs; Loose = ($t.Loose -join ' / ')
            })

        if ($Structure) { continue }

        if ($p.isContainer) {
            $stat.skipped++
            Emit ("[SKIP] {0}`n        识别为批量目录（{1} 个候选），结构={2}" -f $p.name, @($p.candidates).Count, $t.Kind)
            continue
        }
        if ($t.Kind -eq '无号段') {
            $stat.skipped++
            Emit ("[SKIP] {0}`n        磁盘上没有号段目录，无法核对" -f $p.name)
            continue
        }

        $problems = New-Object System.Collections.Generic.List[string]
        $softs    = New-Object System.Collections.Generic.List[string]
        $expProjects = @($t.Tasks | ForEach-Object { $_.Project })
        $expRanges   = @($t.Tasks | ForEach-Object { $_.Ranges } | ForEach-Object { $_ } | Where-Object { $_ })
        $gotProjects = @($p.volumes | ForEach-Object { $_.project })
        $gotRanges   = @($p.volumes | ForEach-Object { $_.ranges } | ForEach-Object { $_ } | Where-Object { $_ })
        if ($gotRanges.Count -eq 0) { $gotRanges = @($p.archiveNos | Where-Object { $_ }) }

        if ($t.Builder.Length -gt 0 -and $p.builder -ne $t.Builder) {
            $problems.Add("建设单位 期望「$($t.Builder)」实际「$($p.builder)」")
        }
        if ($gotProjects.Count -ne $expProjects.Count) {
            $problems.Add("卷组数 期望 $($expProjects.Count) 实际 $($gotProjects.Count)")
        }
        # 项目名：按「号段完全相同」的卷组一对一比；只有措辞不同算提示，不是错误
        $expKeyed = @{}
        foreach ($task in $t.Tasks) { $expKeyed[(@($task.Ranges | Sort-Object) -join ',')] = $task.Project }
        $gotKeyed = @{}
        foreach ($v in $p.volumes) { $gotKeyed[(@($v.ranges | Sort-Object) -join ',')] = $v.project }
        $nameDiffs = New-Object System.Collections.Generic.List[string]
        foreach ($k in $expKeyed.Keys) {
            if ($gotKeyed.ContainsKey($k)) {
                if ($gotKeyed[$k] -ne $expKeyed[$k]) {
                    $nameDiffs.Add("号段 $k：目录表写「$($gotKeyed[$k])」，文件夹写「$($expKeyed[$k])」")
                }
            }
        }
        if (-not (Cmp-Set $gotProjects $expProjects)) {
            if ($nameDiffs.Count -gt 0 -and $gotProjects.Count -eq $expProjects.Count) {
                $softs.Add("项目名写法与文件夹名不同（号段对得上，按目录表为准）")
                foreach ($nd in $nameDiffs) { $softs.Add("  " + $nd) }
            } else {
                $problems.Add("项目名 期望「$($expProjects -join ' / ')」实际「$($gotProjects -join ' / ')」")
            }
        }
        if (-not (Cmp-Set $gotRanges $expRanges)) {
            $problems.Add("号段 期望「$($expRanges -join '、')」实际「$($gotRanges -join '、')」")
        }
        # 全部号段都要落在档案号文本里（合并后写成「起-止」，所以按号码集合比）
        $expNum = Expand-Ranges $expRanges
        $gotNum = Expand-Ranges @($gotRanges)
        $txtNum = Expand-Ranges @($p.mergedArchiveText)
        if ($expNum.Set.Count -ne $gotNum.Set.Count -or -not $expNum.Set.SetEquals($gotNum.Set)) {
            $problems.Add("号段号码集合不一致：期望 $($expNum.Set.Count) 个号，实际 $($gotNum.Set.Count) 个号")
        }
        if ($expNum.Set.Count -ne $txtNum.Set.Count -or -not $expNum.Set.SetEquals($txtNum.Set)) {
            $problems.Add("档案号文本没覆盖全部号段：$($p.mergedArchiveText)")
        }

        if ($problems.Count -eq 0) {
            if ($softs.Count -gt 0) {
                $stat.warn++
                $warns.Add($p.name)
                Emit ("[WARN] {0}  （{1}，{2} 个刻盘任务，号段 {3}）" -f $p.name, $t.Kind, $t.Tasks.Count, $p.mergedArchiveText)
                foreach ($sf in $softs) { Emit ("        · " + $sf) }
            } else {
                $stat.pass++
                Emit ("[PASS] {0}  （{1}，{2} 个刻盘任务，号段 {3}）" -f $p.name, $t.Kind, $t.Tasks.Count, $p.mergedArchiveText)
            }
        } else {
            $stat.fail++
            Emit ("[FAIL] {0}  （{1} 来源={2}）" -f $p.name, $t.Kind, $p.origin)
            foreach ($pr in $problems) { Emit ("        - " + $pr) }
            foreach ($sf in $softs) { Emit ("        · " + $sf) }
            $fails.Add($p.name)
        }
    }
    Emit ""
}

if ($Structure) {
    Emit "结构盘点（每个项目的子任务数）："
    $structRows | Group-Object Category, Kind | ForEach-Object { Emit ("  {0}: {1}" -f $_.Name, $_.Count) }
    Emit ""
    Emit "含 ≥2 个刻盘任务的父目录（系列）："
    $structRows | Where-Object { $_.Tasks -ge 2 } | ForEach-Object {
        Emit ("  [{0} 个] {1}   (CatalogData.js={2})" -f $_.Tasks, $_.Name, $_.Js)
    }
    Emit ""
    Emit "有非号段/非任务子目录的（需要留意）："
    $structRows | Where-Object { $_.Loose } | ForEach-Object { Emit ("  {0}  →  {1}" -f $_.Name, $_.Loose) }
}

Emit ""
Emit ("汇总：目录 {0}｜叶子 {1}｜系列 {2}｜无号段 {3}｜PASS {4}｜WARN {5}｜FAIL {6}｜跳过 {7}" -f `
        $stat.folders, $stat.leaf, $stat.series, $stat.noBom, $stat.pass, $stat.warn, $stat.fail, $stat.skipped)
if ($warns.Count -gt 0) {
    Emit "有提示（号段对、名称写法不同）的目录："
    foreach ($w in $warns) { Emit ("  · " + $w) }
}
if ($fails.Count -gt 0) {
    Emit "不通过的目录："
    foreach ($f in $fails) { Emit ("  - " + $f) }
}

if (-not $NoResultFile) {
    $lines | Set-Content -LiteralPath $resultF -Encoding UTF8
    Write-Host ""
    Write-Host "结果已写入: $resultF" -ForegroundColor Cyan
}
try { Remove-Item -LiteralPath $tmp -Recurse -Force } catch { }

if ($stat.fail -gt 0) { exit 1 } else { exit 0 }
