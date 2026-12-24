namespace MusselSheet.Internal;

internal interface ISizedLine
{
    int? Size { get; set; }

    int ActualSize { get; }
}
