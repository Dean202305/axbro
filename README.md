# axbro

主面板每秒检查运行中的受支持桌面应用，同一软件只显示一次。Codex 保留圆环，其他应用在下方逐项列出，超过五行可滚动。仅安装或仅运行命令行工具不会增加面板行数。Codex 未运行时菜单栏显示应用数。
首次运行检测到支持的应用后会自动配置可用的额度组件。登录和订阅授权由服务商管理。

<img src="Source/Assets/AxbroLogo.png" width="96" height="96" alt="axbro 标志">

以 Codex 实时用量为主的 macOS 菜单栏看板，内置本机 AI 工具与额度检查。

- 菜单栏采用与应用 logo 同源的 a 形余量标志＋剩余百分比，固定占位、适配深浅色和高亮；悬停或点击展开，每 5 秒刷新。
- 标志颜色随余量由 100% 的绿色经过黄色平滑过渡到 0% 的红色；未知显示 —%，过期数据使用中性色和点标记。
- 套餐与额度窗口实时识别：Pro 只有周额度时显示周圆环与套餐信息，Plus 两个窗口时显示双环；不虚构缺失额度。
- 单独运行 Codex 时为 270 × 227 pt，等大的仪表显示短期与每周剩余用量（短期线宽 8 pt、每周 6 pt），标签与重置日期对齐，保留实时时间和日期。
- 波形数字胶囊显示本机任务数；空闲显示“空闲”，未知状态单独呈现，悬停查看说明。
- 固定到桌面，记住固定状态与窗口位置。
- 低用量和重置声音提醒，可选择系统提示音，点击即播放。
- 定位城市与温度，天气图标及下方中文说明随天气与昼夜变化，独立于背景通透度。
- 白天保留原始比例天气素材，夜间晴天显示月亮；所有页面共享天气底色与毛玻璃。
- 设置旁的 ChatGPT 标志菜单可打开或退出 Codex。
- 随支持的 AI 桌面应用启动，全部退出后关闭。仅使用安装者自己的本机数据。

## AI 工具与额度

在设置或状态栏右键菜单打开。检测已登记的桌面应用与常见 CLI，显示安装/运行状态。

- Codex：实时显示账户实际额度窗口。
- Claude Code 自动接入 [statusLine](https://code.claude.com/docs/en/statusline)，首次修改时备份已有设置到同目录的 settings.axbro-original.json，保留已有状态栏命令的输出。仅保存额度摘要和时间。需要 Claude Code 的正常会话返回额度，桌面账号可能不同。
- Antigravity 自动查找 Google 签名的 agy，缺失时从官方清单下载到当前用户的 Library/Application Support/axbro/bin，验证 SHA-512 和 Google 签名。已授权时每分钟执行 [usage](https://antigravity.google/docs/cli/commands/usage/)，不修改系统 PATH。
- DeepSeek Harness 自动检查当前进程已有的 DEEPSEEK_API_KEY，仅向 api.deepseek.com 查询官方 API 余额，不推断其他供应商额度。WorkBuddy 和圆桌会谈等没有接通的工具保留查看指引。

## 安装

从 [Releases](https://github.com/Dean202305/axbro/releases) 下载安装包 ZIP，解压后双击 `安装.command`。

要求 macOS 13+、已登录的 Codex，以及 Python 3（Homebrew 或 Command Line Tools）。安装包支持 Intel 和 Apple 芯片。当前为临时签名，尚未 Apple 公证；Apple 芯片版交叉编译，未在实体机器验证。

## 从源码构建

需要 macOS 与 Xcode Command Line Tools。运行：

```sh
./build.command
./启动.command
```

生成通用 `axbro.app` 和启动监听组件。运行 `./package.command` 生成安装包；`dist/`、构建产物及安装包不进入 Git。

## 验证

```sh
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
