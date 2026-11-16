# Restore script: undo everything clean-sogou.ps1 did.
param(
    [string]$Root = 'C:\Program Files (x86)\SogouInput',
    [switch]$SkipAdminCheck
)

$ErrorActionPreference = 'Continue'
$Base   = Split-Path -Parent $MyInvocation.MyCommand.Path
$Log    = Join-Path $Base 'restore-log.txt'
$Backup = Join-Path $Base 'backup'
$Comp   = Join-Path $Root 'Components'

if (Test-Path $Log) { Remove-Item $Log -Force }
function L($m) { $m | Add-Content -Path $Log -Encoding UTF8 }

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
L "ADMIN=$isAdmin"
if (-not $isAdmin -and -not $SkipAdminCheck) { L 'FATAL: not elevated'; exit 1 }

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

L '--- REMOVE deny-write on Components ---'
try { L ("  removed {0} deny rule(s)" -f (Clear-DenyAcl $Comp)) } catch { L "  FAILED -> $($_.Exception.Message)" }

L '--- REMOVE deny-execute on updaters ---'
if ($Ver) {
    foreach ($u in @('PinyinUp.exe','Install64.exe')) {
        $f = Join-Path $Ver $u
        if (-not (Test-Path $f)) { continue }
        try { L ("  {0}: removed {1} rule(s)" -f $u, (Clear-DenyAcl $f)) } catch { L "  FAILED: $u -> $($_.Exception.Message)" }
    }
}

L '--- RESTORE FILES ---'
if (Test-Path $Backup) {
    foreach ($d in (Get-ChildItem $Backup -Directory)) {
        if ($d.Name -eq 'updaters') { continue }
        $dst = Join-Path $Comp $d.Name
        try { Copy-Item $d.FullName $dst -Recurse -Force -ErrorAction Stop; L "  restored dir: $($d.Name)" }
        catch { L "  FAILED dir: $($d.Name) -> $($_.Exception.Message)" }
    }
    foreach ($f in (Get-ChildItem $Backup -File)) {
        try { Copy-Item $f.FullName (Join-Path $Comp $f.Name) -Force -ErrorAction Stop; L "  restored file: $($f.Name)" }
        catch { L "  FAILED file: $($f.Name)" }
    }
    $up = Join-Path $Backup 'updaters'
    if ((Test-Path $up) -and $Ver) {
        foreach ($f in (Get-ChildItem $up -File)) {
            try { Copy-Item $f.FullName (Join-Path $Ver $f.Name) -Force -ErrorAction Stop; L "  restored updater: $($f.Name)" }
            catch { L "  FAILED updater: $($f.Name)" }
        }
    }
} else { L '  no backup folder found' }

$tot = (Get-ChildItem $Comp -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
L ("  Components total now: {0} MB" -f [math]::Round($tot/1MB,1))
L "DONE $(Get-Date -Format s)"
