<h1 align="center">
  <img src="assets/strata-banner.svg" width="1200" alt="Strata">
</h1>

<p align="center"><strong>Strata is a lightweight, portable server performance monitor for Windows.</strong></p>

The 214&nbsp;KiB client monitors multiple Linux servers and your local PC in one window. Select a machine to see each GPU’s utilization, VRAM use, temperature and power draw alongside live CPU, memory and network readings. On shared servers, you can trace each user’s GPU memory usage to the experiments they’re running.

<p align="center">
  <a href="./Strata.exe?raw=true"><strong>Download&nbsp;.exe</strong></a> ·
  <a href="#quick-start">Quick&nbsp;start</a> ·
  <a href="#简体中文">简体中文</a>
</p>

## Inside Strata

The machines you check in Task Manager or over SSH with `nvitop` share one sidebar in Strata. Each active host keeps 60 seconds of GPU, CPU, memory and network readings in RAM as you switch.

<p align="center">
  <a href="assets/strata-overview.webp"><picture>
    <source media="(max-width: 600px)" srcset="assets/strata-overview-compact.webp" />
    <img src="assets/strata-overview.webp" width="1048" alt="Strata in dark mode showing the Atlas server’s two A100 GPUs, system resource charts and VRAM by user">
  </picture></a><br>
  <sub>Sample data · GPU 0 is at 76% load and 64 °C, drawing 216 W.</sub>
</p>

Select an account in **User usage**, then select a process to read its full command. On Atlas, `vision` has two jobs. **`train.py` holds 32 GiB** on GPU 0.

<p align="center">
  <a href="assets/strata-processes.webp"><picture>
    <source media="(max-width: 600px)" srcset="assets/strata-processes-compact.webp" />
    <img src="assets/strata-processes.webp" width="1048" alt="Expanded train.py process for vision, showing GPU 0, 32 GiB of VRAM and the launch command">
  </picture></a><br>
  <sub>Process detail in dark mode. Strata supports nine interface locales and can follow the Windows theme.</sub>
</p>

## Quick start

Double-click `Strata.exe` on **Windows 10 (1903+) or Windows 11** with **.NET Framework 4.8+**.

| To monitor | First connection |
| :--- | :--- |
| **This&nbsp;PC** | Choose **Add manually → Monitor this Windows PC → Save**. |
| **Linux&nbsp;server** | Drop a Strata TXT or JSON profile list onto the welcome screen, or choose **Add manually** and enter the collector address. |

Use **Export profiles** to share a TXT server list with labmates. An **access token** is the lab’s passcode for reading server metrics. **Remember sign-in on this PC** saves it locally.

<details>
<summary>Set up a Linux collector</summary>

1. Copy `labmon.py` to a Linux server with Python 3.7 or later. In its directory, run `python3 labmon.py --ask-token` and choose a monitoring passcode. [Download the script](./labmon.py?raw=true)
2. In PowerShell on Windows, replace `user@server` with your SSH login and open the tunnel.

   ```powershell
   ssh -N -L 8787:127.0.0.1:8787 user@server
   ```

3. Keep both commands running. In Strata, enter `http://127.0.0.1:8787` as the collector address and use the passcode you chose.

For a second server, use another local port, for example `8788:127.0.0.1:8787` in its tunnel and `http://127.0.0.1:8788` in its profile.

</details>

## Technology

- The **Windows client** uses C# and WPF, Windows system APIs and NVIDIA NVML.
- The **Linux collector** uses the Python 3.7+ standard library to read `/proc` and `nvidia-smi`, then serves snapshots as JSON over HTTP.

GPU monitoring supports NVIDIA cards. Per-process activity appears when the driver reports it.

---

## 简体中文

**轻量、便携的服务器性能监控工具**

Strata 的 Windows 客户端仅 214 KiB，可在同一窗口监控本机和多台 Linux 服务器。选中一台机器，就能实时查看每张 GPU 的利用率、显存占用、温度和功耗，以及整机的 CPU 负载、内存用量和网络吞吐量。多人共用服务器时，还可以按用户查看显存占用，再定位到具体的实验进程。

<p>
  <a href="./Strata.exe?raw=true"><strong>下载客户端</strong></a> ·
  <a href="#快速开始">快速开始</a> ·
  <a href="#inside-strata">English</a>
</p>

### 查看实验室负载

如果你习惯用任务管理器看本机、用 SSH 和 `nvitop` 查服务器，在 Strata 里从同一个侧栏就能切换这些机器。查看另一台时，已连接的主机仍会采样，各自在内存中保留最近 60 秒的 GPU、CPU、内存和网络曲线。

<p align="center">
  <a href="assets/strata-overview-zh.webp"><picture>
    <source media="(max-width: 600px)" srcset="assets/strata-overview-compact-zh.webp" />
    <img src="assets/strata-overview-zh.webp" width="1048" alt="深色模式下的 Atlas 资源总览，包含两张 A100 的负载、系统资源曲线和各用户的显存占用">
  </picture></a><br>
  <sub>示例数据 · GPU 0 利用率为 76%，温度 64 °C，功耗 216 W。</sub>
</p>

在 **用户占用** 中点用户名，再点进程名，就能看到完整的启动命令。图中 `vision` 有两个进程，其中 **`train.py` 在 GPU 0 上占用了 32 GiB 显存**。

<p align="center">
  <a href="assets/strata-processes-zh.webp"><picture>
    <source media="(max-width: 600px)" srcset="assets/strata-processes-compact-zh.webp" />
    <img src="assets/strata-processes-zh.webp" width="1048" alt="展开 vision 用户的 train.py 进程，显示 GPU 编号、32 GiB 显存和完整启动命令">
  </picture></a><br>
  <sub>深色模式下的进程详情。界面支持简繁中文等 9 种语言选项，主题可跟随 Windows。</sub>
</p>

### 快速开始

在装有 **.NET Framework 4.8 或更高版本**的 **Windows 10（1903 及以上）或 Windows 11** 电脑上，双击 `Strata.exe`。

| 监控对象 | 首次连接 |
| :--- | :--- |
| **本机** | 选择 **手动添加 → 监控这台 Windows 电脑 → 保存**。 |
| **Linux 服务器** | 将 Strata 的 TXT 或 JSON 配置列表拖入欢迎页，或点 **手动添加**，填写采集端地址。 |

点 **导出配置** 可以把服务器列表存成 TXT 分享给同学。**访问令牌**是实验室为读取监控数据设置的口令，勾选 **在此电脑免密登录** 即可记住它。

<details>
<summary>首次部署 Linux 采集端</summary>

1. 把 `labmon.py` 复制到装有 Python 3.7 或更高版本的 Linux 服务器，在脚本所在目录运行 `python3 labmon.py --ask-token`，按提示设置监控口令。[下载采集脚本](./labmon.py?raw=true)
2. 在 Windows 上打开 PowerShell，把 `user@server` 换成自己的 SSH 用户名和主机地址，运行下面的命令。

   ```powershell
   ssh -N -L 8787:127.0.0.1:8787 user@server
   ```

3. 保持采集端和隧道运行。在 Strata 里将采集端地址填为 `http://127.0.0.1:8787`，输入刚设置的口令即可连接。

连接第二台服务器时，换一个本机端口。例如，隧道参数用 `8788:127.0.0.1:8787`，对应的采集端地址就填 `http://127.0.0.1:8788`。

</details>

### 技术栈

- **Windows 客户端**采用 C# 和 WPF，通过 Windows 系统 API 和 NVIDIA NVML 读取本机指标。
- **Linux 采集端**使用 Python 3.7+ 标准库，从 `/proc` 和 `nvidia-smi` 采集数据，以 HTTP 提供 JSON 快照。

GPU 监控支持 NVIDIA 显卡。驱动提供逐进程利用率时，Strata 会在进程表中显示。
