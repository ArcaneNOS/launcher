using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Injects a startup integrity check that validates the SHA-256 hash of each declared
/// sibling assembly when the module loads.
///
/// Generated structure (managed code only — no P/Invoke, no anti-debug):
///   * An internal static helper type holding a single <c>Verify(string, byte[])</c> method.
///     The method has assembly-internal visibility so the synthesized
///     <c>&lt;Module&gt;::.cctor</c> can call it.
///     The helper hashes the file at <c>AppDomain.CurrentDomain.BaseDirectory + fileName</c>
///     using <see cref="SHA256.HashData(byte[])"/> and throws
///     <see cref="InvalidOperationException"/> with a generic message on mismatch.
///   * Calls to <c>Verify</c> are prepended to <c>&lt;Module&gt;::.cctor</c> (created if absent),
///     one per declared entry.
///
/// The pass is idempotent: if the helper type already exists from a prior invocation,
/// the call returns without re-injecting.
/// </summary>
internal static class IntegrityCheckPass
{
    // Sentinel custom attribute on the assembly: lets us detect prior injection (idempotency)
    // without committing to a stable type name. The helper type/method names are randomized
    // per-build to blend with the surrounding rename-pass output.
    private const string SentinelMetadataKey = "Launcher.Obfuscator.IntegrityVersion";
    private static readonly string[] LookalikePool = { "O", "О", "Ο", "𝐎", "𝑂" };

    /// <summary>
    /// Injects (or refreshes) the integrity check.
    /// </summary>
    public static void InjectInto(ModuleDefinition module, IReadOnlyList<(string fileName, byte[] expectedHash)> entries)
    {
        if (module is null) throw new ArgumentNullException(nameof(module));
        if (entries is null) throw new ArgumentNullException(nameof(entries));
        if (entries.Count == 0) return;

        // Idempotency: if our sentinel attribute exists, the cctor already calls into a helper.
        if (HasSentinel(module.Assembly))
            return;

        // Per-build random helper names. The integrity injector runs after the rename pass,
        // so picking names that match the visual style is on us.
        var rng = new Random(unchecked((int)DateTime.UtcNow.Ticks ^ module.Assembly.Name.Name.GetHashCode()));
        var helperType = CreateHelperType(module, GenerateName(rng));
        var verifyMethod = CreateVerifyMethod(module, helperType, GenerateName(rng));
        helperType.Methods.Add(verifyMethod);
        module.Types.Add(helperType);

        PrependCctorCalls(module, verifyMethod, entries);
        StampSentinel(module);
    }

    private static string GenerateName(Random rng)
    {
        var len = 8 + rng.Next(7);
        var sb = new System.Text.StringBuilder(len * 2);
        for (int i = 0; i < len; i++)
            sb.Append(LookalikePool[rng.Next(LookalikePool.Length)]);
        return sb.ToString();
    }

    private static bool HasSentinel(AssemblyDefinition asm)
    {
        if (!asm.HasCustomAttributes) return false;
        foreach (var ca in asm.CustomAttributes)
        {
            if (ca.AttributeType.FullName != "System.Reflection.AssemblyMetadataAttribute") continue;
            if (ca.ConstructorArguments.Count != 2) continue;
            if (ca.ConstructorArguments[0].Value as string == SentinelMetadataKey) return true;
        }
        return false;
    }

    private static void StampSentinel(ModuleDefinition module)
    {
        var ctor = module.ImportReference(
            typeof(System.Reflection.AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) })!);
        var attr = new CustomAttribute(ctor);
        attr.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, SentinelMetadataKey));
        attr.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "1"));
        module.Assembly.CustomAttributes.Add(attr);
    }

    private static TypeDefinition CreateHelperType(ModuleDefinition module, string name)
    {
        // internal sealed abstract class (i.e. C# "static class").
        var attrs = TypeAttributes.NotPublic
                  | TypeAttributes.Abstract
                  | TypeAttributes.Sealed
                  | TypeAttributes.BeforeFieldInit;
        return new TypeDefinition("", name, attrs, module.TypeSystem.Object);
    }

    private static MethodDefinition CreateVerifyMethod(ModuleDefinition module, TypeDefinition owner, string name)
    {
        var ts = module.TypeSystem;
        var byteArr = new ArrayType(ts.Byte);

        // Assembly visibility ("internal" in C#) so the synthesized <Module>::.cctor can
        // call it. Strict-private would fail the runtime accessibility check because
        // <Module> is a separate type from our helper.
        var method = new MethodDefinition(
            name,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            ts.Void);
        method.Parameters.Add(new ParameterDefinition("fileName", ParameterAttributes.None, ts.String));
        method.Parameters.Add(new ParameterDefinition("expected", ParameterAttributes.None, byteArr));
        // DeclaringType is set by the caller when the method is added to owner.Methods.
        _ = owner;

        // BCL references.
        var appDomain_get_CurrentDomain = module.ImportReference(
            typeof(AppDomain).GetProperty(nameof(AppDomain.CurrentDomain))!.GetGetMethod()!);
        var appDomain_get_BaseDirectory = module.ImportReference(
            typeof(AppDomain).GetProperty(nameof(AppDomain.BaseDirectory))!.GetGetMethod()!);
        var pathCombine = module.ImportReference(
            typeof(System.IO.Path).GetMethod(nameof(System.IO.Path.Combine), new[] { typeof(string), typeof(string) })!);
        var fileReadAllBytes = module.ImportReference(
            typeof(System.IO.File).GetMethod(nameof(System.IO.File.ReadAllBytes), new[] { typeof(string) })!);
        var sha256HashData = module.ImportReference(
            typeof(SHA256).GetMethod(nameof(SHA256.HashData), new[] { typeof(byte[]) })!);
        var invalidOpCtor = module.ImportReference(
            typeof(InvalidOperationException).GetConstructor(new[] { typeof(string) })!);

        var body = method.Body;
        body.InitLocals = true;
        var vPath = new VariableDefinition(ts.String);
        var vBytes = new VariableDefinition(new ArrayType(ts.Byte));
        var vActual = new VariableDefinition(new ArrayType(ts.Byte));
        var vIndex = new VariableDefinition(ts.Int32);
        body.Variables.Add(vPath);
        body.Variables.Add(vBytes);
        body.Variables.Add(vActual);
        body.Variables.Add(vIndex);

        var il = body.GetILProcessor();

        // path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName)
        il.Emit(OpCodes.Call, appDomain_get_CurrentDomain);
        il.Emit(OpCodes.Callvirt, appDomain_get_BaseDirectory);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, pathCombine);
        il.Emit(OpCodes.Stloc, vPath);

        // bytes = File.ReadAllBytes(path)
        il.Emit(OpCodes.Ldloc, vPath);
        il.Emit(OpCodes.Call, fileReadAllBytes);
        il.Emit(OpCodes.Stloc, vBytes);

        // actual = SHA256.HashData(bytes)
        il.Emit(OpCodes.Ldloc, vBytes);
        il.Emit(OpCodes.Call, sha256HashData);
        il.Emit(OpCodes.Stloc, vActual);

        // Length pre-check: if (actual.Length != expected.Length) throw
        var afterLengthCheck = il.Create(OpCodes.Nop);
        il.Emit(OpCodes.Ldloc, vActual);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Beq, afterLengthCheck);
        EmitThrow(il, invalidOpCtor);
        il.Append(afterLengthCheck);

        // Manual byte-by-byte equality loop.
        // for (i = 0; i < actual.Length; i++)
        //     if (actual[i] != expected[i]) throw;
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, vIndex);

        var loopCond = il.Create(OpCodes.Ldloc, vIndex);
        il.Emit(OpCodes.Br, loopCond);

        var loopBody = il.Create(OpCodes.Ldloc, vActual);
        il.Append(loopBody);
        il.Emit(OpCodes.Ldloc, vIndex);
        il.Emit(OpCodes.Ldelem_U1);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldloc, vIndex);
        il.Emit(OpCodes.Ldelem_U1);

        var afterCompare = il.Create(OpCodes.Nop);
        il.Emit(OpCodes.Beq, afterCompare);
        EmitThrow(il, invalidOpCtor);
        il.Append(afterCompare);

        // i++
        il.Emit(OpCodes.Ldloc, vIndex);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, vIndex);

        // cond: i < actual.Length
        il.Append(loopCond);
        il.Emit(OpCodes.Ldloc, vActual);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Blt, loopBody);

        il.Emit(OpCodes.Ret);

        // Defensive: Cecil 0.11 will not auto-promote short-form branches. Force long form.
        body.SimplifyMacros();

        return method;
    }

    private static void EmitThrow(ILProcessor il, MethodReference invalidOpCtor)
    {
        // Generic, neutral message — no terms an AV heuristic would flag.
        il.Emit(OpCodes.Ldstr, "Initialization failed.");
        il.Emit(OpCodes.Newobj, invalidOpCtor);
        il.Emit(OpCodes.Throw);
    }

    private static void PrependCctorCalls(
        ModuleDefinition module,
        MethodReference verifyMethod,
        IReadOnlyList<(string fileName, byte[] expectedHash)> entries)
    {
        var ts = module.TypeSystem;
        // Cecil exposes the module-level type by its CLR name "<Module>". Fall back to a
        // namespace-empty + name match in case the runtime ever exposes it differently.
        var moduleType =
            module.GetType("<Module>") ??
            module.Types.FirstOrDefault(t => t.Namespace.Length == 0 && t.Name == "<Module>") ??
            throw new InvalidOperationException("Module-level type not found.");

        var cctor = moduleType.Methods.FirstOrDefault(m => m.IsStatic && m.IsConstructor);
        bool created = false;
        if (cctor is null)
        {
            cctor = new MethodDefinition(
                ".cctor",
                MethodAttributes.Private
                | MethodAttributes.Static
                | MethodAttributes.SpecialName
                | MethodAttributes.RTSpecialName
                | MethodAttributes.HideBySig,
                ts.Void);
            moduleType.Methods.Add(cctor);
            created = true;
        }

        var convertFromBase64 = module.ImportReference(
            typeof(Convert).GetMethod(nameof(Convert.FromBase64String), new[] { typeof(string) })!);

        var body = cctor.Body;
        var il = body.GetILProcessor();

        // Build the prefix instruction list (in order).
        var prefix = new List<Instruction>(entries.Count * 4);
        foreach (var (fileName, hash) in entries)
        {
            prefix.Add(Instruction.Create(OpCodes.Ldstr, fileName));
            prefix.Add(Instruction.Create(OpCodes.Ldstr, Convert.ToBase64String(hash)));
            prefix.Add(Instruction.Create(OpCodes.Call, convertFromBase64));
            prefix.Add(Instruction.Create(OpCodes.Call, verifyMethod));
        }

        if (created)
        {
            foreach (var ins in prefix) il.Append(ins);
            il.Emit(OpCodes.Ret);
        }
        else
        {
            // Prepend before the existing IL. We anchor at the original first instruction
            // and InsertBefore each new instruction in order, advancing the anchor so
            // they keep their relative order (otherwise the list ends up reversed).
            var anchor = body.Instructions[0];
            Instruction? prev = null;
            foreach (var ins in prefix)
            {
                if (prev is null)
                    il.InsertBefore(anchor, ins);
                else
                    il.InsertAfter(prev, ins);
                prev = ins;
            }
        }

        // Ensure all branches in the (possibly amended) cctor body are long-form so the
        // Cecil 0.11 writer doesn't truncate offsets after we extended it.
        body.SimplifyMacros();
    }
}
