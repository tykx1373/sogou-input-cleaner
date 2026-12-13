using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace SogouCleaner;

public sealed record EnvInfo(
    bool Installed,
    string? VersionDir,
    double SizeMB,
    List<string> PresentTargets,
    bool BackupExists,
    bool Locked);

public sealed record OpResult(bool Success, string Verdict, List<string> Lines);

// 清理/还原核心逻辑，与 UI 完全解耦。
// 进度通过 log 回调输出；所有方法设计为可重复执行（幂等）。
public sealed class Engine
{
  public string Root { get; init; } = @"C:\Program Files (x86)\SogouInput";
  public string BackupDir { get; init; } = Path.Combine(AppContext.BaseDirectory, "backup");

  // 与文字输入无关的可选组件（目录）
  private static readonly string[] TargetDirs =
      ["game_center", "biz_pdf", "biz_center", "isgpet", "SogouFlash", "systembeautify", "PicFace", "IChat", "HandInput", "AppBox"];
  private static readonly string[] TargetFiles = ["SogouComMgr.exe"];
  private static readonly string[] Updaters = ["PinyinUp.exe", "Install64.exe"];
  private static readonly string[] CoreFiles = ["SogouTSF.dll", "ImeFunc.dll", "SGTool.exe"];

  private string Comp => Path.Combine(Root, "Components");
  private static readonly string SmKeyPath = @"SYSTEM\CurrentControlSet\Control\Session Manager";

  // ---------- 环境探测 ----------

  public EnvInfo Scan()
  {
    if (!Directory.Exists(Comp))
      return new EnvInfo(false, null, 0, [], Directory.Exists(BackupDir), false);

    var ver = FindVersionDir();
    var present = TargetDirs.Where(d => Directory.Exists(Path.Combine(Comp, d)))
        .Concat(TargetFiles.Where(f => File.Exists(Path.Combine(Comp, f))))
        .ToList();
    return new EnvInfo(true, ver, GetDirSizeMB(Comp), present,
        Directory.Exists(BackupDir) && Directory.EnumerateFileSystemEntries(BackupDir).Any(), CanWrite(Comp));
  }

  // 版本号命名的目录（升级后目录名会变，故动态定位）
  private string? FindVersionDir()
  {
    if (!Directory.Exists(Root)) return null;
    var byVer = Directory.EnumerateDirectories(Root)
        .Select(p => (Path: p, Name: Path.GetFileName(p)))
        .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, @"^\d+(\.\d+){1,3}$"))
        .OrderByDescending(x => Version.TryParse(x.Name, out var v) ? v : new Version(0, 0))
        .FirstOrDefault();
    if (byVer.Path != null) return byVer.Path;
    return Directory.EnumerateDirectories(Root)
        .FirstOrDefault(p => File.Exists(Path.Combine(p, "SogouCloud.exe")));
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

  private static void KillSogouProcs(Action<string> log)
  {
    foreach (var p in Process.GetProcesses())
    {
      try
      {
        var path = p.MainModule?.FileName;
        if (path != null && path.Contains("SogouInput", StringComparison.OrdinalIgnoreCase))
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

  // 移除路径上所有非继承的 Deny 规则（上次运行留下的锁定）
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

  // 给 Everyone 加一条 Deny 规则（先清掉旧的，保证幂等）
  private static void SetDenyAcl(string path, FileSystemRights rights, bool inherit)
  {
    var acl = GetAcl(path);
    acl.RemoveNonInheritedDeny();
    var flags = inherit ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None;
    acl.AddDeny(new SecurityIdentifier(WellKnownSidType.WorldSid, null), rights, flags);
    acl.Apply(path);
  }

  // 锁定 Components：拒绝新建内容（阻止组件被重新写入），但不拒绝删除，
  // 否则本工具自己的重跑和开机删除队列也会被挡住（Everyone 的 Deny 对 SYSTEM 同样生效）。
  private static void ProtectComponents(string path)
  {
    var acl = GetAcl(path);
    acl.RemoveNonInheritedDeny();
    var world = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
    acl.AddDeny(world, FileSystemRights.Write, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
    acl.AddDeny(world, FileSystemRights.Delete, InheritanceFlags.None);
    acl.Apply(path);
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

    log($"版本目录：{Path.GetFileName(ver)}");
    log($"运行模式：{(allowUpdate ? "保留升级（推荐）" : "彻底断更")}");
    double sizeBefore = GetDirSizeMB(Comp);

    // 1. 备份（先清掉上次运行留下的锁定，否则什么都删不动）
    log(">> 步骤 1/3：备份");
    int cleared = ClearDenyAcl(Comp);
    if (cleared > 0) log($"  已清除上次运行留下的 {cleared} 条权限限制");
    foreach (var u in Updaters) ClearDenyAcl(Path.Combine(ver, u));
    Directory.CreateDirectory(BackupDir);
    int backupOk = 0, backupFail = 0;
    foreach (var d in TargetDirs)
    {
      var src = Path.Combine(Comp, d);
      if (!Directory.Exists(src)) continue;
      log($"  备份 {d}");
      try { DirectoryCopy(src, Path.Combine(BackupDir, d)); backupOk++; }
      catch (Exception ex) { backupFail++; log($"  备份失败（该项将跳过不删）：{d} -> {ex.Message}"); }
    }
    foreach (var f in TargetFiles)
    {
      var src = Path.Combine(Comp, f);
      if (!File.Exists(src)) continue;
      try { File.Copy(src, Path.Combine(BackupDir, f), true); backupOk++; }
      catch { backupFail++; }
    }
    if (!allowUpdate)
    {
      var updDir = Path.Combine(BackupDir, "updaters");
      Directory.CreateDirectory(updDir);
      foreach (var u in Updaters)
      {
        var src = Path.Combine(ver, u);
        if (File.Exists(src)) try { File.Copy(src, Path.Combine(updDir, u), true); } catch { }
      }
    }
    if (backupOk == 0 && backupFail == 0) log("  （没有需要备份的项，可能已经清理过）");

    // 2. 删除（只删备份成功的项目）
    log(">> 步骤 2/3：删除可选组件");
    int delOk = 0, delPartial = 0, delSkip = 0;
    var leftovers = new List<string>();
    var targets = TargetDirs.Select(d => (Path: Path.Combine(Comp, d), Name: d, IsDir: true))
        .Concat(TargetFiles.Select(f => (Path: Path.Combine(Comp, f), Name: f, IsDir: false)))
        .Where(t => File.Exists(t.Path) || Directory.Exists(t.Path))
        .ToList();
    if (targets.Count > 0) { KillSogouProcs(log); Thread.Sleep(800); }
    foreach (var t in targets)
    {
      var bak = Path.Combine(BackupDir, t.Name);
      if (!Directory.Exists(bak) && !File.Exists(bak))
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

    // 2b. 残留项排入重启删除队列
    int queued = 0;
    if (leftovers.Count > 0)
    {
      queued = QueueRebootDelete(leftovers.Distinct(StringComparer.OrdinalIgnoreCase), log);
      if (queued > 0) log($"  已排入重启队列 {queued} 项：重启后自动清理干净，无需重跑");
    }

    // 3. 升级通道 + 目录锁定
    log(allowUpdate ? ">> 步骤 3/3：保留升级通道（已跳过阻断）" : ">> 步骤 3/3：阻断升级/安装程序");
    bool execOk = true;
    foreach (var u in Updaters)
    {
      var f = Path.Combine(ver, u);
      if (!File.Exists(f)) continue;
      try
      {
        if (allowUpdate) ClearDenyAcl(f);
        else SetDenyAcl(f, FileSystemRights.ExecuteFile, false);
      }
      catch (Exception ex) { execOk = false; log($"  处理 {u} 失败：{ex.Message}"); }
    }
    bool protectOk = false;
    try { ProtectComponents(Comp); protectOk = true; log("  已锁定 Components 目录（拒绝写入）"); }
    catch (Exception ex) { log($"  锁定失败（可能被杀毒软件拦截）：{ex.Message}"); }

    // 被结束的搜狗进程里若有云输入，重新拉起
    var cloud = Path.Combine(ver, "SogouCloud.exe");
    if (File.Exists(cloud) && Process.GetProcessesByName("SogouCloud").Length == 0)
      try { Process.Start(new ProcessStartInfo(cloud) { WorkingDirectory = ver }); } catch { }

    // 校验
    bool writeBlocked = !CanWrite(Comp);
    var coreMissing = CoreFiles.Where(c => !File.Exists(Path.Combine(ver, c))).ToList();
    double freed = Math.Round(sizeBefore - GetDirSizeMB(Comp), 1);

    lines.Add($"  删除可选组件 : {delOk} 项已删除 / {delPartial} 项有残留 / {delSkip} 项跳过");
    if (queued > 0) lines.Add($"  重启后自动清理 : {queued} 项已排入队列");
    lines.Add($"  释放空间     : {freed} MB");
    lines.Add($"  安装通道     : {(protectOk && writeBlocked ? "已锁定（组件无法重新写入）" : protectOk ? "已设置，但校验未通过" : "锁定失败")}");
    lines.Add($"  升级通道     : {(allowUpdate ? "已保留（可正常自动升级）" : execOk ? "已阻断（不再自动更新）" : "阻断失败")}");
    lines.Add($"  输入法核心   : {(coreMissing.Count == 0 ? "完好，打字不受影响" : "缺失：" + string.Join(", ", coreMissing))}");
    lines.Add($"  提示         : {(queued > 0 ? "重启电脑后剩余文件会自动消失" : allowUpdate ? "搜狗整包升级后请重跑一次" : "想恢复自动更新：点击「还原」")}");

    bool allOk = backupFail == 0 && protectOk && writeBlocked && coreMissing.Count == 0 && (allowUpdate || execOk);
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
    if (!Directory.Exists(BackupDir))
      return new OpResult(false, "找不到 backup 目录，没有可还原的内容。", []);
    var ver = FindVersionDir();

    log(">> 步骤 1/3：复原目录权限");
    int aclReset = ClearDenyAcl(Comp);
    log($"  Components：移除 {aclReset} 条限制");
    if (ver != null)
      foreach (var u in Updaters) aclReset += ClearDenyAcl(Path.Combine(ver, u));

    // 撤销本工具排入的重启删除，避免还原后开机又被删掉
    try
    {
      using var key = Registry.LocalMachine.OpenSubKey(SmKeyPath, true);
      if (key?.GetValue("PendingFileRenameOperations") is string[] pending && pending.Length >= 2)
      {
        var kept = new List<string>();
        int dropped = 0;
        for (int i = 0; i + 1 < pending.Length; i += 2)
        {
          if (pending[i].Contains(Root, StringComparison.OrdinalIgnoreCase)) { dropped++; continue; }
          kept.Add(pending[i]);
          kept.Add(pending[i + 1]);
        }
        if (dropped > 0) key.SetValue("PendingFileRenameOperations", kept.ToArray(), RegistryValueKind.MultiString);
        if (dropped > 0) log($"  已撤销 {dropped} 项排队中的重启删除");
      }
    }
    catch (Exception ex) { log($"  重启队列清理失败：{ex.Message}"); }

    log(">> 步骤 2/3：拷回被删除的组件");
    Directory.CreateDirectory(Comp);
    int restored = 0, restoreFail = 0;
    foreach (var d in Directory.EnumerateDirectories(BackupDir))
    {
      if (Path.GetFileName(d) == "updaters") continue;
      log($"  恢复 {Path.GetFileName(d)}");
      try { DirectoryCopy(d, Path.Combine(Comp, Path.GetFileName(d))); restored++; }
      catch (Exception ex) { restoreFail++; log($"  失败：{ex.Message}"); }
    }
    foreach (var f in Directory.EnumerateFiles(BackupDir))
    {
      try { File.Copy(f, Path.Combine(Comp, Path.GetFileName(f)), true); restored++; }
      catch { restoreFail++; }
    }
    var upd = Path.Combine(BackupDir, "updaters");
    if (ver != null && Directory.Exists(upd))
      foreach (var f in Directory.EnumerateFiles(upd))
        try { File.Copy(f, Path.Combine(ver, Path.GetFileName(f)), true); restored++; }
        catch { restoreFail++; }

    log(">> 步骤 3/3：校验");
    bool writeOk = CanWrite(Comp);
    lines.Add($"  恢复文件 : {restored} 项成功 / {restoreFail} 项失败");
    lines.Add($"  权限复原 : {(writeOk ? "已完成（目录恢复可写）" : "未完成")}");
    lines.Add($"  备份目录 : 已保留在 backup\\，如需彻底还原后可手动删除");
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

  public int RemoveNonInheritedDeny()
  {
    var rules = Security.GetAccessRules(true, false, typeof(SecurityIdentifier))
        .OfType<FileSystemAccessRule>()
        .Where(r => !r.IsInherited && r.AccessControlType == AccessControlType.Deny)
        .ToList();
    foreach (var r in rules) Security.RemoveAccessRule(r);
    return rules.Count;
  }

  public void AddDeny(SecurityIdentifier who, FileSystemRights rights, InheritanceFlags flags) =>
      Security.AddAccessRule(new FileSystemAccessRule(who, rights, flags, PropagationFlags.None, AccessControlType.Deny));

  public void Apply(string path)
  {
    if (Dir != null) new DirectoryInfo(path).SetAccessControl(Dir);
    else new FileInfo(path).SetAccessControl(File!);
  }
}
