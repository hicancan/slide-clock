# SlideClock

**专注放映，不用盯表。** SlideClock 是一个 Windows 托盘计时助手。它监听桌面版 PowerPoint 的放映开始，只在需要的屏幕上显示倒计时，不挡翻页、不抢焦点。

[下载最新版 Windows x64 单文件](https://github.com/hicancan/slide-clock/releases/latest) · [English](README.en.md) · [从源码构建](#从源码构建)

![SlideClock 产品示意：合成演示文稿的右下角有倒计时；旁边是时长、预设和显示设置。](README.assets/slideclock-overview.svg)

*示意图使用合成内容，不是实机截图；当前软件界面为简体中文。*

## 三步开始

1. 从 [Releases](https://github.com/hicancan/slide-clock/releases/latest) 下载并双击 `SlideClock.exe`。无需安装，程序先进入系统托盘。单击托盘图标打开设置；关掉设置窗口不会退出程序。
2. 用分钟和秒设置时长，或选 **2 / 3 / 5 / 10 分钟**。新配置默认 **3 分钟**，剩余 **30 秒**提前提醒。
3. 打开桌面版 PowerPoint，等 SlideClock 显示「监听就绪」，再按 **F5** 开始放映。PDF、浏览器或其他放映软件可以使用「开始手动计时」。

| 功能 | 怎么用 |
| :--- | :--- |
| **计时只看放映** | 打开或编辑文稿不会计时；提前退出放映会清除悬浮窗并取消后续提示。软件开启前已在播放的放映不自动接管。 |
| **屏幕可选** | 默认所有画面同步显示。也可只跟随放映画面，或指定任意画面。复制的物理显示器共用一个画面；全部取消勾选可只听声音、不显示。 |
| **归零可选** | 「退出本次放映」只退出仍能确认身份的那次 PowerPoint 放映，不关闭文稿或 PowerPoint；也可选「继续放映」。手动计时不会控制其他窗口。 |
| **离线提醒** | 自定义提示的时间、颜色、动效和声音；一次只播放一个提醒。无需账号，不用上传文稿。 |

## 提醒时间线

从设置的提醒行点击「编辑」，在时间线上添加或拖动提醒。颜色和动效可以各自持续一段时间，声音则按原速播完。**预演留在编辑器里**，不会控制 PowerPoint，也不会在观众屏上显示。

![提醒时间线示意：3 分钟轴上的颜色、动效、声音三轨，以及剩余 30 秒的提醒设置。](README.assets/slideclock-timeline.svg)

*示意图：剩余 30 秒时变为琥珀色并轻闪两次。*

每台电脑都可单独静音。发布版只带程序生成的提示铃，**不附带任何人的语音**。可以从编辑器导入有权使用的本机 PCM WAV（最长 5 秒、最大 2 MiB）。导入文件保存在本机，原文件不变；「恢复默认」不删除已导入声音。

## 兼容性与安全边界

- **Windows x64**，目标最低版本为 Windows 10 2004（构建 19041）；也支持 Windows 11。下载版自包含，不需要另装 .NET 或 Windows App SDK。自动计时仅针对桌面版 Microsoft PowerPoint；不安装 Office 也能手动计时。
- 如果同时检测到多个放映、PowerPoint 忙碌，或窗口身份无法确认，SlideClock 不强制退出任何放映。程序不发送系统级按键，也不会改文稿。
- 需要核对下载时，可运行 `Get-FileHash .\SlideClock.exe -Algorithm SHA256` 与 Release 公布的散列值比较。

## 从源码构建

要求：Windows x64、[PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows)、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [PowerPoint 15.0 主互操作程序集（PIA）](https://learn.microsoft.com/visualstudio/vsto/office-primary-interop-assemblies)。构建会从 NuGet 还原 Microsoft Windows App SDK 和相关包；Linen UI 的精确版本及参与编译的源码已随此仓库附带，无需私人包源。

```powershell
git clone https://github.com/hicancan/slide-clock.git
cd slide-clock
pwsh -File ./Build-Single.ps1
```

输出：`artifacts/single/SlideClock.exe`。编译时会嵌入用到的 Office 接口，不会把 Office 本身打包进去。PIA 路径和验证方法见 [构建与发布说明](docs/BUILDING.md)。

许可证：[GNU AGPL v3](LICENSE)。
