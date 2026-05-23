using Mono.Cecil;

namespace Launcher.Obfuscator.Passes;

internal sealed class DebugMetadataStripPass
{
    private readonly ObfuscationContext _ctx;
    public DebugMetadataStripPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        var asm = _ctx.Module.Assembly;
        RemoveAttribute(asm.CustomAttributes, "System.Diagnostics.DebuggableAttribute");
        RemoveAttribute(asm.CustomAttributes, "System.Runtime.CompilerServices.RefSafetyRulesAttribute");
        RemoveAttribute(asm.CustomAttributes, "System.Diagnostics.DebuggerStepThroughAttribute");
        RemoveAttribute(asm.CustomAttributes, "System.Reflection.AssemblyMetadataAttribute");
        RemoveAttribute(_ctx.Module.CustomAttributes, "System.Diagnostics.DebuggableAttribute");

        // Drop method-level debugger attributes that hint at original source structure.
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var method in type.Methods)
            {
                RemoveAttribute(method.CustomAttributes, "System.Diagnostics.DebuggerStepThroughAttribute");
                RemoveAttribute(method.CustomAttributes, "System.Diagnostics.DebuggerHiddenAttribute");
                RemoveAttribute(method.CustomAttributes, "System.Diagnostics.DebuggerNonUserCodeAttribute");
                if (method.HasBody && method.DebugInformation is { } di)
                {
                    di.SequencePoints.Clear();
                    di.Scope = null;
                    di.StateMachineKickOffMethod = null;
                }
            }
            RemoveAttribute(type.CustomAttributes, "System.Diagnostics.DebuggerDisplayAttribute");
        }
    }

    private static void RemoveAttribute(Mono.Collections.Generic.Collection<CustomAttribute>? attrs, string fullName)
    {
        if (attrs is null) return;
        for (int i = attrs.Count - 1; i >= 0; i--)
            if (attrs[i].AttributeType.FullName == fullName) attrs.RemoveAt(i);
    }
}

internal static class ModuleExtensions
{
    public static IEnumerable<TypeDefinition> GetAllTypes(this ModuleDefinition module)
    {
        foreach (var t in module.Types)
        {
            yield return t;
            foreach (var n in NestedRecursive(t)) yield return n;
        }

        static IEnumerable<TypeDefinition> NestedRecursive(TypeDefinition t)
        {
            foreach (var nt in t.NestedTypes)
            {
                yield return nt;
                foreach (var deeper in NestedRecursive(nt)) yield return deeper;
            }
        }
    }
}
