# WindowSlu 開発申し送り

## 2026-12-13 Phase 3：常駐ツールとしての完成度（実装・ローカル検証完了）

本人依頼: Phase 2 の報告後に「Phase 3 に進む」。[開発計画](docs/DEVELOPMENT_PLAN.md) Phase 3 の3項目を実装し、作業ブランチ `worktree/brave-goldberg-vm18eo` に commit/push した（master への push、PR、タグは作っていない）。

| 対象 | 状態 | 確認方法 |
|---|---|---|
| 閉じる動作と起動設定（3-1, F） | Settings に「Tray and startup」節を追加した。「Close button (×) hides WindowSlu to the tray」（既定オフ。オン時は×でトレイへ格納し、初回だけバルーンで終了方法を案内）、「Start hidden in the tray」、「Start with Windows (this user)」（`HKCU\...\CurrentVersion\Run` の値 `WindowSlu` に、今動いている exe を引用符付きで登録・削除）がある。チェックはレジストリの実際の状態を表示し、別の場所の exe が登録されていれば「別のコピー」と表示する。トレイ Exit と Windows のサインアウト時は格納せず終了する。トレイアイコンが作れなかったときは、×は通常どおり閉じる | 単体テスト（登録・解除・別コピー・書込拒否・パス解析・格納判定の真理値表）とUIテスト（チェック操作→メモリ上の登録値、拒否時にチェックが実状態のまま、トレイ設定の即時保存と再読込、トレイなしでは×で閉じる） |
| クリックスルーの緊急解除（3-2, G） | トレイメニューに「Release all click-through」「Reset all to 100%」を追加し、トレイアイコンを起動中は常に表示にした。既定ホットキー `ReleaseAllClickThrough`（Ctrl+Alt+Shift+Esc、この端末で登録可能を確認）を追加した。解除は一覧にある窓だけを対象にし、結果は通知・履歴に残す（ウィンドウ非表示時はバルーンでも表示）。`WindowService.SetClickThrough` は切替ではなく指定状態にし、実際の状態を返す | 専用HWNDで、管理下の2窓だけ解除され一覧外の窓は残ること、解除できない窓は失敗としてタイトル付きで記録されること、2回目は「対象なし」と出ることを検証 |
| イベント駆動の一覧更新（3-3, H） | `WindowEventWatcher` を追加した。作成・破棄・表示・非表示・タイトル変更・前面切替の WinEvent を受け、子要素や一覧にない窓の破棄は無視し、連続イベントは300ms後に1回、最短1秒間隔でまとめて更新する。フックが有効なときポーリングは8秒（フォールバック）、無効・失敗時は従来の2秒。更新中に来た要求は捨てず、終了後にもう1回更新する | 単体テスト（フィルタ、6イベント→1回、最短間隔）と、テストプロセス内に限定した実フックで窓作成→更新を確認。UIテストで更新中の要求が1回分追加されること（その行を外す変異で失敗を確認） |

- 既定ホットキーの追加に伴う判断: 既存プロファイルには緊急解除の行をメモリ上で末尾に足すだけにし、読込時の設定ファイル書き換えをやめた（以前は不足行があると読込時に保存していた）。保存済みの割当てはバイト単位で不変のまま。`HotkeyAction` の新値は末尾に追加し、保存済みの番号の意味を変えていない。
- テスト: `dotnet test WindowSlu.Tests/WindowSlu.Tests.csproj -c Debug` で **86件成功**（Phase 2 時点の75件と新規11件）。既定ホットキーが6行になったため、既存テストの件数・並びの期待値を更新した。結果は `D:\AI-Runs\WindowSlu\phase3-20261213\tests-final.trx`。
- 描画: `D:\AI-Runs\WindowSlu\phase3-20261213\screens\` の `*-Settings-tray-*.png`（525×700・800×700 × Dark/Light）を目視した。既存タブの画像も同じフォルダに再出力している。
- 判断した点（計画に明記なし）: ×でトレイへ格納は既定オフ（従来の動作を変えない）。緊急解除のキーは計画の例どおり Esc 系にした。フォールバック間隔は計画の5〜10秒から8秒。
- 未確認: 通常起動での実操作（トレイの表示とメニュー、×でトレイへ格納と復帰、最小化起動、実レジストリへの登録とサインイン後の自動起動、実ホットキーでの緊急解除、他アプリの窓の開閉に対する一覧の追従と負荷）。テストは隔離ホストのため、レジストリ・トレイ・システム全体のフックを使っていない。Phase 1〜2 の未確認（元の端末でのホットキー登録、作業ブランチのCI、DPI混在、実操作の使い心地）は変わらない。

## 2026-12-13 Phase 2：画面構成の洗練（実装・ローカル検証完了）

本人依頼: Phase 1 の報告後に「Phase 2 に進む」。[開発計画](docs/DEVELOPMENT_PLAN.md) Phase 2 の5項目を実装し、作業ブランチ `worktree/brave-goldberg-vm18eo` に commit/push した（master への push、PR、タグは作っていない）。着手前にチャットでラフ（525幅は下部、800幅は右側にインスペクタ）を示した。

| 対象 | 状態 | 確認方法 |
|---|---|---|
| ウィンドウ行の1行化とインスペクタ（2-1, B） | 行は「アイコン／タイトル／短い透明度スライダーと%／📌／👻／🔗」の1行にした。Opacity/Width/Height の数値入力は選択中の1件だけをインスペクタに表示する。インスペクタは本体幅760px以上で右（幅370px）、それ未満で下（既定180px、境目のドラッグで変更可）に置く。分割配置ボタンもインスペクタへ移した。選択を切り替えると、前の対象に入力途中だった値は破棄する（`IntegerEditor` の DataContext 変更時） | UIテストで、行に数値入力が無いこと、行スライダーはその窓だけを変えること、入力途中の値が次の窓へ適用されないこと（ガードを外すと失敗する変異で確認）、525/800での配置、800幅で編集欄が折り返さないことを検証 |
| 上段を検索専用に（2-2） | 結果一覧は検索中だけ表示し、最大4行程度にした。Enter／ダブルクリックでツリーの該当行を選択してフォーカス、↓で結果へ、Escapeで消去。結果一覧は固定の `ListCollectionView` にし、2秒ごとの更新で選択とインスペクタの対象が消えないようにした | UIテストで Enter・↓・Escape・更新後の選択保持・0件表示を検証 |
| グループ見出しの整理（2-3） | 見出しは名前・件数・実際の透明度（`OpacityBadge`、例 90–100%）・🔗・▣ のみ。透明度・サイズ・Reset 100% はグループ選択時のインスペクタへ移した | UIテストで見出しに入力欄が無いこと、バッジが行スライダーの変更に追従することを検証 |
| 操作結果の通知と履歴（2-4） | 下端に通知（成功4秒、失敗・Undo可能は10秒、×で閉じる）。失敗は赤の線と Details、プリセット・レイアウト削除は Undo（1回だけ）。History で直近30件（失敗は赤、内訳付き）。同じ対象の連続報告（2秒以内、内訳なし）は1件にまとめる。選択時の案内文は記録しない | 単体テスト8件（まとめ・失敗判定・Undo1回・30件上限）とUIテスト（Details→履歴、Undo→復元、案内文が記録されないこと） |
| 空状態の案内（2-5） | 未選択時のインスペクタに主要操作の案内を表示 | UIテストと描画で確認 |

- テスト: `dotnet test WindowSlu.Tests/WindowSlu.Tests.csproj -c Debug` で **75件成功**（Phase 1 時点の67件と、新規の単体8件）。インスペクタ等のUI検証は既存のUIテスト（`UiAndNativeTests` から呼ぶ `InspectorUiScenarios`）の中で行う。配置変更に合わせ、既存シナリオの「行の中の数値入力」「上段一覧の常時表示」を前提にした箇所をインスペクタ・検索中表示へ書き換えた。結果は `D:\AI-Runs\WindowSlu\phase2-20261213\tests-final.trx`。
- 描画: `D:\AI-Runs\WindowSlu\phase2-20261213\screens\` に 525×700・800×700 × Dark/Light の Inspector（未選択／ウィンドウ／グループ）、検索結果と失敗通知、履歴パネル、既存のタブ画像を出力し、目視した。初回描画で見つけた「525幅でツリーが約3行しか見えない」「右側インスペクタで編集欄が折り返す」を直した。キャプチャの VisualBrush が描画範囲に合わせて縮小する問題は、撮影側の範囲指定で直した（画面の配置は正しい）。
- 判断した点（計画に明記なし）: 分割配置ボタンをインスペクタへ移した。右配置の閾値は本体幅760px。行スライダーの最小値は数値入力と同じ0%。
- 未確認: 通常起動での実操作（行スライダーのドラッグ感、通知の表示時間、境目のドラッグ）と本人の使い心地。800幅ではグループ名欄のボタンが2行に折り返す（機能に影響なし）。Phase 1 から続く未確認（元の端末でのホットキー登録、作業ブランチのCI、DPI混在）は変わらない。

## 2026-12-13 Phase 1：信頼性・UX基礎修正（実装・ローカル検証完了）

本人依頼: [開発計画](docs/DEVELOPMENT_PLAN.md) Phase 1 の5項目（ツリー選択の可視化、テーマ1本化、ホットキー状態表示と既定変更、グループサイズの実値化、英語統一と例外ダイアログ）。作業ブランチ `worktree/brave-goldberg-vm18eo` に commit/push する。master への push、PR、タグは作らない。

| 対象 | 状態 | 確認方法 |
|---|---|---|
| ツリーの選択（A） | 選択行とグループ見出しに `SelectedItemBackground` と左の `SelectedItemAccent` を付けた。上段一覧とタブ見出しも同じ配色にした | UIテストで Dark/Light の背景・境界色、本文と補助文字のコントラスト4.5以上を検証。描画画像で目視 |
| テーマ（D） | `ThemeService` に1本化（`App.ChangeTheme` は削除）。保存値は System/Light/Dark、旧値 "Dark"/"Light" はそのまま読む。OSの変更に追従するのは System のときだけ。新規プロファイルの既定は System。Settings はラジオボタン、タイトルバーは Light/Dark を明示的に切り替え、変更時に保存する | 単体テスト（解釈・追従・切替・読取失敗）とUIテスト（旧"Light"読込→System→OS変更→トグル→保存値） |
| ホットキー（E） | Settings の各行に Registered / Conflict / Failed / Invalid / Disabled / Off / Not applied と理由を表示。既定を Ctrl+Alt+Shift+Up/Down/T/C/A に変更。保存済みの割当ては読み込みで書き換えない。Edit の Cancel で元の割当てに戻すよう修正 | フェイクで 1409・その他エラー・重複・無効・無効化を検証。旧既定の保存ファイルがバイト単位で不変 |
| グループサイズ（C） | 幅×高さ欄は先頭ウィンドウの実サイズから始まり、入力するまで追従。Apply 後は実結果を再表示。`Actual size` の要約を追加 | 専用HWNDで、実サイズ表示→820×610を適用→対象2件のみ変更、不正入力では不変 |
| 英語統一・例外（I, J） | Presets/Layouts のツールチップ、About、変換文言を英語にした。例外ダイアログは要約とログの場所だけを出し、スタックトレースはログへ書く | 全タブの表示文字とツールチップに日本語が無いことを検証。ログへの書込みを隔離先で確認 |

- テスト: `dotnet test WindowSlu.Tests/WindowSlu.Tests.csproj -c Release` で **67件成功**（既存52件と新規15件）。選択色を Transparent に戻す変異と、日本語ツールチップを戻す変異で、それぞれ失敗することを確認した。結果は `D:\AI-Runs\WindowSlu\phase1-20261213\tests-final.trx`（同じ場所の `tests.trx` は、変異ビルドが残っていた途中の実行）。
- 描画: `D:\AI-Runs\WindowSlu\phase1-20261213\screens\` に 525×700・800×700 × Dark/Light の Windows（ウィンドウ選択／グループ選択）、Settings（上部／Hotkeys）、Presets、Layouts、About を出力した。再生成は環境変数 `WINDOWSLU_RELIABILITY_RENDER_DIR` を設定してテストを実行する。

### 見つけて直した既存の問題

- **テストが通常プロファイルに書いていた**: WPF は `new App()` の時点で Startup を予約するため、UIテストで `App.OnStartup` が走り、通常の `%APPDATA%\WindowSlu` を使う本物の MainWindow（システムフック有効）が作られていた。ログも通常のログに書かれていた。`App(showMainWindowOnStartup: false)` と `LoggingService.Configure`（テストでは一時フォルダ）で隔離した。この端末では修正後のテスト実行で `%APPDATA%\WindowSlu` が作られないことを確認した。
- **Win32 1409 の記録はテスト由来の可能性**: 修正前のテストを空のプロファイルで実行すると、通常ログに `Failed to register hotkey Alt, Control+Up. Win32Error: 1409.` が書かれた（フェイクの出力）。11/04 に通常起動ログで見た 1409 も、同じ混入の可能性がある。
- Light で選択中のタブ見出しの文字が見えなかった（背景と文字が同じ `#0078D7`）。
- 未解決のまま残したもの: `CardBackgroundColor` はどのテーマにも定義が無く、透明として描画される（範囲外）。

### 通常起動のホットキー確認

この端末（`C:\Users\user`）には通常の導入物（publish 先、Start/Desktop のショートカット、`%APPDATA%\WindowSlu`）が無い。通常起動すると通常プロファイルを新しく作ることになるため、通常起動はしていない。代わりに RegisterHotKey を直接呼んで確かめたところ、旧既定（Ctrl+Alt+Up/Down/T/C）も新既定（Ctrl+Alt+Shift+Up/Down/T/C/A）もすべて登録できた（NVIDIA 構成、Intel のホットキー常駐は無し）。既存のプロファイルは旧既定を保存しているので、既定値を変えただけでは元の端末の割当ては変わらない。競合があれば Settings の該当行が Conflict になるので、Reset to Defaults か Edit で変更する。

- 環境: この端末には .NET SDK が無かったため、.NET 10 SDK（10.0.405）を `C:\Users\user\.dotnet` に入れた（PATH は変えていない）。
- 未確認: 元の端末での通常起動のホットキー登録結果と、1409 が実際の競合かテスト由来か。作業ブランチの CI（ci.yml は PR と master の push だけで動く）。DPI が混在する環境。本人の使い心地。

## 2026-11-04 追加依頼：スクショ・通常入口・入力色とスライダー

本人の追加原文はRecordinator依頼 `4525dff7-b75a-4fd0-b411-001099f9adde`（本文版 `01M6HDB2MKW9Y6H61799S7YYRZ`）と[担当Prompt](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-followup-20261104/worker-prompt.txt>)へ保持した。前回の完了を取り消さず、追加分を別Taskとして追跡する。

| 対象（リンク） | 状態 | 確認方法 |
|---|---|---|
| [既対応の画面・検証](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-improvement-20261104/worker/RESULT.md>) | ComboBox選択値、28px操作領域、1pxキー操作は対応済み | fd37648のソースと前回51件・CI・描画を再利用 |
| [入力色の再発防止・スライダーの操作](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-followup-20261104/worker/RESULT.md>) | 実装・描画・実動作確認完了 | 共通の前景/背景、Dark/Light・候補・追加ダイアログ、各sliderの実値/単位・数値入力・細かいdrag・切りの良い値から実HWND結果まで検証 |
| [通常入口の既存参照](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-followup-20261104/shortcuts-before.json>) | Start Menuの2リンクは既存bin/Release/.../publishを参照。前回の確認用artifactsとは別版 | ShortcutのTargetPathとexe存在を読戻し。開始時のWindowSluプロセスは0件 |
| [ローカル反映](<C:/Users/thank/Storage/App Projects/WindowSlu/scripts/Update-LocalApp.ps1>)・[起動](<C:/Users/thank/Storage/App Projects/WindowSlu/scripts/Start-WindowSlu.ps1>) | 通常起動・実画像まで完了。更新AGENTS 14節に従いWorkerが実行 | 旧版/設定/リンクを退避し、新版hash・設定4file非変更・リンク読戻しを確認。Startメニュー実リンクから起動し同じPIDをscriptで取得、応答回復・2タブ表示を確認 |

実装は既存の独立チャット `01a1a29c-a44e-7b01-a4fe-0cc980983f83`（gpt-6.1-sol / high指定を維持）へ渡し、追加ターンの着手を確認した。所有はWindowSlu/、WindowSlu.Tests/、READMEのUI説明とworker証跡、Task `3ef3158f-0f9a-5c16-b00f-4d108838fc69`。GUIも同担当のみが操作する。

親は[通常利用・スクショ案内](<C:/Users/thank/Storage/App Projects/WindowSlu/docs/LOCAL_REVIEW.md>)、HANDOVERとTask `9885e382-5c6a-5225-8052-47d213c4924b`の全体レビュー・返却を所有する。更新AGENTS 14節を受領後、scripts/の所有と通常publish先への配置・profile退避・通常起動の実行は既存Workerへ移管した。担当へ規則原文と既存準備の観察を送信済み。

選択文字の描画修正・実HWND操作・525×700のスクロール到達・通常入口反映と実画像を受領し、親も配色/配置/通常版画像と配置exeのSHA256、設定4file非変更を独立照合した。全52件のCIが成功し、技術上の残件はない。Recordinatorへ両担当の結果を戻し、本文でスクショを提出して返却する。新しい大きな配置変更は行わず、途中に提示した画像と最終実装画像を区別する。

製品コミットは[02172db](https://github.com/YuShimoji/WindowSlu/commit/02172dbeb25f0b96c269a7a55f8025392a64a13e)、テストのCI前提修正は[93963e2](https://github.com/YuShimoji/WindowSlu/commit/93963e27ad981396ae5ed3c723e995f20a9716e2)。[最終CI](https://github.com/YuShimoji/WindowSlu/actions/runs/41718077921)は52件成功。ローカルで固定400msの連動判定が失敗したため実結果を期限付きで待つ検査へ直し、native 2件が成功した。CIではメニューのfocusとhighlightの同一視を、同じ共有Styleを使うWPF正式状態の検査へ修正し、製品側の動作・配布物は変えていない。

[配布同一性](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-followup-20261104/worker/publish-verification.json>)の製品treeは36606723d81189e7014abae91ecaca6a3d7d2d48、ProductVersionは製品コミットを含む。配置exeのSHA256は0958A1E7DDC67278757F7AE51795F39BC59220FCE05F9EFAC1B6486F84F6100A。[通常起動の最終確認](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-followup-20261104/worker/normal-ready-verification.json>)はPID 27932、responding=true、2タブ視認と設定4file非変更。起動直後のfalseは回復後の確認で更新した。旧版・設定・リンクは[反映記録](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-followup-20261104/launch/install-receipt.json>)の退避先へ保持した。

未確認: Desktop上のアイコンの視認（リンク保存・TargetPath・Startメニュー実リンク起動は確認済み）、グローバルホットキーの通常動作（通常起動ログにWin32 1409の登録競合あり）、全DPI/全外部アプリ/スクリーンリーダーでの使用、本人の使いやすさの採否。これらを技術検証やRecordinatorのdoneで代替しない。

数値の所要時間は約束せず、方式決定と実動作確認後に報告する。既存の未追跡.serena/・CLAUDE.md、既存のリンク・保存設定・前回成果は保持する。

## 2026-11-04 UI評価に基づく改善（実装・検証・共有完了）

本人原文:「上記について改善のための開発工程を設計し、Recordinatorに登録して、新規スレッドに適切なモデルとエフォートでPromptを与えて作業を完了させてください。」

対象は2026-11-03のUI評価の6指摘と、同評価のアクセシビリティ取得・操作領域の確認。外観の全面刷新や新機能の拡大は含めない。元評価の全文・画面は `C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-audit-20261103/REPORT.md` に保持。コード基準は `6947af4`、master→origin/master。既存の未追跡 `.serena/` と `CLAUDE.md`、ユーザーの設定・他アプリの状態は保持する。

| 工程 | 担当・依存 | 成果・終了条件 | Recordinator Task |
|---|---|---|---|
| 適用の正確さ | 新規実装チャット／最初に実行 | 任意の表示透明度を実適用。単体・グループ・全体と件数を表示。単体選択で同グループへ暗黙拡大せず、全体100%復帰は明示的に全体。プリセット未選択を案内し、過去の成功結果を今回へ流用しない | f19a3e02-3957-564c-9428-f2d479b6f119 |
| 回復・キー操作・支援技術 | 同チャット／正確さの接続後 | プリセット・レイアウト削除をUndoで保存データまで復帰。キーボードで幅・高さの実値が変わる。UI Automationから主要入力・一覧・ボタンに到達。小さい頻出領域は余白を含め確認 | c3cf5c16-be1a-523f-9f6b-765839ff645f |
| 検索から直接操作 | 同チャット／選択状態を共用 | 選択した検索結果の操作へ再探索せず到達。既存ツリーの対応行を展開・可視化する最小変更を第一候補とし、フォーカスと検索語・選択を維持 | 86960060-c08a-53dd-82ad-6458caf62049 |
| 統合・反映 | 実装担当が検証、親がレビュー／前3工程 | 専用HWNDと隔離保存先で値・対象外不変・Undo再読込・プリセット／レイアウト保存復元・検索→操作→実結果を検証。525幅と既存幅で描画、適切な回帰テストとRelease publish、差分レビュー、通常commit/push、Recordinator読戻し | 21b76bfa-d46a-5067-b5b6-ece450ca3a6b |

同じMainWindow・選択状態を変更するため実装は独立チャット1件に集約する。親が直接行うと、実装・検証を含め数十回規模のツール操作になる見込みであり、短い内部補助へ分解しない。親は工程、Recordinator、HANDOVER、レビュー・統合を所有し、Workerは `WindowSlu/`、`WindowSlu.Tests/`、READMEと専用証跡を所有する。互いに他者の変更をrevertしない。GUI担当は実装Workerのみ。

新規チャットの推奨構成は実装用標準モデルgpt-6.1-sol / highで、本人が同設定を選択済み。独立チャット `01a1a29c-a44e-7b01-a4fe-0cc980983f83`（host local）への指定と受付、プロジェクト配下での表示・着手・最終返却を確認した。実行内部設定は未取得であり、指定値と区別する。

比較可能な時間実績がないため数値の所要時間見込みは置かなかった。正確さの接続、native・実画面の検証、最終反映の区切りで報告した。

Recordinator: 通常アイコンのCLI `D:/Recordinator/outputs/desktop-normal/.venv/Scripts/recordinator.exe`、Home `C:/Users/thank/AppData/Local/Packages/Claude_pzs8sxrjxfjjc/LocalCache/Local/Recordinator`、Project `p7dae6c4876`。依頼 `3528158e-14e0-4884-83e3-9f879a37045c`、本文版 `01M6H9KE3NGDA11Y45Z2FBY9TG`。保存はlegacy_localで、別端末同期・本人の成果受入とは区別する。Task作成は担当の着手や完了を意味しない。

完了は実装・専用環境の実動作・保存再読込・描画と差分レビュー・通常push・Recordinator結果読戻しで判定する。人間の疲労・完了時間・使いやすさの受入、全DPI・全外部アプリでの動作は代替しない。公開タグ・配布リリース・他者への送信は今回行わない。

### 到達点と親の受入確認

6指摘と直接関連するアクセシビリティ修正を受領し、親が差分・51件TRX・描画・publishのSHA256・製品Git tree・CI成功を照合した。Workerの最終返却は完了、担当3Taskはdoneとして独立読戻し済み。親の統合Taskと依頼へ最終結果を戻し、今回の工程を閉じる。

| 対象（リンク） | 状態 | 確認方法 |
|---|---|---|
| [適用値・対象範囲](https://github.com/YuShimoji/WindowSlu/commit/1abffc4e14f646fa568548059c33c31ec86f4f43) | 表示値を適用、単体・グループ・全体と件数を明示。全体100%復帰は選択に依存しない | 専用HWNDで単体37%・グループ63%・全体45%と100%復帰、対象外不変。プリセット条件・未選択案内を確認 |
| [回復・キー操作・検索・支援技術の成果](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-improvement-20261104/worker/RESULT.md>) | Undoを保存先まで復帰、1pxのキーサイズ変更、検索から対応操作行を可視化、主要UIA取得を修正 | 保存失敗・再試行・再読込・hotkey登録復帰、背景列挙待ち中の入力、画面外の検索対象とフォーカス維持、実画面の右矢印・Tab・適用結果、5タブUIAを確認 |
| [最終TRX](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-improvement-20261104/worker/tests/final.trx>) / [コード検証CI](https://github.com/YuShimoji/WindowSlu/actions/runs/41698574052) | ローカル51成功・0失敗・0skip、97206d4のCIも成功 | TabControlから実UIAと同じ階層でpeerを辿る検証へ修正。製品ソースは1abffc4から不変 |
| [最終描画](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-improvement-20261104/worker/screens-final/>) | 525×700・800×700の5タブとDark/Lightを確認 | 選択値・候補の文字色を確認。見えるつまみ14pxと透明ヒット領域28px、展開26×28、入力・適用高さ28以上を検証 |
| [起動ファイル](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-improvement-20261104/worker/publish/WindowSlu.exe>) / [同一性記録](<C:/Users/thank/Storage/App Projects/WindowSlu/artifacts/ui-improvement-20261104/worker/publish-verification.json>) | 自己完結・single-file・ReadyToRunのRelease publish成功 | SHA256 `732BEC52A20FB98313C8E8EDBC2ADB5BCBB2817FBBD7A0038A2642C29BF60ABD`、製品tree `b6f764e3efd4b4edf782b1b002660cd068ed810e`を親が照合 |

製品実装は `1abffc4`、テスト側の追修正は `97206d4`としてorigin/masterへ通常push済み。初回CI失敗はUIAクライアント未接続時にTabItemラッパーだけを調べた検証経路の問題で、主要コントロール名のassertを維持しTabControl起点へ修正してCI成功を確認した。親は製品ソースの差分がないことを確認し、テスト修正だけの再publishは行っていない。

publishは実装commit前の作業ツリーから生成したため埋込ProductVersionには直前の8ba6981が入るが、製品内容は1abffc4相当。正確な同一性は上記SHA256・製品tree・publish記録で判定する。

- 制限: Undo履歴は現在のセッション内。Undoで復帰・保存した項目は再起動後も残る。
- 制限: 起動中の通常版と利用者profileは変更しない。今回の起動ファイルは上記専用publish先へ提供した。
未確認: 本人の使いやすさ・疲労・完了時間の実測と受入、全スクリーンリーダー適合、混在DPI・全外部アプリの制約、Undoホットキーの実OS競合、Recordinatorの別端末同期。

## 2026-11-02 上下・左右の分割配置（実装・ローカル検証完了）

本人がサジェスト「次は上下・左右の分割配置機能を実装・検証してください。Lunaで可能な部分はタスクを作成して任せてください。」を「分割配置の実装まで進める」と明示採用。以下の優先修正記録にある分割配置の「将来案」は、この今回の実装対象へ変更した。

- 成果: 選択グループ、または選択ウィンドウの所属グループの2枚以上を、先頭ウィンドウのモニター作業領域へ左右N列・上下N行で均等配置する。未選択・1枚だけでは動かさない。透明度・TopMost・ClickThroughは保持。
- 既存WindowService/GroupingServiceとWPFを利用。新しい画面や依存パッケージは追加しない。整数境界の計算と実座標の読戻しを追加し、対象アプリのサイズ制約は失敗件数と詳細へ返す。
- 見込み: ラフ5〜10分、操作確認・修正・pushまで30〜50分。アプリの最小サイズ制限と連動ドラッグ干渉が不確実な依存。見込み変更はこの節とチャットへ戻す。
- 提示済みラフ: 元チャットの525px幅ラフ。既存グループ編集欄の下に高さ約30pxの `Split group: [Side by Side] [Stacked]` を追加し、他の配置は維持。実画面をこのラフと照合する。

| 担当・経路 | チャットID / 起動指定 | 所有・完了条件 |
|---|---|---|
| Luna・独立チャット: 分割配置 | 01a19aba-f254-7fe0-96f8-52ba772e1b89 / gpt-6-luna, medium | SplitArrangementService、SplitDirection、WindowServiceのPrepareForArrangementと専用テスト。端数・失敗・実座標を検証 |
| Luna・独立チャット: 連動抑止 | 01a19aba-fd79-7421-bc1a-df9e0bf71922 / gpt-6-luna, medium | LinkedDragServiceと専用テスト。配置中/遅延イベントで追従せず、通常連動へ復帰 |
| 親・このチャット | 起動なし | UI/ViewModel接続・実画面/専用native window検証・レビュー統合・記録・通常commit/push |

作成・実行・終了のツール結果を確認済み。モデル/effortは指定値で、実行内部設定は未取得。分割配置10件、連動抑止4件の担当テストを受領し、差分をレビューしてUIへ統合。

### 到達点・検証

- `dotnet test WindowSlu.Tests/WindowSlu.Tests.csproj -c Release` は全49件成功、失敗0・スキップ0。従来33件も維持した。
- 上段一覧の行が描画されないテンプレートと選択イベント未接続を修正。上段一覧と下段ツリーの選択を排他にし、実コントロール間で切り替えて対象が変わることを確認した。
- UIテストで、0/1枚の無効化、左右/上下のクリック、選択ウィンドウから所属グループを対象にする動作、無選択時に全体へ適用しないこと、途中失敗の表示を確認。WPFの実描画を525×700でラフと照合し、追加部品の重なり・文字切れがないことを確認した。
- 親のnative統合テストは、他アプリに触れない専用HWNDと仮想の作業領域を使用。3枚の左右・上下分割と実WinEvent/タイマーによる遅延追従の抑止、終了後の手動移動への通常追従、最小化からの復元を確認した。
- モニター選択はキャッシュ値を使わず、操作時の所属を取得。primaryだけが不正な場合も有効なモニターへfallbackする。端数・負座標・サイズ制約による不一致・途中失敗は担当テストで確認した。
- ローカル証跡: `artifacts/split-test-results/` のTRX、`artifacts/split-ui/` のWPF描画PNG（いずれもGit管理外）。ラフは元チャットのコードブロック。親の最終レビューとRelease Publishは成功。共有先は従来のorigin/masterへ通常commit/pushし、CI結果は元チャットのrunリンクから確認する。公開用タグは作成しない。機能の統合commitは `6107d98`。
- 見込み更新: 既存サービスとテスト用注入箇所を利用でき、実装・native確認が当初見込みより早く完了。残る確認・記録・共有は5〜10分程度の見込み。CIの実行待ちはGitHub上のrunで確認する。
- 制約: 実モニター着脱、混在DPI、任意の外部アプリ固有のサイズ制限を全て実機検証したものではない。アプリの制限で指定RECTと異なれば失敗として報告する。分割比率やモニター選択UIの追加は今回の対象外。


## 2026-11-02 優先修正（実装・ローカル検証完了）

本人依頼:「推奨した順序で、優先度の高い項目から実装・検証を進めてください。Lunaで可能なことはタスクを作成して投げてください。」

目的は既存の保存・復元と操作対象を信頼して使える状態にすること。手動グループと安定ID → レイアウト1対1復元 → プリセット対象統一 → ホットキー維持を優先し、関連する状態同期・失敗通知・モニター補正、.NET 10/テスト/CIを統合する。プラグインと分割配置は今回の優先修正に含めない。

| 担当 | 独立チャットID / 指定構成 | 所有範囲・終了条件 |
|---|---|---|
| Luna: 手動グループ復元と安定した識別 | 01a19a33-5d0f-73a0-9b50-ee5983970937 / gpt-6-luna, medium | GroupingService、WindowGroup、ManualGroupDataと専用テスト。再起動・refresh・D&Dで所属とIDを維持 |
| Luna: ホットキー再登録と競合通知 | 01a19a33-b89b-74d0-9a8e-db745b2b965f / gpt-6-luna, medium | HotkeyService、ネイティブ呼出し注入部と専用テスト。再読込でキー維持、競合時失敗通知 |
| 親: UI接続・復元・統合検証 | このチャット | 上記以外。各経路の適用条件統一、複数ウィンドウ復元、保存失敗表示、Release build/testと通常push |

独立チャットの作成結果と実行中状態は確認済み。モデル/effortは起動引数で指定した値であり、実行内部設定は未取得。進捗・検証結果はこの節に戻す。既存WPF・JSON保存・Win32操作を修正して使い、新たな実行基盤を導入しない。

### 到達点と確認

- 手動グループの作成・名前変更・削除・D&D保存復元をUIへ接続。自動IDをプロセス名から生成。実行中のタイトル変更は所属を維持し、同名メンバー数を保持する。
- レイアウトは完全一致を先に予約し、部分一致の競合も含め曖昧な対象をスキップ。使用済みウィンドウを再利用しない。消失モニターは現在の作業領域へ補正する。
- 画面・トレイ・ホットキーのプリセット適用を共通化。選択はProcess/Group条件を狭めるために使用し、条件を無視しない。Captureとグループ条件ClearもUIへ接続。
- ホットキー再読込はプリセットも再登録。競合時は旧割当てを維持して画面へ失敗表示。通常キーの表示とリセットも修正。
- 透明度を実状態へ同期し、操作失敗を成功件数へ含めない。最前面表示はAPIが成功を返しても実状態が異なれば失敗を返す。JSONは一時ファイルから置換し、旧版バックアップと破損ファイル退避を行う。
- .NET 10移行、PR/masterの回帰テストCI、タグ配布前テストを追加。Ctrl+ホイールの無効化、Help、READMEと旧ロードマップの参照先を整備。
- `dotnet test WindowSlu.Tests/WindowSlu.Tests.csproj -c Release` は **33件成功・失敗0・スキップ0**。Release buildは警告0・エラー0。`dotnet publish ... -c Release -r win-x64 --self-contained false` も成功。
- 実Windows APIで専用テストウィンドウの透明度・位置・サイズと最前面状態の成否通知、専用ホットキーの登録解除を確認。WPFのグループ操作・競合通知・選択切替を確認し、Windows/Presets/Layouts/Settings/Helpを既定幅525で描画した。
- GitHub Actionsでもcommit `9447d6d` のBuild and Test WindowSluが成功（run `41382971207`）。Node.js 20依存の警告を受け、公式リリースで確認したcheckout v7.0.1 / setup-dotnet v6.0.0 / upload-artifact v7.0.2へ更新。アプリの変更は無し。
- ローカル証跡: `artifacts/test-results/` のTRX、`artifacts/ui/` のPNG。配布確認用実行ファイル: `WindowSlu/bin/Release/net10.0-windows/win-x64/publish/WindowSlu.exe`。いずれもGit管理外。実装の共有先は従来通り `origin/master`、公開リリース用タグは作成しない。

### 既知の制約と後続候補

- 再起動前後でタイトルが変わった手動メンバー、旧版のランダム自動グループIDは推測で再割り当てしない。ウィンドウをD&DするかプリセットのGroupを選び直して保存する。
- 権限差のあるアプリ、実モニターの取り外しやDPI変更を伴う操作は今回の実機確認対象外。モニター補正は座標計算の回帰テストで確認した。
- 優先修正の承認範囲は実装・ローカル検証まで完了。分割配置とプラグイン連携は将来案として残す。公開リリースは未実施。

以下は以前の申し送りであり、現状と異なる箇所がある。

**最終更新**: 2024-12-04

## 現在の状態

### 完了済み機能（v2.3.1）

| 機能 | 状態 | 備考 |
|------|------|------|
| グループ化機能 | ✅ 完了 | プロセス名ベース自動グループ化 |
| プリセット機能 | ✅ 完了 | サイズ・透明度・位置設定の保存・適用 |
| カスケード配置 | ✅ 完了 | グループ内ウィンドウの整列配置 |
| 連動ドラッグ | ✅ 完了 | デフォルトOFF、相対位置維持 |
| グループ一括透明度 | ✅ 完了 | グループヘッダーのスライダーで一括変更 |
| グループ一括サイズ | ✅ 完了 | グループヘッダーで幅×高さ指定して一括適用 |
| ドラッグ&ドロップ | ✅ 完了 | ウィンドウをグループ間でドラッグ移動可能 |
| 条件付きプリセット適用 | ✅ 完了 | TargetProcessName / TargetGroupId フィルタ |
| プリセットホットキー | ✅ 完了 | ショートカットキーでプリセット即時適用 |
| レイアウト保存・復元 | ✅ 完了 | ウィンドウ配置の保存・ワンクリック復元 |

### 最新の変更（v2.2 → v2.3）

#### Phase 6: グループ編集UI強化
- **上下スプリットレイアウト**: Windowsタブを上ペイン（フラットなウィンドウ一覧）と下ペイン（グループTreeView）に分割
- **ウィンドウフィルタ**: タイトル/プロセス名でウィンドウを絞り込み検索
- **ドラッグ&ドロップ**: ウィンドウを別グループにドラッグ移動

#### Phase 7: 高度なプリセット機能
- **条件付き適用**: プリセットに`TargetProcessName`と`TargetGroupId`を設定可能
- **グループ選択UI改善**: TargetGroupIdをComboBoxで選択可能に変更
- **プリセットホットキー**: `HotKey`プロパティを追加、ショートカットキーでプリセット即時適用
  - HotKeyTextBox_PreviewKeyDownでキー入力をキャプチャ
  - HotkeyServiceにプリセット用ホットキー登録・解除機能を追加
  - アプリ起動時に既存プリセットのホットキーを自動登録

#### Phase 8: レイアウト保存・復元機能
- **WindowLayout / WindowLayoutEntry モデル**: レイアウト情報を保存するモデルを新規作成
- **LayoutService**: レイアウトのキャプチャ・復元・更新・削除を管理
  - プロセス名とタイトルパターンでウィンドウを特定し、位置・サイズ・透明度・TopMostを復元
  - JSONファイル（`%APPDATA%/WindowSlu/layouts.json`）に永続化
- **Layoutsタブ**: レイアウト管理UIを新規追加
  - Capture: 現在のウィンドウ配置を保存
  - Restore: 保存したレイアウトを復元
  - Update: 現在の配置でレイアウトを更新
  - Delete: レイアウトを削除

#### v2.3.1: UI/UX改善・バグ修正

- **アイコンボタンのスタイル統一**: すべてのトグルボタンにIsChecked時の背景色変化を統一適用
- **グループ100%リセットボタン追加**: グループヘッダーに透明度を100%に戻すボタンを追加
- **グループヘッダー強調**: Border/背景色で視覚的にグループを区別
- **スライダー禁止マーク修正**: D&D開始条件を改善し、スライダー/ボタン上ではD&Dを開始しないように修正

### 以前の修正（v2.1 → v2.2）

1. **PresetsタブUIの修正**
   - TextBoxにテーマ対応のBackground/Foregroundを追加（白地に白文字問題を修正）
   - CascadeDirection ComboBoxをenum値に正しくバインド

2. **プリセット機能の修正**
   - 新規プリセット作成時にWidth/Height/Opacityのデフォルト値を設定
   - サイズ変更が効かない問題を修正

3. **ドラッグ&ドロップ機能の追加**
   - ウィンドウをグループ間でドラッグ移動可能に
   - グループヘッダーにドロップターゲットを設定

---

## 新規作成ファイル一覧（v2.3）

| ファイル | 説明 |
|----------|------|
| `WindowSlu/Models/WindowLayout.cs` | レイアウトモデル（WindowLayout / WindowLayoutEntry / LayoutData） |
| `WindowSlu/Services/LayoutService.cs` | レイアウト管理サービス（保存・復元・更新・削除） |

## 変更ファイル一覧（v2.3）

| ファイル | 変更内容 |
|----------|----------|
| `MainWindow.xaml` | Windowsタブ上下スプリット、フィルタUI、Layoutsタブ追加 |
| `MainWindow.xaml.cs` | フィルタ/D&D/レイアウト/ホットキーイベントハンドラ追加 |
| `MainViewModel.cs` | FilteredWindows / WindowFilterText / LayoutService追加 |
| `WindowPreset.cs` | HotKey / HotKeyDisplay / TargetProcessName / TargetGroupId追加 |
| `HotkeyAction.cs` | ApplyPresetアクション追加 |
| `HotkeySetting.cs` | PresetIdプロパティ追加 |
| `HotkeyService.cs` | プリセットホットキー登録・解除・パース機能追加 |
| `PresetService.cs` | MatchesTargetFilter / ApplyPresetWithFilter追加 |
| `ROADMAP.md` | v2.3進捗反映 |
| `docs/DESIGN_v2.md` | Phase 6-8完了ステータス更新 |

---

## 配布物

| ファイル | 内容 |
|----------|------|
| `WindowSlu-v2.2-win-x64.zip` | v2.2リリース（UIバグ修正・ドラッグ&ドロップ対応） |
| `WindowSlu-v2.1-GroupBulkControl.zip` | グループ一括制御対応 |
| `WindowSlu-v2.0.1-win-x64.zip` | 連動ドラッグ修正版 |
| `WindowSlu-v2.0-win-x64.zip` | v2.0初期リリース |

> **注意**: v2.3はまだパッケージ化されていません。リリースする場合は以下のコマンドを実行してください。

```powershell
cd WindowSlu
dotnet publish -c Release -r win-x64 --self-contained false
# bin\Release\net9.0-windows\win-x64\publish フォルダをZIP化
```

---

## 今後の課題・検討事項

- [ ] UI/UX改善: ヘルプ/チュートリアル追加、視覚的フィードバック強化
- [ ] タスクトレイ機能の強化
- [ ] プラグインシステムによる拡張性向上
- [ ] GitHub Releasesへの正式リリース公開(v2.3)

---

## テスト手順

### プリセットホットキーのテスト
1. アプリを起動: `dotnet run`
2. Presetsタブでプリセットを選択
3. Hotkeyフィールドにフォーカスし、キーを押す（例: Ctrl+1）
4. ステータスバーに「Hotkey 'Ctrl+1' set for preset...」と表示されることを確認
5. 他のウィンドウで Ctrl+1 を押し、プリセットが適用されることを確認
6. Escキーでホットキーをクリア可能

### レイアウト機能のテスト
1. Layoutsタブを開く
2. Captureボタンで現在のウィンドウ配置を保存
3. ウィンドウを移動・リサイズ
4. 保存したレイアウトを選択してRestoreボタンを押す
5. ウィンドウが元の位置・サイズに復元されることを確認

### 条件付きプリセット適用のテスト
1. Presetsタブでプリセットを選択
2. Process Name または Group をフィルタとして設定
3. Applyボタンを押す
4. フィルタ条件に一致するウィンドウ/グループにのみプリセットが適用されることを確認

---

## 技術情報

- **フレームワーク**: .NET 9 (WPF)
- **アーキテクチャ**: MVVM
- **ビルド**: `dotnet publish -c Release -r win-x64 --self-contained false`
- **設定ファイル保存先**: `%APPDATA%/WindowSlu/`
  - `presets.json` - プリセット設定
  - `layouts.json` - レイアウト設定
  - `settings.json` - アプリ設定

## 関連ドキュメント

- `README.md` - プロジェクト概要・使い方
- `ROADMAP.md` - 開発ロードマップ
- `docs/DESIGN_v2.md` - 設計ドキュメント

---

## Git コミット履歴（v2.3）

```
d7b7625 feat(preset): add hotkey support for preset application [Phase 7]
2ef8977 feat(layout): add window layout save/restore feature [Phase 8]
```

## 作業再開のための情報

### 次回作業候補
1. **v2.3リリースパッケージ作成**: 上記ビルドコマンドでパッケージ化
2. **UI/UX改善**: ヘルプ画面/チュートリアル追加
3. **拡張性向上**: プラグインシステムの設計・実装

### 開発環境セットアップ
```powershell
git clone https://github.com/YuShimoji/WindowSlu.git
cd WindowSlu/WindowSlu
dotnet restore
dotnet run
```
