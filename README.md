<div align="center">
  <img src="docs/icon.png" width="82" alt="ThorShare 应用图标">
  <h1>ThorShare · 华为分享</h1>
  <p><strong>手机上点「分享」，电脑上点「接收」。</strong></p>
  <p>一款常驻 Windows 托盘的开源工具，让电脑和支持华为分享的手机、平板在局域网里互传文件。</p>
  <p><a href="https://github.com/chyThor/ThorShare/releases/download/v1.7.1/ThorShare-1.7.1-win-x64.zip"><strong>下载 Windows x64 便携版</strong></a>　·　<a href="https://github.com/chyThor/ThorShare/releases/tag/v1.7.1">v1.7.1 发布说明</a>　·　<a href="docs/BUILD.md">从源码构建</a></p>
  <img src="docs/light-home.png" width="47%" alt="浅色托盘面板，已在有线、Wi-Fi 和移动热点上监听">
  <img src="docs/dark-visibility.png" width="47%" alt="深色面板，当前仅分享过的设备可见">
</div>

## 像用系统自带的分享面板一样

平时只有任务栏右下角的一枚图标。点开它，就能发文件、打开收件文件夹，或者决定哪些设备能发现这台电脑。原生 Win32 托盘和桌面面板跟随 Windows 深浅色与屏幕缩放。手机端直接使用系统里的「华为分享」，不用另装应用。

**自动查找局域网设备。** 插网线、连 Wi-Fi 或开启 Windows 移动热点后，程序会在可用的网络中分别查找设备。多个网络同时在线时，设备地址旁会显示实际使用的连接。发送前如果连接发生变化，需要重新选一次设备。

**v1.7.1 支持电脑开热点、手机加入。** 实测电脑能把图片发到手机，手机也能把原图发回电脑。修复了部分手机回传时，电脑确认接收后却没有保存文件的问题。

**手机开热点、电脑加入尚未跑通。** 在本次测试的手机上，电脑能连上热点，双方在华为分享中找不到彼此。建议改用电脑开热点，或让两端接入允许设备互访的同一局域网。[查看网络条件和排查办法](docs/USAGE.md)

### 把电脑上的文件发到手机

点「发送文件」，用 Windows 文件选择器选好文件，再点附近的手机。核对设备名和地址，最后点「发送」。电脑设为「不可见」时也可以主动发送。

<p align="center">
  <img src="docs/light-devices.png" width="47%" alt="选择附近的手机或平板">
  <img src="docs/light-sending.png" width="47%" alt="发送进度和取消按钮">
</p>

### 把手机里的照片传回电脑

第一次连接时，点开面板的第一行，选择「所有人可见（10 分钟）」。在手机相册里选照片，点「分享」→「华为分享」→「Thor」。电脑上确认后才会保存，重名文件自动加序号。默认目录是 Windows「图片」下的「华为分享」。

<p align="center">
  <img src="docs/dark-ask.png" width="47%" alt="来件确认，35 秒后自动拒绝">
  <img src="docs/dark-success.png" width="47%" alt="收件成功，可直接打开文件夹">
</p>

以上截图由应用的面板代码绘制，使用示例文件、设备和文档专用地址。

## 第一次使用

1. 在 Windows 10 / 11 x64 上解压[便携包](https://github.com/chyThor/ThorShare/releases/download/v1.7.1/ThorShare-1.7.1-win-x64.zip)到自己可写的固定目录。保留整个目录。程序使用 .NET Framework 4.8，当前发布包未做代码签名。
2. 双击 `bin\ThorDesk.exe`。首次启动只显示托盘图标，可能在右下角的「∧」里。再次启动也可以打开面板。
3. 手机开启「华为分享」。第一次收发时，程序会请求 Windows 防火墙授权。确认后，切换网络无需重新设置。建议先在可信的家庭网络中试传一张照片。

**默认不接收。** 打开接收后，10 分钟公开期结束会自动切换到「仅分享过的设备可见」。每次来件仍需手动确认。打开「登录 Windows 时启动」只会启动托盘。

## 使用范围

- **网络**　支持以太网、Wi-Fi 和 Windows 移动热点的直连 IPv4 子网。同一路由器下，有线电脑和无线手机需要能互访。访客隔离、不同网段或禁止广播都可能导致找不到设备。程序不会自动打开热点，也不会搜索 VPN 隧道或虚拟机内网。
- **文件**　每批最多 100 个文件、合计 2 GiB。接收前能看到对方地址、数量和总大小，文件名在保存后显示。只接受自己发起或已经核对过的传输。
- **接收前的图标**　用 1.6 版发给同一台鸿蒙手机时，JPG 显示绿色图片图标，PDF 和 DOCX 显示白色问号。PDF 接收后可以打开。不同版本的手机可能显示不同。电脑端也没有接收前的图片预览。
- **验证范围**　普通 Wi-Fi 下曾用手机双向传图、接收 PDF。此次在 Windows 移动热点上使用独立测试程序验证了设备发现与图片往返，回传文件与原图逐字节一致。有线网络在本机完成了网卡识别和模拟收发，尚未单独做有线到手机的实测。

[网络权限、隐私与卸载](docs/USAGE.md) · [构建与测试](docs/BUILD.md) · [反馈问题](https://github.com/chyThor/ThorShare/issues)

## 开源与致谢

Copyright © 2026 chyThor and ThorShare contributors. 以 [GPL-3.0-only](LICENSE) 发布。传输模块改自 [NekoDrop](https://github.com/zheznanohana/nekodrop) 的独立华为分享模块，源自 [anDrop](https://github.com/TakeruF/androp)。详见[版权、修改和第三方声明](NOTICE.md)。

ThorShare 是独立的社区项目，与华为没有隶属或授权关系。「华为分享」和 Huawei Share 用于说明兼容功能，相关商标归各自权利人所有。
