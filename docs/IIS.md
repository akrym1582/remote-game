# IIS 経由で接続する（検証版）

IIS 対応を含むソースからビルドします。Windows 配布版 v0.1.0-alpha.2 の Host.exe には IIS 用の内部接続モードがありません。IIS と配信ホストを同じ Windows PC に置きます。

[接続構成と通信経路の図](Architecture.md)

ブラウザ → IIS（HTTPS 443）→ .NET 10 YARP → ログイン中の Host.exe（HTTPS localhost:7444）

IIS が受け持つのは HTTPS、WebSocket と WebRTC の接続準備です。映像取得、音声、入力は通常ユーザーで実行します。WebRTC の UDP と TURN は [従来の設定](AzureSetup.md) が必要です。最初は WebSocket を選んでください。ARR と URL Rewrite の追加やサーバー全体のプロキシ設定変更は不要です。

## 1. 検証用 PC の準備

- [開発環境](EnvironmentSetup.md) に従い、リポジトリの main から PowerShell 7.3 以上で ./tools/Build-All.ps1 と ./tools/Build-IIS.ps1 を実行します。artifacts/host と artifacts/iis を混ぜないでください。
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

## 確認と戻し方

- 403 は HTTPS、サイトのホスト名、Origin、ポートを確認します。502 は Host.exe の起動、7444 の競合、内部証明書の期限を確認します。内部証明書を更新したら再度公開部分を出力し、サイトの backend.cer を差し替えて専用プールを再起動します。証明書チェックは無効にしません。
- 500.30 / 500.31 は Hosting Bundle とイベントビューアー、WebSocket だけ失敗する場合は IIS の WebSocket 機能を確認してください。配信ホストが停止中はログイン画面も開きません。
- 撤去時は専用タスク RemoteGame-IIS-ユーザー名 を停止して削除し、Host.exe を終了します。IIS マネージャーで RemoteGameProxy のサイトと専用プールだけを削除し、作成したサイトフォルダーを退避します。既存証明書や他サイトは削除しません。
- Linux の tests/proxy.py は Python の websockets 16.0 と OpenSSL を使い、.NET のプロキシとホストを実際に接続します。tests/IisSmoke.ps1 は GitHub 管理の使い捨て Windows ランナー専用です。利用中の PC では実行しません。
