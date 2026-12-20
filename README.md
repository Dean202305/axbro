# axbro

<img src="Source/Assets/AxbroLogo.png" width="96" height="96" alt="axbro 标志">

macOS 菜单栏 AI 额度看板。悬停或点击展开，固定到桌面后可以拖动。每个运行中的受支持应用占一格，可拖动角色调整顺序。

[下载 1.30.0 通用安装包](https://github.com/Dean202305/axbro/releases/download/v1.30.0/axbro-macos-v1.30.0.zip) · [使用说明](使用说明.md)

## 用量与权限

- Codex 显示账户实际返回的用量窗口、重置时间与本机任务。WorkBuddy 显示积分，DeepSeek Harness 显示余额，Claude 和 Antigravity 按可读取的套餐或额度显示。
- 看板每 5 秒检查数据，各客户端采样周期不同。客户端未公开数值时显示套餐或读取状态。积分和余额的提醒阈值可单独设置。
- 首次使用其他桌面客户端时，在系统设置 → 隐私与安全性 → 辅助功能中允许「axbro 额度助手」。常规更新保留原助手，更换助手或重置系统权限后可能需要再次授权。
- 额度和任务摘要保存在本机。天气功能可选，开启后使用定位和 Open-Meteo。

## 安装

从 [Releases](https://github.com/Dean202305/axbro/releases) 下载安装包 ZIP，解压后双击 `安装.command`。

要求 macOS 13+、已登录的 Codex，以及 Python 3（Homebrew 或 Command Line Tools）。安装包支持 Intel 和 Apple 芯片。当前为临时签名，尚未 Apple 公证；Apple 芯片版交叉编译，未在实体机器验证。

## 从源码构建

需要 macOS 与 Xcode Command Line Tools。运行：

```sh
./build.command
./启动.command
```

生成通用 `axbro.app`、额度助手和启动监听组件。运行 `./package.command` 生成安装包；`dist/`、构建产物及安装包不进入 Git。

## 验证

```sh
xcrun swiftc Source/Energy.swift Source/DesktopQuota.swift Source/test_energy.swift -o /tmp/axbro-energy-tests
/tmp/axbro-energy-tests
xcrun swiftc -parse-as-library Source/DesktopQuota.swift Source/test_desktop_quota.swift -o /tmp/axbro-desktop-tests -framework AppKit
/tmp/axbro-desktop-tests
python3 Source/test_monitor.py
python3 Source/test_ai_quota.py
python3 Source/test-local-isolation.py
xcrun swiftc -parse-as-library Source/Weather.swift Source/test_weather.swift -o /tmp/axbro-weather-tests -framework AppKit -framework SwiftUI -framework CoreLocation
/tmp/axbro-weather-tests
xcrun swiftc -parse-as-library Source/StatusQuotaIndicator.swift Source/test_status_icon.swift -o /tmp/axbro-status-tests -framework AppKit
/tmp/axbro-status-tests
```

## 数据说明

通过 Codex app-server 的只读 `account/rateLimits/read` 读取额度。任务数来自当前用户本机日志，等待输入也可能计入，不涵盖云端、其他设备及内部子代理。运行任务不代表持续消耗额度；未知数据不会伪造为零。

源码和安装包不含个人登录信息、聊天、用量、定位缓存或偏好。应用不调用模型、不兑换重置、不修改聊天。天气由 Open-Meteo 提供，需独立授权定位。

详见 [使用说明](使用说明.md)。个人工具，非 OpenAI 官方产品。
