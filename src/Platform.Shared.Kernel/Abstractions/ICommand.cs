namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// Marker interface for CQRS commands. Command records implement this alongside
/// MediatR's <c>IRequest&lt;TResponse&gt;</c> so that the platform
/// <c>SaveChangesBehavior</c> can be scoped to commands only — queries never
/// trigger persistence.
/// Defined in Kernel (no external dependencies) so the Application layer can
/// implement it without pulling MediatR into the Domain layer.
/// </summary>
public interface ICommand<TResponse>
{
}
