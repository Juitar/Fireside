## 下载与运行

- **[Fireside.exe](https://github.com/Juitar/Fireside/releases/download/v1.0.1/Fireside.exe)** · 下载后双击运行，无需安装或解压。
- **[Fireside.zip](https://github.com/Juitar/Fireside/releases/download/v1.0.1/Fireside.zip)** · 内含同一个程序、中文说明、示例截图和许可证。

支持 64 位 Windows，需要 .NET Framework 4.8。首次启用炉石日志后，如有提示请重启游戏。

## 本次更新

- 增加单文件 EXE 下载和独立的 SHA-256 校验文件。
- 许可证、说明和程序版权信息统一署名 Juitar。
- 设置页自动显示程序版本号。

已有用户退出旧版后替换 `Fireside.exe` 即可，现有设置和战绩会保留。可用 PowerShell 执行 `Get-FileHash .\Fireside.exe -Algorithm SHA256`，与本页的 `Fireside.exe.sha256` 对照。
