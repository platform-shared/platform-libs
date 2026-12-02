namespace Platform.Shared.Kernel.Domain;

/// <summary>
/// Something that happened to an aggregate, recorded by it and taken at its next save, where the service's mapper turns
/// it into an integration event — or into none.
/// </summary>
public interface IDomainEvent
{
}
