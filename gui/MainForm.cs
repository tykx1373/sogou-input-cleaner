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
  private readonly StatusCard cardState = new("目录 / 备份");
  private readonly RichTextBox txtLog = new();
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
    var lblLogTitle = new Label
    {
      Text = "处理日志",
      Location = new Point(12, 92),
      AutoSize = true,
      Font = new Font(UiFont, 9F, FontStyle.Bold),
      ForeColor = TextPrimary,
      BackColor = Color.Transparent
    };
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
        "勾选：仅清理组件并锁定目录，搜狗仍可正常自动升级。\r\n" +
        "不勾选：额外禁止 PinyinUp.exe / Install64.exe 运行（彻底断更）。\r\n" +
        "两种模式都可随时用「还原」恢复。");

    lblHelp.Text = "?";
    lblHelp.Font = new Font(UiFont, 9F, FontStyle.Bold);
    lblHelp.ForeColor = TextSecondary;
    lblHelp.AutoSize = true;
    lblHelp.Location = new Point(chkKeepUpdate.Right + 4, 444);
    lblHelp.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
    lblHelp.Cursor = Cursors.Hand;
    tip.SetToolTip(lblHelp,
        "「保留自动更新」决定步骤 3 的行为：\r\n" +
        "保留 = 只删组件 + 锁定 Components 目录；\r\n" +
        "断更 = 再对升级程序加拒绝执行权限。\r\n" +
        "被输入法占用的 DLL 无法立即删除时，会自动排入\r\n" +
        "「重启后删除」队列，重启一次即彻底干净。");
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
    btnRefresh.Click += (_, _) => RefreshStatus();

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
    Load += (_, _) => RefreshStatus();
  }

  // Win11 圆角窗口
  [DllImport("dwmapi.dll")]
  private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

  protected override void OnHandleCreated(EventArgs e)
  {
    base.OnHandleCreated(e);
    try { int pref = 2; DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int)); } catch { }
  }

  // 卡片随窗口宽度等分
  protected override void OnClientSizeChanged(EventArgs e)
  {
    base.OnClientSizeChanged(e);
    const int gap = 10, margin = 12, top = 14, h = 66;
    int w = (ClientSize.Width - margin * 2 - gap * 3) / 4;
    var cards = new[] { cardVersion, cardSize, cardTargets, cardState };
    for (int i = 0; i < cards.Length; i++)
      cards[i].SetBounds(margin + i * (w + gap), top, w, h);
    txtLog.Width = ClientSize.Width - 24;
  }

  private void RefreshStatus()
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
    cardState.Value = $"{(env.Locked ? "未锁定" : "已锁定")} / {(env.BackupExists ? "有备份" : "无备份")}";
    cardState.ValueColor = env.Locked ? TextPrimary : OkGreen;
    tip.SetToolTip(cardState, env.Locked
        ? "Components 目录当前可写，清理后会加拒绝写入保护"
        : "Components 已被拒绝写入保护（上次清理生效）");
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
    if (msg.Contains("失败") || msg.Contains("错误")) return ErrRed;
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
    titleLabel.SetBounds(12, 8, Width - 24, 16);
    valueLabel.SetBounds(12, 28, Width - 24, 28);
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
    var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
    using var path = Round(r, 7);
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
