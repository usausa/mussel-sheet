namespace MusselSheet.Internal;

using System.Diagnostics.CodeAnalysis;

internal static class AppCall
{
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The app's code can throw anything. The exception of a setter becomes the error mark of the cell, the one of a computation marks its cell, and the others are thrown after the remaining computations have run")]
    public static Exception? Catch<T>(T state, Action<T> call)
    {
        try
        {
            call(state);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
