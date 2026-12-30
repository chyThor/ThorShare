# Copyright and third-party notices

Copyright © 2026 chyThor and ThorShare contributors. ThorShare is distributed under the GNU General Public License, version 3 only (SPDX: GPL-3.0-only), without warranty. See [LICENSE](LICENSE). Original upstream rights and license notices remain with their respective authors.

## 来源与修改

- Windows 托盘、桌面面板、图标绘制代码和构建脚本由本项目编写。面板与传输程序通过标准输入输出交换 JSON 消息。
- 传输程序基于 [NekoDrop v3.7.4 独立华为分享模块](https://github.com/zheznanohana/nekodrop/tree/1568720919816cc937c892ef412ea119bde37ee6/rust/crates/nekodrop-huaweishare)，上游注明源自 [anDrop](https://github.com/TakeruF/androp)。该模块使用 GPL-3.0-only。共享文件 [tuning.rs](src/rust/crates/nekodrop-transfer/src/tuning.rs) 保留上游双许可声明，本项目选择 GPL-3.0-only。
- 2026-12-29 至 2026-12-30，ThorShare 对传输模块的设备发现、接口绑定、请求确认、传输上限、超时、身份存储和进程通信做了修改，加入发送、文件分类、图库元数据、分享记录、可见范围和回环测试。1.7 增加多网卡绑定、按实际前缀查找设备、按来源接口选择传输路径以及网络变化处理。
- 图库和扩展名字段的互操作处理参考了 [LumiShare 公开协议行为](https://github.com/zhubowen-bot/huawei-share-windows/blob/657b09645fab4c0f2fbb69481a3ff622f700f59e/src/LumiShare.Core/Transfer/ShareProtocol.cs)。本项目未打包其程序、库或图标。
- [依赖清单](licenses/dependencies.csv)列出包名、版本、许可和来源。发布包附有第三方许可文本。对应源码、构建说明及锁定依赖的原始源码包可从 [v1.7.0 发布页](https://github.com/chyThor/ThorShare/releases/tag/v1.7.0) 获取。

华为、Huawei、华为分享、Huawei Share、Windows 及其他商标归各自权利人所有。ThorShare 是独立开发的兼容工具，未获得华为或微软的官方背书。
