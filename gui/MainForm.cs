using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SogouCleaner;

// 单页 Fluent 风格布局：状态卡片 → 日志 → 选项 → 操作。
// 规则：任务运行中禁用全部操作；无备份时禁用「还原」。
public sealed class MainForm : Form
{
  // 配色（Fluent 系统色）
  static readonly Color Accent = Color.FromArgb(0, 103, 192);
  static readonly Color AccentHover = Color.FromArgb(25, 118, 200);
  static readonly Color AccentDown = Color.FromArgb(0, 84, 156);
  static readonly Color CardBack = Color.FromArgb(247, 247, 249);
  static readonly Color CardBorder = Color.FromArgb(229, 229, 229);
  static readonly Color TextPrimary = Color.FromArgb(28, 28, 28);
  static readonly Color TextSecondary = Color.FromArgb(96, 96, 96);
  static readonly Color OkGreen = Color.FromArgb(22, 128, 56);
  static readonly Color WarnAmber = Color.FromArgb(157, 93, 0);
  static readonly Color ErrRed = Color.FromArgb(196, 43, 28);

  private const string UiFont = "Microsoft YaHei UI";

  private readonly Engine engine = new();
  private readonly StatusCard cardVersion = new("版本目录");
  private readonly StatusCard cardSize = new("Components 大小");
  private readonly StatusCard cardTargets = new("待清理组件");
  private readonly StatusCard cardState = new("更新 / 备份");
  private readonly RichTextBox txtLog = new();
  private readonly Label lblLogTitle = new();
  private readonly CheckBox chkKeepUpdate = new();
  private readonly Label lblHelp = new();
  private readonly Button btnClean = MakeButton("开始清理", true);
  private readonly Button btnRestore = MakeButton("还原", false);
  private readonly Button btnRefresh = MakeButton("重新检测", false);
  private readonly Label lblRunState = new();
  private readonly ProgressBar progress = new();
  private readonly ToolTip tip = new();
  private bool running;

  public MainForm()
  {
    // 布局全部手动按 DeviceDpi/96 缩放，避免高 DPI 下 WinForms 自动缩放与点数字体叠加导致控件装不下文字
    AutoScaleMode = AutoScaleMode.None;
    Text = "搜狗输入法组件清理";
    Font = new Font(UiFont, 9F);
    BackColor = Color.White;
    ClientSize = new Size(760, 540);
    MinimumSize = new Size(640, 460);
    StartPosition = FormStartPosition.CenterScreen;

    tip.BackColor = Color.FromArgb(250, 250, 250);
    tip.ForeColor = TextPrimary;

    // ---- 状态卡片 ----
    var cards = new[] { cardVersion, cardSize, cardTargets, cardState };
    foreach (var c in cards)
    {
      c.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
      Controls.Add(c);
    }

    // ---- 日志 ----
    lblLogTitle.Text = "处理日志";
    lblLogTitle.Location = new Point(12, 92);
    lblLogTitle.AutoSize = true;
    lblLogTitle.Font = new Font(UiFont, 9F, FontStyle.Bold);
    lblLogTitle.ForeColor = TextPrimary;
    lblLogTitle.BackColor = Color.Transparent;
    txtLog.Location = new Point(12, 114);
    txtLog.Size = new Size(736, 314);
    txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
    txtLog.ReadOnly = true;
    txtLog.BorderStyle = BorderStyle.FixedSingle;
    txtLog.BackColor = Color.FromArgb(251, 251, 251);
    txtLog.Font = new Font("Consolas", 9.5F);
    txtLog.WordWrap = false;
    txtLog.DetectUrls = false;
    Controls.Add(lblLogTitle);
    Controls.Add(txtLog);

    // ---- 选项 ----
    chkKeepUpdate.Text = "保留自动更新（推荐）";
    chkKeepUpdate.Checked = true;
    chkKeepUpdate.AutoSize = true;
    chkKeepUpdate.Location = new Point(12, 442);
    chkKeepUpdate.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
    chkKeepUpdate.ForeColor = TextPrimary;
    tip.SetToolTip(chkKeepUpdate,
        "勾选：清理可选组件并用 SogouComMgr -disableallcom 禁用它们，同时清理组件缓存；\r\n" +
        "不锁目录、不删更新器，搜狗仍可正常自动升级（升级后组件会回来，重跑一次即可）。\r\n" +
        "不勾选：备份后移除更新器（PinyinUp/SGDownload 等）与组件管理器，彻底断更。\r\n" +
        "两种模式都会移除 IChat（AI汪仔）/工具箱模块、关闭旺仔开关并拦截组件下载，可用「还原」恢复。");

    lblHelp.Text = "?";
    lblHelp.Font = new Font(UiFont, 9F, FontStyle.Bold);
    lblHelp.ForeColor = TextSecondary;
    lblHelp.AutoSize = true;
    lblHelp.Location = new Point(chkKeepUpdate.Right + 4, 444);
    lblHelp.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
    lblHelp.Cursor = Cursors.Hand;
    tip.SetToolTip(lblHelp,
        "「保留自动更新」决定步骤 2 的行为：\r\n" +
        "保留 = 保留 SogouComMgr.exe 与更新器，调用官方组件管理器禁用可选组件并清缓存；\r\n" +
        "断更 = 备份后删除上述更新器与组件管理器。\r\n" +
        "被输入法占用的文件会自动排入「重启后删除」队列，重启一次即彻底干净。");
    Controls.Add(chkKeepUpdate);
    Controls.Add(lblHelp);

    // ---- 操作行 ----
    btnClean.Location = new Point(628, 484);
    btnClean.Size = new Size(120, 36);
    btnClean.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
    btnClean.Click += (_, _) => Run(log => engine.Clean(chkKeepUpdate.Checked, log));

    btnRestore.Location = new Point(520, 484);
    btnRestore.Size = new Size(96, 36);
    btnRestore.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
    btnRestore.Click += (_, _) => Run(engine.Restore);

    btnRefresh.Location = new Point(12, 484);
    btnRefresh.Size = new Size(96, 36);
    btnRefresh.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
    btnRefresh.Click += (_, _) => RefreshStatus(true);

    lblRunState.Text = "就绪";
    lblRunState.AutoSize = true;
    lblRunState.ForeColor = TextSecondary;
    lblRunState.Location = new Point(120, 494);
    lblRunState.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

    progress.Style = ProgressBarStyle.Marquee;
    progress.MarqueeAnimationSpeed = 30;
    progress.Size = new Size(120, 4);
    progress.Location = new Point(120, 516);
    progress.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
    progress.Visible = false;

    Controls.AddRange([btnClean, btnRestore, btnRefresh, lblRunState, progress]);
    Load += (_, _) => { ApplyDpiScale(); RefreshStatus(); };
  }

  // Win11 圆角窗口
  [DllImport("dwmapi.dll")]
  private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

  protected override void OnHandleCreated(EventArgs e)
  {
    base.OnHandleCreated(e);
    try { int pref = 2; DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int)); } catch { }
  }

  private void ApplyDpiScale()
  {
    float s = DeviceDpi / 96f;
    MinimumSize = new Size((int)Math.Round(640 * s), (int)Math.Round(460 * s));
    var target = new Size((int)Math.Round(760 * s), (int)Math.Round(540 * s));
    if (ClientSize != target) ClientSize = target;
    LayoutUi();
  }

  protected override void OnDpiChanged(DpiChangedEventArgs e)
  {
    base.OnDpiChanged(e);
    float oldS = Math.Max(1, e.DeviceDpiOld) / 96f;
    float newS = Math.Max(1, e.DeviceDpiNew) / 96f;
    MinimumSize = new Size((int)Math.Round(640 * newS), (int)Math.Round(460 * newS));
    ClientSize = new Size(
        (int)Math.Round(ClientSize.Width * newS / oldS),
        (int)Math.Round(ClientSize.Height * newS / oldS));
    LayoutUi();
  }

  // 所有像素坐标按 96 DPI 逻辑尺寸书写，再由 DeviceDpi 统一缩放
  private void LayoutUi()
  {
    float s = DeviceDpi / 96f;
    int S(float v) => (int)Math.Round(v * s);
    int cw = ClientSize.Width, ch = ClientSize.Height;

    int gap = S(10), margin = S(12), top = S(14), cardH = S(66);
    int cardW = Math.Max(S(80), (cw - margin * 2 - gap * 3) / 4);
    var cards = new[] { cardVersion, cardSize, cardTargets, cardState };
    for (int i = 0; i < cards.Length; i++)
      cards[i].SetBounds(margin + i * (cardW + gap), top, cardW, cardH);

    lblLogTitle.Location = new Point(margin, S(92));
    txtLog.SetBounds(margin, S(114), cw - margin * 2, Math.Max(S(120), ch - S(226)));

    chkKeepUpdate.Location = new Point(margin, ch - S(98));
    lblHelp.Location = new Point(chkKeepUpdate.Right + S(4), ch - S(96));

    int btnH = S(36);
    btnRefresh.SetBounds(margin, ch - S(56), S(96), btnH);
    btnRestore.SetBounds(cw - S(240), ch - S(56), S(96), btnH);
    btnClean.SetBounds(cw - S(132), ch - S(56), S(120), btnH);

    lblRunState.Location = new Point(S(120), ch - S(46));
    progress.SetBounds(S(120), ch - S(24), S(120), Math.Max(3, S(4)));
  }

  protected override void OnClientSizeChanged(EventArgs e)
  {
    base.OnClientSizeChanged(e);
    LayoutUi();
  }

  private void RefreshStatus(bool announce = false)
  {
    if (running) return;
    var env = engine.Scan();
    btnClean.Enabled = env.Installed;
    btnRestore.Enabled = env.BackupExists;
    if (!env.Installed)
    {
      cardVersion.Value = "未检测到";
      cardVersion.ValueColor = ErrRed;
      cardSize.Value = cardTargets.Value = cardState.Value = "—";
      cardSize.ValueColor = cardTargets.ValueColor = cardState.ValueColor = TextSecondary;
      tip.SetToolTip(cardVersion, $"未找到目录：\r\n{Path.Combine(engine.Root, "Components")}");
      if (announce) AnnounceRefresh(env);
      return;
    }
    cardVersion.Value = Path.GetFileName(env.VersionDir) ?? "未识别";
    cardVersion.ValueColor = TextPrimary;
    cardSize.Value = $"{env.SizeMB} MB";
    cardSize.ValueColor = TextPrimary;
    cardTargets.Value = env.PresentTargets.Count == 0 ? "无（已清理）" : $"{env.PresentTargets.Count} 项";
    cardTargets.ValueColor = env.PresentTargets.Count == 0 ? OkGreen : WarnAmber;
    tip.SetToolTip(cardTargets,
        env.PresentTargets.Count == 0 ? "可选组件均已不存在" : "存在待清理项：\r\n" + string.Join("\r\n", env.PresentTargets));
    var (stateText, stateColor, stateTip) = StateSummary(env);
    cardState.Value = $"{stateText} / {(env.BackupExists ? "有备份" : "无备份")}";
    cardState.ValueColor = stateColor;
    tip.SetToolTip(cardState, stateTip);
    if (announce) AnnounceRefresh(env);
  }

  // 用户手动点「重新检测」后给出明确反馈：日志写结果 + 底部状态显示“检测完成”
  private void AnnounceRefresh(EnvInfo env)
  {
    lblRunState.Text = "检测完成";
    lblRunState.ForeColor = OkGreen;
    Log("", TextPrimary);
    Log($">> 重新检测 {DateTime.Now:HH:mm:ss}", Accent);
    if (!env.Installed)
    {
      Log("  未检测到搜狗输入法安装目录", WarnAmber);
    }
    else
    {
      var (stateText, _, _) = StateSummary(env);
      var version = Path.GetFileName(env.VersionDir) ?? "未识别";
      var targets = env.PresentTargets.Count == 0 ? "0 项（已清理）" : $"{env.PresentTargets.Count} 项";
      Log($"  版本 {version}，Components {env.SizeMB} MB，待清理 {targets}", TextPrimary);
      Log($"  更新通道 {stateText}，备份 {(env.BackupExists ? "有" : "无")}", TextPrimary);
    }
    Log("检测完成", OkGreen);
  }

  // 更新通道状态：旧版 ACL 锁定 / 已断更 / 可升级
  private static (string Text, Color Color, string Tip) StateSummary(EnvInfo env)
  {
    if (env.LegacyLocked)
      return ("旧版锁定", WarnAmber,
          "检测到旧版工具留下的权限锁定，会阻止搜狗升级与官方卸载。\r\n运行一次「开始清理」会自动解除并修复更新通道。");
    if (!env.UpdaterPresent || !env.ComMgrPresent)
      return ("已断更", TextPrimary,
          "未检测到升级器或组件管理器：\r\n可能是选择了彻底断更，或旧版清理删除了 SogouComMgr.exe。\r\n想恢复自动更新：点击「还原」或重新覆盖安装搜狗。");
    return ("可升级", OkGreen,
        "升级通道正常：\r\n保留 PinyinUp.exe 与 Components\\SogouComMgr.exe，\r\n且没有写入目录权限锁定。");
  }

  // 耗时操作放后台线程执行，UI 只负责显示日志
  private void Run(Func<Action<string>, OpResult> op)
  {
    SetRunning(true);
    txtLog.Clear();
    Task.Run(() =>
    {
      OpResult result;
      try { result = op(msg => Log(msg, ColorFor(msg))); }
      catch (Exception ex) { result = new OpResult(false, $"出错：{ex.Message}", []); }
      foreach (var line in result.Lines) Log(line, ColorFor(line));
      Log("");
      Log($"结果：{result.Verdict}", result.Success ? OkGreen : WarnAmber);
      BeginInvoke(() => SetRunning(false));
    });
  }

  // 按内容给日志行着色，保持纯文本无装饰
  private static Color ColorFor(string msg)
  {
    if (msg.StartsWith(">>")) return Accent;
    if (msg.Contains("失败") || msg.Contains("错误") || msg.Contains("异常") || msg.Contains("缺失")) return ErrRed;
    if (msg.Contains("已锁定") || msg.Contains("完好") || msg.Contains("已保留") ||
        msg.Contains("已阻断") || msg.Contains("已排入") || msg.Contains("已撤销") ||
        msg.Contains("已完成")) return OkGreen;
    return TextPrimary;
  }

  private void SetRunning(bool value)
  {
    running = value;
    btnClean.Enabled = btnRestore.Enabled = btnRefresh.Enabled = chkKeepUpdate.Enabled = !value;
    progress.Visible = value;
    lblRunState.Text = value ? "正在执行，请勿关闭窗口…" : "就绪";
    lblRunState.ForeColor = value ? Accent : TextSecondary;
    if (!value) RefreshStatus();
  }

  private void Log(string msg, Color? color = null)
  {
    if (InvokeRequired) { BeginInvoke(() => Log(msg, color)); return; }
    txtLog.SelectionStart = txtLog.TextLength;
    txtLog.SelectionLength = 0;
    txtLog.SelectionColor = color ?? TextPrimary;
    txtLog.AppendText(msg + "\r\n");
    txtLog.SelectionColor = TextPrimary;
    txtLog.ScrollToCaret();
  }

  // 创建扁平风格按钮：主按钮强调色，次按钮浅灰描边
  private static Button MakeButton(string text, bool primary)
  {
    var b = new Button
    {
      Text = text,
      FlatStyle = FlatStyle.Flat,
      ForeColor = primary ? Color.White : TextPrimary,
      BackColor = primary ? Accent : CardBack,
      Font = new Font(UiFont, 9.5F, primary ? FontStyle.Bold : FontStyle.Regular),
      Cursor = Cursors.Hand
    };
    if (primary)
    {
      b.FlatAppearance.BorderSize = 0;
      b.FlatAppearance.MouseOverBackColor = AccentHover;
      b.FlatAppearance.MouseDownBackColor = AccentDown;
    }
    else
    {
      b.FlatAppearance.BorderColor = CardBorder;
      b.FlatAppearance.MouseOverBackColor = Color.FromArgb(236, 236, 236);
    }
    b.EnabledChanged += (_, _) => b.ForeColor = !b.Enabled
        ? Color.FromArgb(160, 160, 160)
        : primary ? Color.White : TextPrimary;
    return b;
  }
}

// 状态卡片：小标题 + 加粗数值，可悬浮查看说明
internal sealed class StatusCard : Panel
{
  private readonly Label titleLabel;
  private readonly Label valueLabel;

  public StatusCard(string text)
  {
    titleLabel = new Label
    {
      Text = text,
      Font = new Font("Microsoft YaHei UI", 8.5F),
      ForeColor = TextSecondaryLookup,
      AutoSize = false,
      BackColor = Color.Transparent
    };
    valueLabel = new Label
    {
      Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold),
      ForeColor = TextPrimaryLookup,
      AutoSize = false,
      BackColor = Color.Transparent,
      Text = "—"
    };
    Controls.AddRange([titleLabel, valueLabel]);
    SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
  }

  // 静态色引用（避免与 MainForm 私有成员耦合）
  private static Color TextSecondaryLookup => Color.FromArgb(96, 96, 96);
  private static Color TextPrimaryLookup => Color.FromArgb(28, 28, 28);
  private static Color CardBackLookup => Color.FromArgb(247, 247, 249);
  private static Color CardBorderLookup => Color.FromArgb(229, 229, 229);

  [System.ComponentModel.Browsable(false)]
  [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
  public string Value
  {
    set => valueLabel.Text = value;
  }

  [System.ComponentModel.Browsable(false)]
  [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
  public Color ValueColor
  {
    set => valueLabel.ForeColor = value;
  }

  protected override void OnResize(EventArgs e)
  {
    base.OnResize(e);
    float s = DeviceDpi / 96f;
    int pad = (int)Math.Round(12 * s);
    titleLabel.SetBounds(pad, (int)Math.Round(8 * s), Width - pad * 2, (int)Math.Round(16 * s));
    valueLabel.SetBounds(pad, (int)Math.Round(28 * s), Width - pad * 2, (int)Math.Round(28 * s));
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
    float s = DeviceDpi / 96f;
    float r = 7 * s;
    var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
    using var path = Round(rect, r);
    using var back = new SolidBrush(CardBackLookup);
    using var pen = new Pen(CardBorderLookup);
    e.Graphics.FillPath(back, path);
    e.Graphics.DrawPath(pen, path);
  }

  private static GraphicsPath Round(RectangleF r, float radius)
  {
    var p = new GraphicsPath();
    p.AddArc(r.X, r.Y, radius * 2, radius * 2, 180, 90);
    p.AddArc(r.Right - radius * 2, r.Y, radius * 2, radius * 2, 270, 90);
    p.AddArc(r.Right - radius * 2, r.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
    p.AddArc(r.X, r.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
    p.CloseFigure();
    return p;
  }
}
