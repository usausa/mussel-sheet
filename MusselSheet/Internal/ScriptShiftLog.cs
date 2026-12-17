namespace MusselSheet.Internal;

internal sealed class ScriptShiftLog
{
    private readonly Queue<(int Version, ScriptShift Shift)> entries = new();

    private int oldest;

    private int waiting;

    public int Version { get; private set; }

    public void Restart()
    {
        Version++;
        oldest = Version;
        entries.Clear();
    }

    public void Add(ScriptShift shift)
    {
        Version++;
        entries.Enqueue((Version, shift));
    }

    public void Arrive() => waiting++;

    public ScriptShift[]? Take(int version)
    {
        waiting--;
        var shifts = Since(version);
        if (shifts is not null)
        {
            Forget(version);
        }

        return shifts;
    }

    public ScriptShift[]? Since(int version) =>
        version < oldest ? null : [.. entries.Where(x => x.Version > version).Select(static x => x.Shift)];

    public void Applied(int version)
    {
        if (waiting == 0)
        {
            Forget(version);
        }
    }

    private void Forget(int version)
    {
        while (entries.TryPeek(out var entry) && (entry.Version <= version))
        {
            entries.Dequeue();
        }

        oldest = Math.Max(oldest, version);
    }
}
