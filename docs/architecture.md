# アーキテクチャ

`FastDataGrid` は `Decorator` を基底とする独立した WPF 要素です。一つの `ScrollViewer` と `IScrollInfo` を実装した `GridSurface` を持ちます。スクロールバーの見た目やマウスホイールには WPF の実装を利用します。固定ヘッダーと行の本文は同じピクセル単位の水平オフセットを参照します。

```text
ItemsSource → IndexedItems → GridSurface → DrawingContext
Columns     → ColumnLayout ──┘
                           └→ FastDataGridAutomationPeer → Row / Cell / Header
```

データのインデックスアクセスと描画ジオメトリを切り出しました。UI Automation は同じ可視範囲、列定義、値取得を利用します。将来の編集は別レイヤーで実体化するエディターとし、編集位置に可視セルの座標を使う設計を想定しています。

WPF 標準 DataGrid の DataGridCellsPanel は実体化すべき列のブロックを決め、列ごとにセルやヘッダーを生成・計測します。行と列を仮想化しても、表示範囲のテンプレート、バインディング、レイアウトの仕事は残ります。自動列幅では追加の計測も発生し得ます。比較ではすべて固定幅とし、標準 DataGrid にも行・列仮想化とコンテナー再利用を設定しました。

- [WPF DataGridCellsPanel](https://github.com/dotnet/wpf/blob/v10.0.0/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Controls/DataGridCellsPanel.cs)
- [WPF のコントロール性能](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/optimizing-performance-controls)
- [性能計測と描画方式の比較](benchmarking.md)

