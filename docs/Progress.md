# Phase 1〜4 の進捗

現在は開発版です。Windows 実機の検収条件は満たしていません。Azure の作成・起動・設定変更、証明書購入、ドライバー導入は行っていません。

|Phase|実装済み|ビルド・自動確認|実機検証済み|残作業・ブロッカー|
|---|---|---|---|---|
|1|DXGI ddagrab、カーソル、D3D11 NV12、FFmpeg AMF/NVENC、WASAPI/Opus、診断コマンド|Linux から x64 DLL と .NET ホストを発行。PE の 4 エクスポートと FFmpeg 依存を確認|なし|Windows GPU、出力デバイス、実 DLL でのロード、GPU 上限・プロファイル照会、ロック・画面変更の検証。IddCx 独自実装なし|
|2|HTTPS 認証、1 操作者、単回券、3 WS、Pion 子プロセス、React UI、WebCodecs、WebGL2 Worker、Canvas2D、AudioWorklet、各種入力|Linux Kestrel 認証、合成 AV1/H.264 表示、音声パケット、パッド、Esc 解除、保存と復元|Linux Chromium のみ合成試験|HEVC 対応端末、実音声、Windows/Android、実ネットワーク、セッション全体の E2E、GPU 障害時の復帰|
|3|KMDF/VHF、INF、専用パイプ、SendInput、Godot プローブ|C#、Fake レポートとタイムアウト。WDK はビルド未実施|なし|WDK、正式署名、VID/PID、導入・削除、SDL3 と実機の軸対応|
|4|方式別 codec 順序、固定設定、キーフレーム要求、再接続、帯域調整、統計、JSON|候補順、輻輳テスト、RTC 無映像時の WSS 開始、描画切替|Linux Chromium 合成試験のみ|実 UDP 遮断、30 分、端末比較、入力遅延、品質と P95 測定|

## ローカル結果

- .NET 10 の locked restore、build、xUnit 6 件、Kestrel の実 HTTPS 認証・拒否・競合・失効・試行制限に成功。テストランナーに一時ディレクトリに関する通知があります。
- Vite+ の check、TypeScript、4 件の単体試験、build 成功。Lucide の use client 指示をバンドル時に無視する警告があります。
- Playwright 6 件成功、HEVC 2 件 skip。Go テストとモジュール検証、CMake/CTest のレイアウト 1 件成功。NuGet と npm の監査で照会時の既知脆弱性は検出されませんでした。OS、ドライバー、Go、FFmpeg 全体の安全性を保証するものではありません。
- Windows 版は Linux クロスビルドの未署名成果物です。Host.exe、rtc.exe、RemoteMedia.dll、wwwroot を含みます。FFmpeg 8 shared と ASP.NET Core Runtime 10 x64 は別途必要です。ドライバーパッケージは含みません。

## 制限

- 画面番号は既定 GPU 上の出力です。絶対マウスは主画面を想定します。異なる縦横比、複数画面、HDR、アダプター間コピーの保証はありません。画面喪失時は接続を作り直します。仮想画面が必要なヘッドレス構成は未完です。
- GPU 能力は試行による判定です。設定は 720p/1080p、30/60 fps、2〜30 Mbps に限定しています。解像度・FPS の自動低下、OS 別のキーボード再割り当て、長時間ドリフト補正、直接の GPU コピー・処理時間計測は残っています。
- ホストと実際の端末を接続する試験、Windows/WDK ビルド、署名、実測手順は [検証表](TestMatrix.md) と [環境準備](EnvironmentSetup.md) を参照してください。

## GitHub Actions の確認

ホストとテストの両方で net10.0 を指定し、global.json から .NET SDK 10.0.404 を選択します。Windows Server 2022 と Ubuntu 24.04 の CI ログで .NET 10 による xUnit テスト全 6 件の成功を確認しました。Windows の改行差は .gitattributes で修正し、Web の検査も通過しました。Windows SDK による C++ 翻訳単位の検査と FFmpeg 実 DLL を使った Windows 実機試験は別工程です。

配布版の導入手順は [README](../README.md) と [別端末からの接続](RemoteAccess.md) にまとめました。v0.1.0-alpha.1 の ZIP 内容と照合済みです。Windows 実機での初回起動は未確認です。

## IIS 検証ブランチ

.NET 10 の IIS 用 YARP プロキシと、内部 HTTPS 専用のホスト起動モードを追加しました。[導入手順](IIS.md) を参照してください。Linux で dotnet build、xUnit 6 件、tests/security.py、tests/proxy.py に成功しました。別証明書の拒否、HTTP・Host・Origin・未認証接続の拒否、Cookie、3 本の WSS、ログアウトを検査しました。ログイン時タスクと GPU 実機の配信は未検証です。

### Azure App Service 検証版

.NET 10 の独立サイト、Entra ID の本人制限、プライベート IP 宛て HTTPS 転送、証明書固定、マネージド ID による単一 VM の状態照会・起動・割り当て解除を追加。[導入手順](AppService.md)。ローカルで模擬認証・模擬 Azure API、Chromium 管理画面、実プロキシと Host の HTTPS/WSS を試験。実 Azure の認証、ネットワーク、VM 操作、Windows 証明書作成と実ゲームは未検証。

仮想回線で直接 WSS と App Service 用 ZIP を比較。[計測条件](Benchmark.md) と [結果](results/appservice-wss.txt) を記録。

### ブラウザーの低遅延化

WSS 即時描画、対応ブラウザーへの RTC 映像バッファー短縮要求、タッチボタンの押下・解放時送信を追加。「安定性優先」で映像の従来動作を選択可能。短押しと解除を自動試験し、[合成映像で描画待ちを比較](Benchmark.md)。実機の入力から表示までと回線劣化時の体感は未測定。

### アーキテクチャ図

直接接続・IIS・App Service の構成と、WSS・WebRTC の経路を [アーキテクチャ](Architecture.md) に記載。配信ホストの Windows 要件と Linux で利用できる範囲を明記。

### Linux X11 ホスト（検証ブランチ）

専用 X11 セッションのキャプチャ、libx264 による H.264、PulseAudio 出力モニターの Opus、XTEST のキーボードとマウスを既存の認証付き WSS に接続。分離した Xvfb と PulseAudio で画面の復号、トーンの復号、入力イベントとタイムアウト解放を確認。実ゲーム、GPU 性能、Wayland は未検証。[手順](LinuxHost.md)

Linux 専用タグで、X11 の統合試験と配布ビルドに成功した成果物を GitHub のプレリリースへ公開する CI を追加。[公開手順](LinuxHost.md#メンテナー向けの公開手順)

### Linux の Wayland・WebRTC・仮想パッド

RemoteDesktop ポータル経由の画面共有・入力、Pion の同梱と RTC / WSS の切り替え、任意の libevdev 仮想パッドを追加。Xvfb とローカル TURN で Chromium の映像再生と音声トラック受信を確認。パッドの値とニュートラル復帰を単体試験。Wayland の実デスクトップと /dev/uinput の実デバイスは未検証。

Wayland 用の GStreamer パイプラインは合成映像で H.264 エンコードと復号に成功。Linux 配布アーカイブを一時フォルダーで展開し、Xvfb 上の WSS 映像・音声・入力と、ローカル TURN を使う WebRTC 映像・音声トラックを確認。デバイス切断時の仮想パッド破棄とポータル終了処理を調整し、構成図に追加。

### ホストの送信処理と再接続

Linux の映像と両 OS の Opus 送信用バッファーを再利用し、Windows の映像取得後のコピーを 1 回削減。配信ごとに再接続期限を管理し、制御応答の監視と段階的な再試行を追加。分離した Xvfb・PulseAudio と Chromium で、TURN 経由の RTC 制御切断を 2 回（初回は再接続時に HTTP 503 を 1 回挿入）、WSS 制御応答の停止、ブラウザーのオフライン復帰、手動切断を確認。実回線の遅延や GPU 使用率は未測定。

## .NET 10 デスクトップクライアント

SDL2 と FFmpeg を使う WSS/H.264、Opus、キーボードとマウスの試験版を追加。Linux Xvfb 上でホスト 7aff399 に接続し、Chromium と各 50 件ずつ 720p の入力から描画までを比較した。[手順・実測値・CSV](Desktop.md)。デスクトップ版は 30 fps で中央値 35.4 ms、60 fps で 31.7 ms。60 fps で応答のばらつきと初回試験中のタイムアウトがあり、原因調査が必要。音声の実出力、Windows、実ネットワーク、ゲームでの検証は未実施。verify で ZIP 用成果物を発行し Linux host CI に短い往復試験を追加。

## デスクトップ版の描画最適化

入力処理を優先し、次の映像を先読み。遅延時は参照フレームを維持して最新画像のみ描画。Xvfb 各 50 件の 60 fps 中央値は旧版 22.3 ms、最適化版 18.9 ms。旧版でも前回の大幅な遅延は再現せず、長時間の検証は未実施。[測定詳細](Desktop.md)

## デスクトップ版の配布

タグ v0.1.0-desktop.1 から GitHub Actions でテスト、ZIP 作成、SHA-256 検証とプレリリース公開を実行。導入手順を Release 配布向けに更新。

## ブラウザー版の低遅延描画

WSS の低遅延・自動設定では Canvas2D で非同期描画を要求。マウス移動は WSS・RTC とも低遅延モードで最初のイベントを即送信し、連続入力をまとめる。仮想 Chromium で 720p60 のキー入力から表示までの中央値は 121.3 ms から 40.9 ms。[測定条件・全結果](Benchmark.md)。Web 単体テスト 6 件と Playwright 6 件成功、H.265 は 2 件スキップ。実機未検証。

## デスクトップの WebRTC と NVDEC

Pion の受信子プロセス、H.264 再構成、Opus、受信完了通知、NVDEC と CPU への初期化時フォールバックを追加。Linux Xvfb の CPU 復号で 720p60 の中央値は旧版 WSS 30.7 ms、新版 WSS 20.8 ms、WebRTC 21.3 ms。[試験条件](Desktop.md)。GPU 実機、Windows 実行、WAN での検証は未実施。

## ホスト・端末のデータ転送と復号の最適化

送受信と復号のバッファーを再利用し、ブラウザ側の混雑時の復帰とパッド再送を調整。[Xvfb での新旧比較と再現手順](Benchmark.md)。720p60 WSS の P95 はブラウザで 398.5 → 143.7 ms、デスクトップで 154.6 → 76.4 ms。旧版の測定にもばらつきがあり実機での改善幅は未確認。

.NET 20 件、Web 単体 7 件、Playwright 6 件、認証試験、Go、C++ レイアウト、Linux X11 配信・入力解除、ブラウザの再接続、デスクトップの WebRTC 映像・仮想音声を確認。Playwright の H.265 2 件はスキップ。Windows 実行、GPU 実機と実際の Wayland セッションは未検証。

## PR #9 の配布

Web・Linux ホストは v0.1.0-linux.3、デスクトップ版は v0.1.0-desktop.3 を使用します。[遅延比較](Benchmark.md) の旧版は引き続き .2 です。

## Worker 描画とゲームパッド

- [操作手順と仮想環境での比較](Controllers.md)。WSS の Worker 描画を選択式で追加。既定の Canvas2D を維持。仮想画面のキー入力から画素変化までの中央値は 43.39 → 38.40 ms。模擬パッドから送信関数までは 11.25 → 3.40 ms。
- 物理パッドのポーリング、SDL2 / XInput、Windows での ViGEmBus 自動選択と HID フォールバック、振動通知、切断時の解除を追加。SDL2 仮想パッドと変換ベクトルを自動検証。Windows 実機、仮想 Xbox の認識、振動は未検収。ドライバー導入なし。

## 配信の待ち時間と描画方式の見直し

- PR #10 の `24fb922` を基点に、低遅延 WSS に映像を受信・復号・描画する Worker Canvas2D を追加。通常 Canvas2D、WebGL2、試験的 WebGPU と負荷に応じた切り替えを選択可能にしました。[設定と統計](Realtime.md) ・ [構成図](Architecture.md)。
- ホストの送信中の先読みを 1 枚に制限し、古い参照を破棄したときの再開処理、処理別 P50 / P95 / P99、画面の変化を検知する X11 取得、Windows の GPU 処理、Wayland の帯域変更、10 ms Opus、WebRTC のタイムスタンプと受信バッファーを調整。画質の自動設定に段階的な解像度変更を追加しました。
- デスクトップに D3D11VA / VAAPI 直接表示と CPU への復帰、WSS の AV1 / HEVC、描画と独立した XInput 読み取り、制御送信、帯域調整と統計を追加しました。両端末で 90 / 120 fps を選択できます。
- Linux の仮想画面で H.264 の実寸変更、10 / 20 ms の Opus 復号、入力解除、通信復旧、Worker 異常後の新規接続を確認。Wayland は合成映像、Windows は FFmpeg 8 向け DLL のクロスビルドまでです。実機と GPU 性能は未検証です。[初回の測定記録](Benchmark.md) と新旧比較の CI を追加しました。
- 映像券のテストは、Playwright のページ内模擬ソケットでの RTC → WSS 切り替えと、実ホストの Worker での WSS 起動に分けました。前者では映像券の送信が 1 回、後者では初回の配信開始が 1 回であることを確認します。
- 新旧比較 CI で出力の読み取りに失敗したため、描画比較と共通の CSV 検証を追加しました。起動時の案内を分け、測定件数、クライアント、連番、正の有限な時間を検査します。描画比較は 2 方式、3 方式でも順番をそろえて実行できます。
- 低遅延 WSS の「自動」を WebGL2 優先に変更しました。メインで復号して 1 枚ずつ描画用 Worker に渡し、WebGL2 が使えない場合は Canvas2D に戻ります。手動選択と WebRTC は維持します。仮想 GPU の動きのある画面では WebGL2 が 100 ms を超えた件数と P95 で最小、描画頻度では両 Canvas2D が上でした。
- [方式別の遅延早見表](Latency.md) を追加しました。Windows / Linux ホスト、Web、デスクトップに早見表、測定手順と参照データを同梱します。描画比較では、入力計測後の別区間で Xvfb 上の移動模様が見た目に変わる間隔も記録できるようにしました。
- CI の Chrome は WebGL 無効化フラグを付けても描画用 Worker で WebGL2 を使用したため、テスト時だけ描画用 Worker の WebGL2 初期化を失敗させる方式に変更しました。通常起動と Canvas2D に戻った起動の両方で、実ホストへの入力と画面変化を検査します。
- Linux ホストの CI で、WebGL2 の既定起動と初期化失敗後の Canvas2D で実際に画面変化を確認しました。入力検出のタイムアウト時にも通常と同じ統計を要求し、測定自体は失敗のままにします。可視更新間隔の集計と Playwright による SwiftShader の自動許可を外すテスト設定を追加しました。
- 比較元で動く画面の配信中に Worker から通常の Canvas2D に切り替わる例があったため、描画方式を固定する試験と、設定を選んで自動切り替えを含めて調べる試験を分けました。後者は診断 CSV に切り替え結果を残します。
- [新旧比較の全 4,800 件](results/realtime.csv) と [起動別統計](results/realtime-stages.csv) を追加。動く画面でデスクトップ WSS の中央値は 29.78 → 23.62 ms、WebRTC は 24.35 → 21.55 ms でした。ブラウザは設定・場面で結果が異なり、途中版の「自動」では悪化も確認しました。未応答や切り替えによる再測定は [測定手順](Benchmark.md) に記録しました。
- [WebGL2 の予備試験](results/realtime-webgl-trial.csv) では描画中の最新フレーム保持とテクスチャ再利用などを合わせた試作で、動く画面の P95 が 94.71 → 150.12 ms になったため、試作の採用を見送りました。
- [WebGL2 既定化後の 800 件](results/realtime-default.csv) を掲載しました。仮想環境の「自動」で、動く画面の旧版 Canvas2D → 開発版 WebGL2 は中央値 39.00 → 81.22 ms、P95 107.34 → 147.91 ms、P99 280.79 → 211.75 ms でした。Playwright の SwiftShader 許可を外すと Canvas2D で再生しました。
- 同じ開発版で 3 方式を 6 通りの順で測り、[入力遅延 900 件](results/realtime-chromium.csv) と [可視更新間隔 6,870 件](results/realtime-intervals.csv) を集計しました。動く画面で入力遅延の中央値は Worker Canvas2D 36.15 ms、通常 Canvas2D 37.24 ms、WebGL2 Worker 74.22 ms。仮想画面の更新は順に毎秒 54.1 回、57.0 回、32.6 回でした。
- 回帰試験は .NET 34 件、Web 単体 13 件、Playwright 6 件と安定性優先 2 件が成功し、Chromium の HEVC 受信非対応で 2 件をスキップしました。Go、CTest、Kestrel と IIS 用プロキシ、X11 のネイティブ取得と FFmpeg への切り替え、Wayland の合成映像、音声と入力の解除、再接続、解像度変更も確認しました。

## 低遅延 WSS の既定を Worker Canvas2D に変更

「自動」で映像の受信・復号・描画を Worker に移した。手動設定、安定性優先、WebRTC は維持。仮想環境の Chromium で Worker 受信と Worker Canvas2D 描画を確認。Web のチェック成功、Playwright は 6 件成功、HEVC 非対応で 2 件スキップ。実 GPU は未検証。

## linux.4 / desktop.4

配布リンクと低遅延設定の対応バージョンを更新。Windows ホストは alpha.2 のまま。

## Windows alpha.3

vX.Y.Z-alpha.N タグで Windows x64 ホストをビルドし、テストと DLL 読み込みを確認後、未署名 ZIP と SHA256SUMS.txt を GitHub Release に公開する CI を追加。GPU 実機、署名、ドライバー導入は対象外。

## Windows alpha.4

音声端末のない CI で alpha.3 の環境情報収集が停止したため未公開。CIM で端末を列挙し、0 件も許容する。配信の実音声試験は別途必要。

## 通信障害時の復帰と入力待ちの短縮

- 開発ブランチでホストの送信待ち計測、過負荷時の取得抑制、入力直後の取得時刻調整、RTC の遅着対策とキーフレーム再要求、Web とデスクトップの入力周期、復号待ちと音声上限を更新。Windows の直接取得、1 フレーム VBV、ティアリング許可は明示指定時のみ。
- [仮想環境の測定](Latency.md#udp-loss) は WebRTC 計 1,200 件、WSS 計 400 件。ロス時のデスクトップの P95 は 354.74 → 116.35 ms。遅延のみのブラウザ WebRTC など悪化した条件も記録。比較用の UDP アダプターは試験専用。
- .NET 34 件、Web 13 件、Go、CTest、Kestrel のセキュリティ確認が成功。Playwright は 6 件成功、HEVC 2 件スキップ。Windows ホストとデスクトップの DLL はクロスビルドのみ。実機・実回線は未検証。

## alpha.5 / linux.5 / desktop.5

Windows・Linux ホスト、ブラウザ、デスクトップの配布先と設定ガイドを更新。Web ZIP は Linux ホストと同じリリースに掲載。

## Go と .NET の構成図

アーキテクチャに WebRTC の送受信プロセス、標準入出力、WSS、ゲームパッドの経路を追加。

## ブラウザの通信経路の自動選択

ICE 経路が確立できない場合は同じコーデックの WSS を優先。自動・再接続オンでは ICE 切断が続いた場合も WSS に切り替える。統計は映像に使われている ICE ペアを表示。

## alpha.6 / linux.6

通信経路の自動選択を含む Web ZIP と同梱ホストの配布先を更新。

## デスクトップの通信方式を自動選択

Windows / Linux 共通の H.264 起動で ICE による直接接続と TURN を試し、WebRTC を使えない場合はログインを保って一度 WSS に切り替える。経路を端末と統計に表示し、`--rtc` と `--wss` で固定できる。

Linux 仮想画面で直結、ローカル TURN、ICE 経路なしでの WSS 切り替え、受信プロセス停止後の WSS 復帰、WSS 固定を確認。それぞれ選択先で入力の画面反映を検証した。.NET 34 件と Go のテストに成功し、Windows x64 の受信プロセスをクロスビルドした。Windows 実機の通信は未確認。

## desktop.6 の OS 別ポータブル配布

Windows x64 は .NET 10・SDL2・FFmpeg の復号用 DLL、Linux x64 は .NET 10 を同梱。両 OS の CI で展開したアーカイブを直接起動し、合成 H.264 の CPU 復号と SDL2 描画を確認してから公開する構成に更新。

## Windows ホストに FFmpeg を同梱

alpha.7 のホスト ZIP に FFmpeg 8 の配信用 DLL、ライセンス、ビルド情報を含める。FFmpeg ソースは同じ Release に掲載。CI は SDK を PATH から外した状態で展開済み Host.exe の ddagrab、H.264 AMF / NVENC の登録を検査。Linux は OS の FFmpeg を使用。

## App Service 経由の設定ガイド

プロキシと Windows ホストの入手先、VNet 統合、Entra 認証、FFmpeg 同梱ホストの起動、初回の WSS 接続、WebRTC の経路、トラブル時の確認手順を更新。

## Windows ゲームパッドのバックエンド境界を整理

名前と振動対応を IGamepadBackend 経由で取得し、配信処理による ViGEm 型の判定をなくした。選択順と既存設定は維持。HIDMaestro の Xbox 360 プロファイルと、管理者権限・ドライバー導入を伴う場合のローカルブローカー構成を調査して記録した。

## HIDMaestro の入力対応

Windows ホストの RemoteGameXbox=hidmaestro と専用の MaestroBroker を追加。SDK v2.4.5 のハッシュを固定し、通常のホストからはドライバー操作を行わない。Linux 上で .NET テスト 35 件、公式 DLL での publish と --self-test が成功。パイプの途中停止・復帰・切断はメモリ上で検証。Windows でのドライバー導入、ACL、XInput の実機検証は未実施。振動転送は未対応。

## Windows のパッド自動選択

未設定・空文字・auto では ViGEmBus、起動済みの HIDMaestro、従来 HID の順で接続を試す。ブローカーの自動起動やドライバーの自動導入は行わない。固定設定は維持。

## MaestroBroker の同梱と起動

Windows ZIP に SDK、ライセンス、ブローカーを同梱するようビルドと CI を更新。ホスト起動時に必要性を判定し、ローカル確認と UAC 承認後に起動する。ホスト終了時に自動起動したブローカーも終了する。Linux 上でホストテスト 44 件、win-x64 向けブローカーのクロスビルドと DLL の変換テストが成功。Windows の ZIP 組み立て、UAC、ドライバーと XInput の実機検証は未実施。

IIS 経由の運用手順に、アプリプール、通常権限の Host、管理者権限の MaestroBroker の役割と UAC 承認手順を追記。
