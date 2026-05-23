namespace Launcher.Obfuscator;

internal sealed class ObfuscationOptions
{
    public required string InputPath { get; init; }
    public required string OutputPath { get; init; }
    public int Seed { get; init; }
    public bool DoRename { get; init; } = true;
    // Disabled by default: block shuffling has known edge cases with LINQ-heavy methods.
    // Opt in via --flatten when you want the extra layer.
    public bool DoFlatten { get; init; } = false;
    public bool DoStrings { get; init; } = true;
    public bool DoInts { get; init; } = true;
    public bool DoStripDebug { get; init; } = true;
    public bool Verbose { get; init; }
    public HashSet<string> SkipAssemblies { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public static ObfuscationOptions? Parse(string[] args)
    {
        if (args.Length == 0) return null;
        var input = args[0];
        string output = input;
        int seed = unchecked((int)DateTime.UtcNow.Ticks);
        bool doRename = true, doFlatten = false, doStrings = true, doInts = true, verbose = false;
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--out":
                    output = args[++i];
                    break;
                case "--seed":
                    seed = int.Parse(args[++i]);
                    break;
                case "--skip":
                    foreach (var s in args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        skip.Add(s);
                    break;
                case "--no-rename": doRename = false; break;
                case "--no-flatten": doFlatten = false; break;
                case "--flatten": doFlatten = true; break;
                case "--no-strings": doStrings = false; break;
                case "--no-ints": doInts = false; break;
                case "--verbose": verbose = true; break;
                default:
                    Console.Error.WriteLine($"Unknown option: {args[i]}");
                    return null;
            }
        }

        return new ObfuscationOptions
        {
            InputPath = input,
            OutputPath = output,
            Seed = seed,
            DoRename = doRename,
            DoFlatten = doFlatten,
            DoStrings = doStrings,
            DoInts = doInts,
            Verbose = verbose,
            SkipAssemblies = skip,
        };
    }
}
