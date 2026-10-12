using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Base entity type configuration. Applies snake_case naming and xmin concurrency token.
/// </summary>
public abstract class BaseEntityTypeConfiguration<TEntity> : IEntityTypeConfiguration<TEntity>
    where TEntity : class
{
    public virtual void Configure(EntityTypeBuilder<TEntity> builder)
    {
        // xmin concurrency via shadow property
        builder.Property<uint>("xmin").IsRowVersion().IsConcurrencyToken();

        // snake_case naming
        builder.ToTable(GetTableName());

        foreach (var property in builder.Metadata.GetProperties())
        {
            property.SetColumnName(ToSnakeCase(property.Name));
        }

        ConfigureEntity(builder);
    }

    protected abstract void ConfigureEntity(EntityTypeBuilder<TEntity> builder);

    protected virtual string GetTableName()
    {
        return ToSnakeCase(typeof(TEntity).Name);
    }

    protected static string ToSnakeCase(string name)
    {
        return string.Concat(
            name.Select((c, i) =>
                i > 0 && char.IsUpper(c)
                    ? "_" + char.ToLowerInvariant(c)
                    : char.ToLowerInvariant(c).ToString()
            )
        );
    }
}
