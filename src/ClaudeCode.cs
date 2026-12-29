using System.Diagnostics;
using System.IO;
using System.Text;

namespace ClaudeUsageWidget;

/// <summary>Gets usage by running `claude -p /usage`, which reports your plan's limits without sending a message to a model.</summary>
public static class ClaudeCode
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    public static async Task<FetchResult> FetchAsync(string? configuredPath)
    {
        var exe = Find(configuredPath);
        if (exe is null) return new FetchResult(UsageStatus.NotInstalled);

        try
        {
            // --safe-mode skips your plugins, hooks and MCP servers, so a check stays quick and has no side effects.
            var (exit, output, error) = await RunAsync(exe, "--safe-mode", "--no-session-persistence");
            if (exit != 0 && error.Contains("unknown option", StringComparison.OrdinalIgnoreCase))
                (exit, output, error) = await RunAsync(exe);

            var now = DateTimeOffset.Now;
            var limits = UsageParser.Parse(output, now);
            if (limits.Count > 0) return new FetchResult(UsageStatus.Ok, new UsageSnapshot(limits, now));

            Log.Write($"No limits in the output. Exit code {exit}.\n{output}\n{error}");
            if (exit == 0) return new FetchResult(UsageStatus.NoPlanLimits);
            return new FetchResult(UsageStatus.Failed, Error: FirstLine(error) ?? FirstLine(output) ?? $"Claude Code stopped with code {exit}.");
        }
        catch (TimeoutException)
        {
            return new FetchResult(UsageStatus.Failed, Error: "Claude Code took too long to answer.");
        }
        catch (Exception ex)
        {
            Log.Write(ex.ToString());
            return new FetchResult(UsageStatus.Failed, Error: ex.Message);
        }
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(string exe, params string[] extraFlags)
    {
        var info = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppPaths.Data,
        };

        string[] args = ["-p", "/usage", "--output-format", "text", .. extraFlags];
        if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            info.FileName = exe;
            foreach (var arg in args) info.ArgumentList.Add(arg);
        }
        else
        {
            // An npm install is a .cmd script, which only cmd.exe can run.
            info.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            info.Arguments = $"/d /s /c \"\"{exe}\" {string.Join(' ', args)}\"";
        }

        // With an API key set, Claude Code reports that key's cost instead of your plan's limits.
        info.Environment.Remove("ANTHROPIC_API_KEY");
        info.Environment.Remove("ANTHROPIC_AUTH_TOKEN");

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Claude Code didn't start.");
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();

        using var cancel = new CancellationTokenSource(Timeout);
        try
        {
            await process.WaitForExitAsync(cancel.Token);
            return (process.ExitCode, await output.WaitAsync(cancel.Token), await error.WaitAsync(cancel.Token));
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (Exception ex) { Log.Write(ex.Message); }
            throw new TimeoutException();
        }
    }

    internal static string? Find(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath)) return File.Exists(configuredPath) ? configuredPath : null;

        var folders = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"),
        };
        folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        return folders
            .Select(f => f.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .SelectMany(f => new[] { Path.Combine(f, "claude.exe"), Path.Combine(f, "claude.cmd") })
            // The Claude desktop app can put its own claude.exe here. That one opens the app.
            .Where(p => !p.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) && !p.Contains(@"\AnthropicClaude\", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(File.Exists);
    }

    private static string? FirstLine(string text) =>
        text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) is { } line ? (line.Length > 140 ? line[..140] + "…" : line) : null;
}
