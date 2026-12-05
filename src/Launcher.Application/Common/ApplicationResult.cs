namespace Launcher.Application.Common;

public sealed class ApplicationResult<T>
{
    private ApplicationResult(bool success, T value, ApplicationError? error)
    {
        Success = success;
        Value = value;
        Error = error;
    }

    public bool Success { get; }
    public T Value { get; }
    public ApplicationError? Error { get; }

    public static ApplicationResult<T> Ok(T value)
    {
        return new ApplicationResult<T>(true, value, null);
    }

    public static ApplicationResult<T> Fail(string code, string message)
    {
        return new ApplicationResult<T>(false, default!, new ApplicationError(code, message));
    }
}
