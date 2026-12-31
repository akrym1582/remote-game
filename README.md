# Remote Game

Windows 11 x64 の対話デスクトップを Chromium から操作する開発版です。1 ホスト・1 操作者・1 パッドを対象にしています。Windows 実機での検収前です。インターネットへの一般公開は避け、まず隔離した検証環境で使用してください。

![接続画面](docs/login.png)

## 初回起動

1. [環境準備](docs/EnvironmentSetup.md) に従い、Windows 11 の GPU ドライバー、FFmpeg 8.0 shared、.NET 10、証明書を用意します。Azure では先に [接続元と画面](docs/AzureSetup.md) を確認してください。
2. ソースからビルドする場合はリポジトリ直下で次を実行します。発行済みホストを使う場合は ZIP の内容を artifacts/host に展開し、ビルドを省略します。

```powershell
$env:FFMPEG='C:\SDK\ffmpeg-8'
./tools/Setup-Windows.ps1
./tools/Build-All.ps1
./tools/Test-All.ps1
```

3. 通常ユーザーの対話セッションで初回パスワードを設定します。TLS 証明書は接続先 DNS 名に一致する、端末で信頼されたものを使ってください。下記は PEM の例です。

```powershell
./artifacts/host/Host.exe password
$env:FFMPEG='C:\SDK\ffmpeg-8'
$env:ASPNETCORE_Kestrel__Certificates__Default__Path='C:\TLS\fullchain.pem'
$env:ASPNETCORE_Kestrel__Certificates__Default__KeyPath='C:\TLS\private.key'
./tools/Run-Host.ps1 -Origin https://game.example.com:7443
```

4. 同じ HTTPS URL を端末で開きます。設定でまず低帯域、WebSocket、H.264、音声なしを選び、パスワードを入力します。表示を確認してから自動選択、音声、画質を試してください。別ホストは URL と任意の名前を入力して保存し、移動してから改めてログインします。保存先はサイト単位です。
5. 映像をクリックするか「操作」で入力を開始します。Esc・停止・タブ移動で解除します。「統計」でコーデック、モード、描画、通信量を確認できます。全画面、音量、設定、切断は上部のボタンを使用します。パッドには [署名済み VHF ドライバーとローカルブローカー](docs/DriverDevelopment.md) が必要です。XInput 専用ゲームでは使えない場合があります。
6. 終了はブラウザで切断後、ホストで Ctrl+C。パスワード再設定は同じユーザーで password を再実行して再起動します。

[実装と未検証箇所](docs/Progress.md) ・ [設計](docs/Architecture.md) ・ [プロトコル](docs/Protocol.md) ・ [セキュリティ](docs/Security.md) ・ [試験表](docs/TestMatrix.md) ・ [性能測定](docs/Benchmark.md) ・ [トラブル対応](docs/Troubleshooting.md) ・ [依存条件](THIRD_PARTY_NOTICES.md)
