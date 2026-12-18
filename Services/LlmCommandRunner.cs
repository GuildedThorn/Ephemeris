using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Ephemeris.Services;

public sealed record LlmCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut);

public interface ILlmCommandRunner
{
    bool IsAvailable(string executable);
    Task<LlmCommandResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string standardInput,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public sealed class LlmCommandRunner : ILlmCommandRunner
{
    private const int MaximumOutputCharacters = 4 * 1024 * 1024;
    private readonly string _workingDirectory;

    public LlmCommandRunner()
    {
        _workingDirectory = Path.Combine(Path.GetTempPath(), "ephemeris-llm");
        Directory.CreateDirectory(_workingDirectory);
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(_workingDirectory,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public bool IsAvailable(string executable) => FindExecutable(executable) is not null;

    public async Task<LlmCommandResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string standardInput,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        string resolved = FindExecutable(executable)
            ?? throw new FileNotFoundException($"LLM executable '{executable}' was not found on PATH.");
        var startInfo = new ProcessStartInfo
        {
            FileName = resolved,
            WorkingDirectory = _workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.Environment["NO_COLOR"] = "1";
        startInfo.Environment["CI"] = "1";
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                throw new InvalidOperationException($"Could not start LLM executable '{executable}'.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"Could not start LLM executable '{executable}'.", exception);
        }

        Task<string> stdoutTask = ReadBoundedAsync(process.StandardOutput, MaximumOutputCharacters);
        Task<string> stderrTask = ReadBoundedAsync(process.StandardError, 64 * 1024);
        try
        {
            if (!string.IsNullOrEmpty(standardInput))
                await process.StandardInput.WriteAsync(standardInput.AsMemory(), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
        catch (IOException)
        {
            // The command may reject its arguments and close stdin before input is written.
        }
        finally
        {
            process.StandardInput.Close();
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
            TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return new LlmCommandResult(
            timedOut ? -1 : process.ExitCode,
            await stdoutTask,
            await stderrTask,
            timedOut);
    }

    private static string? FindExecutable(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;
        if (Path.IsPathRooted(executable)) return File.Exists(executable) ? executable : null;
        string[] extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT")
                .Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [string.Empty];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string extension in extensions)
            {
                string candidate = Path.Combine(directory, executable + extension);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int maximumCharacters)
    {
        var output = new StringBuilder(Math.Min(maximumCharacters, 16_384));
        var buffer = new char[8_192];
        while (true)
        {
            int read = await reader.ReadAsync(buffer);
            if (read == 0) break;
            int remaining = maximumCharacters - output.Length;
            if (remaining > 0) output.Append(buffer, 0, Math.Min(read, remaining));
        }
        return output.ToString();
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }
}
