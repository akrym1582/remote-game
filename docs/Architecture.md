# 実行境界

Kestrel は静的 UI、認証、ストリームの世代と単回券を管理します。操作者は 1 人です。世代の変更で旧 CancellationToken を停止し、プロセス単位の SemaphoreSlim で映像と入力の二重起動を抑えます。C# StreamRun が受信、音声、映像、監視を別タスクで処理します。ホストは Windows の通常の対話ユーザーとして動かします。

- RemoteMedia.dll は FFmpeg ddagrab で DXGI の画面とポインターを取り出します。フレームの D3D11 デバイスから ID3D11VideoProcessor を作り、NV12 SDR BT.709 に変換して同じデバイスの AMF/NVENC に渡します。CPU へ戻すのは圧縮済みバイト列です。ドライバー内部のコピーは未計測です。画面モードは変更しません。
- NAudio の WASAPI loopback から 48 kHz ステレオに変換し、Concentus で 20 ms の Opus にします。無音時はゼロ補充し、停止時は再初期化します。マルチチャンネルは未対応です。
- RTC は匿名パイプで rtc.exe にフレームを送り、応答 SDP、PLI、パッドを受け取ります。Pion が ICE、DTLS、SRTP、RTP、RTCP、SCTP を処理します。WSS は映像・音声・制御を分離し、送信完了まで次の映像取得を待ちます。各送信の期限は 1.5 秒です。
- UI と独立した Stream が復号・統計・入力を処理します。RTC は video、WSS は WebCodecs から rAF ごとに最新フレームを WebGL2 へ渡します。Worker へは一度に 1 枚だけ転送し、失敗時は新しい Canvas の 2D 描画へ切り替えます。AudioWorklet は最大 5 パケットを保持します。
- Broker はパッドをローカルの名前付きパイプ経由で専用プロセスに送り、キー・マウスは SendInput に限定します。カーネルは HID だけを扱います。

[選定理由](adr/0001-media.md) ・ [通信と画質](CodecAndTransport.md)
