# 搜狗输入法 · 捆绑组件清理器

> 一个可回滚的 Windows 脚本：删掉搜狗输入法塞进来的游戏中心、PDF、桌面宠物、AI 助手等捆绑功能，并**阻止它们被自动装回来**——同时保留拼音输入、云候选、词库、皮肤、语音等真正影响打字体验的部分。

[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-blue)](https://github.com/)
[![PowerShell](https://img.shields.io/badge/PowerShell-5.1%2B-5391FE)](https://github.com/)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)

---

## 问题是什么

搜狗输入法安装后会在 `C:\Program Files (x86)\SogouInput\Components` 下放十几个和打字毫无关系的模块，合计约 150 MB：

| 目录 | 实际是什么 |
|---|---|
| `game_center` | 游戏中心 |
| `biz_pdf` | PDF 组件 |
| `biz_center` | **扩展功能管理中心 + 菜单安装器（捆绑安装的总闸）** |
| `isgpet` | 桌面宠物 |
| `SogouFlash` | 闪拍 |
| `systembeautify` | 系统美化 |
| `PicFace` | 表情贴纸 |
| `IChat` | AI 助手 |
| `HandInput` | 手写输入 |
| `AppBox` | 应用盒子 |
| `SogouComMgr.exe` | 扩展功能管理器 |

**手动删掉没用**：`Components` 目录对普通用户是只读的，搜狗通过 `SogouSvc`（以 `LocalSystem` 运行的系统服务）绕过权限把组件重新写回去。所以要同时解决两件事——删掉实体 + 断掉通道。

---

## 原理

| 手段 | 效果 |
|---|---|
| 备份后删除捆绑子目录 | 移除功能实体 |
| 对 `Components` 加 `Everyone` 拒绝写入 ACL | `Everyone` 包含 `SYSTEM`，系统服务同样写不进去，组件包无法落盘 |
| （可选）对 `PinyinUp.exe` / `Install64.exe` 加拒绝执行 ACL | 断掉自动升级链路，文件本身不破坏、签名校验不受影响 |

**为什么防护能扛住升级**：搜狗升级会新建一个 `17.x.x.xxxx` 版本目录，但 `Components` 是原地共用、不随版本重建的。所以锁定它之后，新版本依然塞不进东西。

**为什么"保留升级"是可行的**：让你打字更准的是本地词库模型（55 个 `.bin`，约 25 MB）和云候选，走的是独立通道，与程序版本号无关。程序升级主要带来兼容性修复（值得留）和推广组件（不想留）。本项目的推荐模式就是：**升级照常，捆绑照挡**。

---

## 使用

### 方式一：双击（推荐）

1. 下载本仓库（`Code` → `Download ZIP`，或 `git clone`）
2. 双击对应 `.bat`，UAC 弹窗点「是」
3. 提权窗口跑完后**会停在原地显示结果摘要**，读完按回车关闭

| 文件 | 模式 | 适合谁 |
|---|---|---|
| `1-clean-keep-update.bat` | 删捆绑 + 锁 `Components`，**自动更新保持可用** | 大多数人（推荐） |
| `2-clean-block-update.bat` | 上一档 + 拒绝执行 `PinyinUp.exe` / `Install64.exe` | 确定长期不想动版本的人 |
| `3-restore.bat` | 一键回滚：权限复原 + 文件拷回 | 反悔时用 |

### 跑完你会看到什么

不是黑窗口一闪而过。提权窗口会停在结果面板上，按回车才关：

```text
==========================================================
  处理结果
==========================================================
  删除捆绑组件   : 11 项成功 / 0 项失败 / 0 项跳过
  释放空间       : 144.6 MB
  备份位置       : backup\ 文件夹（与本脚本同目录）
  安装通道       : 已锁定（捆绑组件装不进来）
  升级通道       : 已保留（可正常自动升级）
  输入法核心文件 : 完好，打字不受影响
  提示           : 搜狗整包升级后请重跑一次本脚本
==========================================================
  详细日志       : log.txt（与本脚本同目录）

  结果：全部完成，无异常
```

同时生成两个文件：

| 文件 | 用途 |
|---|---|
| `log.txt` | 完整操作日志，记录每一项的成败与异常原文 |
| `result.txt` | 纯结果摘要，方便复制粘贴去求助/提 issue |

退出码：`0` 全部成功 · `2` 部分项未完成 · `1` 权限不足未执行 · `9` UAC 被取消（系统未被修改）。

### 方式二：命令行

```powershell
# 以管理员身份运行 PowerShell
Set-ExecutionPolicy -Scope Process Bypass -Force

# 保留升级（推荐）
.\clean-sogou.ps1 -AllowUpdate

# 彻底断更
.\clean-sogou.ps1

# 还原
.\restore-sogou.ps1
```

### 参数

| 参数 | 默认值 | 说明 |
|---|---|---|
| `-AllowUpdate` | 关 | 跳过「拒绝执行升级程序」，自动更新保持可用 |
| `-Root` | `C:\Program Files (x86)\SogouInput` | 安装路径（非默认安装位置时用） |
| `-SkipAdminCheck` | 关 | 仅用于测试，跳过管理员校验 |

脚本**幂等**，可以反复运行；升级后重跑一次即可。

---

## 会删什么 / 保留什么

**删除**（先备份到 `backup\`）：上表所列 10 个目录 + `SogouComMgr.exe`

**保留**：

- 拼音 / 双拼输入核心（`SogouTSF.dll`、`ImeFunc.dll` 等）
- 云候选（`SogouCloud.exe`）
- 全部本地词库与模型（`*.bin`）
- 皮肤（`Theme`、`Skin.dat`）
- 语音输入（`SGSpeechManage.dll`）
- 截图（`screencapture.exe`）
- `ComponentConfig.ini`、`Data`（避免主程序报配置缺失）

---

## 验证情况

开发环境：Windows 11 专业版 + 搜狗输入法 16.10.0.5858。

核心机制已在**模拟目录**完成端到端测试，结果如下：

| 测试项 | 结果 |
|---|---|
| 备份 10 目录 + 1 文件 + 2 升级程序 | 通过 |
| 删除捆绑目录 | 通过 |
| `Components` 拒绝写入生效 | 通过（实测写入被拒） |
| 升级程序拒绝执行生效 | 通过（实测启动被拒，`拒绝访问`） |
| 核心文件完好 | 通过（`SogouTSF.dll` / `ImeFunc.dll` / `SGTool.exe` 均在） |
| 幂等性（重复运行不报错、不重复加规则） | 通过 |
| 还原（文件回填 + 权限复原 + 可正常执行） | 通过 |
| `-AllowUpdate` 模式（锁捆绑但升级可用） | 通过 |
| 结果面板、`result.txt` 与退出码 | 通过 |
| 残留 ACL 下重跑（开跑前自动清除旧权限） | 通过 |
| 顽固文件降级清理（逐个删，只留被占用项） | 通过 |

### 为什么会有"残留"

搜狗的部分组件（如 `game_center`）运行时会占住自己目录里的 `bundle.log`，导致整个目录删不掉。脚本的处理顺序是：

1. 正常递归删除
2. 结束搜狗相关进程后重试
3. 仍失败则**逐个文件删**——DLL、EXE 这些真正承载功能的部分全部清掉，只留下被占用的日志文件（通常几 KB）

组件靠 DLL 加载，DLL 没了就等于失效。剩余的文件和空文件夹会被排入 Windows 的 `PendingFileRenameOperations` 队列，**重启一次即全部消失，不需要再跑第二遍**（SMSS 在加载任何程序之前处理该队列）。

**编码约定**（改代码前必读）：`*.ps1` 必须存为 UTF-8 **带 BOM**——PowerShell 5.1 会把无 BOM 的 UTF-8 当 ANSI 解码，中文全变乱码；`*.bat` 必须是纯 ASCII **无 BOM**——cmd 读到 BOM 会在首行报错。`.gitattributes` 已固定换行符（bat 用 CRLF，否则 `goto`/标签解析会出错）。

> 真实环境下首次运行前，建议先建一个系统还原点。脚本自身也会把删除项完整备份到 `backup\`，`3-restore.bat` 可一键回滚。

---

## 已知限制

1. **不修改输入法程序文件本体**，只处理 `Components` 和两个升级入口。
2. 如果哪天你用**全量安装包**覆盖安装并重置了目录权限，需要重跑一次脚本。
3. 脚本未做代码签名，Windows SmartScreen 或杀毒软件可能提示。介意的话可以先通读源码（全部是可读的 PowerShell，无混淆、无联网行为）。
4. ACL 拦的是「静默安装」，不拦你手动点同意。若某个被删功能你后来想用，跑 `3-restore.bat` 即可。
5. 覆盖的搜狗版本有限（16.x 实测），其他版本请先看 `log.txt` 里的版本目录识别结果是否正确。
6. 极少数组件会占住自己的 DLL/日志文件，首次运行可能留下十几 MB 残留。脚本会把这些残余（含空文件夹）排入重启队列，**重启一次即自动清空，无需重跑**。面板会明确显示「已排入 N 项」，**这不是失败**。

---

## English

A rollback-safe Windows script that removes Sogou Input Method's bundled bloatware (game center, PDF suite, desktop pet, "AI assistant", handwriting, emoji packs, etc. — ~150 MB) and keeps it from being silently reinstalled.

The trick: those components are re-installed by `SogouSvc`, a `LocalSystem` service, which bypasses the read-only permissions on `Components`. This script adds an explicit `Deny` ACL for `Everyone` (which includes `SYSTEM`) on that folder, so nothing can be written there anymore — while the version directory keeps updating normally.

```bat
1-clean-keep-update.bat   :: remove bundles + lock Components, auto-update still works  (recommended)
2-clean-block-update.bat  :: same, plus deny execution of the updater/installer
3-restore.bat             :: undo everything
```

Requires Windows 10/11 + PowerShell 5.1 + Administrator. All actions are backed up to `backup\` and fully reversible. Tested against Sogou Input 16.10.0.5858.

---

## 免责声明

本项目为第三方脚本，与腾讯 / 搜狗官方无关。修改 `Program Files` 下的文件需要管理员权限，请自行评估风险。脚本按「现状」提供，作者不对任何数据丢失或软件异常承担责任。

## License

[MIT](LICENSE)
