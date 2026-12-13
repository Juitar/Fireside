# HDT 起手助手

适用于 Windows 版《炉石传说》和 Hearthstone Deck Tracker。HDT [已于 2026 年 11 月 30 日停止支持第三方插件](https://help.hearthsim.net/en/articles/18470784-why-does-hdt-no-longer-support-plugins)，所以本程序独立运行，无需把文件放到 Plugins 目录。

## 运行依赖

Mulligan.exe 是单文件 Windows 桌面程序，界面已内嵌。运行需要 .NET Framework 4.8 系列，无需安装开发工具。HDT 无需一直开着，但要先用 HDT 选好套牌并生成本地配置、牌表和卡牌库。关闭 HDT 后，助手会沿用它最后保存的套牌，无法跟随游戏内切换。完全没有这些 HDT 数据文件时，当前版本无法正常匹配套牌。

局内提示还需要炉石持续写入 Power.log。首次取得数据和刷新统计需要联网，离线时仅能使用有效缓存。

## 使用

1. 打开 HDT，选中准备使用的套牌。确认 HDT 能正常跟踪炉石传说。
2. 双击 Mulligan.exe。首次启动会读取本机卡牌库、匹配牌表并联网获取统计。确认面板上显示正确的牌组名称和匹配张数。
3. 点击「预览悬浮窗」可试看 10 秒，拖动「高度」和「间距」调整位置。可选先手三张或后手四张。预览优先用本机 HDT 已缓存的卡图，缺少卡图时显示牌名。实战时只显示 HUD。
4. 保持助手运行，可以最小化。换牌时，助手自动按对手职业查询，按手牌顺序显示三张或四张提示，排除幸运币。提交换牌、切出炉石或进入第一回合时隐藏。桌面悬浮窗建议配合窗口化或无边框模式使用。

如果提示「套牌与起手不符」，请检查 HDT 选中的套牌和实际对局是否一致。若没有统计，先检查网络并点「刷新数据」。未收录的牌表不显示其他套牌的结果。没有对应职业的统计或仍在加载时，会明确标出正在显示全职业数据。

## 局内样式

- **统计 ＋ 留换条** 为默认样式，合并经典三格和 V2 风格的指针。起手胜率在左，套牌内排名居中，留牌率在右。对手、段位和样本数显示在右下角。
- **经典三格** 只显示三格数据。排名根据当前对局筛选下，套牌内有数据的不同卡牌按起手胜率从高到低排序。并列时取相同名次。排名靠前不代表一定适合保留。
- **V2 留换条** 只显示红黄绿指示条。白色指针偏左表示建议换，居中表示看搭配，偏右表示建议留。左右两侧的具体位置跟随留牌率。数据不足时显示灰色提示。
- 指针使用本地规则，不能反映官方模型根据同手其他牌及玩家勾选变化计算的组合推荐。局内样式可在窗口底部切换，关闭时自动保存。升级首次运行采用新布局的默认位置，原来的自动显示开关保留。

外观参考 [HDT 经典版控件](https://github.com/jbzdarkid/Hearthstone-Deck-Tracker/blob/master/Hearthstone%20Deck%20Tracker/Controls/Overlay/Constructed/Mulligan/ConstructedMulliganSingleCardHeader.xaml) 和 [V2 指示条](https://github.com/jbzdarkid/Hearthstone-Deck-Tracker/blob/master/Hearthstone%20Deck%20Tracker/Controls/Overlay/Constructed/Mulligan/V2/LinearGauge.xaml)。本工具独立实现，不需要安装其他插件。

## 数据与建议

[HSReplay 官方第三方 API](https://github.com/HearthSim/hsreplaynet-api-docs) 没有开放全站聚合统计。本工具通过 [Koloda 公共 API](https://api.kolodahearthstone.com/docs) 的 /v1/hsreplay/mulligan/decks 和 /v1/hsreplay/mulligan 获取标为 hsreplay 的统计。该服务独立于 HDT，覆盖范围、更新频率和可用性取决于它的公开索引。按主牌表的卡牌编号与数量完整匹配，未比较备牌。支持索引中收录的标准和狂野牌组。

默认近 30 天，合并先后手。同一牌表有多个段位时优先选择支持职业细分的段位，再按索引局数从多到少选择。界面标明实际段位、统计范围与样本局数。返回同体系或同职业的汇总数据时会额外标注。总局数指当前筛选下的对局数，并非单卡样本量。

留牌率与起手胜率来自接口的 keep_percentage 和 opening_hand_winrate。建议由本地规则计算，仅供参考，未使用 HSReplay 官方付费推荐模型，也没有考虑手牌组合或重复牌的额外影响。举例来说，当整体胜率为 55% 时，起手胜率为 53% 对应低 2 个百分点。

| 提示 | 规则 |
| --- | --- |
| 建议留 | 留牌率至少 70%，起手胜率不低于整体胜率减 2 个百分点 |
| 建议换 | 留牌率至多 30%，起手胜率不高于整体胜率加 2 个百分点 |
| 看搭配 | 其他有完整统计的情况 |
| 待判断或暂无数据 | 筛选后不足 200 局或必要数据缺失 |

## 本地文件与网络

只读 HDT 的 config.xml、PlayerDecks.xml、CardDefs/CardDefs.base.xml、预览用 Images/CardImages 卡图缓存和炉石最新日志目录中的 Power.log。请求使用公开套牌编号、模式、段位、时间范围、先后手筛选及对手职业。不会发送本机日志、战网昵称、账号令牌或手牌，不修改游戏和 HDT 文件，不执行点击操作。

缓存和界面设置在 %LOCALAPPDATA%\MulliganCompanion。缓存正常复用 6 小时，刷新失败时可用 7 天内的历史缓存并标明旧数据。服务返回的数据日期超过 7 天时不采用。

## 从源码构建

在项目根目录直接打开 `Mulligan.sln`。主程序位于 `Mulligan.csproj`，源码在 `src`，测试项目位于 `tests\Checks.csproj`。在 Visual Studio 中以 Mulligan 为启动项目，按 F5 调试。Debug 和 Release 分别输出到 `bin\Debug` 和 `bin\Release`。测试项目不需要联网即可运行默认检查。

使用 Visual Studio 2022 或 MSBuild 17 构建时优先使用 .NET Framework 4.8 目标包。本机仅安装运行时和 Build Tools 时，项目会回退到系统的 64 位 WPF 程序集。

Windows 64 位，使用 .NET Framework 4.8 系列自带的 C# 编译器和 WPF。项目根目录运行 `powershell -NoProfile -File .\build.ps1`，生成 dist\Mulligan.exe，并运行不需要联网的模拟测试。

开发机集成检查可执行 `.\.work\Checks.exe --ui`，要求 HDT 当前牌表已被索引收录、有对牧师统计以及过往的 Power_old.log。此命令会使用真实接口或有效缓存，回放历史日志，在屏幕外检查 WPF 窗口并生成本地预览。加上 --online 可强制刷新索引和对牧师统计。

已在开发机回放 39 局历史日志，检查了 720p、1080p、1440p 下三种样式和两种起手共 18 种窗口布局，另测了分段写入、重复牌、硬币排除、窗口显示和职业切换。尚未在正在进行的实战中目测卡牌对齐效果。
