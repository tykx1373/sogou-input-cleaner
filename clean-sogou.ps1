# Sogou Input bundled-software remover (reversible, idempotent, re-runnable after upgrade)
#   Default        : remove bundles + protect Components + block updater/installer execution
#   -AllowUpdate   : remove bundles + protect Components only (auto-update keeps working)
param(
    [switch]$AllowUpdate,
    [string]$Root = 'C:\Program Files (x86)\SogouInput',
    [switch]$SkipAdminCheck,
    [switch]$NoPause
)

$ErrorActionPreference = 'Continue'
$Base   = Split-Path -Parent $MyInvocation.MyCommand.Path
$Log    = Join-Path $Base 'log.txt'
$Result = Join-Path $Base 'result.txt'
$Backup = Join-Path $Base 'backup'
$Comp   = Join-Path $Root 'Components'

if (Test-Path $Log) { Remove-Item $Log -Force }
if (Test-Path $Result) { Remove-Item $Result -Force }
function L($m) { $m | Add-Content -Path $Log -Encoding UTF8 }
function Say($m, $c = 'Gray') { Write-Host $m -ForegroundColor $c }

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
L "ADMIN=$isAdmin"

Say ''
Say '==========================================================' 'Cyan'
Say '  搜狗输入法 · 捆绑组件清理' 'Cyan'
Say '==========================================================' 'Cyan'
Say ''

if (-not $isAdmin -and -not $SkipAdminCheck) {
    L 'FATAL: not elevated'
    Say '  [失败] 需要管理员权限。请右键批处理文件，选择“以管理员身份运行”。' 'Red'
    if (-not $NoPause) { Say ''; Say '  按回车键关闭...' 'DarkGray'; [void](Read-Host) }
    exit 1
}
if (-not (Test-Path $Comp)) {
    L 'FATAL: Components not found'
    Say "  [失败] 未找到目录：$Comp" 'Red'
    Say '  如果搜狗输入法装在别的位置，请用 -Root 参数指定。' 'Yellow'
    if (-not $NoPause) { Say ''; Say '  按回车键关闭...' 'DarkGray'; [void](Read-Host) }
    exit 1
}

# ---------- 0. locate current version dir (survives upgrades) ----------
$VerDir = Get-ChildItem $Root -Directory -ErrorAction SilentlyContinue |
          Where-Object { $_.Name -match '^\d+(\.\d+){1,3}$' } |
          Sort-Object { try { [version]$_.Name } catch { [version]'0.0.0.0' } } -Descending |
          Select-Object -First 1
if (-not $VerDir) {
    $VerDir = Get-ChildItem $Root -Directory -ErrorAction SilentlyContinue |
              Where-Object { Test-Path (Join-Path $_.FullName 'SogouCloud.exe') } |
              Select-Object -First 1
}
if (-not $VerDir) {
    L 'FATAL: version dir not found'
    Say '  [失败] 无法识别版本目录，已中止，未做任何修改。' 'Red'
    if (-not $NoPause) { Say ''; Say '  按回车键关闭...' 'DarkGray'; [void](Read-Host) }
    exit 1
}
$Ver = $VerDir.FullName

L "START $(Get-Date -Format s)"
L "MODE=$(if ($AllowUpdate) { 'AllowUpdate (keep auto-update)' } else { 'Full (block updater)' })"
L "VERSION DIR=$Ver"
Say "  版本目录 : $($VerDir.Name)" 'DarkGray'
Say "  运行模式 : $(if ($AllowUpdate) { '保留升级（推荐）' } else { '彻底断更' })" 'DarkGray'
Say ''

New-Item -ItemType Directory -Path $Backup -Force | Out-Null

function Get-DirSizeMB($p) {
    $s = (Get-ChildItem $p -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    if (-not $s) { return 0 }
    return [math]::Round($s / 1MB, 1)
}
function Get-SogouProcs {
    $out = @()
    foreach ($x in (Get-Process -ErrorAction SilentlyContinue)) {
        $pp = $null
        try { $pp = $x.Path } catch { $pp = $null }
        if ($pp -and $pp -like '*SogouInput*') { $out += [pscustomobject]@{ Name = $x.ProcessName; Id = $x.Id; Path = $pp } }
    }
    return $out
}
function Kill-SogouProcs {
    foreach ($x in (Get-SogouProcs)) {
        try { Stop-Process -Id $x.Id -Force -ErrorAction Stop; L "  stopped: $($x.Name) ($($x.Id))" } catch { L "  stop failed: $($x.Name)" }
    }
}
# remove any previous Everyone-deny rule on $Path, then add the requested one (idempotent)
function Set-DenyAcl($Path, $Rights, $Inheritance) {
    $acl = Get-Acl $Path
    foreach ($r in @($acl.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and $_.IdentityReference -eq 'Everyone' -and -not $_.IsInherited })) {
        [void]$acl.RemoveAccessRule($r)
    }
    if ($Inheritance) {
        $rule = New-Object System.Security.AccessControl.FileSystemAccessRule('Everyone', $Rights, 'ContainerInherit, ObjectInherit', 'None', 'Deny')
    } else {
        $rule = New-Object System.Security.AccessControl.FileSystemAccessRule('Everyone', $Rights, 'None', 'None', 'Deny')
    }
    $acl.AddAccessRule($rule)
    Set-Acl -Path $Path -AclObject $acl
}
# strip leftover deny rules so a re-run can actually delete things again
function Clear-DenyAcl($Path) {
    if (-not (Test-Path $Path)) { return 0 }
    try {
        $acl = Get-Acl $Path
        $n = 0
        foreach ($r in @($acl.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and -not $_.IsInherited })) {
            [void]$acl.RemoveAccessRule($r); $n++
        }
        if ($n -gt 0) { Set-Acl -Path $Path -AclObject $acl }
        return $n
    } catch { L "  clear acl failed: $Path -> $($_.Exception.Message)"; return 0 }
}

# delete as much as possible: files first, then empty dirs, then the root.
# returns the number of files that could not be removed.
function Remove-TreeBestEffort($Path) {
    foreach ($f in @(Get-ChildItem $Path -Recurse -File -Force -ErrorAction SilentlyContinue)) {
        try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop } catch { }
    }
    $dirs = @(Get-ChildItem $Path -Recurse -Directory -Force -ErrorAction SilentlyContinue | Sort-Object { $_.FullName.Length } -Descending)
    foreach ($d in $dirs) {
        try {
            if (-not @(Get-ChildItem $d.FullName -Force -ErrorAction SilentlyContinue)) {
                Remove-Item -LiteralPath $d.FullName -Force -Recurse -ErrorAction Stop
            }
        } catch { }
    }
    try { Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop } catch { }
    if (-not (Test-Path $Path)) { return 0 }
    return @(Get-ChildItem $Path -Recurse -File -Force -ErrorAction SilentlyContinue).Count
}

$dirs     = @('game_center','biz_pdf','biz_center','isgpet','SogouFlash','systembeautify','PicFace','IChat','HandInput','AppBox')
$files    = @('SogouComMgr.exe')
$updaters = @('PinyinUp.exe','Install64.exe')

$sizeBefore = Get-DirSizeMB $Comp
function Say-Item($i, $total, $label) { Say ("  [{0}/{1}] {2}" -f $i, $total, $label) 'White' }

# ---------- 1. backup ----------
L '--- BACKUP ---'
Say '  >> 步骤 1/3：备份（请勿关闭窗口）' 'Yellow'
# A previous run leaves a "deny delete" ACE behind; clear it first or nothing can be removed.
$clearedComp = Clear-DenyAcl $Comp
foreach ($u in $updaters) { [void](Clear-DenyAcl (Join-Path $Ver $u)) }
if ($clearedComp -gt 0) {
    Say "  （已清除上次运行留下的 $clearedComp 条权限限制）" 'DarkGray'
    L "  cleared $clearedComp leftover deny rule(s) on Components"
}
$backupOk = 0; $backupFail = 0
$bakDirs  = @($dirs  | Where-Object { Test-Path (Join-Path $Comp $_) })
$bakFiles = @($files | Where-Object { Test-Path (Join-Path $Comp $_) })
$bakTotal = $bakDirs.Count + $bakFiles.Count
$bi = 0
if ($bakTotal -eq 0) { Say '  （没有需要备份的项，可能已经清理过）' 'DarkGray' }
foreach ($d in $bakDirs) {
    $src = Join-Path $Comp $d
    $bi++
    Say-Item $bi $bakTotal "备份 $d"
    try { Copy-Item $src (Join-Path $Backup $d) -Recurse -Force -ErrorAction Stop; $backupOk++; L "  backed up dir: $d" }
    catch { $backupFail++; L "  BACKUP FAILED dir: $d -> $($_.Exception.Message)"; Say '         备份失败，该项将被跳过（不会删除）' 'Red' }
}
foreach ($f in $bakFiles) {
    $src = Join-Path $Comp $f
    $bi++
    Say-Item $bi $bakTotal "备份 $f"
    try { Copy-Item $src (Join-Path $Backup $f) -Force -ErrorAction Stop; $backupOk++; L "  backed up file: $f" }
    catch { $backupFail++; L "  BACKUP FAILED file: $f -> $($_.Exception.Message)" }
}
$updBackup = Join-Path $Backup 'updaters'
New-Item -ItemType Directory -Path $updBackup -Force | Out-Null
if (-not $AllowUpdate) {
    foreach ($u in $updaters) {
        $src = Join-Path $Ver $u
        if (Test-Path $src) {
            try { Copy-Item $src (Join-Path $updBackup $u) -Force -ErrorAction Stop; L "  backed up updater: $u" }
            catch { L "  BACKUP FAILED updater: $u" }
        }
    }
}

# ---------- 2. delete (only items whose backup succeeded) ----------
L '--- DELETE ---'
Say ''
Say '  >> 步骤 2/3：删除捆绑组件' 'Yellow'
$delOk = 0; $delFail = 0; $delSkip = 0; $delPartial = 0
$delTargets = @()
foreach ($d in $dirs)  { if (Test-Path (Join-Path $Comp $d)) { $delTargets += [pscustomobject]@{ Name = $d; IsDir = $true } } }
foreach ($f in $files) { if (Test-Path (Join-Path $Comp $f)) { $delTargets += [pscustomobject]@{ Name = $f; IsDir = $false } } }

$delTotal = $delTargets.Count
$di = 0
if ($delTotal -eq 0) { Say '  （捆绑组件已不存在，无需删除）' 'DarkGray' }
if ($delTotal -gt 0) { Kill-SogouProcs; Start-Sleep -Milliseconds 800 }

foreach ($t in $delTargets) {
    $di++
    $src = Join-Path $Comp $t.Name
    if (-not (Test-Path (Join-Path $Backup $t.Name))) {
        $delSkip++
        L "  skip (no backup): $($t.Name)"
        Say "         跳过 $($t.Name)（无备份，安全起见不删）" 'Yellow'
        continue
    }
    Say-Item $di $delTotal "删除 $($t.Name)"

    $err = $null
    try { Remove-Item $src -Recurse -Force -ErrorAction Stop } catch { $err = $_.Exception.Message }

    if (Test-Path $src) {
        L "  first try failed: $($t.Name) -> $err"
        Kill-SogouProcs
        Start-Sleep -Milliseconds 1200
        try { Remove-Item $src -Recurse -Force -ErrorAction Stop } catch { $err = $_.Exception.Message }
    }

    if (-not (Test-Path $src)) { $delOk++; L "  deleted: $($t.Name)"; continue }

    # A locked file blocks the recursive delete AND blocks renaming the folder
    # (NTFS refuses to rename a directory holding an unshared open handle).
    # So: delete everything that is deletable, leave only the locked leftovers.
    L "  falling back to best-effort removal: $($t.Name)"
    Say '         有文件被占用，改为逐个清理可删除的部分...' 'Yellow'
    $leftN = Remove-TreeBestEffort $src

    if (-not (Test-Path $src)) {
        $delOk++
        L "  deleted (best-effort): $($t.Name)"
        continue
    }

    $leftMB = Get-DirSizeMB $src
    $delPartial++
    L "  PARTIAL: $($t.Name) left $leftN file(s) / $leftMB MB | reason: $err"
    Say ("         仍被占用：剩 $leftN 个文件 / $leftMB MB，重启后再跑一次即可彻底清掉") 'Yellow'
}

# ---------- 3. deny execute on updaters/installer ----------
$execBlockOk = $null
Say ''
if ($AllowUpdate) {
    L '--- DENY EXECUTE: skipped (AllowUpdate mode, auto-update stays functional) ---'
    Say '  >> 步骤 3/3：保留升级通道（已跳过）' 'DarkGray'
    foreach ($u in $updaters) {
        $f = Join-Path $Ver $u
        if (-not (Test-Path $f)) { continue }
        try {
            $acl = Get-Acl $f
            $had = $false
            foreach ($r in @($acl.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and $_.IdentityReference -eq 'Everyone' -and -not $_.IsInherited })) {
                [void]$acl.RemoveAccessRule($r); $had = $true
            }
            if ($had) { Set-Acl -Path $f -AclObject $acl; L "  cleared old deny-execute: $u" }
        } catch { L "  clear failed: $u" }
    }
} else {
    L '--- DENY EXECUTE (updaters) ---'
    Say '  >> 步骤 3/3：阻断升级/安装程序' 'Yellow'
    $execBlockOk = $true
    $upList = @($updaters | Where-Object { Test-Path (Join-Path $Ver $_) })
    $ui = 0
    foreach ($u in $upList) {
        $f = Join-Path $Ver $u
        $ui++
        Say-Item $ui $upList.Count "阻断 $u"
        try { Set-DenyAcl $f 'ExecuteFile' $false; L "  deny-execute set: $u" }
        catch { L "  DENY EXEC FAILED: $u -> $($_.Exception.Message)"; $execBlockOk = $false; Say '         阻断失败' 'Red' }
    }
}

# ---------- 4. protect Components (deny write) ----------
L '--- PROTECT Components (deny write) ---'
Say '      · 锁定 Components 目录（拒绝写入）' 'White'
$protectOk = $false
try { Set-DenyAcl $Comp 'Write, Delete, DeleteSubdirectoriesAndFiles' $true; $protectOk = $true; L '  deny-write applied (inherited) - survives version upgrades' }
catch { L "  PROTECT FAILED -> $($_.Exception.Message)"; Say '         锁定失败（可能被杀毒软件拦截）' 'Red' }

# ---------- 5. restart cloud input if killed ----------
$cloud = Join-Path $Ver 'SogouCloud.exe'
$running = @(Get-SogouProcs | Where-Object { $_.Name -eq 'SogouCloud' }).Count -gt 0
if ((Test-Path $cloud) -and (-not $running)) {
    try { Start-Process -FilePath $cloud -WorkingDirectory $Ver -ErrorAction Stop; L '  SogouCloud restarted' }
    catch { L "  SogouCloud restart skipped: $($_.Exception.Message)" }
}

# ---------- 6. verify ----------
L '--- VERIFY ---'
Say '      · 校验结果' 'White'
$writeBlocked = $false
$probe = Join-Path $Comp '__probe.tmp'
try { [IO.File]::WriteAllText($probe,'x'); Remove-Item $probe -Force -ErrorAction SilentlyContinue; L '  WRITE TEST: still writable (BAD)' }
catch { $writeBlocked = $true; L '  WRITE TEST: blocked (GOOD)' }

$execBlocked = $null
if (-not $AllowUpdate) {
    $testExe = Join-Path $Ver 'PinyinUp.exe'
    if (Test-Path $testExe) {
        try { $p = Start-Process -FilePath $testExe -PassThru -ErrorAction Stop; Start-Sleep -Milliseconds 400; $p | Stop-Process -Force -ErrorAction SilentlyContinue; $execBlocked = $false; L '  EXEC TEST: ran (BAD)' }
        catch { $execBlocked = $true; L "  EXEC TEST: blocked (GOOD) -> $($_.Exception.Message.Split([char]10)[0])" }
    }
}

$coreOk = $true
$coreMissing = @()
foreach ($c in @('SogouTSF.dll','ImeFunc.dll','SGTool.exe')) {
    $f = Join-Path $Ver $c
    if (-not (Test-Path $f)) { $coreOk = $false; $coreMissing += $c }
    L ("  core {0,-14} {1}" -f $c, $(if (Test-Path $f) { 'OK' } else { 'MISSING' }))
}

$sizeAfter = Get-DirSizeMB $Comp
$freed = [math]::Round($sizeBefore - $sizeAfter, 1)

L '--- REMAINING in Components ---'
Get-ChildItem $Comp -ErrorAction SilentlyContinue | ForEach-Object {
    $sz = if ($_.PSIsContainer) { Get-DirSizeMB $_.FullName } else { [math]::Round($_.Length/1MB,1) }
    L ("  {0,-22} {1,8} MB" -f $_.Name, $sz)
}
L ("  Components total: {0} MB (was {1} MB)" -f $sizeAfter, $sizeBefore)
L '--- RUNNING SOGOU PROCS ---'
foreach ($x in (Get-SogouProcs)) { L "  $($x.Name)" }

# ---------- 7. summary ----------
$allOk = ($delFail -eq 0) -and ($backupFail -eq 0) -and $protectOk -and $writeBlocked -and $coreOk -and ($AllowUpdate -or ($execBlockOk -eq $true))
if ($allOk -and $delPartial -eq 0) { $verdict = '全部完成，无异常'; $vc = 'Green' }
elseif ($allOk) { $verdict = "已完成（$delPartial 项有占用残留，重启后重跑一次即可清干净）"; $vc = 'Yellow' }
else { $verdict = '部分项未完成，请看上面的红字'; $vc = 'Yellow' }

$delLine = "  删除捆绑组件   : {0} 项已删除 / {1} 项有残留 / {2} 项失败" -f $delOk, $delPartial, $delFail
if ($delSkip -gt 0) { $delLine += " / $delSkip 项跳过" }

$installState = if ($protectOk -and $writeBlocked) { '已锁定（捆绑组件装不进来）' } elseif ($protectOk) { '已设置，但校验未通过' } else { '锁定失败' }
$updateState  = if ($AllowUpdate) { '已保留（可正常自动升级）' } elseif ($execBlockOk -eq $true -and $execBlocked) { '已阻断（不再自动更新）' } elseif ($execBlockOk -eq $true) { '已阻断（未实测）' } else { '阻断失败' }
$coreState    = if ($coreOk) { '完好，打字不受影响' } else { '缺失：' + ($coreMissing -join ', ') }
$hint         = if ($delPartial -gt 0) { '有项因文件被占用只清了一部分，重启电脑后重跑一次即可清干净' }
                elseif ($AllowUpdate) { '搜狗整包升级后请重跑一次本脚本' }
                else { '想恢复自动更新：运行 3-restore.bat' }

$lines = @(
    '',
    '==========================================================',
    '  处理结果',
    '==========================================================',
    $delLine,
    ("  释放空间       : {0} MB" -f $freed),
    ("  备份位置       : {0}" -f $(if ($backupOk -gt 0) { 'backup\ 文件夹（与本脚本同目录）' } else { '本次无可备份项' })),
    ("  安装通道       : {0}" -f $installState),
    ("  升级通道       : {0}" -f $updateState),
    ("  输入法核心文件 : {0}" -f $coreState),
    ("  提示           : {0}" -f $hint),
    '==========================================================',
    ("  详细日志       : log.txt（与本脚本同目录）")
)

foreach ($ln in $lines) {
    if ($ln -match '^=+$' -or $ln -match '处理结果') { Say $ln 'Cyan' }
    elseif ($ln -match '失败|缺失') { Say $ln 'Red' }
    elseif ($ln -match '已锁定|完好|已保留|已阻断') { Say $ln 'Green' }
    else { Say $ln 'Gray' }
}
Say ''
Say ("  结果：{0}" -f $verdict) $vc
Say ''

foreach ($ln in $lines) { L $ln }
L ("  结果：{0}" -f $verdict)

# plain-text result for the outer .bat (UTF-8 without BOM so cmd "type" shows it correctly)
try {
    [IO.File]::WriteAllText($Result, (($lines + @('', "  结果：$verdict")) -join "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
} catch { }

L "DONE $(Get-Date -Format s) EXIT=$(if ($allOk) { 0 } else { 2 })"

if (-not $NoPause) {
    Say '  按回车键关闭此窗口...' 'DarkGray'
    [void](Read-Host)
}
if ($allOk) { exit 0 } else { exit 2 }
