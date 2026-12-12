<p align="center">
  <img src="docs/images/banner.svg" alt="邻屏 LanBridge — 一套键鼠，两台电脑" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?style=flat-square" alt="Windows 10 / 11">
  <img src="https://img.shields.io/badge/Platform-x64-506078?style=flat-square" alt="x64">
  <img src="https://img.shields.io/badge/C%23-.NET%20Framework%204.8-512BD4?style=flat-square" alt="C# · .NET Framework 4.8">
  <img src="https://img.shields.io/badge/Version-2.8-087ACB?style=flat-square" alt="Version 2.8">
</p>

<p align="center">
  <b>鼠标越过屏幕边缘，键盘就跟着过去。</b><br>
  把两台 Windows 电脑连在一起，共用鼠标键盘、剪贴板和文件。无需账号，通过局域网直连。
</p>

<p align="center">
  <a href="https://github.com/lyq11/LanBridge/releases/download/v2.8/LanBridge-v2.8-win-x64.zip"><b>下载 Windows x64 便携版</b></a> ·
  <a href="https://github.com/lyq11/LanBridge/releases/tag/v2.8">发行说明与校验值</a><br><br>
  <a href="#快速开始">快速开始</a> ·
  <a href="#界面一览">界面一览</a> ·
  <a href="#构建与运行">构建运行</a> ·
  <a href="使用说明.md">详细说明</a> ·
  <a href="CHANGELOG.md">更新记录</a> ·
  <a href="https://github.com/lyq11/LanBridge/issues">反馈问题</a>
</p>

---

## 让桌上的两台电脑，少一点切换

一台台式机、一台笔记本。鼠标从这边移到那边，继续打字；复制一段文字或一张图片，换到另一台粘贴。文件也可以直接发送，不必临时建立共享文件夹。

| 你想做的事 | 邻屏怎么帮你 |
| :--- | :--- |
| **一套鼠标键盘控制两台电脑** | 从左侧或右侧边缘跨屏，支持点击、滚轮、侧键和键盘输入。 |
| **复制在这里，粘贴在那边** | 双向同步纯文本和图片；共享开关统一听主控端的。 |
| **把整个文件夹送过去** | 支持多文件、子目录和空目录，分块接收并校验完整性。 |
| **传文件时优先照顾鼠标** | 图片与文件统一限速，输入活动和延迟升高时主动降速或暂停。 |
| **连接好就放到后台** | 关闭窗口进入托盘；支持登录自启、断线重连和可选的守护服务。 |

## 界面一览

浅色侧边导航、设置卡片和统一开关。常用操作集中在底部，连接状态随时可见。

### 设备连接

选择本机角色、设置另一台电脑的位置，然后用同一个配对口令连接。

![设备连接页面：设备示意、角色选择、IP 与配对口令](docs/images/connection.png)

<details>
<summary><b>展开查看：共享与传输</b> — 剪贴板、文件、限速与暂停</summary>

主控端统一管理共享开关和速度上限。传输动态、接收目录、暂停和取消放在同一页。

![共享与传输页面：共享开关、速度上限和传输操作](docs/images/sharing.png)

</details>

<details>
<summary><b>展开查看：常规设置</b> — 自启动与后台常驻</summary>

按需要选择登录自启，或安装服务来启动和守护桌面程序。

![常规设置页面：自动重连、登录启动与常驻服务](docs/images/settings.png)

</details>

<sub>图中为 v2.7 真实界面代码渲染的预览，使用演示电脑名、IP 和目录；不表示设备已经连接。</sub>

## 快速开始

### 先准备好

- 两台 **Windows 10 / 11 x64** 电脑，在可以互相访问的局域网中。
- 两台都升级到 **v2.8**，防止旧端在连接时自动发送已有剪贴板。连接就绪后再复制需要共享的内容。
- 使用 **.NET Framework 4.8**。下载上方便携版，完整解压后运行 `LanBridge.exe`。如需自行编译，请看下方构建步骤。
- 先关闭两台电脑上的其他键鼠共享工具，避免同时处理输入。

### ① 另一台电脑：开始监听

运行 `LanBridge.exe` → 选择 **接收端** → 选择局域网监听 IP → **生成口令** → **开始监听**。

### ② 插着鼠标键盘的电脑：连接

选择 **主控端** → 填写接收端 IP → 粘贴相同口令 → 选择接收端在左边还是右边 → **开始连接**。

### ③ 鼠标移到边缘，继续操作

连接成功后，把鼠标移到选定方向的最外侧边缘即可跨屏。再从另一台靠近主控的边缘移出，返回本机。

> **随时返回：`Ctrl + Alt + Esc`**。主控端按下会切回本机；在接收端本地按下会停止连接。
>
> **点窗口 × 是进入托盘，不是退出。** 要彻底退出，请右键托盘图标选择「退出邻屏」。

### 剪贴板和文件怎么用？

| 操作 | 使用方法 |
| :--- | :--- |
| 文本 / 图片 | 在主控开启共享剪贴板，复制后到另一台按 `Ctrl + V`。 |
| 文件 / 文件夹 | 开启文件共享，在资源管理器复制文件；**等待接收完成**，再到另一台粘贴。也可使用「发送文件 / 文件夹」。 |
| 查找接收文件 | 点「打开文件夹」。默认保存到 `文档\邻屏接收\日期时间-随机编号`，每批单独存放。 |
| 调整传输速度 | 主控在「共享与传输」设置上限，默认每方向 **2 MiB/s**；支持暂停、继续和取消。 |
| 下次自动连接 | 勾选自动连接并点「保存配置」；再按需要启用登录自启。 |

### 连不上时先看这里

接收端需允许 **TCP 24872（鼠标键盘）** 和 **TCP 24873（剪贴板 / 文件）**。工具不会自动改防火墙。选择真实局域网网卡的地址，避开 VPN 虚拟网卡；访客 Wi-Fi 或客户端隔离也可能阻止互访。

服务安装、更新、卸载和配置位置见 [详细使用说明](使用说明.md)。

## 鼠标优先，文件在后台走

| 通道 | 设计 |
| :--- | :--- |
| **鼠标键盘 · TCP 24872** | 主控使用专用输入钩子线程，被控端使用专用输入执行线程；网络直接响应延迟探测。 |
| **剪贴板 / 文件 · TCP 24873** | 独立连接；剪贴板使用专用 STA 线程；文件按 64 KiB 分块传输，发送队列最多等待两个块。 |
| **带宽控制** | 主控设置每方向 0.125–20 MiB/s 上限；操作输入时降速，延迟升高时暂停、恢复后逐步提速。 |
| **传输故障** | 文件通道单独停止和重连，不因文件错误主动断开正常的鼠标键盘连接。 |

两条连接仍共用物理网络。限速和线程隔离旨在减少争用，并不保证拥堵 Wi-Fi 下的零延迟。

## 构建与运行

在 **Windows x64 PowerShell** 中运行。构建脚本调用 Windows 自带的 .NET Framework C# 编译器，无需现代 .NET SDK 或第三方 NuGet 包。

```powershell
git clone https://github.com/lyq11/LanBridge.git
cd LanBridge

# 生成当前目录下的 LanBridge.exe
.\build.ps1

# 启动
.\LanBridge.exe
```

只想先看界面，可以在构建后运行：

```powershell
.\LanBridge.exe --preview
```

预览不读取现有配对配置、不自动连接。正式使用时直接启动 EXE，不加 `--preview`。

运行回归测试：

```powershell
.\build.ps1 -Test
```

测试覆盖加密通信、传输校验、路径检查、共享策略、线程隔离、自身窗口关闭、限速与暂停等。测试不会读写真实剪贴板或注入键鼠输入；线程隔离测试会短暂安装只透传事件的键盘钩子。

<details>
<summary><b>源码导航</b></summary>

| 文件 | 用途 |
| :--- | :--- |
| [LanBridge.cs](LanBridge.cs) | 程序入口、输入连接、鼠标键盘与生命周期 |
| [Appearance.cs](Appearance.cs) / [FluentDropdown.cs](FluentDropdown.cs) | 设置界面、自绘按钮与下拉菜单 |
| [ConnectionSlot.cs](ConnectionSlot.cs) / [SessionState.cs](SessionState.cs) | 通道建立与取消、重连和输入恢复 |
| [ClipboardScheduler.cs](ClipboardScheduler.cs) | 剪贴板变化检测、跨线程收发与重试 |
| [Features.cs](Features.cs) | 共享设置、托盘与配置 |
| [StaWorker.cs](StaWorker.cs) / [ReceiverInput.cs](ReceiverInput.cs) | 输入钩子、剪贴板和接收端输入线程 |
| [Transfer.cs](Transfer.cs) / [TransferGovernor.cs](TransferGovernor.cs) | 分块传输、完整性校验与自适应限速 |
| [SharingPolicy.cs](SharingPolicy.cs) | 主控端统一共享策略 |
| [ResidentService.cs](ResidentService.cs) | 已登录用户桌面代理的服务守护 |

</details>

## 使用边界

- **只支持两台 Windows、左右跨屏**，不提供远程屏幕画面、跨互联网中继或上下排列。
- 文本最大 **2 MiB**；PNG 最大 **32 MiB / 2500 万像素**；每批文件最大 **10 GiB / 10000 个文件与目录**。不支持 HTML / RTF 等富文本剪贴板格式。
- **暂无断点续传**，中断后需重新发送。文本仍按传输批次排队，不能插入正在发送的文件批次。
- 不支持登录界面、锁屏、UAC 安全桌面或 `Ctrl + Alt + Delete`；管理员窗口可能需要兼容的运行权限。守护服务不会给桌面代理自动提权。
- 使用配对口令认证、自定义 AES-CBC + HMAC 加密协议；保存的口令由 Windows DPAPI 按用户加密。**程序未签名，加密协议未经独立安全审计，适用范围是可信局域网。**

## 一起把邻屏做好用

遇到问题欢迎 [提交 Issue](https://github.com/lyq11/LanBridge/issues/new)。请附上两台的版本、主控 / 接收端角色、网络连接方式、触发步骤，以及是否发生在传输图片或文件时。**不要贴配对口令或完整剪贴板内容。**

想了解每一版改了什么？查看 [更新记录](CHANGELOG.md)。
