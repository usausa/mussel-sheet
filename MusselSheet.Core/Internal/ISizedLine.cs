namespace MusselSheet.Internal;

internal interface ISizedLine
{
    int Index { get; }

    int? Size { get; set; }

    bool Hidden { get; set; }

    int ActualSize { get; }
}
