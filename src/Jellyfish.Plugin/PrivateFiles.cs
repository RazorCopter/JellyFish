namespace Jellyfish.Plugin;

/// <summary>
/// What holds keys and passwords, as the copies of the databases do, is only for the user of the server. Also a folder that was
/// already there, made by an earlier version or by hand. On Windows the permissions are those of the folder above.
/// </summary>
internal static class PrivateFiles
{
    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerFolder = OwnerFile | UnixFileMode.UserExecute;

    /// <summary>Gets or sets how to change the permissions: the checks, on Windows, only look at what is asked.</summary>
    internal static Action<string, UnixFileMode> SetMode { get; set; } = (path, mode) =>
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }
    };

    /// <returns>False if the permissions could not be changed, e.g. the folder belongs to another user: not a reason to go without a copy.</returns>
    public static bool CreateFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, OwnerFolder);
        }

        return Restrict(folder, OwnerFolder);
    }

    /// <returns>As for <see cref="CreateFolder"/>.</returns>
    public static bool RestrictFiles(string folder)
        => Directory.EnumerateFiles(folder).ToList().TrueForAll(file => Restrict(file, OwnerFile));

    private static bool Restrict(string path, UnixFileMode mode)
    {
        try
        {
            SetMode(path, mode);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
