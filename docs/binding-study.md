# FastDataGrid のデータバインディング高速化調査

## 調査結果と採用案

XAML は既存の `Binding="{Binding FileName}"` を維持する。一般的な CLR プロパティについて、内部で行の実行時型とパスごとにアクセサーを再利用する案を第一候補とする。最初の候補は `MethodInfo.CreateDelegate`。100万行の値取得では現行の約5.4倍だった。WPF 画面では、現行の FastDataGrid 自体が標準 DataGrid より軽量だったが、アクセサー交換による初回描画やスクロールの改善は、今回の条件では安定して確認できなかった。全行のキーを読むソートなど、取得回数の多い処理を次の実装判断に使う。

## 1. 現行実装と標準 WPF の違い

- `ItemsSource` は WPF の依存関係プロパティで、MVVM のバインディングが働く。列の `Binding` は FastDataGrid が設定として読み取り、セルごとの `BindingExpression` は生成しない。配列、`IList`、`IReadOnlyList<T>` は索引で参照し、単なる列挙は取り込む。表示範囲だけを独自描画し、文字の描画結果は最大4,096件キャッシュする。[既存のバインディング仕様](binding.md)
- `ReadRaw` は列内にパスの分割結果と、実行時型・パスの各区間ごとの `PropertyDescriptor` を最大256件キャッシュする。読み取りのたびに区間ごとの辞書検索と `GetValue` が残り、値型は `object` 境界でボックス化する。C# で `ValueSelector` を指定するとパスより優先される。文字列への変換は表示用で、ソートキーは変換前に取り出す。[列の実装](../src/FastDataGrid/Columns.cs)
- 標準 WPF の `DataGridTextColumn` は生成・再利用される表示要素に WPF Binding を適用する。WPF 側にもパス・型に応じたアクセサーのキャッシュがあり、項目固有の記述子は一律に共有しない。画面全体の差には、要素生成、レイアウト、スタイル、描画、仮想化の実装差が含まれる。[DataGridBoundColumn](https://github.com/dotnet/wpf/blob/v10.0.0/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Controls/DataGridBoundColumn.cs) · [PropertyPathWorker](https://github.com/dotnet/wpf/blob/v10.0.0/src/Microsoft.DotNet.Wpf/src/PresentationFramework/MS/Internal/Data/PropertyPathWorker.cs) · [WPF のバインディング性能ガイド](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-data-binding)

## 2. アクセサー単体の計測

各行数について10列を計測した。列ごとにウォームアップ後の3回の中央値を出し、表には10列の中央値を載せた。単位は ns/値。標準 WPF はセル要素や通知との統合経路で比較するため、画面の試験に含めた。

| 方式 | 1,000行 | 10,000行 | 100,000行 | 1,000,000行 | 100万行での割り当て中央値 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 現行の `PropertyDescriptor` | 485.6 | 149.5 | 95.3 | 90.1 | 24 B/値 |
| パス解決を済ませた `PropertyInfo.GetValue` | 105.0 | 96.5 | 39.0 | 33.9 | 24 B/値 |
| `CreateDelegate` → `object` | 24.7 | 21.7 | 22.9 | 16.8 | 24 B/値 |
| `Expression.Compile` → `object` | 13.7 | 12.7 | 12.6 | 12.0 | 24 B/値 |
| `DynamicMethod` → `object` | 15.0 | 13.1 | 13.5 | 13.7 | 24 B/値 |
| C# 型付きラムダ → `object` | 25.9 | 37.6 | 27.9 | 14.3 | 24 B/値 |
| `CreateDelegate` → `TValue` | 15.1 | 11.3 | 7.7 | 7.3 | 0 B/値 |
| C# 型付きラムダ → `TValue` | 4.8 | 3.9 | 5.2 | 4.8 | 0 B/値 |

100万行の型別結果。割り当ては現行の平均 B/値。試作の `object` 経路でも、対象データでの割り当ては同程度だった。型付き2方式の取得は全列で 0 B/値だった。

| 型 | 現行 ns | CreateDelegate ns | Expression ns | 型付きラムダ ns | 現行 B |
| --- | ---: | ---: | ---: | ---: | ---: |
| string | 79.7 | 10.6 | 5.0 | 5.8 | 0 |
| int | 88.6 | 16.3 | 11.2 | 3.1 | 24 |
| long | 86.6 | 16.6 | 12.1 | 3.6 | 24 |
| double | 86.6 | 16.9 | 11.9 | 3.9 | 24 |
| decimal | 110.0 | 27.8 | 24.5 | 5.9 | 32 |
| DateTime | 91.5 | 19.5 | 15.3 | 5.3 | 24 |
| DateTimeOffset | 105.4 | 28.2 | 19.9 | 7.0 | 32 |
| Nullable&lt;int&gt; | 130.3 | 33.6 | 25.6 | 4.3 | 19 |
| enum | 87.2 | 16.4 | 11.6 | 3.5 | 24 |
| ネストした string | 154.4 | 15.9 | 8.0 | 6.7 | 0 |

初回の構築と最初の読み取り（1,000行の試行）。最初の文字列列はランタイム初期化の影響が大きいため個別に示す。後続9列の値は中央値。固定順で JIT や型情報を共有しており、各方式を個別プロセスで起動した場合の初期化時間とは異なる。型付き経路では C# で先にコンパイルしたラムダを使っており、ビルド時生成器の動作時間は計測していない。

| 方式 | 最初の列 ms | 後続9列 ms | 後続9列 B | 実装上の判断 |
| --- | ---: | ---: | ---: | --- |
| 現行 | 160.857 | 0.203 | 952 | 既存の記述子経路。互換性の基準 |
| キャッシュ済み Reflection | 0.782 | 0.409 | 472 | 実装が簡単。呼び出し時の反射とボックス化が残る |
| CreateDelegate | 1.226 | 0.959 | 448 | 既存 getter を呼ぶ。オープンデリゲートを作れる型・署名を判定し、例外時の代替経路を用意 |
| Expression | 23.141 | 0.887 | 5,200 | 複数区間や null 経路を合成しやすい。初回の動的コード生成と列追加時のコストを要検証 |
| DynamicMethod | 0.858 | 0.498 | 1,456 | 命令生成と署名の組合せの保守負担が大きい。今回の取得時間でも Expression を上回らなかった |
| C# ラムダ → object | 0.003 | 0.004 | 176 | 通常の C# としてコンパイル済み。値を箱詰めしないには、利用側も型付きにする必要がある |
| Source Generator | — | — | — | 生成する getter の形は型付きラムダと同等にできる。生成器、ビルド、IDE 連携は別途検証 |

## 3. WPF 画面の計測

Windows 10.0.28000、.NET 10.0.15、AMD64 Family 23 Model 104、96 DPI、WPF Render Tier 2。Release の STA ウィンドウで、同じ10列、列幅120、行高28、1080×680、en-US、準備済みの同じデータを使用した。双方とも行・列を仮想化し、文字は省略表示とした。各条件を別プロセスで計測し、コールド1回とウォーム2回を採った。置換は要素を共有する別配列。スクロールは縦16要求と、その途中の横位置変更。更新は UI スレッドで先頭の最大1万行のプロパティを変更した。

表の単位は ms。初回はソース設定から描画コールバックまで。ウォームも新規ウィンドウを開き、既存プロセスで初期化済みの状態を示す。スクロール p95 はウォーム2回のフレーム間隔をまとめた値。入力は Input 優先度のコールバックを使った指標。

| 行数 | 方式 | 初回コールド | 初回ウォーム | ソース置換 | スクロール p95 | スクロール入力最大 | 更新から入力 |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1,000 | 標準 WPF | 798.8 | 524.4 | 444.6 | 37.0 | 55.3 | 17.1 |
| | 現行 | 391.8 | 275.0 | 13.1 | 16.2 | 17.6 | 13.9 |
| | CreateDelegate | 375.3 | 278.6 | 12.5 | 17.1 | 17.8 | 13.6 |
| | 型付き整形 | 373.9 | 269.1 | 11.8 | 17.4 | 20.7 | 13.5 |
| 10,000 | 標準 WPF | 802.4 | 514.7 | 467.5 | 33.2 | 38.4 | 17.8 |
| | 現行 | 412.4 | 262.6 | 10.6 | 16.0 | 17.6 | 15.1 |
| | CreateDelegate | 379.2 | 269.6 | 10.9 | 16.4 | 16.7 | 13.5 |
| | 型付き整形 | 385.5 | 256.8 | 10.8 | 15.2 | 15.5 | 13.3 |
| 100,000 | 標準 WPF | 794.3 | 506.8 | 457.8 | 32.2 | 34.3 | 19.1 |
| | 現行 | 390.8 | 278.4 | 10.9 | 16.5 | 17.4 | 14.2 |
| | CreateDelegate | 391.2 | 276.6 | 11.8 | 17.0 | 17.6 | 13.1 |
| | 型付き整形 | 402.6 | 263.7 | 11.2 | 15.7 | 17.7 | 12.4 |
| 1,000,000 | 標準 WPF | 791.1 | 507.3 | 456.7 | 36.8 | 38.1 | 19.7 |
| | 現行 | 445.7 | 259.4 | 12.1 | 16.1 | 18.7 | 13.6 |
| | Reflection | 396.0 | 274.2 | 13.7 | 18.3 | 23.0 | 13.4 |
| | CreateDelegate | 388.7 | 264.6 | 11.2 | 15.3 | 16.7 | 13.2 |
| | Expression | 379.8 | 266.0 | 14.2 | 16.4 | 17.3 | 14.2 |
| | DynamicMethod | 386.6 | 269.3 | 15.7 | 16.6 | 18.4 | 13.2 |
| | 型付きラムダ → object | 404.4 | 276.1 | 12.3 | 17.2 | 19.6 | 12.3 |
| | 型付き整形 | 383.5 | 265.2 | 10.6 | 16.7 | 17.4 | 15.5 |

100万行のウォーム時中央値。割り当て総量と GC はウィンドウ生成前からスクロール末尾まで。保持ヒープはその区間の前後の強制 GC 後の差で、準備済みの行データを除く。CPU はプロセスの使用時間を論理1コアで換算したため、複数スレッドの描画で100%を超えうる。

| 指標 | 標準 WPF | 現行 | CreateDelegate | 型付き整形 |
| --- | ---: | ---: | ---: | ---: |
| Visual 数 | 1,498 | 43 | 43 | 43 |
| スクロール CPU（1コア = 100%） | 217% | 167% | 180% | 182% |
| スクロール UI スレッド割り当て / 要求 | 472 KiB | 220 KiB | 220 KiB | 219 KiB |
| プロセス総割り当て | 32.4 MiB | 5.8 MiB | 5.8 MiB | 5.7 MiB |
| プライベートメモリの差 | 15.6 MiB | 20.5 MiB | 20.1 MiB | 14.8 MiB |
| 保持マネージドヒープの差 | 0.46 MiB | 0.71 MiB | 0.71 MiB | 0.71 MiB |
| Gen 0 / 1 / 2 GC | 5 / 1 / 0 | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 |
| 更新の通知発行の所要時間 | 0.4 ms | 0.3 ms | 0.2 ms | 0.3 ms |
| 更新から描画コールバック | 19.6 ms | 13.5 ms | 13.2 ms | 15.4 ms |
| 更新区間のプロセス割り当て | 0.35 MiB | 0.26 MiB | 0.26 MiB | 0.25 MiB |

100万行の既に表示済みの空グリッドに初めてデータを渡してから描画まで、標準 WPF は364.9 ms、現行は65.0 ms、CreateDelegate は59.5 ms、型付き整形は60.4 ms。アクセサー構築を含むグリッド作成はウォーム時に現行0.5 ms、CreateDelegate 0.7 ms、Expression 9.5 msだった。アクセサー交換後もスクロール時の割り当てが近いことから、次に文字列生成とテキストレイアウトをプロファイルする価値がある。メモリ差のばらつきから、保持メモリ削減は立証できていない。

### 100万行のソート追試

同じ100万行を固定シードで並び替えてから、重複を含む多言語のファイル名と整数 ID を別々にソートした。実際の FastDataGrid と同じソート処理に、既存の XAML Binding に相当する設定と、`SortKeySelector` に列単位で一度だけ設定した `CreateDelegate` を渡して比較した。初回は既存の表示順を解除し、方向切り替えでは直前の順序を再利用できる状態にした。両方式の実行順を交互にし、各条件の最初の試行を除く6回を集計した。

キー取得区間は UI スレッドへの処理の譲り渡しとキー配列の生成を含む。公開と描画はどちらもソート要求を起点とし、前者は表示順確定、後者は確定後に最初に要求位置を反映した Rendering まで計測した。入力間隔は8 ms間隔を要求した DispatcherTimer の発火間隔。キー取得の互換性検証は単一 CLR 型のソートに限る。全件について順序・同値の安定性・表示と元データの索引の往復を確認し、選択項目の同一性と元データ順も検証した。

| 列 | 操作 | 方式 | キー取得 ms | 順序計算 ms | 公開 ms | 描画 ms | 入力間隔 p95 / 最大 ms | UI / プロセス割り当て MiB |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| ファイル名 | 初回 | 現行 | 333.5 | 1506.8 | 1855.4 | 1860.2 | 23.4 / 35.4 | 7.7 / 58.2 |
| | | CreateDelegate | 142.4 | 1418.6 | 1557.9 | 1563.6 | 23.5 / 31.6 | 7.7 / 58.2 |
| ファイル名 | 方向切り替え | 現行 | 324.9 | 348.9 | 666.1 | 670.4 | 22.9 / 32.1 | 7.7 / 15.3 |
| | | CreateDelegate | 144.2 | 336.9 | 480.7 | 485.8 | 21.4 / 35.5 | 7.7 / 15.3 |
| 整数 ID | 初回 | 現行 | 419.9 | 685.6 | 1139.0 | 1144.1 | 26.3 / 59.2 | 30.6 / 42.1 |
| | | CreateDelegate | 309.7 | 741.6 | 1056.1 | 1062.1 | 27.9 / 60.7 | 30.6 / 42.0 |
| 整数 ID | 方向切り替え | 現行 | 478.6 | 185.2 | 668.7 | 672.3 | 37.8 / 75.1 | 30.6 / 38.2 |
| | | CreateDelegate | 297.3 | 185.5 | 495.2 | 501.8 | 30.6 / 64.6 | 30.6 / 38.2 |

入力間隔以外は試行の中央値。割り当てはソート要求から公開までの区間。ファイル名の初回は約16%短縮、逆順切り替えは約28%短縮。整数 ID はそれぞれ約7%、約26%短縮した。入力間隔の改善は全条件で揃わず、割り当てもほぼ同じだった。整数の受け渡しには既存の `object` キー配列を使うため、ボックス化は残る。ファイル名の初回では照合キー生成と順序計算の占める割合が大きい。

### FastDataGrid 本体への適用

既存の Binding のまま、型に直接宣言された公開 CLR プロパティをソートするときに、型を確認して getter をソート要求内で使い回す。プロパティ記述子を最初に解決し、特殊な記述子、ネストしたパス、先に選んだ型と異なる行には従来の取得処理を使う。getter 自身の例外は元の例外を保持して報告し、読み取りを繰り返さない。

現在の `--binding-sort` は、公開ソートと同じ新しい取得経路を、同じビルドで従来の取得経路に切り替えた条件と比較する。`sort.json` は上記の試作結果、`sort-production.json` は本体の追試結果。

| 100万行 | 操作 | キー取得 従来 → 改善後 | 表示順の確定 従来 → 改善後 |
| --- | --- | ---: | ---: |
| ファイル名 | 初回ソート | 304 → 167 ms | 1,732 → 1,556 ms |
| ファイル名 | 方向切り替え | 309 → 166 ms | 643 → 482 ms |
| 整数 ID | 初回ソート | 393 → 313 ms | 1,048 → 923 ms |
| 整数 ID | 方向切り替え | 411 → 311 ms | 582 → 478 ms |

各条件6回の中央値。データは同じ固定シードを使用し、実行順と昇順・降順を入れ替えた。ファイル名は初回ソート全体で約10%、方向切り替えで約25%短縮した。入力間隔は改善が揃わず、全体の割り当てはほぼ同じだった。描画のアクセサー、文字列から照合キーを作る処理、FastExplorer の独自ソートはこの変更の計測対象外。

## 4. 公開 API 案

**方式 A** を標準とし、既存の XAML をそのまま利用する。列を C# で設定する必要はない。

```xml
<fast:FastDataGrid ItemsSource="{Binding Files}">
    <fast:FastDataGrid.Columns>
        <fast:FastDataGridTextColumn Header="名前" Binding="{Binding FileName}" Width="250" />
        <fast:FastDataGridTextColumn Header="サイズ" Binding="{Binding FileSize, StringFormat=N0}" />
        <fast:FastDataGridTextColumn Header="更新日時" Binding="{Binding ModifiedDate, StringFormat=g}" />
    </fast:FastDataGrid.Columns>
</fast:FastDataGrid>
```

**方式 B** の独自 `PropertyPath` は見送る。同じパスなら A と内部実装を共有できる。新しい構文には、利用者向け仕様、優先順位、デザイナー上の説明、移行手順の維持コストが生じる。

**方式 C** は C# の型安全性や値型の大量処理が必要な場合のオプションにする。現行でも `ValueSelector = static item => ((FileItem)item!).FileSize` と書ける。型付き API の候補は、ジェネリックなグリッドを要求せず列ファクトリで両型を指定する次の形。ジェネリック経路では標準書式まで `TValue` を維持し、従来の `IValueConverter` やオブジェクト型キーが必要な場合だけ変換する。

```csharp
// 将来の API 案。現在は ValueSelector を利用する。
grid.Columns.Add(FastDataGridTextColumn.Create<FileItem, long>(
    "サイズ", static item => item.FileSize, format: "N0"));
```

## 5. 内部アーキテクチャ

1. **列のバインディング解決**。設定変更時にパスとオプションを解析する。単純な CLR getter のみ、実行時のルート型とパスから呼び出し計画を作る。ネストは途中の null を扱う。動的な子型や型固有の記述子がある経路では既存の記述子実装を再利用する。
2. **値取得**。列に直近型の計画を保持し、同一型が続くときは辞書検索を省く。混在型用の辞書に上限を置き、Binding 更新やソース切り替え時に直近型を解放する。失敗結果も有界で記憶する。初回に全列・全型を走査せず、可視列または並べ替え対象で必要な時に解決する。
3. **変換と描画**。取得成功、null、解決不能を区別し、既存の変換・書式・カルチャー・フォールバックを共通の層で扱う。表示と UI Automation は同じ整形結果を使い、文字レイアウトと省略は描画側で行う。書式済みの値を全行に保持せず、既存のテキスト描画キャッシュと可視範囲の無効化を利用する。
4. **ソート・フィルター**。書式前の値を参照し、`SortKeySelector` の優先順、null 順、安定ソート、カルチャー、キャンセルを守る。型付きソートを追加する場合は `TValue[]` と比較器で評価し、混在型は現行経路を使う。フィルターは既存の絞り込み済みソースを受け入れ、ビュー構築時に表示文字列の生成を強制しない。UI スレッドでのキー取得とバックグラウンド比較の分離を維持する。

## 6. 標準 Binding との互換性

| 機能 | 現在の列 | 提案 |
| --- | --- | --- |
| 単純・読み取り専用 CLR getter、空パス | 対応 | 高速経路。空パスは行自体 |
| ネストしたプロパティ | ドットパスで値取得 | 安定した CLR パスを高速化。動的記述子は従来経路 |
| null、Nullable | null を取得可能 | 型付きは Nullable を維持。未解決との区別は互換性検証を経て導入 |
| StringFormat、Converter、CultureInfo | 列の表示用処理で対応 | 書式を共用。既存 Converter の入力、パラメーター、文化を維持 |
| TargetNullValue、FallbackValue | null の置換。FallbackValue は Converter の特殊値に適用 | WPF と挙動が異なる箇所をテスト化。既存設定の挙動を切り替える場合は移行を提供 |
| INotifyPropertyChanged | 可視行のルートのみ | 可視購読のまま。ネスト通知は区間監視を追加候補にする |
| ObservableCollection、ItemsSource の交換 | コレクション変更を監視 | 差し替え時にソース・行購読を解放。同じインデックスを新世代から読む |
| 型混在、カスタム記述子 | 実行時型ごとに TypeDescriptor を使用 | 既存記述子の意味を保つ。継承・インターフェイス・動的値を個別テスト |
| DependencyProperty | CLR ラッパーがあれば値を読める。DP 変更の一般監視は対象外 | DP 変更を監視する必要がある場合は WPF 経路。添付プロパティも別扱い |
| Source、RelativeSource、ElementName、インデクサー、現在項目、XPath、MultiBinding、PriorityBinding、IsAsync | 対象外 | 対応宣言できる要素だけ実際の WPF Binding に渡す。名前スコープや祖先が構成できない場合は診断 |
| OneTime、TwoWay、ConvertBack、検証、値の書き込み | 列に標準の更新・検証経路なし | OneTime は別経路で意味を保証。双方向と検証は可視エディターで WPF Binding を使う |

高速経路を選ぶ前に設定を検証し、解釈できない設定には開発時診断を出す。厳密な検証や WPF フォールバックは互換性確認後に導入する。標準 Binding の評価に実要素が必要な列は可視範囲だけ再利用し、対応できない設定を通常の行パスとして読み替えない。編集はアプリ側の既存のインライン編集を維持し、ライブラリで汎用編集を提供する場合も編集中のセルにエディターを載せる。列順、選択、テーマ、Gallery は既存の描画・入力層を利用する。WPF-UI に固有の依存関係は不要で、実際のテーマ切り替えを統合試験に含める。

## 7. 変更通知とライフサイクル

現状は可視行の `INotifyPropertyChanged` を弱イベントで監視する。表示外の行は、表示に入った時にその時点の値を読み直す。ルートが子の変更を転送しない場合、子の変更だけでは表示更新されない。コレクション変更は UI スレッドで扱い、ソース交換、可視範囲の移動、アンロードで購読を外す。[行購読の実装](../src/FastDataGrid/FastDataGrid.cs)

今後のネスト監視は可視行の利用中のパスに限る。共通の接頭区間を共有して参照数を持ち、親オブジェクトが差し替わった区間から下の購読を張り直す。空のプロパティ名は行全体の無効化として扱う。大量通知は行・列の変更を重複排除し、Dispatcher に保留する描画更新を一つに制限する。バックグラウンド通知は UI スレッドへの受け渡し後に内容を処理し、ソース世代の確認で古い通知を破棄する。コレクションの変更と索引の更新は UI スレッドで順序を守る。ソース交換、画面の開閉、長い連続スクロール、子の交換、外部 UIA クライアントが要素を保持する場合を回帰試験に含める。

## 8. UI Automation

既存のセル Name は共通のテキスト取得を使い、描画で省略する前の値を返す。セルの AutomationId、行の識別子、選択、仮想化検索と実体化は既存の意味を保つ。仮想行の問い合わせでは対象セルの値だけ取得し、全行ぶんの文字列や購読は生成しない。将来の `ValuePattern` は読み取り専用と編集可能を区別し、値表示と同じ取得・変換経路に接続する。値変更の Automation イベントを追加するときはリスナーの有無と可視・実体化範囲を確認し、同じセルの連続更新を集約する。今回の比較は値変更イベントや ValuePattern の新規実装を含まない。[既存の UI Automation 仕様](automation.md)

## 9. コンパイル済みバインディングと Native AOT

WinUI の `x:Bind` は既知の型を基にコードを生成する。Avalonia は XAML コンパイラーに `x:DataType` などで型情報を渡せる。WPF の XAML には既に BAML を生成する `MarkupCompilePass1/Pass2` があり、プロジェクト内の型を参照する場合は一時アセンブリも関わる。[WinUI の x:Bind](https://learn.microsoft.com/en-us/windows/apps/develop/data-binding/data-binding-in-depth) · [Avalonia XAML のコンパイル](https://docs.avaloniaui.net/docs/xaml/compilation) · [WPF の MSBuild タスク](https://learn.microsoft.com/en-us/visualstudio/msbuild/wpf-msbuild-task-reference?view=visualstudio)

まず `nameof` など型を検証できる C# 宣言から、Incremental Source Generator で型付きアクセサーを作る。次に XAML を対象にする場合は、MSBuild から対象の `Page` を明示的に `AdditionalFiles` として渡し、型・パスを照合して生成コードに登録する。既存の BAML と共存させ、将来の `ItemType="{x:Type models:FileItem}"` と `CompiledBinding="FileName"` は登録済みアクセサーを選ぶ設定にできる。未知のプロパティや非対応のパスは XAML ファイル・行付きのビルド診断にする。ローカルアセンブリの型、リンクされた XAML、条件付き項目、デザイン時ビルド、生成結果の再現性を検証する。XAML 内での候補補完と文字列パスの名前変更追従には、生成器に加えて IDE 連携が必要。[Roslyn の Incremental Source Generator](https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.cookbook.md)

静的な型付きアクセサーは実行時の IL 生成を省ける。必要な場合は `RuntimeFeature.IsDynamicCodeSupported` で動的コードを分岐し、反射経路はトリミングで getter が残る条件を明示する。描画とは別の層として AOT 互換性を検証できる。WPF 本体の Native AOT はロードマップ上の課題で、既存の `IReadOnlyList<T>` アダプターにも実行時の型構築があるため、この変更によるアプリ全体の AOT 化は対象外。[WPF ロードマップ](https://github.com/dotnet/wpf/blob/main/roadmap.md) · [.NET Native AOT の制限](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/?tabs=windows)

## 10. 実装順と検証範囲

1. 単純な getter 向けの高速経路をソートで適用済み。型混在・カスタム記述子・ネスト・選択と順序を検証し、100万行の計測を再実行した。今後はアプリで独自ソートが使われる列も含めて、利用時の経路を確認できる。
2. 描画が主目的なら、列数と文字列の重複率、横スクロール速度を変え、文字列生成とテキスト整形を計測する。変更通知の集約は、連続する UI スレッド外通知とソース差し替えを別の負荷として評価する。
3. 型付きソートまたは型付き整形に実用上の利益が確認できた場合、C# オプションを追加する。生成器は C#、MSBuild/XAML、IDE の順に検証し、独自 XAML 構文の公開は診断と移行性まで確認して判断する。

実測は単一環境と合成データで行った。画面比較の各条件はウォーム2回。描画時刻には WPF の Rendering を使うため、画面への物理的な表示完了は測定範囲外となる。FastDataGrid はスクロール要求が描画に反映されたことを確認してコールバックを待ち、標準 WPF は共通ベンチマークの Rendering を使う。画面比較の入力最大は計測した16要求×2試行でのディスパッチャー遅延。更新負荷は単一プロパティで、更新区間個別の GC 回数、実ファイル I/O、WPF-UI の実画面、Narrator、試作経路での外部 UIA、XAML 生成器は未検証。Release のソリューションビルドと既存テストの STA ホスト内6,372項目、外部 UI Automation の回帰試験は成功した。

### 再実行

```powershell
dotnet build benchmarks/FastDataGrid.Benchmarks -c Release
$output = './artifacts/binding-study'
New-Item -ItemType Directory -Force $output | Out-Null
$exe = './benchmarks/FastDataGrid.Benchmarks/bin/Release/net10.0-windows/FastDataGrid.Benchmarks.exe'
& $exe --binding-access "$output/access.json"
if ($LASTEXITCODE) { throw 'Binding access benchmark failed.' }
& $exe --binding-sort "$output/sort-production.json"
if ($LASTEXITCODE) { throw 'Binding sort benchmark failed.' }
$modes = 'Wpf', 'Current', 'Reflection', 'CreateDelegate', 'Expression', 'TypedBoxed', 'TypedText', 'DynamicMethod'
foreach ($rows in 1000, 10000, 100000, 1000000) {
    foreach ($mode in $modes) {
        & $exe --binding-ui-worker $mode $rows "$output/$rows-$mode.json"
        if ($LASTEXITCODE) { throw "Binding UI benchmark failed for $rows / $mode." }
    }
}
```

計測の JSON は `artifacts/binding-study` に出力される。型別の生データと、全32条件のフレーム分布、メモリ、GC、更新結果を収録している。
