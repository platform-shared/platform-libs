using NUnit.Framework;

namespace Platform.Shared.Testing;

/// <summary>
/// The step log of an integration test: one short line per Arrange / Act / Assert step, written to the
/// running test's own output. A green run stays quiet; a failing test shows what it set up, did and expected
/// in <c>dotnet test</c>; every test's steps show with <c>--logger "console;verbosity=detailed"</c>.
/// Name the step by what it means ("a consumer that fails twice"), not by the code it runs.
/// </summary>
public static class TestLog
{
    /// <summary>A step that sets the test up: <c>[Arrange] {step}</c>.</summary>
    public static void Arrange(string step) => Write("Arrange", step);

    /// <summary>The step the test is about: <c>[Act] {step}</c>.</summary>
    public static void Act(string step) => Write("Act", step);

    /// <summary>A step that checks the outcome: <c>[Assert] {step}</c>.</summary>
    public static void Assert(string step) => Write("Assert", step);

    private static void Write(string phase, string step) => TestContext.Out.WriteLine($"[{phase}] {step}");
}
