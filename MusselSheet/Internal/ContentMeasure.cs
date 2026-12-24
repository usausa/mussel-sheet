namespace MusselSheet.Internal;

internal sealed class ContentMeasure(SheetStyles cellStyles)
{
    private readonly Dictionary<ResolvedCellSettings, int> settingsStyles = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<MeasureStyle, int> styleIndex = [];

    private readonly Dictionary<(int Style, int? Width, string Text), int> lineIndex = [];

    private readonly List<MeasureStyle> styles = [];

    private readonly List<MeasureBlock> blocks = [];

    public IReadOnlyList<MeasureStyle> Styles => styles;

    public IReadOnlyList<MeasureBlock> Blocks => blocks;

    public int StyleOf(ResolvedCellSettings settings, CellStyle? patch)
    {
        if (patch is not (null or { HorizontalAlignment: null, Bold: null, Italic: null, FontSize: null, IndentLevel: null, CssClass: null }))
        {
            return StyleOf(settings, patch, default, null, null);
        }

        if (!settingsStyles.TryGetValue(settings, out var index))
        {
            index = StyleOf(settings, null, default, null, null);
            settingsStyles.Add(settings, index);
        }

        return index;
    }

    public int StyleOf(ResolvedCellSettings settings, CellStyle? patch, CellEdges edges, CellBorder? left, CellBorder? top)
    {
        var name = cellStyles.GetCellClass(settings, edges, left, top);
        var css = patch is null
            ? null
            : SheetStyles.GetValueStyle(settings, new CellStyle
            {
                HorizontalAlignment = patch.HorizontalAlignment,
                Bold = patch.Bold,
                Italic = patch.Italic,
                FontSize = patch.FontSize,
                IndentLevel = patch.IndentLevel
            });
        return StyleOf(new MeasureStyle(String.IsNullOrWhiteSpace(patch?.CssClass) ? name : $"{name} {patch.CssClass.Trim()}", css, SheetStyles.GetCheckClass(settings, null)));
    }

    public int StyleOf(MeasureStyle style)
    {
        if (!styleIndex.TryGetValue(style, out var index))
        {
            index = styles.Count;
            styles.Add(style);
            styleIndex.Add(style, index);
        }

        return index;
    }

    public int Add(int style, IReadOnlyList<string> texts) => Add(new MeasureBlock(style, null, texts));

    public int Add(int style, int? width, string text)
    {
        if (!lineIndex.TryGetValue((style, width, text), out var index))
        {
            index = Add(new MeasureBlock(style, width, [text]));
            lineIndex.Add((style, width, text), index);
        }

        return index;
    }

    private int Add(MeasureBlock block)
    {
        blocks.Add(block);
        return blocks.Count - 1;
    }
}
