# Azure App Service からゲーム VM を使う（検証版）

ブラウザー → Windows App Service（Entra ID 認証・管理画面・ゲーム画面・YARP）→ VNet 内の Windows VM（Host.exe、HTTPS 7444）。VM 停止中も管理画面を開けます。既存の直接接続・IIS は別の起動方法として残ります。1 台の Host.exe は同時に 1 つの公開 URL に対応します。

[接続構成と通信経路の図](Architecture.md)

## 1. ダウンロード

[App Service 検証版](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-alpha.2) から次のファイルを取得します。

- remote-game-appservice.zip はそのまま Azure にアップロードします。
- remote-game-vm-tools.zip はゲーム VM で展開します。Run-AppServiceBackend.ps1 を [Windows 版](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-alpha.2) の展開先で Host.exe の隣に置きます。配布物は未署名です。出所と SHA256SUMS.txt を確認してください。

## 2. Azure ポータルで入口を準備

1. VM と同じリージョンに Windows の Web アプリを用意します。コード発行、.NET 10、64 ビット、VNet 統合対応プラン、1 インスタンスを選びます。App Service は VM の停止中も課金対象になり得ます。
2. HTTPS のみをオン、最低 TLS 1.2 以上、Web ソケットをオンにします。「認証」から Microsoft を追加し、組織の単一テナント、認証必須、未認証は Microsoft ログインへリダイレクト、除外パスなしに設定します。可能なら Entra 側でもユーザー割り当てを必須にして自分だけを許可し、MFA を適用します。認証ヘッダーは App Service が管理します。組み込み認証を無効化したり、同名の環境変数やヘッダーを手動で設定したりしないでください。
3. VM の NIC でプライベート IPv4 を固定します。App Service の「ネットワーク」→「仮想ネットワーク統合」で VM と通信できる専用の統合サブネットを指定します。VM の NSG と Windows ファイアウォールで TCP 7444 はそのサブネットからだけ許可し、他の VNet 内の送信元も拒否します。インターネットには開放しません。VM への管理接続は Bastion や VPN を使います。
4. ポータルで Web アプリの既定ドメインをコピーします。以下の URL と IP は必ず自分の値に置き換えます。

## 3. VM の準備

[README](https://github.com/akrym1582/remote-game#readme) の Windows 版手順に沿って .NET 10、ゲーム用パスワードを準備します。Windows ホスト alpha.7 には FFmpeg DLL が入っています。同梱 DLL を使う場合は最新版の Run-AppServiceBackend.ps1 を使います。通常のホスト起動手順は実行しません。普段ゲームをするユーザーで PowerShell を開き、Host.exe のフォルダーで実行します。

```powershell
$ip = '10.0.1.4'
$url = 'https://example.azurewebsites.net'
./Run-AppServiceBackend.ps1 -PrivateIp $ip -Origin $url -CreateCertificate
```

表示された長い 1 行は証明書の公開部分です。秘密鍵はユーザーの証明書ストアに残ります。再表示は次のコマンドを使います。

```powershell
Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq "CN=RemoteGame-$ip" | ForEach-Object { [Convert]::ToBase64String($_.RawData) }
```

有効期間は 1 年です。更新や IP・ドメイン変更時は既存の対象証明書を確認して入れ替え、App Service 側も更新します。専用証明書の読み込み時だけ自己署名を許可します。プロキシは証明書の一致、有効期限、名前を検証します。

## 4. VM 操作を許可する（任意）

Web アプリの「ID」でシステム割り当てマネージド ID をオンにします。Azure 管理者が「アクセス制御 (IAM)」で以下の 3 つの Actions だけを持つカスタムロールを作り、**対象 VM のスコープだけ**でこの ID に割り当てます。所有者・共同作成者の権限やクライアントシークレットは不要です。

```text
Microsoft.Compute/virtualMachines/instanceView/read
Microsoft.Compute/virtualMachines/start/action
Microsoft.Compute/virtualMachines/deallocate/action
```

## 5. 設定してデプロイ

Web アプリの「環境変数」→「アプリ設定」に以下を登録し、適用します。

|名前|値|
|---|---|
|PublicOrigin|手順 3 の URL（末尾の / なし）|
|OwnerObjectId|Entra ID → ユーザー → 自分 → オブジェクト ID。アプリの ID とは異なります|
|BackendIp|手順 3 の IP のみ|
|BackendCertificate|手順 3 で出力した長い 1 行|
|VmResourceId|任意。VM → プロパティ → リソース ID を /subscriptions/ から最後まで。省略で VM 管理無効|

Azure Cloud Shell の Bash に remote-game-appservice.zip をアップロードし、対象のサブスクリプション、リソースグループ名とアプリ名を確認して専用サイトへ配置します。既存サイトの内容は置き換わります。

```bash
az account show --query name
az webapp deploy --resource-group YOUR_GROUP --name YOUR_APP --src-path remote-game-appservice.zip --type zip
```

## 6. 遊ぶとき

1. PublicOrigin を開き、Microsoft アカウントでサインインします。VM が停止中なら「VM を起動」を押します。起動すると課金が再開します。表示は 15 秒ごとに更新されます。
2. Windows に対話ログインして、次を実行します。VM の電源操作だけでは Windows にログインできません。画面ロック中や RDP 切断時は画面取得に失敗する場合があります。

```powershell
$env:FFMPEG='C:\ffmpeg'
./Run-AppServiceBackend.ps1 -PrivateIp 10.0.1.4 -Origin https://example.azurewebsites.net
```

3. 「ゲーム画面を開く」→ ホストのパスワードでログインします。まず WSS と H.264 で確認します。WebRTC の UDP は App Service を通りません。必要に応じて TURN を別途用意します。
4. 終了時はゲームを保存して配信を停止し、管理画面で「停止・割り当て解除」を押します。「割り当て解除済み」まで確認します。ディスクや固定 IP、App Service などの費用は残ります。サインアウトだけでは VM は停止しません。

## 困ったら

- 403 は Entra テナントと本人の ID、組み込み認証、URL を確認します。管理操作だけ失敗する場合は VM スコープの権限と反映待ちを確認します。
- 502 は VM の起動状態、Host.exe、証明書、VNet とファイアウォールを確認します。VM 操作の応答が途切れたら、再実行する前にポータルで状態を確認します。
- 既存の直接接続に戻す場合は専用 Host.exe を終了し、従来の起動手順を使います。公開ポートを追加する必要はありません。
- ソースから作る場合は開発環境を準備し、リポジトリ直下で PowerShell 7 の ./tools/Build-AppService.ps1 を実行します。出力は artifacts/remote-game-appservice.zip です。
