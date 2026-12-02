# 性能ベンチマーク

実際の STA ウィンドウを表示し、Release ビルドをデバッガーなしで実行します。比較対象は標準 DataGrid、セルテンプレートを簡素化した DataGrid、ListView + GridView、FastDataGrid の OnRender、ヘッダー・本文の DrawingVisual 版です。両 DataGrid で行・列仮想化とリサイクルを有効にします。ListView は行仮想化を有効にした標準 GridView です。

## 再実行

```powershell
dotnet build FastDataGrid.slnx -c Release -m:1
dotnet run -c Release --no-build --project benchmarks/FastDataGrid.Benchmarks -- artifacts/benchmark.json 100000,1000000,100,1000,10000 3 32 7 Standard,Optimized,ListView,Fast,Layered true
dotnet run -c Release --no-build --project benchmarks/FastDataGrid.Benchmarks -- artifacts/benchmark-wide.json 1000000 3 32 400 Standard,Optimized,Fast
```

シナリオごとにプロセスを分け、初回試行（コールド）を記録してから同じプロセスでウォーム試行を3回行います。コールドは新プロセス内の最初のウィンドウで、プロセス起動そのものは計測区間外です。1080×680 DIP のウィンドウ、7つの固定幅列、28 DIP の行高、32 DIP のヘッダー、Segoe UI 14 DIP、Display 整形、同一の文字列と画像で統一しました。ファイル形式のデータ生成と差し替え用配列の準備は別計時です。スクロールは本文を3行ずつ移動し、途中で水平方向も移動します。

| JSON の計測値 | 定義 |
| --- | --- |
| CreateMs / SourceSetMs | コントロールと列の生成 / ソースの設定呼び出し |
| ShowAndLayoutMs | ソース付きのウィンドウを Show してレイアウトを処理する時間 |
| SourceToRenderCallbackMs / SourceToInputQueueMs | ソース設定から最初の WPF Rendering / その後の Dispatcher Input 優先度到達まで |
| PublishedFirstToRenderCallbackMs | 開いているウィンドウ上で空の新規グリッドの初回レイアウトを終え、準備済みソースを初めて設定してからの時間。スクロール計測とメモリの記録を終えた後に実行 |
| ReplaceToRenderCallbackMs | 同じ行データを参照する別配列に差し替えてからの時間。再利用される描画・書式キャッシュを含む |
| WarmRenderMs | ウォーム試行を合わせた CompositionTarget.Rendering の時刻間隔 |
| MaxInputQueueDelayMs | スクロールを要求し、Input 優先度のチェックポイントが実行されるまでの試行内の最大値 |
| ScrollCpuPercentOfOneCore | スクロール区間のプロセス全体の CPU 時間を論理コア1個相当で換算。複数スレッドでは100%を超える |
| ScrollCpuMsPerRequest / ScrollUiAllocatedBytesPerRequest | スクロール区間のプロセスCPU時間 / UIスレッド割り当てをスクロール要求数で割った値。計測ループの割り当ても含む |
| ScrollIntervalsAbove16_67Ms / ScrollIntervalsAbove33_33Ms | 60 Hz換算の1フレーム / 2フレーム分を超えた描画間隔の数 |
| Visuals | コントロール配下の実体化 Visual 数 |
| PrivateDeltaBytes / RetainedManagedDeltaBytes | 初期状態からスクロール終了までの Private Bytes / フル GC 後の管理ヒープの差。データ配列は計測開始前に保持済み |
| AllocationBytes / Gen0〜Gen2Collections | 同区間のプロセス全体の管理割り当て / GC 回数 |

Rendering は WPF の描画サイクルを観測するための指標です。DWM の物理提示時刻や入力デバイスから画面までの遅延は計測していません。JSON には生データ、最小値・中央値・p95・最大値、実行環境を保存します。メモリ差分は起動時の JIT と WPF のキャッシュや GC の揺れを含みます。

UIA ありのシナリオは、別プロセスが GridPattern でセルを1つ取得してから、件数と表示中の列ヘッダーを繰り返し問い合わせます。試行内の `UiaQueries` は完了したポーリング回数です。クライアントは初回表示の計測後に接続し、空のグリッドへの初回公開を測る前に停止します。

単一行選択、1万行の範囲選択、100万行の全件選択は、[選択のベンチマーク](selection.md) にまとめています。編集は実装後に計測します。比較対象のフル機能を再現したデータ、シェル I/O、連続のファイル監視通知、長時間のスクロール、物理120 Hz表示やモニター間の DPI 変更は別の試験です。

## Phase 1 の実測結果

Windows 10.0.28000、.NET Desktop 10.0.15、16論理プロセッサ、96 DPI、WPF Tier 2 で計測しました。時間・メモリ値はウォーム3試行の中央値です。描画間隔の p95 は3試行のスクロールフレームを合わせた値です。UIA クライアントなし、7列です。

| 行数 | コントロール | 開いている画面への初回公開 ms | ウィンドウ表示込み ms | 差し替え ms | 描画間隔 中央値 / p95 ms | Visual 数 |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 100,000 | 標準 DataGrid | 284.6 | 368.3 | 339.7 | 18.0 / 28.3 | 1,213 |
| 100,000 | 最適化 DataGrid | 260.3 | 348.9 | 304.7 | 18.7 / 31.2 | 1,045 |
| 100,000 | ListView | 123.8 | 252.9 | 158.6 | 12.2 / 18.3 | 618 |
| 100,000 | FastDataGrid / OnRender | 55.2 | 256.7 | 5.8 | 11.9 / 19.6 | 43 |
| 100,000 | FastDataGrid / DrawingVisual | 57.4 | 261.9 | 0.4 | 12.4 / 19.9 | 45 |
| 1,000,000 | 標準 DataGrid | 275.5 | 435.4 | 395.0 | 20.0 / 28.0 | 1,213 |
| 1,000,000 | 最適化 DataGrid | 265.0 | 388.2 | 346.0 | 20.0 / 31.1 | 1,045 |
| 1,000,000 | ListView | 144.1 | 262.0 | 160.4 | 12.8 / 19.7 | 618 |
| 1,000,000 | FastDataGrid / OnRender | 52.2 | 259.0 | 6.2 | 12.2 / 19.9 | 43 |
| 1,000,000 | FastDataGrid / DrawingVisual | 52.1 | 251.5 | 1.0 | 12.0 / 19.2 | 45 |

10万行の初回公開は中央値55.2 ms、3試行の最大値は56.2 msでした。新しいウィンドウの表示を含むと中央値256.7 ms、コールド422.3 msです。この測定ではウィンドウ表示を含む初回値の大部分が Show とレイアウト区間です。100万行の定常スクロールの描画間隔は中央値12.2 ms、p95は19.9 msでした。物理表示での60 FPSの維持や120 Hzへの追随は未検証です。

ヘッダー・本文の DrawingVisual 版は差し替えが速く、初回公開とスクロールでは各条件で差が小さくなりました。PoC では描画経路と状態管理を簡素に保てる OnRender を既定とし、DrawingVisual を計測用に残しました。どちらも同じジオメトリとテキスト処理を使用しています。

### 100万行のメモリと応答性

| コントロール | 管理割り当て MiB | フル GC 後の管理ヒープ差 MiB | Private Bytes 差 MiB | 最大入力キュー遅延 ms | スクロール CPU・1コア比 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 標準 DataGrid | 30.6 | 0.36 | 10.8 | 52.0 | 203% |
| 最適化 DataGrid | 28.7 | 0.46 | 7.5 | 39.8 | 180% |
| ListView | 15.7 | 0.22 | 10.9 | 25.2 | 203% |
| FastDataGrid / OnRender | 8.4 | 0.87 | 7.1 | 21.6 | 245% |
| FastDataGrid / DrawingVisual | 8.6 | 0.87 | 7.4 | 19.4 | 241% |

OnRender は最適化 DataGrid に対して管理割り当てを約71%削減しました。Private Bytes の増分は7.5 → 7.1 MiBでした。整形済みテキストキャッシュを含む保持コストは、次回の GC ヒープ調査で分解します。CPU では、連続描画時のフレーム間隔が異なるため、要求1回あたりの仕事と UI スレッド・レンダースレッドを ETW で切り分ける必要があります。

### 100万行・400列

| コントロール | コントロールと列生成 ms | 初回公開 ms | 描画間隔 p95 ms | Visual 数 | 管理割り当て MiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| 標準 DataGrid | 18.3 | 659.8 | 95.0 | 1,419 | 126.8 |
| 最適化 DataGrid | 25.4 | 303.6 | 53.8 | 1,203 | 81.7 |
| FastDataGrid / OnRender | 3.1 | 53.1 | 27.9 | 43 | 10.3 |

最初のプロトタイプでは、末尾に列を追加するたびに全列の変更通知を再購読し、累積幅を作り直していました。400列の生成に中央値443.7 msを要したため、末尾追加では新しい列の購読と幅の追記だけを行うよう修正しました。修正後の中央値は3.1 msです。

### 外部 UIA クライアントの有無

100万行の OnRender では、外部クライアントのポーリング完了回数はウォーム3試行で各4、4、4回でした。接続前後で、スクロールの描画間隔 p95 は19.9 → 19.0 ms、最大入力キュー遅延の中央値は21.6 → 23.3 ms、管理割り当ては8.4 → 9.3 MiBでした。支援技術でのイベント購読や全可視セルの継続的な列挙は別途評価します。
## スクロール描画を保持した場合の比較

```powershell
dotnet run -c Release --no-build --project benchmarks/FastDataGrid.Benchmarks -- artifacts/scroll-stability.json 1000000 3 800 7 LegacyScroll,Fast
```

100万行・7列、96 DPI。同じ Release ビルドで、縦に3行ずつ進み、12操作ごとに水平位置を切り替えます。800要求をウォーム3試行行いました。`LegacyScroll` は旧方式の本文再描画、`Fast` は可視行の描画の再利用、位置だけの更新、文字の組版とキャッシュの改善を有効にした経路です。要求した位置が描画内容に反映された WPF Rendering コールバックを採取します。

| 指標 | 旧方式 | 改善後 |
| --- | ---: | ---: |
| 描画間隔 中央値 | 6.23 ms | 4.63 ms |
| 描画間隔 p95 | 13.54 ms | 7.53 ms |
| 描画間隔 p99 | 19.30 ms | 13.98 ms |
| 描画間隔 最大 | 38.15 ms | 29.38 ms |
| 16.7 ms超 | 49 / 2,400 | 15 / 2,400 |
| 33.3 ms超 | 2 / 2,400 | 0 / 2,400 |
| プロセスCPU時間 / 要求 | 16.11 ms | 12.25 ms |
| UIスレッド割り当て / 要求 | 186,038 B | 136,249 B |

Visual 数は両方43件でした。フルGC後の管理ヒープ増分は3.83 MiBから14.41 MiBでした。この値は計測区間で保持された文字描画や WPF のキャッシュも含み、旧方式で文字キャッシュが直前に一括消去されたかどうかにも左右されます。改善後の文字キャッシュは最大4,096件、行の描画の保持はビューポートの範囲です。描画間隔は WPF 内の計測値です。物理画面での60 FPS維持は未検証です。
## 100万行のソート

```powershell
dotnet run -c Release --no-build --project benchmarks/FastDataGrid.Benchmarks -- --sort-compare artifacts/sort-parallel-keys.json
```

100万行の名前列を、96 DPI の実ウィンドウで昇順・降順交互にソートしました。同じ Release ビルドとデータで、文字列を都度比較する経路と、照合キーを並列に準備して再利用する経路を比較しました。各方式の初回試行を除いた3試行を集計しました。選択項目を保持した状態で測定しています。

| 指標 | 直接比較 | 照合キーの再利用 |
| --- | ---: | ---: |
| UI上の値取得から比較開始までの中央値 | 114.9 ms | 105.3 ms |
| バックグラウンド処理とUIへの復帰の中央値 | 3,794.4 ms | 1,818.0 ms |
| ソート開始から表示順の反映までの中央値 | 3,909.4 ms | 1,936.0 ms |
| ソート開始から WPF Rendering までの中央値 | 3,913.8 ms | 1,940.9 ms |
| 入力優先度のタイマーが実行された間隔 p95 / 最大 | 16.7 / 31.7 ms | 16.9 / 36.8 ms |

文字列の照合キー準備は中央値716.9 msでした。一時領域は照合キー35.2 MiBと位置配列3.8 MiBで、ソートが終わると参照を保持しません。応答性は、8 ms 間隔で要求した Dispatcher の Input 優先度のタイマーで計測しました。画面への物理的な提示時刻は計測区間に含まれません。

### 分割ソートと同じ列の再ソート

```powershell
dotnet run -c Release --no-build --project benchmarks/FastDataGrid.Benchmarks -- --sort-fresh artifacts/sort-fresh.json
dotnet run -c Release --no-build --project benchmarks/FastDataGrid.Benchmarks -- --sort artifacts/sort-repeat.json
```

同じ100万行の名前列で、変更前後を同一環境の Release ビルドで比較しました。初回相当では毎回ソートを解除し、方向切り替えでは同じ列で昇順・降順を交互に指定しました。各方式の最初の試行を除外し、3試行の中央値を示します。

| ソート開始から WPF Rendering まで | 変更前 | 変更後 |
| --- | ---: | ---: |
| 初回相当 | 2,683 ms | 1,468 ms |
| 同じ列の昇順・降順切り替え | 2,683 ms | 638 ms |

初回相当では最大4並列で位置配列を分割ソートし、マージ用の整数配列を一時的に追加します。100万行で約3.8 MiBです。同じ列の再ソートでは、最新の値を読み取り、前回の順序が同値行の順序も含めて有効か検証します。有効な順序を逆向きにするときは同値行のまとまりを単位に反転します。

### 索引なしの UI Automation 行検索

100万行の末尾付近を、索引を指定せず、別プロセスから `FindItemByProperty()` で検索しました。各キー種別でウォームアップ後に20回計測した中央値です。

| キー | 変更前 | 変更後 |
| --- | ---: | ---: |
| 数字 | 104.09 ms | 53.30 ms |
| 日本語と記号を含むキー | 312.76 ms | 31.34 ms |
