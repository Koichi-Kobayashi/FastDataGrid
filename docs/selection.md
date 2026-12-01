# 選択

現段階で、クリックはグリッドにキーボードフォーカスを移し、矢印キーと PageUp / PageDown、Home / End はスクロールを操作します。行・セル選択および Selection UIA パターンは Phase 2 の対象です。

次の設計では行インデックスに対応する範囲集合を使い、連続範囲と全件をまとめて表現します。現在行と Shift の基点は選択範囲と分けて保持し、Ctrl の変更は差分にします。公開 API には SelectedItem / SelectedIndex の DependencyProperty と、選択変更の RoutedEvent を検討します。安定キーを提供された場合は元データの差分や表示順の変更後に対象を再照合します。選択件数に応じた行 Visual や AutomationPeer は作成せず、SelectionProvider 経由で大量選択を取り出す場合のコストは別途計測します。

