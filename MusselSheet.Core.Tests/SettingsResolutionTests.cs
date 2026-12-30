namespace MusselSheet;

using MusselSheet.Internal;

public sealed class SettingsResolutionTests
{
    [Fact]
    public void CellWithoutSettingsUsesDefaults()
    {
        var sheet = new Sheet(3, 3);

        var settings = sheet.GetSettings(1, 1);

        Assert.Equal(ResolvedCellSettings.Default, settings);
        Assert.Equal(CellKind.Text, settings.Kind);
        Assert.False(settings.IsInputDisabled);
        Assert.Empty(settings.Items);
        Assert.Same(ResolvedCellBorders.None, settings.Style.Borders);
    }

    [Fact]
    public void LaterSettingWinsWhereRangesOverlap()
    {
        var sheet = new Sheet(5, 5);
        sheet.Configure(CellRange.Parse("A1:C3"), c => c.Kind = CellKind.Number);
        sheet.Configure(CellRange.Parse("B2:D4"), c => c.Kind = CellKind.Date);

        Assert.Equal(CellKind.Number, sheet.GetSettings(0, 0).Kind);
        Assert.Equal(CellKind.Date, sheet.GetSettings(1, 1).Kind);
        Assert.Equal(CellKind.Date, sheet.GetSettings(3, 3).Kind);
        Assert.Equal(CellKind.Text, sheet.GetSettings(4, 4).Kind);
    }

    [Fact]
    public void UnsetPropertiesKeepEarlierValues()
    {
        var sheet = new Sheet(5, 5);
        sheet.Configure(CellRange.Columns(1, 1), c =>
        {
            c.Kind = CellKind.Number;
            c.Format = "N0";
            c.Required = true;
        });
        sheet.Configure(CellRange.Rows(2, 2), c => c.ReadOnly = true);

        var settings = sheet.GetSettings(2, 1);

        Assert.Equal(CellKind.Number, settings.Kind);
        Assert.Equal("N0", settings.Format);
        Assert.True(settings.Required);
        Assert.True(settings.ReadOnly);
        Assert.True(settings.IsInputDisabled);
        Assert.False(sheet.GetSettings(1, 1).ReadOnly);
    }

    [Fact]
    public void LaterSettingCanTurnAnOptionOff()
    {
        var sheet = new Sheet(3, 3);
        sheet.Configure(CellRange.All, c => c.ReadOnly = true);
        sheet.Configure(CellRange.Cell(1, 1), c => c.ReadOnly = false);

        Assert.True(sheet.GetSettings(0, 0).ReadOnly);
        Assert.False(sheet.GetSettings(1, 1).ReadOnly);
    }

    [Fact]
    public void TheMoveOrderOfALaterRuleWinsAndOtherRulesKeepIt()
    {
        var sheet = new Sheet(3, 3);
        sheet.Configure(CellRange.Rows(0, 1), static c => c.MoveOrder = 3);
        sheet.Configure(CellRange.Cell(1, 1), static c => c.MoveOrder = -1);
        sheet.Configure(CellRange.Cell(1, 1), static c => c.TabStop = false);

        Assert.Equal(3, sheet.GetSettings(0, 0).MoveOrder);
        Assert.Equal(-1, sheet.GetSettings(1, 1).MoveOrder);
        Assert.Null(sheet.GetSettings(2, 2).MoveOrder);

        sheet.InsertRows(2, 1);
        sheet.DeleteRows(0, 1);
        int?[] orders = [3, -1, 3, 3, -1, 3, null, null, null];
        Assert.Equal(orders, Enumerable.Range(0, 9).Select(i => sheet.GetSettings(i / 3, i % 3).MoveOrder));
    }

    [Fact]
    public void CellsAreTabStopsUntilARuleTurnsItOff()
    {
        var sheet = new Sheet(3, 3);
        sheet.Configure(CellRange.Rows(1, 2), c => c.TabStop = false);
        sheet.Configure(CellRange.Cell(2, 2), c => c.TabStop = true);
        sheet.Configure(CellRange.Cell(1, 1), c => c.Kind = CellKind.Number);

        Assert.True(sheet.GetSettings(0, 0).TabStop);
        Assert.False(sheet.GetSettings(1, 1).TabStop);
        Assert.False(sheet.GetSettings(2, 0).TabStop);
        Assert.True(sheet.GetSettings(2, 2).TabStop);
        Assert.False(sheet.GetSettings(1, 1).IsInputDisabled);
    }

    [Fact]
    public void AutoAdvanceIsOffUntilARuleTurnsItOn()
    {
        var sheet = new Sheet(3, 3);
        sheet.Configure(CellRange.Rows(1, 2), c => c.AutoAdvanceEnabled = true);
        sheet.Configure(CellRange.Cell(2, 2), c => c.AutoAdvanceEnabled = false);
        sheet.Configure(CellRange.Cell(1, 1), c => c.MaxLength = 4);

        Assert.False(sheet.GetSettings(0, 0).AutoAdvanceEnabled);
        Assert.True(sheet.GetSettings(1, 1).AutoAdvanceEnabled);
        Assert.True(sheet.GetSettings(2, 0).AutoAdvanceEnabled);
        Assert.False(sheet.GetSettings(2, 2).AutoAdvanceEnabled);
    }

    [Fact]
    public void LabelIsInputDisabled()
    {
        var sheet = new Sheet(2, 2);
        sheet[0, 0].Configure(c => c.Kind = CellKind.Label);

        var settings = sheet.GetSettings(0, 0);

        Assert.True(settings.IsInputDisabled);
        Assert.False(settings.ReadOnly);
        Assert.False(sheet.GetSettings(0, 1).IsInputDisabled);
    }

    [Fact]
    public void StyleMergesPerProperty()
    {
        var sheet = new Sheet(3, 3);
        sheet.Configure(CellRange.All, c =>
        {
            c.Style.FillColor = "#eee";
            c.Style.Bold = true;
        });
        sheet.Configure(CellRange.Cell(1, 1), c =>
        {
            c.Style.FillColor = "#fff";
            c.Style.HorizontalAlignment = HorizontalAlignment.Right;
        });

        var style = sheet.GetSettings(1, 1).Style;

        Assert.Equal("#fff", style.FillColor);
        Assert.True(style.Bold);
        Assert.Equal(HorizontalAlignment.Right, style.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, style.VerticalAlignment);
        Assert.Equal("#eee", sheet.GetSettings(0, 0).Style.FillColor);
    }

    [Fact]
    public void BordersMergePerSide()
    {
        var sheet = new Sheet(3, 3);
        sheet.Configure(CellRange.All, c => c.Style.Borders = CellBorders.All(CellBorder.Thin));
        sheet.Configure(CellRange.Cell(1, 1), c =>
        {
            c.Style.Borders.Top = CellBorder.Thick.WithColor("red");
            c.Style.Borders.Left = CellBorder.None;
        });

        var borders = sheet.GetSettings(1, 1).Style.Borders;

        Assert.Equal(new CellBorder(BorderLineStyle.Thick, "red"), borders.Top);
        Assert.Equal(CellBorder.Thin, borders.Right);
        Assert.Equal(CellBorder.Thin, borders.Bottom);
        Assert.Equal(CellBorder.None, borders.Left);
    }

    [Fact]
    public void SetOutlineDrawsOnlyTheOuterEdges()
    {
        var sheet = new Sheet(5, 5);

        sheet.Range("B2:D4").BorderAround(CellBorder.Medium);

        Assert.Equal(new ResolvedCellBorders(CellBorder.Medium, null, null, CellBorder.Medium), sheet.GetSettings(1, 1).Style.Borders);
        Assert.Equal(new ResolvedCellBorders(null, CellBorder.Medium, CellBorder.Medium, null), sheet.GetSettings(3, 3).Style.Borders);
        Assert.Equal(new ResolvedCellBorders(CellBorder.Medium, null, null, null), sheet.GetSettings(1, 2).Style.Borders);
        Assert.Same(ResolvedCellBorders.None, sheet.GetSettings(2, 2).Style.Borders);
        Assert.Same(ResolvedCellBorders.None, sheet.GetSettings(0, 0).Style.Borders);
    }

    [Fact]
    public void ConfigureCopiesThePatch()
    {
        var sheet = new Sheet(2, 2);
        var patch = new CellSettings { Kind = CellKind.Number };
        patch.Style.Borders.Top = CellBorder.Thin;
        sheet.Configure(CellRange.All, patch);

        patch.Kind = CellKind.Date;
        patch.Style.Borders.Top = CellBorder.Thick;

        var settings = sheet.GetSettings(0, 0);
        Assert.Equal(CellKind.Number, settings.Kind);
        Assert.Equal(CellBorder.Thin, settings.Style.Borders.Top);
    }

    [Fact]
    public void ListItemsCanBeWrittenAsStrings()
    {
        var sheet = new Sheet(1, 1);
        sheet[0, 0].Configure(c =>
        {
            c.Kind = CellKind.List;
            c.Items = ["総務部", new CellListItem("S", "営業部")];
        });

        var items = sheet.GetSettings(0, 0).Items;

        Assert.Equal(2, items.Count);
        Assert.Equal("総務部", items[0].DisplayText);
        Assert.Equal("S", items[1].Value);
        Assert.Equal("営業部", items[1].DisplayText);
    }

    [Fact]
    public void BoundsAcceptNumbersDatesAndTimes()
    {
        var sheet = new Sheet(1, 3);
        sheet[0, 0].Configure(c =>
        {
            c.Minimum = 0;
            c.Maximum = 99.5m;
        });
        sheet[0, 1].Configure(c => c.Maximum = new DateOnly(2026, 12, 31));
        sheet[0, 2].Configure(c => c.Minimum = new TimeOnly(9, 0));

        Assert.Equal(0m, sheet.GetSettings(0, 0).Minimum?.Number);
        Assert.Equal(99.5m, sheet.GetSettings(0, 0).Maximum?.Number);
        Assert.Equal(new DateOnly(2026, 12, 31), sheet.GetSettings(0, 1).Maximum?.Date);
        Assert.Null(sheet.GetSettings(0, 1).Maximum?.Number);
        Assert.Equal(new TimeOnly(9, 0), sheet.GetSettings(0, 2).Minimum?.Time);
    }

    [Fact]
    public void ValidatorIsPassedThrough()
    {
        var sheet = new Sheet(1, 1);
        sheet[0, 0].Configure(c => c.Validator = RejectLongText);

        var validator = sheet.GetSettings(0, 0).Validator;

        Assert.NotNull(validator);
        Assert.Equal("4文字以上は入力できません", validator(new CellValidationContext(sheet, new CellAddress(0, 0), null, "abcd")));
        Assert.Null(validator(new CellValidationContext(sheet, new CellAddress(0, 0), null, "abc")));
    }

    [Fact]
    public void NewRuleIsReflectedImmediately()
    {
        var sheet = new Sheet(2, 2);
        Assert.Equal(CellKind.Text, sheet.GetSettings(0, 0).Kind);

        sheet.Configure(CellRange.All, c => c.Kind = CellKind.Number);

        Assert.Equal(CellKind.Number, sheet.GetSettings(0, 0).Kind);
    }

    [Fact]
    public void CellsWithTheSameSettingsShareOneInstance()
    {
        var sheet = new Sheet(3, 3);
        sheet.Configure(CellRange.Columns(0, 1), c => c.Kind = CellKind.Number);

        Assert.Same(sheet.GetSettings(0, 0), sheet.GetSettings(2, 1));
    }

    [Fact]
    public void CellsAreResolvedTheSameInAnyOrderBetweenChanges()
    {
        const int size = 6;
        uint[] state = [28];
        for (var round = 0; round < 60; round++)
        {
            var sheet = new Sheet(size, size);
            var row = 0;
            for (var step = 0; step < 40; step++)
            {
                var number = (round * 100) + step;
                switch (Next(6))
                {
                    case 0:
                        sheet.Configure(NextRange(), c => c.Style.FontSize = number);
                        break;
                    case 1:
                        sheet.Configure(NextRange(), c => c.Style.Borders = NextBorders(number));
                        break;
                    case 2:
                        sheet.InsertRows(Next(sheet.RowCount), 1);
                        sheet.DeleteRows(Next(sheet.RowCount), 1);
                        break;
                }

                row = Next(3) == 0 ? Next(size) : row;
                var column = Next(size);
                Assert.Equal(sheet.Rules.LastOrDefault(x => x.Range.Contains(row, column) && (x.Settings.Style.FontSize is not null))?.Settings.Style.FontSize, sheet.GetSettings(row, column).Style.FontSize);
                Assert.Equal(EdgesOf(sheet, row, column), sheet.GetEdges(row, column));
            }
        }

        int Next(int count)
        {
            state[0] = unchecked((state[0] * 1103515245u) + 12345u);
            return (int)((state[0] >> 16) % (uint)count);
        }

        CellRange NextRange()
        {
            var (top, left) = (Next(size), Next(size));
            return Next(5) switch
            {
                0 => CellRange.Columns(left, left),
                1 => CellRange.Rows(top, top),
                _ => new CellRange(top, left, top + Next(size - top), left + Next(size - left))
            };
        }

        CellBorders NextBorders(int number)
        {
            var line = new CellBorder(BorderLineStyle.Thin, $"#{number:x6}");
            var borders = new CellBorders();
            switch (Next(4))
            {
                case 0:
                    borders.Top = line;
                    break;
                case 1:
                    borders.Right = line;
                    break;
                case 2:
                    borders.Bottom = line;
                    break;
                default:
                    borders.Left = line;
                    break;
            }

            return borders;
        }
    }

    private static CellEdges EdgesOf(Sheet sheet, int row, int column)
    {
        CellBorder? right = null;
        CellBorder? bottom = null;
        foreach (var (range, settings) in sheet.Rules)
        {
            var borders = settings.Style.Borders;
            right = (range.Contains(row, column) ? borders.Right : null) ?? right;
            bottom = (range.Contains(row, column) ? borders.Bottom : null) ?? bottom;
            right = ((column + 1 < sheet.ColumnCount) && range.Contains(row, column + 1) ? borders.Left : null) ?? right;
            bottom = ((row + 1 < sheet.RowCount) && range.Contains(row + 1, column) ? borders.Top : null) ?? bottom;
        }

        return new CellEdges(right, bottom);
    }

    private static string? RejectLongText(CellValidationContext context) => context.Text.Length > 3 ? "4文字以上は入力できません" : null;
}
