namespace PrintDock.Core.Contracts;

internal static class Guard
{
    public static string NotNullOrWhiteSpace(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        return value.Trim();
    }

    public static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> values, string paramName)
    {
        ArgumentNullException.ThrowIfNull(values, paramName);
        return values.ToArray();
    }

    public static TimeSpan NotNegative(TimeSpan value, string paramName)
    {
        if (value < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Duration must not be negative.");
        }

        return value;
    }
}
