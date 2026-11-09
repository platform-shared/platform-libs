using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Platform.Shared.Testing;

/// <summary>Checks of a service's EF model, the one its migrations are generated from; no database needed.</summary>
public static class SchemaChecks
{
    private const string ConcurrencyToken = "xmin";

    /// <summary>
    /// The shadow properties of the entities an assembly declares, the concurrency token aside. A shadow property is a
    /// column no code sets, usually from a relationship named by a string that matches no member.
    /// </summary>
    public static IReadOnlyList<string> ShadowProperties(IModel model, Assembly entities) =>
        model.GetEntityTypes()
            .Where(entity => entity.ClrType.Assembly == entities)
            .SelectMany(entity => entity.GetProperties()
                .Where(property => property.IsShadowProperty() && property.Name != ConcurrencyToken)
                .Select(property => $"{entity.DisplayName()}.{property.Name}"))
            .ToList();
}
