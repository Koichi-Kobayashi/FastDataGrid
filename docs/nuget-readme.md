# FastDataGrid

FastDataGrid は .NET 10 と .NET 11 に対応する Windows 向けの WPF データグリッドです。表示範囲の行と列だけを描画し、一覧の選択、列の並べ替えとサイズ変更、UI Automation に対応します。

## インストール

対象の .NET SDK をインストールした Windows 環境で実行します。例は .NET 10 用です。.NET 11 用のプロジェクトを新規作成する場合は、1行目の `net10.0` を `net11.0` に置き換えてください。既存の WPF プロジェクトでは、2行目のプロジェクト名を置き換えてください。

```powershell
dotnet new wpf -n QuickStart -f net10.0
dotnet add QuickStart/QuickStart.csproj package FastDataGrid --version 0.1.0-preview.1
```

## 一覧を表示する

`MainWindow.xaml` を置き換えます。`Grid` に置くことで、一覧の高さがウィンドウの表示領域に収まります。

```xml
<Window x:Class="QuickStart.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:fast="clr-namespace:FastDataGrid;assembly=FastDataGrid"
        Title="FastDataGrid quick start" Width="480" Height="280">
    <Grid Margin="12">
        <fast:FastDataGrid x:Name="FilesGrid" ItemsSource="{Binding Files}">
            <fast:FastDataGrid.Columns>
                <fast:FastDataGridTextColumn Header="名前" Width="260" Binding="{Binding Name}" />
                <fast:FastDataGridTextColumn Header="サイズ" Width="100" Binding="{Binding Size}" />
            </fast:FastDataGrid.Columns>
        </fast:FastDataGrid>
    </Grid>
</Window>
```

`MainWindow.xaml.cs` でファイル一覧を用意し、ウィンドウをバインディング元にします。

```csharp
using System.Collections.ObjectModel;
using System.Windows;

namespace QuickStart;

public partial class MainWindow : Window
{
    public ObservableCollection<FileRow> Files { get; } =
    [
        new("README.md", 2048),
        new("Notes.txt", 512)
    ];

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
    }
}

public sealed record FileRow(string Name, long Size);
```

`dotnet run --project QuickStart/QuickStart.csproj` で二つのファイルを表示できます。列見出しをクリックすると、その列で並べ替えられます。

大きな一覧では `IList` または `IReadOnlyList<T>` をデータソースに使うと、行をインデックスで取得できます。行の追加・削除を画面に反映する場合は、例のように `ObservableCollection<T>` を使えます。

このパッケージはプレビュー版です。対応機能と利用例はリポジトリで確認できます。 [FastDataGrid](https://github.com/Koichi-Kobayashi/FastDataGrid)
