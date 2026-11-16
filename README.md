# 自用小工具集

两个 Windows 小工具，双击即用，改动可回滚。不联网、不装常驻程序。

---

## sogou-input — 输入法可选组件清理

移除 `C:\Program Files (x86)\SogouInput\Components` 下与文字输入无关的扩展模块（游戏中心、PDF、表情、手写、助手等，约 150 MB），并阻止它们被后台重新写入。拼音输入、云候选、词库、皮肤全部保留。

| 文件 | 用途 |
|---|---|
| `1-clean-keep-update.bat` | 清理 + 锁定目录，自动更新保持可用（推荐） |
| `2-clean-block-update.bat` | 同上，并禁止更新/安装程序执行 |
| `3-restore.bat` | 还原（需要同目录下有 `backup\`） |

脚本幂等，可重复运行；输入法整包升级后重跑一次即可。原理、参数、编码约定见 `clean-sogou.ps1` 头部注释。

---

## windows-search — 关闭 Windows 搜索的联网与推荐内容

| 文件 | 用途 |
|---|---|
| `1-disable-web-admin.bat` | 关网页结果、Cortana、云搜索、搜索要点、应用建议 |
| `2-restore-web-admin.bat` | 反向还原 |
| `3-disable-store-admin.bat` | 禁用/恢复 Microsoft Store（用来去掉搜索结果里的「商店」推荐栏） |

修改位置：

- `HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search` — 网页结果、Cortana、云搜索
- `HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer` — 搜索框建议
- `HKCU\...\ContentDeliveryManager` — 各类推荐开关
- `HKLM\SOFTWARE\Policies\Microsoft\WindowsStore` — `RemoveWindowsStore`（只有第 3 个脚本会写）

策略类改动**注销或重启后生效**。本地文件、应用、设置搜索不受影响。

两条实测结论，省得再踩：

1. 只改 `HKCU` 压不住网页结果，必须 `HKLM` 策略。
2. 「商店」推荐栏来自 Store 客户端本身，关掉应用建议开关也去不掉，只能禁用 Store。

---

## 注意

- 都需要管理员权限，脚本会自动提权，UAC 点「是」
- 杀毒/火绒可能拦截注册表写入，弹窗选「允许」
- 脚本未签名，SmartScreen 可能提示
- 全部可逆：每个「关闭」都有对应的「还原」

## License

MIT
