using System.Diagnostics;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace SogouCleaner;

public sealed record EnvInfo(
    bool Installed,
    string? VersionDir,
    double SizeMB,
    List<string> PresentTargets,
    bool BackupExists,
    bool LegacyLocked,
    bool UpdaterPresent,
    bool ComMgrPresent);

public sealed record OpResult(bool Success, string Verdict, List<string> Lines);

// 清理/还原核心逻辑，与 UI 完全解耦。
// 进度通过 log 回调输出；所有方法设计为可重复执行（幂等）。
// 不写目录 ACL 锁定：避免阻断搜狗升级和官方卸载。
// 保留更新模式依赖 SogouComMgr -disableallcom + 清理组件缓存来阻止组件回流。
public sealed class Engine
{
  public string Root { get; init; } = @"C:\Program Files (x86)\SogouInput";
  public string BackupDir { get; init; } = Path.Combine(AppContext.BaseDirectory, "backup");
  public string SettingsSubKey { get; init; } = @"Software\SogouInput";

  // 与文字输入无关的可选组件（目录）
  private static readonly string[] TargetDirs =
      ["game_center", "biz_pdf", "biz_center", "isgpet", "SogouFlash", "systembeautify", "PicFace", "IChat", "HandInput", "AppBox"];

  private const string ComMgrName = "SogouComMgr.exe";
  // 版本目录里的 AI 汪仔/工具箱/语音辅助模块（备份后可还原）
  private static readonly string[] VersionModules = ["SGSmartAssistant.exe", "SGSpeechManage.dll", "SogouToolkits.exe", "SogouToolkitsCore.dll"];
  // 彻底断更模式下移除的更新器文件；Install64.exe 保留给 IME 注册/修复使用
  private static readonly string[] UpdateFiles = ["PinyinUp.exe", "SGDownload.exe", "shiply.dll", "sogou_torrent.dll"];
  // 旧版工具曾对其写入拒绝执行 ACL 的文件（用于检测并清理遗留锁定）
  private static readonly string[] LegacyUpdaters = ["PinyinUp.exe", "Install64.exe"];
  private static readonly string[] CoreFiles = ["SogouTSF.dll", "ImeFunc.dll", "SGTool.exe"];
  private const string MetaVersionFile = ".version";
  private const string VersionModulesDir = "modules";
  private const string OldVersionsDir = "oldversions";
  private const string WangzaiBackupFile = "hkcu-wangzai.txt";
  // AI 汪仔相关开关（DWORD，0 = 关闭）：候选/图标/引导窗/AI 配图/潘多拉盒子
  private static readonly string[] WangzaiSwitches =
      ["CandWangzaiSwitch", "CandWangzaiIconSwitch", "EnableWangzaiGuideWnd", "EnableAiPicComp", "StatusPandoraSwitch"];
  private static readonly string[] FirewallRuleNames =
      ["SogouCleaner Block SGTool.exe", "SogouCleaner Block SogouComMgr.exe"];

  private string Comp => Path.Combine(Root, "Components");
  private static readonly string SmKeyPath = @"SYSTEM\CurrentControlSet\Control\Session Manager";

  private static string EnvDir(string name, Environment.SpecialFolder fallback)
  {
    var v = Environment.GetEnvironmentVariable(name);
    return string.IsNullOrWhiteSpace(v) ? Environment.GetFolderPath(fallback) : v;
  }

  private static string ProgramDataDir => EnvDir("ProgramData", Environment.SpecialFolder.CommonApplicationData);
  private static string RoamingDir => EnvDir("APPDATA", Environment.SpecialFolder.ApplicationData);
  private static string LocalDir => EnvDir("LOCALAPPDATA", Environment.SpecialFolder.LocalApplicationData);

  private static string TempDir
  {
    get
    {
      var v = Environment.GetEnvironmentVariable("TEMP");
      return string.IsNullOrWhiteSpace(v) ? Path.GetTempPath() : v;
    }
  }

  // ---------- 环境探测 ----------

  public EnvInfo Scan()
  {
    bool backup = HasBackup();
    if (!Directory.Exists(Comp))
      return new EnvInfo(false, null, 0, [], backup, false, false, false);

    var ver = FindVersionDir();
    var present = TargetDirs.Where(d => Directory.Exists(Path.Combine(Comp, d))).ToList();
    if (ver != null)
    {
      present.AddRange(VersionModules.Where(m => File.Exists(Path.Combine(ver, m))));
      present.AddRange(GetOldVersionDirs(ver).Select(d => "旧版 " + Path.GetFileName(d)));
    }
    return new EnvInfo(true, ver, GetDirSizeMB(Comp), present, backup,
        HasLegacyLock(ver),
        ver != null && File.Exists(Path.Combine(ver, "PinyinUp.exe")),
        File.Exists(Path.Combine(Comp, ComMgrName)));
  }

  private bool HasBackup()
  {
    try
    {
      return Directory.Exists(BackupDir) &&
             Directory.EnumerateFileSystemEntries(BackupDir).Any(p => Path.GetFileName(p) != MetaVersionFile);
    }
    catch { return false; }
  }

  private bool HasLegacyLock(string? ver)
  {
    if (HasDenyAcl(Comp)) return true;
    if (ver == null) return false;
    return LegacyUpdaters.Any(u => HasDenyAcl(Path.Combine(ver, u)));
  }

  private static bool HasDenyAcl(string path)
  {
    if (!Directory.Exists(path) && !File.Exists(path)) return false;
    try { return GetAcl(path).HasNonInheritedDeny(); }
    catch { return false; }
  }

  // 定位当前版本目录：优先注册表 Version，其次卸载项，再次按版本号取最新，最后按特征文件兜底
  private string? FindVersionDir()
  {
    if (!Directory.Exists(Root)) return null;
    foreach (var name in GetRegistryVersionNames())
    {
      var dir = Path.Combine(Root, name);
      if (Directory.Exists(dir)) return dir;
    }
    return FindNewestVersionDir();
  }

  private string? FindNewestVersionDir()
  {
    var byVer = Directory.EnumerateDirectories(Root)
        .Select(p => (Path: p, Name: Path.GetFileName(p)))
        .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, @"^\d+(\.\d+){1,3}$"))
        .OrderByDescending(x => Version.TryParse(x.Name, out var v) ? v : new Version(0, 0))
        .FirstOrDefault();
    if (byVer.Path != null) return byVer.Path;
    return Directory.EnumerateDirectories(Root)
        .FirstOrDefault(p => File.Exists(Path.Combine(p, "SogouCloud.exe")));
  }

  // 从 SogouInput 注册表与卸载项读取“当前版本”目录名（仅当安装路径与 Root 一致时采信）
  private List<string> GetRegistryVersionNames()
  {
    var names = new List<string>();
    var rootFull = Path.GetFullPath(Root).TrimEnd('\\');
    foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
    {
      try
      {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = baseKey.OpenSubKey(@"SOFTWARE\SogouInput");
        if (key != null)
        {
          var installPath = key.GetValue(null) as string;
          var sameRoot = string.IsNullOrWhiteSpace(installPath) ||
                         string.Equals(Path.GetFullPath(installPath).TrimEnd('\\'), rootFull, StringComparison.OrdinalIgnoreCase);
          if (sameRoot && key.GetValue("Version") is string ver && !string.IsNullOrWhiteSpace(ver))
          {
            var n = ver.Trim();
            if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
          }
        }
        foreach (var sub in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Sogou Input",
                                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Sogou Input" })
        {
          using var ukey = baseKey.OpenSubKey(sub);
          if (ukey == null) continue;
          var us = ukey.GetValue("UninstallString") as string;
          if (string.IsNullOrWhiteSpace(us) || !us.Contains(rootFull, StringComparison.OrdinalIgnoreCase)) continue;
          if (ukey.GetValue("DisplayVersion") is string dv && !string.IsNullOrWhiteSpace(dv) &&
              Directory.Exists(Path.Combine(Root, dv.Trim())))
          {
            var n = dv.Trim();
            if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
          }
          var m = System.Text.RegularExpressions.Regex.Match(us,
              System.Text.RegularExpressions.Regex.Escape(rootFull) + @"\\(\d+(?:\.\d+){1,3})\\", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
          if (m.Success)
          {
            var n = m.Groups[1].Value;
            if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
          }
        }
      }
      catch { }
    }
    return names;
  }

  // 保护当前版本：注册表/卸载项/最新版本号/仍在运行的进程所在版本；其余带 Sogou 特征的版本号目录判为旧版
  private List<string> GetOldVersionDirs(string currentVerDir)
  {
    var protectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileName(currentVerDir) };
    foreach (var n in GetRegistryVersionNames()) protectedNames.Add(n);
    var newest = FindNewestVersionDir();
    if (newest != null) protectedNames.Add(Path.GetFileName(newest));

    try
    {
      foreach (var p in Process.GetProcesses())
      {
        try
        {
          var path = p.MainModule?.FileName;
          if (path != null && path.StartsWith(Root, StringComparison.OrdinalIgnoreCase))
          {
            var rel = path.Substring(Root.Length).TrimStart('\\');
            var first = rel.Split(Path.DirectorySeparatorChar, 2)[0];
            if (System.Text.RegularExpressions.Regex.IsMatch(first, @"^\d+(\.\d+){1,3}$"))
              protectedNames.Add(first);
          }
        }
        catch { }
        finally { p.Dispose(); }
      }
    }
    catch { }

    try
    {
      return Directory.EnumerateDirectories(Root)
          .Select(p => (Path: p, Name: Path.GetFileName(p)))
          .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, @"^\d+(\.\d+){1,3}$"))
          .Where(x => !protectedNames.Contains(x.Name))
          .Where(x => IsSogouVersionDir(x.Path))
          .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
          .Select(x => x.Path)
          .ToList();
    }
    catch { return []; }
  }

  // 目录内至少有一个搜狗版本特征，避免误删名称恰好是版本号的无关目录
  private static bool IsSogouVersionDir(string dir)
  {
    foreach (var f in new[] { "SogouCloud.exe", "SGTool.exe", "SogouTSF.dll", "Resource.dll", "ImeFunc.dll", "PinyinUp.exe" })
      if (File.Exists(Path.Combine(dir, f))) return true;
    return Directory.Exists(Path.Combine(dir, "Uninstall"));
  }

  // ---------- 基础工具 ----------

  private static double GetDirSizeMB(string path)
  {
    long sum = 0;
    try
    {
      foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        try { sum += new FileInfo(f).Length; } catch { }
    }
    catch { }
    return Math.Round(sum / 1048576.0, 1);
  }

  private static bool CanWrite(string dir)
  {
    var probe = Path.Combine(dir, "__probe.tmp");
    try { File.WriteAllText(probe, "x"); File.Delete(probe); return true; }
    catch { return false; }
  }

  // 输入法保活链路进程不结束，避免语言栏掉线
  private static readonly string[] KeepAliveProcs = ["SogouSvc", "SogouImeBroker", "SogouPY"];

  private void KillSogouProcs(Action<string> log)
  {
    foreach (var p in Process.GetProcesses())
    {
      try
      {
        var path = p.MainModule?.FileName;
        if (path != null && path.StartsWith(Root, StringComparison.OrdinalIgnoreCase) &&
            !KeepAliveProcs.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase))
        {
          p.Kill(true);
          log($"  已结束进程 {p.ProcessName} ({p.Id})");
        }
      }
      catch { /* 无权限或已退出，忽略 */ }
      finally { p.Dispose(); }
    }
  }

  private static FileSystemAclExtensionsAdapter GetAcl(string path) =>
      Directory.Exists(path) ? FileSystemAclExtensionsAdapter.Of(new DirectoryInfo(path).GetAccessControl())
                             : FileSystemAclExtensionsAdapter.Of(new FileInfo(path).GetAccessControl());

  // 移除路径上所有非继承的 Deny 规则（旧版工具留下的锁定）
  private static int ClearDenyAcl(string path)
  {
    if (!Directory.Exists(path) && !File.Exists(path)) return 0;
    try
    {
      var acl = GetAcl(path);
      int n = acl.RemoveNonInheritedDeny();
      if (n > 0) acl.Apply(path);
      return n;
    }
    catch { return 0; }
  }

  // 尽量删：先删所有文件，再从深到浅删空目录，最后删根。返回删不掉的文件数。
  private static int RemoveTreeBestEffort(string path)
  {
    foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
      try { File.Delete(f); } catch { }
    var dirs = Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories)
        .OrderByDescending(d => d.Length).ToList();
    foreach (var d in dirs)
      try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
    try { Directory.Delete(path, true); } catch { }
    if (!Directory.Exists(path)) return 0;
    try { return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Count(); } catch { return 0; }
  }

  private static void DirectoryCopy(string src, string dst)
  {
    Directory.CreateDirectory(dst);
    foreach (var f in Directory.EnumerateFiles(src))
      File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
    foreach (var d in Directory.EnumerateDirectories(src))
      DirectoryCopy(d, Path.Combine(dst, Path.GetFileName(d)));
  }

  private static List<string> TopFiles(string dir, string pattern)
  {
    try
    {
      return Directory.EnumerateFiles(dir, pattern)
          .Select(Path.GetFileName)
          .Where(n => !string.IsNullOrEmpty(n))
          .Select(n => n!)
          .Distinct(StringComparer.OrdinalIgnoreCase)
          .ToList();
    }
    catch { return []; }
  }

  // 把删不掉的项排入开机删除队列（SMSS 在任何程序加载前处理，重启一次即彻底干净）
  private static int QueueRebootDelete(IEnumerable<string> paths, Action<string> log)
  {
    try
    {
      using var key = Registry.LocalMachine.OpenSubKey(SmKeyPath, true)
          ?? throw new InvalidOperationException("无法打开 Session Manager 项");
      var list = new List<string>((key.GetValue("PendingFileRenameOperations") as string[] ?? []));
      if (list.Count % 2 != 0) list.Add("");
      int added = 0;
      foreach (var p in paths)
      {
        var tag = @"\??\" + p;
        if (list.Contains(tag)) continue;
        list.Add(tag); // 删除 = 目标为空串的 (源, 目标) 对
        list.Add("");
        added++;
      }
      if (added > 0) key.SetValue("PendingFileRenameOperations", list.ToArray(), RegistryValueKind.MultiString);
      return added;
    }
    catch (Exception ex)
    {
      log($"  排入重启队列失败：{ex.Message}");
      return 0;
    }
  }

  // 撤销本工具留在重启队列里的删除项（按目录前缀匹配）
  private static int PurgeQueuedDeletes(string root, Action<string> log)
  {
    try
    {
      using var readKey = Registry.LocalMachine.OpenSubKey(SmKeyPath, false);
      if (readKey?.GetValue("PendingFileRenameOperations") is not string[] pending || pending.Length < 2)
        return 0;

      var kept = new List<string>();
      int dropped = 0;
      for (int i = 0; i + 1 < pending.Length; i += 2)
      {
        if (pending[i].Contains(root, StringComparison.OrdinalIgnoreCase)) { dropped++; continue; }
        kept.Add(pending[i]);
        kept.Add(pending[i + 1]);
      }
      if (dropped == 0) return 0;

      using var writeKey = Registry.LocalMachine.OpenSubKey(SmKeyPath, true)
          ?? throw new InvalidOperationException("无法打开 Session Manager 项");
      if (kept.Count == 0) writeKey.DeleteValue("PendingFileRenameOperations", false);
      else writeKey.SetValue("PendingFileRenameOperations", kept.ToArray(), RegistryValueKind.MultiString);
      return dropped;
    }
    catch (Exception ex) { log($"  重启队列清理失败：{ex.Message}"); }
    return 0;
  }

  // 调用官方组件管理器禁用全部可选组件，写入 ComponentConfig.ini（避免组件被自动下载回来）
  private static void RestoreFromBackupIfMissing(string backup, string target, Action<string> log, string label)
  {
    if (File.Exists(target) || !File.Exists(backup)) return;
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(target)!);
      File.Copy(backup, target, true);
      log($"  已从备份恢复 {label}（修复更新通道）");
    }
    catch (Exception ex) { log($"  恢复 {label} 失败：{ex.Message}"); }
  }

  private static bool DisableAllComponents(string compDir, Action<string> log)
  {
    var comMgr = Path.Combine(compDir, ComMgrName);
    if (!File.Exists(comMgr)) return false;
    try
    {
      var psi = new ProcessStartInfo(comMgr)
      {
        Arguments = "-disableallcom",
        WorkingDirectory = compDir,
        UseShellExecute = false,
        CreateNoWindow = true
      };
      using var proc = Process.Start(psi);
      if (proc == null) return false;
      if (!proc.WaitForExit(15000))
      {
        try { proc.Kill(true); } catch { }
        log("  组件管理器禁用超时，继续清理");
        return false;
      }
      if (proc.ExitCode == 0)
      {
        log("  已通过 SogouComMgr -disableallcom 禁用全部可选组件");
        return true;
      }
      log($"  组件管理器返回代码 {proc.ExitCode}，继续清理");
    }
    catch (Exception ex) { log($"  禁用组件失败（仍会删除目录）：{ex.Message}"); }
    return false;
  }

  // ---------- AI 汪仔开关 / 组件下载拦截 ----------

  // 关闭 HKCU 下的 AI 汪仔开关；首次写入前把原值备份到 backup\hkcu-wangzai.txt，还原时恢复
  private int SetWangzaiSwitches(Action<string> log)
  {
    var bakFile = Path.Combine(BackupDir, WangzaiBackupFile);
    try
    {
      using var key = Registry.CurrentUser.CreateSubKey(SettingsSubKey, true);
      if (key == null) return -1;

      if (!File.Exists(bakFile))
      {
        var backupLines = new List<string>();
        foreach (var name in WangzaiSwitches)
        {
          var v = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
          if (v == null) { backupLines.Add($"{name}\t-\t"); continue; }
          var kind = key.GetValueKind(name);
          if (kind == RegistryValueKind.DWord)
            backupLines.Add($"{name}\tD\t{Convert.ToInt32(v).ToString(CultureInfo.InvariantCulture)}");
          else if (kind == RegistryValueKind.String)
            backupLines.Add($"{name}\tS\t{Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToString(v) ?? ""))}");
        }
        Directory.CreateDirectory(BackupDir);
        File.WriteAllLines(bakFile, backupLines);
      }

      int changed = 0, skipped = 0;
      foreach (var name in WangzaiSwitches)
      {
        var v = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (v != null)
        {
          var kind = key.GetValueKind(name);
          if (kind != RegistryValueKind.DWord && kind != RegistryValueKind.String) { skipped++; continue; }
          if (kind == RegistryValueKind.DWord && Convert.ToInt32(v) == 0) continue;
        }
        key.SetValue(name, 0, RegistryValueKind.DWord);
        changed++;
      }
      log(skipped > 0 ? $"  已关闭 AI 汪仔开关 {changed} 项（{skipped} 项非 DWORD 类型已跳过）"
          : changed > 0 ? $"  已关闭 AI 汪仔开关 {changed} 项（候选/图标/引导窗/AI配图/潘多拉）"
          : "  AI 汪仔开关已全部为关闭状态");
      return changed;
    }
    catch (Exception ex) { log($"  写入 AI 汪仔开关失败：{ex.Message}"); return -1; }
  }

  private void RestoreWangzaiSwitches(Action<string> log)
  {
    var bakFile = Path.Combine(BackupDir, WangzaiBackupFile);
    if (!File.Exists(bakFile)) return;
    try
    {
      int restored = 0;
      using var key = Registry.CurrentUser.CreateSubKey(SettingsSubKey, true);
      if (key != null)
      {
        foreach (var line in File.ReadAllLines(bakFile))
        {
          var parts = line.Split('\t');
          if (parts.Length < 3) continue;
          var name = parts[0];
          var kind = parts[1];
          var data = parts[2];
          if (kind == "-") { key.DeleteValue(name, false); restored++; }
          else if (kind == "D") { key.SetValue(name, int.Parse(data, CultureInfo.InvariantCulture), RegistryValueKind.DWord); restored++; }
          else if (kind == "S") { key.SetValue(name, Encoding.UTF8.GetString(Convert.FromBase64String(data)), RegistryValueKind.String); restored++; }
        }
      }
      File.Delete(bakFile);
      log($"  已恢复 AI 汪仔相关开关 {restored} 项");
    }
    catch (Exception ex) { log($"  恢复 AI 汪仔开关失败：{ex.Message}"); }
  }

  private static bool RunNetsh(string args)
  {
    try
    {
      var psi = new ProcessStartInfo("netsh.exe", args)
      {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
      };
      using var p = Process.Start(psi);
      if (p == null) return false;
      if (!p.WaitForExit(15000)) { try { p.Kill(true); } catch { } return false; }
      return p.ExitCode == 0;
    }
    catch { return false; }
  }

  private static int DeleteFirewallRules()
  {
    int removed = 0;
    foreach (var name in FirewallRuleNames)
      if (RunNetsh($"advfirewall firewall delete rule name=\"{name}\"")) removed++;
    return removed;
  }

  // 仅拦截组件下载通道（SGTool/SogouComMgr 出站），不动 PinyinUp/Install64 的升级通道
  private int AddFirewallRules(string ver, bool withComMgr, Action<string> log)
  {
    DeleteFirewallRules();
    var rules = new List<(string Name, string Program)>
    {
      ("SogouCleaner Block SGTool.exe", Path.Combine(ver, "SGTool.exe"))
    };
    if (withComMgr) rules.Add(("SogouCleaner Block SogouComMgr.exe", Path.Combine(Comp, ComMgrName)));
    int added = 0;
    foreach (var (name, prog) in rules)
    {
      if (!File.Exists(prog)) continue;
      if (RunNetsh($"advfirewall firewall add rule name=\"{name}\" dir=out action=block program=\"{prog}\" enable=yes profile=any"))
        added++;
    }
    if (added > 0)
      log($"  已添加 {added} 条组件下载拦截规则（仅拦截 SGTool/SogouComMgr 出站，不影响 PinyinUp 更新）");
    else
      log("  未能添加组件下载拦截规则（可能被安全软件拦截），组件仍可能被自动拉回");
    return added;
  }

  // ---------- 清理 ----------

  public OpResult Clean(bool allowUpdate, Action<string> log)
  {
    var lines = new List<string>();
    var env = Scan();
    if (!env.Installed)
      return new OpResult(false, $"未找到目录：{Comp}", []);
    var ver = env.VersionDir;
    if (ver == null)
      return new OpResult(false, "无法识别版本目录，已中止，未做任何修改。", []);

    var verName = Path.GetFileName(ver);
    var oldDirs = GetOldVersionDirs(ver);
    double oldSizeBefore = oldDirs.Sum(GetDirSizeMB);
    log($"版本目录：{verName}");
    if (oldDirs.Count > 0) log($"发现旧版本目录：{string.Join("、", oldDirs.Select(Path.GetFileName))}");
    log($"运行模式：{(allowUpdate ? "保留升级（推荐）" : "彻底断更")}");
    double sizeBefore = GetDirSizeMB(Comp);

    // 1. 备份（先清掉旧版工具留下的权限锁定与排队删除，避免互相干扰）
    log(">> 步骤 1/3：备份");
    int cleared = ClearDenyAcl(Comp);
    foreach (var u in LegacyUpdaters) cleared += ClearDenyAcl(Path.Combine(ver, u));
    if (cleared > 0) log($"  已解除旧版留下的 {cleared} 条权限限制");
    int unqueued = PurgeQueuedDeletes(Root, log);
    if (unqueued > 0) log($"  已撤销上次排队的 {unqueued} 项重启删除");

    Directory.CreateDirectory(BackupDir);
    var metaPath = Path.Combine(BackupDir, MetaVersionFile);
    bool sameVersionBackup = false;
    try { sameVersionBackup = File.Exists(metaPath) && File.ReadAllText(metaPath).Trim() == verName; }
    catch { }

    int backupOk = 0, backupFail = 0, cacheBackupFail = 0;
    foreach (var d in TargetDirs)
    {
      var src = Path.Combine(Comp, d);
      if (!Directory.Exists(src)) continue;
      log($"  备份 {d}");
      try { DirectoryCopy(src, Path.Combine(BackupDir, d)); backupOk++; }
      catch (Exception ex) { backupFail++; log($"  备份失败（该项将跳过不删）：{d} -> {ex.Message}"); }
    }

    // 组件管理器与建议列表（断更模式会删除 SogouComMgr.exe；保留更新模式可能用它从备份修复）
    var comMgr = Path.Combine(Comp, ComMgrName);
    var metaFiles = new List<string>();
    if (File.Exists(comMgr)) metaFiles.Add(ComMgrName);
    metaFiles.AddRange(TopFiles(Comp, "SuggList*.ini"));
    foreach (var f in metaFiles)
    {
      try { File.Copy(Path.Combine(Comp, f), Path.Combine(BackupDir, f), true); backupOk++; }
      catch (Exception ex)
      {
        if (f != ComMgrName || !allowUpdate) backupFail++;
        log($"  备份失败（该项将跳过不删）：{f} -> {ex.Message}");
      }
    }

    // ComponentConfig.ini：同版本重复运行时保留首次（启用态）备份，避免把已禁用的配置覆盖进去
    var cfg = Path.Combine(Comp, "ComponentConfig.ini");
    var cfgBak = Path.Combine(BackupDir, "ComponentConfig.ini");
    if (File.Exists(cfg) && (!sameVersionBackup || !File.Exists(cfgBak)))
    {
      try { File.Copy(cfg, cfgBak, true); backupOk++; }
      catch (Exception ex)
      {
        backupFail++;
        log($"  备份失败（将跳过禁用组件步骤）：ComponentConfig.ini -> {ex.Message}");
      }
    }

    // 组件缓存（ProgramData/Roaming/Local 下的 SogouInput\Components 与 %TEMP%\*.scpf）
    var cacheRoot = Path.Combine(BackupDir, "caches");
    var cacheDirs = new List<(string Src, string Bak)>();
    foreach (var (src, bak) in new[]
    {
      (Path.Combine(ProgramDataDir, "SogouInput", "Components"), Path.Combine(cacheRoot, "programdata")),
      (Path.Combine(RoamingDir, "SogouInput", "Components"), Path.Combine(cacheRoot, "roaming")),
      (Path.Combine(LocalDir, "SogouInput", "Components"), Path.Combine(cacheRoot, "local")),
    })
    {
      if (!Directory.Exists(src)) continue;
      try { DirectoryCopy(src, bak); backupOk++; cacheDirs.Add((src, bak)); }
      catch { cacheBackupFail++; log($"  缓存备份失败（将跳过该项）：{src}"); }
    }
    var tempScpf = new List<(string Src, string Bak)>();
    try
    {
      foreach (var f in Directory.EnumerateFiles(TempDir, "*.scpf"))
      {
        var bak = Path.Combine(cacheRoot, "temp", Path.GetFileName(f));
        try { Directory.CreateDirectory(Path.GetDirectoryName(bak)!); File.Copy(f, bak, true); backupOk++; tempScpf.Add((f, bak)); }
        catch { cacheBackupFail++; }
      }
    }
    catch { }

    // 断更模式：备份更新器后再移除（保留更新模式不动它们）
    if (!allowUpdate)
    {
      var updDir = Path.Combine(BackupDir, "updaters");
      Directory.CreateDirectory(updDir);
      foreach (var u in UpdateFiles)
      {
        var src = Path.Combine(ver, u);
        if (!File.Exists(src)) continue;
        try { File.Copy(src, Path.Combine(updDir, u), true); backupOk++; }
        catch (Exception ex) { backupFail++; log($"  备份失败（该项将跳过不删）：{u} -> {ex.Message}"); }
      }
    }

    // AI 汪仔/工具箱/语音辅助模块（版本目录）
    var modDir = Path.Combine(BackupDir, VersionModulesDir);
    Directory.CreateDirectory(modDir);
    foreach (var m in VersionModules)
    {
      var src = Path.Combine(ver, m);
      if (!File.Exists(src)) continue;
      try { File.Copy(src, Path.Combine(modDir, m), true); backupOk++; }
      catch (Exception ex) { backupFail++; log($"  备份失败（该项将跳过不删）：{m} -> {ex.Message}"); }
    }

    // 过往版本目录（备份到 backup\oldversions\<版本号>）
    if (oldDirs.Count > 0)
    {
      var oldBakDir = Path.Combine(BackupDir, OldVersionsDir);
      Directory.CreateDirectory(oldBakDir);
      foreach (var od in oldDirs)
      {
        var name = Path.GetFileName(od);
        log($"  备份旧版本 {name}");
        try { DirectoryCopy(od, Path.Combine(oldBakDir, name)); backupOk++; }
        catch (Exception ex) { backupFail++; log($"  备份失败（旧版本将跳过不删）：{name} -> {ex.Message}"); }
      }
    }

    try { File.WriteAllText(metaPath, verName); } catch { }
    if (backupOk == 0 && backupFail == 0) log("  （没有需要备份的项，可能已经清理过）");

    // 保留更新模式：旧版误删或上次断更删掉的组件管理器/更新器若在备份里，先补回去，修复升级通道
    if (allowUpdate)
    {
      RestoreFromBackupIfMissing(Path.Combine(BackupDir, ComMgrName), comMgr, log, ComMgrName);
      foreach (var u in UpdateFiles)
        RestoreFromBackupIfMissing(Path.Combine(BackupDir, "updaters", u), Path.Combine(ver, u), log, u);
      RestoreFromBackupIfMissing(cfgBak, cfg, log, "ComponentConfig.ini");
    }

    // 2. 禁用并删除可选组件
    log(">> 步骤 2/3：禁用组件并删除可选组件");
    int delOk = 0, delPartial = 0, delSkip = 0;
    var leftovers = new List<string>();
    var targets = new List<(string Path, string Name, bool IsDir, string Bak)>();
    foreach (var d in TargetDirs)
    {
      var p = Path.Combine(Comp, d);
      if (Directory.Exists(p)) targets.Add((p, d, true, Path.Combine(BackupDir, d)));
    }
    foreach (var f in TopFiles(Comp, "SuggList*.ini"))
      targets.Add((Path.Combine(Comp, f), f, false, Path.Combine(BackupDir, f)));
    foreach (var m in VersionModules)
    {
      var p = Path.Combine(ver, m);
      if (File.Exists(p)) targets.Add((p, m, false, Path.Combine(BackupDir, VersionModulesDir, m)));
    }
    foreach (var od in oldDirs)
    {
      var name = Path.GetFileName(od);
      if (Directory.Exists(od)) targets.Add((od, name, true, Path.Combine(BackupDir, OldVersionsDir, name)));
    }
    if (!allowUpdate)
    {
      if (File.Exists(comMgr)) targets.Add((comMgr, ComMgrName, false, Path.Combine(BackupDir, ComMgrName)));
      if (File.Exists(cfg)) targets.Add((cfg, "ComponentConfig.ini", false, cfgBak));
      foreach (var u in UpdateFiles)
      {
        var p = Path.Combine(ver, u);
        if (File.Exists(p)) targets.Add((p, u, false, Path.Combine(BackupDir, "updaters", u)));
      }
    }

    if (targets.Count > 0) { KillSogouProcs(log); Thread.Sleep(800); }

    // 仅在 ComponentConfig.ini 有可用备份时改写，保证可还原
    if (File.Exists(cfg) && File.Exists(cfgBak)) DisableAllComponents(Comp, log);
    foreach (var t in targets)
    {
      if (!Directory.Exists(t.Bak) && !File.Exists(t.Bak))
      {
        delSkip++;
        log($"  跳过 {t.Name}（无备份，安全起见不删）");
        continue;
      }
      log($"  删除 {t.Name}");
      try
      {
        if (t.IsDir) Directory.Delete(t.Path, true); else File.Delete(t.Path);
        delOk++;
        continue;
      }
      catch { }
      KillSogouProcs(log);
      Thread.Sleep(1200);
      try
      {
        if (t.IsDir) Directory.Delete(t.Path, true); else File.Delete(t.Path);
        delOk++;
        continue;
      }
      catch { }
      if (!t.IsDir) { delPartial++; leftovers.Add(t.Path); continue; }
      // 输入法 DLL 被注入到每个 GUI 进程，占用文件既挡删除也挡改名，逐个尽力删
      log($"  {t.Name} 有文件被占用，逐个清理可删除的部分…");
      int left = RemoveTreeBestEffort(t.Path);
      if (left == 0) { delOk++; continue; }
      delPartial++;
      leftovers.AddRange(Directory.EnumerateFiles(t.Path, "*", SearchOption.AllDirectories));
      // SMSS 按队列顺序处理，非空目录删不掉，故子目录（深→浅）必须排在父目录之前
      foreach (var sd in Directory.EnumerateDirectories(t.Path, "*", SearchOption.AllDirectories)
               .OrderByDescending(d => d.Length))
        leftovers.Add(sd);
      leftovers.Add(t.Path);
      log($"  仍被占用：剩 {left} 个文件");
    }

    // 清理已备份的组件缓存
    int cacheOk = 0, cacheFail = 0;
    foreach (var (src, _) in cacheDirs)
    {
      try { Directory.Delete(src, true); cacheOk++; }
      catch { cacheFail++; }
    }
    foreach (var (src, _) in tempScpf)
    {
      try { File.Delete(src); cacheOk++; }
      catch { cacheFail++; }
    }
    if (cacheOk + cacheFail > 0) log($"  清理组件缓存：成功 {cacheOk} 项 / 失败 {cacheFail} 项");
    if (cacheBackupFail > 0) log($"  有 {cacheBackupFail} 项缓存因备份失败未清理");

    // 2b. 残留项排入重启删除队列
    int queued = 0;
    if (leftovers.Count > 0)
    {
      queued = QueueRebootDelete(leftovers.Distinct(StringComparer.OrdinalIgnoreCase), log);
      if (queued > 0) log($"  已排入重启队列 {queued} 项：重启后自动清理干净，无需重跑");
    }

    // 2c. 关闭 AI 汪仔开关，并拦截组件下载通道（保留 PinyinUp/Install64 更新）
    int wangzaiChanged = SetWangzaiSwitches(log);
    int fwAdded = AddFirewallRules(ver, allowUpdate && File.Exists(comMgr), log);

    // 被结束的搜狗进程里若有云输入，重新拉起
    var cloud = Path.Combine(ver, "SogouCloud.exe");
    if (File.Exists(cloud) && Process.GetProcessesByName("SogouCloud").Length == 0)
      try { Process.Start(new ProcessStartInfo(cloud) { WorkingDirectory = ver }); } catch { }

    // 3. 校验
    log(">> 步骤 3/3：校验");
    var coreMissing = CoreFiles.Where(c => !File.Exists(Path.Combine(ver, c))).ToList();
    bool updaterPresent = File.Exists(Path.Combine(ver, "PinyinUp.exe"));
    bool comMgrPresent = File.Exists(comMgr);
    bool writeOk = CanWrite(Comp);
    int oldRemoved = oldDirs.Count(d => !Directory.Exists(d));
    double oldFreed = Math.Round(oldSizeBefore - oldDirs.Where(Directory.Exists).Sum(GetDirSizeMB), 1);
    double freed = Math.Round(sizeBefore - GetDirSizeMB(Comp) + oldFreed, 1);
    bool updateChannelOk = allowUpdate ? (updaterPresent && comMgrPresent) : (!updaterPresent && !comMgrPresent);

    lines.Add($"  删除可选组件 : {delOk} 项已删除 / {delPartial} 项有残留 / {delSkip} 项跳过");
    if (oldDirs.Count > 0)
      lines.Add($"  清理旧版本   : {oldRemoved} 个已删除" + (oldRemoved < oldDirs.Count ? $" / {oldDirs.Count - oldRemoved} 个有残留" : "") + $"（约 {oldFreed} MB）");
    if (cacheOk + cacheFail > 0) lines.Add($"  清理组件缓存 : {cacheOk} 项成功" + (cacheFail > 0 ? $" / {cacheFail} 项失败" : ""));
    if (queued > 0) lines.Add($"  重启后自动清理 : {queued} 项已排入队列");
    lines.Add($"  释放空间     : {freed} MB");
    lines.Add($"  组件管理器   : {(comMgrPresent ? "已保留（供升级调用）" : "已移除")}");
    lines.Add($"  升级通道     : {(allowUpdate
        ? updateChannelOk ? "已保留（可正常自动升级）" : "异常（缺少 PinyinUp.exe 或 SogouComMgr.exe）"
        : updateChannelOk ? "已移除更新器（不再自动更新）" : "异常（更新器或组件管理器仍存在）")}");
    lines.Add($"  目录写入     : {(writeOk ? "正常（未写入权限锁定）" : "不可写")}");
    lines.Add($"  AI汪仔开关   : {(wangzaiChanged < 0 ? "写入失败" : wangzaiChanged > 0 ? $"已关闭 {wangzaiChanged} 项" : "保持关闭")}");
    lines.Add($"  组件拦截     : {(fwAdded > 0 ? $"已添加 {fwAdded} 条出站拦截规则" : "未添加（不影响清理）")}");
    lines.Add($"  输入法核心   : {(coreMissing.Count == 0 ? "完好，打字不受影响" : "缺失：" + string.Join(", ", coreMissing))}");
    if (allowUpdate && !updateChannelOk)
      lines.Add("  修复建议     : 未找到可用备份，请运行一次搜狗官方安装包覆盖修复");
    lines.Add($"  提示         : {(queued > 0 ? "重启电脑后剩余文件会自动消失"
        : allowUpdate ? "搜狗整包升级后组件会回来，请重跑一次" : "想恢复自动更新：点击「还原」")}");

    bool allOk = backupFail == 0 && writeOk && coreMissing.Count == 0 && updateChannelOk && wangzaiChanged >= 0;
    string verdict = !allOk ? "部分项未完成，请看上方日志"
        : delPartial == 0 ? "全部完成，无异常"
        : queued > 0 ? $"已完成（{queued} 项已排入重启队列，重启后自动清理干净）"
        : $"已完成（{delPartial} 项被占用有残留，重启后重跑一次即可清干净）";
    return new OpResult(allOk, verdict, lines);
  }

  // ---------- 还原 ----------

  public OpResult Restore(Action<string> log)
  {
    var lines = new List<string>();
    if (!HasBackup())
      return new OpResult(false, "找不到 backup 目录，没有可还原的内容。", []);
    var ver = FindVersionDir();

    log(">> 步骤 1/3：复原权限");
    int aclReset = ClearDenyAcl(Comp);
    if (ver != null)
      foreach (var u in LegacyUpdaters) aclReset += ClearDenyAcl(Path.Combine(ver, u));
    log($"  解除权限限制：{aclReset} 条");

    // 撤销本工具排入的重启删除，避免还原后开机又被删掉
    int dropped = PurgeQueuedDeletes(Root, log);
    if (dropped > 0) log($"  已撤销 {dropped} 项排队中的重启删除");

    log(">> 步骤 2/3：拷回被删除的组件与缓存");
    Directory.CreateDirectory(Comp);
    int restored = 0, restoreFail = 0;
    foreach (var d in Directory.EnumerateDirectories(BackupDir))
    {
      var name = Path.GetFileName(d);
      if (name == "updaters" || name == "caches" || name == VersionModulesDir || name == OldVersionsDir) continue;
      log($"  恢复 {name}");
      try { DirectoryCopy(d, Path.Combine(Comp, name)); restored++; }
      catch (Exception ex) { restoreFail++; log($"  失败：{ex.Message}"); }
    }
    foreach (var f in Directory.EnumerateFiles(BackupDir))
    {
      var fileName = Path.GetFileName(f);
      if (fileName == MetaVersionFile || fileName == WangzaiBackupFile) continue;
      try { File.Copy(f, Path.Combine(Comp, fileName), true); restored++; }
      catch { restoreFail++; }
    }
    var upd = Path.Combine(BackupDir, "updaters");
    if (ver != null && Directory.Exists(upd))
      foreach (var f in Directory.EnumerateFiles(upd))
      {
        log($"  恢复更新器 {Path.GetFileName(f)}");
        try { File.Copy(f, Path.Combine(ver, Path.GetFileName(f)), true); restored++; }
        catch (Exception ex) { restoreFail++; log($"  失败：{ex.Message}"); }
      }
    var modDir = Path.Combine(BackupDir, VersionModulesDir);
    if (ver != null && Directory.Exists(modDir))
      foreach (var f in Directory.EnumerateFiles(modDir))
      {
        log($"  恢复模块 {Path.GetFileName(f)}");
        try { File.Copy(f, Path.Combine(ver, Path.GetFileName(f)), true); restored++; }
        catch (Exception ex) { restoreFail++; log($"  失败：{ex.Message}"); }
      }
    var oldBak = Path.Combine(BackupDir, OldVersionsDir);
    if (Directory.Exists(oldBak))
      foreach (var d in Directory.EnumerateDirectories(oldBak))
      {
        var name = Path.GetFileName(d);
        log($"  恢复旧版本 {name}");
        try { DirectoryCopy(d, Path.Combine(Root, name)); restored++; }
        catch (Exception ex) { restoreFail++; log($"  失败：{ex.Message}"); }
      }

    // 恢复组件缓存
    var cacheRoot = Path.Combine(BackupDir, "caches");
    if (Directory.Exists(cacheRoot))
    {
      foreach (var (bak, dst) in new[]
      {
        (Path.Combine(cacheRoot, "programdata"), Path.Combine(ProgramDataDir, "SogouInput", "Components")),
        (Path.Combine(cacheRoot, "roaming"), Path.Combine(RoamingDir, "SogouInput", "Components")),
        (Path.Combine(cacheRoot, "local"), Path.Combine(LocalDir, "SogouInput", "Components")),
      })
      {
        if (!Directory.Exists(bak)) continue;
        try { DirectoryCopy(bak, dst); restored++; }
        catch { restoreFail++; }
      }
      var tempBak = Path.Combine(cacheRoot, "temp");
      if (Directory.Exists(tempBak))
        foreach (var f in Directory.EnumerateFiles(tempBak))
        {
          try { File.Copy(f, Path.Combine(TempDir, Path.GetFileName(f)), true); restored++; }
          catch { restoreFail++; }
        }
    }

    // 恢复 AI 汪仔开关并移除组件下载拦截规则
    RestoreWangzaiSwitches(log);
    int fwRemoved = DeleteFirewallRules();
    if (fwRemoved > 0) log($"  已移除组件下载拦截规则 {fwRemoved} 条");

    log(">> 步骤 3/3：校验");
    bool writeOk = CanWrite(Comp);
    bool updaterBack = ver != null && File.Exists(Path.Combine(ver, "PinyinUp.exe"));
    bool comMgrBack = File.Exists(Path.Combine(Comp, ComMgrName));
    lines.Add($"  恢复文件 : {restored} 项成功 / {restoreFail} 项失败");
    lines.Add($"  权限复原 : {(writeOk ? "已完成（目录恢复可写）" : "未完成")}");
    lines.Add($"  升级通道 : {(comMgrBack && updaterBack ? "已恢复（可正常更新）" : "部分文件缺失，可覆盖安装搜狗修复")}");
    lines.Add("  备份目录 : 已保留在 backup\\，如需彻底还原后可手动删除");
    bool allOk = restoreFail == 0 && writeOk;
    return new OpResult(allOk, allOk ? "全部还原完成" : "部分项未还原，请看上方日志", lines);
  }
}

// FileSystemAccessRule 封装：DirectorySecurity/FileSecurity 公共基类的薄包装
internal sealed class FileSystemAclExtensionsAdapter
{
  private FileSystemAclExtensionsAdapter(DirectorySecurity? dir, FileSecurity? file) { Dir = dir; File = file; }
  private DirectorySecurity? Dir { get; }
  private FileSecurity? File { get; }

  public static FileSystemAclExtensionsAdapter Of(DirectorySecurity d) => new(d, null);
  public static FileSystemAclExtensionsAdapter Of(FileSecurity f) => new(null, f);

  private FileSystemSecurity Security => (FileSystemSecurity?)Dir ?? File!;

  private List<FileSystemAccessRule> NonInheritedDeny() =>
      Security.GetAccessRules(true, false, typeof(SecurityIdentifier))
          .OfType<FileSystemAccessRule>()
          .Where(r => !r.IsInherited && r.AccessControlType == AccessControlType.Deny)
          .ToList();

  public bool HasNonInheritedDeny() => NonInheritedDeny().Count > 0;

  public int RemoveNonInheritedDeny()
  {
    var rules = NonInheritedDeny();
    foreach (var r in rules) Security.RemoveAccessRule(r);
    return rules.Count;
  }

  public void Apply(string path)
  {
    if (Dir != null) new DirectoryInfo(path).SetAccessControl(Dir);
    else new FileInfo(path).SetAccessControl(File!);
  }
}
