## Fireside 首个公开版本

在下方 **Assets** 下载 **Fireside.zip**，解压后直接运行 **Fireside.exe**。支持 64 位 Windows，需要 .NET Framework 4.8。首次启用炉石日志后，如有提示请重启游戏。

- 自动识别标准和狂野套牌，结合对手职业显示留牌率、起手胜率和建议。
- 局内显示剩余牌库、对方公开出牌和各手牌位置的持有回合。
- 按套牌查看个人战绩，根据已公开的原牌和可追溯的复制关系匹配参考牌表，支持复制主牌代码。
- 三套界面皮肤，可导入自己的背景，调整暗度、缩放方式和悬浮窗位置。

统计由 Koloda 提供的 HSReplay 公开数据支持。可用牌表和分职业样本有限，匹配结果仅供参考。程序不会读取未公开的手牌内容。

可用 PowerShell 执行 `Get-FileHash .\Fireside.zip -Algorithm SHA256`，与同一版本的 `Fireside.zip.sha256` 对照。
