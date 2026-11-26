# AGY 思考翻译悬浮窗 (AGY Thinking Translator)

零侵入、完全合规、零第三方依赖的 **Antigravity** 思考过程（Thinking）实时中文翻译 Windows 桌面悬浮窗。

## 核心特性

- **零侵入 100% 合规**：仅在本地以只读方式增量监听 `~/.gemini/antigravity/brain/*/.system_generated/logs/transcript.jsonl`，不修改客户端文件、不开启调试端口、不触碰任何 OAuth 凭证。
- **逐像素分层透明（纯文字悬浮）**：基于 Windows 原生 WPF `AllowsTransparency`，透明度调节（`0%`～`100%`）仅作用于背景、卡片与顶栏/底栏；**翻译正文始终保持 100% 实心不透明**（低透明度下自动叠加柔和描边阴影），鼠标移开时其余元素可彻底隐形，移入时自动显形。
- **系统托盘驻留**：无任务栏图标、无黑框启动闪屏，常驻 Windows 系统托盘区，支持左键唤出/右键菜单（显示隐藏、折叠胶囊、切换置顶、设置、退出）。
- **智能显隐与窗口控制**：
  - 默认「跟随 Antigravity」：仅当 Antigravity 或悬浮窗处于前台时自动浮现，切走自动隐藏；点击图钉可切换「全局置顶」。
  - 支持自由拖动、左/右/下/双角边缘缩放、折叠为紧凑小胶囊、浅色/深色主题切换以及窗口位置与尺寸记忆。
- **双引擎翻译 + 系统代理**：
  - 默认免费免 Key 的 **Google GTX**（自动读取 Windows 系统代理，429/503 自动降级至备用词典接口，串行限速防封）。
  - 支持在设置中切换 **OpenAI 兼容 API**（Gemini AI Studio / DeepSeek / OpenAI / 本地 Ollama 等）。

## 运行要求

- **操作系统**：Windows 10 / Windows 11（内置 .NET Framework 4.x WPF + PowerShell）
- **运行时**：[Node.js](https://nodejs.org/) 18 及以上版本（无需 `npm install`，零第三方依赖）

## 快速开始

1. 下载或克隆本仓库到本地：
   ```bash
   git clone https://github.com/soda-cloud0912/agy-thinking-translator.git
   ```
2. 双击根目录下的 **`启动思考翻译悬浮窗.cmd`** 即可启动。
3. 悬浮窗默认驻留在系统托盘区（右下角蓝色「译」字图标），点击右上角 `⚙` 可调整背景透明度、翻译引擎与代理设置。

## 目录结构

```text
agy-thinking-translator/
├── 启动思考翻译悬浮窗.cmd     # 一键无窗启动入口
├── package.json               # 项目元信息（零依赖 ESM）
├── LICENSE                    # MIT 开源协议
├── README.md
├── scripts/
│   ├── launch-hidden.vbs      # WScript 静默启动包装器
│   ├── launcher.ps1           # 启动 Node 后端并编译运行 WPF 悬浮窗
│   └── WpfApp.cs              # 原生 WPF 分层透明悬浮窗 + 托盘驻留
├── src/
│   ├── server.mjs             # 本地 HTTP + SSE 服务（仅绑定 127.0.0.1）
│   ├── watcher.mjs            # 只读增量监听 transcript.jsonl 与翻译队列
│   ├── translator.mjs         # Google GTX / 备用接口 / OpenAI 兼容翻译 + 代理隧道
│   └── config.mjs             # 配置读写与 LRU 翻译缓存
└── public/                    # 备用 Web UI 静态资源
```

## 开源协议

[MIT License](./LICENSE)
