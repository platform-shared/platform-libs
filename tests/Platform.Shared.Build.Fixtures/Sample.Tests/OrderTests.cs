namespace Sample.Tests;

/// <summary>A test may take a random id and the current time for its data; its name reads with underscores.</summary>
public static class OrderTests
{
    public static string Unknown_ShouldBeNamed() => $"{Guid.NewGuid()} {DateTime.UtcNow:O}";
}
