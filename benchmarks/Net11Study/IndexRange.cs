namespace FastDataGrid;

// RowOrder.SourceRanges uses these members. The sorting benchmarks do not call it.
internal readonly record struct IndexRange(int Start, int End);
