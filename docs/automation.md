# UI Automation

`FastDataGrid.OnCreateAutomationPeer` は `FrameworkElementAutomationPeer` を返します。グリッド本体は `DataGrid`、論理要素は `DataItem`（行）、`Text`（セル）、`HeaderItem`（列ヘッダー）を公開します。ネイティブの WPF 行やセルの生成は不要です。

| 要素 | 主な属性とパターン |
| --- | --- |
| グリッド | WPF の AutomationProperties による Name、AutomationId、HelpText、LabeledBy。グリッド自身のフォーカス・有効・表示状態。Grid、Table、Selection、ItemContainer、Scroll |
| 行 | Name、AutomationId、DataItem、可視部分の物理スクリーン座標、IsOffscreen、IsEnabled。SelectionItem、ScrollItem |
| 仮想行 | ItemContainer から取得。行の実体化に使う VirtualizedItem |
| セル | 省略前の表示文字列を Name に使用。AutomationId、Text、物理座標、IsOffscreen、IsEnabled。GridItem（行・列、1×1、ContainingGrid）、TableItem |
| ヘッダー | Header の配下に列ごとの HeaderItem を公開。ヘッダーの文字列を Name に使用。AutomationId、物理座標、IsOffscreen、IsEnabled |

行・セルは Content / Control View、可視ヘッダーは Control View に出ます。論理要素の操作フォーカスはグリッド側が持ちます。Gallery のコントロール切り替え、件数、データセット、テーマ、行高、列数、更新、計測などは AutomationId と Name を設定しています。

## 識別と仮想化

グリッドの ID は `AutomationProperties.AutomationId="Files"`、列の ID は `FastDataGridColumn.AutomationId` を設定します。任意の `RowAutomationIdSelector` はモデルの不変で一意なキーを返すデリゲートです。例として行キー `abc` と列ID `name` のセルは `row-key/abc/column-key/name` です。キー部分は URI エスケープされます。キー未指定の行IDは元データの位置を使うため、ソートで表示位置が変わっても同じです。元データの挿入や削除をまたぐ自動テストには安定キーを使います。提供したキーの一意性はアプリ側の責務です。

グリッドは可視範囲のピアと、検索で取得した仮想行のピアを最大1件保持します。仮想行は Raw View に置かれます。画面外のセルを `GridPattern.GetItem` で要求すると、標準 WPF DataGrid と同様にその表示位置へスクロールしてから要素を返します。ソート、ソースの差し替え、コレクション通知、列構成の変更後は安定 ID で行を再取得します。

`ItemContainerPattern.FindItemByProperty()` は表示順に `AutomationId`、`Name`、`SelectionItemPattern.IsSelectedProperty` で行を検索します。プロパティに `null` を指定すると次の行を取得します。検索中のスクロール位置は維持されます。画面外の結果は仮想行として返り、`VirtualizedItemPattern.Realize()` を呼ぶとその行がスクロール表示され、同じ要素で選択やセルの参照ができます。別の行を取得する前に必要な仮想行を実体化してください。

既定の行 ID は元データの位置から直接検索できます。カスタムキーを使う場合は、`RowAutomationIdLookup` にエスケープ前のキーから現在の元データの位置（未検出は `-1`）を返すデリゲートを設定できます。デリゲートを省略すると検索キーを一度デコードし、表示順に元のキーと照合します。Value、Invoke のパターンと個別の構造・値変更イベントは今後の対象です。

- [WPF 標準 DataGridAutomationPeer](https://github.com/dotnet/wpf/blob/v10.0.0/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Automation/Peers/DataGridAutomationPeer.cs)
- [UIA ItemContainer パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingitemcontainer)
- [UIA 仮想項目パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingvirtualizeditem)
- [UIA 仮想化ガイド](https://learn.microsoft.com/windows/win32/winauto/uiauto-workingwithvirtualizeditems)

## 表と列見出し

`TablePattern.Current.GetColumnHeaders()` は現在の列順で全列の見出しを返します。各セルの `TableItemPattern.Current.GetColumnHeaderItems()` は対応する列見出しを1件返し、列を並べ替えた場合は新しい列位置に対応します。行見出しは空配列で、表の主方向は `RowMajor` です。

画面外の見出しは要求された時点で Raw View に追加され、見出しの取得でスクロール位置は変わりません。見出しの参照に必要なピア数は列数に応じ、行とセルの描画は表示範囲に限られます。

- [UIA Table パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingtable)
- [UIA TableItem プロバイダー](https://learn.microsoft.com/windows/win32/api/uiautomationcore/nn-uiautomationcore-itableitemprovider)

Windows 11 の Narrator で、Gallery のファイル一覧（1,000行・100列）を確認しました。`Ctrl+Alt+Home` で先頭セルへ移動し、`Ctrl+Alt+→` で「名前 / Name」と「更新日時」のセルに移動すると、セル値と列見出しが読み上げられました。`Ctrl+Alt+Shift+↑` による列見出しの単独読み上げも、Narrator のスピーチの要約で確認しました。 [Narrator の表操作](https://support.microsoft.com/en-us/accessibility/windows/narrator/welcome-to-the-new-standard-keyboard-layout-for-narrator)

## スクロール

`ScrollPattern` から縦横の位置と表示割合を取得できます。`SetScrollPercent()` の位置指定は0〜100で、維持する軸には `ScrollPattern.NoScroll` を渡します。`Scroll()` の小さい移動は縦が1行、横が32 DIPで、大きい移動は各軸の表示範囲1ページ分です。スクロールできない軸の位置は `NoScroll`、表示割合は100です。横位置は読み方向に従い、右から左へ表示する場合の100は左端です。

取得済みの行は `ScrollItemPattern.ScrollIntoView()` で再表示できます。横位置と行選択は維持されます。検索で得た仮想行は `VirtualizedItemPattern.Realize()` で表示でき、実体化後は `ScrollItemPattern` も取得できます。

- [UIA Scroll パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingscroll)
- [UIA ScrollItem パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingscrollitem)

## 行選択

`SelectionPattern` の `CanSelectMultiple` はグリッドの `SelectionMode` に従い、`IsSelectionRequired` は false です。`GetSelection()` は表示範囲内の選択済み行を表示順に返します。画面外に選択が残っている場合でも結果が空になることがあります。アプリ内から選択総数が必要な場合は `FastDataGrid.SelectedItems.Count` を参照できます。

各行の `SelectionItemPattern` は `IsSelected`、`SelectionContainer`、`Select()`、`AddToSelection()`、`RemoveFromSelection()` に対応します。単一選択モードで別の行が選択済みの場合、`AddToSelection()` は失敗します。`Select()` で現在の選択を置き換えられます。選択操作はスクロール位置を変えません。画面外の選択済み行を探すには `ItemContainerPattern` を使います。

可視行の単独変更では要素選択・追加・解除イベントを発行します。全件選択や範囲変更ではコンテナーの無効化イベントでまとめて通知します。ソート後は安定した AutomationId で行を再取得できます。ソート前に取得した行ピアは操作を拒否します。

100万行の全件選択を使った別プロセスのテストでは、`GetSelection()` の応答数が可視行数に一致すること、データアクセスが表示範囲に限られること、選択イベントが届くことを確認しました。

- [UIA Selection パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingselection)
- [UIA SelectionItem パターン](https://learn.microsoft.com/windows/win32/winauto/uiauto-implementingselectionitem)

## 外部クライアント

グリッドが表示ツリーから外れると、公開済みの行・セル・仮想行などのプロバイダーを切断します。閉じたグリッドの要素を操作すると `ElementNotAvailableException` が返ります。グリッドを再表示した場合は、表示ツリーから要素を取得し直します。別プロセスのクライアントが要素とパターンを保持したまま30回開閉し、閉じたグリッドが全件回収されることを確認しています。[UiaDisconnectProvider](https://learn.microsoft.com/windows/win32/api/uiautomationcoreapi/nf-uiautomationcoreapi-uiadisconnectprovider)

`FastDataGrid.Tests` は実際に表示した WPF ウィンドウと、別プロセスの Windows UI Automation クライアントを使用します。Gallery のウィンドウハンドルが取得できるクライアントでは、同じ方法で要素を検索できます。

```csharp
var window = AutomationElement.FromHandle(galleryHwnd);
var grid = window.FindFirst(TreeScope.Descendants,
    new PropertyCondition(AutomationElement.AutomationIdProperty, "GalleryGrid"));
var pattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
Console.WriteLine(pattern.GetItem(0, 1).Current.Name);
```

```csharp
var container = (ItemContainerPattern)grid.GetCurrentPattern(ItemContainerPattern.Pattern);
var row = container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row/999");
if (row is not null)
{
    if (row.TryGetCurrentPattern(VirtualizedItemPattern.Pattern, out var virtualized))
        ((VirtualizedItemPattern)virtualized).Realize();
    ((SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
}
```

Gallery のボタンと計測結果は次のコマンドで検証できます。

```powershell
dotnet run -c Release --no-build --project tests/FastDataGrid.Tests -- --gallery samples/FastDataGrid.Gallery/bin/Release/net10.0-windows/FastDataGrid.Gallery.exe
```

Friendly のインプロセス経路なら `RowCount`、`Columns`、`ScrollIntoView`、`HitTestCell` をドライバーから操作できます。UIA 経路はウィンドウハンドルから論理要素を探します。Accessibility Insights、Inspect.exe、FlaUI、Friendly での互換性、多モニター間の DPI 切り替えは今後の確認項目です。UIA クライアントの有無による実測の詳細は [ベンチマーク](benchmarking.md) を参照してください。



