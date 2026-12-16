# WindowSlu ロードマップ

WindowSlu は、デスクトップのウィンドウの透明度・最前面・クリックスルー・サイズと配置を、グループ・プリセット・レイアウトでまとめて扱う Windows 常駐ツール（.NET 10 / WPF）。詳細な根拠と各 Phase の内容は[開発計画](docs/DEVELOPMENT_PLAN.md)、実装・検証の記録は [HANDOVER.md](HANDOVER.md)、旧記録は [docs/HISTORY.md](docs/HISTORY.md) にある。

## 版の流れ

| 版 | 状態 | 主な内容 |
|---|---|---|
| v1.0 | 公開済み（GitHub Releases） | 初期版（ウィンドウの透明度調整） |
| v2.0 | 公開済み（GitHub Releases） | グループ化、プリセット、カスケード、連動ドラッグ |
| v2.3.x | 公開済み（v2.3.3 まで） | プリセットのホットキー・条件付き適用、レイアウト保存・復元、グループ編集 |
| v2.4.0 | 公開済み（2026-12-13） | 下表 |
| v2.5.0 | 作業ブランチで実装・CI 検証（未リリース） | 下表 |

## v2.4.0 の内容（Phase 1〜3）

| Phase | 内容 |
|---|---|
| 1 信頼性・UX基礎 | ツリー選択の可視化、テーマの一本化（System/Light/Dark）、ホットキーの登録状態表示と既定の Ctrl+Alt+Shift 化、グループサイズの実値表示、英語統一、例外ダイアログの簡素化 |
| 2 画面構成 | 1行のウィンドウ行とインスペクタ、検索専用の上段とクイックジャンプ、グループ見出しの整理、操作結果の通知と履歴（Undo 付き）、空状態の案内 |
| 3 常駐ツール | ×でトレイへ格納・トレイで起動・Windows 起動時に開始、クリックスルーの緊急解除（トレイと Ctrl+Alt+Shift+Esc）、ウィンドウイベントによる一覧更新 |

## v2.5.0 の内容

| 項目 | 内容 |
|---|---|
| ディスプレイ プリセット | Display タブ・トレイ・ホットキーで、ディスプレイごとの解像度・リフレッシュレート・拡大縮小・HDR を一度に切り替える（画面ストリーミングでの接続前の切替用）。適用後の Keep/Revert 確認（15秒で自動で戻す）、Restore previous（既定 Ctrl+Alt+Shift+R、再起動後も可） |
| 最新版の固定インストール | `scripts/Install-WindowSlu.ps1` が `%LOCALAPPDATA%\Programs\WindowSlu` に配置し、スタートメニュー・デスクトップ・Windows 起動時の登録をそこへ向ける。About に版・commit・exe の場所を表示 |
| 安定化 | 単一起動（2回目の起動は既存を前面へ、`--exit` で終了依頼）、`CardBackgroundColor` の定義、作業ブランチでの CI、配布物を .NET Runtime 不要の単一 exe に |

## 次の候補（Phase 4、価値の高い順）

1. 自動適用ルール（新しいウィンドウの出現時にプリセットを適用）
2. フォーカス追従の透明度（Focus Fade）
3. ピーク（一時的に不透明にする）
4. 分割配置の拡張（比率、グリッド、配置先モニター）
5. コマンドパレット
6. モニター構成変更時のレイアウト自動復元、設定のエクスポート／インポート、日本語UI

## リリース手順

1. 手元で `dotnet test WindowSlu.Tests/WindowSlu.Tests.csproj -c Release` を通し、master へ直接 push する（PR は使わない。push 後の CI `ci.yml` の成功も確認する）。
2. master の統合コミットに版のタグ（例 `v2.5.0`、`WindowSlu.csproj` の `<Version>` と同じ）を付けて push する。
3. `release.yml` が回帰テスト → `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`（v2.5.0 から。v2.4.0 までは `--self-contained false`）→ `WindowSlu-vX.Y.Z-win-x64.zip` を作り、GitHub Release を作成する（リリースノートは自動生成）。
4. 各端末では `scripts/Install-WindowSlu.ps1 -Source Release` で最新の Release を固定の場所へ入れる。

配布は GitHub Releases に一本化した。リポジトリには zip を置かない（`.gitignore` の `*.zip`）。v2.0.1 と v2.1 の zip は Releases に無く、Git 履歴（commit `fc6333c` で追加）にだけ残り、`git show fc6333c:WindowSlu-v2.1-GroupBulkControl.zip > file.zip` のように取り出せる。
