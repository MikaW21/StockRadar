# StockRadar 股市雷达

**Windows 上的 A 股看盘助手。** 在一张盘面里浏览自选股、查看分时和 K 线、对照四只股票。切回常用看盘软件后，StockRadar 可以继续扫描和提醒。

**[1.8 版](https://github.com/MikaW21/StockRadar/releases/tag/v1.8.0)**　[下载 StockRadar.exe](https://github.com/MikaW21/StockRadar/releases/download/v1.8.0/StockRadar.exe)　·　[下载完整 ZIP](https://github.com/MikaW21/StockRadar/releases/download/v1.8.0/StockRadar-1.8.zip)　·　[使用手册](StockRadar-1.8/README.md)　·　[看盘联动指南](StockRadar-1.8/docs/联动指南.md)

适用于 64 位 Windows 10 / 11，需 .NET Framework 4.8。直接运行 EXE 即可。完整 ZIP 另含源码、测试、构建脚本和说明。看盘、预警及 AI 窗口中的本地速览无需 API 密钥。

![StockRadar 1.8 深色行情页，左侧自选股和分时缩略图，右侧个股分时图](StockRadar-1.8/assets/home.png)

## 看盘时怎么用

| 想做什么 | 操作 |
| --- | --- |
| 按顺序翻看自选 | 在「行情」按 F6，按 ↑↓ 切股。直接敲代码或用 Ctrl+F 搜索，按 Enter 选中首行 |
| 看同一周期的不同股票 | 选日 K 或分钟 K 后在左侧换股。F5 在分时与日 K 之间切换，点「K 线」或在股票行按 Enter 放大 |
| 复盘一段走势 | 滚轮缩放、拖动平移，← → 查看相邻 K 线的开高低收与成交量，Home 和 End 跳到首尾 |
| 同时盯四只 | 按 Ctrl+4，按 Page Up 或 Page Down 换组。双击其中一格回到单股 |
| 自定义盘面 | 拖动中间分隔条，双击恢复。点行距图标切紧凑模式，点日月图标切换深浅色 |
| 核对外部行情 | 右键「扫描」或「热门」里的股票，打开东方财富或同花顺个股网页，也能只复制代码 |

![四股同列，按当前列表顺序排布，单击选择，双击返回单股](StockRadar-1.8/assets/desk-four.png)

| 直接看日 K 和成交量 | 浅色盘面与紧凑行距 |
| --- | --- |
| [![日 K、成交量和均线](StockRadar-1.8/assets/desk-daily.png)](StockRadar-1.8/assets/desk-daily.png) | [![浅色紧凑视图](StockRadar-1.8/assets/desk-light.png)](StockRadar-1.8/assets/desk-light.png) |

## 从自选名单到桌面预警

1. 从常用看盘软件导出 CSV、TXT、TSV 或 XLSX，拖入 StockRadar 并核对识别结果。导入名单最多 10,000 只，重点列表最多 50 只。
2. 切到「腾讯行情」，在「扫描 → 导入自选」看报价。需要提醒时进入「高级模式 → 扫描 → 弹窗设置」，选择规则，开启「扫描」和「弹窗」，核对范围和总开关，保存设置。
3. 从「预警」回查触发时间、股票和条件。第一次试用也可以切到「模拟行情」，点击「模拟预警」检查桌面通知效果。

[批量导入预览](StockRadar-1.8/assets/import-preview.png) · [热门与资金](StockRadar-1.8/assets/preview.png) · [弹窗示例](StockRadar-1.8/assets/market-popup.png) · [历史记录](StockRadar-1.8/assets/event-history.png)

## 看盘联动和 AI 解读

- **跟随其他软件**　点左侧「联动」，选允许读取的来源，先测试两只股票再打开跟随。支持同花顺、通达信、东方财富和益盟的窗口识别，实际效果取决于客户端版本和界面。默认关闭自动跟随，程序不会修改对方的自选股。
- **问当前股票**　从分时、K 线、跟随小窗或预警进入「AI 解读」。先查看本地数据，核对股票、时间、来源和图表周期。查看过的快照会保留，点「刷新」后才重新读取。
- **费用和隐私**　在线提问需自行配置 OpenAI API 密钥，按平台用量计费。仅主动发送时提交当前股票的相关快照、问题和有限的对话上下文。不会自动上传截图、整份自选名单或密钥文件。详见[使用说明](StockRadar-1.8/README.md)。

[联动设置](StockRadar-1.8/assets/link-settings.png) · [跟随小窗](StockRadar-1.8/assets/follow.png) · [AI 本地速览](StockRadar-1.8/assets/ai-market.png) · [发送前核对](StockRadar-1.8/assets/ai-evidence.png)

## 升级与校验

如果发布页加载较慢，也可以从仓库直接下载 [EXE](https://github.com/MikaW21/StockRadar/raw/main/StockRadar-1.8/StockRadar.exe) 或 [ZIP](https://github.com/MikaW21/StockRadar/raw/main/StockRadar-1.8.zip)。退出旧版，启动 1.8。首次使用会尝试沿用旧版设置和名单。本机数据位于 `%LOCALAPPDATA%\StockRadar`，发布包不含个人数据。可保留[旧版 1.6](StockRadar-1.6/README.md)作对照。

本版 EXE 未做代码签名，Windows 可能显示未知发布者。可用 PowerShell 的 `Get-FileHash -LiteralPath .\StockRadar.exe -Algorithm SHA256` 核对下载文件是否与本版一致。

| 1.8 文件 | SHA-256 |
| --- | --- |
| StockRadar.exe | `09DE3FCB3DE3A62B8286D7FF027C04275DB47E962427C68BF96920429BC9EAFE` |
| StockRadar-1.8.zip | `70F7251009F4A2978955F5AF5BA29842247B61E8717F9A23847DE4BF29FF1B42` |

[桌面端源码](StockRadar-1.8/src) · [扫描引擎](StockRadar-1.8/scanner) · [测试](StockRadar-1.8/tests) · [构建与打包脚本](StockRadar-1.8/scripts)

> 行情可能延迟或缺失，图表示例为测试时的快照。请核对报价时间和数据来源。软件不接入交易账户，不执行买卖操作。AI 输出仅供理解数据，不构成投资建议。StockRadar 独立开发，与所列客户端厂商无官方合作关系。
