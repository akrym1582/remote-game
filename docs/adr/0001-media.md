# 0001　メディアとブラウザ描画

採用案は .NET 10 と Pion WebRTC v4.2.32（MIT）の子プロセス構成です。TrackLocalStaticSample の外部アクセスユニット入力、AV1Payloader、H265Payloader、H264Payloader、Opus、PLI と DataChannel を共通のパイプから利用できます。SIPSorcery と libdatachannel は比較候補です。Go の追加ビルドと IPC コピーを許容し、メディア処理から ICE 実装を分離しました。Linux のローカル TURN 試験で AV1 と H.264 のブラウザ復号を確認しました。HEVC は受信側が非対応で SDP と実再生は未確認です。

映像は C++20 と FFmpeg 8.0 shared（構成依存の LGPL/GPL）による AMF/NVENC を選択しました。SDK 直接リンクを避け、共通の D3D11 ハードウェアフレーム API を使います。ビルドによる機能差があるため probe が必要です。対象は Radeon PRO V710、A10、AV1 対応 NVIDIA です。

低遅延 WSS の既定は Worker Canvas2D です。映像の受信・復号・描画を UI から分離します。手動選択の WebGL2 では、VideoFrame をテクスチャに渡す実装を Worker とメインで共有でき、Worker の描画待ちを 1 枚に制限できます。Canvas2D を互換経路とします。開発版では WebGPU の external texture も比較用に選べます。[仮想 GPU の測定](../Benchmark.md) と実機での性能は区別します。端末 GPU 上のコピー数、電力、Android での動作は未計測です。WebGL2 という表示から物理 GPU 使用や復号支援を断定できません。
