# 別の PC やスマホから接続する

[README の初回テスト](../README.md) で画面を確認し、ホストを Ctrl+C で停止してから進めます。別端末で localhost を開くと、その端末自身に接続してしまいます。

Azure App Service の公開 URL を入口にする場合は、[App Service 経由の設定手順](AppService.md) を参照してください。

## 先に用意するもの

接続すると Windows デスクトップ全体を操作できます。信頼できるネットワークや VPN 内で使ってください。会社や Azure の PC で設定が分からない場合は、管理者に次の 3 点を依頼してください。

- 接続する端末からホストに届く名前。以下では例として `game.example.com` を使います。
- その名前に対応し、接続する端末が信頼する HTTPS 証明書と秘密鍵。以下では PEM 形式のファイルを使います。秘密鍵はホスト上でアクセスを制限し、スマホにはコピーしません。
- 接続する端末からホストへの TCP 7443 の許可。接続元を限定します。[Azure の場合はこちら](AzureSetup.md)。

## ホストで起動する

通常の PowerShell を新しく開き、以下の **ホスト名と証明書・秘密鍵の場所** を実際の値に置き換えて実行します。ブラウザで指定する URL は Origin と同じです。

```powershell
cd C:\RemoteGame
$env:Origin = "https://game.example.com:7443"
$env:ASPNETCORE_Kestrel__Certificates__Default__Path = "C:\TLS\fullchain.pem"
$env:ASPNETCORE_Kestrel__Certificates__Default__KeyPath = "C:\TLS\private.key"
$env:ASPNETCORE_URLS = "https://0.0.0.0:7443"
.\Host.exe
```

この例ではホストの全 IPv4 アドレスで接続を待ちます。起動前にファイアウォールの接続元制限を確認してください。ホストはサインインしたままにします。

## 操作する端末で接続する

1. 必要なら VPN に接続し、Edge または Chrome で上の Origin に設定した URL を開きます。証明書の警告が出た場合は続行しないでください。
2. 接続先の URL を確認します。最初は「低帯域」「WebSocket」「H.264」「音声受信オフ」を選びます。
3. ホストで設定した Remote Game のパスワードを入力し「接続する」を押します。操作できるのは同時に 1 人です。
4. 映像が安定したら音声受信、画質、通信方式の自動選択を順に試します。設定はサイトごとに保存されます。
5. 終了時は上部の電源ボタンで切断し、ホスト側の PowerShell で Ctrl+C を押します。

[接続できないとき](Troubleshooting.md) ・ [最初に戻る](../README.md)
