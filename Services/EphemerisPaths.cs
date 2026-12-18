using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace Ephemeris.Services;

public sealed class EphemerisPaths
{
    public EphemerisPaths(IConfiguration configuration)
    {
        DataDirectory = ExpandPath(configuration["Ephemeris:DataDirectory"])
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ephemeris");
        DatabasePath = ExpandPath(configuration["Ephemeris:DatabasePath"])
            ?? Path.Combine(DataDirectory, "ephemeris.db");

        Directory.CreateDirectory(DataDirectory);
        HardenDirectory(DataDirectory);
    }

    public string DataDirectory { get; }
    public string DatabasePath { get; }

    public string GetOrCreateSecret(
        IConfiguration configuration,
        string configurationKey,
        string fileName,
        int bytes = 32)
    {
        string? configured = configuration[configurationKey];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        string path = Path.Combine(DataDirectory, fileName);
        if (File.Exists(path))
            return File.ReadAllText(path).Trim();

        string secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(temporary, secret + Environment.NewLine);
        HardenFile(temporary);
        File.Move(temporary, path);
        HardenFile(path);
        return secret;
    }

    public static string? ExpandPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        string trimmed = value.Trim();
        if (trimmed == "~")
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (trimmed.StartsWith("~/", StringComparison.Ordinal))
            return Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                trimmed[2..]));
        return Path.GetFullPath(trimmed);
    }

    private static void HardenDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void HardenFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
