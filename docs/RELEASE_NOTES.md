# Host2VMRelay v1.2

## English

- Route selected domains, IP addresses and networks through your VM without Clash. Disconnect and use the button in the lower left to switch modes. Both modes share your saved rules and VM settings.
- The overview now groups connection status and shortcuts. Related SSH fields sit side by side. Settings has links to each section. Pages open with a short slide and fade.
- The app checks for duplicate rules faster and reduces CPU use during concurrent transfers in our local tests. Daily logs continue to save while the log view is hidden.

Upgrading interrupts active connections and keeps existing Clash settings. To use standalone mode, turn off other TUN adapters and disable the old Clash script. Open **独立分流**, download and verify sing-box, then restart as administrator. The portable ZIP includes .NET. The installer requires the .NET 8 Desktop Runtime.

## 简体中文

- 不用 Clash 也可以按域名、IP 和网段自动分流。左下角显示当前模式，断开连接后可切换。两种模式共用已保存的规则和虚拟机配置。
- 概览集中显示连接状态和常用操作。虚拟机配置把相关字段放在一起，设置页可以直接跳到各分组。切页时减少重复布局，增加轻微的滑动和淡入效果。
- 规则页加大选择和编辑区域的间距。日志页用颜色和文字区分级别，保留按天归档和最近 1,000 行记录。
- 优化大批规则查重、日志刷新和并发转发。窗口最小化或切到其他页面时暂停日志列表刷新，继续写入归档。

升级会中断当前连接，已有配置沿用 Clash 模式。使用独立分流前，请关闭其他 TUN 并停用原 Clash 扩展脚本。进入“独立分流”，点击“下载并校验”获取 sing-box，再点击“以管理员身份重启”。便携版自带 .NET，安装版需要 .NET 8 桌面运行时。
