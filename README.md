# axbro

每个正在运行的受支持桌面应用占一格，单排随应用数量加宽，超过屏幕宽度可横向滚动。Codex、Antigravity、WorkBuddy、DeepSeek Harness 和 Claude 各有独立角色。悬停时视线跟随，点击角色可互动。系统开启减少动态效果后停用动画。

百分比按实际剩余值控制角色活力。设置 → 最低提醒额度可分别设置积分、人民币和美元，默认为 100 积分、5 元、1 美元。余额为提醒值的 10 倍时体力为 100%，降至提醒值时为 10%，低于一半时进入求救状态。卡片始终显示原单位。开启声音提醒后，首次采样处于低值或从上方降至提醒值时提醒一次，恢复后可重新触发。

Codex 使用本机任务记录。其他四个桌面客户端根据当前窗口的生成和发送控件判断任务，后台会话可能无法识别。未知任务单独标明。旧采样、无比例套餐和无法读取的额度均不触发疲态或求救。
通过 macOS 辅助功能读取正在运行的桌面客户端。仅在系统允许后自动采样，无需复制配置、另登 CLI 或填写 API 密钥。

<img src="Source/Assets/AxbroLogo.png" width="96" height="96" alt="axbro 标志">

以 Codex 实时用量为主的 macOS 菜单栏看板，内置本机 AI 工具与额度检查。

- 菜单栏采用与应用 logo 同源的 a 形余量标志＋剩余百分比，固定占位、适配深浅色和高亮；悬停或点击展开，每 5 秒刷新。
- 标志颜色随余量由 100% 的绿色经过黄色平滑过渡到 0% 的红色；未知显示 —%，过期数据使用中性色和点标记。
主面板使用横向角色卡片，Codex 的主额度以圆环显示，第二额度仅在账户提供时显示。
单应用宽度为 300 pt。看板保留时间日期、任务、天气、重置及菜单操作。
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
- WorkBuddy 从账户菜单读取「积分余额」，不计入签到奖励、邀请或单次消耗。DeepSeek Harness 读取已连接客户端的余额。
- Antigravity 读取 Models & Usage 中的剩余比例。Claude Free 账单未给出余量时标明套餐。
- WorkBuddy 和 Antigravity 每两分钟检查，DeepSeek 每 15 秒、Claude 每 10 分钟检查。仅在目标应用处于后台时短暂打开账户菜单或设置页并尝试还原。前台操作或界面变化可能推迟更新。缓存仅用于当前应用进程，最长一小时，显示采样时间。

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
xcrun swiftc Source/Energy.swift Source/DesktopQuota.swift Source/test_energy.swift -o /tmp/axbro-energy-tests
/tmp/axbro-energy-tests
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
