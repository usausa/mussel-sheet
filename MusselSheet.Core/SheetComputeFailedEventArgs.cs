namespace MusselSheet;

public sealed class SheetComputeFailedEventArgs : EventArgs
{
    public CellAddress Address { get; }

    public Exception Exception { get; }

    public SheetComputeFailedEventArgs(CellAddress address, Exception exception)
    {
        Address = address;
        Exception = exception;
    }
}
