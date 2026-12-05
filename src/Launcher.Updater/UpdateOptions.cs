namespace Launcher.Updater;

internal sealed record UpdateOptions(
    int WaitProcessId,
    string PackagePath,
    string PackageSha256,
    string TargetDirectory,
    string Version)
{
    public static UpdateOptions Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length || !args[index].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Invalid launcher updater arguments.");
            values[args[index]] = args[index + 1];
        }

        if (!values.TryGetValue("--wait-pid", out var waitPidText) ||
            !int.TryParse(waitPidText, out var waitPid) ||
            !values.TryGetValue("--package", out var package) ||
            !values.TryGetValue("--package-sha256", out var packageSha256) ||
            !values.TryGetValue("--target", out var target) ||
            !values.TryGetValue("--version", out var version))
        {
            throw new ArgumentException("Required launcher updater arguments are missing.");
        }

        return new UpdateOptions(
            waitPid,
            Path.GetFullPath(package),
            packageSha256,
            Path.GetFullPath(target),
            version);
    }
}
