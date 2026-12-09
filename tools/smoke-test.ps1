# 光盘贴纸打印器 diskLabel —— 冒烟测试
# 用法：pwsh -File .\tools\smoke-test.ps1 [-Keep]
# 全部通过返回 0，有失败返回 1。测试过程不会向真实打印机出纸（只用「打印到文件」）。

param([switch]$Keep)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe  = Join-Path $root 'diskLabel.exe'
$cfg  = Join-Path $root 'diskLabel.config.json'
$sample = Join-Path 'D:\tmp' 'smoke-fixture-测试集资楼（系列）'
$tmp  = Join-Path 'D:\tmp' ('smoke-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$py   = 'C:\Users\admin\.dsh\dsh-runtimes\dsh-next-primary-runtime\dependencies\python\python.exe'

New-Item -ItemType Directory -Path $tmp -Force | Out-Null

# ---------- 测试样本：自己造一份，和真实刻盘目录同构（不依赖仓库里的真实档案数据） ----------
New-Item -ItemType Directory -Path (Join-Path $sample '测试建设单位 测试集资楼1号楼\1804163-1804192') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $sample '测试建设单位 测试集资楼1号楼人防工程\1805960-1805962') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $sample '声像档案 测试建设单位 测试集资楼1号楼') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $sample '声像档案 测试建设单位 测试集资楼1号楼人防工程') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $sample 'CatalogData.js') -Encoding UTF8 -Value @'
const CatalogData = {
  "卷组目录表_1804163-1804192": [
    { "档案组号": "1804163-1804192", "建设单位": "测试建设单位", "项目名称": "测试集资楼1号楼", "案卷数量": "30" }
  ],
  "卷组目录表_1805960-1805962": [
    { "档案组号": "1805960-1805962", "建设单位": "测试建设单位", "项目名称": "测试集资楼1号楼人防工程", "案卷数量": "3" }
  ]
}
'@
$cfgExisted = Test-Path $cfg
if ($cfgExisted) { Copy-Item $cfg "$cfg.smokebak" -Force }

$script:results = @()
function Check {
    param([string]$Name, [bool]$OK, [string]$Detail = '')
    $script:results += [pscustomobject]@{ Name = $Name; OK = $OK; Detail = $Detail }
    $tag = if ($OK) { 'PASS' } else { 'FAIL' }
    $color = if ($OK) { 'Green' } else { 'Red' }
    Write-Host ("[{0}] {1}{2}" -f $tag, $Name, $(if ($Detail) { "  ($Detail)" } else { '' })) -ForegroundColor $color
}
function Run {
    param([string[]]$Arguments)
    $out = & $exe @Arguments 2>&1 | Out-String
    return $out
}
function Read-Cfg { Get-Content $cfg -Raw -Encoding UTF8 | ConvertFrom-Json }
function Write-Cfg($obj) { $obj | ConvertTo-Json -Depth 12 | Set-Content $cfg -Encoding UTF8 }
function Set-CfgValue {
    param([scriptblock]$Mutator)
    $c = Read-Cfg
    & $Mutator $c
    Write-Cfg $c
}

Write-Host "=== diskLabel 冒烟测试 ===" -ForegroundColor Cyan
Write-Host "exe : $exe"
Write-Host "tmp : $tmp"
Write-Host ""

# 刚克隆下来的目录没有配置：先让程序自己生成一份默认配置（--parse 会写回配置）
if (-not (Test-Path $cfg)) {
    & $exe --parse $sample 2>&1 | Out-Null
    if (-not (Test-Path $cfg)) { throw "生成默认配置失败: $cfg" }
    Write-Host "已生成默认配置: $cfg" -ForegroundColor DarkGray
}

# 基线：先把两个排版开关和圆直径恢复成默认值，免得上次手工调试留下的设置影响判定
Set-CfgValue { param($c) $c.Settings.BuilderBlankLine = $true; $c.Settings.ArchiveAtBottom = $false; $c.Settings.ByVolume = $false; $c.Settings.Total = 1; $c.Template.Circles[0].D = 120; $c.Template.Circles[1].D = 120; $c.Template.Circles[0].Print = $true; $c.Template.Circles[1].Print = $true; $c.Template.Strips[0].Print = $false; $c.Template.Strips[1].Print = $false }

# ---------- 1. 解析 CatalogData.js ----------
$out = Run @('--parse', $sample, '--total', '1')
Check '解析-建设单位' ($out -match '建设单位  : 测试建设单位') ''
Check '解析-两个项目名' ($out -match '测试集资楼1号楼 \| 测试集资楼1号楼人防工程') ''
Check '解析-档案号合并' ($out -match '1804163-1804192、1805960-1805962') ''
Check '解析-忽略声像档案' ($out -match '已忽略.*声像档案') ''
Check '解析-来源标记' ($out -match '来源      : CatalogData.js') ''

# ---------- 2. 精简三档 ----------
$m0 = Run @('--parse', $sample, '--mode', '0', '--total', '1')
$m1 = Run @('--parse', $sample, '--mode', '1', '--total', '1')
$m2 = Run @('--parse', $sample, '--mode', '2', '--total', '1')
Check '精简-原样两行' ($m0 -match '精简结果  : 测试集资楼1号楼 / 测试集资楼1号楼人防工程') ''
Check '精简-包含合并' ($m1 -match '精简结果  : 测试集资楼1号楼、人防工程') ''

# 自造案例：1#楼 + 2#楼
$case = Join-Path $tmp '南宁信义创置业有限公司 南宁信义创（系列）'
New-Item -ItemType Directory -Path $case -Force | Out-Null
$js = @'
const CatalogData = {
  "卷组目录表_1234567-1234569": [
    { "档案组号": "1234567-1234569", "建设单位": "南宁信义创置业有限公司", "项目名称": "南宁信义创1#楼", "案卷数量": "12" }
  ],
  "卷组目录表_1234600-1234602": [
    { "档案组号": "1234600-1234602", "建设单位": "南宁信义创置业有限公司", "项目名称": "南宁信义创2#楼", "案卷数量": "8" }
  ]
}
'@
Set-Content -Path (Join-Path $case 'CatalogData.js') -Value $js -Encoding UTF8
New-Item -ItemType Directory -Path (Join-Path $case '声像档案 南宁信义创1#楼') -Force | Out-Null
$c1 = Run @('--parse', $case, '--mode', '1')
$c2 = Run @('--parse', $case, '--mode', '2')
Check '精简-保守 1#、2#楼' ($c1 -match '精简结果  : 南宁信义创1#、2#楼') ''
Check '精简-激进 1、2#楼' ($c2 -match '精简结果  : 南宁信义创1、2#楼') ''

# ---------- 2b. 卷组配对 / 逐卷组 / 号段合并 / 批量目录 ----------
$seriesVols = Run @('--parse', $sample)
$volCount = ([regex]::Matches($seriesVols, '卷组      : ')).Count
Check '卷组-样本配成 2 组' ($volCount -eq 2) ("卷组数=" + $volCount)

$byVol = Run @('--parse', $sample, '--by-volume')
Check '逐卷组-张数等于卷组数' ($byVol -match '张数 2，页数 1') ''
Check '逐卷组-每张一个项目' ([regex]::Matches($byVol, '圆「(上圆|下圆)」排版').Count -eq 2) ''

# 只打一个项目
$one = Run @('--parse', $sample, '--volumes', '2', '--by-volume')
Check '逐卷组-只打一个项目' (($one -match '已选择卷组: 测试集资楼1号楼人防工程') -and ($one -match '张数 1，页数 1')) ''

# 连续号段合并 / 不连续保持
$bom = Join-Path $tmp '测试单位 测试管网工程'
New-Item -ItemType Directory -Path (Join-Path $bom '1804233-1804240') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $bom '1804241-1804255') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $bom '声像档案') -Force | Out-Null
$bomOut = Run @('--parse', $bom)
Check '号段-连续自动合并' ($bomOut -match '档案号    : 1804233-1804255') ''
$sampleOut = Run @('--parse', $sample)
Check '号段-不连续保持两段' ($sampleOut -match '档案号    : 1804163-1804192、1805960-1805962') ''

# 号段合并范围：默认只在同一卷组内，--merge-cross 才跨卷组
$multi = Join-Path $tmp '测试单位 测试项目（系列）'
New-Item -ItemType Directory -Path $multi -Force | Out-Null
Set-Content -Path (Join-Path $multi 'CatalogData.js') -Encoding UTF8 -Value @'
const CatalogData = {
  "卷组目录表_1805000-1805005": [ { "档案组号": "1805000-1805005", "建设单位": "测试单位", "项目名称": "测试项目一期" } ],
  "卷组目录表_1805006-1805010": [ { "档案组号": "1805006-1805010", "建设单位": "测试单位", "项目名称": "测试项目二期" } ]
}
'@
$within = Run @('--parse', $multi)
Check '号段-默认不跨卷组合并' ($within -match '档案号    : 1805000-1805005、1805006-1805010') ''
$cross = Run @('--parse', $multi, '--merge-cross')
Check '号段-开关打开后跨卷组合并' ($cross -match '档案号    : 1805000-1805010') ''

# 系列父目录只有一个子任务 → 自动下钻
$series1 = Join-Path $tmp '测试系列单位（系列）'
New-Item -ItemType Directory -Path (Join-Path (Join-Path $series1 '测试系列单位 测试项目一号') '1805100-1805110') -Force | Out-Null
$auto = Run @('--parse', $series1)
Check '自动下钻-系列父目录' (($auto -match '建设单位  : 测试系列单位') -and ($auto -match '项目名    : 测试项目一号') -and ($auto -match '档案号    : 1805100-1805110')) ''

# 批量目录识别（不能借用子目录的数据）
$batch = Join-Path $tmp '批量刻盘任务'
New-Item -ItemType Directory -Path (Join-Path $batch '甲公司 项目A（系列）') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path (Join-Path $batch '乙公司 项目B') '1809100-1809105') -Force | Out-Null
Set-Content -Path (Join-Path (Join-Path $batch '甲公司 项目A（系列）') 'CatalogData.js') -Encoding UTF8 -Value @'
const CatalogData = { "卷组目录表_1809000-1809010": [ { "档案组号": "1809000-1809010", "建设单位": "甲公司", "项目名称": "项目A" } ] }
'@
New-Item -ItemType Directory -Path (Join-Path (Join-Path $batch '乙公司 项目B') '1809100-1809105') -Force | Out-Null
$batchOut = Run @('--parse', $batch)
Check '批量目录-识别为批量' ($batchOut -match '批量目录  : 是，共 2 个刻盘任务') ''
Check '批量目录-不借用子目录号段' (-not ($batchOut -match '档案号    : 1809000')) ''
Check '批量目录-列出候选' (($batchOut -match '项目A（系列）') -and ($batchOut -match '乙公司 项目B')) ''
$pickShot = Join-Path $tmp 'pick.png'
$pickOut = Run @('--shot-pick', $batch, $pickShot)
Check '批量目录-选择窗口截图' ((Test-Path $pickShot) -and ((Get-Item $pickShot).Length -gt 10kb)) ''

# ---------- 2c. 排版选项：空行 / 档案号下置 ----------
$blankOn = Run @('--parse', $sample, '--total', '1')
Check '排版-默认单位与项目名之间空一行' ($blankOn -match '空行=True，档案号下置=False, 适配=True') ''
$blankOff = Run @('--parse', $sample, '--no-blank-line', '--total', '1')
Check '排版-关掉空行后少一行' ($blankOff -match '空行=False，档案号下置=False, 适配=True') ''
$bottom = Run @('--parse', $sample, '--archive-bottom', '--total', '1')
Check '排版-档案号下置' ($bottom -match '空行=True，档案号下置=True, 适配=True') ''
Check '排版-档案号排到下半部分' (($bottom -match '\[下置\] y=3\d') -or ($bottom -match '\[下置\] y=4\d')) ''
# 长内容不应被空行拖小：空行版放不下时自动退回
$long = Run @('--builder', '测试建设单位', '--projects', '测试集资楼1号楼、2号楼、3号楼、人防工程、地下车库、配套用房', '--archive', '1804163-1804192、1805960-1805962、1806100-1806110', '--total', '1')
Check '排版-长内容自动放弃空行' ($long -match '空行=False') ''
# 字号被压小之后若还能空一行，要补上（此前只在基准字号试，单位与项目名会挤在一起）
$mid = Run @('--builder', '南宁市创良建设投资有限责任公司', '--projects', '良庆区百灵小学及百灵初级中学建设工程项目（小学-教学楼、实验楼、综合楼、食堂、活动室及教师管理用房；中学-1号教学楼、2号教学楼、实验楼、后勤综合楼）', '--archive', '1798731-1798783', '--total', '1')
Check '排版-字号降下来后补回空行' (($mid -match '空行=True') -and ($mid -match '字号 ([0-9.]+)pt' -and [double]$Matches[1] -lt 12)) ''
Check '排版-行首不出现顿号' (-not ($mid -match 'font=[0-9.]+pt "、')) ''

# ---------- 3. 文件夹名回退（没有 CatalogData.js） ----------
$nojs = Join-Path $tmp '南宁市测试单位 测试集资楼（系列）'
New-Item -ItemType Directory -Path (Join-Path $nojs '南宁市测试单位 测试集资楼3号楼\1807000-1807010') -Force | Out-Null
$f = Run @('--parse', $nojs)
Check '回退-文件夹名拆建设单位' ($f -match '建设单位  : 南宁市测试单位') ''
Check '回退-号段来自目录名' ($f -match '1807000-1807010') ''
Check '回退-来源标记' ($f -match '来源      : 文件夹名') ''

# ---------- 3b. 「XX（系列）」父目录 = 多个刻盘任务（每个子目录一张盘） ----------
$ser = Join-Path $tmp '南宁测试置业有限公司 测试小区（系列）'
New-Item -ItemType Directory -Path (Join-Path $ser '南宁测试置业有限公司 测试小区1#楼\1803000-1803010') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $ser '南宁测试置业有限公司 测试小区地下室\1803020-1803030') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $ser '声像档案 南宁测试置业有限公司 测试小区1#楼') -Force | Out-Null
$serJson = Join-Path $tmp 'ser.json'
$sj = Run @('--parse', $ser, '--json', $serJson)
Check '系列-拆成两个刻盘任务' (([regex]::Matches($sj, '卷组      : ')).Count -eq 2) ''
Check '系列-项目名取各自子目录名' (($sj -match '测试小区1#楼  │') -and ($sj -match '测试小区地下室  │')) ''
Check '系列-来源标记' ($sj -match '来源      : 文件夹名（系列）') ''
Check '系列-忽略声像档案子目录' ($sj -match '已忽略    : 声像档案') ''
$j = Get-Content -LiteralPath $serJson -Raw -Encoding UTF8 | ConvertFrom-Json
Check '系列-JSON 卷组数' (@($j[0].volumes).Count -eq 2) ''
Check '系列-JSON 带原始号段' (@($j[0].volumes[0].ranges).Count -eq 1) ''
$sjv = Run @('--parse', $ser, '--by-volume')
Check '系列-逐卷组出 2 张' ($sjv -match '张数 2，页数 1') ''

# 目录表（CatalogData.js）漏收录某个刻盘任务 → 补录并警告
$gap = Join-Path $tmp '测试单位 测试缺收项目（系列）'
New-Item -ItemType Directory -Path (Join-Path $gap '测试单位 测试缺收一期\1806000-1806010') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $gap '测试单位 测试缺收二期\1806020-1806030') -Force | Out-Null
Set-Content -Path (Join-Path $gap 'CatalogData.js') -Encoding UTF8 -Value @'
const CatalogData = { "卷组目录表_1806000-1806010": [ { "档案组号": "1806000-1806010", "建设单位": "测试单位", "项目名称": "测试缺收一期" } ] }
'@
$g = Run @('--parse', $gap)
Check '目录表漏收录-自动补录成 2 组' (([regex]::Matches($g, '卷组      : ')).Count -eq 2) ''
Check '目录表漏收录-给出警告' ($g -match '漏收录 1 个刻盘任务') ''
Check '目录表补录-号段齐全' (($g -match '1806000-1806010') -and ($g -match '1806020-1806030')) ''

# 个别子目录的建设单位写法不同（如「金源置业集团 / 金源集团置业」）不应放弃拆分
$mix = Join-Path $tmp '南宁测试置业集团有限公司 测试混写（系列）'
New-Item -ItemType Directory -Path (Join-Path $mix '南宁测试置业集团有限公司 测试混写A楼\1806100-1806110') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $mix '南宁测试集团有限公司置业 测试混写B楼\1806120-1806130') -Force | Out-Null
$mx = Run @('--parse', $mix)
Check '系列-建设单位个别写法不同仍拆分' (([regex]::Matches($mx, '卷组      : ')).Count -eq 2) ''
Check '系列-提示建设单位写法差异' ($mx -match '建设单位写法与根目录不同') ''

# --parse-all：一次解析一个分类目录，输出 JSON 数组（抽查脚本用）
$allDir = Join-Path $tmp '批量核对'
New-Item -ItemType Directory -Path (Join-Path $allDir '甲公司 项目一号\1806200-1806210') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $allDir '乙公司 项目二号\1806220-1806230') -Force | Out-Null
$allJson = Join-Path $tmp 'all.json'
$ao = Run @('--parse-all', $allDir, '--json', $allJson)
$aj = Get-Content -LiteralPath $allJson -Raw -Encoding UTF8 | ConvertFrom-Json
Check '批量核对-JSON 数组两项' (@($aj).Count -eq 2) ''
Check '批量核对-每项带号段' ((@($aj[0].archiveNos).Count -ge 1) -and (@($aj[1].archiveNos).Count -ge 1)) ''

# ---------- 4. 张数与分页 ----------
$pageOk = $true; $pageDetail = @()
foreach ($n in 1, 2, 3, 4, 5, 6) {
    $o = Run @('--builder', '测试建设单位', '--projects', '测试项目', '--archive', '1234567-1234569', '--total', "$n")
    $expPages = [math]::Ceiling($n / 2.0)
    $mp = [regex]::Match($o, '张数 (\d+)，页数 (\d+)')
    if (-not $mp.Success -or [int]$mp.Groups[1].Value -ne $n -or [int]$mp.Groups[2].Value -ne $expPages) {
        $pageOk = $false; $pageDetail += ("N=$n 期望{0}页，实际[{1}]" -f $expPages, $mp.Value)
    }
    # 页码行编号必须连续（只看「--- 排版 ---」之后的汇总，日志里也会有同样的字样）
    $idx = $o.IndexOf('--- 排版 ---')
    $sec = if ($idx -ge 0) { $o.Substring($idx) } else { '' }
    $nums = [regex]::Matches($sec, '第([一二三四五六七八九十]+)张，共([一二三四五六七八九十]+)张')
    if ($nums.Count -ne $n) { $pageOk = $false; $pageDetail += "N=$n 页码行数量 $($nums.Count)（应为 $n）" }
    $cn = @('零','一','二','三','四','五','六','七','八','九','十','十一','十二')
    for ($i = 0; $i -lt [math]::Min($n, $nums.Count); $i++) {
        if ($nums[$i].Groups[1].Value -ne $cn[$i + 1] -or $nums[$i].Groups[2].Value -ne $cn[$n]) {
            $pageOk = $false; $pageDetail += "N=$n 第 $($i+1) 个编号为 $($nums[$i].Value)"
        }
    }
}
Check '分页-1~6 张页数与编号' $pageOk ($pageDetail -join '; ')

# ---------- 5. 长内容自动缩字号且逐行不越界 ----------
$o = Run @('--builder', '测试建设单位', '--projects', '测试集资楼1号楼、2号楼、3号楼、人防工程、地下车库、配套用房', '--archive', '1804163-1804192、1805960-1805962、1806100-1806110、1806200-1806210', '--total', '1')
$fitOk = ($o -match '适配=True')
$smallEnough = ([regex]::Matches($o, '字号 (\d+(\.\d+)?)pt') | ForEach-Object { [double]$_.Groups[1].Value } | Measure-Object -Maximum).Maximum -le 12.0
Check '排版-长内容自动适配不越界' $fitOk ''
Check '排版-字号不超过基准值' $smallEnough ''

# ---------- 6. 中心两圈禁区 ----------
$backup = Get-Content $cfg -Raw -Encoding UTF8
Set-CfgValue { param($c) $c.Template.HubHoleD = 15; $c.Template.HubRingD = 46 }
$o = Run @('--builder', '测试建设单位', '--projects', '测试集资楼1号楼、人防工程', '--archive', '1804163-1804192', '--total', '1')
$ys = [regex]::Matches($o, 'y=(-?\d+(\.\d+)?)mm w=') | ForEach-Object { [double]$_.Groups[1].Value } | Where-Object { $_ -lt 0 }
$ringOk = $true
foreach ($y in $ys) { if ($y -gt -23.0) { $ringOk = $false } }   # 禁区半径 23 + 1.5 安全
Check '禁区-文字避开中心两圈' ($ringOk -and $ys.Count -gt 0) ("负向行 y = " + ($ys -join ', '))

# ---------- 7. 导出 PNG / PDF ----------
$png = Join-Path $tmp 'out.png'
$pdf = Join-Path $tmp 'out.pdf'
$o = Run @('--builder', '测试建设单位', '--projects', '测试集资楼1号楼、人防工程', '--archive', '1804163-1804192、1805960-1805962', '--total', '3', '--render', $png, '--pdf', $pdf, '--dpi', '200')
Check '导出-PNG 生成' ((Test-Path $png) -and ((Get-Item $png).Length -gt 20kb)) ''
Check '导出-PDF 生成' ((Test-Path $pdf) -and ((Get-Item $pdf).Length -gt 20kb)) ''
$header = [System.IO.File]::ReadAllBytes($pdf)[0..7] | ForEach-Object { [char]$_ }
$pdfText = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($pdf))
Check 'PDF-文件头' (($header -join '') -eq '%PDF-1.4') ($header -join '')
Check 'PDF-A4 页面尺寸' ($pdfText -match '/MediaBox \[0 0 595\.2756 841\.8898\]') ''
Check 'PDF-共 2 页（3 张盘）' ((([regex]::Matches($pdfText, '/Type /Page ')).Count) -eq 2) ''

# ---------- 8. 打印到文件（走 PrintDocument 全链路） ----------
$pf = Join-Path $tmp 'print.pdf'
$o = Run @('--print-to-file', $pf, '--printer', 'Microsoft Print to PDF', '--builder', '测试建设单位', '--projects', '测试项目', '--archive', '1234567-1234569', '--total', '3')
$pfOk = (Test-Path $pf) -and ((Get-Item $pf).Length -gt 10kb)
Check '打印-到文件出图' $pfOk ''
Check '打印-纸张为 A4' ($o -match '打印纸张: A4 \(210') ''
Check '打印-页数正确' ($o -match '已发送第 2/2 页') ''

# 校准页走的是「没有内容页」的特殊路径，以前会被「没有可打印的页面」挡掉
$cpf = Join-Path $tmp 'calib.pdf'
$oc = Run @('--print-calib', '--print-to-file', $cpf, '--printer', 'Microsoft Print to PDF')
Check '校准页-可以打印（不再报没有页面）' (($oc -match '已发送打印.*（校准页）') -and (Test-Path $cpf) -and ((Get-Item $cpf).Length -gt 10kb)) ''
Check '校准页-不叠加微调、不自动扣硬边距' (($oc -match '偏移=\(0\.0,0\.0\)mm 校准页=True') -and ($oc -match '自动补偿=False')) ''

# 基准微调：所有打印机默认 -3.8 / -2.9；没有记录的打印机要自动套用
$cfgNow = Read-Cfg
Check '微调-基准已折进坐标（微调归零）' (($cfgNow.CfgVersion -ge 4) -and ($cfgNow.Settings.BaseOffsetX -eq 0) -and ($cfgNow.Settings.BaseOffsetY -eq 0)) ''
Set-CfgValue { param($c) $c.PrinterOffsets = @() }
$o2 = Run @('--print-to-file', (Join-Path $tmp 'offset.pdf'), '--printer', 'Microsoft Print to PDF', '--builder', '测试单位', '--projects', '测试项目', '--archive', '1234567-1234569', '--total', '1')
Check '微调-新打印机按基准（0）起步' ($o2 -match '微调: X=0\.0 Y=0\.0 mm（基准 0\.0/0\.0）') ''

# ---------- 9. 校准页 ----------
$cal = Join-Path $tmp 'calib.png'
$o = Run @('--calib', $cal, '--dpi', '150')
Check '校准页-生成' ((Test-Path $cal) -and ((Get-Item $cal).Length -gt 20kb)) ''

# ---------- 10. 界面与设置窗口 ----------
$shot = Join-Path $tmp 'ui.png'
$o = Run @('--shot', $shot)
Check '界面-启动并截图' ((Test-Path $shot) -and ((Get-Item $shot).Length -gt 20kb)) ''
Check '界面-无绘制异常' (-not ($o -match '预览绘制失败|Exception')) ''
$shot2 = Join-Path $tmp 'dlg.png'
$o = Run @('--shot-dlg', $shot2)
Check '版式设置-窗口截图' ((Test-Path $shot2) -and ((Get-Item $shot2).Length -gt 10kb)) ''

# ---------- 10b. 图标 ----------
Add-Type -AssemblyName System.Drawing
$icoFile = Join-Path $root 'app.ico'
Check '图标-ico 文件存在' ((Test-Path $icoFile) -and ((Get-Item $icoFile).Length -gt 20kb)) ''
$icoBytes = [IO.File]::ReadAllBytes($icoFile)
$frameCount = [BitConverter]::ToInt16($icoBytes, 4)
Check '图标-多尺寸帧（≥8）' ($frameCount -ge 8) ("帧数=" + $frameCount)
Check '图标-exe 自带图标' ($null -ne [System.Drawing.Icon]::ExtractAssociatedIcon($exe)) ''
$uiOut = Run @('--shot', (Join-Path $tmp 'ui2.png'))
Check '图标-窗口套用（小/大图标）' ($uiOut -match '已加载图标: 小 \d+x\d+ / 大 \d+x\d+') ''
Check '图标-嵌入资源被读到' ($uiOut -match '图标资源: diskLabel\.ico') ''

# ---------- 11. 配置往返 ----------
$c = Read-Cfg
Check '配置-写入内圈参数' ($c.Template.HubRingD -eq 46) ("HubRingD=" + $c.Template.HubRingD)
Check '配置-模板几何完整' ($c.Template.Circles.Count -eq 2 -and $c.Template.Strips.Count -eq 2) ''
# 圆心是实测值，不该被程序改动；直径允许用户按自己那批贴纸微调（110~130 mm 都算正常）
$d0 = [double]$c.Template.Circles[0].D
Check '配置-圆心已折入扫描偏差' ([math]::Abs($c.Template.Circles[0].CX - 101.32) -lt 0.01 -and [math]::Abs($c.Template.Circles[0].CY - 79.52) -lt 0.01 -and $d0 -ge 110 -and $d0 -le 130) ("上圆 (" + $c.Template.Circles[0].CX + ", " + $c.Template.Circles[0].CY + ") D=" + $d0)

# ---------- 12. 字体缺失回退 ----------
Set-CfgValue { param($c) $c.Template.FontName = '不存在的字体名字' }
$o = Run @('--builder', '测试', '--projects', '测试项目', '--total', '1', '--render', (Join-Path $tmp 'font.png'))
Check '字体-缺失自动回退不崩溃' (($o -match '字体「不存在的字体名字」不可用，改用') -and (Test-Path (Join-Path $tmp 'font.png'))) ''

# ---------- 13. 空内容打印保护（命令行不弹窗，仅确认不报错） ----------
$o = Run @('--builder', '', '--projects', '', '--archive', '', '--total', '1')
Check '空内容-渲染不报错' (-not ($o -match 'Exception|失败')) ''

# ---------- 收尾 ----------
if (Test-Path "$cfg.smokebak") { Move-Item "$cfg.smokebak" $cfg -Force }
elseif (-not $cfgExisted -and (Test-Path $cfg)) { Remove-Item $cfg -Force }   # 本来是干净目录，跑完还原成干净
if (-not $Keep) { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }

$failed = $script:results | Where-Object { -not $_.OK }
Write-Host ""
Write-Host ("=== 结果：{0} 项通过，{1} 项失败 ===" -f ($script:results.Count - $failed.Count), $failed.Count) -ForegroundColor $(if ($failed.Count -eq 0) { 'Green' } else { 'Red' })
if ($failed.Count -gt 0) {
    $failed | ForEach-Object { Write-Host ("  FAIL  " + $_.Name + "  " + $_.Detail) -ForegroundColor Red }
    exit 1
}
exit 0




