# Host2VMRelay

[![简体中文（当前）](https://img.shields.io/badge/%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-8C2F39?style=flat-square)](README.zh-CN.md) [![English](https://img.shields.io/badge/English-555555?style=flat-square)](README.md)

如果某个内网站点只有 Linux 虚拟机能访问，**Host2VMRelay** 可以让你直接在 Windows 上打开它。你指定的域名、IP 或网段会通过 SSH 交给虚拟机转发，其他流量仍走原来的线路。应用无需单独设置代理。

## 开始使用

1. [下载 Windows 版](https://github.com/Aegyce/host2vm-relay/releases/latest)。便携版解压即可运行，安装版需要 [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0)。
2. 在左下角查看当前模式。断开连接后，点击“切换”即可更换模式。
   - **独立分流**无需 Clash。关闭其他 TUN，在“独立分流”页点击“下载并校验”获取 sing-box，再点击“以管理员身份重启”。
   - **Clash 分流**需要运行 Clash Verge Rev。
3. 在“虚拟机配置”填写虚拟机 IP、SSH 端口和用户名，选择密码或私钥登录。虚拟机需运行 x64 或 ARM64 版 Linux，允许 SSH 执行命令和转发 TCP。
4. 在“转发规则”添加目标，例如 `git.example.com`、`*.example.com` 或 `10.20.30.0/24`，点击“保存规则”。
5. 如果使用 Clash，按“Clash 接入”页的说明应用脚本，选择规则模式，开启 TUN，并排除虚拟机 IP。
6. 点击“连接虚拟机”，首次连接时核对 SSH 指纹。之后用原来的应用访问目标即可。

[配置与排错](docs/DEPLOYMENT.md) · [开发说明](docs/DEVELOPMENT.md)
