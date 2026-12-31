# 開発ガイド

- 既存 MIT ライセンスと日本語ドキュメントを維持する。仕様と実測を区別し、変更ごとに docs/Progress.md を更新する。
- .NET 10 ホストは対話セッションで非昇格実行。C++20 で DXGI、D3D11、AMF/NVENC を扱い、Go/Pion には符号化済みメディアだけを渡す。Web は固定 Node、Vite+、strict TypeScript、React 19 と Tailwind 4。通常経路で画素を CPU に読み戻さない。
- HTTPS の Origin・認証・所有者・単回券を全経路で検証する。秘密、映像、入力をログに残さない。再構成、切断、フォーカス喪失、期限切れで入力を解除する。入力パケットと IOCTL の仕様変更には golden vector を追加する。
- Linux は tools/setup-cloud.sh 後に dotnet test、src/Web で npm run check、src/Rtc で go test ./...、CMake/CTest、tests/security.py、Playwright。詳細は docs/EnvironmentSetup.md。Windows は tools/Build-All.ps1 と tools/Test-All.ps1。WDK・署名・インストール・実機確認は別工程。
- 課金、VM 作成、NSG、署名、ドライバー導入を無断で実行しない。Secure Boot、HVCI、UAC、DRM、ロックを迂回しない。合成素材、クロスビルド、skip で検収済みにしない。docs/TestMatrix.md の実機結果を残す。
