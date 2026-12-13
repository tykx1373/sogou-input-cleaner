# 搜狗输入法可选组件清理

清理搜狗输入法中与文字输入无关的扩展模块，改动可回滚。提供图形界面和批处理两种用法。

移除 `C:\Program Files (x86)\SogouInput\Components` 下与文字输入无关的扩展模块（游戏中心、PDF、表情、手写、助手等，约 150 MB），并阻止它们被后台重新写入。拼音输入、云候选、词库、皮肤全部保留。

---

## 图形界面（推荐）

`sogou-input\gui\` 为 C# WinForms 程序，逻辑与脚本一致，原生实现。

- 双击 `SogouCleaner.exe` 自动弹 UAC 提权，无需右键管理员运行
- 界面显示版本目录、Components 大小、待清理项、锁定/备份状态
- 「保留自动更新」默认勾选；被占用的文件自动排入重启删除队列，重启一次即彻底干净
- 「还原」按钮撤销全部改动（依赖 `backup\`）

自行编译（需要 .NET 10 SDK）：

```
dotnet build sogou-input/gui/SogouCleaner.csproj -c Release
```

发布免运行环境的单文件 exe：

```
dotnet publish sogou-input/gui/SogouCleaner.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

---

## 批处理脚本

位于 `sogou-input\`：

| 文件 | 用途 |
|---|---|
| `1-clean-keep-update.bat` | 清理 + 锁定目录，自动更新保持可用（推荐） |
| `2-clean-block-update.bat` | 同上，并禁止更新/安装程序执行 |
| `3-restore.bat` | 还原（需要同目录下有 `backup\`） |

脚本幂等，可重复运行；输入法整包升级后重跑一次即可。原理、参数、编码约定见 `clean-sogou.ps1` 头部注释。

---

## 注意

- 需要管理员权限，脚本与 GUI 均会自动提权
- 杀毒/火绒可能拦截注册表写入，弹窗选「允许」
- 全部可逆

## License

MIT
