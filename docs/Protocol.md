# プロトコル v1

数値は little endian。POST /api/login は JSON の password と引き換えに Secure/HttpOnly/SameSite=Strict Cookie とポリシー・ICE を返します。POST /api/start は mode (RTC/WSS)、codec (AV1/H265/H264)、height (540/720/1080)、fps (30/60/90/120)、min/target/max (2〜30 の整数 Mbps、昇順)、auto/audio (bool)、display (0〜7) を受けます。範囲外は 400 で稼働中の世代を維持します。応答の generation と settings は要求の受理、映像表示は再生成功を表します。POST /api/logout で失効します。

/api/ws/control と WSS 用 /api/ws/video、音声有効時の /api/ws/audio は最初の 5 秒以内に対応する tickets の 64 文字を送ります。チケットは発行から 15 秒有効で 1 回限りです。Cookie と同一 Origin も必要です。RTC は続いて control 上で offer、answer の JSON を交換します。control の入力以外は JSON で ready、error、key、ping/rtt/queue/loss、pong/mbps/encode/wait/sent 等を扱います。SDP 上限 64 KiB、通常制御 512 B、分割 64 回まで。圧縮は無効です。

開発版では login 応答の heights / fps が選択可能な値を示します。start の任意項目 adaptiveResolution と shortAudio は未指定時 false。前者は auto と同時に有効な場合に設定解像度を上限として動的に切り替えます。Wayland では解像度を維持します。後者は 10 ms 単位の Opus を選びます。従来の 20 ms も受信できます。

- ping には RTT、最大復号待ち件数 queue、区間損失率 loss（%）、ジッター jitter と復号時間 decode（ms）を添えます。ホストは 500 ms 未満の間隔の報告を集計に使いません。
- pong の mbps と height はホストの次の目標値、stale は破棄したフレーム数です。hostMs.grab / encode / read / send は各々 Count と P50 / P95 / P99（ms）を返します。取得できない値は null です。WSS / RTC の経路による定義は [統計の読み方](Realtime.md) を参照してください。
- ブラウザの映像専用 Worker が video ソケットを所有する場合も、同一 Origin、Cookie、video 用単回券が必要です。control 券とパスワードを Worker に渡しません。受信元の異常終了時は同じ券で再試行せず配信を作り直します。

## メディア

1 メッセージは 28 B ヘッダーと 1〜4194304 B のアクセスユニット。RTC 子プロセスへの入力も同じです。AV1 はサイズ付き OBU、H.264/HEVC はインバンド SPS 等を持つ Annex B、音声は Opus です。B フレームなしを想定します。

|位置|型|意味|
|---|---|---|
|0|u8|1|
|1|u8|1 映像、2 音声|
|2|u16|bit 0 key、他 0|
|4|u32|設定世代|
|8|u32|ストリーム別連番|
|12|u64|開始からのホスト単調時計 µs|
|20|u32|duration µs|
|24|u32|payload 長|

映像の時刻はホストの単調時計に基づきます。計測可能な経路は読み取り終了からエンコード時間を引いた概算です。duration は映像の設定周期、音声は 10000 または 20000 µs です。Pion は映像時刻を 90 kHz に換算し、静止・破棄による間隔の変化を RTP タイムスタンプに反映します。RTP のシーケンス番号は送信パケットごとに連続します。

例 01010100020000000300000004000000000000000500000002000000ABCD。世代不一致と長さ不一致はエラーです。再構成とキュー超過後はキーフレームを待ちます。

## 入力

control は先頭 01、次が種別。00 は解除、01 は開始・100 ms ごとの継続、04 は仮想キー 8〜222 と down (0/1)、05 はボタン番号 0〜2 と down、06 は相対フラグと x,y（絶対 u16、相対 i16）、07 はホイール方向 0/1。各数値は指定がなければ u8。

03 は 28 B の全状態です。RTC では unordered、maxRetransmits=0 の pad を優先します。2〜3 はデバイス 0 と予約 0、4 は seq u32、8 はブラウザ単調時刻 ms u32。12〜27 はレポート ID 1、ボタン u16、LX/LY/RX/RY i16、LT/RT u16、Hat 0〜7（上から時計回り）または 8（中立）。例 01030000010000000000000001010000000000000000000000000008。古い seq は無視します。低遅延時は接続済み物理パッドを約 5 ms 間隔で確認し、同じ状態は約 50 ms 間隔で再送します。ホストの入力上限は全体で 500 件/秒です。
