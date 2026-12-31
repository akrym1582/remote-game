# 汎用 HID とローカルブローカー

対象は Windows 11 22H2 以降 x64、KMDF 1.33、VHF、VS 2022 と Windows SDK/WDK 10.0.26100 系です。未署名・実機未検証です。実在他社の VID/PID は使わず、試験用に 0 のままです。製品配布前に識別子の割当を確認します。

1. 隔離した検証 PC で VS の WDK 拡張、MSBuild、Inf2Cat、SignTool、DevCon を導入します。x64 Developer PowerShell から ./tools/Build-Drivers.ps1 を実行します。Release/x64 系の出力を確認し、RemoteGame.inf と RemoteGame.sys だけを専用ステージに集め、必要なら Inf2Cat /driver:C:\Stage /os:10_X64 で CAT を作成します。対象 OS コードは使用中の Inf2Cat /? で確認します。
2. [Microsoft の署名要件](https://learn.microsoft.com/windows-hardware/drivers/install/driver-signing) と [Partner Center](https://learn.microsoft.com/windows-hardware/drivers/dashboard/) を確認し、組織登録、EV 証明書、対象 OS に応じた HLK/WHCP 等の提出条件を満たしてください。開発用署名と Microsoft 配布署名は別です。正式署名済みパッケージだけを本番候補とし、署名後の INF 編集は禁止です。テスト署名や Driver Verifier は専用の復元可能な環境に限定します。署名強制、Secure Boot、HVCI は無効化しません。
3. 管理者がパッケージ、作成対象、復元手段を確認し、./tools/Install-Drivers.ps1 -Package C:\Stage -WhatIf で確認後、同じコマンドから -WhatIf を外します。スクリプトは CAT と各ファイルを /kp で検証し、Root\RemoteGame を 1 台だけ登録します。再起動要求を確認します。
4. ネットワークホストは非昇格のまま使います。操作ユーザーの SID を whoami /user で確認します。ブローカーの実行ファイルと依存 DLL は管理者だけが変更できる専用ディレクトリに検証後コピーします。管理者がそこから Host.exe pad-broker <操作ユーザーのSID> を別プロセスで起動します。ホストは配信開始時に接続するため、ブローカー起動後に再接続してください。停止は Ctrl+C です。
5. デバイス ACL は SYSTEM と管理者のみ、ハンドルは排他です。ブローカーは指定 SID のローカル接続を受け、ネットワークログオンを拒否します。16 B レポートのみを METHOD_BUFFERED の書き込み専用 IOCTL 0x22A000 へ転送します。ドライバー、ブローカーとも ID と Hat を検査します。D0 離脱、ファイル終了、250 ms の無更新で中立化します。
6. joy.cpl で 4 軸、独立トリガー、8 方向 Hat とボタンを確認します。SDL3 の testcontroller で GUID、符号、軸順を記録します。Godot 4.5+ で tests/GodotInputProbe を開き F6 で probe.tscn を実行します。必要な場合は SDL の実 GUID から作ったマッピング文字列を REMOTE_GAME_MAPPING に渡し、再起動後に GUID と軸・ボタン表示を照合します。切断直後の中立復帰を測ります。
7. 戻す場合はホストとブローカーを終了します。pnputil /enum-drivers で元ファイル名と提供者を照合し、./tools/Uninstall-Drivers.ps1 -Inf oem42.inf の番号を該当する公開名に変更して実行します。再起動後にデバイスとパッケージが消えたことを確認します。旧版へ戻すには保管した署名済みパッケージを再導入します。
