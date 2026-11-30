using System.Diagnostics;
using System.Globalization;

namespace OsuLocalProfiles.Calc;

internal static class RosuCalculator
{
    internal const string Prefix = "rosu-pp:";
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(30);
    internal static readonly string[] Reworks = ["2014-05", "2014-07", "2015-02", "2015-04", "2018-05", "2019-02",
        "2021-01", "2021-07", "2021-11", "2022-09", "2024-10", "2025-03", "2025-11", "2026-07"];

    internal static string Binary()
    {
        var name = OperatingSystem.IsWindows() ? "rework.exe" : "rework";
        var source = SourceDirectory();
        return source is not null
            ? Path.Combine(source, "target", "release", name)
            : Path.Combine(AppPaths.Resolve(null).InstallDir, "app", name);
    }

    private static string? SourceDirectory()
    {
        var source = Path.Combine(AppPaths.Resolve(null).InstallDir, "tools", "RosuCalculator");
        return File.Exists(Path.Combine(source, "Cargo.toml")) ? source : null;
    }

    internal static bool NeedsBuild() => !File.Exists(Binary()) && SourceDirectory() is not null;

    /// <summary>
    /// The rework helper is a Cargo project in a checkout, not a checked-in binary. Build it on its
    /// first use, or when a clean/build-artifact-free checkout is run again. Packages carry it beside
    /// the app instead, so a damaged package is reported rather than trying to compile without source.
    /// </summary>
    internal static async Task<string?> EnsureBuilt()
    {
        var binary = Binary();
        if (File.Exists(binary)) return null;
        var source = SourceDirectory();
        if (source is null) return "rosu-pp helper is missing from this installation.";

        var start = new ProcessStartInfo("cargo")
        {
            WorkingDirectory = source,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add("--release");
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "building rosu-pp needs Cargo; install Rust and try again.";
        }

        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(BuildTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* gone */ }
                return "building rosu-pp took more than 30 minutes and was stopped.";
            }
            var text = (await error).Trim();
            if (process.ExitCode != 0 || !File.Exists(binary))
            {
                if (text.Length > 1200) text = text[^1200..];
                return text.Length == 0 ? "building rosu-pp failed." : $"building rosu-pp failed: {text}";
            }
            await output;
        }
        return null;
    }

    private static string Run(string binary, IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(binary) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Cannot start rosu-pp.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(25000))
        {
            process.Kill(true);
            throw new TimeoutException("rosu-pp timed out.");
        }
        if (process.ExitCode != 0) throw new InvalidOperationException(error.GetAwaiter().GetResult().Trim());
        return output.GetAwaiter().GetResult().Trim();
    }

    internal static void Check(string binary)
    {
        if (Run(binary, ["--check"]) != "rosu-reworks-1") throw new IOException("Unexpected rosu-pp helper version.");
    }

    internal static double[] Calculate(string binary, string date, string map, long[] fields)
    {
        var output = Run(binary, [date, map, .. fields.Select(n => n.ToString(CultureInfo.InvariantCulture))]);
        var values = output.Split(' ').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        if (values.Length != 7 || values.Any(n => !double.IsFinite(n))) throw new IOException("Invalid rosu-pp result.");
        return values;
    }
}
