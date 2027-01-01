# アーキテクチャ

Windows 配信ホストは対話セッションで動作します。映像取得は DXGI / D3D11、音声取得は WASAPI、キーボードとマウスは SendInput を使います。Linux は [X11 / Wayland 配信ホスト](LinuxHost.md) を検証中です。Linux 端末は対応ブラウザーから視聴・操作する側としても使えます。

## Go と .NET の役割分担

Windows と Linux のホストはいずれも、WebRTC 接続時にだけ Go の子プロセスを起動します。下図の矢印は主なデータの向きを示します。

```mermaid
flowchart LR
    subgraph HostMachine["配信 PC · Windows / Linux"]
        Capture["映像・音声の取得とエンコード<br/>DXGI / X11 / Wayland など"]
        Host[".NET 10 ホスト<br/>認証・セッション管理・配信制御・入力適用"]
        Sender["Go · Pion WebRTC<br/>rtc / rtc.exe"]
        Capture -->|"圧縮映像・Opus"| Host
        Host -->|"標準入力 · SDP オファーと圧縮メディア"| Sender
        Sender -->|"標準出力 · SDP アンサーと受信状況・パッド入力"| Host
    end

    Browser["ブラウザ<br/>WebRTC 標準 API または WebCodecs"]

    subgraph DesktopMachine["操作 PC · デスクトップ版"]
        Receiver["Go · Pion WebRTC<br/>receiver / receiver.exe"]
        Desktop[".NET 10 デスクトップ<br/>接続・入力・復号と再生の制御"]
        Receiver -->|"標準出力 · SDP オファーと圧縮メディア"| Desktop
        Desktop -->|"標準入力 · 接続設定と SDP アンサー"| Receiver
    end

    Host <-->|"HTTPS / WSS · 認証・接続交渉・入力、WSS 時のメディア"| Browser
    Host <-->|"HTTPS / WSS · 認証・接続交渉・入力、WSS 時のメディア"| Desktop
    Sender -->|"WebRTC · 映像と音声"| Browser
    Sender -->|"WebRTC · 映像と音声"| Receiver
    Browser -.->|"WebRTC DataChannel · ゲームパッド"| Sender
```

|担当|処理する内容|
|---|---|
|[.NET ホスト](../src/Host/StreamRun.cs)|認証済みセッションの管理、取得・エンコードの制御、入力の検証と OS への適用。WSS モードでは映像と音声も送信|
|[Go 送信側](../src/Rtc/main.go)|ICE による接続確立、圧縮メディアの RTP 送信、損失やキーフレーム要求の通知、ブラウザのゲームパッド入力の中継|
|[Go 受信側](../src/Rtc/cmd/receiver/main.go)|デスクトップの `--rtc` モードで RTP を受信し、復号前の H.264 と Opus を .NET に渡す|
|[.NET デスクトップ](../src/Desktop/Program.cs)|ホストへの認証と接続交渉、WSS での入力送信、FFmpeg と SDL2 などを用いた復号・表示・再生の制御|
|[ブラウザ](../src/Web/stream.ts)|WebRTC はブラウザ標準 API で再生。WSS は WebCodecs と描画処理を使用。ゲームパッドは DataChannel が開いていればそちらを使用し、接続前などは WSS で送信|

WebRTC の映像・音声は直接接続または TURN 経由です。ログインや SDP の交換は .NET ホストとの HTTPS / WSS を通ります。ブラウザの DataChannel で受けたゲームパッド入力も、最終的には .NET ホストが検証して OS に適用します。WSS モードでは Go の子プロセスは起動しません。配布物にはビルド済みのため、実行時に Go のインストールは不要です。

## Linux X11 / Wayland ホスト（検証版）

```mermaid
flowchart LR
    Browser["操作端末のブラウザー"]
    Host["Linux Host.dll<br/>認証・配信・入力制御"]
    FFmpeg["FFmpeg CLI<br/>x264 / NVENC / VAAPI"]
    Native["x11-capture<br/>XDamage・XShm・libx264"]
    X11["専用 X11 セッション"]
    Pulse["PulseAudio 出力モニター"]
    Portal["RemoteDesktop ポータル<br/>モニター選択・入力許可"]
    GST["PipeWire + GStreamer"]
    RTC["rtc · Pion"]
    Pad["libevdev · /dev/uinput"]
    Portal -->|"許可した画面"| GST
    GST -->|"H.264"| Host
    Host -->|"キー・ポインター"| Portal
    Host -->|"任意の仮想パッド"| Pad
    Host <-->|"メディア・制御"| RTC
    RTC <-->|"WebRTC · 直接または TURN"| Browser
    X11 -->|"自動・変更を検知"| Native
    Native -->|"H.264"| Host
    X11 -->|"明示選択または代替・x11grab"| FFmpeg
    Pulse -->|"48 kHz PCM"| FFmpeg
    FFmpeg -->|"H.264 と PCM（別プロセス）"| Host
    Host <-->|"HTTPS / WSS · H.264・Opus・入力"| Browser
    Host -->|"XTEST · キーボードとマウス"| X11
```

以下は Windows ホストの構成です。

## 接続構成

ホストの起動方法は、直接接続、同一 PC の IIS、Azure App Service 経由のいずれかを選びます。

```mermaid
flowchart LR
    Browser["操作端末のブラウザー"]
    Direct["Windows PC<br/>Host.exe"]
    subgraph IISHost["同じ Windows PC"]
        IIS["IIS + YARP"]
        Local["Host.exe"]
    end
    App["Windows App Service<br/>Entra ID・Web UI・YARP"]
    VM["Windows VM<br/>Host.exe"]
    ARM["Azure Resource Manager<br/>VM の状態・起動・割り当て解除"]

    Browser <-->|"直接接続 · HTTPS / WSS · TCP 7443"| Direct
    Browser <-->|"IIS 経由 · HTTPS / WSS · TCP 443"| IIS
    IIS <-->|"HTTPS / WSS · localhost:7444"| Local
    Browser <-->|"App Service 経由 · HTTPS / WSS · TCP 443"| App
    App <-->|"VNet · HTTPS / WSS · プライベート IPv4:7444"| VM
    App -->|"マネージド ID · 任意設定"| ARM
    ARM -->|"設定した VM 1 台の電源管理"| VM
```

App Service の管理画面は VM が停止中でも利用できます。VM 起動後は Windows の対話ログインと Host.exe の起動が必要です。

[直接接続](RemoteAccess.md) ・ [IIS](IIS.md) ・ [App Service](AppService.md)

## 映像・音声と入力の経路

```mermaid
flowchart LR
    Browser["操作端末のブラウザー"]
    Entry["HTTPS / WSS の入口<br/>直接・IIS・App Service"]
    subgraph Windows["Windows の対話セッション"]
        Host["Host.exe<br/>認証・配信・入力制御"]
        RTC["rtc.exe<br/>Pion WebRTC"]
        Game["ゲームとデスクトップ"]
    end
    TURN["TURN<br/>中継が必要な場合"]

    Browser <-->|"HTTPS API・制御 WSS・WebRTC シグナリング"| Entry
    Entry <-->|"API と WSS · WSS モードでは映像・音声も転送"| Host
    Game -->|"画面・音声の取得"| Host
    Host -->|"キーボード・マウス・パッド入力"| Game
    Host <-->|"匿名パイプ · 圧縮済みメディア・SDP・パッド"| RTC
    RTC <-->|"WebRTC 直接 · 映像・音声・パッド"| Browser
    RTC <-->|"WebRTC 中継"| TURN
    TURN <-->|"WebRTC 中継"| Browser
```

WebRTC のメディアとパッド用 DataChannel は直接通信または TURN を使います。キーボード・マウスは制御 WSS を使います。IIS と App Service が中継する範囲は HTTPS と WSS です。

## 実行境界

Kestrel は静的 UI、認証、ストリームの世代と単回券を管理します。操作者は 1 人です。世代の変更で旧 CancellationToken を停止し、プロセス単位の SemaphoreSlim で映像と入力の二重起動を抑えます。C# StreamRun が受信、音声、映像、監視を別タスクで処理します。ホストは Windows の通常の対話ユーザーとして動かします。

- RemoteMedia.dll は FFmpeg ddagrab で DXGI の画面とポインターを取り出します。フレームの D3D11 デバイスから ID3D11VideoProcessor を作り、NV12 SDR BT.709 に変換して同じデバイスの AMF/NVENC に渡します。CPU へ戻すのは圧縮済みバイト列です。ドライバー内部のコピーは未計測です。画面モードは変更しません。
- NAudio の WASAPI loopback から 48 kHz ステレオに変換し、Concentus で低遅延時 10 ms、安定性優先または旧クライアント時 20 ms の Opus にします。無音時はゼロ補充し、停止時は再初期化します。マルチチャンネルは未対応です。
- RTC は匿名パイプで rtc.exe にフレームを送り、応答 SDP、PLI、パッドを受け取ります。Pion が ICE、DTLS、SRTP、RTP、RTCP、SCTP を処理します。WSS は映像・音声・制御を分離し、送信中に次の 1 枚だけを用意します。2 つの領域を交互に使い、送信中の領域は再利用しません。古い圧縮映像を省いた後は参照関係を保つためキーフレームを待ちます。各送信の期限は 1.5 秒です。
- ブラウザは WebRTC を video 要素で再生します。低遅延 WSS の「自動」は専用 Worker で受信・復号し、OffscreenCanvas 2D に描画します。WebGL2 を選ぶとメインスレッドで受信し、WebCodecs の復号結果を WebGL2 描画用 Worker に 1 枚ずつ渡します。Worker に渡せない環境ではメインスレッドで WebGL2 を試します。WebGL2 の初期化や描画に失敗した場合は Canvas2D に戻ります。安定性優先では画面更新ごとに最新フレームを渡します。AudioWorklet は低遅延時 30〜40 ms、安定性優先時 100 ms までの音声を保持します。
- Broker はキー・マウスを SendInput に渡します。Windows パッドは利用可能なら ViGEmBus、次に HID 用パイプを試します。Linux のパッドは明示的に有効にしたときだけ uinput に送ります。

## ブラウザの WSS 映像経路

```mermaid
flowchart LR
    Host["Host・単回券と所有者検証"] -->|"video WSS・WebGL2 / Canvas2D など"| Main["メインスレッド"]
    Host -->|"video WSS・低遅延の 自動 / Worker / WebGPU"| Worker["映像専用 Worker"]
    Main --> Decode["WebCodecs"]
    Decode --> Canvas["Canvas2D"]
    Decode -->|"VideoFrame を 1 枚ずつ"| GL["WebGL2 Worker / WebGL2"]
    GL -.->|"利用不可・描画失敗"| Canvas
    Main <-->|"描画変更時の圧縮フレーム転送"| Worker
    Worker --> Decode2["Worker 内 WebCodecs"]
    Decode2 -->|"既定"| Off["OffscreenCanvas 2D"]
    Decode2 --> GPU["WebGPU・外部テクスチャ"]
    GPU -.->|"利用不可"| Off
    Main <-->|"control WSS・入力 / 統計"| Host
```

映像用 WSS は同じ世代で 1 本です。描画を切り替えてもソケットは維持します。入力と認証はメインスレッドが担当します。[描画と統計の見方](Realtime.md)

[選定理由](adr/0001-media.md) ・ [通信と画質](CodecAndTransport.md)

## .NET 10 デスクトップ端末

```mermaid
flowchart LR
    Client["RemoteGame.Desktop"] <-->|HTTPS 認証・WSS 入力と SDP| Host
    Host -->|WSS 配信時| Client
    Host -->|WebRTC 配信時| RTC["ホスト側 Pion"]
    RTC -->|DTLS-SRTP| Receiver["端末側 receiver"]
    Receiver -->|匿名パイプ H.264 / Opus| Client
    Client --> Decoder["FFmpeg CPU / NVIDIA NVDEC"]
    Decoder -->|YUV420P / NV12| SDL2
    Client --> D3D["D3D11VA"] --> DXGI["D3D11 / DXGI"]
    Client --> VA["VAAPI"] --> EGL["DMA-BUF / EGL"]
    Client --> Concentus --> SDL2
```
