namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// A temporary directory a container can read. <see cref="Directory.CreateTempSubdirectory"/> creates it with
/// mode 0700 on Unix, and the official images drop to their own user (redis, mongodb), which cannot traverse
/// a directory owned by the CI runner's user: the container then never becomes ready and the test times out.
/// Docker Desktop on Windows shows bind mounts as world-readable, so the problem only appears on Linux CI.
/// </summary>
internal static class MountableDirectory
{
    public static DirectoryInfo Create(string prefix)
    {
        var directory = Directory.CreateTempSubdirectory(prefix);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                directory.FullName,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        return directory;
    }
}
