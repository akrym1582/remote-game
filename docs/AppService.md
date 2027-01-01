# Azure App Service 経由でゲーム VM に接続する（検証版）

外出先のブラウザから Azure の Windows VM を操作する手順です。ブラウザに公開するのは App Service の **HTTPS 443** です。App Service は VNet を通して、ゲーム VM のプライベート IP の **HTTPS 7444** に接続します。

```mermaid
flowchart LR
    Browser["操作端末のブラウザ"] -->|"HTTPS / WSS · 443"| App["Windows App Service<br/>Entra ID・Web 画面・YARP"]
    App -->|"VNet 統合・HTTPS / WSS · 7444"| Host["Windows ゲーム VM<br/>Host.exe と専用証明書"]
    App -.->|"任意 · VM の起動・割り当て解除"| Azure["Azure VM 管理 API"]
```

まず App Service で Entra ID にサインインし、ゲーム画面ではホストのパスワードを入力します。VM が停止していても App Service の管理画面は開けます。同じ Host.exe は同時に一つの公開 URL に対応します。[通信経路の詳細](Architecture.md)

## 1. ダウンロード

|使用場所|ファイル|
|---|---|
|Azure にデプロイ|[remote-game-appservice.zip](https://github.com/akrym1582/remote-game/releases/download/v0.1.0-alpha.2/remote-game-appservice.zip)。そのままアップロードします|
|Windows ゲーム VM|[remote-game-win-x64-unsigned.zip](https://github.com/akrym1582/remote-game/releases/download/v0.1.0-alpha.7/remote-game-win-x64-unsigned.zip)。例として `C:\RemoteGame` にすべて展開します|
|Windows ゲーム VM の起動スクリプト|[Run-AppServiceBackend.ps1](https://github.com/akrym1582/remote-game/blob/v0.1.0-alpha.7/tools/Run-AppServiceBackend.ps1)。GitHub の「Download raw file」で保存し、`Host.exe` の隣に置きます|

App Service ZIP は [alpha.2 の Release](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-alpha.2)、ホスト ZIP は [alpha.7 の Release](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-alpha.7) です。それぞれの `SHA256SUMS.txt` で照合してください。ホストは未署名です。App Service 経由で表示されるブラウザ画面は App Service ZIP に含まれる版です。

## 2. Azure ポータルで App Service とネットワークを設定する

1. VM と同じリージョンに Windows の Web アプリを作成します。発行は「コード」、ランタイムスタックは .NET 10、プラットフォームは 64 ビットです。リージョン VNet 統合に対応するプランを選び、インスタンスは 1 台にします。VM が止まっている間も App Service の費用は発生します。
2. 「HTTPS のみ」をオン、最低 TLS を 1.2 以上、Web ソケットをオンにします。「認証」で Microsoft を追加し、組織の単一テナント、認証必須、未認証の要求はサインインへリダイレクト、除外パスなしに設定します。Entra 側ではユーザー割り当てや MFA も設定できます。認証ヘッダーは App Service の組み込み認証が付与します。
3. VM の NIC でプライベート IPv4 を固定します。App Service の「ネットワーク」→「仮想ネットワーク統合」で、VM のサブネットに到達できる統合専用サブネットを指定します。VM のサブネットとは分け、統合用は `Microsoft.Web/serverFarms` に委任します。
4. VM の NSG と Windows ファイアウォールで TCP 7444 の受信元を統合サブネットの CIDR に限定します。NSG では「統合サブネットから 7444 を許可」「他の送信元から 7444 を拒否」の順にルールを適用し、既定の VNet 内許可より先に判定されるようにします。7444 はインターネットに公開しません。VM に管理接続する場合は Bastion や VPN を使います。
5. Web アプリの既定ドメインを控えます。以下の `https://example.azurewebsites.net` と `10.0.1.4` を自分の URL と VM のプライベート IP に置き換えます。URL は末尾の `/` を付けず、カスタムドメインを使う場合も同じ URL で全手順をそろえます。

## 3. VM でパスワードと専用証明書を作る

普段ゲームをするユーザーで VM に対話ログインします。[Windows ホストの準備](../README.md#1-ホストにアプリを用意する)に沿って .NET 10 と GPU ドライバーを用意します。alpha.7 に FFmpeg の DLL は同梱されています。ここでは直接接続用のホスト起動手順は省き、以下を実行します。

```powershell
cd C:\RemoteGame
.\Host.exe password
$ip = '10.0.1.4'
$url = 'https://example.azurewebsites.net'
.\Run-AppServiceBackend.ps1 -PrivateIp $ip -Origin $url -CreateCertificate
```

パスワードを設定済みなら `Host.exe password` は省略できます。証明書も初回だけ作ります。`BackendCertificate (public DER in Base64)` の次に表示される長い 1 行を控えてください。秘密鍵は VM 上のユーザー証明書ストアに残ります。公開部分をもう一度表示するには、設定した `$ip` を使って次を実行します。

```powershell
Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Subject -eq "CN=RemoteGame-$ip" -and $_.NotAfter -gt (Get-Date) } |
    ForEach-Object { [Convert]::ToBase64String($_.RawData) }
```

この証明書は App Service と VM の間で使い、有効期間は 1 年です。期限の更新や IP・ドメインの変更時は、対象の証明書を確認して入れ替え、App Service の `BackendCertificate` も更新します。プロキシは証明書の一致・有効期限・名前を検証します。

## 4. 管理画面からの VM 操作を設定する（任意）

Azure ポータルから VM を起動・停止する運用ならこの手順を省略し、`VmResourceId` を空欄のままにします。管理画面から操作する場合は Web アプリの「ID」でシステム割り当てマネージド ID をオンにします。

Azure 管理者は「アクセス制御 (IAM)」で次の 3 つの Actions を持つカスタムロールを作り、**対象 VM のスコープだけ**で Web アプリの ID に割り当てます。クライアントシークレットは不要です。

```text
Microsoft.Compute/virtualMachines/instanceView/read
Microsoft.Compute/virtualMachines/start/action
Microsoft.Compute/virtualMachines/deallocate/action
```

## 5. 設定してデプロイする

App Service の「環境変数」→「アプリ設定」に登録し、適用します。

|名前|入力する値|
|---|---|
|`PublicOrigin`|App Service の公開 URL。例は `https://example.azurewebsites.net`|
|`OwnerObjectId`|Microsoft Entra ID → ユーザー → サインインする本人 → オブジェクト ID|
|`BackendIp`|VM のプライベート IP。例は `10.0.1.4`|
|`BackendCertificate`|手順 3 で表示した公開証明書の Base64 1 行|
|`VmResourceId`|任意。VM の「プロパティ」→「リソース ID」。`/subscriptions/` から末尾まで|

Azure Cloud Shell の Bash に `remote-game-appservice.zip` をアップロードし、対象のサブスクリプションを確認します。`YOUR_GROUP` と `YOUR_APP` は実際のリソースグループ名と App Service のアプリ名に置き換えます。この操作は指定した Web アプリの配布内容を置き換えます。

```bash
az account show --query name -o tsv
az webapp deploy --resource-group YOUR_GROUP --name YOUR_APP --src-path remote-game-appservice.zip --type zip
```

## 6. ホストを起動し、ブラウザで接続する

1. `PublicOrigin` を開き、`OwnerObjectId` に設定した Entra ユーザーでサインインします。VM が停止していれば管理画面の「VM を起動」、または Azure ポータルで起動します。
2. VM に対話ログインし、ホストを起動します。VM の電源操作だけでは Windows にログインできません。画面ロック中や RDP 切断後は画面を取得できない場合があります。

```powershell
cd C:\RemoteGame
$ip = '10.0.1.4'
$url = 'https://example.azurewebsites.net'
.\Run-AppServiceBackend.ps1 -PrivateIp $ip -Origin $url
```

3. App Service の管理画面で「ゲーム画面を開く」を選び、ホストのパスワードで接続します。最初は **通信方式 WSS、コーデック H.264、音声オフ** で映像と入力を確認します。
4. 終了するときはゲームを保存し、配信を停止します。VM を管理画面または Azure ポータルから停止・割り当て解除し、「割り当て解除済み」を確認します。App Service やディスクなどの費用は残ります。

## WSS と WebRTC の経路

- **WSS** では映像・音声・入力が App Service を経由します。統合サブネットから VM の TCP 7444 に到達できれば、VM の映像用 UDP ポートを公開せずに確認できます。
- **WebRTC** では認証と接続準備は App Service 経由で、映像・音声はブラウザと VM の直接経路または TURN 中継を使います。App Service の VNet 統合が提供するのは App Service から VM への経路です。外出先のブラウザには VPN などの直接経路を用意するか、ホストに TURN を設定します。[ICE と TURN の設定](AzureSetup.md)
- この手順は組み込みの Entra 認証を使うブラウザ向けです。デスクトップクライアントは [ホストへ直接接続する構成](RemoteAccess.md) を使用します。

## 困ったとき

|症状|確認する箇所|
|---|---|
|App Service が 403 を返す|Entra テナント、本人の `OwnerObjectId`、組み込み認証、`PublicOrigin` を確認します|
|ゲーム画面が 502 になる|まず VM 上の別ウィンドウで `Test-NetConnection 10.0.1.4 -Port 7444` を実行します。次に App Service の Kudu コンソールで `tcpping 10.0.1.4 7444` を試します。VM 内だけ通る場合は VNet 統合、NSG、Windows ファイアウォールを確認します。TCP が通る場合は `BackendIp` と証明書の期限・`BackendCertificate` を確認します|
|管理ボタンだけ失敗する|VM スコープの権限、マネージド ID、`VmResourceId` を確認します。再操作の前にポータルで現在の VM 状態を確認します|
|WebRTC だけ映らない|WSS で比較し、UDP の直接経路または TURN 設定を確認します|

既存の直接接続に戻すには App Service 用の Host.exe を停止し、[直接接続の起動手順](RemoteAccess.md) に切り替えます。新しいブラウザ画面を含むプロキシをソースからビルドする場合は、PowerShell 7 でリポジトリのルートから `./tools/Build-AppService.ps1` を実行します。成果物は `artifacts/remote-game-appservice.zip` です。
