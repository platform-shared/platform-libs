namespace Platform.Shared.Kernel.Domain;

/// <summary>Equal to an entity of the same type with the same id, whatever its other values.</summary>
public abstract class Entity<TId> : IEquatable<Entity<TId>>
    where TId : notnull
{
    /// <summary>The entity's identity — for a <see cref="Guid"/>, a UUIDv7 (<c>GuidV7.NewGuid</c>).</summary>
    public TId Id { get; protected set; }

    /// <summary>An entity made by the domain, under the id it is given.</summary>
    protected Entity(TId id)
    {
        Id = id;
    }

    /// <summary>For EF Core alone, which sets the id when it materializes the entity.</summary>
    protected Entity() => Id = default!;

    /// <inheritdoc/>
    public bool Equals(Entity<TId>? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (GetType() != other.GetType())
        {
            return false;
        }

        return Id.Equals(other.Id);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        if (obj is null)
        {
            return false;
        }

        if (ReferenceEquals(this, obj))
        {
            return true;
        }

        if (obj.GetType() != GetType())
        {
            return false;
        }

        return Equals((Entity<TId>)obj);
    }

    /// <inheritdoc/>
    public override int GetHashCode() => Id.GetHashCode();

    /// <summary>Equal as <see cref="Equals(Entity{TId})"/> says; two nulls are equal.</summary>
    public static bool operator ==(Entity<TId>? left, Entity<TId>? right) =>
        left is null ? right is null : left.Equals(right);

    /// <summary>Not equal as <see cref="Equals(Entity{TId})"/> says; two nulls are equal.</summary>
    public static bool operator !=(Entity<TId>? left, Entity<TId>? right) =>
        !(left == right);
}
