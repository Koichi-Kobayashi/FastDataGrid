# Fast Explorer と標準 DataGrid との互換性

Fast Explorer と DataGridPerfLab はローカルの既存コードとテスト記録を読み取り調査しました。

## Fast Explorer

`FastExplorer/Views/Pages/ExplorerPage.xaml` の `FileDataGrid` は単一ページと分割ペイン用の構成で `ViewModel.FilteredItemsView` を参照します。いずれも行・列仮想化を有効にし、`Controls/FileDataGridTemplate.xaml` のカスタムテンプレートとピクセルスクロールを利用します。名前列にはファイルアイコンと編集用 TextBox があり、各種の表示用テンプレートにはメタデータ列やタグの ItemsControl が含まれます。Chappy の矩形選択・ドラッグ＆ドロップと、`FolderSortStateBehavior` のソート状態復元が DataGrid の状態に連携しています。右クリックの対象保持や名前変更時の CurrentCell・フォーカス復元には回帰試験があります。参照箇所は `ExplorerPage.xaml` の1780行付近と3289行付近、`Tests/DataGridInteractionReport.md`、`Tests/TabDisplayRegression/README.md` です。

| 置き換え時の領域 | 必要な対応 |
| --- | --- |
| 名前・時刻・サイズ・種類 | テキスト列と表示形式。カルチャーと既存の自然順ソートの整合を評価 |
| Shell アイコン・オーバーレイ・サムネイル | 組み立て済み ImageSource を直接表示可能。非同期画像更新、サイズ変更、複数レイヤーの表示を統合試験 |
| タグ・状態・切り取り | 専用描画、行の不透明度、スタイルに相当する公開 API |
| 名前変更 | 画面上の一つのエディター、IME、ファイル操作の確定・取消、再ソート後のフォーカス |
| マウス操作 | 行・列のヒットテストはあり。矩形選択、右クリック、ドラッグ＆ドロップ、スクロール連動を実装 |
| 一覧の更新と分割 | UI スレッドで差分と Reset を受けられる。ペインごとの選択・スクロール保持には安定 ID が必要 |
| アクセシビリティ | Grid、GridItem、Table、TableItem、行選択、仮想行の検索と実体化、縦横スクロールを公開済み。編集のプロバイダーとイベントを追加 |

依頼文に記載された公開後70〜290 msは既存アプリで観測された値です。PoC のデータは準備済みで、シェル照会、タグ取得、ファイル監視およびタブ切り替えを含まないため、結果から既存アプリの時間やボトルネックを特定することはできません。

## DataGridPerfLab

.NET 6〜10 の標準 DataGrid を対象に、仮想化のオン・オフ、コレクション差し替え、通知を伴う逐次発行、`DeferRefresh`、フィルター・ソート・グループ化、ライブ整形を比較する構成でした。`MainViewModel.Rebuild` の時間はデータ生成とコレクション反映を含み、`MainWindow` の設定値は View 適用と項目変化の時間・割り当てを記録します。この PoC ではデータ準備を計測区間から分け、実際の STA ウィンドウで WPF の Rendering と入力優先度チェックポイントを採取しました。

標準 DataGrid と API・テンプレート・イベントの完全互換はありません。PoC の型は `DataGridRow` と `DataGridCell` を生成しないため、コンテナーや標準の Edit/Selection イベントを前提とするコードは移植が必要です。

