# WindowSlu 開発続行計画 — 機能提案と UI/UX 洗練案

## Context

- **リモート同期状況**: `git fetch origin` 済み。作業ブランチ `worktree/brave-goldberg-vm18eo` は `origin/master`（2e1a53d, 2026-11-04）と完全一致で、取り込む差分はなし。working tree もクリーン。
- **現状**: v2.3.3（2025-12 タグ）以降、手動グループ保存・レイアウト1対1復元・ホットキー再登録・分割配置・Undo・IntegerEditor（数値入力/Step/候補）・配色修正まで実装済み、CI 52件成功。ただし **v2.3.3 以降はリリースされていない**。
- **HANDOVER の未確認事項**: グローバルホットキーの通常動作（起動ログに Win32 1409 = 登録競合）、DPI混在、使い心地の受入。
- **目的**: 「機能は揃ったが画面が密で、操作対象とテーマ・ホットキーの挙動が分かりにくい」段階から、日常で信頼して使える状態へ洗練し、その後に価値の高い新機能を足す。

## コード調査で見つかった具体的な問題（根拠付き）

| # | 問題 | 根拠 |
|---|---|---|
| A | **ツリーで選択中の行が見えない**。操作対象の明示を重視してきたのに、選択時背景を明示的に Transparent にしている | `MainWindow.xaml:754-756` |
| B | **ウィンドウ1行ごとに IntegerEditor が3つ常時表示**（Opacity/Width/Height）。10窓で非常に縦長、525幅でスクロール量が多い | `MainWindow.xaml:700-704` |
| C | グループヘッダーのサイズ入力が `Text="800"/"600"` 固定で実値と無関係 | `MainWindow.xaml:666-676` |
| D | **テーマの真実が3つ**: 起動時にOSテーマ適用（App）、直後に保存テーマ適用（MainWindow）、さらに `UserPreferenceChanged(General)` でOSテーマへ上書き → 手動選択が勝手に戻る。`App.ChangeTheme` と `ThemeService.ApplyTheme` の2系統も併存 | `App.xaml.cs:56-105`, `MainWindow.xaml.cs:122-125` |
| E | 既定ホットキー `Ctrl+Alt+↑/↓` はIntelグラフィック等の画面回転と競合しやすい（1409の原因候補）。競合は記録されるが Settings 上で個別に見えない | `ApplicationSettings.cs:40-44`, `HotkeyService.cs:140-154` |
| F | ×ボタン＝終了。トレイ格納は専用ボタンのみ。常駐ツールなのに「閉じるでトレイへ」「Windows起動時に開始」がない | `MainWindow.xaml.cs:426,694` |
| G | クリックスルーにしたウィンドウを戻す手段がアプリ画面内のみ（トレイ・緊急解除なし） | トレイメニュー `MainWindow.xaml.cs:278-317` |
| H | 2秒ポーリングで全ウィンドウに4種のWin32読取 + `FilteredWindows` を毎回再生成 | `MainViewModel.cs:214-304` |
| I | UI言語の混在（大半英語、Layouts のツールチップは日本語） | `MainWindow.xaml:954-955,1029` |
| J | 未処理例外でスタックトレース付き MessageBox | `App.xaml.cs:107-138` |
| K | リポジトリ直下に旧版zipを Git 管理、HANDOVER後半に .NET 9 時代の古い記述 | `git ls-files`, `HANDOVER.md:133-` |

## 推奨ロードマップ

### Phase 1: 信頼性・UX 基礎修正（小〜中、最優先）— 完了 2026-12-13
既存構造を変えずに「分かりにくさ」を潰す。

1. **選択状態の可視化（A）**: TreeViewItem の `IsSelected` トリガーを `SelectedItemColor` 系テーマブラシ＋左アクセントバーに変更。上段 ListView と同じ色言語にする。Dark/Light 両テーマに新キーを追加（`Themes/DarkTheme.xaml`, `LightTheme.xaml`）。
2. **テーマ設定を1本化（D）**: `ApplicationSettings.Theme` を `System | Light | Dark` の3値に拡張（既存値 "Dark"/"Light" はそのまま読める）。`System` のときだけ `UserPreferenceChanged` に追従。`App.ChangeTheme` を `ThemeService` に統合し、タイトルバーのトグルと Settings のボタンを同じ経路に。
3. **ホットキーの状態表示と安全な既定値（E）**: `HotkeyService.LastRegistrationErrors` を設定行ごとの状態（登録済 / 競合 / 無効）として Settings に表示。既定値を `Ctrl+Alt+Shift+↑/↓` 等の衝突しにくい組に変更（既存保存値は変えない）。
4. **グループのサイズ入力を実値ベースに（C）**: 先頭ウィンドウの実サイズ、または既存 `IntegerEditor` を流用。
5. **言語の統一（I）とエラー表示（J）**: UI文言は英語に統一（日本語化は Phase 4 でリソース化）。例外ダイアログは要約＋ログファイルの場所を表示し、スタックトレースはログへ（`LoggingService` を利用）。

### Phase 2: 画面構成の洗練（中、UI/UX の本丸）— 完了 2026-12-13

1. **ウィンドウ行のコンパクト化＋インスペクタ（B）**  
   - ツリーの各ウィンドウ行は「アイコン／タイトル／不透明度ミニスライダー＋%／📌／クリックスルー／🔗」の1行に。  
   - Width/Height/数値入力など詳細は **選択中の1件だけ** 下部（または右側、幅に応じて）の「インスペクタ」パネルに表示。既存 `IntegerEditor` と `WindowValueRequested` をそのまま再利用。  
   - 効果: 525幅でも一覧性が大幅に上がり、「選択＝操作対象」が一致する。
2. **上段リストと下段ツリーの役割整理**: 上段は「検索（クイックジャンプ）」に特化して高さを縮め、Enter で下段の該当行を選択・インスペクタ表示（既存 `RevealWindowControls` を活用）。
3. **グループヘッダーの整理**: 常時表示はグループ名・件数・Actual透明度・🔗・▣のみ。透明度設定とサイズは「…」展開（または選択時インスペクタ）へ。
4. **操作結果のトースト＋履歴**: 1行ステータス＋ツールチップ詳細を、数秒表示のトースト（失敗件数はクリックで詳細）と、直近N件の「操作履歴」パネルに。削除Undoもトーストから実行可能に。
5. **空状態・初回ガイド**: 未選択時のインスペクタに「ウィンドウを選択してください」と主要操作のヒントを表示。

### Phase 3: 常駐ツールとしての完成度（小〜中）— 完了 2026-12-13

1. **閉じる動作の選択（F）**: Settings に「×でトレイへ格納」「Windows起動時に開始（HKCU\…\Run）」「最小化状態で起動」。
2. **クリックスルー緊急解除（G）**: トレイに「Release all click-through」「Reset all to 100%」、および既定ホットキー（例 `Ctrl+Alt+Shift+Esc` 相当の衝突しにくいもの）を追加。
3. **イベント駆動の一覧更新（H）**: `LinkedDragService` の WinEventHook 実装パターンを流用し、`EVENT_OBJECT_CREATE/DESTROY/NAMECHANGE/SYSTEM_FOREGROUND` で差分更新。ポーリングは 5〜10秒のフォールバックへ。

### Phase 4: 新機能提案（価値の高い順）

| 優先 | 機能 | 内容と再利用できる既存資産 |
|---|---|---|
| ★★★ | **自動適用ルール** | プリセットに「新しいウィンドウ出現時に自動適用」フラグ。`PresetService.MatchesTargetFilter` と `RefreshWindowList` の新規ウィンドウ検出をそのまま利用。例: 「Discordは常に80%・最前面」 |
| ★★★ | **フォーカス追従の透明度（Focus Fade）** | 非アクティブ窓を指定%に、アクティブになったら100%へ。対象はグループ／ルール単位。前景ウィンドウ取得は既存 `GetForegroundWindow` |
| ★★ | **ピーク（一時不透明化）** | ホットキー押下中だけ対象を100%にする／マウスホバーで不透明。透明化した資料ウィンドウを一瞬読むユースケース |
| ★★ | **分割配置の拡張** | 比率指定（60/40 等）、N×M グリッド、配置先モニターの選択。`SplitArrangementService` の整数境界計算を拡張 |
| ★★ | **コマンドパレット** | グローバルホットキーで小窓を出し「ウィンドウ名＋操作」（例 `chrome 70`）を入力して即適用。検索→操作フローの延長 |
| ★ | **モニター構成変更時のレイアウト自動復元** | `SystemEvents.DisplaySettingsChanged` を契機に、紐付けたレイアウトを復元（既存のモニター補正を利用） |
| ★ | **設定のエクスポート／インポート** | presets/layouts/groups/settings をまとめて1 JSON に。PC移行・バックアップ用 |
| ★ | **日本語UI** | 文言を `.resx` 化し英日切替 |

### Phase 5: リリースと文書整理（K）— 文書・zip 整理は完了 2026-12-13、master 統合とタグは本人の指示待ち

- 旧 zip を Git 管理から外し（`git rm --cached` + `.gitignore`）、GitHub Releases の配布へ一本化。
- HANDOVER の 2024 年記述を「履歴」へ移し、ROADMAP を本計画の Phase 構成で更新。
- Phase 1〜3 完了時点で `v2.4.0` タグ → 既存 `release.yml` で配布。

## 推奨着手順

**Phase 1 → Phase 2-1/2-2（インスペクタ）→ Phase 3-1/3-2 → リリース v2.4 → Phase 4（自動適用ルール、Focus Fade から）**

理由: Phase 1 はリスクが小さく、HANDOVER の未確認事項（ホットキー1409）にも直接効く。Phase 2 のインスペクタは最大の UX 改善で、Phase 4 の新機能 UI（ルール設定など）を置く場所にもなる。

## 主な変更対象ファイル

- `WindowSlu/MainWindow.xaml` / `MainWindow.xaml.cs`（ツリーテンプレート、インスペクタ、トレイメニュー、Settings）
- `WindowSlu/ViewModels/MainViewModel.cs`（選択・インスペクタ用プロパティ、イベント駆動更新）
- `WindowSlu/App.xaml.cs`, `WindowSlu/Services/ThemeService.cs`, `Themes/*.xaml`（テーマ統合・選択色）
- `WindowSlu/Models/ApplicationSettings.cs`（Theme 3値、トレイ/起動設定、既定ホットキー）
- `WindowSlu/Services/HotkeyService.cs`（設定行ごとの登録状態）
- Phase 4: `Models/WindowPreset.cs`, `Services/PresetService.cs`, `Services/SplitArrangementService.cs`

再利用: `Controls/IntegerEditor`（インスペクタの数値入力）、`LinkedDragService` の WinEventHook 実装、`JsonFileStore`（置換保存・.bak）、`PresetService.MatchesTargetFilter`、`RevealWindowControls`。

## 検証方法

- この環境（Linux）には dotnet / Windows がないため、ビルド・テストは **GitHub Actions `ci.yml`（windows-latest, `dotnet test -c Release`）** で確認。作業ブランチへ push すると PR なしでも検証できるよう、必要なら ci.yml の push 対象にブランチを追加する（要相談）。
- 各 Phase で既存テストの流儀（`UiImprovementScenarios.cs`, `UiFollowupScenarios.cs` の隔離ホスト・専用HWND）に沿って回帰テストを追加:
  - テーマ: System/Light/Dark の保存・再読込と OS 変更イベント時の挙動
  - 選択色: TreeViewItem 選択時の背景が Transparent でないこと
  - ホットキー: 競合時に該当行が「競合」表示になること（`IHotkeyPlatform` のフェイク）
  - インスペクタ: 選択切替で対象が変わり、値適用が選択ウィンドウだけに効くこと
- 実機確認（ユーザーの Windows 環境）: 525×700 / 800×700 の Dark/Light 描画、通常起動でのホットキー登録状態、トレイ格納・緊急解除。
