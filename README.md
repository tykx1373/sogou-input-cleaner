# 搜狗输入法可选组件清理

清理搜狗输入法中与文字输入无关的扩展模块，改动可回滚。

移除 `C:\Program Files (x86)\SogouInput\Components` 下与文字输入无关的扩展模块（游戏中心、PDF、表情、手写、助手等，约 150 MB），并阻止它们被后台重新写入。拼音输入、云候选、词库、皮肤全部保留。

---

## 下载即用

Releases 里的 `SogouCleaner-win-x64.zip` 解压后双击 `SogouCleaner.exe`，自动弹 UAC 提权，无需安装任何运行环境。

- 界面显示版本目录、Components 大小、待清理项、锁定/备份状态
- 「保留自动更新」默认勾选（推荐）；取消则同时禁止升级/安装程序执行
- 被输入法占用的文件自动排入「重启后删除」队列，重启一次即彻底干净
- 「还原」按钮撤销全部改动（依赖 exe 同目录的 `backup\`，清理时自动生成）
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
- 全部可逆

## License

MIT
