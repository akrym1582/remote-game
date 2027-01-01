# 開発者向けのビルド環境

配布版を使う場合は [README のダウンロードと初回起動](../README.md) から始めてください。以下はソースからビルドする人向けです。

## Windows

Windows 11 x64、PowerShell 7.3 以上、Git、Visual Studio 2022 17.14 の Desktop development with C++ と x64 Developer PowerShell、Windows SDK 10.0.26100、CMake 3.20 以上、.NET 10 SDK 10.0.404、Go 1.25.5、Node 24.22.3 を使用します。WDK と VS 拡張はドライバー構築時のみ必要です。SDK と WDK は同一ビルド系統に揃えます。ツールの検出は Setup-Windows.ps1、導入は各提供元のインストーラーを使用します。既存設定やドライバーは自動変更しません。

- [FFmpeg](https://ffmpeg.org/download.html) 8.0 系 x64 shared 開発版の include, lib, bin を同じルートに置き FFMPEG に絶対パスを指定します。実行時は bin/avcodec-62.dll, avfilter-11.dll, avutil-60.dll とそれらが要求する全 DLL、診断用 ffmpeg.exe、ffprobe.exe が必要です。MSVC リンクには avcodec.lib、avfilter.lib、avutil.lib も必要です。実行ファイル単体の静的配布版は使用できません。信頼できるビルドを検証し、他ユーザーが変更できない場所に置きます。
- ffmpeg -filters で ddagrab、ffmpeg -encoders で対象の av1/hevc/h264 と _amf または _nvenc、ffmpeg -h encoder=av1_amf 等で d3d11 を確認します。FFmpeg 側の定数は n8.0 の libavcodec/amfenc_* および nvenc_* を参照。ビルドに必要な AMF headers と nv-codec-headers は FFmpeg 提供者の構成に依存します。GPU ランタイムは GPU ドライバーから導入します。
- 発行済み版には ASP.NET Core Runtime 10 x64 が必要です。Run-Host.ps1 は通常ユーザーで実行します。別ディレクトリへの展開は -Directory で指定します。Install-Host.ps1 は任意で %LOCALAPPDATA%\RemoteGame\App にコピーします。更新時は停止して App を退避し、再導入してください。Uninstall-Host.ps1 は App だけを削除します。資格情報の削除は停止後に本人が password.hash を削除します。
- build 後、src/Web で npx playwright install chromium を実行します。Test-All.ps1 は通常の UI テストのみです。-Capture は現在のデスクトップを保存します。機密情報が映らない検証画面でのみ実行してください。
- [Vite+](https://viteplus.dev/guide/) は npm ci でローカルに固定し、src/Web で npx vp dev、npm run check を使います。dev サーバーは UI 用です。認証は発行版の HTTPS で行います。

## Linux

上記バージョンの .NET、Node、Go、CMake、C++20、OpenSSL、Python 3、FFmpeg CLI（libaom-av1、libx264、libx265）を PATH に置きます。

```bash
tools/setup-cloud.sh
dotnet build --no-restore -m:1
dotnet test --no-build -m:1
python3 tests/security.py
cmake -S src/Media -B artifacts/media
cmake --build artifacts/media
ctest --test-dir artifacts/media
(cd src/Rtc && go test ./... && go build . && go build -o relay testdata/relay.go)
(cd src/Web && npm run check && npx playwright install chromium && MEDIA_TEST=1 npx playwright test)
```

CHROMIUM に既存の Chromium パスも指定できます。tests/security.py では一時証明書を明示的に信頼し localhost:7443 で Kestrel を起動します。Playwright は仮想 HTTPS オリジンと模擬 API/WS を使います。RTC では実際の Pion と、試験中のみ動くローカル TURN/TCP を使います。外部 TURN は不要です。

### 開発版のネイティブ処理

Ubuntu 24.04 / Debian 13 で高速 X11 取得と VAAPI 表示をビルドする場合の追加パッケージです。導入は必要な環境だけで行います。

```bash
sudo apt install g++ pkg-config libavcodec-dev libavutil-dev libswscale-dev libx11-dev libxext-dev libxdamage-dev libxfixes-dev libva-dev libegl-dev libgles-dev
RG_REQUIRE_NATIVE=1 ./tools/Build-LinuxHost.sh --use-built-web
RG_REQUIRE_NATIVE=1 ./tools/Build-Desktop.sh
```

依存関係がない環境では `RG_REQUIRE_NATIVE` を外すと、追加モジュールを省いてビルドできます。Linux の共有ライブラリは FFmpeg のメジャーバージョンごとに異なります。Ubuntu 24.04 の CI は FFmpeg 6（libavcodec 60）用です。Debian 13 の FFmpeg 7（61）など、別バージョンを使う場合は同じ環境で対応モジュールをビルドします。展開先に直接作る場合は `./tools/Build-LinuxMedia.sh host /path/to/host` または `./tools/Build-LinuxMedia.sh desktop /path/to/client` です。対応版がなければ X11 は FFmpeg CLI、デスクトップは CUVID または CPU と SDL2 に戻ります。

### Windows 用 DLL のクロスビルド

Linux クロスビルドの例は以下です。FFmpeg 8.0 ソースを展開して ./configure --disable-everything --disable-x86asm で avconfig.h を生成し、Zig 0.14.1 と GNU nm を PATH に置きます。Windows 用共有 DLL の ABI を想定したリンクで、実 DLL のロードは別途検証します。

```bash
dotnet publish src/Host -r win-x64 --self-contained false -o artifacts/host -p:NuGetLockFilePath="$PWD/artifacts/win.lock.json"
(cd src/Rtc && GOOS=windows GOARCH=amd64 go build -trimpath -o ../../artifacts/host/rtc.exe .)
FFMPEG_INCLUDE=/path/to/ffmpeg-8.0 tools/cross-media.sh
FFMPEG_INCLUDE=/path/to/ffmpeg-8.0 tools/cross-video.sh
mkdir -p artifacts/host/wwwroot
cp -R src/Web/dist/. artifacts/host/wwwroot/
```

## 実ホストのブラウザ試験

ホストを別プロセスで起動してから、信頼済み証明書と接続先を確認した検証端末で次を実行します。テストは当該ホストの画面・音声を受信します。無害な試験画面で実施してください。

```powershell
./tools/Test-All.ps1 -LiveOrigin https://game.example.com:7443 -Mode WSS -Codec H264
```

マスク付きプロンプトで入力したパスワードは標準入力で一時的に渡します。RTC/WSS と AV1/H265/H264 を各々指定し、artifacts/live-*.json の描画 FPS、実受信バイトに基づく Mbps、プロファイルを確認します。WSS は音声復号出力も必要です。RTC の実音声再生と HID 操作は手動で確認します。この実機用スクリプトは Cloud では構文確認のみです。
