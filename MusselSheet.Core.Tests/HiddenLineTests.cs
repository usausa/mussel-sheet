namespace MusselSheet;

using MusselSheet.Internal;

public sealed class HiddenLineTests
{
    [Fact]
    public void AHiddenRowOrColumnTakesNoSpaceAndKeepsItsSize()
    {
        var sheet = new Sheet(2, 2);
        sheet.Rows[0].Height = 40;
        sheet.Columns[1].Width = 150;

        (sheet.Rows[0].Hidden, sheet.Columns[1].Hidden) = (true, true);

        Assert.Equal((0, 0), (sheet.Rows[0].ActualHeight, sheet.Columns[1].ActualWidth));
        Assert.Equal((40, 150), (sheet.Rows[0].Height, sheet.Columns[1].Width));
        (sheet.Rows[0].Hidden, sheet.Columns[1].Hidden) = (false, false);
        Assert.Equal((40, 150), (sheet.Rows[0].ActualHeight, sheet.Columns[1].ActualWidth));
    }

    [Fact]
    public void HidingRaisesOneLayoutChangeOnlyWhenItChanges()
    {
        var sheet = new Sheet(2, 2);
        var kinds = new List<SheetChangeKind>();
        sheet.Changed += (_, e) => kinds.Add(e.Kind);

        sheet.Rows[0].Hidden = true;
        sheet.Rows[0].Hidden = true;
        sheet.Columns[0].Hidden = true;
        sheet.Columns[0].Hidden = false;
        sheet.Columns[1].Hidden = false;

        Assert.Equal([SheetChangeKind.Layout, SheetChangeKind.Layout, SheetChangeKind.Layout], kinds);
    }

    [Fact]
    public void HiddenRowsAndColumnsKeepTheirMarkAsOthersAreInsertedAndDeleted()
    {
        var sheet = new Sheet(3, 3);
        (sheet.Rows[1].Hidden, sheet.Columns[1].Hidden) = (true, true);

        sheet.InsertRows(1, 1);
        sheet.InsertColumns(2, 1);
        sheet.DeleteRows(0, 1);

        Assert.Equal([false, true, false], sheet.Rows.Select(static x => x.Hidden));
        Assert.Equal([false, true, false, false], sheet.Columns.Select(static x => x.Hidden));
    }

    [Fact]
    public void ADesignKeepsHiddenRowsAndColumnsWithTheirSizes()
    {
        var sheet = new Sheet(3, 3);
        sheet.Rows[1].Hidden = true;
        sheet.Columns[2].Width = 150;
        sheet.Columns[2].Hidden = true;

        var json = SheetDesignJson.Write(sheet.ToDesign());
        var copy = Sheet.FromDesign(SheetDesignJson.Read(json));

        Assert.Equal([false, true, false], copy.Rows.Select(static x => x.Hidden));
        Assert.Equal([false, false, true], copy.Columns.Select(static x => x.Hidden));
        Assert.Null(copy.Rows[1].Height);
        Assert.Equal(150, copy.Columns[2].Width);
    }

    [Fact]
    public void ADesignWritesHiddenOnlyForHiddenRowsAndColumns()
    {
        var sheet = new Sheet(2, 2);
        sheet.Rows[0].Height = 40;
        sheet.Columns[0].Width = 150;

        Assert.DoesNotContain("hidden", SheetDesignJson.Write(sheet.ToDesign()), StringComparison.Ordinal);
        sheet.Columns[1].Hidden = true;

        Assert.Contains("\"hidden\": true", SheetDesignJson.Write(sheet.ToDesign()), StringComparison.Ordinal);
    }

    [Fact]
    public void HidingSeveralLinesRaisesOneChangeAndSkipsOnesThatAreGone()
    {
        var sheet = new Sheet(3, 1);
        var gone = sheet.Rows[2];
        sheet.DeleteRows(2, 1);
        var kinds = new List<SheetChangeKind>();
        sheet.Changed += (_, e) => kinds.Add(e.Kind);
        ISizedLine[] lines = [sheet.Rows[0], sheet.Rows[1], gone];

        Assert.True(sheet.Hide(lines, true));
        Assert.False(sheet.Hide(lines, true));

        Assert.Equal([SheetChangeKind.Layout], kinds);
        Assert.False(gone.Hidden);
    }
}
