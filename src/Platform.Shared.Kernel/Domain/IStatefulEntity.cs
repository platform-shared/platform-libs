namespace Platform.Shared.Kernel.Domain;

/// <summary>
/// An entity whose state changes (a state machine): a save hands it to the service's state history writer, which journals
/// the transition — when the service registers one.
/// </summary>
public interface IStatefulEntity
{
}
