# WindowSlu の操作を一つの窓に集める

Label: wayfinder:map

## Destination

一覧とカーソル下の一枚から迷わず操作できるようにし、通常起動版の画面と専用の試験窓で確認する。

## Notes

本人指定により実装・動作確認まで含む。wayfinder、grilling、domain-modeling を使用。採否は本人が決める。
対象窓は一つのハンドル、アプリは複数の窓を持ちうる。自動グループと本人が作る手動グループを区別する。
[既存計画](../../ROADMAP.md)と[通常入口](../../docs/LOCAL_REVIEW.md)を参照。

## Decisions so far

- [同じ窓の操作をどこに一度だけ出すか](issues/01-controls.md) 本人が一列案を採用。
- [カーソル下の一枚をいつ固定し、いつ閉じるか](issues/02-target.md) 本人指定で長押しを既定にし、1回押す方式も選択可能。
- [位置とサイズをいつまで記憶するか](issues/03-position.md) 本人指定で再起動後も手動復元。
- [通常入口とウィンドウ枠の不一致をどう判定するか](issues/04-desktop.md) 通常版でアイコン、辺の反応、復元、最大化を確認。

## Not yet specified

未決事項なし。[操作方法](../../README.md)を参照。製品版 eca7184 の Release 試験は110件合格。異なる倍率を組み合わせた実機確認は未実施。

## Out of scope

公開リリース、他アプリへの一括自動適用。
