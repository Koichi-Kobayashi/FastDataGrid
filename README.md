# FastDataGrid

FastDataGrid は .NET 10 と .NET 11 に対応する Windows 向けの WPF データグリッドです。固定行高の一覧、行選択、列ヘッダーからのソートを提供し、標準 `DataGrid` の仮想化とコンテナー再利用を有効にした構成と比較します。ライブラリは WPF のみを参照します。

標準 `DataGrid` は表示範囲に行、セル、ヘッダー、テキスト要素を生成し、仮想化パネルがそれらを再利用します。FastDataGrid は一つの描画面で表示範囲の文字列と画像を描き、外側の `ScrollViewer` がスクロールバーを提供します。UI Automation の論理要素は問い合わせに応じて生成します。

## 使い方

WPF の .NET 10 または .NET 11 プロジェクトから NuGet パッケージ `FastDataGrid` を参照します。NuGet はアプリのターゲットに対応する DLL を選択します。ソースを使う場合は `src/FastDataGrid/FastDataGrid.csproj` を参照してください。名前空間と列を宣言し、有限の表示領域を与えてください。行データを `IList` または `IReadOnlyList<T>` で渡すと、インデックスで直接アクセスします。

```xml
<fast:FastDataGrid
    xmlns:fast="clr-namespace:FastDataGrid;assembly=FastDataGrid"
    ItemsSource="{Binding Items}"
    SelectedItem="{Binding SelectedFile}"
    SelectionMode="Extended"
    AutomationProperties.AutomationId="Files"
    AutomationProperties.Name="ファイル一覧"
    RowHeight="28">
    <fast:FastDataGrid.Columns>
        <fast:FastDataGridImageColumn Header="アイコン" Width="48"
            AutomationId="icon" Binding="{Binding Icon}" ImageName="ファイル" />
        <fast:FastDataGridTextColumn Header="名前" Width="250"
            AutomationId="name" Binding="{Binding Name}" />
        <fast:FastDataGridTextColumn Header="更新日時" Width="160"
            AutomationId="modified" Binding="{Binding Modified, StringFormat=yyyy/MM/dd}" />
    </fast:FastDataGrid.Columns>
</fast:FastDataGrid>
```

画像列の値は WPF の `ImageSource` です。表示範囲のルート項目について `INotifyPropertyChanged` を監視します。列幅は DIP 単位で、ヘッダー右端のドラッグまたは `Columns[i].Width` で変更できます。ヘッダー右端の境界をダブルクリックすると、見出しと表示中のセルに合わせて幅を調整します。ドラッグとダブルクリックによる幅変更は `CanUserResizeColumns="False"` で無効にできます。セルの座標からの特定には `HitTestCell`、インデックスを指定した表示には `ScrollIntoView` を使用できます。左右キーは横スクロール、上下と PageUp / PageDown、Home / End は行移動と選択に使います。

ヘッダーの中央をドラッグすると挿入位置が線で表示され、ドロップで `Columns` の順序が変わります。表示範囲の左右端では、ドラッグ中に横へスクロールします。ユーザーによる列の並べ替えを無効にするには `CanUserReorderColumns="False"` を設定します。

配列、`List<T>`、`ObservableCollection<T>` の行型が確定している場合、単純な CLR プロパティの `int`、`long`、`double`、`decimal`、`DateTime` と各 nullable 型の列は、型付き配列にキーを保存してソートします。カスタムセレクター、文字列のカルチャー照合、型の混在には従来のソート経路を使用します。

矩形で行を選択するには、グリッドの `CanUserMarqueeSelect` と開始を許可する列の `CanStartMarqueeSelection` を有効にします。Gallery の既定の列順では、アイコン列と名前列より右の列が開始対象です。

列の並び順と幅は `CaptureColumnLayout()` で取得できます。各列に一意で安定した `AutomationId` を設定し、次回起動時に列を定義してから保存した値を `RestoreColumnLayout(...)` に渡します。復元は保存内容に対応する列の位置と幅に適用します。追加された列やIDが空欄・重複した列は現在の位置と幅を保ち、不正な幅は現在値を使います。

ダークテーマには `GridPalette.SetPalette(grid, GridPalette.Dark)` と、継承可能な `Control.ForegroundProperty` に明るいブラシを設定します。Gallery は Per-Monitor V2 を宣言し、描画面は DPI 変更時にテキストキャッシュを更新します。文字の形成とフォールバックは WPF に委ねます。

## 実行

.NET 11 SDK ではライブラリとテストを両方のターゲット向けにビルドします。.NET 10 SDK の環境では `net10.0-windows` 向けにビルドできます。

```powershell
dotnet build FastDataGrid.slnx -c Release -m:1
dotnet run -c Release --no-build --project samples/FastDataGrid.Gallery
dotnet run -c Release --no-build --project tests/FastDataGrid.Tests -f net10.0-windows
dotnet run -c Release --no-build --project tests/FastDataGrid.Tests -f net11.0-windows
dotnet run -c Release --no-build --project benchmarks/FastDataGrid.Benchmarks -- artifacts/benchmark.json
```

Gallery では標準 WPF DataGrid、セルテンプレートを簡素化した DataGrid、ListView + GridView、FastDataGrid を切り替えられます。100〜100万件、3〜1,000列、ファイル一覧・業務データ、テーマ、行高、行追加・削除、差し替え、一括 Reset を試せます。FastDataGrid の列順と列幅はデータセットと列数ごとに保存し、次回起動時に復元します。保存先は `%LocalAppData%\FastDataGrid.Gallery\column-layouts.json` です。計測ボタンは準備済みコレクションの差し替えから WPF の描画コールバックと入力キュー到達までを表示します。

![FastDataGrid Gallery](docs/gallery.png)

## ドキュメント

[インストールと使い方](docs/nuget-readme.md) に、WPF プロジェクトで一覧を表示する例があります。API リファレンスを生成するには、リポジトリのルートで次のコマンドを実行します。ブラウザーで `artifacts/docfx/site/index.html` を開きます。

```powershell
dotnet build src/FastDataGrid/FastDataGrid.csproj -c Release
dotnet tool restore
dotnet docfx metadata docfx.json
dotnet docfx build docfx.json
```

## NuGet パッケージの作成

.NET 11 SDK を使い、リポジトリのルートで次のコマンドを実行します。

```powershell
dotnet pack src/FastDataGrid/FastDataGrid.csproj -c Release -m:1 -o artifacts/nuget
```

パッケージのバージョンは [Directory.Build.props](Directory.Build.props) の `Version` で設定します。生成された `FastDataGrid.<バージョン>.nupkg` は `artifacts/nuget/` に出力され、`net10.0-windows` と `net11.0-windows` 向けの DLL と XML ドキュメントを含みます。

## 結果と設計

Phase 1 の100万行・7列の比較では、最適化 DataGrid に対して初回公開は265.0 → 52.2 ms、Visual 数は1,045 → 43でした。

その後のスクロール描画改善では、同じ100万行・7列の旧方式との比較で、描画間隔 p95 は13.54 → 7.53 ms、16.7 msを超えた描画間隔は2,400回中49 → 15回になりました。

比較条件、実測値、再実行方法は [ベンチマーク](docs/benchmarking.md) を参照してください。

- [アーキテクチャ](docs/architecture.md) · [描画](docs/rendering.md) · [仮想化](docs/virtualization.md)
- [バインディング](docs/binding.md) · [選択](docs/selection.md) · [UI Automation](docs/automation.md)
- [Fast Explorer の調査と互換性](docs/compatibility.md) · [ロードマップ](docs/roadmap.md)

行の単一・複数選択、`SelectedItem` / `SelectedIndex` バインディング、Ctrl・Shift・Ctrl+A に対応しています。テキスト列のヘッダーをクリックすると昇順・降順が切り替わり、選択とフォーカスは同じ項目に残ります。ホストがグループ情報を渡す場合は `IFastDataGridGroupedItems` を使えます。UI Automation は Grid、GridItem、Table、TableItem、Selection、SelectionItem、ItemContainer、VirtualizedItem、Scroll、ScrollItem に対応しています。セル選択、編集、セルテンプレート、列の自動生成、可変行高は今後の範囲です。公開 API は標準 DataGrid の完全互換ではありません。[更新履歴](CHANGELOG.md)

[MIT License](LICENSE)



