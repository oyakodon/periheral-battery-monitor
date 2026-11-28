# Periheral Battery Monitor

接続中の周辺機器のアイコンと残量を最大3台まで表示します。

![](images/screenshot.png)

- オーバーレイを左クリックすると残量一覧を表示
- 右クリックで、設定・表示するモニター・表示位置・今すぐ更新・終了を選択可能

## ダウンロード

[Windows x64 版をダウンロード](https://github.com/oyakodon/periheral-battery-monitor/releases/latest/download/PeripheralBatteryMonitor.exe)

## Windows で起動

Windows の PowerShell で .NET 10 SDK を入れます。インストール済みなら `dotnet --list-sdks` で確認できます。

```powershell
winget install --id Microsoft.DotNet.SDK.10 --exact
```

インストール後に PowerShell を開き直し、`peripheral-battery-monitor` フォルダーで実行します。通常モードはオーバーレイで起動します。実行中にもう一度起動するとメイン画面が開きます。ターミナルから実行中は `Ctrl+C` でも終了できます。

```powershell
dotnet run
```

## Release ビルド

.NET 10 SDK を入れた Windows の PowerShell で、プロジェクトフォルダーから実行します。

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

配布用の実行ファイルは `publish/PeripheralBatteryMonitor.exe` に生成されます。
