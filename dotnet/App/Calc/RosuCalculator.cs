using System.Diagnostics;
using System.Globalization;

namespace OsuLocalProfiles.Calc;

internal static class RosuCalculator
{
    internal const string Prefix = "rosu-pp:";
    internal static readonly string[] Reworks = ["2014-05", "2014-07", "2015-02", "2015-04", "2018-05", "2019-02",
        "2021-01", "2021-07", "2021-11", "2022-09", "2024-10", "2025-03", "2025-11", "2026-07"];

    internal static string Binary()
    {
        var name = OperatingSystem.IsWindows() ? "rework.exe" : "rework";
        var root = AppPaths.Resolve(null).InstallDir;
        return File.Exists(Path.Combine(root, "tools", "RosuCalculator", "Cargo.toml"))
            ? Path.Combine(root, "tools", "RosuCalculator", "target", "release", name)
            : Path.Combine(root, "app", name);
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
