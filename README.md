# Remote Game

> **.NET 10 デスクトップ版（試験版）**　[WebRTC・NVDEC 対応 ZIP](https://github.com/akrym1582/remote-game/releases/download/v0.1.0-desktop.3/remote-game-desktop.zip) ｜ [起動手順とブラウザ版との遅延比較](docs/Desktop.md) を参照してください。

> **ブラウザー版**　[最適化版 Web ZIP と Linux ホスト](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-linux.3) ｜ [導入手順](docs/LinuxHost.md)

> **Azure App Service**　[導入手順とダウンロード](docs/AppService.md) から、Entra ID で保護したプロキシと VM の起動・停止画面を利用できます（検証版）。

> **IIS 検証版**　IIS を使う場合は [IIS 導入手順](docs/IIS.md) を参照してください。Windows 配布版 v0.1.0-alpha.2 には IIS 対応が含まれていません。

Windows PC の画面を、別の PC やスマホのブラウザから見て操作できるアプリです。操作される側を「ホスト」と呼びます。Windows 配信ホストに加え、このブランチでは Linux の X11 / Wayland 配信ホストを試せます。対応範囲と準備は [Linux 配信ホスト](docs/LinuxHost.md) を参照してください。接続の全体像は [アーキテクチャ図](docs/Architecture.md) にまとめています。

**[Windows 版をダウンロード（v0.1.0-alpha.2・ZIP）](https://github.com/akrym1582/remote-game/releases/download/v0.1.0-alpha.2/remote-game-win-x64-unsigned.zip)**　｜　[リリース一覧](https://github.com/akrym1582/remote-game/releases)

> 現在は未署名のテスト版です。Windows GPU 実機での動作確認はまだ終わっていません。まず検証用 PC で試し、インターネットには一般公開しないでください。

**開発版の低遅延設定**　[方式別の遅延早見表](docs/Latency.md) ・ [おすすめの設定と描画方式の選び方](docs/Realtime.md) ・ [測定手順](docs/Benchmark.md)。90 / 120 fps、WebGPU、混雑時の解像度調整、デスクトップの GPU 直接表示は上の配布版には含まれません。

## 1. ホストにアプリを用意する

Windows 11 x64 と、H.264 のハードウェアエンコードに対応した NVIDIA または AMD の GPU が必要です。GPU ドライバーをインストールし、Windows にサインインしておきます。

1. [リリースページ](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-alpha.2) の **Assets** から `remote-game-win-x64-unsigned.zip` をダウンロードします。Web 画面も入っているので、この ZIP だけで十分です。
2. エクスプローラーで ZIP を右クリックし、**すべて展開** を選びます。展開先は `C:\RemoteGame` とします。`Host.exe`、`rtc.exe`、`RemoteMedia.dll`、`wwwroot` を一緒に置いてください。
3. [Microsoft の .NET 10 ダウンロードページ](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0) で **SDK 10 の Windows x64 インストーラー**を選び、インストールします。初回テスト用の HTTPS 証明書を作るために SDK を使います。アプリのビルドは不要です。
4. [FFmpeg の Windows 向け配布先](https://ffmpeg.org/download.html#build-windows) から **8.0 系・Windows x64・shared 版**を入手します。展開したフォルダー内の `bin` を丸ごと `C:\ffmpeg\bin` に置きます。`ffmpeg.exe` のほかに `avcodec-62.dll`、`avfilter-11.dll`、`avutil-60.dll` があることを確認します。

## 2. 初回だけ、証明書とパスワードを設定する

スタートメニューで「PowerShell」を検索し、通常の権限で開きます。次のコマンドを **1 行ずつ** 実行してください。

```powershell
cd C:\RemoteGame
dotnet dev-certs https --trust
.\Host.exe password
```

- 証明書の確認画面が出たら、今作成したこの PC 用の開発証明書であることを確認して許可します。
- `New password (12-128)` と表示されたら、Remote Game 専用のパスワードを 12〜128 文字で入力し、Enter を押します。入力した文字は表示されません。

## 3. ホストを起動する

同じ PowerShell に以下を貼り付けます。**次回からはこの手順から**始めてください。

```powershell
cd C:\RemoteGame
$env:Path = "C:\ffmpeg\bin;$env:Path"
$env:Origin = "https://localhost:7443"
$env:ASPNETCORE_URLS = $env:Origin
.\Host.exe
```

起動してもメッセージが表示されないことがあります。PowerShell は開いたままにします。この設定では同じ PC からだけ接続できます。

## 4. 画面が映るか確認する

1. ホスト上の Edge または Chrome で **[https://localhost:7443](https://localhost:7443)** を開きます。証明書の警告が出たら接続を中止し、[困ったとき](docs/Troubleshooting.md) を確認してください。
2. 右上の **設定** で「低帯域」を選び、通信方式を **WebSocket**、コーデックを **H.264**、音声受信をオフにして **設定を適用** を押します。
3. 手順 2 のパスワードを入力し、**接続する** を押します。接続先名は空欄で構いません。
4. Windows の画面が映れば成功です。同じ PC ではブラウザが入れ子に映ります。ここでは操作せず、上部の電源ボタンで切断し、PowerShell で **Ctrl+C** を押して終了します。

![Remote Game の接続画面。ホスト URL は表示例です](docs/login.png)

## 5. 別の PC やスマホから操作する

[別端末から接続する手順](docs/RemoteAccess.md) に進んでください。操作する端末はブラウザだけで使えます。接続先にはホスト専用の HTTPS アドレスを使います。

|やりたいこと|操作|
|---|---|
|キーボード・マウスを使う|映像をクリックするか「操作」を押す|
|入力を解除する|Esc または「停止」|
|音を出す|設定で「音声受信」をオンにして適用し、音量を上げる|
|パスワードを忘れた|ホストを停止し、同じ Windows ユーザーで手順 2 の最後のコマンドを再実行する|

ゲームパッドには別途署名済みドライバーが必要です。今回の配布版には含まれません。

開発版の Windows ホストは導入済みの ViGEmBus を自動で使用し、利用できないときは従来の HID に戻ります。[開発版のゲームパッドと描画手順](docs/Controllers.md) に XInput、SDL2、仮想 Xbox、Worker と遅延の測定結果をまとめています。

[困ったとき](docs/Troubleshooting.md) ・ [Azure の設定](docs/AzureSetup.md) ・ [安全に使うために](docs/Security.md) ・ [動作確認状況](docs/Progress.md)

## 開発者向け

[ソースからビルド](docs/EnvironmentSetup.md) ・ [設計](docs/Architecture.md) ・ [通信仕様](docs/Protocol.md) ・ [ドライバー](docs/DriverDevelopment.md) ・ [検証表](docs/TestMatrix.md) ・ [性能測定](docs/Benchmark.md) ・ [ライセンス](THIRD_PARTY_NOTICES.md)

## 遅延を抑えるには

**初期設定は低遅延モード（「安定性優先」オフ）です。** 開発版の低遅延 WSS では「WSS 描画」の「自動」で Worker Canvas2D を使います。専用 Worker で映像の受信・復号・描画を行い、起動できない場合は通常の Canvas2D に切り替えます。配布中の linux.3 の既定は Canvas2D です。WebRTC で接続した場合、WSS の描画設定は影響しません。

設定を手動で保存している場合はその選択を優先します。既定に戻すには、歯車から「WSS 描画」→「自動」→「設定を適用」を選びます。画面がカクつくときは「Canvas2D」や「WebGL2」も試せます。[描画方式の選び方](docs/Realtime.md)

マウス移動は最初のイベントを画面更新を待たずに送り、連続した移動は約 5 ms ごとにまとめます。WebRTC は対応ブラウザーで映像の受信バッファーを短くするよう要求します。映像のカクつきが増えたら「安定性優先」をオンにしてください。タッチパッドのボタンはどちらでも押したときと離したときに送信します。

旧版から更新する場合は、直接接続では Host.exe を終了して新しい ZIP を別フォルダーに展開し、そちらから起動してください。App Service 経由では新しい remote-game-appservice.zip を再デプロイします。更新後はブラウザーを再読み込みしてください。[測定方法と結果](docs/Benchmark.md)
