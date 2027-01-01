# 困ったとき

[配布版の初回起動](../README.md) ・ [別の端末から接続](RemoteAccess.md)

## 最初の接続でつまずいたら

- **Host.exe が見つからない**　ZIP を「すべて展開」し、エクスプローラーで Host.exe のあるフォルダーを開きます。アドレスバーに powershell と入力して Enter を押すと、そこでコマンドを実行できます。
- **dotnet が見つからない**　.NET 10 SDK の Windows x64 版をインストールして PowerShell を開き直し、`dotnet --list-sdks` に 10.0 で始まる行があるか確認します。
- **localhost で証明書の警告が出る**　ホストで `dotnet dev-certs https --check --trust` を実行します。信頼済みの証明書がなければ README の証明書作成をやり直し、ブラウザとホストを再起動します。
- **接続画面は出るが映像が出ない**　ホストを停止し、展開先の PowerShell で `.\Host.exe check-ffmpeg` を実行します。エラーが出る場合は FFmpeg DLL と `Host.exe` が同じ展開先にあることを確認します。成功したら GPU ドライバー、対話セッション、画面のロック状態を確認します。

## 詳しい切り分け

|症状|確認手順|
|---|---|
|起動直後に終了|対話ユーザーで password を設定し、ASP.NET Core Runtime 10 x64 と TLS の秘密鍵 ACL、ポート競合、実行ディレクトリを確認|
|認証拒否|URL、DNS、証明書 SAN、有効期限、Origin とポートを確認。429 は 1 分、409 は旧端末で切断または予約失効を待つ|
|RTC で表示されない|統計の candidates、remote、ice、route を確認。TURN、UDP、NAT、受信コーデックを確認し WSS 固定で比較|
|画面・GPU エラー|正規の方法でロックを解除し、RDP 画面の消失、画面番号、同一 GPU、FFmpeg shared とドライバーの一致を確認。低帯域・H.264 で再試験|
|映像は出るが音がない|既定のステレオ出力を有効化し、アプリ音量、ブラウザの再生許可、AudioDecoder/AudioWorklet、音声受信を確認。音量スライダー操作後に再接続|
|入力不可|操作ボタン、フォーカス、UIPI、パッドのブローカー SID と署名状態、joy.cpl、SDL3 マッピングを確認。予期しない操作時は即座に切断|
|画面が遅れる|統計を保存し、送信待ち、復号キュー、描画 FPS を比較。720p30 と小さい上限を試す。WSS の TCP 再送はブラウザで測定不可|
