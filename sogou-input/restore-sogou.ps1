# Restore script: undo everything clean-sogou.ps1 did.
param(
    [string]$Root = 'C:\Program Files (x86)\SogouInput',
    [switch]$SkipAdminCheck,
    [switch]$NoPause
)

$ErrorActionPreference = 'Continue'
$Base   = Split-Path -Parent $MyInvocation.MyCommand.Path
$Log    = Join-Path $Base 'restore-log.txt'
$Backup = Join-Path $Base 'backup'
$Comp   = Join-Path $Root 'Components'

if (Test-Path $Log) { Remove-Item $Log -Force }
function L($m) { $m | Add-Content -Path $Log -Encoding UTF8 }
function Say($m, $c = 'Gray') { Write-Host $m -ForegroundColor $c }

Say ''
Say '==========================================================' 'Cyan'
Say '  Windows 输入法 · 还原（撤销清理）' 'Cyan'
Say '==========================================================' 'Cyan'
Say ''

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
L "ADMIN=$isAdmin"
if (-not $isAdmin -and -not $SkipAdminCheck) {
    L 'FATAL: not elevated'
    Say '  [失败] 需要管理员权限。请右键批处理文件，选择“以管理员身份运行”。' 'Red'
    if (-not $NoPause) { Say ''; Say '  按回车键关闭...' 'DarkGray'; [void](Read-Host) }
    exit 1
}

$VerDir = Get-ChildItem $Root -Directory -ErrorAction SilentlyContinue |
          Where-Object { $_.Name -match '^\d+(\.\d+){1,3}$' } |
          Sort-Object { try { [version]$_.Name } catch { [version]'0.0.0.0' } } -Descending |
          Select-Object -First 1
$Ver = if ($VerDir) { $VerDir.FullName } else { $null }
L "VERSION DIR=$Ver"

function Clear-DenyAcl($Path) {
    $acl = Get-Acl $Path
    $n = 0
    foreach ($r in @($acl.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and -not $_.IsInherited })) {
        [void]$acl.RemoveAccessRule($r); $n++
    }
    if ($n -gt 0) { Set-Acl -Path $Path -AclObject $acl }
    return $n
}

# ---------- 1. permissions ----------
Say '  >> 步骤 1/3：复原目录权限' 'Yellow'
L '--- REMOVE deny-write on Components ---'
$aclReset = 0
try { $aclReset += (Clear-DenyAcl $Comp); L ("  components: removed {0} deny rule(s)" -f $aclReset) }
catch { L "  FAILED -> $($_.Exception.Message)"; Say '         权限复原失败' 'Red' }

L '--- REMOVE deny-execute on updaters ---'
if ($Ver) {
    foreach ($u in @('PinyinUp.exe','Install64.exe')) {
        $f = Join-Path $Ver $u
        if (-not (Test-Path $f)) { continue }
        try { $n = Clear-DenyAcl $f; $aclReset += $n; L ("  {0}: removed {1} rule(s)" -f $u, $n) }
        catch { L "  FAILED: $u -> $($_.Exception.Message)" }
    }
}

# ---------- 1b. drop our own pending "delete at boot" entries ----------
# Without this, restoring right before a reboot would be undone by the queue.
$smKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager'
try {
    $pending = @((Get-ItemProperty -Path $smKey -Name PendingFileRenameOperations -ErrorAction SilentlyContinue).PendingFileRenameOperations)
    if ($pending.Count -ge 2 -and $null -ne $pending[0]) {
        $kept = New-Object System.Collections.Generic.List[string]
        $dropped = 0
        for ($i = 0; $i -lt $pending.Count; $i += 2) {
            $srcTag = [string]$pending[$i]
            # match on the install path itself: the entry may carry a system prefix such as "*1\??\"
            if ($srcTag -and ($srcTag.IndexOf($Root, [StringComparison]::OrdinalIgnoreCase) -ge 0)) { $dropped++; continue }
            $kept.Add($srcTag)
            if (($i + 1) -lt $pending.Count) { $kept.Add([string]$pending[$i + 1]) }
        }
        if ($dropped -gt 0) {
            Set-ItemProperty -Path $smKey -Name PendingFileRenameOperations -Value ([string[]]$kept.ToArray()) -Type MultiString
        }
        L "  pending reboot deletions removed: $dropped"
        if ($dropped -gt 0) { Say "     已撤销 $dropped 项排队中的重启删除，避免还原后又被删掉" 'Green' }
    }
} catch { L "  queue cleanup failed -> $($_.Exception.Message)" }

# ---------- 2. restore files ----------
Say ''
Say '  >> 步骤 2/3：拷回被删除的组件' 'Yellow'
L '--- RESTORE FILES ---'
$restored = 0; $restoreFail = 0
if (Test-Path $Backup) {
    $dirsToRestore = @(Get-ChildItem $Backup -Directory | Where-Object { $_.Name -ne 'updaters' })
    $filesToRestore = @(Get-ChildItem $Backup -File)
    $total = $dirsToRestore.Count + $filesToRestore.Count
    $i = 0
    foreach ($d in $dirsToRestore) {
        $i++
        Say ("  [{0}/{1}] 恢复 {2}" -f $i, $total, $d.Name) 'White'
        try { Copy-Item $d.FullName (Join-Path $Comp $d.Name) -Recurse -Force -ErrorAction Stop; $restored++; L "  restored dir: $($d.Name)" }
        catch { $restoreFail++; L "  FAILED dir: $($d.Name) -> $($_.Exception.Message)" }
    }
    foreach ($f in $filesToRestore) {
        $i++
        Say ("  [{0}/{1}] 恢复 {2}" -f $i, $total, $f.Name) 'White'
        try { Copy-Item $f.FullName (Join-Path $Comp $f.Name) -Force -ErrorAction Stop; $restored++; L "  restored file: $($f.Name)" }
        catch { $restoreFail++; L "  FAILED file: $($f.Name) -> $($_.Exception.Message)" }
    }
    $up = Join-Path $Backup 'updaters'
    if ((Test-Path $up) -and $Ver) {
        foreach ($f in (Get-ChildItem $up -File)) {
            try { Copy-Item $f.FullName (Join-Path $Ver $f.Name) -Force -ErrorAction Stop; $restored++; L "  restored updater: $($f.Name)" }
            catch { $restoreFail++; L "  FAILED updater: $($f.Name)" }
        }
    }
} else {
    L '  no backup folder found'
    Say '  [失败] 找不到 backup 目录，没有可还原的内容。' 'Red'
}

# ---------- 3. verify ----------
Say ''
Say '  >> 步骤 3/3：校验' 'Yellow'
L '--- VERIFY ---'
$writeOk = $false
$probe = Join-Path $Comp '__probe.tmp'
try { [IO.File]::WriteAllText($probe,'x'); Remove-Item $probe -Force -ErrorAction SilentlyContinue; $writeOk = $true; L '  WRITE TEST: writable (GOOD)' }
catch { L '  WRITE TEST: still blocked (BAD)' }

$execOk = $null
if ($Ver) {
    $testExe = Join-Path $Ver 'PinyinUp.exe'
    if (Test-Path $testExe) {
        try { $p = Start-Process -FilePath $testExe -PassThru -ErrorAction Stop; $p | Stop-Process -Force -ErrorAction SilentlyContinue; $execOk = $true; L '  EXEC TEST: runnable (GOOD)' }
        catch { $execOk = $false; L '  EXEC TEST: still blocked (BAD)' }
    }
}

$verdict = if (($restoreFail -eq 0) -and $writeOk -and ($execOk -ne $false)) { '全部还原完成' } else { '部分项未还原，请看上面的红字' }
$vc = if (($restoreFail -eq 0) -and $writeOk -and ($execOk -ne $false)) { 'Green' } else { 'Yellow' }

$lines = @(
    '',
    '==========================================================',
    '  还原结果',
    '==========================================================',
    ("  恢复文件       : {0} 项成功 / {1} 项失败" -f $restored, $restoreFail),
    ("  权限复原       : {0}" -f $(if ($writeOk -and $aclReset -ge 0) { '已完成（目录恢复可写）' } else { '未完成' })),
    ("  升级程序       : {0}" -f $(if ($execOk -eq $true) { '可正常执行' } elseif ($execOk -eq $false) { '仍被阻断' } else { '未检测到' })),
    '==========================================================',
    ("  详细日志       : restore-log.txt（与本脚本同目录）")
)
foreach ($ln in $lines) {
    if ($ln -match '^=+$' -or $ln -match '还原结果') { Say $ln 'Cyan' }
    elseif ($ln -match '失败|未完成|仍被阻断') { Say $ln 'Red' }
    elseif ($ln -match '已完成|可正常执行') { Say $ln 'Green' }
    else { Say $ln 'Gray' }
}
Say ''
Say ("  结果：{0}" -f $verdict) $vc
Say ''

foreach ($ln in $lines) { L $ln }
L ("  结果：{0}" -f $verdict)
L "DONE $(Get-Date -Format s)"

if (-not $NoPause) {
    Say '  按回车键关闭此窗口...' 'DarkGray'
    [void](Read-Host)
}
