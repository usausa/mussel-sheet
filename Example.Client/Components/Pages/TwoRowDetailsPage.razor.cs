namespace Example.Client.Components.Pages;

public sealed partial class TwoRowDetailsPage
{
    private const int Records = 5;

    private const int FirstRecordRow = 2;

    private readonly SheetEventLog log = new();

    private readonly Sheet sheet = CreateSheet();

    private static Sheet CreateSheet()
    {
        var sheet = new Sheet(FirstRecordRow + (Records * 2), 3) { MoveGroupEndMode = SheetMoveGroupEndMode.NextGroup };
        int[] widths = [60, 220, 120];
        using (sheet.BeginUpdate())
        {
            for (var c = 0; c < widths.Length; c++)
            {
                sheet.Columns[c].Width = widths[c];
            }

            sheet.Range("A1:C2").Configure(static c =>
            {
                c.Kind = CellKind.Label;
                c.Style.Bold = true;
                c.Style.FillColor = "#eef2f7";
                c.Style.HorizontalAlignment = HorizontalAlignment.Center;
            });
            sheet.Range("A1:A2").Merge();
            sheet.SetValues(0, 0,
            [
                ["No.", "Item code", "Quantity"],
                [null, "Item name", "Unit price"]
            ]);

            for (var i = 0; i < Records; i++)
            {
                var top = FirstRecordRow + (i * 2) + 1;
                var group = $"r{i}";
                sheet.Range($"A{top}:A{top + 1}").Merge();
                sheet.Range($"A{top}").Configure(static c =>
                {
                    c.Kind = CellKind.Label;
                    c.Style.HorizontalAlignment = HorizontalAlignment.Center;
                    c.Style.VerticalAlignment = VerticalAlignment.Center;
                });
                sheet[$"A{top}"].Value = i + 1;
                sheet.Range($"B{top}:C{top + 1}").Configure(c => c.MoveGroup = group);
                sheet.Range($"B{top}").Configure(static c => c.ImeMode = ImeMode.Off);
                sheet.Range($"C{top}:C{top + 1}").Configure(static c =>
                {
                    c.Kind = CellKind.Number;
                    c.Format = "N0";
                    c.Minimum = 0;
                    c.ImeMode = ImeMode.Off;
                });
            }

            sheet.Range($"A1:C{FirstRecordRow + (Records * 2)}").Configure(static c => c.Style.Borders = CellBorders.All(CellBorder.Thin));
            sheet.SetValues(FirstRecordRow, 1,
            [
                ["10021", 10m],
                ["Copy paper (A4)", 450m],
                ["20480", 50m],
                ["Ballpoint pen (black)", 120m]
            ]);
        }

        return sheet;
    }
}
