using Mono.Cecil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Renames eligible types, methods, and fields to visually identical Unicode garbage.
/// Cecil's Definition objects are mutable; updating .Name (and .Namespace for types) makes
/// every reference in the same module resolve to the new name automatically — Cecil writes
/// metadata tokens, not strings, for intra-module references.
/// </summary>
internal sealed class RenamingPass
{
    private readonly ObfuscationContext _ctx;

    public RenamingPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        var module = _ctx.Module;

        var hasIVT = _ctx.HasInternalsVisibleTo;
        foreach (var type in module.GetAllTypes())
        {
            if (Preservation.CanRenameType(type, hasIVT))
            {
                type.Name = _ctx.NameAllocator.Next();
                type.Namespace = "";
            }

            foreach (var method in type.Methods)
                if (Preservation.CanRenameMethod(method, hasIVT))
                    method.Name = _ctx.NameAllocator.Next();

            foreach (var field in type.Fields)
                if (Preservation.CanRenameField(field, hasIVT))
                    field.Name = _ctx.NameAllocator.Next();
        }
    }
}
