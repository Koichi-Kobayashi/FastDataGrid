# 描画

公開コントロールは `FrameworkElement.OnRender` で表示面を構成し、スクロール時は行とヘッダーの `DrawingGroup` を更新します。可視行が重なるときは共通部分の描画結果を再利用し、表示に入った行だけセル値を取得して描きます。行・列の可視範囲が変わらない場合は位置を変えるだけです。縦スクロール中はヘッダーの描画結果を再利用します。

ピクセルスクロールの更新は Dispatcher の Render 優先度でまとめ、最後のオフセットを適用します。ヘッダーと選択背景は独立して更新されます。セル値、列やビューポートの変更時は描画内容を更新し、保持する行の描画は表示範囲に限定します。可視列が変わったときも行の描画を作り直します。

`Background`、`HeaderBackground`、`SeparatorBrush` で `GridPalette` の色を個別に上書きできます。`SelectionBackground`、`FocusBorderBrush`、`MarqueeBackground` は選択の塗り、フォーカスと矩形の枠、矩形の塗りを指定します。各プロパティには `DynamicResource` が使えます。選択用の色を変えると、描画中の矩形を含めて選択レイヤーを更新します。

`RowHoverBackground` を設定すると、マウスポインターの下にある未選択の行全体を塗ります。ポインターの移動では背景だけを更新し、行のテキストや画像の描画を再利用します。

一覧本文の罫線は `GridLinesVisibility` で横線・縦線を選び、`HorizontalGridLinesBrush` と `VerticalGridLinesBrush` で色を指定します。既定では本文の罫線を表示せず、ヘッダー内の区切りは `ShowHeaderColumnSeparators` で制御できます。テキスト列は `LeadingImageSelector` と `LeadingImageSize` で名前などの文字の前に画像を表示できます。編集欄を置くときは `GetVisibleCellTextBounds` で画像部分を除いた範囲を取得できます。

アプリ側で一覧をソートする場合は、`Sorting` で要求を受け取り、処理したら `Handled` を設定します。`SetSortIndicator` は外部の並び順を矢印で表示し、データソースの行順には影響しません。

アイコンを `DrawImage`、文字を `FormattedText` と `DrawText` で描画します。文字キャッシュは最大4,096件を保持し、満杯になると最も古く追加された1件を置き換えます。2,048文字を超える文字列は保持せず、書体・DPI・ブラシ・テーマ・言語・文字方向・整形モードが変わると初期化します。色などが固定されている場合に文字描画の DrawingGroup を Freeze します。

文字の行高には `DrawText` が描画時に計算した値を使います。描画前の高さ測定を省き、中央揃えの位置はキャッシュする描画グループに持たせます。同じ位置で再利用するときは平行移動用の描画グループを作らず、別の列などで再利用するときは位置の差だけを適用します。[WPF 10 の FormattedText 実装](https://github.com/dotnet/wpf/blob/v10.0.0/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/FormattedText.cs#L1524-L1551)

| 方式 | 用途 |
| --- | --- |
| OnRender + 行ごとの DrawingGroup | 既定。Visual を追加せず、スクロールで重なる行の描画を再利用 |
| OnRender で本文を毎回描く | スクロール計測で `LegacyScroll` を指定した場合の比較経路 |
| ヘッダー・本文の DrawingVisual | 同じ文字描画とジオメトリで動く計測用実装。二つの Visual を保持し、スクロール時はそれぞれの描画命令を積み直す |
| GlyphRun の直接生成 | 性能候補。正しい文字形成・フォールバック・双方向処理・クラスタの省略が前提。直接グリフを引く実装は見送った |
| TextFormatter | 行組版や複数ランを細かく制御する候補。単一行の省略に必要な設定は FormattedText で表現できるため、実装比較は今後の範囲 |

`DrawText` と `FormattedText` は同じ描画経路の API です。PoC では GlyphRun 手組みおよび TextFormatter 個別実装のベンチマークは行っていません。文字列は単一行・末尾省略とし、サロゲートや異体字セレクターを手作業で切り詰めません。IVS・SVS の字形や絵文字の描画は、インストール済みフォントと WPF のレンダリングに従います。検体の描画と文字列取得を検証しましたが、すべての字形の正しさとカラー絵文字は追加評価が必要です。

- [WPF のテキスト描画性能](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/optimizing-performance-text)
- [WPF の TextFormatter](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/advanced-text-formatting)

