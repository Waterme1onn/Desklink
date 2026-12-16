# Desklink

Windows x64 远程桌面客户端。每台电脑都可以发起或接收连接，面向两台个人电脑之间的日常远控。

![Desklink 图标](brand/DoveDesk.png)

登录同一个 dove.best 账号后，可以在「我的设备」查看在线电脑、连接桌面或请求对方安装官方更新。开启自动接入会允许同账号设备在无需现场确认的情况下连接，请只在自己有权管理的设备上使用。可从托盘结束会话或退出程序。

客户端通过 dove.best 交换连接信息，使用 Pion WebRTC 和 Wintun 建立 UDP 直连，串流由 Apollo 和 Moonlight 提供。网络限制导致直连失败时没有中继回退。账号服务和信令服务独立部署。

0.3.9 起，两个显示开关都关闭时使用原桌面遮罩（试验）。仅同账号直连，双方 0.3.9 以上，被控端 Windows 10 2004 以上。使用 Windows WDA_EXCLUDEFROMCAPTURE 排除本地远控提示窗口。不会阻塞本机输入，Ctrl + Alt + Shift + F9 可恢复并断开。安全桌面、置顶窗口和不同采集后端可能影响效果，不能保证完全遮挡。旧版独占配置仍使用虚拟屏。

0.3.8 起，串流分辨率独立于实体屏显示开关。虚拟屏在原主屏尺寸更大且宽高比相同时尝试沿用原尺寸，实际布局受 Windows 缩放和驱动支持影响。双方启用文件传输后，可直接拖放或用 ⇄ 选择文件和接收位置。

0.3.6 起，同账号 P2P 会话可在双方「此电脑」开启文件传输或剪贴板同步。文件模式通过普通权限的独立窗口与 Windows 资源管理器交互。仅支持主屏幕和本地固定磁盘，传输时需要临时磁盘空间。接收端校验内容并为重名文件加编号。

0.3.7 起，普通桌面和虚拟屏共享「被控电脑显示画面」开关。关闭时仅支持同账号直连，双方需升级且主机有可用的 Apollo SudoVDA。只有在确认独占后才会显示「独占」。连接、恢复和驱动切换期间实体屏可能显示内容。主机上可用 Ctrl + Alt + Shift + F9 紧急恢复。

## 在另一台电脑上开发

「远程协助」允许无账号设备使用固定 ID 和一次性临时码发起请求。ID 随 Windows 用户的本地数据保存。接收方主动生成 5 分钟有效的临时码，核实对方身份后在本机确认。临时会话期间暂停同账号在线服务。访客无权查看设备目录、触发更新、设置断开锁屏或获取壁纸。临时配对在结束后撤销。请勿向陌生人提供连接码。

同账号设备成功连接后可以通过 P2P 分享系统壁纸缩略图，可在「此电脑」关闭。虚拟屏需对方的 Apollo 已提供 Virtual Display 入口。选择跟随主控屏幕时，以连接时的屏幕尺寸请求串流。

使用 Windows x64、PowerShell 7、Git、.NET Framework 4.8 和 Go 1.24 或更高版本。构建脚本使用系统的 Framework64 C# 编译器。

```powershell
git clone https://github.com/Waterme1onn/Desklink.git
Set-Location Desklink
./build.ps1 -UiPreview
./tests/smoke.ps1 -ClientOnly
go -C peer test ./...
```

启动界面预览可运行 `./.toolchain/ui-preview/DoveDesk-Preview.exe`。预览会打开真实窗口，测试结束后请关闭。完整账号集成测试另需维护者的站点项目和 Node.js，可运行 `./tests/smoke.ps1 -Site <站点项目目录>`。

## 本地打包

```powershell
./prepare.ps1
./package.ps1
```

准备脚本从上游下载固定版本并核对 SHA-256。也可用 `./prepare.ps1 -Cache <缓存目录>` 指定已有的三个原始下载文件。打包脚本生成根目录下的完整 Windows ZIP，以及 `update-assets` 下的增量包和版本清单。安装时解压完整包，运行 Desklink.exe。首次安装会申请管理员权限并配置 Windows 登录启动任务，可在「此电脑」修改。

## 组件与许可

本仓库公开客户端源码。Desklink 自有代码尚未指定开源许可证。第三方组件各自适用其上游许可，打包分发时请核对相应版本的许可、通知和源码提供要求。

- [Apollo 0.4.6](https://github.com/ClassicOldSong/Apollo/tree/v0.4.6) 提供主机串流服务。
- [Moonlight Qt 6.2.0](https://github.com/moonlight-stream/moonlight-qt/tree/v6.2.0) 负责播放与输入。
- [Wintun 0.14.1](https://www.wintun.net/) 使用官方 x64 DLL，预编译许可随完整包提供。
- [Pion WebRTC](https://github.com/pion/webrtc) 及其余 Go 依赖的版本见 [go.mod](peer/go.mod)，打包脚本收集其许可文件。
