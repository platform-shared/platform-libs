namespace Platform.Shared.Kernel.Domain;

/// <summary>A value without an identity: equal to another of its type whose equality components are equal.</summary>
public abstract class ValueObject : IEquatable<ValueObject>
{
    /// <summary>
    /// The values the object is compared by, in a fixed order — two objects are equal when the sequences are — and at least
    /// one: the hash of none throws.
    /// </summary>
    protected abstract IEnumerable<object> GetEqualityComponents();

    /// <inheritdoc/>
    public bool Equals(ValueObject? other)
    {
        if (other is null)
        {
            return false;
        }

        if (GetType() != other.GetType())
        {
            return false;
        }

        return GetEqualityComponents().SequenceEqual(other.GetEqualityComponents());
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

        return Equals((ValueObject)obj);
    }

    /// <inheritdoc/>
    public override int GetHashCode() =>
        GetEqualityComponents()
            .Select(x => x?.GetHashCode() ?? 0)
            .Aggregate((x, y) => x ^ y);

    /// <summary>Equal as <see cref="Equals(ValueObject)"/> says; two nulls are equal.</summary>
    public static bool operator ==(ValueObject? left, ValueObject? right) =>
        left is null ? right is null : left.Equals(right);

    /// <summary>Not equal as <see cref="Equals(ValueObject)"/> says; two nulls are equal.</summary>
    public static bool operator !=(ValueObject? left, ValueObject? right) =>
        !(left == right);
}
