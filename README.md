# Windows 输入法 · 可选组件清理

> 一个可回滚的 PowerShell 小工具：清理输入法安装目录中与文字输入无关的**可选扩展模块**，并可选地阻止它们被后台重新部署。适合日常只使用拼音/双拼输入的场景。

**非官方项目，与任何输入法厂商均无关联。** 本仓库不含、不修改、不再分发任何厂商的代码或二进制文件，仅在用户自有设备上管理本地文件。详见文末[免责声明](#免责声明)。

---

## 适用范围

以 `C:\Program Files (x86)\SogouInput\Components` 为例（Windows 11 + 16.10.0.5858 实测）。该目录下除输入核心之外，还会随程序安装若干可选模块，合计约 150 MB：

| 目录 | 模块用途 |
|---|---|
| `game_center` | 游戏中心 |
| `biz_pdf` | PDF 工具 |
| `biz_center` | 扩展功能管理中心 / 菜单安装器 |
| `isgpet` | 桌面挂件 |
| `SogouFlash` | 拍照取字 |
| `systembeautify` | 界面美化 |
| `PicFace` | 表情贴纸 |
| `IChat` | 会话助手 |
| `HandInput` | 手写输入 |
| `AppBox` | 应用入口 |
| `SogouComMgr.exe` | 扩展功能管理器 |

这些模块默认不参与文字输入。若你不需要，可以移除；若需要其中某项，移除后可通过还原脚本恢复。

**为什么直接删文件夹会被还原**：该目录由后台服务（`SogouSvc`，以 `LocalSystem` 运行）维护，普通账号对其只有读取权限，服务具有写入权限，因此手动删除后可能被重新部署。要稳定生效，需要同时处理"文件存在"和"允许写入"两件事。

---

## 做了什么

| 手段 | 效果 |
|---|---|
| 备份后移除可选模块目录 | 释放空间，模块不再加载 |
| 对 `Components` 设置 `Everyone` 拒绝新建文件的 ACL | 包括 `SYSTEM` 在内均无法写入，模块无法重新落盘 |
| （可选）对更新/安装程序设置拒绝执行的 ACL | 关闭自动更新链路；文件本身不改动，签名校验不受影响 |

`Components` 目录在不同版本间复用，因此该设置可跨版本生效。

---

## 使用

### 方式一：双击（推荐）

1. 下载本仓库（`Code` → `Download ZIP`，或 `git clone`）
2. 双击对应 `.bat`，UAC 弹窗点「是」
3. 提权窗口跑完后会停在结果面板，读完后按回车关闭

| 文件 | 模式 | 适合谁 |
|---|---|---|
| `1-clean-keep-update.bat` | 清理 + 锁定目录，**自动更新保持可用** | 大多数人（推荐） |
| `2-clean-block-update.bat` | 上一档 + 拒绝执行更新/安装程序 | 确定长期不更新的人 |
| `3-restore.bat` | 回滚：权限复原 + 文件拷回 | 需要恢复时 |

### 方式二：命令行

```powershell
# 以管理员身份运行 PowerShell
Set-ExecutionPolicy -Scope Process Bypass -Force

.\clean-sogou.ps1 -AllowUpdate   # 保留自动更新（推荐）
.\clean-sogou.ps1                # 同时关闭自动更新
.\restore-sogou.ps1              # 还原
```

### 参数

| 参数 | 默认 | 说明 |
|---|---|---|
| `-AllowUpdate` | 关 | 跳过"拒绝执行更新程序"，自动更新保持可用 |
| `-Root` | `C:\Program Files (x86)\SogouInput` | 安装路径（非默认位置时使用） |
| `-SkipAdminCheck` | 关 | 仅用于测试，跳过管理员校验 |
| `-NoRebootQueue` | 关 | 不写重启删除队列 |
| `-NoPause` | 关 | 结束时不等待回车（便于脚本调用） |

脚本**幂等**，可反复运行。

---

## 运行结果

提权窗口会停在结果面板上：

```text
==========================================================
  处理结果
==========================================================
  删除可选组件   : 11 项已删除 / 0 项有残留 / 0 项失败
  释放空间       : 144.6 MB
  备份位置       : backup\ 文件夹（与本脚本同目录）
  安装通道       : 已锁定
  升级通道       : 已保留（可正常自动升级）
  输入法核心文件 : 完好，打字不受影响
==========================================================
  详细日志       : log.txt（与本脚本同目录）

  结果：全部完成，无异常
```

同时生成 `log.txt`（完整日志）与 `result.txt`（结果摘要）。

退出码：`0` 成功 · `2` 部分未完成 · `1` 权限不足 · `9` UAC 被取消（未做任何修改）。

---

## 个别文件删不掉？

模块的 DLL 会被输入法加载到各程序中，运行期无法删除（表现为「访问被拒绝」）。脚本的处理顺序：

1. 正常删除
2. 结束相关进程后重试
3. 仍失败则逐文件删除 —— 承载功能的 DLL/EXE 全部移除，只留被占用的日志文件
4. 残余文件与空目录写入 Windows 的 `PendingFileRenameOperations`，**重启时由系统在加载任何程序之前清理**

因此正常流程是：**跑一次 → 重启**，无需第二次运行。

---

## 验证情况

环境：Windows 11 专业版 + 输入法 16.10.0.5858。

| 项目 | 结果 |
|---|---|
| 备份 / 删除 / 权限设置 / 校验 | 通过 |
| 拒绝写入实际生效 | 通过（实测写入被拒） |
| 拒绝执行实际生效 | 通过（实测启动被拒） |
| 幂等性（重复运行） | 通过 |
| 还原（文件回填 + 权限复原） | 通过 |
| `-AllowUpdate` 模式 | 通过 |
| 重启队列清理被占用文件 | 通过（重启后确认） |

**编码约定**（改代码前必读）：`*.ps1` 存为 UTF-8 **带 BOM**——PowerShell 5.1 会把无 BOM 的 UTF-8 当 ANSI 解码，中文乱码；`*.bat` 必须纯 ASCII **无 BOM**——cmd 读到 BOM 首行报错。`.gitattributes` 已固定换行符。

---

## 已知限制

1. 只处理 `Components` 目录与更新入口，不修改输入法程序主体。
2. 若用全量安装包覆盖安装并重置目录权限，需重跑一次。
3. 脚本未做代码签名，SmartScreen 或杀毒软件可能提示。可先通读源码（无混淆、无联网行为）。
4. 权限设置拦截的是后台自动部署，不拦截用户手动操作。
5. 版本适配有限（16.x 实测），其他版本请先看 `log.txt` 的版本目录识别结果。
6. 少数模块会占用自身文件，首次运行可能留下十余 MB 残余；已排入重启队列，重启后自动清空。

---

## English

A small, rollback-safe Windows script that removes the **optional add-on modules** shipped inside the IME install directory (game center, PDF tools, desktop widget, assistant, handwriting, emoji packs — ~150 MB) and can prevent them from being re-deployed in the background.

It does not touch the input core, does not modify or redistribute any vendor binary, and does not bypass licensing. Everything is backed up to `backup\` and fully reversible.

```bat
1-clean-keep-update.bat   :: clean + lock the folder, auto-update still works (recommended)
2-clean-block-update.bat  :: same, plus deny execution of the updater/installer
3-restore.bat             :: undo everything
```

Requires Windows 10/11 + PowerShell 5.1 + Administrator. Tested against input method 16.10.0.5858.

---

## 免责声明

- 本项目为**第三方个人工具**，非官方发布，与任何输入法厂商及其关联公司无任何关系，未获其授权或认可。
- 本项目**不包含、不修改、不再分发**任何厂商的软件、代码或二进制文件；脚本只对用户自有设备上的本地文件进行备份、删除与权限调整。
- 本项目**不破解、不绕过**任何授权、许可或付费验证机制。
- 修改 `Program Files` 下的内容需要管理员权限。请在**了解操作含义**的前提下自行决定是否使用，并自行承担由此产生的全部风险（包括但不限于软件功能异常、数据丢失、许可协议争议）。
- 使用前建议创建系统还原点。脚本自身也会把删除项备份至 `backup\`，可通过 `3-restore.bat` 回滚。
- 如你所在的司法辖区或你与厂商之间的许可协议不允许此类本地修改，请**不要使用**本项目。
- 作者不对任何直接或间接损失承担责任。

## License

[MIT](LICENSE)
