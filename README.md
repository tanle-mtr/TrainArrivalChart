# 列车到站时间图生成器（TrainArrivalChart）

<p align="center">
  <img src="https://img.shields.io/badge/License-MIT-brightgreen?style=for-the-badge" alt="MIT License"/>
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet" alt=".NET 8"/>
  <a href="https://github.com/tanle-mtr/TrainArrivalChart/releases"><img src="https://img.shields.io/badge/Download-Releases-blue?style=for-the-badge" alt="Releases"/></a>
</p>

一款**专门用于制作和生成「列车到站/到发时间图」**的独立 Windows 桌面软件，基于 **12306 实时公开数据**绘制，采用 C# WPF 原生矢量绘图，**纯桌面应用，无网页端**。

---

## 🚀 下载与运行（推荐普通用户）

1. 前往 [**GitHub Releases**](https://github.com/tanle-mtr/TrainArrivalChart/releases) 下载最新版的 **`TrainArrivalChart.exe`**（约 68 MB 单文件绿色程序，可自行重命名为中文名）。
2. **双击即可运行**，无需安装！软件已自包含 .NET 8 桌面运行时，目标电脑**不需要安装 .NET 或任何运行环境**（支持 Windows 10 / 11 64 位）。
3. 软件启动后会**自动拉取默认车站「广州」**的实时数据（并发读取详情约需 15～25 秒，进度条实时显示），拉完自动绘制列车到发时间图。

## ✨ 功能特性

- **任意车站实时拉取**：支持输入中文站名（如 `广州`、`深圳北`）、拼音全拼/简拼（如 `guangzhou`、`gz`）或 12306 三字电报码（如 `GZQ`），内置常用大站快捷按钮；支持自选乘车日期。
- **100% 真实到站与候乘数据**：
  - 车次、始发站、终到站、计划到达与发车时刻；
  - **真实候车室与检票口**（逐趟并发从 12306 车次详情接口读取，如 `1B`、`2`、`3`，未公布则标“未公布”）；
  - **真实正晚点分钟数**（仅当接口明确返回晚点时间时显示“正点 / 晚点X分”，未查询到的如实标 `—`，绝不编造）。
- **自由时间范围与筛选（修改即秒级重绘，无需重复联网）**：
  - 自定义起止时间 `HH:mm`（结束时间小于开始时间时自动按跨零点计算）；
  - 快捷时段：全天、早高峰、午间、下午、晚间、未来 3 小时；
  - 车型筛选（全部 / G / D / C / 普速）、仅晚点、仅有真实检票口、关键字搜索（车次 / 到发站 / 检票口）。
- **专业图表与超清导出**：
  - 横轴为自适应时间刻度，每一行为一趟列车：蓝圆＝到达、绿方块＝发车、浅蓝色带＝停站区间、空心符号与橙色虚线＝晚点偏移轨迹；
  - WPF 原生矢量绘制，支持鼠标左键拖动平移、`Ctrl + 滚轮` 缩放、“适应宽度”一键复位；
  - **导出 2x 超高清 PNG 图片**、**一键复制图片到剪贴板**（直接粘贴进微信/QQ/Word）、**导出当前筛选数据 CSV**（UTF-8 BOM，Excel 直接打开不乱码）。
- **离线缓存保护**：拉取成功自动在 `%LocalAppData%\TrainArrivalChart\cache` 保存 JSON 缓存，支持“加载本地缓存（离线秒开）”与断网自动回退。

## 🛠️ 开发者构建指南

本项目为零第三方 NuGet 包依赖的原生 C# WPF 工程，环境只需 **.NET 8 SDK**（或更高版本 SDK）。

```bash
# 普通编译（输出 bin/Release/net8.0-windows/TrainArrivalChart.exe）
dotnet build -c Release

# 发布自包含单文件绿色版（输出至 dist/）
dotnet publish TrainArrivalChart.csproj -c Release -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:PublishTrimmed=false \
  -o ./dist
```

## 📄 许可证（License）

本项目采用宽松的 **[MIT License](./LICENSE)** 开源：

- 你可以自由地使用、复制、修改、合并、发布、分发、再授权甚至**用于商业目的**；
- 唯一要求是请在软件的副本或主要部分中**保留原作者的版权声明和本 MIT 许可声明**。

> **数据使用须知**：本软件仅为数据可视化工具，车次时刻、候车室、检票口与正晚点数据来源于 12306 公开互联网接口，与铁路官方无关。请合理使用接口、遵守铁路官方服务条款，勿对软件展示内容进行误导性传播。

## ☕ 赞助支持

如果这个工具对你有帮助，欢迎扫码请作者喝杯奶茶，支持持续维护与更新～

<p align="center">
  <img src="./docs/images/wechat-sponsor.png" width="260" alt="微信支付赞助码" />
</p>
<p align="center">微信支付 · 感谢每一位支持者</p>
