using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Moves the body of each eligible public method into a private helper with a renamed identifier,
/// and replaces the public method's body with a one-line proxy call that forwards every argument.
///
/// After this pass + control-flow flattening + string encryption, decompilers like dotPeek render
/// the public method as `public T Foo(...) => this.<garbled>(...);` — the real logic moves into
/// the helper, which is then renamed to a Unicode lookalike and its body shuffled into spaghetti.
///
/// Skipped:
///  - Constructors, finalizers, .cctor
///  - Property/event accessors (XAML/MVVM bind by string)
///  - Virtual/override/abstract methods (vtable ABI)
///  - P/Invoke (extern)
///  - Generic methods (complex argument forwarding)
///  - Methods with ref/out parameters (would need ldarga; doable but skipped for now)
///  - Methods whose declaring type is in Launcher.App (XAML code-behind)
///  - Methods whose body is already trivial (≤ 3 instructions)
/// </summary>
internal sealed class MethodWrappingPass
{
    private readonly ObfuscationContext _ctx;

    public MethodWrappingPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        // Wrapping creates a NEW private helper and rewrites the public method as a stub. XAML/BAML
        // don't reference these new helpers, so even in Launcher.App this is safe. The original
        // public method's name/signature is preserved.
        var pending = new List<MethodDefinition>();
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            if (!CanWrapType(type)) continue;
            foreach (var method in type.Methods)
                if (CanWrap(method)) pending.Add(method);
        }

        if (_ctx.Options.Verbose)
            Console.WriteLine($"  wrap: {pending.Count} methods");
        foreach (var method in pending)
            WrapMethod(method);
    }

    private static bool CanWrapType(TypeDefinition type)
    {
        if (type.IsInterface) return false;
        if (type.IsEnum) return false;
        if (type.HasGenericParameters) return false;
        if (Preservation.IsCompilerGenerated(type)) return false;
        return true;
    }

    private static bool CanWrap(MethodDefinition method)
    {
        if (!method.HasBody) return false;
        if (!method.IsPublic) return false;
        if (method.IsConstructor) return false;
        if (method.IsAbstract) return false;
        if (method.IsVirtual || method.HasOverrides) return false;
        if (method.IsPInvokeImpl) return false;
        if (method.IsRuntimeSpecialName || method.IsSpecialName) return false;
        if (method.HasGenericParameters) return false;
        if (method.IsGetter || method.IsSetter || method.IsAddOn || method.IsRemoveOn || method.IsFire || method.IsOther) return false;
        if (Preservation.IsCompilerGenerated(method)) return false;
        foreach (var p in method.Parameters)
            if (p.ParameterType.IsByReference) return false;
        if (method.Body.Instructions.Count <= 3) return false;
        return true;
    }

    private void WrapMethod(MethodDefinition publicMethod)
    {
        var type = publicMethod.DeclaringType;

        // 1. Create the helper with matching signature.
        var helperName = _ctx.NameAllocator.Next();
        var helperAttrs = MethodAttributes.Private | MethodAttributes.HideBySig;
        if (publicMethod.IsStatic) helperAttrs |= MethodAttributes.Static;
        var helper = new MethodDefinition(helperName, helperAttrs, publicMethod.ReturnType);

        var paramRemap = new Dictionary<ParameterDefinition, ParameterDefinition>();
        foreach (var p in publicMethod.Parameters)
        {
            var newP = new ParameterDefinition(p.Name, p.Attributes, p.ParameterType);
            if (p.HasConstant) { newP.Constant = p.Constant; newP.HasConstant = true; }
            helper.Parameters.Add(newP);
            paramRemap[p] = newP;
        }

        type.Methods.Add(helper);

        // 2. Detach the original body's contents (instructions, locals, EH) and re-attach to helper.
        var srcBody = publicMethod.Body;
        var dstBody = helper.Body;

        var oldVars = srcBody.Variables.ToList();
        var oldHandlers = srcBody.ExceptionHandlers.ToList();
        var oldInstructions = srcBody.Instructions.ToList();
        srcBody.Variables.Clear();
        srcBody.ExceptionHandlers.Clear();
        srcBody.Instructions.Clear();

        dstBody.InitLocals = srcBody.InitLocals;
        dstBody.MaxStackSize = srcBody.MaxStackSize;

        var varRemap = new Dictionary<VariableDefinition, VariableDefinition>();
        foreach (var v in oldVars)
        {
            var newV = new VariableDefinition(v.VariableType);
            dstBody.Variables.Add(newV);
            varRemap[v] = newV;
        }

        // For instance methods: ldarg.0 referenced srcBody.ThisParameter; remap to helper's `this`.
        // Static methods have a null ThisParameter — skip the entry.
        if (!publicMethod.IsStatic)
            paramRemap[publicMethod.Body.ThisParameter] = helper.Body.ThisParameter;

        foreach (var ins in oldInstructions)
        {
            switch (ins.Operand)
            {
                case ParameterDefinition pd when paramRemap.TryGetValue(pd, out var np):
                    ins.Operand = np;
                    break;
                case VariableDefinition vd when varRemap.TryGetValue(vd, out var nv):
                    ins.Operand = nv;
                    break;
            }
            dstBody.Instructions.Add(ins);
        }

        foreach (var eh in oldHandlers)
            dstBody.ExceptionHandlers.Add(eh);

        // 3. Replace the public method's body with a forwarding stub: ldarg.* args; call helper; ret.
        srcBody.InitLocals = false;
        srcBody.MaxStackSize = publicMethod.Parameters.Count + (publicMethod.IsStatic ? 0 : 1);
        var il = srcBody.GetILProcessor();

        if (!publicMethod.IsStatic)
            il.Emit(OpCodes.Ldarg_0);
        foreach (var p in publicMethod.Parameters)
            il.Emit(OpCodes.Ldarg, p);

        il.Emit(publicMethod.IsStatic ? OpCodes.Call : OpCodes.Call, helper);
        il.Emit(OpCodes.Ret);
    }
}
