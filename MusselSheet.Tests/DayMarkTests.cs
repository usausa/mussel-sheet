namespace MusselSheet;

using System.Text.Json;

using MusselSheet.Internal;

public sealed class DayMarkTests : BunitContext
{
    public DayMarkTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void MarksAreReadForTheDaysTheScriptAsksAndKeepOnlySafeColors()
    {
        var cut = Render<MusselSheetView>(static p => p
            .Add(static x => x.Sheet, new Sheet(1, 1))
            .Add(static x => x.DayMark, static day => day.Day switch
            {
                2 => new SheetDayMark { Label = "Holiday", Off = true, Color = " #d93025 " },
                3 => new SheetDayMark { Label = string.Empty, Color = "url(x)" },
                4 => new SheetDayMark(),
                _ => null
            }));

        var marks = cut.Instance.GetDayMarks("2026-11-01", 4);

        Assert.Equal(4, marks.Count);
        Assert.Null(marks[0]);
        Assert.Equal(new ScriptDayMark("Holiday", true, "#d93025"), marks[1]);
        Assert.Equal(new ScriptDayMark(null, null, null), marks[2]);
        Assert.Equal(new ScriptDayMark(null, null, null), marks[3]);
    }

    [Theory]
    [InlineData("2026-11-01", 100, 42)]
    [InlineData("2026-11-01", -1, 0)]
    [InlineData("9999-12-30", 42, 2)]
    [InlineData("11/01/2026", 42, 0)]
    public void TheDaysAreLimitedToTheMonthGridAndTheCalendar(string start, int count, int expected)
    {
        var cut = Render<MusselSheetView>(static p => p
            .Add(static x => x.Sheet, new Sheet(1, 1))
            .Add(static x => x.DayMark, static _ => new SheetDayMark { Off = true }));

        Assert.Equal(expected, cut.Instance.GetDayMarks(start, count).Count);
    }

    [Fact]
    public void TheScriptAsksForMarksOnlyWhenTheViewHasDayMark()
    {
        var without = Render<MusselSheetView>(static p => p.Add(static x => x.Sheet, new Sheet(1, 1)));
        Render<MusselSheetView>(static p => p
            .Add(static x => x.Sheet, new Sheet(1, 1))
            .Add(static x => x.DayMark, static _ => null));

        Assert.Equal([false, true], JSInterop.Invocations["attach"].Select(static x => ((JsonElement)x.Arguments[2]!).GetProperty("dayMarks").GetBoolean()));
        Assert.Empty(without.Instance.GetDayMarks("2026-11-01", 42));
    }
}
