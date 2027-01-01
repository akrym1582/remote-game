# Linux 配信ホスト（X11 / Wayland 検証版）


[配布ページ](https://github.com/akrym1582/remote-game/releases/tag/v0.1.0-linux.3) の Assets から、新規導入はブラウザー版を含む `remote-game-linux-host.tar.gz` を選びます。既存 Linux ホストの画面だけ更新する場合は `remote-game-web.zip` を展開し、ホストを停止して元の wwwroot を別の場所に退避し、展開した wwwroot に差し替えます。再起動後にブラウザーを再読み込みしてください。

X11 または Wayland の画面、システム音声、キーボード・マウス操作をブラウザーで使えます。映像は CPU で H.264 にエンコードし、音声は Opus に変換します。接続は HTTPS と WSS を使い、WebRTC でも映像・音声とパッド入力を送れます。

| 項目 | 対応範囲 |
|---|---|
| 映像 | X11 のルート画面または Wayland で選んだモニター 1 台。720p / 1080p、30 / 60 fps を選択。縦横比を保ちたい場合は 16:9 の X11 画面を用意 |
| 音声 | PulseAudio または PipeWire の PulseAudio 互換サーバーの出力モニター。マイクは対象外 |
| 入力 | XTEST または RemoteDesktop ポータルによるキーボード・マウス。絶対・相対移動、クリック、ホイール。ブラウザーから届くキーに対応し、一部の特殊キーは未対応 |

仮想ゲームパッドは任意です。配布中の linux.3 は CPU エンコード・固定帯域で、複数出力の個別配信には未対応です。通信方式が自動の場合は H.264 で WebRTC を試し、接続できなければ WSS に切り替えます。最初は 720p / 30 fps で試してください。GPU 実機でのゲーム動作や遅延は未測定です。

## 1. 準備する

- .NET 10 ASP.NET Core Runtime、FFmpeg（x11grab、PulseAudio、libx264 対応）、X11 と XTEST のライブラリを用意します。Ubuntu / Debian では FFmpeg と libx11-6、libxtst6、pulseaudio-utils が利用できます。
- キーボードとマウスが操作できる専用の X11 または Wayland 検証セッションを用意し、同じユーザーでゲームとホストを起動します。画面全体と指定した出力音声が共有されます。たとえば Xephyr の専用画面にゲームを起動できます。通常の作業デスクトップやサインイン画面は配信に使わないでください。ホストは昇格なしで起動します。
- GitHub Releases に Linux 検証版があれば、Assets から remote-game-linux-host.tar.gz と SHA256SUMS.txt を取得し、同じフォルダーで `sha256sum -c --ignore-missing SHA256SUMS.txt` を実行します。ブランチのビルドは GitHub Actions の Linux host ワークフローから取得できます。ソースから作る場合は Go 1.25.5 以降、.NET 10 SDK とリポジトリ指定の Node.js を用意し、ルートで ./tools/Build-LinuxHost.sh を実行します。出力は artifacts/remote-game-linux-host.tar.gz です。

## 2. 起動する

アーカイブを専用フォルダーに展開し、そこで実行します。初回は .NET 10 SDK で localhost 用の開発証明書を作成し、テストするブラウザーでその証明書を信頼設定してください。

```bash
dotnet dev-certs https
dotnet Host.dll password
./Run-LinuxHost.sh --urls=https://localhost:7443
```

同じ PC のブラウザーで https://localhost:7443 を開き、設定したパスワードで接続します。音声も共有する場合は、次のように一覧からゲームが使う出力の `.monitor` 名を選びます。

```bash
pactl list short sources
./Run-LinuxHost.sh --audio YOUR_OUTPUT.monitor --urls=https://localhost:7443
```

別の端末からの接続は [直接接続手順](https://github.com/akrym1582/remote-game/blob/main/docs/RemoteAccess.md) の HTTPS と Origin の設定を使います。証明書と URL を接続先に合わせ、LAN や VPN 内の許可した端末だけにポートを開きます。

## 3. Wayland・WebRTC・仮想ゲームパッドを使う

- **Wayland** は GNOME や KDE など、RemoteDesktop と ScreenCast の両方に対応する xdg-desktop-portal バックエンドと PipeWire が必要です。Ubuntu 24.04 では python3-dbus、python3-gi、python3-gst-1.0、gstreamer1.0-pipewire、gstreamer1.0-plugins-good、gstreamer1.0-plugins-ugly を用意します。起動スクリプトが Wayland を検出します。接続時、ホスト側で共有するモニター 1 台を選び、キーボードとポインターの操作を許可します。配信の再作成時は再承認が必要です。許可するまで映像・音声の配信は待機します。
- **WebRTC** は同梱の rtc を使います。UDP 50000〜50049 について、接続元を限定した通信経路を用意します。TURN を使う場合は環境変数 Ice に JSON 配列を設定し、各要素の urls は文字列の配列で渡します。キーボードとマウスは制御 WSS、パッドは DataChannel が開くとそちらを使います。
- **仮想ゲームパッド** は libevdev2 と、専用ユーザーが書き込める /dev/uinput が必要です。許可された環境で `./Run-LinuxHost.sh --gamepad --urls=https://localhost:7443` と起動します。音声を使う場合は --gamepad の後に --audio と出力モニター名を追加します。ブラウザーのパッド設定またはタッチ操作を有効にしてください。セッション終了時にデバイスを破棄します。uinput の書き込み権限は他の入力デバイスの作成も許すため、専用ユーザーに限定してください。

## 開発版で低遅延の設定を試す

[方式別の遅延早見表](Latency.md) では、Linux ホストからブラウザとデスクトップ版に配信した結果を比較できます。

開発版のホストと同梱の Web を使います。Web だけを差し替える場合、新しい解像度・FPS・音声長は旧ホストでは使えません。[設定と統計の読み方](Realtime.md) を参照してください。

- X11 は既定の `--encoder auto` で、同梱の `x11-capture` を試します。XDamage で変更を検知し、XShm で画像を取得します。出力と同じサイズの 32 ビット画面では、対応 CPU で SSSE3 を使って BT.709 に変換します。サイズ変更時などは libswscale を使い、libx264 で圧縮します。静止中はおおむね 100 ms ごとに更新し、変更検知時は次の取得可能な時点で送ります。
- 起動時に XDamage・XFixes・MIT-SHM や対応する FFmpeg の共有ライブラリが使えない場合は、従来の FFmpeg コマンドに戻ります。`--encoder x264` でこの経路を選択できます。統計の gpu に実際の経路が表示されます。
- X11 で GPU 圧縮を明示的に試す場合は、起動時に `./Run-LinuxHost.sh --encoder nvenc --urls=https://localhost:7443` を実行します。VAAPI は `nvenc` を `vaapi` に置き換えます。対応 FFmpeg、ドライバーと実行ユーザーのデバイス権限が必要です。VAAPI は /dev/dri/renderD128 を使います。X11 の画像取得と GPU への転送があります。失敗時は `auto` に戻してください。
- 540p / 720p / 1080p と 30 / 60 / 90 / 120 fps を選択できます。自動調整では X11 は帯域と解像度、Wayland は帯域を変更します。Wayland は許可された PipeWire の画面と GStreamer x264enc を使用します。
- 低遅延の WSS では「WSS 描画」の「自動」で WebGL2 を優先します。対応ブラウザでは Worker が描画し、WebGL2 が使えない場合は Canvas2D に切り替えます。WebRTC の場合はブラウザの video 要素で再生します。

## 4. 確認する

画面と音声を確認し、ブラウザーの「入力を開始」を押してキーボード・マウスを試します。Escape または接続終了で入力を解除します。配信を終えたらホストを終了します。

音が出ない場合はブラウザーの音声設定と、ゲームの出力先が指定したモニターに対応するかを確認します。X11 で映像が出ない場合はゲームとホストが同じ X11 DISPLAY を使い、FFmpeg に x11grab と libx264 があるかを確認します。

## 通信が途切れたら

「再接続」を有効にすると通信が戻ったとき自動で配信を再開します。再接続中は画面に試行回数が出ます。復旧後は「入力を開始」を押してください。Wayland の場合はホスト側の共有許可も確認します。[再接続の条件](CodecAndTransport.md)

## メンテナー向けの公開手順

公開するコミットを選び、Linux 用のタグを付けて push します。`v0.1.0-linux.1` は最初の検証版の例です。

```bash
git tag -a v0.1.0-linux.1 -m "Linux X11 preview 1"
git push origin refs/tags/v0.1.0-linux.1
```

Linux host ワークフローが、タグのコミットで X11 の統合試験、.NET と Web の検査、アーカイブのビルドを実行します。成功すると同じアーカイブと SHA256SUMS.txt を GitHub のプレリリースに添付します。通常のブランチ push と PR では Actions の成果物を生成します。
