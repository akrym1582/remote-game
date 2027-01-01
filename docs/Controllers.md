# ゲームパッドと低遅延描画を試す

クライアントは desktop.5 または linux.5 同梱の Web を使います。Windows ホストは alpha.4 から ViGEmBus を自動選択します。

## 操作する PC

1. コントローラーを接続し、使うアプリを選びます。最初の1台が対象です。
   - ブラウザでは「物理ゲームパッド」をオンにして接続します。ゲーム画面で「入力を開始」を押し、パッドのボタンを押して認識させます。HTTPS と Gamepad API が必要です。
   - デスクトップ版では起動コマンドの末尾に Windows 用の `--xinput` または Windows / Linux 共通の `--pad`（SDL2）を1つ付けます。例は `dotnet RemoteGame.Desktop.dll https://game.example.com:7443 --xinput --60fps` です。映像が出たらクリックして操作を開始します。
2. Esc または別ウィンドウへの切り替えで操作を解除します。パッドを抜いた時にもボタンとスティックを解除します。ホストはパッドの更新が途絶えた時、他の入力が続いていてもパッドを中立に戻します。

## ゲームを動かす PC

- Linux は [LinuxHost.md](LinuxHost.md) の uinput 設定を使います。
- Windows x64 は接続開始時に ViGEmBus を自動判定します。利用できれば仮想 Xbox 360 を1台作成します。未導入、バージョン不一致、空きスロット不足などで初期化できなければ従来の仮想 HID と pad-broker を試します。両方利用できなくてもマウスとキーボードは使えます。

### Windows x64 の仮想 Xbox 360

[ViGEmBus](https://github.com/nefarius/ViGEmBus) は開発終了済みです。対応する署名済みバスを既に利用している場合に使えます。ホストには .NET クライアントライブラリが含まれます。ドライバーの同梱や自動導入は行いません。

1. ホストを通常どおり起動します。追加の DLL や設定は不要です。
2. 接続後、ブラウザの統計で `padBackend`、またはデスクトップ版でパッド指定時の端末表示を確認します。`Xbox 360` は仮想 Xbox、`HID` は従来方式、`none` はどちらも利用できない状態です。ホストの `joy.cpl` でボタン、軸、解除を確認できます。
3. 必要な場合のみ、PowerShell で以下を設定して同じウィンドウからホストを再起動します。接続中に方式を切り替えることはありません。

|コマンド|動作|
|---|---|
|`$env:RemoteGameXbox = "auto"` または未設定|自動選択（既定）|
|`$env:RemoteGameXbox = "0"`|従来の HID に固定|
|`$env:RemoteGameXbox = "1"`|仮想 Xbox に固定。初期化に失敗すると接続を開始できません|

振動はこの仮想 Xbox 経路でのみ、ゲームから操作側の対応機器へ返します。ブラウザは dual-rumble 対応が必要です。振動の更新は最短20 ms間隔で、クライアントは更新が止まると約300 msで停止します。Windows の実機動作と振動は未検証です。

## ブラウザの描画

開発版の「WSS 描画」は「自動」で Worker Canvas2D を使います。手動で WebGL2 を選んだ場合、統計で `renderer` が `WebGL2 Worker`、`videoReceive` が `Main` なら、メインスレッドで受信・復号し、描画を専用 Worker に任せています。WebGL2 が使えなければ Canvas2D に戻ります。受信から Worker に任せるには接続前に「自動」か「Worker」を選びます。WebRTC の描画には影響しません。[新しい設定と統計](Realtime.md) も参照してください。

## 仮想環境での比較（PR #10 時点）

Linux の Xvfb、Chromium、各方式50回。順番は旧・新・新・旧で各回の冒頭4件を除いた25件を集計しました。p95 は昇順の48件目です。

|測定範囲|変更前の中央値 → 変更後|p95|最大値|
|---|---:|---:|---:|
|[キー入力から画素変化](results/worker.csv)、Canvas2D → Worker|43.39 → 38.40 ms|285.98 → 150.50 ms|607.66 → 289.27 ms|
|[模擬パッドの状態変化から送信関数まで](results/pad-latency.csv)、描画同期 → 5 ms周期|11.25 → 3.40 ms|16.50 → 6.70 ms|18.00 → 10.90 ms|

映像は同一マシン内の WSS、720p・60 fps 設定、H.264、4 Mbps、音声なし。描画変更を単独で比較した開発中の測定で、仮想環境の負荷によるばらつきがあります。パッドは JavaScript で Gamepad API の値を模擬し、a948aa6 と比較しました。機器の読み取り、通信、ゲーム処理、表示は含みません。2行の改善幅は合算できません。

再測定はリポジトリのルートで、Linux ホストのビルドと Web 依存関係を用意し、RG_TEST_HOST に展開した Host.dll の絶対パスを指定します。パッド比較には a948aa6 の履歴が必要です。

```sh
for mode in Canvas2D Worker Worker Canvas2D; do
  WEB_ONLY=1 FPS=60 SAMPLES=25 RENDERER=$mode python3 tests/desktop_latency.py
done
xvfb-run -a node tests/pad_latency.cjs
RG_TEST_SDL=1 dotnet test --filter VirtualSdlPressAndUnplug
```

SDL テストは物理パッドのない隔離環境で実行します。

開発版の低遅延設定では、パッドの確認周期を 5 ms から 4 ms に短縮しました。Chromium の[模擬入力](results/pad-4ms.csv)各 50 件で、状態変化から送信関数までの中央値は 3.10 → 2.80 ms、P95 は 5.10 → 4.00 ms でした。物理デバイスの遅延や画面表示は含みません。マウス移動はブラウザで最短 4 ms、デスクトップで 3 ms 間隔にまとめます。ホストの毎秒 500 件の制限に余裕を持たせるため、パッド併用時はどちらも 6 ms に広げます。
