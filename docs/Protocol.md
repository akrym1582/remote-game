# プロトコル v1

数値は little endian。POST /api/login は JSON の password と引き換えに Secure/HttpOnly/SameSite=Strict Cookie とポリシー・ICE を返します。POST /api/start は mode (RTC/WSS)、codec (AV1/H265/H264)、height (720/1080)、fps (30/60)、min/target/max (2〜30 の整数 Mbps、昇順)、auto/audio (bool)、display (0〜7) を受けます。範囲外は 400 で稼働中の世代を維持します。応答の generation と settings は要求の受理、映像表示は再生成功を表します。POST /api/logout で失効します。

/api/ws/control と WSS 用 /api/ws/video、音声有効時の /api/ws/audio は最初の 5 秒以内に対応する tickets の 64 文字を送ります。チケットは発行から 15 秒有効で 1 回限りです。Cookie と同一 Origin も必要です。RTC は続いて control 上で offer、answer の JSON を交換します。control の入力以外は JSON で ready、error、key、ping/rtt/queue/loss、pong/mbps/encode/wait/sent 等を扱います。SDP 上限 64 KiB、通常制御 512 B、分割 64 回まで。圧縮は無効です。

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

例 01010100020000000300000004000000000000000500000002000000ABCD。世代不一致と長さ不一致はエラーです。再構成とキュー超過後はキーフレームを待ちます。

## 入力

control は先頭 01、次が種別。00 は解除、01 は開始・100 ms ごとの継続、04 は仮想キー 8〜222 と down (0/1)、05 はボタン番号 0〜2 と down、06 は相対フラグと x,y（絶対 u16、相対 i16）、07 はホイール方向 0/1。各数値は指定がなければ u8。

03 は 28 B の全状態です。RTC では unordered、maxRetransmits=0 の pad を優先します。2〜3 はデバイス 0 と予約 0、4 は seq u32、8 はブラウザ単調時刻 ms u32。12〜27 はレポート ID 1、ボタン u16、LX/LY/RX/RY i16、LT/RT u16、Hat 0〜7（上から時計回り）または 8（中立）。例 01030000010000000000000001010000000000000000000000000008。古い seq は無視します。最大 125 Hz のポーリング、入力全体のホスト上限 500 件/秒です。
