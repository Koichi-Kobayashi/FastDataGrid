# 描画

公開コントロールの既定は `FrameworkElement.OnRender` です。表示範囲の背景を矩形、アイコンを `DrawImage`、文字を `FormattedText` と `DrawText` で描画します。キャッシュは整形済みの DrawingGroup を最大4,096件保持します。2,048文字を超える文字列は保持せず、書体・DPI・ブラシ・テーマ・言語・文字方向・整形モードが変わると入れ替えます。色などが固定されている場合に DrawingGroup を Freeze します。

| 方式 | Phase 1 での扱い |
| --- | --- |
| OnRender | 既定。描画面一つで完結し、Visual と更新状態を少なく保てる |
| ヘッダー・本文の DrawingVisual | 同じ文字描画とジオメトリで動く計測用実装。二つの Visual を保持し、スクロール時はそれぞれの描画命令を積み直す |
| 行単位の DrawingVisual プール | 次の比較候補。再利用により行の描画コストを減らせる可能性がある。列幅・DPI・横スクロール・行データ更新の無効化が追加で必要 |
| GlyphRun の直接生成 | 性能候補。正しい文字形成・フォールバック・双方向処理・クラスタの省略が前提。直接グリフを引く実装は見送った |
| TextFormatter | 行組版や複数ランを細かく制御する候補。単一行の省略に必要な設定は FormattedText で表現できるため、実装比較は今後の範囲 |

`DrawText` と `FormattedText` は同じ描画経路の API です。PoC では GlyphRun 手組みおよび TextFormatter 個別実装のベンチマークは行っていません。文字列は単一行・末尾省略とし、サロゲートや異体字セレクターを手作業で切り詰めません。IVS・SVS の字形や絵文字の描画は、インストール済みフォントと WPF のレンダリングに従います。検体の描画と文字列取得を検証しましたが、すべての字形の正しさとカラー絵文字は追加評価が必要です。

- [WPF のテキスト描画性能](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/optimizing-performance-text)
- [WPF の TextFormatter](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/advanced-text-formatting)

