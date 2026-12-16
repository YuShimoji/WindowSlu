# WindowSlu 開発申し送り

## 2026-12-16 行トグル（最前面・クリックスルー・連動ドラッグ）の見分けと「操作不能」防止（master に統合済み）

本人依頼: 行アイコンのオン・オフが見づらく、何の機能か分からないまま押して画面が操作不能のように見える（特に 👻・📌）のを防ぐ。包括的に確認。本人の選択: 単色アイコン＋オン時は塗り／確認ダイアログなし＋常時警告帯／透明度の下限10%。

| 原因（調査結果） | 対応 |
|---|---|
| 📌👻🔗 はカラー絵文字で、オン時に文字色を変えても見た目が変わらず、オンの差は薄い背景色だけだった | `Segoe MDL2 Assets` の単色グリフ（Pin/Pinned、TouchPointer、Link）に変更。オフ＝枠線のみ、オン＝塗り（`ToggleOnBackground`）＋白。クリックスルーのオンは警告色（`WarningBackground`、橙） |
| ホバー時の濃い青背景がオン表示より目立ち「乗せる＝オン」に見えた | ホバーは枠線と文字色だけ変える。トリガー順で IsChecked をホバーより後にし、オンの塗りがホバー中も残る |
| ツールチップが「Toggle …」だけで、状態・結果・戻し方が無い | 状態（ON/OFF）・何が起きるか・戻し方を含むツールチップと AutomationProperties.Name（例 "Click-through (on)"）を状態別に出す。表示まで300ms |
| 👻 をオンにしても何も通知されず、窓が「固まった」ように見えた | 行・インスペクタ・ホットキーとも指定状態にする `SetClickThroughAndReport`/`SetTopMostAndReport` に統一し、結果を通知・履歴に出す。クリックスルーのオンは戻し方を書き Undo 付き（10秒表示）。管理下に1つでもクリックスルー中の窓があれば一覧上部に警告帯（件数・窓名・「Make all clickable」）を常時表示し、行にも「ignores clicks」ラベル。外部で変えられた状態も一覧更新で反映 |
| アイコンの意味が分からなくても操作できる手段が無い | インスペクタに文字付きチェック「Always on top」「Click-through (ignores mouse clicks)」を追加（同じハンドラ）。空状態の案内と Help に各アイコンの意味と戻し方を追記 |
| 透明度0%の窓は見えないのにクリックを受け止め、最前面と組み合わさると画面の一部が操作不能 | `WindowService.MinOpacityPercent = 10`。`SetTransparency` で0〜9%を10%に丸める（全経路：プリセット・レイアウト・一括・ホイール・ホットキー）。行スライダーと各透明度入力の最小値も10。既に10%未満の窓は自動では変えない |

- テスト追加: `ToggleClarityUiScenarios`（単色グリフとオフ表示、状態別の名前・ツールチップ、ホバーで背景を変えないこと、最前面の通知、クリックスルーの警告帯・行ラベル・Undo・外部変更の反映・一括解除・拒否時の失敗表示、インスペクタのチェックとバインド維持、透明度下限、Dark/Light のコントラスト）。`UiAndNativeTests` の実 HWND テストに 0%/5% → 10% を追加。描画は `WINDOWSLU_RELIABILITY_RENDER_DIR` 指定時に `*-Windows-toggles-*.png` を出力。
- 検証状況: この作業はクラウドの Linux 環境で行い、`dotnet build -p:EnableWindowsTargeting=true` で本体・テストのビルド（XAML コンパイル含む）成功まで確認。WPF のテストは PR #2 の CI と、マージ後の master `f956424` の CI（run `49852252670`、87件成功）で確認した。描画の目視は未実施。
- CI 失敗の修正（PR [#2](https://github.com/YuShimoji/WindowSlu/pull/2)、初回 run `49845227999`）: 87件中1件失敗（`ToggleClarityUiScenarios` の「クリックスルー ON の記録に Undo がある」）。テストがクリック後の `Pump`（ここで通知が確定する）の後にさらに `vm.CommitReport()` を呼び、同じ文面の Undo なし記録が最新として追加されていた。本体の不具合ではなく、テスト側の二重確定をやめた（`Pump` だけで確定させる）。
- 未確認: 実機でのグリフの見え方（TouchPointer が「クリックスルー」として伝わるか）、警告帯の配置、Ctrl+ホイールで10%未満にならないこと。

## 2026-12-15 v2.5.0：最新版の固定インストール・安定化・ディスプレイ プリセット（master に統合済み・実機確認待ち）

本人依頼: 「状況整理しつつ、スタートアイコン等々に最新版が繋がること、安定化作業、ウィンドウの解像度・サイズ・HDR オン/オフなど Windows の画面設定のプリセットショートカット（リモートで画面を大きくするとき毎回一つずつ設定しているのを一発で済ませたい）」。計画時の本人回答: リモートは画面ストリーミング系、切替項目は解像度＋リフレッシュレート・拡大縮小%・HDR（モニター構成の切替は対象外）、呼び出しはホットキー＋トレイと WindowSlu の画面のボタン、最新版は固定の場所へインストール。作業ブランチ `worktree/gifted-clarke-sse770` に commit/push した（2026-12-17 に行トグルの変更と合わせて1コミットで master へ統合。本人の決定により、以後は PR を使わず、手元の全テスト後に master へ直接 push する。タグは付けていない）。

着手時の状況整理:

| 対象 | 状況 |
|---|---|
| 版 | v2.4.0 は master にマージ済み・Release 公開済み（Latest）。作業ブランチは master と同一 |
| スタートアイコン | スタートメニュー／デスクトップのリンクはリポジトリ内の publish フォルダの exe を指し、最後の反映は 2026-11-04（commit 02172db、v2.4.0 ではない）。ビルドし直すたびに入口と実体がずれ、「Windows 起動時に開始」も起動したコピーのパスを登録するため別コピーとずれる |
| 安定化 | 二重起動の防止が無く、旧リンクと新しい exe を両方起動するとホットキーが互いに Win32 1409 になる（未確認だった 1409 の有力な原因）。`CardBackgroundColor` が未定義、release.yml の `action-gh-release@v1` が古い、CI が作業ブランチの push で動かない |

| 対象 | 状態 | 確認方法 |
|---|---|---|
| ディスプレイ プリセット | 新タブ Display（Layouts と Settings の間）。接続中のディスプレイの一覧（解像度@Hz・拡大縮小・HDR）、Capture current（最初は「Remote」）、ディスプレイごとの解像度・リフレッシュレート・拡大縮小・HDR（Unchanged/On/Off）の選択（自動保存）、Apply、Delete（Undo）、Restore previous。トレイに「Display presets」と「Restore previous display settings」、プリセットごとのホットキー（`HotkeyAction.ApplyDisplayPreset`）と既定ホットキー `RestoreDisplaySettings`（Ctrl+Alt+Shift+R）。適用は「解像度とHz → HDR → 拡大縮小」の順で、毎回 Windows から読み戻して成否を通知・History に出す。Hz が無ければ最も近い値（同差なら高い方）を使い記録。適用前の値を `display-restore.json` に保存し再起動後も戻せる。既に同じ値のプリセットを再適用しても戻り先は上書きしない。「Ask to keep the change」（既定オン）で最前面の Keep/Revert 確認を出し、15秒応答なし・閉じる・WindowSlu の終了で元に戻す | 単体テスト（フェイクのディスプレイ: 取得、適用順と読み戻し、再起動後の復元、適用済み、スケール失敗時に他項目は続行、HDR 非対応、解像度ごとのスケール、Hz の最寄り選択、モニター照合、未接続、再適用で戻り先を保持、保存・再読込・削除 Undo、編集欄の選択肢）、UI シナリオ（Display タブの一覧と Capture、編集の自動保存、Apply→Revert／タイムアウト／Keep、Restore ボタンとホットキー、失敗の表示、未回答の確認を新しい適用が置き換える、ホットキー割当て、削除 Undo、英語のみ、確認中に閉じると戻る）、読み取り専用のネイティブテスト（構造体サイズ、実ディスプレイの列挙が例外なく整合した値を返す） |
| Windows API | `QueryDisplayConfig`／`DisplayConfigGetDeviceInfo` で GDI 名・表示名・モニターのデバイスパス（再起動後の照合用）、`EnumDisplaySettingsEx`／`ChangeDisplaySettingsEx`（`CDS_TEST` 後に `CDS_UPDATEREGISTRY`）、HDR は Windows 11 24H2 以降の型 15/16 を試し、無ければ 9/10。拡大縮小は非公開の型 -3/-4（推奨値からの段階）で、使えない Windows では「this Windows version does not let WindowSlu change the scale.」と記録して他項目を続ける | 構造体サイズをテストで固定。実際の変更は CI でも行っていない（下記の未確認） |
| 最新版の固定インストール | `scripts/Install-WindowSlu.ps1`: このcheckoutを self-contained 単一 exe でビルド（`-Source Release` は最新 Release の zip）→ 起動中の WindowSlu へ新 exe の `--exit` で終了依頼（15秒待っても残れば中止、`-Force` で強制終了）→ `%LOCALAPPDATA%\Programs\WindowSlu` の旧 exe を `backup\<日時>` へ退避して配置（SHA256 照合、失敗時は戻す）→ スタートメニュー（必ず）とデスクトップ（既存か `-DesktopShortcut`）のリンクを作り読み戻し → `HKCU\...\Run` が別の場所を指していれば書き換え → 設定フォルダの hash 非変更を確認 → `install-receipt.json`。`Start-WindowSlu.ps1` は配置先を起動、`Update-LocalApp.ps1` は案内を出して Install に引き継ぐ。About に版・commit（`2.5.0 (commit xxxxxxx)`）と exe の場所を表示 | PowerShell 7.6 の構文解析で3本とも0件。Windows での実行は未確認 |
| 安定化 | 単一起動: `Local\WindowSlu.SingleInstance` の Mutex と名前付きイベント（Show/Exit）。2回目の起動は既存のウィンドウを前面に出して終了、`--exit` は既存へ終了を依頼（設定を保存して終了）。テスト用ホストは取得しない。`CardBackgroundColor` を Dark/Light に定義。ci.yml に作業ブランチ（`worktree/**`・`claude/**`）の push と手動実行を追加。release.yml は self-contained 単一 exe と `action-gh-release@v2`。`<Version>` を 2.5.0 | 単一起動テスト（別スレッドから取得できない、解放後は取得できる、Show/Exit が届く、終了後は届かない）、引数の解析テスト |

- 既定ホットキーが7行になったため、既存テストの件数・並び（Settings タブの位置 4、Display タブの位置 3）を更新した。`HotkeyAction` の新値は末尾に追加し、保存済みの番号の意味は変えていない。既存プロファイルには `RestoreDisplaySettings` の行をメモリ上で末尾に足すだけ。
- 検証環境: この作業はクラウドの Linux 環境で行い、WPF の実行ができないため、ビルドは `dotnet build -p:EnableWindowsTargeting=true`（警告0）、テストは作業ブランチへの push で動く ci.yml（windows-latest、`dotnet test -c Release`）で確認した。実装の commit `79f7b08` の CI（run `49450010036`）で **110件成功**（失敗0、v2.4.0 時点の87件と新規23件）。この記録と Help タブの説明文を足した commit も同じ CI で確認する。
- 未確認（本人の端末で必要）: `scripts\Install-WindowSlu.ps1` の実行（旧版が起動中なら先にトレイから Exit）とスタートメニューからの起動、About の版表示。実ディスプレイでの解像度・Hz・拡大縮小・HDR の切替と Revert／Restore previous、HDR 型 15/16 と 9/10 の実機差、非公開の拡大縮小 API が本人の Windows で動くこと、画面ストリーミング接続中（仮想ディスプレイを含む）のホットキー適用と確認小窓の見え方、Win32 1409 が単一起動で解消すること。
- 次に本人が判断すること: 実機確認後の `v2.5.0` タグ・Release 公開。

## 2026-12-13 Phase 5：v2.4.0 リリース（PR #1 マージ、タグ、Release 公開まで完了）

本人依頼: Phase 3 の報告後に「Phase 5 に進む」。リポジトリ内で完結する作業を行い、作業ブランチに commit/push した。master への統合・PR・`v2.4.0` タグは、最初の依頼の「指示があるまで行わない」と公開（GitHub Release の作成）に当たるため行っていない。

| 対象 | 状態 | 確認方法 |
|---|---|---|
| 旧 zip（v2.0 / v2.0.1 / v2.1） | `git rm --cached` で管理から外した（`.gitignore` の `*.zip` は既存）。手元のファイルは残る。v2.0.1 と v2.1 は Releases に無く、commit `fc6333c` から取り出せる | `git ls-files` に zip が無いこと、`git check-ignore` |
| 文書 | HANDOVER の 2026-11-02 以前（v2.3 / .NET 9 時代を含む）、旧 ROADMAP、旧 DevelopmentRoadmap を [docs/HISTORY.md](docs/HISTORY.md) にまとめた（DevelopmentRoadmap.md を移動・改名したので md の数は増えていない）。[ROADMAP.md](ROADMAP.md) は版の流れ・v2.4.0 の内容・Phase 4 候補・リリース手順に書き直した。計画の Phase 見出しに完了日を付けた | 移した旧記述の各行が HISTORY にあることをスクリプトで照合（意図して書き換えた見出しと案内文だけが差分） |
| 版とリリースの仕組み | `WindowSlu.csproj` に `<Version>2.4.0</Version>`、`release.yml` に `generate_release_notes: true` を追加。README の入手方法を Releases の zip と .NET 10 Desktop Runtime に合わせた | Release 構成でテスト86件成功。release.yml と同じ publish を専用フォルダへ出し、exe の FileVersion 2.4.0.0 と zip 作成（0.6 MB）を確認 |

- 証跡: `D:\AI-Runs\WindowSlu\phase5-20261213\`（`tests-release.trx`、`publish\`、`WindowSlu-v2.4.0-win-x64.zip`）。通常の publish 先には出力していない。
- PR: 本人の「PR を作成する」で [YuShimoji/WindowSlu#1](https://github.com/YuShimoji/WindowSlu/pull/1)（master ← 作業ブランチ）を作成した。CI（ci.yml）は作成時点で実行中、競合なし。
- PR のレビュー指摘（自動レビュー、P2）への対応: 通知・履歴の Undo が共有スタックの最新の削除を戻していたため、プリセット A→B の順に削除して A の Undo を押すと B が復元されていた（Phase 2 で入れた不具合）。各記録の Undo は自分の削除項目だけを戻し、既に戻した項目なら「already restored」と表示して何もしないよう直した（`PresetService`/`LayoutService.UndoDelete(target, …)`）。単体テストと UI テストを追加し、修正前の動作に戻すと失敗することを確認。テスト87件成功。
- リリース: 本人の「CI が通ったらマージして v2.4.0 タグを付ける」で実行。修正後の head `9755250` の CI（ci.yml）成功を確認してから PR #1 を merge commit でマージ（master `93582c4`）。`93582c4` に注釈付きタグ `v2.4.0` を付けて push し、release.yml（run `49009487415`）の回帰テスト・publish・zip・Release 作成がすべて成功した。[Release v2.4.0](https://github.com/YuShimoji/WindowSlu/releases/tag/v2.4.0) は Latest、資産 `WindowSlu-v2.4.0-win-x64.zip`（579,059 bytes）、リリースノートは自動生成（PR #1 へのリンクのみ）。
- 未確認: Release の zip を取得して起動すること（この端末で起動すると通常プロファイルが作られるため行っていない）。この記録の commit は作業ブランチにあり、master には次の PR で入る。Phase 1〜3 の未確認（通常起動での実操作、元の端末のホットキー、DPI混在）は変わらない。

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

2026-11-02 以前の申し送り（分割配置、優先修正、v2.3 / .NET 9 時代の記述）は [docs/HISTORY.md](docs/HISTORY.md) へ移した。
