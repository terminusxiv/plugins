namespace TerminusScript;

public sealed class ActionBudget(int perMinute)
{
    private readonly Queue<long> taken = new();
    private readonly Lock gate = new();

    public bool TryTake()
    {
        var now = Environment.TickCount64;
        lock (gate)
        {
            while (taken.Count > 0 && now - taken.Peek() >= 60_000) taken.Dequeue();
            if (taken.Count >= perMinute) return false;
            taken.Enqueue(now);
            return true;
        }
    }
}
