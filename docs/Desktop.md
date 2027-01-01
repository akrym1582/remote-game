# .NET 10 デスクトップクライアント（試験版）

別の PC からゲーム用 PC を操作するためのクライアントです。端末で接続先を指定すると SDL2 のウィンドウが開きます。Linux x64 の仮想画面で接続と入力を確認しました。Windows x64 は実機未確認です。

## 起動する

1. ホストを起動し、操作側のブラウザで HTTPS の接続先が証明書の警告なしで開くことを確認します。ブラウザで接続済みなら切断します。操作できるのは同時に 1 人です。
2. [デスクトップ版 Release](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-desktop.6) の Assets から OS に合うファイルを取得して展開します。
3. 下の OS 別コマンドでホストの URL を指定し、求められたらパスワードを入力します。手入力の文字は表示されません。
4. 映像をクリックして操作します。最初のクリックもホストへ届くため、何もない場所を選んでください。Esc または別ウィンドウへの切り替えで操作を解除します。F11 で全画面を切り替えます。

### Windows x64

`remote-game-desktop-win-x64.zip` を展開します。.NET 10、SDL2、FFmpeg の復号用 DLL と WebRTC 受信プログラムを同梱しています。展開先の PowerShell で実行します。

```powershell
.\RemoteGame.Desktop.exe https://game.example.com:7443
```

### Linux x64

`remote-game-desktop-linux-x64.tar.gz` を展開します。.NET 10 と WebRTC 受信プログラムを同梱し、SDL2 と FFmpeg は OS の共有ライブラリを使用します。

|OS|必要なパッケージ|
|---|---|
|Ubuntu 24.04|`sudo apt install libsdl2-2.0-0 libavcodec60 libavutil58`|
|Debian 13|`sudo apt install libsdl2-2.0-0 libavcodec61 libavutil59`|

展開先で実行します。

```sh
./RemoteGame.Desktop https://game.example.com:7443
```

Linux の VAAPI 直接表示プラグインはビルド対象と同じ FFmpeg ABI があるときに使えます。本 Release の Linux プラグインは Ubuntu 24.04 向けです。

標準は 720p・30 fps、目標 4 Mbps 固定、先頭ディスプレイです。60 fps は `--60fps`、1080p は `--1080p`、音声デバイスがない場合は `--mute` を末尾に追加します。各オプションは併用できます。

HTTPS パスワード認証、WebRTC と WSS、H.264（CPU デコード）、Opus、基本キー、絶対座標マウスに対応します。Entra ID ログインと相対マウスは未対応です。WSS 切断後は再実行してください。ブラウザ版の機能が必要な場合は引き続きブラウザを使えます。

desktop.5の新しいオプションは [低遅延の設定と統計](Realtime.md) と [ゲームパッドの使い方](Controllers.md) を参照してください。旧版の desktop.3 で使える GPU 経路は NVIDIA NVDEC です。desktop.5の `--gpu` では Windows の D3D11VA と Linux X11 の VAAPI による直接表示を先に試します。

|desktop.5の指定|用途|
|---|---|
|`--60fps` / `--90fps` / `--120fps`|FPS を 1 つ選択。値が高いほど GPU・CPU と回線に余裕が必要|
|`--auto`|帯域を自動調整し、混雑が続いたら解像度を下げる|
|`--vsync`|垂直同期を有効にする。既定はオフ|
|`--stats`|受信・復号・描画・音声待ちの統計を表示|
|`--av1` / `--hevc`|Windows ホストとの WSS 専用。WebRTC は H.264|
|`--pad` / `--xinput`|SDL2 か Windows 用 XInput を 1 つ選択。XInput は描画処理とは別に読み取る|


## 通信方式の自動選択

Windows x64 と Linux x64 共通です。通信方式のオプションを付けずに H.264 で起動すると、Pion の ICE で WebRTC の直接接続と、ホストが設定した TURN 中継を試します。候補の選定では直接接続を優先します。端末に出る `Transport: WebRTC (Direct)`、`Transport: WebRTC (TURN)`、`Transport: WSS` で使われた方式を確認できます。

- WebRTC の受信プロセスを起動できない、映像が届かない、または配信が途絶えた場合は、同じログインで一度 WSS に切り替えます。切り替え後は映像のウィンドウをクリックして入力を再開してください。
- `--rtc` は WebRTC 固定、`--wss` は WSS 固定です。AV1 / HEVC を指定した場合は WSS を使います。`--auto` は帯域調整の指定です。
- TURN は [ホスト側の ICE 設定](AzureSetup.md) が必要です。通常の HTTPS/WSS の接続先と証明書は WebRTC でも使います。

旧版 desktop.5 は WSS が既定で、WebRTC を使うには `--rtc` が必要です。

## 旧版 desktop.3 で WebRTC と NVIDIA GPU を試す

初版 v0.1.0-desktop.1 は WSS と CPU 専用です。新しい ZIP（receiver と receiver.exe を同梱）で試してください。Linux で実行権限が外れているときは展開先で `chmod +x receiver` を実行します。

```sh
dotnet RemoteGame.Desktop.dll https://game.example.com:7443 --60fps --rtc --gpu
```

- `--rtc` で映像と音声を Pion の WebRTC で受信します。認証とキー・マウス操作には HTTPS/WSS を使います。ホストへの UDP 50000〜50049 または利用可能な TURN 経路が必要です。接続できない場合はこのオプションを外して WSS に戻します。
- `--gpu` は NVIDIA NVDEC 対応 GPU とドライバー、h264_cuvid を含む FFmpeg shared、SDL 2.0.16 以降が対象です。起動時に H.264 NVDEC と表示されたらデコーダーの初期化に成功しています。初期化できない場合は CPU に戻ります。映像受信後にエラーが出る場合はオプションを外して再起動してください。NV12 の表示にはシステムメモリを経由します。desktop.3 では Intel / AMD の GPU 復号は未対応です。
- どちらも個別に指定できます。既定は WSS と CPU です。
- ビルドする場合は Linux で .NET 10 SDK と Go 1.25.5 を用意し、ルートで `dotnet restore --locked-mode` の後に `./tools/Build-Desktop.sh` を実行します。成果物は artifacts/desktop に出力されます。

## 仮想環境での遅延比較（初期版）

開発版のブラウザ、WSS、WebRTC、デスクトップ版は [方式別の遅延早見表](Latency.md) で比較できます。以下の表は初期の Linux ホスト `7aff399` の記録です。

仮想キー入力から、操作端末の仮想画面で明暗の切り替わりを検出するまでの時間です。P95 は 50 件を昇順にした 48 件目で、小さいほど速く反応します。

|設定|クライアント|回数|中央値|P95|最大|
|---|---|---:|---:|---:|---:|
|[30 fps](results/desktop-30.csv)|.NET 10|50|35.4 ms|55.7 ms|220.2 ms|
|[30 fps](results/desktop-30.csv)|Chromium|50|75.3 ms|109.2 ms|138.5 ms|
|[60 fps](results/desktop-60.csv)|.NET 10|50|31.7 ms|372.5 ms|495.8 ms|
|[60 fps](results/desktop-60.csv)|Chromium|50|100.7 ms|187.8 ms|239.7 ms|

この環境ではまず 30 fps を推奨します。デスクトップ版の中央値は Web より 30 fps で 39.9 ms、60 fps で 69.0 ms 短くなりました。一方、デスクトップ版 60 fps の各 25 件の P95 は前半 65.1 ms、後半 396.5 ms で、大きな遅れが後半に集中しました。原因は未特定です。60 fps の初回試験では最後の起動時にウォームアップが 2 秒でタイムアウトしたため、その試験全体を集計から外しました。起動待ちを 3 秒から 4 秒に延ばし、60 fps は全区間を再測定しました。30 fps は 3 秒待ちの結果です。

ホストは 7aff399 の Linux 版、端末は .NET 10（SDK 10.0.404）または Chromium 156.0.8078.79。Debian 13 x64 の同一マシン上で 1280×720 の Xvfb を 2 台起動し、localhost の HTTPS/WSS で接続しました。H.264、FFmpeg 7.1.5、720p、目標 4 Mbps、自動調整なし、音声なしで統一しました。fps は要求値です。

XTest で端末にキーを送り、ホスト側で押下を受けて背景の明暗を反転します。キャプチャ・圧縮・転送・復号・描画を経て端末側の座標 (400, 300) の画素が変わるまで、単調時計で測ります。画素の確認間隔は約 1 ms で、OS のスケジューリングの影響を受けます。各 fps でデスクトップ→Web→Web→デスクトップの順に 4 回起動し、各回 4 回のウォームアップ後、80〜160 ms のランダムな待ち時間を挟んで 25 回計測しました。

実際のゲームの処理、物理キーボード、液晶の表示遅延、インターネットの遅延は含みません。単色画面は圧縮しやすく、仮想環境ではブラウザの描画負荷や CPU の取り合いにも影響されます。実機の GPU、WebRTC、異なる PC 間で同じ差が出るとは限りません。

## 開発者向けの再測定

Linux x64 で .NET 10 SDK、Python 3、OpenSSL、Xvfb、xauth、libXtst、SDL2、FFmpeg 6〜8、Chromium、リポジトリ指定の Node.js が必要です。リポジトリのルートで実行します。ホストのアーカイブは [Linux 版 Release](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-linux.6) から取得できます。ポート 17443 を空けてください。

```sh
mkdir -p artifacts/bench-host
tar -xzf remote-game-linux-host.tar.gz -C artifacts/bench-host
(cd src/Web && npm ci)
dotnet build src/Desktop -c Release
export RG_TEST_HOST="$PWD/artifacts/bench-host/Host.dll"
export CHROMIUM="$(command -v chromium)"
FPS=30 python3 tests/desktop_latency.py > artifacts/30.csv
FPS=60 python3 tests/desktop_latency.py > artifacts/60.csv
```

テストは一時証明書と一時パスワードを使います。ブラウザの証明書エラーを無視する設定はこのローカル試験の使い捨てプロファイルだけに適用します。CI では各回 3 件で応答を確認し、速度の合否判定は行いません。

## 描画最適化後の再測定

同じ Linux ホストで旧版 bc09aaf と最適化版を比較しました。上のブラウザ比較は最適化前の別試験です。今回の試験では映像の次のパケットを先読みし、最大 4 枚ずつ順に復号して最新の 1 枚だけを描画します。入力処理を描画より先に実行します。受信バッファは約 4 MiB 増えます。

|設定|旧版 中央値 / P95|最適化版 中央値 / P95|
|---|---|---|
|720p 30 fps|[40.9 / 75.2 ms](results/desktop-old30.csv)|[35.3 / 58.0 ms](results/desktop-new30.csv)|
|720p 60 fps|[22.3 / 40.3 ms](results/desktop-old60.csv)|[18.9 / 31.6 ms](results/desktop-new60.csv)|

同じ Xvfb 手順で起動後 4 秒待ち、各 1 起動 50 件。実行順は新60、旧60、旧30、新30。旧版でも前回の数百 ms の遅れは再現していません。仮想環境の負荷に左右されるため長時間の安定性は未確認です。上記の手順で環境変数を設定後、次のように各版を測れます。

```sh
DESKTOP_ONLY=1 SAMPLES=50 FPS=60 RG_TEST_DESKTOP=/path/to/RemoteGame.Desktop.dll python3 tests/desktop_latency.py
```

## WebRTC と受信待ちの変更後の比較

720p、60 fps、H.264、4 Mbps、音声なし、CPU 復号。上記の同一マシン上の Xvfb で旧版 WSS → 新版 WSS → 新版 RTC → 新版 RTC → 新版 WSS → 旧版 WSS の順に各回 25 件ずつ測定しました。[全 150 件](results/desktop-rtc.csv)

|条件|中央値|P95|最大|
|---|---:|---:|---:|
|初版 WSS|30.7 ms|67.5 ms|82.4 ms|
|新版 WSS|20.8 ms|35.8 ms|44.6 ms|
|新版 WebRTC|21.3 ms|34.7 ms|37.4 ms|

受信完了イベントで描画待ちを解除します。試作段階で Task.Wait を使った別試験では旧版 20.5 ms、新版 WSS 26.9 ms、WebRTC 35.8 ms だったため、この実装は採用しませんでした。旧版自体の測定値にも幅があり、新版同士の差は画素の確認間隔程度です。GPU がなく NVDEC の性能は未測定です。測定後に WebRTC の欠損時に次の IDR まで待つ処理を追加しました。

再現する場合は上のホスト設定に加え、各版の DLL を RG_TEST_DESKTOP に指定し、次のように実行します。WSS の場合は RTC=0 にします。

```sh
RTC_LOCAL_TEST=1 DESKTOP_ONLY=1 RTC=1 FPS=60 SAMPLES=25 python3 tests/desktop_latency.py
```
