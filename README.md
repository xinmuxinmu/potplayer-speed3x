# potplayer-speed3x

为 Windows 上的 PotPlayer 提供长按方向键倍速播放。可以类似b站长按右键加速，使用 MIT 许可证。

## 下载与安装

从 [Releases](https://github.com/xinmuxinmu/potplayer-speed3x/releases) 下载 `potplayer-speed3x-Setup-1.0.0.exe`，双击并按向导安装。完成后默认启动助手，下次登录 Windows 自动启动。可取消开机启动选项。

安装器只安装到当前用户的 `%LOCALAPPDATA%\Programs\potplayer-speed3x`，无需管理员权限。运行时需要 Windows 10 / 11 和系统自带的 .NET Framework 4.x。请先自行安装 PotPlayer。

无需设置 PotPlayer 快捷键。助手通过窗口消息调用播放器的倍速和定位功能，不修改播放器配置。

| 操作 | 效果 |
| --- | --- |
| 短按右方向键 | 松开时前进 5 秒 |
| 按住右方向键 0.3 秒 | 进入固定 3 倍速，保持按住持续加速 |
| 倍速时松开右方向键 | 恢复 1 倍速，不额外快进 |
| 按下左方向键 | 后退 5 秒，长按每 150 毫秒重复 |
| Ctrl+Alt+T | 退出助手 |

助手仅在 PotPlayer 主播放窗口处于前台时接管左右方向键。组合键、常见文本输入框和菜单操作保留原行为。切换窗口或退出助手时会尝试恢复 1 倍速。也可从系统托盘退出。

## 卸载与更新

在 Windows 设置的“应用”中卸载 `potplayer-speed3x`，或使用开始菜单中的卸载入口。卸载会移除程序、开始菜单入口和开机启动快捷方式，保留诊断日志。播放器和媒体文件保持原状。

重新运行同一版本安装包可覆盖安装。安装器会校验安装目录中的 `potplayer-speed3x.exe`，按完整路径确认对应进程后请求正常退出。退出失败或发现无法识别的同名文件时停止操作并保留文件。后续升级需要安装包显式支持相应版本。

## 已知边界

- 固定恢复到 1 倍速，当前不保存按住之前的自定义速度。
- 0.3 秒是触发阈值，系统调度和播放器响应会带来少量波动。
- PotPlayer 开启关键帧跳转时，5 秒定位可能被播放器对齐到关键帧。
- 助手与播放器应使用相同权限级别。普通权限助手无法可靠控制管理员权限播放器。
- PotPlayer 的窗口消息接口可能随版本变化，当前已验证 PotPlayer 260819。
- Ctrl+Alt+T 被其它程序占用时，助手会记录启动失败并退出。
- 安装包尚未进行代码签名，Windows 可能显示来源提醒。请通过本仓库发布页和 SHA-256 核对来源。

## 隐私与实现

程序不联网、不读取媒体文件、不修改 PotPlayer 配置、不采集键入内容。低级键盘钩子仅处理左右方向键。播放器目标通过窗口类名、进程 ID 和进程文件名共同校验。

日志位于 `%LOCALAPPDATA%\potplayer-speed3x\status.log`，仅记录启动、退出、触发耗时和错误状态，达到约 32 KB 后轮换。

倍速使用 PotPlayer 倍率消息配合原生减速命令应用到实际播放，并根据返回值校准自定义速度步长。

## 从源码构建

在 Windows PowerShell 中运行

```powershell
.\tools\build.ps1
```

需要系统 .NET Framework C# 编译器和 [Inno Setup](https://jrsoftware.org/isinfo.php) 6 或 7。构建脚本从本机常用安装位置查找，也支持 `-InnoCompiler` 指定 `ISCC.exe` 的绝对路径，不自动下载依赖。

版本统一读取 `VERSION`。构建会编译程序、在隔离目录执行内置自测、检查打包文件白名单与敏感信息，再生成 `dist` 下的安装包和 `SHA256SUMS.txt`。`src/Program.cs`、`installer/setup.iss` 和构建脚本均公开。编译器及 Inno Setup 遵循各自许可证，不包含在本项目源码许可范围内。
