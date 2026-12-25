namespace MusselSheet;

using System.Reflection;

public sealed class AsyncMethodTests
{
    [Fact]
    public void PublicMethodsReturnTask()
    {
        var names = typeof(MusselSheetView).Assembly.GetExportedTypes()
            .Concat(typeof(Sheet).Assembly.GetExportedTypes())
            .SelectMany(static x => x.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(static x => (x.Name != nameof(IAsyncDisposable.DisposeAsync)) && x.ReturnType.Name.StartsWith(nameof(ValueTask), StringComparison.Ordinal))
            .Select(static x => $"{x.DeclaringType!.Name}.{x.Name}");

        Assert.Empty(names);
    }
}
