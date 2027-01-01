# 検証マトリクス

## Linux Cloud

テスト用に FFmpeg CLI から 320×180 の自作テストパターンを 1 枚だけ符号化し、時刻を更新しながら反復送信しました。ブラウザは Linux Chromium、SwiftShader 利用可の headless 設定です。映像が動くゲームの負荷や実 GPU の速度は測定していません。[統計サンプル](results/linux-chromium.txt) は詳細パネル変更前の測定です。

|送信元と受信経路|AV1|HEVC|H.264|
|---|---|---|---|
|Pion → ローカル TURN/TCP → Chromium video|受信・描画確認|受信能力なしで skip|受信・描画確認|
|模擬 WS → Chromium WebCodecs → WebGL2 Worker → Canvas2D|復号・切替確認|受信能力なしで skip|復号・切替確認|
|V710 AMF → Windows / Linux / Android|未検証|未検証|未検証|
|A10 NVENC → Windows / Linux / Android|GPU 対象外|未検証|未検証|
|AV1 対応 NVENC → Windows / Linux / Android|未検証|未検証|未検証|

ブラウザ試験の JSON API、WebSocket とシグナリングは Playwright が代替します。RTC のメディアと DataChannel は実通信です。最初の直接試験ではブラウザの candidate が 0 件で、ローカル専用 TURN を使った試験に変更しました。Opus は合成無音、パッドは模擬ボタンの押下レポートです。WSS は AudioDecoder の出力枚数と AudioWorklet の統計を確認しました。アンダーランも発生しており音質は判定できません。受信元の GPU、音声デバイス、HID 実機は使用していません。RTC 無映像試験では同じ AV1 で WSS 開始要求までを確認しました。

## 低遅延処理の追加検証

|対象|今回の確認範囲|残る実機確認|
|---|---|---|
|X11|Xvfb に対する XDamage / XShm、SSSE3 色変換、H.264 の 720p60 → 540p60、Opus の 10 / 20 ms、入力解除|実ゲームのフレームレート、NVENC / VAAPI と CPU の比較|
|Wayland|合成映像で x264enc の配信中の帯域変更と FFmpeg 復号|GNOME / KDE のポータル許可、実画面・音声・入力|
|ブラウザ|既定の Worker Canvas2D、手動の WebGL2 Worker と Canvas2D への自動切り替え、映像受信用 Worker 異常後の新しい配信と入力解除、WebRTC / WSS 復帰、ソフトウェア WebGPU。[方式別の遅延](Latency.md)|GPU の実コピーと表示完了、HEVC、実機での高リフレッシュレート|
|デスクトップ|CPU / SDL2 の WSS と WebRTC、GPU 未検出時の代替処理、Windows DLL のクロスビルド|Windows D3D11VA と Linux VAAPI の直接表示、各 GPU の切断復旧、XInput の実機操作と振動|

## 実機確認の記入欄

|環境|確認手順と期待結果|結果|
|---|---|---|
|Windows 11 x64 / AMD・NVIDIA|Build-All.ps1 と Test-All.ps1 -Capture で GPU 名、LUID、実出力、ffprobe、復号を確認|未実施|
|Windows / Linux / Android Chromium|各 3 codec × 2 経路を固定し video の実受信と stats の一致、音、入力、タッチ、回転、全画面を確認|未実施|
|Safari / Firefox / Server|能力判定と非対応時の案内を確認|未保証|
|Kestrel WSS|プロキシ有無、映像断、接続競合、失効、WS 分割、入力中の再構成、古い世代の拒否|単体と HTTPS のみ実施|
|WebGL2|GPU あり・なし、context loss 後の Canvas 再作成、色とレンジ、拡縮を比較|仮想環境で起動、WebGL2 非対応、初期化失敗、描画 Worker 異常後の Canvas2D 継続を確認。実 GPU の context loss と色は未確認|
|WebRTC|直接 UDP、TURN、UDP 遮断、PLI、NACK、ロス、再接続と入力解除|合成 TURN と無映像のみ実施|
|HID|署名確認、導入、joy.cpl、SDL3、Godot、パイプ切断・ホスト終了時の中立化|Fake のみ実施|
|ヘッドレス|RDP を切断し画面と入力の継続、画面消失・ロック時の安全停止を確認|未実施|
|安定性|Benchmark.md の条件で各 30 分、メモリ・映像待ち・入力固着を計測|未実施|

## 通信障害と低遅延設定の追加検証

- Linux 仮想環境で映像 UDP の遅延・損失を加えた [WebRTC 比較](Latency.md#udp-loss)、ローカル WSS と模擬パッドの新旧比較を実施。音声は比較対象外。
- Windows 実機では [追加設定](Realtime.md#開発ブランチの追加設定) を一つずつ変更し、静止画からの復帰、画面切替、ロック時の配信停止、カーソル、画質、GPU 負荷と遅延を確認する。D3D11VA はウィンドウのサイズ変更と VSync 有効時も確認する。クロスビルドだけでは動作未確認。
