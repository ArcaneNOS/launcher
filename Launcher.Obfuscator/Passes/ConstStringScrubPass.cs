using Mono.Cecil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Removes the metadata <c>Constant</c> value from <c>private const string</c> fields after the
/// string-encryption pass has already rewritten every use site to a decoder call.
///
/// The C# compiler inlines const-string references as <c>ldstr</c> at the use site at compile
/// time. The field itself is never accessed at runtime — only its metadata <c>Constant</c> blob
/// keeps the original literal visible to decompilers (so something like
/// <c>private const string UpdateUrl = "https://cdn.arcane.to/...";</c> shows the URL in dotPeek
/// even after every use site is encrypted).
///
/// Strict <c>private</c> only — internal/protected consts can be referenced cross-type or
/// cross-assembly. Strings only — int/bool/etc. const values are low-information.
/// </summary>
internal sealed class ConstStringScrubPass
{
    private readonly ObfuscationContext _ctx;

    public ConstStringScrubPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var field in type.Fields.ToArray())
            {
                if (!field.IsLiteral) continue;
                if (!field.IsStatic) continue;
                if (!field.IsPrivate) continue;
                if (field.FieldType.FullName != "System.String") continue;
                if (!field.HasConstant) continue;

                // ECMA-335 requires Literal fields to have a matching Constant table entry, so
                // we can't just clear the constant and leave Literal set. Demote the field to
                // a `static initonly` (i.e., `static readonly`) and clear the constant.
                // No runtime code reads it (the compiler inlined every reference), so it stays
                // null at runtime — that's fine because nothing dereferences it.
                field.IsLiteral = false;
                field.IsInitOnly = true;
                field.Constant = null;
                field.HasConstant = false;
            }
        }
    }
}
