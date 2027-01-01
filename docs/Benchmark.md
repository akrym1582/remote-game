# 性能測定手順

入力から画面に反映されるまでの時間は、[方式別の遅延早見表](Latency.md) にまとめています。このページには再現手順、比較した版、過去の実験を残しています。

画面に許諾済みの同じ動きのある自作映像を表示し、Run-Benchmark.ps1 で各 90 フレームをエンコードします。artifacts/probe-* の生ストリーム、ffprobe JSON、summary.csv のコーデック、1280×720、8bit、復号結果を確認します。GPU 非対応は失敗として記録します。これは初期化と復号の試験です。静止画面と動きのあるゲームを分けて配信性能を測ります。

1. GPU、VM サイズ、リージョン、ドライバー、OS、ブラウザ、画面、TURN の有無、ソース、設定を固定します。AV1 8、HEVC 10、H.264 12 Mbps は初期目安です。同一帯域でも比較します。
2. 各 30 分、720p30、1080p30/60、RTC と WSS、video と WebGL2 と Canvas2D の組合せで実施します。前後の JSON、CPU、GPU Encode/Decode、メモリ、温度、利用可能なら電力と GPU コピー数を記録します。従来版の WSS の encode は取得待ちを含みます。開発版の hostMs では read と encode を区別します。P95 は別途 ETW/GPUView で取得後から出力までを計測してください。
3. 隔離回線で 5 Mbps 制限、100 ms 遅延、ランダム損失 3%、UDP 遮断、映像 WS 断を別々に試します。目標低下、回復、初回表示までの時間、切替理由、音切れ、パッド中立までの時間を記録します。TURN TCP が有効なら UDP 遮断だけでは WSS にならないことがあります。
4. 操作 LED と画面変化を高速カメラで同時撮影しフレーム差を測定します。目標は操作から表示 50 ms、映像処理 P95 10 ms。RTT は操作遅延とは別です。送信量概算は Mbps × 0.45 GB/時、月換算は 720 時間連続使用の仮定です。Azure の課金値は別途確認します。

## App Service 用プロキシの仮想回線試験

[測定値（ms）](results/appservice-wss.txt)。Linux 同一環境で 32 バイトを WSS で 1 件ずつ送信し、模擬ホストから同じ内容が返るまでを計測。直接接続と配布 ZIP の YARP 経由の両方で、TCP 中継の各方向に設定 RTT の半分を加えます。10 回の準備後、各 100 回の中央値と 95 パーセンタイルを記録します。タイマー精度やスケジューリングによるばらつきがあり、50 ms 条件の逆転を高速化の効果とは判断できません。Azure のネットワーク・組み込み認証・VM の処理、映像・音声負荷、画面表示、接続開始は測定外です。

再現には隔離された Linux、.NET 10、Python websockets 16、OpenSSL が必要です。artifacts/remote-game-appservice.zip を配置し、TEST_APP_PRIVATE_IP にテスト機自身の空いているプライベート IPv4 を指定して python3 tests/appservice_latency.py を実行します。TCP 7444 と localhost の 7543 を使用します。tests/proxy.py も同じ環境変数と TEST_APP_ZIP に ZIP のパスを指定して検証できます。

## ブラウザーの描画待ち（v0.1.0-alpha.2）

Linux Chromium、WSS H.264、320×180 の合成映像、WebGL2 Worker。各 3 回の統計取得時点で、安定性優先（従来の requestAnimationFrame）は 67 枚で平均 7.48 ms、即時描画は 78 枚で平均 0.014 ms。[各回の記録](results/web-draw-wait.csv)。短時間の比較で負荷やフレームの到着タイミングに左右されます。

- 統計 JSON の drawWaitMs は復号出力から描画関数を呼ぶ直前までの累積平均です。描画が受理された drawSamples 枚で集計します。描画処理、ブラウザー合成、ディスプレイの更新待ちは含みません。描画の混雑時にはフレームを破棄するため drops も確認します。
- RTC の jitterBufferMs はブラウザーが報告する映像ジッターバッファー滞留時間の累積平均です。目標値 0 はヒントで、実際の遅延ゼロを保証しません。
- 再現は Web のビルド後に src/Web で MEDIA_TEST=1 npx playwright test -g 'WSS H264' --repeat-each=3 を実行し、RG_STABLE=1 を加えて比較します。実際の入力から表示までは別途高速カメラで測ります。

## ブラウザーの WSS 自動描画（Canvas2D を既定にした時点）

この時点の低遅延モードでは WebCodecs の出力をそのまま Canvas2D に渡し、非同期描画（desynchronized）を要求しました。ブラウザーが受け入れた場合、統計に Canvas2D (desynchronized) と表示されます。現在の開発版では [WebGL2 を優先](Realtime.md) します。WebRTC の映像は引き続き video 要素で表示します。

[測定データ](results/web-draw.csv)。Linux ホストと Chromium 156 の Xvfb を同一環境で分け、720p、WSS、H.264、目標 4 Mbps、音声オフで比較しました。旧版は 9684c5e の Web を使用し、ホストは同一バイナリです。各 fps で旧→新→新→旧の順に起動し、各回 4 件のウォームアップ後に 25 件、各条件 50 件を計測しました。P95 は昇順 48 件目です。60 fps の新版は描画方式とデコーダー初期化を変更した段階、30 fps はマウス最適化も含むビルドです。

|設定|Web 版|中央値|P95|最大|
|---|---|---:|---:|---:|
|30 fps|旧|119.9 ms|229.4 ms|255.2 ms|
|30 fps|新|58.0 ms|150.9 ms|449.7 ms|
|60 fps|旧|121.3 ms|230.4 ms|353.2 ms|
|60 fps|新|40.9 ms|87.9 ms|200.0 ms|

測定対象は仮想キーを送信してからホストで反転した背景色が端末画面に表示されるまでです。マウスの改善幅、WebRTC の映像、実ゲーム、物理ディスプレイ、インターネット経由の遅延は測定していません。GPU がない環境で、同居プロセスの CPU 負荷にも影響されます。実機でも同じ改善率になるとは限りません。

再測定には [仮想環境の準備](Desktop.md) を参照してください。各版の src/Web で npm ci と npm run check を実行し、それぞれの dist の中身を比較用ホストの wwwroot に配置します。RG_TEST_HOST を対象の Host.dll に設定し、リポジトリ直下から以下を実行します。

```sh
WEB_ONLY=1 FPS=60 SAMPLES=25 python3 tests/desktop_latency.py
```

## ホストと両クライアントを合わせた比較

旧版は v0.1.0-linux.2 と v0.1.0-desktop.2 の配布物、新版はこの変更を含むホストとクライアントの組み合わせです。低遅延モード、720p60、WSS、H.264、目標 4 Mbps、音声なしで比較しました。各条件 50 回。P95 は昇順の 48 件目です。

|条件|中央値|P95|最大|
|---|---:|---:|---:|
|ブラウザ旧版|48.8 ms|398.5 ms|516.9 ms|
|ブラウザ新版|44.3 ms|143.7 ms|305.4 ms|
|デスクトップ旧版|39.1 ms|154.6 ms|358.6 ms|
|デスクトップ新版|27.6 ms|76.4 ms|198.6 ms|

[最終比較の全 200 件](results/pipeline-final.csv)。同じ Linux x64 環境の Xvfb をホスト用と操作端末用に分け、Chromium 156 または .NET 10 でキー送信から色の変化が表示されるまでを測りました。起動ごとに 4 回の準備後 25 回測定。ブラウザ旧・新、デスクトップ旧・新の順に実行し、その後逆順でもう一度実行しました。待ち時間の長い測定も含めています。

[初回試作の全 200 件](results/pipeline-trial.csv) ではブラウザの中央値が 36.0 → 54.7 ms、デスクトップは 32.7 → 33.8 ms に悪化しました。試作で変更した X11 用 FFmpeg のスレッド数・入力キュー・出力タイミング設定を元に戻し、ブラウザの混雑時の復号・描画も変更して再測定しました。初回はデスクトップから測定を開始しました。旧版でも結果が変動するため、個別の変更による短縮量は特定できません。実ゲーム、GPU、WAN、WebRTC の遅延や音声同期は今回の比較対象外です。

### 変更点

- ホストは制御入力の受信バッファーを接続単位で再利用します。Windows はキャプチャー時に送信ヘッダー分の空きを確保します。Linux は 4 バイト長の AVC データを同じ領域で Annex B に変換し、他の長さでは従来の変換処理を使います。
- デスクトップ版は FFmpeg が参照中の領域を上書きしないように書き込み可否を確認し、圧縮映像のパケット領域を再利用します。WebRTC の接続時には SDP オファーをまとめて読みます。
- ブラウザ版は WebCodecs と音声処理にバッファーを転送します。低遅延モードで復号が遅れた場合、表示待ちを最新の 1 枚に絞ります。復号キューの上限超過時に受け取ったキーフレームも利用します。統計の decoderResets で再初期化の回数を確認できます。パッドは状態変化をすぐに反映し、同じ状態の再送は 50 ms 以上間隔を空けます。

### 再測定

[テスト環境の準備](Desktop.md) の後、各版のホストと端末を別フォルダーに展開します。ホストは同梱の wwwroot を使います。リポジトリのルートから実行します。

```sh
python3 tests/compare_latency.py \
  --old-host old/host/Host.dll --new-host new/host/Host.dll \
  --old-desktop old/client/RemoteGame.Desktop.dll \
  --new-desktop new/client/RemoteGame.Desktop.dll > comparison.csv
```

## WSS 描画方式と配信処理の見直し

[設定と統計の見方](Realtime.md)。比較元は PR #10 の `24fb922` です。配布版 desktop.3 / linux.3 からの差とは異なります。

### 新旧比較の測り方

- Debian 13 x64 の同一仮想環境にホスト用と操作端末用の Xvfb を 1 つずつ起動しました。CPU は AMD EPYC 9V74、CPU 使用枠は 4 コア相当です。.NET SDK 10.0.404、Chromium 156.0.8078.79、Node.js 24.22.3、FFmpeg 7.1.5、Go 1.25.5 を使いました。物理 GPU は利用できません。
- 1280×720、上限 60 fps、H.264、目標 4 Mbps 固定、音声なしです。XTest で端末に仮想キーを送る直前から、ホストの反応が端末側の座標 (400, 300) に現れるまでを単調時計で測りました。約 1 ms ごとに明暗を確認します。静止時は入力だけで背景が反転します。動作時は画面の 62.5% で模様を毎秒 60 回動かし、入力で中央の帯だけを反転します。
- 各場面・方式を「旧・新・新・旧」「新・旧・旧・新」の順に起動します。各起動は準備 4 件、測定 50 件で、同一のシードごとに入力間隔を対応させています。待ち時間は 80～160 ms、シードは 42～45 です。各版 200 件をまとめて中央値、昇順 190 件目の P95、198 件目の P99 を計算します。同じ起動のサンプルは負荷の影響を共有します。
- ブラウザの WebRTC は同じ環境の TURN/TCP を強制し、端末の統計でも経路を確認します。デスクトップの WebRTC は直接接続です。WSS は同一環境の HTTPS ホストへ直接つなぎます。App Service や外部ネットワークは通りません。デスクトップは CPU 復号と SDL2 を使います。
- `web-auto` は WSS の描画方式を指定しない場合、`web` は通常の Canvas2D、`worker` は Worker Canvas2D、`desktop` はデスクトップ WSS、`web-rtc` と `desktop-rtc` は WebRTC です。診断 CSV は各起動の終了付近の統計です。旧版などで値を取れない項目は空欄にします。`readP95` は静止画面の変更待ちも含むため、入力への反応時間とは別に見ます。
- `worker` では実際に Worker で描画できなかった起動はエラーにします。`worker-choice` では「Worker」を選んだ後、自動で通常の Canvas2D に戻った起動も含めます。診断 CSV が必須で、終了時に戻っていた場合は `renderer` 欄に `Canvas2D fallback` と記録します。描画方式を固定する比較ではこの値を混ぜません。

### 新旧比較を再現する

Linux で両方の版を別々のディレクトリに用意し、それぞれ `dotnet restore --locked-mode`、`./tools/Build-LinuxHost.sh`、`./tools/Build-Desktop.sh` を実行します。`artifacts/remote-game-linux-host.tar.gz` は各版の `artifacts/measure/` に展開してください。以下は比較元を隣の `baseline` ディレクトリに置き、比較先のルートから実行する例です。テスト用のポート 17443 を空け、ほかの負荷試験を止めます。

```sh
(cd src/Rtc && go build -o relay testdata/relay.go)
export CHROMIUM=/usr/bin/chromium RTC_LOCAL_TEST=1
python3 tests/compare_latency.py \
  --old-host ../baseline/artifacts/measure/Host.dll \
  --old-desktop ../baseline/artifacts/desktop/RemoteGame.Desktop.dll \
  --new-host artifacts/measure/Host.dll \
  --new-desktop artifacts/desktop/RemoteGame.Desktop.dll \
  --samples 50 --rounds 2 --scenes idle motion \
  --profiles web-auto web worker-choice desktop web-rtc desktop-rtc \
  --diagnostics stages.csv > latency.csv
python3 tests/latency_summary.py < latency.csv
```

新しい版の「自動」で必ず WebGL2 Worker が動くことを調べる場合は `--require-webgl2` を加えます。Canvas2D へ切り替わった場合は測定を停止します。診断ファイル名には未使用の名前を指定します。GitHub Actions の Latency comparison も同じスクリプトを使います。PR 用の少数標本は動作確認に使います。

Playwright 1.66 は画面を表示する Chromium でも SwiftShader による WebGL を許可します。WebGPU 用の追加オプションを付けない場合も、市販 PC のブラウザと同じ条件ではありません。`NO_SWIFTSHADER_OPT_IN=1` を付けると、テスト起動時のこの指定を外して自動選択の結果を確認できます。普段のブラウザにテスト用のオプションを付ける必要はありません。

### 実際に見える更新間隔を調べる

動く画面の入力測定が終わった後、キーを送らずに別の 8 秒間を観測します。端末の仮想画面で 2 色の境界を含む 208 画素の横一列を約 2 ms 間隔で確認し、前回の更新から 4 画素以上で明暗が変わった時刻の差を記録します。保存するのは時間と方式などの集計用データだけです。確認の合間に複数の変化が起きると一部を数えられません。

```sh
CHROMIUM=/usr/bin/chromium python3 tests/compare_renderers.py \
  --host artifacts/measure/Host.dll --samples 25 --scenes idle motion \
  --renderers Canvas2D Worker WebGL2 --intervals intervals.csv --seconds 8 > renderers.csv
python3 tests/interval_summary.py < intervals.csv
```

3 方式を全 6 通りの順で起動します。入力遅延は各場面・各方式 150 回です。1 秒あたりの画面変化は起動ごとに観測した変化の数を観測秒数で割り、各起動の中央値を使います。間隔の P95、P99 は全起動の更新間隔から計算します。実際の観測間隔のばらつきは `pollP99Ms` で確認できます。

### 初回試作の結果

[初回試作の全 2,000 件](results/realtime-trial.csv)。旧・新・新・旧の 4 起動、1 起動 50 回、各条件・各版 100 回です。720p60、WSS の通常 Canvas2D を固定した場合、静止画面で中央値 48.90 → 34.99 ms、動きのある画面で 43.71 → 45.54 ms でした。WebRTC デスクトップの静止時 P95 は 69.08 → 78.78 ms と悪化したため、WebRTC の画面取得間隔と RTP の時刻制御を変更しました。初回の数値にはこれらの変更や Worker 既定化は含まれません。

### 同じ配信で WSS 描画だけを変更した比較

仮想 GPU を使えるようにした Chromium 156 と、PR #10 を基にした開発版ホストで比較しました。4 方式の比較では全て同じホスト、同じブラウザ設定です。描画方式を明示し、開始時と終了時の統計が一致すること、WebGPU が代替経路に戻っていないことを検査しました。[全 800 件](results/realtime-renderers.csv)

|描画|静止時 中央値 / P95 / P99（ms）|動きあり 中央値 / P95 / P99（ms）|動きあり 描画 fps|
|---|---:|---:|---:|
|通常の Canvas2D|41.46 / 72.36 / 85.49|67.54 / 158.91 / 241.49|52.5|
|Worker Canvas2D|45.89 / 114.27 / 140.66|88.45 / 344.01 / 432.07|54.0|
|WebGL2 Worker|51.35 / 164.73 / 199.08|67.74 / 139.85 / 208.22|27.7|
|Worker WebGPU|178.76 / 301.09 / 324.99|302.69 / 572.91 / 739.92|9.1|

- 描画 fps は各起動で最初の描画から統計取得時までの平均値を求めた後、4 起動の中央値を掲載しています。ブラウザへ描画を渡す頻度であり、物理モニターの更新回数とは差があります。CSV の meanRenderFPS と drops は同じ起動内の各行に共通です。
- この条件では通常の Canvas2D が両画面で中央値最小です。動きのあるときの WebGL2 との差は 0.2 ms で、測定の揺れを考えると優劣を断定できません。動きのある画面で 100 ms を超えた入力は各 100 件のうち WebGL2 が 17 件、通常の Canvas2D が 22 件、Worker Canvas2D が 44 件、WebGPU が 100 件でした。WebGL2 はこの条件で遅延の P95 が最小ですが、描画頻度が低いので動きの滑らかさも別に確認します。
- Worker Canvas2D と Worker WebGPU は同じ Worker 内で受信・復号します。通常の Canvas2D はメインで受信・復号・描画し、WebGL2 はメインで復号して Worker へ渡します。このため各方式の違いにはスレッド間の転送なども含みます。
- SwiftShader は CPU で GPU の動作を再現します。Xvfb と同居し、ほかの処理とも CPU を共有します。実 GPU の WebGPU 性能、描画 API 単体の実行時間、通常設定のブラウザでの結果には換算できません。最初のテストで WebGPU の映像取り込みができなかった構成は通常 Canvas2D への復帰確認にのみ使いました。

#### 再現手順

Linux でテスト用の Xvfb、Xauth、libXtst、Chromium とプロジェクトの Web 依存関係を準備します。ホストの同じフォルダーに同梱の wwwroot と x11-capture を置いてください。各方式を毎回違う順番で 4 回起動し、1 回に 4 件を準備、25 件を測定します。入力間隔の乱数シードも対応させています。実 GPU のある端末でブラウザ自体の実機性能を測る場合には、仮想 X サーバーの制約と利用アダプターを別途確認してください。

```sh
CHROMIUM=/usr/bin/chromium SOFTWARE_WEBGPU=1 LP_NUM_THREADS=3 \
  python3 tests/compare_renderers.py --host artifacts/measure/Host.dll \
  --samples 25 --scenes idle motion > renderers.csv
```

今回の仮想画面では Mesa 25.0.7 のソフトウェア Vulkan ライブラリの検索先もテストプロセスに設定しました。WebGPU アダプターは各起動で SwiftShader と確認しました。SOFTWARE_WEBGPU は使い捨てのローカル試験でのみソフトウェア描画用のブラウザオプションを有効にします。普段のブラウザには設定しないでください。指定を省略すると既定の GPU 選択を使います。対象の方式を利用できない場合、測定をエラーで停止します。
