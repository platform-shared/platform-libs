namespace Clean;

/// <summary>Code that keeps every rule: it builds.</summary>
public static class Greeting
{
    public static async Task<string> ForAsync(string name, TimeProvider time, CancellationToken ct)
    {
        await Task.Delay(1, ct);
        return $"{name}, {time.GetUtcNow():O}";
    }
}
