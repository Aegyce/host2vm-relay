# Host2VMRelay

[![English (current)](https://img.shields.io/badge/English-8C2F39?style=flat-square)](README.md) [![简体中文](https://img.shields.io/badge/%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-555555?style=flat-square)](README.zh-CN.md)

**Host2VMRelay** lets Windows apps reach sites and services that only your Linux virtual machine can access. Choose which domains, IP addresses or networks to send through the VM over SSH. Other traffic follows its usual route. You don’t need to set a proxy in each app.

## Get started

1. [Download the Windows app](https://github.com/Aegyce/host2vm-relay/releases/latest). The portable ZIP includes the runtime. The installer requires the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Check the mode in the lower left. Click **切换** to switch while disconnected.
   - **Standalone (独立分流)** works without Clash. Turn off other TUN adapters. Click **下载并校验** to download and verify sing-box, then **以管理员身份重启** to restart as administrator.
   - **Clash** requires Clash Verge Rev. Leave it running.
3. Open **虚拟机配置** and enter the VM’s IP address, SSH port, username and password or private key. Use a Linux VM (x64 or ARM64) that allows SSH commands and TCP forwarding.
4. In **转发规则**, add a target such as `git.example.com`, `*.example.com` or `10.20.30.0/24`. Click **保存规则**.
5. If you use Clash, follow **Clash 接入** to apply the script, enable TUN in rule mode and exclude the VM’s IP address.
6. Click **连接虚拟机** and verify the SSH fingerprint on the first connection. Open the site in your usual app.

[Developer guide](docs/DEVELOPMENT.en.md) · [Setup and troubleshooting (中文)](docs/DEPLOYMENT.md)
