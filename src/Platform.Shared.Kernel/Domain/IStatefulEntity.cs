namespace Platform.Shared.Kernel.Domain;

/// <summary>
/// Marker interface for stateful entities (state machines).
/// The infrastructure layer (StateHistoryInterceptor) automatically writes
/// state transitions to append-only journal tables for entities implementing this interface.
/// </summary>
public interface IStatefulEntity
{
}
