# WindowSlu ロードマップ

WindowSlu は、デスクトップのウィンドウの透明度・最前面・クリックスルー・サイズと配置を、グループ・プリセット・レイアウトでまとめて扱う Windows 常駐ツール（.NET 10 / WPF）。詳細な根拠と各 Phase の内容は[開発計画](docs/DEVELOPMENT_PLAN.md)、実装・検証の記録は [HANDOVER.md](HANDOVER.md)、旧記録は [docs/HISTORY.md](docs/HISTORY.md) にある。

## 版の流れ

| 版 | 状態 | 主な内容 |
|---|---|---|
| v1.0 | 公開済み（GitHub Releases） | 初期版（ウィンドウの透明度調整） |
| v2.0 | 公開済み（GitHub Releases） | グループ化、プリセット、カスケード、連動ドラッグ |
| v2.3.x | 公開済み（最新 v2.3.3） | プリセットのホットキー・条件付き適用、レイアウト保存・復元、グループ編集 |
| v2.4.0 | リリース準備中（作業ブランチで Phase 1〜3 完了） | 下表 |

## v2.4.0 の内容（Phase 1〜3）

| Phase | 内容 |
|---|---|
| 1 信頼性・UX基礎 | ツリー選択の可視化、テーマの一本化（System/Light/Dark）、ホットキーの登録状態表示と既定の Ctrl+Alt+Shift 化、グループサイズの実値表示、英語統一、例外ダイアログの簡素化 |
| 2 画面構成 | 1行のウィンドウ行とインスペクタ、検索専用の上段とクイックジャンプ、グループ見出しの整理、操作結果の通知と履歴（Undo 付き）、空状態の案内 |
| 3 常駐ツール | ×でトレイへ格納・トレイで起動・Windows 起動時に開始、クリックスルーの緊急解除（トレイと Ctrl+Alt+Shift+Esc）、ウィンドウイベントによる一覧更新 |

## 次の候補（Phase 4、価値の高い順）

1. 自動適用ルール（新しいウィンドウの出現時にプリセットを適用）
2. フォーカス追従の透明度（Focus Fade）
3. ピーク（一時的に不透明にする）
4. 分割配置の拡張（比率、グリッド、配置先モニター）
5. コマンドパレット
6. モニター構成変更時のレイアウト自動復元、設定のエクスポート／インポート、日本語UI

## リリース手順

1. 作業ブランチを master へ統合する（PR の CI `ci.yml` で Release ビルドと回帰テストが通ること）。
2. master の統合コミットに `v2.4.0` タグを付けて push する。
3. `release.yml` が回帰テスト → `dotnet publish -c Release -r win-x64 --self-contained false` → `WindowSlu-v2.4.0-win-x64.zip` を作り、GitHub Release を作成する（リリースノートは自動生成）。

配布は GitHub Releases に一本化した。リポジトリには zip を置かない（`.gitignore` の `*.zip`）。v2.0.1 と v2.1 の zip は Releases に無く、Git 履歴（commit `fc6333c` で追加）にだけ残り、`git show fc6333c:WindowSlu-v2.1-GroupBulkControl.zip > file.zip` のように取り出せる。
