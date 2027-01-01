# IIS 経由で接続する（検証版）

IIS と配信ホストを同じ Windows PC に置きます。Host は Windows x64 の配布 ZIP から展開できます。IIS プロキシと設定スクリプトには同じリリースのソースを使います。

[接続構成と通信経路の図](Architecture.md)

ブラウザ → IIS（HTTPS 443）→ .NET 10 YARP → ログイン中の Host.exe（HTTPS localhost:7444）

IIS が受け持つのは HTTPS、WebSocket と WebRTC の接続準備です。映像取得、音声、入力は通常ユーザーで実行します。WebRTC の UDP と TURN は [従来の設定](AzureSetup.md) が必要です。最初は WebSocket を選んでください。ARR と URL Rewrite の追加やサーバー全体のプロキシ設定変更は不要です。

## 1. 検証用 PC の準備

- Windows ホスト ZIP を `artifacts/host` に展開し、`Maestro` フォルダーを含む構成を保ちます。PowerShell 7.3 以上で `./tools/Build-IIS.ps1` を実行し、IIS プロキシを `artifacts/iis` に作成します。
- Windows の機能から IIS と WebSocket プロトコル、IIS 管理スクリプトおよびツールを有効にします。続いて [.NET 10 Hosting Bundle](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0) をインストールします。先に Bundle が入っていた場合は IIS 有効化後に修復します。必要な再起動は他サイトへの影響を確認してから行います。
- ホスト名と一致する、端末が信頼するサーバー証明書を「ローカル コンピューター → 個人」に登録します。以下の game.example.com はご自身の名前に変更してください。VPN など信頼する接続元だけに TCP 443 を許可し、7444 は外部に公開しません。

## 2. 普段 Windows にログインするユーザーで準備

リポジトリ直下で次を実行します。既に同じユーザーでパスワードを登録済みなら最初の行を省略できます。

```powershell
./artifacts/host/Host.exe password
dotnet dev-certs https -ep "$env:USERPROFILE\remote-game-backend.cer"
```

この証明書は内部 HTTPS 専用です。IIS にコピーするのは公開部分だけです。秘密鍵やパスワードを公開フォルダーに置かないでください。

## 3. IIS に専用サイトを作る

管理者として **Windows PowerShell 5.1** を開き、同じリポジトリ直下に移動します。管理者が異なる場合は BackendCertificate に手順 2 の公開ファイルの絶対パスを指定します。

```powershell
Get-ChildItem Cert:\LocalMachine\My | Select-Object Subject,Thumbprint,NotAfter
./tools/Setup-IIS.ps1 -DnsName game.example.com -Thumbprint 'ここに拇印' -BackendCertificate "$env:USERPROFILE\remote-game-backend.cer" -WhatIf
```

対象を確認し、最後の -WhatIf を外して実行します。RemoteGameProxy という専用サイトとアプリプール、C:\inetpub\RemoteGameProxy を作成します。既存の同名サイトやフォルダーは上書きしません。サイトのファイルは管理者だけが変更できるようにし、アプリプールには読み取りと実行のみ許可します。

## 4. 通常ユーザーで起動する

```powershell
# 同梱版は環境変数の指定不要。ソースからのビルドで DLL を同梱していない場合は FFMPEG を設定
./tools/Run-IISBackend.ps1 -Origin https://game.example.com
```

ブラウザで同じ URL を開き、低帯域、H.264、WebSocket、音声受信オフで接続します。設定した Origin とブラウザの URL はポートまで一致させます。ポートを変える場合は手順 3 で -Port 8443 などを指定し、手順 4 でも https://game.example.com:8443 のように合わせます。停止は Ctrl+C です。

任意で次のコマンドを通常ユーザーで実行すると、次回の対話ログイン時にタスク スケジューラが起動します。手動起動と重複しないようにしてください。

```powershell
./tools/Register-IISBackend.ps1 -Origin https://game.example.com -Directory ./artifacts/host
```

## 5. HIDMaestro を使う場合の権限と UAC

| 対象 | 実行権限 |
| --- | --- |
| IIS / YARP | 専用アプリプールの権限で中継します。サイトの作成と設定には管理者権限が必要です。 |
| `Host.exe` | ゲームを実行する Windows ユーザーが、サインイン中に通常権限で起動します。ログオンタスクも通常権限です。 |
| `MaestroBroker.exe` | HIDMaestro を使うときに管理者権限で起動し、同じ PC の Host から名前付きパイプで入力を受け取ります。 |

1. Windows x64 ビルド 26100 以降で、他のユーザーが書き換えられない場所に展開したホストを手順 4 のとおり起動します。既定では ViGEmBus を優先します。
2. ViGEmBus に接続できず、MaestroBroker も起動していない場合は、ホスト PC に確認画面が出ます。HIDMaestro SDK によるドライバーの署名・導入・更新を許可する場合は「はい」を選び、UAC に表示される実行ファイルが展開先の `Maestro\MaestroBroker.exe` であることを確認して承認します。標準ユーザーでサインインしている場合は、管理者の資格情報が必要です。
3. IIS の URL にブラウザで接続し、統計の `padBackend` が `HIDMaestro` であることを確認します。準備中に接続した場合は再接続します。

確認と UAC はホスト起動時にホスト PC 上で行います。承認を見送っても配信は起動し、従来の仮想 HID が使えない場合もキーボードとマウスで操作できます。ログオンタスクで確認を省略する場合は、タスクが参照するユーザー環境変数に `RemoteGameMaestroAutoStart=0` を設定します。手動起動の方法はゲームパッドの設定手順を参照してください。[HIDMaestro の設定](Controllers.md#windows-のバックエンド境界)

## 確認と戻し方

- 403 は HTTPS、サイトのホスト名、Origin、ポートを確認します。502 は Host.exe の起動、7444 の競合、内部証明書の期限を確認します。内部証明書を更新したら再度公開部分を出力し、サイトの backend.cer を差し替えて専用プールを再起動します。証明書チェックは無効にしません。
- 500.30 / 500.31 は Hosting Bundle とイベントビューアー、WebSocket だけ失敗する場合は IIS の WebSocket 機能を確認してください。配信ホストが停止中はログイン画面も開きません。
- 撤去時は専用タスク RemoteGame-IIS-ユーザー名 を停止して削除し、Host.exe を終了します。IIS マネージャーで RemoteGameProxy のサイトと専用プールだけを削除し、作成したサイトフォルダーを退避します。既存証明書や他サイトは削除しません。
- Linux の tests/proxy.py は Python の websockets 16.0 と OpenSSL を使い、.NET のプロキシとホストを実際に接続します。tests/IisSmoke.ps1 は GitHub 管理の使い捨て Windows ランナー専用です。利用中の PC では実行しません。
