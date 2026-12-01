# バインディング

グリッド本体の `ItemsSource` と `RowHeight` は WPF の DependencyProperty です。列の `Binding` は値取得と表示変換の設定として読み取ります。セルに BindingExpression や表示コントロールを生成しません。

| 設定 | 対応範囲 |
| --- | --- |
| Path | public プロパティの単純な名前とドット区切り。空パスと `.` は行オブジェクト |
| Converter | `Convert`、`ConverterParameter`、`ConverterCulture`。画像列の変換結果は ImageSource |
| StringFormat | テキスト列のみ。複合書式か単一値の書式指定 |
| TargetNullValue | null の表示置換 |
| FallbackValue | Converter が UnsetValue / DoNothing を返した場合の代替値 |
| ValueSelector | コードから列にデリゲートを指定。設定時は Path より優先 |

型とプロパティ名ごとに PropertyDescriptor を列内でキャッシュします。列のキャッシュは256件で入れ替えます。ルート行のプロパティ変更を表示範囲内で弱参照により監視します。ネストしたオブジェクトが単独で変更された場合は、行のモデルから変更通知を上げてください。

Source / RelativeSource / ElementName、インデクサー、コレクションの現在項目パス、MultiBinding、PriorityBinding、検証ルール、非同期バインディング、双方向更新、既定 ICollectionView のソート・フィルター・グループ化は対象外です。表示順を変える場合は事前に整列したインデックス付きのデータを渡せます。値取得と変換は UI スレッド上で行うため、I/O を含まないアクセサーを使用してください。

