# UI Automation

`FastDataGrid.OnCreateAutomationPeer` は `FrameworkElementAutomationPeer` を返します。グリッド本体は `DataGrid`、論理要素は `DataItem`（行）、`Text`（セル）、`HeaderItem`（列ヘッダー）を公開します。ネイティブの WPF 行やセルの生成は不要です。

| 要素 | 主な属性とパターン |
| --- | --- |
| グリッド | WPF の AutomationProperties による Name、AutomationId、HelpText、LabeledBy。グリッド自身のフォーカス・有効・表示状態。Grid |
| 行 | Name、AutomationId、DataItem、可視部分の物理スクリーン座標、IsOffscreen、IsEnabled |
| セル | 省略前の表示文字列を Name に使用。AutomationId、Text、物理座標、IsOffscreen、IsEnabled。GridItem（行・列、1×1、ContainingGrid） |
| ヘッダー | ヘッダーの文字列を Name に使用。AutomationId、HeaderItem、物理座標、IsOffscreen、IsEnabled |

行・セルは Content / Control View、ヘッダーは Control View に出ます。論理要素の操作フォーカスは Phase 1 ではグリッド側が持ちます。Gallery のコントロール切り替え、件数、データセット、テーマ、行高、列数、更新、計測などは AutomationId と Name を設定しています。

## 識別と仮想化

グリッドの ID は `AutomationProperties.AutomationId="Files"`、列の ID は `FastDataGridColumn.AutomationId` を設定します。任意の `RowAutomationIdSelector` はモデルの不変で一意なキーを返すデリゲートです。例として行キー `abc` と列ID `name` のセルは `row-key/abc/column-key/name` です。キー部分は URI エスケープされます。キー未指定の行IDは元データの位置を使うため、ソートで表示位置が変わっても同じです。元データの挿入や削除をまたぐ自動テストには安定キーを使います。提供したキーの一意性はアプリ側の責務です。

可視ピアだけをグリッドが保持し、描画の更新とピアの作成を分けています。画面外のセルを `GridPattern.GetItem` で要求すると、標準 WPF DataGrid と同様にその表示位置へスクロールしてから要素を返します。ソート、ソースの差し替え、コレクション通知、列構成の変更後は古いピアを失効させます。安定 ID は再検索に使い、取得済みピアに依存しません。

正式な仮想プレースホルダーには `IVirtualizedItemProvider.Realize` が必要です。`ItemContainer` と `VirtualizedItem` は後続フェーズで提供予定です。Table、Selection、Scroll、ScrollItem、Value、Invoke のパターンと個別の構造・値変更イベントも今後の対象です。

- [WPF 標準 DataGridAutomationPeer](https://github.com/dotnet/wpf/blob/v10.0.0/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Automation/Peers/DataGridAutomationPeer.cs)
- [UIA ItemContainer パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingitemcontainer)
- [UIA 仮想項目パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingvirtualizeditem)
- [UIA 仮想化ガイド](https://learn.microsoft.com/windows/win32/winauto/uiauto-workingwithvirtualizeditems)

## 外部クライアント

`FastDataGrid.Tests` は実際に表示した WPF ウィンドウと、別プロセスの Windows UI Automation クライアントを使用します。Gallery のウィンドウハンドルが取得できるクライアントでは、同じ方法で要素を検索できます。

```csharp
var window = AutomationElement.FromHandle(galleryHwnd);
var grid = window.FindFirst(TreeScope.Descendants,
    new PropertyCondition(AutomationElement.AutomationIdProperty, "GalleryGrid"));
var pattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
Console.WriteLine(pattern.GetItem(0, 1).Current.Name);
```

Gallery のボタンと計測結果は次のコマンドで検証できます。

```powershell
dotnet run -c Release --no-build --project tests/FastDataGrid.Tests -- --gallery samples/FastDataGrid.Gallery/bin/Release/net10.0-windows/FastDataGrid.Gallery.exe
```

Friendly のインプロセス経路なら `RowCount`、`Columns`、`ScrollIntoView`、`HitTestCell` をドライバーから操作できます。UIA 経路はウィンドウハンドルから論理要素を探します。Accessibility Insights、Inspect.exe、FlaUI、Friendly および Narrator での互換性確認は残っています。多モニター間の DPI 切り替えは未検証です。UIA クライアントの有無による実測の詳細は [ベンチマーク](benchmarking.md) を参照してください。



