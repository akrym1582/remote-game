# Linux 配信ホスト（X11 検証版）

X11 の画面、システム音声、キーボード・マウス操作をブラウザーで使えます。映像は CPU で H.264 にエンコードし、音声は Opus に変換します。接続は HTTPS と WSS です。

| 項目 | 対応範囲 |
|---|---|
| 映像 | X11 のルート画面。720p / 1080p、30 / 60 fps を選択。縦横比を保ちたい場合は 16:9 の X11 画面を用意 |
| 音声 | PulseAudio または PipeWire の PulseAudio 互換サーバーの出力モニター。マイクは対象外 |
| 入力 | XTEST によるキーボード・マウス。絶対・相対移動、クリック、ホイール。ブラウザーから届くキーに対応し、一部の特殊キーは未対応 |

Wayland、仮想ゲームパッド、GPU エンコード、WebRTC、複数出力の個別選択、動的なビットレート制御には未対応です。ブラウザーは Linux ホストに接続すると WSS / H.264 を選びます。最初は 720p / 30 fps で試してください。GPU 実機でのゲーム動作や遅延は未測定です。

## 1. 準備する

- .NET 10 ASP.NET Core Runtime、FFmpeg（x11grab、PulseAudio、libx264 対応）、X11 と XTEST のライブラリを用意します。Ubuntu / Debian では FFmpeg と libx11-6、libxtst6、pulseaudio-utils が利用できます。
- キーボードとマウスが操作できる専用の X11 検証セッションを用意し、同じユーザーでゲームとホストを起動します。画面全体と指定した出力音声が共有されます。たとえば Xephyr の専用画面にゲームを起動できます。通常の作業デスクトップやサインイン画面は配信に使わないでください。ホストは昇格なしで起動します。
- GitHub Releases に Linux 検証版があれば、Assets から remote-game-linux-host.tar.gz と SHA256SUMS.txt を取得し、同じフォルダーで `sha256sum -c SHA256SUMS.txt` を実行します。ブランチのビルドは GitHub Actions の Linux host ワークフローから取得できます。ソースから作る場合は .NET 10 SDK とリポジトリ指定の Node.js を用意し、ルートで ./tools/Build-LinuxHost.sh を実行します。出力は artifacts/remote-game-linux-host.tar.gz です。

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

## 3. 確認する

画面と音声を確認し、ブラウザーの「入力を開始」を押してキーボード・マウスを試します。Escape または接続終了で入力を解除します。配信を終えたらホストを終了します。

音が出ない場合はブラウザーの音声設定と、ゲームの出力先が指定したモニターに対応するかを確認します。映像が出ない場合はゲームとホストが同じ X11 DISPLAY を使い、FFmpeg に x11grab と libx264 があるかを確認します。

## メンテナー向けの公開手順

公開するコミットを選び、Linux 用のタグを付けて push します。`v0.1.0-linux.1` は最初の検証版の例です。

```bash
git tag -a v0.1.0-linux.1 -m "Linux X11 preview 1"
git push origin refs/tags/v0.1.0-linux.1
```

Linux host ワークフローが、タグのコミットで X11 の統合試験、.NET と Web の検査、アーカイブのビルドを実行します。成功すると同じアーカイブと SHA256SUMS.txt を GitHub のプレリリースに添付します。通常のブランチ push と PR では Actions の成果物を生成します。
