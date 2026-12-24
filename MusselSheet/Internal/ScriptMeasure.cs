namespace MusselSheet.Internal;

internal sealed record ScriptMeasure(IReadOnlyList<MeasureStyle> Styles, IReadOnlyList<MeasureBlock> Blocks);

internal sealed record MeasureStyle(string Class, string? Css = null, string? Check = null);

internal sealed record MeasureBlock(int Style, int? Width, IReadOnlyList<string> Texts);

internal readonly record struct MeasureCell(int Row, int Column, ResolvedCellSettings Settings, string Text, CellStyle? Patch);
