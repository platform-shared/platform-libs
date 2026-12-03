namespace Clean;

/// <summary>Code that keeps every rule: it builds.</summary>
public static class Greeting
{
    /// <summary>A greeting with the time it was made.</summary>
    /// <param name="name">Whom it greets; the services it takes need no word.</param>
    public static async Task<string> ForAsync(string name, TimeProvider time, CancellationToken ct)
    {
        await Task.Delay(1, ct);
        return $"{name}, {time.GetUtcNow():O}";
    }
}
