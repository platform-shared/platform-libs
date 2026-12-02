namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// Discriminated union representing either a successful result or a failure with errors.
/// </summary>
public class Result
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public IReadOnlyList<Error> Errors { get; }

    /// <exception cref="ArgumentException">When a success carries errors, or a failure none.</exception>
    protected Result(bool isSuccess, IReadOnlyList<Error> errors)
    {
        if (isSuccess && errors.Count > 0)
        {
            throw new ArgumentException("A successful result cannot have errors.", nameof(errors));
        }

        if (!isSuccess && errors.Count == 0)
        {
            throw new ArgumentException("A failed result must have at least one error.", nameof(errors));
        }

        IsSuccess = isSuccess;
        Errors = errors;
    }

    public static Result Success() => new(true, Array.Empty<Error>());

    public static Result Failure(Error error) => new(false, new[] { error });

    /// <exception cref="ArgumentException">When <paramref name="errors"/> is empty: a failure names at least one.</exception>
    public static Result Failure(IReadOnlyList<Error> errors) => new(false, errors);

    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>
/// Discriminated union representing either a successful result with a value or a failure with errors.
/// </summary>
public class Result<T> : Result
{
    private readonly T? _value;

    /// <summary>The success's value.</summary>
    /// <exception cref="InvalidOperationException">When the result is a failure: read <see cref="Result.IsSuccess"/> first.</exception>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("Cannot access Value of a failed result.");

    private Result(T value) : base(true, Array.Empty<Error>())
    {
        _value = value;
    }

    private Result(IReadOnlyList<Error> errors) : base(false, errors)
    {
        _value = default;
    }

    public static Result<T> Success(T value) => new(value);

    public new static Result<T> Failure(Error error) => new(new[] { error });

    /// <exception cref="ArgumentException">When <paramref name="errors"/> is empty: a failure names at least one.</exception>
    public new static Result<T> Failure(IReadOnlyList<Error> errors) => new(errors);

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
