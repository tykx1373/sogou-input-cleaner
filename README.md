# 搜狗输入法可选组件清理

清理搜狗输入法中与文字输入无关的扩展模块，改动可回滚。

移除 `C:\Program Files (x86)\SogouInput\Components` 下与文字输入无关的扩展模块（游戏中心、PDF、表情、手写、助手等，约 150 MB），并阻止它们被后台重新写入。拼音输入、云候选、词库、皮肤全部保留。

不写入目录权限锁定（ACL），不会阻断搜狗自动升级或官方卸载。

---

## 下载即用

Releases 里的 `SogouCleaner-win-x64.zip` 解压后双击 `SogouCleaner.exe`，自动弹 UAC 提权，无需安装任何运行环境。

- 界面显示版本目录、Components 大小、待清理项、更新通道/备份状态
- 「保留自动更新」默认勾选（推荐）：保留 `SogouComMgr.exe` 与更新器，调用 `SogouComMgr -disableallcom` 禁用可选组件并清理组件缓存/建议列表，搜狗可正常整包升级；升级后组件会回来，重跑一次即可
- 取消勾选则「彻底断更」：备份后移除更新器（`PinyinUp.exe`、`SGDownload.exe`、`shiply.dll`、`sogou_torrent.dll`）与组件管理器
- 旧版工具留下的 `Components` 权限锁定和误删的 `SogouComMgr.exe` 会在下次清理时自动解除/从备份恢复
- 清理过往版本：自动识别并备份删除 `SogouInput` 根目录下的旧版本目录（如 `16.11.0.6387`），保留注册表/卸载项/最新版本号/运行中进程对应的当前版本；还原可恢复至 `backup\oldversions\`
- 处理 AI 汪仔：移除 `Components\IChat`（含 `SOGOUSmartAssistant.exe`「搜狗输入法 AI汪仔」）及版本目录 `SGSmartAssistant.exe`、`SGSpeechManage.dll`、`SogouToolkits*.exe/dll`；将 `HKCU\Software\SogouInput` 下 `CandWangzaiSwitch`、`CandWangzaiIconSwitch`、`EnableWangzaiGuideWnd`、`EnableAiPicComp`、`StatusPandoraSwitch` 置 0（原值备份，还原恢复）
- 为防止组件被自动重新下载，添加 `SGTool.exe`、`SogouComMgr.exe` 的防火墙出站拦截规则（不拦截 `PinyinUp.exe` / `Install64.exe`，不影响升级；还原时移除）
- 被输入法占用的文件自动排入「重启后删除」队列，重启一次即彻底干净
- 「还原」按钮撤销全部改动（依赖 exe 同目录的 `backup\`，清理时自动生成），恢复组件、缓存、更新器与原始配置
- 脚本幂等，可重复运行；输入法整包升级后重跑一次即可

## 从源码构建

需要 .NET 10 SDK：

```
dotnet build gui/SogouCleaner.csproj -c Release
```

发布免运行环境的单文件 exe：

```
dotnet publish gui/SogouCleaner.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

---

## 注意

- 需要管理员权限，程序会自动提权
- 杀毒/火绒可能拦截注册表与权限写入，弹窗选「允许」
- 全部可逆；清理时自动备份到 exe 同目录 `backup\`，请勿手动删除后再点还原

## 免责声明

- 本项目为独立的个人开源工具，与搜狗公司无任何关联、授权或合作关系
- 仅对用户本机已安装的搜狗输入法文件与系统权限进行本地操作，不分发、不修改、不传播搜狗任何程序文件
- 仅供个人学习与设备管理使用，请在了解改动内容后运行；所有操作可通过界面「还原」按钮撤销
- "搜狗""搜狗输入法"相关文字仅用于描述本工具的适用对象，商标权利归其权利人所有
- 因使用本工具产生的任何后果由使用者自行承担

## License

MIT
