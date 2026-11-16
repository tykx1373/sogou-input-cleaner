# Sogou Input bundled-software remover (reversible, idempotent, re-runnable after upgrade)
#   Default        : remove bundles + protect Components + block updater/installer execution
#   -AllowUpdate   : remove bundles + protect Components only (auto-update keeps working)
param(
    [switch]$AllowUpdate,
    [string]$Root = 'C:\Program Files (x86)\SogouInput',
    [switch]$SkipAdminCheck
)

$ErrorActionPreference = 'Continue'
$Base   = Split-Path -Parent $MyInvocation.MyCommand.Path
$Log    = Join-Path $Base 'log.txt'
$Backup = Join-Path $Base 'backup'
$Comp   = Join-Path $Root 'Components'

if (Test-Path $Log) { Remove-Item $Log -Force }
function L($m) { $m | Add-Content -Path $Log -Encoding UTF8 }

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
L "ADMIN=$isAdmin"
if (-not $isAdmin -and -not $SkipAdminCheck) { L 'FATAL: not elevated'; exit 1 }
if (-not (Test-Path $Comp)) { L 'FATAL: Components not found'; exit 1 }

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
if (-not $VerDir) { L 'FATAL: version dir not found'; exit 1 }
$Ver = $VerDir.FullName

L "START $(Get-Date -Format s)"
L "MODE=$(if ($AllowUpdate) { 'AllowUpdate (keep auto-update)' } else { 'Full (block updater)' })"
L "VERSION DIR=$Ver"
New-Item -ItemType Directory -Path $Backup -Force | Out-Null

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

# ---------- 1. backup ----------
L '--- BACKUP ---'
$dirs = @('game_center','biz_pdf','biz_center','isgpet','SogouFlash','systembeautify','PicFace','IChat','HandInput','AppBox')
foreach ($d in $dirs) {
    $src = Join-Path $Comp $d
    if (Test-Path $src) {
        try { Copy-Item $src (Join-Path $Backup $d) -Recurse -Force -ErrorAction Stop; L "  backed up dir: $d" }
        catch { L "  BACKUP FAILED dir: $d -> $($_.Exception.Message)" }
    }
}
$files = @('SogouComMgr.exe')
foreach ($f in $files) {
    $src = Join-Path $Comp $f
    if (Test-Path $src) {
        try { Copy-Item $src (Join-Path $Backup $f) -Force -ErrorAction Stop; L "  backed up file: $f" }
        catch { L "  BACKUP FAILED file: $f -> $($_.Exception.Message)" }
    }
}
$updaters = @('PinyinUp.exe','Install64.exe')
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

# ---------- 2. delete ----------
L '--- DELETE ---'
foreach ($d in $dirs) {
    $src = Join-Path $Comp $d
    if (-not (Test-Path $src)) { L "  skip (absent): $d"; continue }
    try { Remove-Item $src -Recurse -Force -ErrorAction Stop; L "  deleted dir: $d" }
    catch {
        L "  first try failed: $d -> retry after killing procs"
        Kill-SogouProcs
        Start-Sleep -Seconds 2
        try { Remove-Item $src -Recurse -Force -ErrorAction Stop; L "  deleted dir (retry): $d" }
        catch { L "  DELETE FAILED: $d -> $($_.Exception.Message)" }
    }
}
foreach ($f in $files) {
    $src = Join-Path $Comp $f
    if (Test-Path $src) {
        try { Remove-Item $src -Force -ErrorAction Stop; L "  deleted file: $f" }
        catch { L "  DELETE FAILED file: $f -> $($_.Exception.Message)" }
    }
}

# ---------- 3. deny execute on updaters/installer ----------
if ($AllowUpdate) {
    L '--- DENY EXECUTE: skipped (AllowUpdate mode, auto-update stays functional) ---'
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
    foreach ($u in $updaters) {
        $f = Join-Path $Ver $u
        if (-not (Test-Path $f)) { L "  skip (absent): $u"; continue }
        try { Set-DenyAcl $f 'ExecuteFile' $false; L "  deny-execute set: $u" }
        catch { L "  DENY EXEC FAILED: $u -> $($_.Exception.Message)" }
    }
}

# ---------- 4. protect Components (deny write) ----------
L '--- PROTECT Components (deny write) ---'
try { Set-DenyAcl $Comp 'Write, Delete, DeleteSubdirectoriesAndFiles' $true; L '  deny-write applied (inherited) - survives version upgrades' }
catch { L "  PROTECT FAILED -> $($_.Exception.Message)" }

# ---------- 5. restart cloud input if killed ----------
$cloud = Join-Path $Ver 'SogouCloud.exe'
$running = @(Get-SogouProcs | Where-Object { $_.Name -eq 'SogouCloud' }).Count -gt 0
if ((Test-Path $cloud) -and (-not $running)) {
    try { Start-Process -FilePath $cloud -WorkingDirectory $Ver -ErrorAction Stop; L '  SogouCloud restarted' }
    catch { L "  SogouCloud restart skipped: $($_.Exception.Message)" }
}

# ---------- 6. verify ----------
L '--- VERIFY ---'
$probe = Join-Path $Comp '__probe.tmp'
try { [IO.File]::WriteAllText($probe,'x'); Remove-Item $probe -Force -ErrorAction SilentlyContinue; L '  WRITE TEST: still writable (BAD)' }
catch { L '  WRITE TEST: blocked (GOOD)' }

if (-not $AllowUpdate) {
    $testExe = Join-Path $Ver 'PinyinUp.exe'
    if (Test-Path $testExe) {
        try { $p = Start-Process -FilePath $testExe -PassThru -ErrorAction Stop; Start-Sleep -Milliseconds 400; $p | Stop-Process -Force -ErrorAction SilentlyContinue; L '  EXEC TEST: ran (BAD)' }
        catch { L "  EXEC TEST: blocked (GOOD) -> $($_.Exception.Message.Split([char]10)[0])" }
    }
}

L '--- REMAINING in Components ---'
Get-ChildItem $Comp -ErrorAction SilentlyContinue | ForEach-Object {
    $sz = if ($_.PSIsContainer) { [math]::Round(((Get-ChildItem $_.FullName -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum)/1MB,1) } else { [math]::Round($_.Length/1MB,1) }
    L ("  {0,-22} {1,8} MB" -f $_.Name, $sz)
}
$tot = (Get-ChildItem $Comp -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
L ("  Components total: {0} MB" -f [math]::Round($tot/1MB,1))

L '--- CORE FILES INTACT ---'
foreach ($c in @('SogouTSF.dll','ImeFunc.dll','SogouCloud.exe','SGTool.exe')) {
    $f = Join-Path $Ver $c
    L ("  {0,-18} {1}" -f $c, $(if (Test-Path $f) { 'OK' } else { 'MISSING' }))
}
L '--- RUNNING SOGOU PROCS ---'
foreach ($x in (Get-SogouProcs)) { L "  $($x.Name)" }
L "DONE $(Get-Date -Format s)"
