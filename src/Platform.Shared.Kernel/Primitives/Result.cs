namespace Platform.Shared.Kernel.Primitives;

/// <summary>A success, or a failure naming at least one error.</summary>
public class Result
{
    /// <summary>Whether it is a success: then <see cref="Errors"/> is empty.</summary>
    public bool IsSuccess { get; }

    /// <summary>Whether it is a failure: then <see cref="Errors"/> names at least one.</summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>A failure's errors, the first its headline; empty for a success.</summary>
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

    /// <summary>A success without a value — an HTTP answer of 204.</summary>
    public static Result Success() => new(true, Array.Empty<Error>());

    /// <summary>A failure of one error.</summary>
    public static Result Failure(Error error) => new(false, new[] { error });

    /// <exception cref="ArgumentException">When <paramref name="errors"/> is empty: a failure names at least one.</exception>
    public static Result Failure(IReadOnlyList<Error> errors) => new(false, errors);

    /// <summary>An error returned as a result is its failure: <c>return DomainErrors.Order.NotFound;</c>.</summary>
    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>A success carrying its value, or a failure naming at least one error.</summary>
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

    /// <summary>A success carrying <paramref name="value"/> — an HTTP answer of 200 with it.</summary>
    public static Result<T> Success(T value) => new(value);

    /// <summary>A failure of one error.</summary>
    public new static Result<T> Failure(Error error) => new(new[] { error });

    /// <exception cref="ArgumentException">When <paramref name="errors"/> is empty: a failure names at least one.</exception>
    public new static Result<T> Failure(IReadOnlyList<Error> errors) => new(errors);

    /// <summary>A value returned as a result is its success.</summary>
    public static implicit operator Result<T>(T value) => Success(value);

    /// <summary>An error returned as a result is its failure.</summary>
    public static implicit operator Result<T>(Error error) => Failure(error);
}
