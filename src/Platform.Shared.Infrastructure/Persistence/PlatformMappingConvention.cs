using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Kernel.Domain;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// The platform's own mapping, applied to every model built on <c>UsePlatformNpgsql</c> as an EF Core convention — so
/// it holds for an entity whose configuration forgets it, and an explicit configuration of the same still wins:
/// every aggregate root's optimistic concurrency on <see cref="PlatformMapping.ConcurrencyToken"/>, and the bound of
/// an auditable entity's "who" columns. It runs first among the conventions that finalize a model, so the provider's
/// own (the column types) see the properties it adds.
/// </summary>
internal sealed class PlatformMappingConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (typeof(IAuditable).IsAssignableFrom(entityType.ClrType))
            {
                entityType.FindProperty(nameof(IAuditable.CreatedBy))?.Builder.HasMaxLength(PlatformMapping.AuditActorMaxLength);
                entityType.FindProperty(nameof(IAuditable.UpdatedBy))?.Builder.HasMaxLength(PlatformMapping.AuditActorMaxLength);
            }

            if (entityType.BaseType is null && !entityType.IsOwned() && IsAggregateRoot(entityType.ClrType))
            {
                // What PropertyBuilder.IsRowVersion() sets: a concurrency token the database writes on every save.
                var token = entityType.Builder.Property(typeof(uint), PlatformMapping.ConcurrencyToken);
                token?.IsConcurrencyToken(true);
                token?.ValueGenerated(ValueGenerated.OnAddOrUpdate);
            }
        }
    }

    private static bool IsAggregateRoot(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(AggregateRoot<>))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Puts <see cref="PlatformMappingConvention"/> first among a model's finalizing conventions.</summary>
internal sealed class PlatformMappingConventionSetPlugin : IConventionSetPlugin
{
    public ConventionSet ModifyConventions(ConventionSet conventionSet)
    {
        conventionSet.ModelFinalizingConventions.Insert(0, new PlatformMappingConvention());
        return conventionSet;
    }
}

/// <summary>The options extension by which <c>UsePlatformNpgsql</c> brings the platform's mapping into a DbContext.</summary>
internal sealed class PlatformMappingOptionsExtension : IDbContextOptionsExtension
{
    private DbContextOptionsExtensionInfo? _info;

    public DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
        => new EntityFrameworkServicesBuilder(services).TryAdd<IConventionSetPlugin, PlatformMappingConventionSetPlugin>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "using the platform's mapping ";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
            => debugInfo["Platform:Mapping"] = "1";
    }
}
