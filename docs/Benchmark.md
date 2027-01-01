# 性能測定手順

画面に許諾済みの同じ動きのある自作映像を表示し、Run-Benchmark.ps1 で各 90 フレームをエンコードします。artifacts/probe-* の生ストリーム、ffprobe JSON、summary.csv のコーデック、1280×720、8bit、復号結果を確認します。GPU 非対応は失敗として記録します。これは初期化と復号の試験です。静止画面と動きのあるゲームを分けて配信性能を測ります。

1. GPU、VM サイズ、リージョン、ドライバー、OS、ブラウザ、画面、TURN の有無、ソース、設定を固定します。AV1 8、HEVC 10、H.264 12 Mbps は初期目安です。同一帯域でも比較します。
2. 各 30 分、720p30、1080p30/60、RTC と WSS、video と WebGL2 と Canvas2D の組合せで実施します。前後の JSON、CPU、GPU Encode/Decode、メモリ、温度、利用可能なら電力と GPU コピー数を記録します。WSS の encode は取得待ちを含む 1 回分です。P95 は別途 ETW/GPUView で取得後から出力までを計測してください。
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

## ブラウザーの WSS 自動描画

低遅延モードでは WebCodecs の出力をそのまま Canvas2D に渡し、非同期描画（desynchronized）を要求します。ブラウザーが受け入れた場合、統計に Canvas2D (desynchronized) と表示されます。画面のちらつきや負荷が気になる場合は設定で「WSS 描画」を「WebGL2」に変更するか、「安定性優先」を有効にしてください。WebRTC の映像は引き続き video 要素で表示します。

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
