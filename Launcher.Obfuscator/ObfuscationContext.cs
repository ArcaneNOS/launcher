using Mono.Cecil;

namespace Launcher.Obfuscator;

internal sealed class ObfuscationContext
{
    public ModuleDefinition Module { get; }
    public Random Rng { get; }
    public ObfuscationOptions Options { get; }
    public NameAllocator NameAllocator { get; }
    public bool HasInternalsVisibleTo { get; }

    public ObfuscationContext(ModuleDefinition module, Random rng, ObfuscationOptions options)
    {
        Module = module;
        Rng = rng;
        Options = options;
        NameAllocator = new NameAllocator(rng);
        HasInternalsVisibleTo = module.Assembly.HasCustomAttributes &&
            module.Assembly.CustomAttributes.Any(ca => ca.AttributeType.FullName == "System.Runtime.CompilerServices.InternalsVisibleToAttribute");
    }
}

/// <summary>
/// Generates identifiers built from codepoints that render as the same glyph. dotPeek and
/// ILSpy display them but cannot visually distinguish between methods named, e.g., "OOO"
/// (Latin) vs "ОOO" (Cyrillic) vs "𝐎OO" (Mathematical Bold).
/// </summary>
internal sealed class NameAllocator
{
    // Each entry is a pool of codepoints that look like the same glyph. All are letters (Lu/Ll)
    // and therefore valid as the leading character of a CLR identifier.
    private static readonly string[][] LookalikePools =
    {
        // Visual "O": Latin O, Cyrillic O, Greek Omicron, Math bold O, Math italic O.
        new[] { "O", "О", "Ο", "𝐎", "𝑂" },
        // Visual "I": Latin I, Cyrillic I, Greek Iota, Math bold I.
        new[] { "I", "І", "Ι", "𝐈" },
        // Visual "l" / "1": Latin l, Cyrillic small palochka, math italic l.
        // Keep these as separate names so we don't mix capital and lowercase visually.
    };

    private readonly Random _rng;
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private readonly string[] _pool;

    public NameAllocator(Random rng)
    {
        _rng = rng;
        // Pick one pool per allocator instance so every name in the assembly renders the same.
        _pool = LookalikePools[rng.Next(LookalikePools.Length)];
    }

    public string Next()
    {
        while (true)
        {
            var len = 8 + _rng.Next(7); // 8..14 visible glyphs
            var sb = new System.Text.StringBuilder(len * 2);
            for (int i = 0; i < len; i++)
                sb.Append(_pool[_rng.Next(_pool.Length)]);
            var s = sb.ToString();
            if (_used.Add(s)) return s;
            // collision (rare) — try again
        }
    }
}
