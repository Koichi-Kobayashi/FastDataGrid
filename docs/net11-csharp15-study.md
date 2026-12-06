# FastDataGridの .NET 11／C# 15 性能・型安全性調査

2026年12月6日。調査対象は FastDataGrid の `4fd48c5d73298b34d9f24161b99d5a0f57a6d0f9`。製品コードのターゲットは `net10.0-windows`。.NET 11 は GA、C# 15 は .NET 11 SDK の `net11.0` 既定。今回の変更は報告書と独立した [PoC](../benchmarks/Net11Study/) に限る。[.NET 11 GA](https://devblogs.microsoft.com/dotnet/announcing-dotnet-11/) · [C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15)

## 採用判断

1. **整数などの単一型ソートを第一候補にする。** UI上で `TValue[]` にキーを保存し、ワーカーで行番号を構造体比較器付き `Span<int>.Sort` に渡す。キーを型付きに保つ効果は .NET 10 でも得られる。.NET 11 固有の効果は構造体比較器をボックス化せず、比較のインライン化を可能にする点にある。並列マージと逆順再利用を含めた製品相当の検証が次の判断材料。
2. **生成するなら getter だけでなく呼び出し側まで型を保つ。** 現状で最も明確な割り当て源は、値型を `object` としてキー配列へ保存する境界。生成したコードを既存 `Func<object?, object?>` に差し込む方式でもパス解決は省けるが、キーのボックス化は残る。
3. **描画の移行判断には実ウィンドウの測定を使う。** 今回は型付き整形でスクロール時の割り当てがわずかに減少した。.NET 11 に切り替えた現行バインディングでは初回描画とスクロールの観測値が遅く、移行だけによる画面性能向上を裏づける結果は得られなかった。Runtime Async、凍結コレクション、C# 15 構文は用途を絞る。

## チェックアウトで確認した実装

| 調査箇所 | 現状とホットパス |
|---|---|
| XAML・型付きアクセサー・生成コード | [Columns.cs](../src/FastDataGrid/Columns.cs#L76) の `ReadRaw` は列ごとの `PropertyDescriptor` キャッシュとドット区切りのパスを使う。[Columns.Sorting.cs](../src/FastDataGrid/Columns.Sorting.cs#L9) の `CreateSortKeyReader` は適格な単一 CLR プロパティに対し型付きのオープンデリゲートを実行時に作り、戻り値は `object?` に戻す。追跡ファイル、プロジェクト構成、[既存設計](binding-study.md#L196) を照合した結果、XAML コンパイル済みバインディング、生成器プロジェクト、生成済みアクセサーはこのリビジョンに存在しない。既存の WPF ベンチマークには手書きの型付きラムダがある。 |
| ソート・セル値 | [SortCoreAsync](../src/FastDataGrid/FastDataGrid.Sorting.cs#L73) が UI 上でキーをスナップショットし、約4 msごとに UI に制御を返す機会を作る。[RowOrder.Build](../src/FastDataGrid/RowOrder.cs#L20) は行番号を比較・再配置して双方向の配列を作る。大規模入力には並列マージ、文字列列にはカルチャー照合キー、前回順序が有効な場合は `ReorderIfSorted` がある。セル表示値は描画時に読み出し、WPF のセル単位のコントロールや BindingExpression の生成を省いている。 |
| フィルター・コレクション管理 | [IndexedItems.Create](../src/FastDataGrid/IndexedItems.cs#L14) は `IList`／`IReadOnlyList<T>` をインデックスで参照し、その他の列挙を一度配列化する。フィルターはホスト側で実施できる。[Binding の対応範囲](binding.md#L30) |
| 描画・行列仮想化・フォーマット | [GridSurface](../src/FastDataGrid/GridSurface.cs#L180) と [保持描画](../src/FastDataGrid/GridSurface.Scroll.cs#L58) は可視範囲の行・列を走査し、行の描画を再利用する。`FastDataGridColumn.Text` は変換、null・fallback、書式を処理する。`DrawText` は `FormattedText` と描画キャッシュを用いる。文字列がすでに得られている場合と、値型のボックス化・文字列化がある場合で費用が異なる。 |
| ヒットテスト | [HitTestCell](../src/FastDataGrid/FastDataGrid.cs#L152) と [ColumnLayout](../src/FastDataGrid/Viewport.cs#L15) は行・列境界で位置を解決する。列は累積境界の二分探索。隣接配列要素の JIT 検証だけでは、実経路の `List<double>.BinarySearch` が速くなるとは判断できない。 |
| 描画キャッシュ・通知 | [GridSurface.DrawText](../src/FastDataGrid/GridSurface.cs#L526) のテキストキャッシュ、[保持行の辞書](../src/FastDataGrid/GridSurface.Scroll.cs#L13)、[ObserveRows／ItemChanged](../src/FastDataGrid/FastDataGrid.cs#L291) の可視行の弱いイベント購読と描画要求集約がある。UI スレッド外の行通知は Dispatcher へ投稿する。 |

## ランタイムとライブラリの候補

難易度は製品へ組み込む場合の見積もり。画面上の効果は、実測のある条件を計測節に記載した。

| 機能・導入時期 | 対象、改善案、作用 | 難易度、互換性、採用の得失 | 計測・Qiita 記事案 |
|---|---|---|---|
| 構造体比較器による `Span<T>.Sort` の特殊化。ジェネリックオーバーロードは既存、比較器のボックス化を避ける実装が .NET 11 | [RowOrder.SortRange／Merge](../src/FastDataGrid/RowOrder.cs#L78)。現在は `Comparison<int>` と `Comparer<int>.Create` を経由。単一整数型キーを `int[]` に置き、小さな `IComparer<int>` 構造体を具体型のまま渡す。並列側でも比較器をジェネリックに伝播できる。 | 高。安定性は元行番号のタイブレークで維持し、キャンセル、逆順グループ再利用、カルチャー、混在型・null、独自セレクターの分岐条件を明記する。型別に機械語が増え、比較器が大きいとコピー費用が出る。 | BDN で現行と試作を両ランタイムで比較。「WPFの整数列ソートを .NET 11 の構造体比較器で速くする」最適。[実装 PR](https://github.com/dotnet/runtime/pull/116109) · [.NET 10 の API ソース](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/MemoryExtensions.cs) |
| 非仮想化・インライン化。Dynamic PGO や直接 getter のインライン化は既存。.NET 11 は一部の GVM、ジェネリックな既定インターフェイス実装、型正確性の伝播、intrinsic 型のインライン判断を拡張 | `CreateSortKeyReader`、`IndexedItems`、`GridSurface.DrawRow`。既知の行型とプロパティを直接呼ぶアクセサーを生成し、型付きループへ渡す。型やターゲットが多い描画ループのデリゲート呼び出しは実測で確認する。 | 中〜高。既存のデリゲート・記述子経路を互換経路として使える。安定した型情報で呼び出しと変換を減らせる一方、行型×列型の特殊化増加は JIT・コードサイズに響く。実装済みの getter に新しい GVM 最適化がそのまま当たる根拠はない。 | BDN の `SnapshotTypedDelegate` と `SnapshotDirect`、画面の `TypedText` を参照。「ソース生成した getter は .NET 11 JIT でさらに速くなるか」最適。[ランタイム解説](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime#devirtualization-improvements) · [型情報の保持](https://github.com/dotnet/runtime/pull/128485) · [インライン判断](https://github.com/dotnet/runtime/pull/127433) |
| JIT の境界チェック削減。既存の範囲解析に .NET 11 で `i + 定数`、末尾アクセス、空 Span のガードなどを追加 | [RowOrder.CollationKeys](../src/FastDataGrid/RowOrder.cs#L157) の隣接 offset、`ReorderIfSorted` の前後行、`ColumnLayout.InsertionSlot` の左右境界を候補にする。自然な Span／配列ループと整合した長さを使う。リストの一時 Span は列変更や再入から参照の寿命を守れる場合に限る。 | 低〜中。安全なコードのまま JIT に範囲情報を伝えられる。行番号による間接インデックスや、ガードで別配列の長さを比較する場合は解析の適用範囲が異なる。 | `AdjacentOffsets` は隣接アクセスのみの BDN。実際のヒットテストや照合キー生成全体への寄与は未計測。「i + 1 の境界チェックはどう消えるか」補足向き。[.NET 11 Runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime#jit-improvements) · [空 Span ガード PR](https://github.com/dotnet/runtime/pull/126856) |
| エスケープ解析・ボックス化。.NET 9／10 の基盤、.NET 10 の条件付きエスケープ解析に対し、.NET 11 で nullable boxing と列挙子の連鎖を解析できるケースを追加 | `Columns.Text`、`SortCoreAsync`、`IndexedItems`。取得→整形を型付きで局所化する。フィルターを積むホストでは、インデックス付きの結果を渡して列挙と再実体化を分けられる。 | 中。ローカルの一時ボックスは条件次第で除去可能。キー配列・Converter・DependencyProperty・UIA などへ渡す値はエスケープしうる。コンバーター、文字列カルチャー、null の意味を守る必要がある。 | `NullableFormat`、`NullableEscapes` と `SnapshotBoxed` を参照。「消えるボックスと、行順キー配列に残るボックス」最適。[nullable boxing PR](https://github.com/dotnet/runtime/pull/122167) · [列挙子 PR](https://github.com/dotnet/runtime/pull/122946) · [.NET 10 性能解説](https://devblogs.microsoft.com/dotnet/performance-improvements-in-net-10/) |
| Runtime Async。先行の実験実装を経て .NET 11 に V2。製品ランタイムのライブラリが採用し、アプリ側のコンパイルモデルは GA 時点でもプレビュー扱いの opt-in | `SortCoreAsync`／`SortHeaderAsync`。`<Features>runtime-async=on</Features>` を指定した `net11.0-windows` の分離ビルドで検証する。継続と状態機械の負荷を対象にし、Dispatcher の短いスライスや Task.Run の境界を維持する。 | 中。導入でデバッグ時のスタックやビルド条件が変わる。Dispatcher 上のキー取得、ワーカー比較、レンダーを短縮する仕組みではない。同期完了ケースを多用する処理で優先度が上がる。 | WPF の結果はライブラリを含むランタイム差。FastDataGrid 自体の opt-in は未計測。「Runtime AsyncでWPFのソート待ち時間は減るか」追加計測後に適する。[GA 発表](https://devblogs.microsoft.com/dotnet/announcing-dotnet-11/) · [Runtime Async](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime#runtime-async) · [プレビューフラグの変更](https://github.com/dotnet/runtime/pull/124488) |
| `ImmutableArray<T>` は既存。.NET 11 で配列スライス作成の一括コピー、一部 `SequenceEqual` を改善 | `RowOrder` や `ColumnLayout` の所有配列は保存後に変更しない前提で読み出す。列配置を別コンポーネントへ公開する将来のスナップショットに `ImmutableArray.Create(array, start, length)` を検討。 | 低〜中。所有権を明確にできるが、現在の内部配列をさらにコピーすれば割り当てとトラフィックが増える。公開が必要な箇所に限る。 | `ImmutableSlice` はライブラリ単体。現行ホットパスの改善値は未計測。「ImmutableArrayのスナップショット作成が速くなる条件」補足向き。[Create PR](https://github.com/dotnet/runtime/pull/119896) · [SequenceEqual PR](https://github.com/dotnet/runtime/pull/118932) |
| `FrozenDictionary` は .NET 8 から。.NET 11 で件数が既知の列挙から構築するときの中間辞書を事前確保 | 生成器を導入する場合の静的アクセサー登録表が候補。`Columns` の記述子辞書、可視行／テキスト描画辞書は追加・削除・キャッシュ無効化があるため、現行形式を継続する。 | 低〜中。多読・一括構築なら構築時の再ハッシュを削減。ソースが辞書の場合や読み取りだけを測る場合は今回の .NET 11 PR の比較条件と異なる。キーの比較器と重複解決を継承する。 | `FrozenFromArray` はライブラリ単体、画面効果は未計測。「FrozenDictionaryの構築と検索を分けて測る」補足向き。[PR](https://github.com/dotnet/runtime/pull/128300) · [.NET 8 ライブラリ](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-8/libraries) |
| その他の .NET 11 ライブラリ改善 | ホスト側の小結果フィルターなら `Array.FindAll` の小さな一時領域の最適化が候補。 [GridSurface.Scroll.cs](../src/FastDataGrid/GridSurface.Scroll.cs#L74) の `Dictionary<int, DrawingGroup>.Remove` は既存コードのまま既定比較器の値型キー向け高速経路の候補。 | 低。削除が発生するスクロールでだけ効く。大規模なフィルターや文字列照合には入力分布と結果件数に合わせた比較が必要。 | いずれも製品上の単独寄与は未計測。「コードを変更せずに変わるスクロールキャッシュのコスト」補足向き。[FindAll PR](https://github.com/dotnet/runtime/pull/120336) · [Remove PR](https://github.com/dotnet/runtime/pull/125884) |
| その他の .NET 11 JIT／WPF | 定数同士の `SequenceEqual` 畳み込みは実データ同士を比較する照合キー経路には当てはまらない。連続データ向け SIMD API は、型付きキーの一括フィルターが増えた場合に検討する。任意カルチャーの `FormattedText` やグリフ形成は画面測定で別に扱う。 | 高。SIMD を入れるなら null、型、比較の意味、フォールバックと CPU 要件を検証。プロセス起動時の .NET 11 の CPU 要件も旧端末に影響する。 | 描画測定はランタイム全体。SIMD と WPF 内内部処理の単独寄与は未計測。「画面で測ると .NET 11 の恩恵はどこまで見えるか」補足向き。[ランタイムとハードウェア要件](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) · [WPF 更新](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/) |

Runtime Async は .NET 10 の時点で実験機能があり、.NET 11 はその V2 とランタイムライブラリへの適用。`ImmutableArray<T>` は NuGet の immutable collections として以前から提供されている。C# 14 の extension blocks と C# 12 のコレクション式は、それぞれ C# 15 の extension indexer と引数記法の前提にあたる。[Runtime Async の追跡](https://github.com/dotnet/runtime/issues/109632) · [Roslyn の .NET 10 Runtime Async テスト計画](https://github.com/dotnet/roslyn/issues/75960) · [ImmutableArray の提供史](https://devblogs.microsoft.com/dotnet/upcoming-net-nuget-releases/) · [C# 14](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-14) · [C# 12](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-12)

## C# 15 の候補

各提案には C# 15 対応コンパイラが必要。言語機能の有効化とターゲットランタイムの移行は採用時に個別検証する。実行するだけでは既存の .NET 10 アセンブリの C# 構文や IL は変化しない。[言語機能の Roslyn 実装状況](https://github.com/dotnet/roslyn/blob/main/docs/Language%20Feature%20Status.md) · [Roslyn の C# 15 既定化](https://github.com/dotnet/roslyn/pull/84799)

| C# 15 の機能 | 現状 → 案、仕組み | 難易度・互換性・得失 | 計測と記事案 |
|---|---|---|---|
| Union types | `RowOrder.SnapshotKey` は `object?` と実行時の型判定。内部 DSL のフィルター条件や生成診断の結果など、ケースが有限な境界で網羅性を得る。通常の union は `object? Value` を使うため値型をボックス化する。非ボックス化アクセスを備えるカスタム union は別の設計で、格納方法と型ごとの取り出しを実装する。 | 中〜高。公開セル値に使うと既存の任意型値、変換・フォーマット、null と互換にならない。ソート用の同種キーは `TValue[]` の方が単純。 | [LanguageProbe](../benchmarks/Net11Study/LanguageProbe/Program.cs) で網羅スイッチと整数格納を確認。「C# 15のunion型で網羅性を得てもボックス化は消えない」適する。[最終仕様](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/proposals/csharp-15.0/unions) |
| Closed hierarchies | 描画・ヒットテストは既存の `IndexRange` や `FastDataGridHit?` で表現できる。将来の内部フィルター条件や生成器のパス解析ノードには `closed` ルートを置き、総当たり switch をコンパイラで検査する。 | 低〜中。派生を同一アセンブリに制限するので公開 `FastDataGridColumn` への適用は外部派生との互換性に影響。中間クラスも閉じるか葉を sealed にする。描画の高速化を目的に採用する根拠はない。 | LanguageProbe は型検証のみ。「グリッドのフィルター条件をC# 15で網羅する」型安全性を扱う記事に適する。[仕様](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/proposals/csharp-15.0/closed-hierarchies) · [Roslyn](https://github.com/dotnet/roslyn/issues/81039) |
| Collection expression arguments | `ColumnLayout.Reset` は `EnsureCapacity`、購読集合は明示的な参照同一性比較器。新規のスナップショットを作る箇所では `[with(capacity: n), .. values]` で容量を明示できる。C# 12 のコレクション式、既存の容量付きコンストラクターや再利用とは別に C# 15 で引数記法を追加。 | 低。比較器や順序を維持する。既存リストを再利用している箇所を毎回新規作成にすると逆効果。 | LanguageProbe は容量を確認。従来の容量付き構築に対する優位は未計測。「コレクション式で容量を指定する意味」短い補足向き。[仕様](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/proposals/csharp-15.0/collection-expression-arguments) |
| Extension indexers | `IndexedItems` に既存のインデクサーがある。将来の内部の型付きビューに `RowAt` 相当の補助記法を提供できる。インデックス適用の中身、計算量、ボックス化は委譲先に従う。 | 低。C# の拡張解決が必要。WPF の文字列 Binding パスへの対応とは別で、列挙を隠すインデクサーは行走査の計算量を悪化させうる。 | LanguageProbe で呼び出し確認。性能は未計測。「C# 15の拡張インデクサーで型付き行ビューを表す」補足向き。[仕様](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/proposals/csharp-15.0/extension-indexers) · [Roslyn](https://github.com/dotnet/roslyn/issues/81505) |
| ラベル付き break／continue | `GridSurface` の走査は現在、可視行／可視列を描画し、内側で条件を処理。将来、ホストの多列フィルターで一列の不一致が分かった時点で次の行に進める。既存の早期 return、goto、フラグでも同じ短絡を実装できる。 | 低。描画や入力処理で後段の更新を飛ばさないこと。明確な短絡条件がある場合に読みやすい。 | LanguageProbe は入れ子ループの制御を確認。速度差は未計測。「多列フィルターをラベル付きcontinueで短絡する」補足向き。[仕様](https://github.com/dotnet/csharplang/blob/main/proposals/csharp-15.0/labeled-break-continue.md) · [Roslyn](https://github.com/dotnet/roslyn/pull/84271) |
| その他。非仮想 static interface メンバーの旧ランタイム互換、メモリ安全性プレビュー | 型付きアクセサーの制約が必要なら、C# 11 の static abstract interface members や小さな構造体を候補にする。C# 15 の非仮想 static の互換改善はこのジェネリック・ディスパッチとは別。既存の安全な Span ベース実装ではポインター構文の変更の優先度は低い。 | 低〜中。プレビューに依存するソースはビルド要件を増やす。境界チェック削減のために unsafe を増やす必要性は確認できていない。 | 未計測。「生成アクセサーの契約に必要な言語機能」補足向き。[C# 15 公式解説](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15) · [Roslyn](https://github.com/dotnet/roslyn/pull/83097) |

## 生成コードの形と統合条件

`Row.Number` のように型が分かる列では、生成するコードを次の形にできる。最初の経路に既存の Converter や UIA 互換用のアダプターを置き、ソート用の経路は列ごとに一度選択する。

```csharp
internal static int ReadNumber(Row row) => row.Number;
internal static object? ReadNumberForExistingBinding(object? item) =>
    item is Row row ? ReadNumber(row) : null;
```

実装順は、まず `nameof` と型が分かる C# 登録、次に XAML `Page` を `AdditionalFiles` として入力するインクリメンタル生成器とする。パスはコンパイル時に検証し、未知のプロパティや非対応構文には位置付き診断を返す。直接アクセスを生成する範囲は既知の CLR 行とパスに限定する。`TypeDescriptor` を置換している型、混在行、WPF のコンバーターや特殊値、nullable の中間ノードは既存の契約を維持する。WPF の BAML コンパイルや WinUI の `x:Bind` と区別し、実行時のアクセサー選択、ソート、表示、UIA のテキスト、通知の整合を検証する。生成器の実装・ビルド時間・IDE 動作は今回の PoC の計測対象外。[既存の設計調査](binding-study.md#L196) · [Roslyn Incremental Generators](https://github.com/dotnet/roslyn/blob/main/docs/features/incremental-generators.cookbook.md) · [WPF の MSBuild タスク](https://learn.microsoft.com/en-us/visualstudio/msbuild/wpf-msbuild-task-reference) · [WinUI の x:Bind](https://learn.microsoft.com/en-us/windows/apps/develop/data-binding/data-binding-in-depth)

型付き整形を追加するなら、文字列化を描画直前に一度行い、同じ値を表示と UIA に共有するときはカルチャー、書式、値の変更通知で失効させる。頻繁に変わる値・一意な文字列ではキャッシュへの保存コストを見込む。既存の `Binding.StringFormat` の複合書式の解釈を、例えば書式なしの整数の `ToString` で一般化しない。単純な列の案として `ISpanFormattable`（既存）で途中の一時オブジェクトを減らせるが、`FormattedText` に渡す最終文字列は必要になる。

ソートの UI スライスと通知には別々に効く候補がある。ソートを型付きにすれば1スライス当たりの処理行数を増やせる可能性がある。通知では `ItemChanged` がワーカースレッドから連続したときの Dispatcher 投稿を一件に集約できる可能性がある。後者は新しい .NET 機能に依存せず、スレッド間の競合、登録解除とデータ差し替え、更新の取りこぼしを検証する。今回の画面試験は UI スレッド上の一括更新で、ワーカースレッドからの通知集約は未計測。

## 計測に使用したPC

| 項目 | 構成 |
|---|---|
| PC | Dell Inspiron 5515 |
| CPU | AMD Ryzen 7 5700U、8コア／16スレッド。[AMD公式仕様](https://www.amd.com/ja/support/downloads/drivers.html/processors/ryzen/ryzen-5000-series/amd-ryzen-7-5700u.html) |
| メモリ | 31.35 GiB（Windowsが認識する物理メモリ総量） |
| GPU | 内蔵 AMD Radeon Graphics、ドライバー 31.0.21921.1000 |
| OS | Windows 11 Pro 26H1 x64、ビルド 28000.3620 |
| WPF計測時の描画条件 | 描画 Tier 2、96 DPI、ウィンドウ 1080 × 680 DIP |

機種・CPU名・GPUドライバー・OSはWindowsのレジストリ、メモリ総量はWindows APIの `GlobalMemoryStatusEx`、WPFの描画条件はベンチマークの実行記録で確認した。電源プランは追記時点で「カスタム プラン 1」。BenchmarkDotNetによる計測時の電源プラン切り替えは権限制限で成功しなかった。

## BenchmarkDotNet の測定

BenchmarkDotNet 0.15.8、Release、SDK 11.0.100、ウォームアップ3回・本計測3回、Concurrent Workstation GC。両ジョブとも `net10.0` の同じ生成ハーネスを使い、子プロセスの `DOTNET_ROLL_FORWARD` で .NET 10.0.15 と .NET 11.0.0 を選んだ。BDN の表に出る `Runtime=.NET 10.0` はジョブのターゲット指定。子プロセスの実ランタイムはログの NET10／NET11 を参照。短い単一マシン計測で、一部の平均は誤差幅が大きい。

### 値取得、整形、境界チェック

スナップショットは事前確保した配列に1,024行ぶんを書き込む。値は各行あたりで、配列の確保、実際の記述子探索、Dispatcher、描画は含まない。getter の戻り型と呼び出し側の変更を比較するため、`SnapshotBoxed` も静的にコンパイルしたラムダを使う。オフセットは隣接ペアあたり、nullable の2行は呼び出しあたり。Gen0 は BDN の1,000操作あたり。下表の割り当ては `B/op`。

| ケース | .NET 10 ns | .NET 11 ns | .NET 10 → 11 割り当て | .NET 10 → 11 Gen0 |
|---|---:|---:|---:|---:|
| `SnapshotBoxed` /`object[]` | 14.880 | 13.270 | 24 → 24 | 0.0115 → 0.0115 |
| `SnapshotTypedDelegate` /`int[]` | 2.965 | 3.030 | 0 → 0 | 0 → 0 |
| `SnapshotDirect` /`int[]` | 1.790 | 1.810 | 0 → 0 | 0 → 0 |
| `AdjacentOffsets` | 1.043 | 1.053 | 0 → 0 | 0 → 0 |
| `NullableFormat` | 26.085 | 4.699 | 24 → 0 | 0.0114 → 0 |
| `NullableEscapes` | 25.261 | 9.509 | 24 → 24 | 0.0114 → 0.0115 |

直接アクセサーは両ランタイムで型付きデリゲートより短く、.NET 11 固有の上乗せはこの直接アクセスで確認できなかった。.NET 11 内では、単一整数の配列書き込みが boxed 約75.4 M行/s、型付きデリゲート約330 M行/s、直接約552 M行/s。時間の逆数で、画面フレームのスループットを示さない。nullable 整形にはウォームアップ後にキャッシュされる整数文字列 `123` を使用した。任意値の最終文字列割り当てまでゼロになると一般化できない。

### FastDataGrid の整数ソート

固定シードの整数キー8,192件、キーに重複あり。現行は製品の `RowOrder.Build` と `SnapshotKey` のソースをそのままリンクし、シングルスレッドで比較。PoC はキー取得から `int[]` とし、構造体比較器で行番号をソートして逆引き配列も生成。両方向の全行順、元の行番号による同値グループ内の順序、逆引き、事前キャンセルを検証した。UI スライス・並列マージ・逆順切替の再利用・混在型・カルチャー照合は PoC の測定範囲外。

| 実装 | ランタイム | 平均 ms | 千行/s | 割り当て KiB/回 | Gen0 / Gen1（1,000回あたり） |
|---|---|---:|---:|---:|---:|
| 現行の boxed キーと行順ソート | .NET 10 | 3.628 | 2,258 | 320.54 | 97.66 / 31.25 |
| 現行の boxed キーと行順ソート | .NET 11 | 2.667 | 3,072 | 320.52 | 93.75 / 35.16 |
| 型付きキー + 構造体比較器 | .NET 10 | 2.008 | 4,080 | 96.22 | 44.92 / 0 |
| 型付きキー + 構造体比較器 | .NET 11 | 1.388 | 5,902 | 96.12 | 45.90 / 0 |

実装変更では両ランタイムで平均の処理時間が約45〜48%、割り当てが約70%減った。型付き版の .NET 10 → 11 は平均約31%短縮。現行版の .NET 10 → 11 も平均は短く出たが、.NET 11 現行の標準偏差は0.781 ms、BDN の99.9%誤差幅は14.240 ms。ランタイム変更の正確な効果量を示せる反復数ではない。割り当ての主要差は、整数8,192件のボックスと、参照配列から整数配列への縮小に対応する。

x64 の同じ表現を100万行に外挿すると、キーだけの `object[]` の参照8 B＋整数ボックス24 Bに対し `int[]` は4 B/行で、理論差は約26.7 MiB。これは配列ヘッダー、並列バッファ、描画、ヒープ断片化を含まないサイズの概算。100万行での型付き PoC の保持量と GC 停止時間は未計測で、大きな配列自体は引き続き LOH の対象になる。

### 比較器だけの対照試験

512要素を事前確保した配列にコピーし、同じ型・同じ比較ロジックで `Span.Sort`。変えるのは、事前に一度だけボックス化した `IComparer<int>` を渡すか、具体型の構造体を渡すか。ソート前の同一配列へのコピーを両ケースで含む。

| 比較器の渡し方 | .NET 10 平均 | .NET 11 平均 | 割り当て .NET 10 → 11 |
|---|---:|---:|---:|
| インターフェイス型 | 35.163 µs | 31.525 µs | 64 → 56 B |
| 具体型の構造体 | 30.957 µs | 6.017 µs | 88 → 0 B |

.NET 10 の構造体版はボックス分の24 Bが上乗せされた。.NET 11 では構造体版は同ランタイムのインターフェイス版の約19%の時間。約85.1 M要素/sに相当する。実際の行順ソートの比較器には配列参照、方向、キャンセルがあり、この倍率はそのまま適用できない。

### 逆アセンブル

BDN の `DisassemblyDiagnoser` は .NET 10 のアクセサーを取得できたが、今回の .NET 11 ジョブのコードサイズ欄は `NA` だった。両ランタイムの比較には同じ `net10.0` アセンブリを独立実行し、`DOTNET_JitDisasm` で FullOpts の機械語を採取した。診断実行だけ ReadyToRun と tiering を無効化しており、BDN の通常実行とは JIT 設定が異なる。

- **ソート**。.NET 10 の `ArraySortHelper<int>.PickPivotAndPartition` の内側に `call […] System.Comparison<int>:Invoke` がある。.NET 11 の具体型経路は `ArraySortHelperForTComparer<int, DescendingComparer>` に特殊化され、パーティションの内側では `cmp` と分岐に展開された。補助メソッド呼び出しと境界チェックの失敗経路は機械語に残っている。
- **生成コード相当の直接 getter**。`SnapshotDirect` の診断上の本体サイズは両方とも88 B。行参照から整数フィールドを読む `mov` がループに入り、getter 呼び出しはない。`SnapshotTypedDelegate` は両方とも105 Bで、PGO を無効にした診断では間接呼び出しが残った。通常の .NET 10 BDN 診断では対象デリゲートを判定するガードと直接経路も確認できた。
- **隣接 offset**。診断では両方とも89 Bで、ループ内に両添字の `cmp`／`jae` と共有の `CORINFO_HELP_RNGCHKFAIL` がある。`i + 1` を含む今回のコード形では境界チェック削減を確認できなかった。
- **nullable**。.NET 10 の BDN 診断では整形の冒頭に `CastHelpers.Box_Nullable` がある。.NET 11 では測定で一時ボックスの24 Bが消え、値を `object` で返す対照では24 Bが残った。nullable の .NET 11 側の逆アセンブルは取得できていない。

### コレクション単体

| 操作 | .NET 10 → 11 平均 | 割り当て KiB/回 | Gen0 / Gen1 / Gen2（1,000回あたり） |
|---|---:|---:|---:|
| `ImmutableArray.Create(array, 0, 1000)` | 1,005.5 → 401.2 ns | 3.93 → 3.93 | 1.9226 / 0 / 0 → 1.9226 / 0 / 0 |
| 4,096個の `KeyValuePair<int,int>[]` を `ToFrozenDictionary()` | 202.30 → 70.44 µs | 347.17 → 127.16 | 124.76 / 41.50 / 41.50 → 54.32 / 10.86 / 0 |

配列スライスの結果はコピーだけが速くなる機構と整合し、確保サイズは同一。凍結辞書の差は構築時に現れた。引数付き集合式、union、closed、extension indexer、ラベル付き制御フローは .NET 11 SDK の C# 15 既定設定でコンパイル・実行を確認した。通常 union の整数を事前確保した配列へ保存する測定では **24 B/値**。これは GC API による割り当て確認で、BDN による時間比較は行っていない。

## WPF 実ウィンドウ測定

別プロセスの既存ベンチマークを同一 `net10.0-windows` ビルドで実行。各ランタイム下で `Current` と `TypedText` を比較した。`TypedText` は手書きの型付き getter＋フォーマッターを `ValueSelector` に接続し、表示で値型を文字列へ直接変換するもの。実際の XAML ジェネレーターのビルドや、型付き `Span.Sort` の WPF 統合を測るシナリオではない。

ホストトレースで `Microsoft.NETCore.App` と `Microsoft.WindowsDesktop.App` の両方が 10.0.15／11.0.0 に切り替わることを確認した。

### 描画・スクロール・変更通知

100,000行×10列、1080×680、96 DPI、描画 tier 2。各条件3プロセス、各1回目を除く計6試行。各試行16スクロール要求。表は試行中央値。`Rendering` 間隔 p95 は各プロセスの p95 の中央値。入力は `DispatcherPriority.Input` のチェックポイントを使い、各試行の16要求中の最大値を集計した。実表示完了や物理入力は測定していない。

| 指標 | .NET 10 現行 | .NET 10 型付き整形 | .NET 11 現行 | .NET 11 型付き整形 |
|---|---:|---:|---:|---:|
| ソース設定から初回 Rendering ms | 266.11 | 267.07 | 293.91 | 312.09 |
| スクロール要求から反映コールバック ms | 10.45 | 10.28 | 13.11 | 12.02 |
| Rendering 間隔 p95 ms | 15.54 | 15.10 | 21.59 | 17.89 |
| 入力チェックポイント最大遅延 ms | 16.01 | 16.25 | 21.89 | 18.44 |
| スクロール UI 割り当て KiB/要求 | 206.64 | 205.82 | 203.60 | 202.78 |
| 表示〜スクロールのプロセス割り当て MiB | 5.17 | 5.14 | 5.09 | 5.07 |
| 同区間の GC Gen0 / Gen1 / Gen2 | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 |
| 同区間の保持 managed heap 差分 KiB（強制 GC 後） | 827.40 | 827.14 | 812.03 | 811.80 |
| 10,000行の更新から Rendering ms | 9.81 | 9.57 | 11.57 | 13.43 |
| 同更新の割り当て KiB | 122.64 | 118.08 | 118.95 | 114.39 |

型付き整形は .NET 11 でスクロール要求当たり約846 B、更新区間で約4.6 KiB 少なかった。同じ .NET 11 内のスクロール応答は短く、初回表示と更新応答は長く観測された。現行経路で .NET 11 に切り替えたときも、スクロール要求から反映までの中央値は約25%長かった。画面の反復数、固定のランタイム順序、単一端末の影響があるため、この値から一般的な WPF 回帰の原因までは特定できない。GC は中央値で、計測区間は更新負荷の前まで。ヒープ差分は描画キャッシュだけの専有メモリを示さない。

### ソート中の UI 応答

100万行の既存 WPF ソート試験。ランダム化したデータで `Name` と `Id` を扱い、各ケースでウォーム6回。比較は `ReadSortKey` の既存記述子読み出しと、現行の既定設定である `CreateSortKeyReader` の CLR getter キャッシュ。どちらもキーは `object?[]`。順序、同値の安定性、前後の選択、元データ順と索引対応の既存検証が通過した。入力は8 ms設定の DispatcherTimer の発火間隔で、描画試験の入力指標とは単位の意味が異なる。

| Runtime | 列・条件 | キー取得 ms | 順序計算 ms | 公開 ms | 描画 ms | 入力間隔 p95 ms | 割り当て MiB |
|---|---|---:|---:|---:|---:|---:|---:|
| .NET 10 | Name 記述子・初回 | 292.8 | 1379.1 | 1672.0 | 1676.3 | 21.0 | 58.22 |
| .NET 10 | Name CLR getter・初回 | 156.7 | 1407.1 | 1561.6 | 1569.2 | 17.1 | 58.18 |
| .NET 11 | Name 記述子・初回 | 331.8 | 1593.7 | 1905.0 | 1910.5 | 17.1 | 58.21 |
| .NET 11 | Name CLR getter・初回 | 192.3 | 1671.3 | 1873.4 | 1882.6 | 17.5 | 58.20 |
| .NET 10 | Id 記述子・初回 | 443.1 | 729.9 | 1219.7 | 1223.7 | 21.3 | 42.05 |
| .NET 10 | Id CLR getter・初回 | 347.3 | 717.4 | 1064.9 | 1068.9 | 30.1 | 42.04 |
| .NET 11 | Id 記述子・初回 | 597.1 | 1003.5 | 1570.9 | 1575.8 | 22.7 | 42.08 |
| .NET 11 | Id CLR getter・初回 | 409.5 | 1111.9 | 1515.5 | 1521.7 | 21.0 | 42.06 |
| .NET 10 | Name CLR getter・逆順切替 | 165.4 | 332.8 | 498.1 | 501.2 | 16.9 | 15.30 |
| .NET 11 | Name CLR getter・逆順切替 | 180.4 | 367.8 | 568.6 | 572.0 | 16.9 | 15.31 |
| .NET 10 | Id CLR getter・逆順切替 | 361.6 | 187.3 | 559.7 | 563.4 | 33.7 | 38.20 |
| .NET 11 | Id CLR getter・逆順切替 | 507.2 | 237.7 | 780.3 | 784.5 | 27.7 | 38.22 |

初回測定の一部は BDN の準備と時間帯が重なった。再測定では BDN 終了後、ランタイムの順番を .NET 11 → .NET 10 に反転して実行した。下表は現行既定の CLR getter 経路。

| 列・条件 | キー取得 ms (.NET 10 → 11) | 公開 ms (.NET 10 → 11) | 描画 ms (.NET 10 → 11) | 入力間隔 p95 ms (.NET 10 → 11) | 割り当て MiB (.NET 10 → 11) |
|---|---:|---:|---:|---:|---:|
| Name 初回 | 181.5 → 196.7 | 1710.1 → 1647.1 | 1719.9 → 1653.1 | 19.7 → 22.0 | 58.19 → 58.19 |
| Id 初回 | 375.5 → 331.0 | 1188.6 → 1049.3 | 1192.3 → 1053.6 | 22.7 → 22.8 | 42.04 → 42.03 |
| Name 逆順切替 | 170.8 → 182.7 | 494.4 → 514.5 | 497.3 → 518.2 | 20.5 → 17.1 | 15.30 → 15.30 |
| Id 逆順切替 | 349.6 → 365.2 | 542.3 → 542.8 | 546.2 → 546.1 | 28.9 → 30.5 | 38.20 → 38.20 |

再測定では Name と Id の初回公開が .NET 11 で短く、初回測定と傾向が逆転した。逆順切替と入力間隔にも一貫した改善は見られなかった。一方、同一ランタイム内で記述子経路から CLR getter に切り替えると、両測定の Name と Id でキー取得が短い。割り当てはほぼ同じで、現行のキー配列で値型が引き続きボックス化されることと整合する。ソート区間の GC 回数は既存試験で採取していない。

## 再現手順と生データ

PowerShell でリポジトリルートから実行。画面試験には対話 Windows セッションと .NET 10／11 の Windows Desktop ランタイムが必要。測定時は他の性能試験を並行実行しない。

```powershell
New-Item -ItemType Directory -Force artifacts/net11-study | Out-Null
dotnet build benchmarks/FastDataGrid.Benchmarks -c Release
$ui = Resolve-Path benchmarks/FastDataGrid.Benchmarks/bin/Release/net10.0-windows/FastDataGrid.Benchmarks.dll
try {
    foreach ($version in 10,11) {
        $env:DOTNET_ROLL_FORWARD = if ($version -eq 10) { 'LatestPatch' } else { 'LatestMajor' }
        foreach ($repeat in 1..3) {
            $modes = if ($repeat -eq 2) { 'TypedText','Current' } else { 'Current','TypedText' }
            foreach ($mode in $modes) {
                dotnet $ui --binding-ui-worker $mode 100000 "artifacts/net11-study/ui-$version-$mode-$repeat.json"
                if ($LASTEXITCODE) { throw 'WPF binding study failed.' }
            }
        }
        dotnet $ui --binding-sort "artifacts/net11-study/ui-sort-$version.json"
        if ($LASTEXITCODE) { throw 'WPF sort study failed.' }
    }
} finally {
    Remove-Item Env:DOTNET_ROLL_FORWARD -ErrorAction SilentlyContinue
}

Push-Location benchmarks/Net11Study
try {
    dotnet run --project LanguageProbe -c Release
    dotnet run -c Release -- --filter '*'
} finally {
    Pop-Location
}
```

`--jit-probe` は BDN を経由せず、アクセサーと比較器を一度呼ぶ診断モード。`DOTNET_ReadyToRun=0`、`DOTNET_TieredCompilation=0`、`DOTNET_JitDisasm='AccessBenchmarks:* *PickPivotAndPartition*'` を指定し、`DOTNET_ROLL_FORWARD` を切り替えて Release の `Net11Study.dll` を実行する。

- BDN の Markdown 表と CSV は [results](../artifacts/net11-study/bdn/results/) に出力される。[アクセサー](../artifacts/net11-study/bdn/results/AccessBenchmarks-report-github.md) · [行順ソート](../artifacts/net11-study/bdn/results/SortBenchmarks-report-github.md) · [比較器](../artifacts/net11-study/bdn/results/ComparerBenchmarks-report-github.md) · [コレクション](../artifacts/net11-study/bdn/results/CollectionBenchmarks-report-github.md)
- 機械語は [.NET 10 ソート](../artifacts/net11-study/jit-sort-10.txt) · [.NET 11 ソート](../artifacts/net11-study/jit-sort-11.txt) · [.NET 10 アクセサー](../artifacts/net11-study/jit-AccessBenchmarks-10.txt) · [.NET 11 アクセサー](../artifacts/net11-study/jit-AccessBenchmarks-11.txt)。WPF の試行別 JSON は [計測ディレクトリ](../artifacts/net11-study/)。ソート再測定は [.NET 10](../artifacts/net11-study/ui-sort-repeat-10.json) · [.NET 11](../artifacts/net11-study/ui-sort-repeat-11.json)。

## Qiita の掲載案

**「.NET 11 の `Span.Sort` はWPFグリッドを速くするか？ 型付きキーとボックス化を実測」**。冒頭で `object?[]` と `int[]` の差、.NET 10／11 × 現行／PoC の4条件、比較器だけの対照と機械語の順に並べる。末尾で WPF 実ウィンドウの観測値を示すと、ソートのミクロな成果と画面の応答性を同じ記事で検証できる。記事上の主張は「単一整数列のソートと割り当てを改善」に置き、混在型やユーザーの実データ、画面全体の速度への外挿を避ける。

続編候補は **「C# 15 の union で値はボックス化されるか？ WPF のセル値を題材に調べる」**。通常 union と型付き配列の整数格納を比較し、型の網羅性とメモリ表現が別の判断になることを示せる。
