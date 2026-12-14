namespace FraDrive.Core;

public static class StartupPolicy
{
    public static bool Occupied(char letter, IEnumerable<string> roots) =>
        roots.Contains(letter + ":\\", StringComparer.OrdinalIgnoreCase);

    public static bool Retry(Exception error) => error is
        IOException or System.Net.Http.HttpRequestException or TimeoutException or TaskCanceledException
        && error is not FileNotFoundException and not DirectoryNotFoundException;
}
