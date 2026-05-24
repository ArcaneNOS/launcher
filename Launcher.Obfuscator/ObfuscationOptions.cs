namespace Launcher.Obfuscator;

internal sealed class ObfuscationOptions
{
    public required string InputPath { get; init; }
    public required string OutputPath { get; init; }
    public int Seed { get; init; }
    public bool DoRename { get; init; } = true;
    public bool DoFlatten { get; init; } = true;
    public bool DoStrings { get; init; } = true;
    public bool DoInts { get; init; } = true;
    public bool DoWrap { get; init; } = true;
    public bool DoResources { get; init; } = true;
    public bool DoJunk { get; init; } = true;
    public bool DoVirtualize { get; init; } = true;
    public bool DoStripDebug { get; init; } = true;
    public bool Verbose { get; init; }
    public HashSet<string> SkipAssemblies { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public static ObfuscationOptions? Parse(string[] args)
    {
        if (args.Length == 0) return null;
        var input = args[0];
        string output = input;
        int seed = unchecked((int)DateTime.UtcNow.Ticks);
        bool doRename = true, doFlatten = true, doStrings = true, doInts = true, doWrap = true, doResources = true, doJunk = true, doVirtualize = true, verbose = false;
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
                case "--no-wrap": doWrap = false; break;
                case "--no-resources": doResources = false; break;
                case "--no-junk": doJunk = false; break;
                case "--no-virtualize": doVirtualize = false; break;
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
            DoWrap = doWrap,
            DoResources = doResources,
            DoJunk = doJunk,
            DoVirtualize = doVirtualize,
            Verbose = verbose,
            SkipAssemblies = skip,
        };
    }
}
