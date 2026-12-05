using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Encrypts embedded JSON resources and rewrites <c>Assembly.GetManifestResourceStream</c> call
/// sites to route through an injected decoder. Resources stay at the same logical names so
/// <c>GetManifestResourceNames</c> still works; only the bytes are scrambled.
///
/// Only resources with names ending in <c>.json</c> are encrypted — XAML/BAML resources resolve
/// via Pack URIs and would be broken by encryption.
/// </summary>
internal sealed class ResourceEncryptionPass
{
    private readonly ObfuscationContext _ctx;
    private const byte Key = 0xA7;

    public ResourceEncryptionPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        var module = _ctx.Module;
        var targets = new List<EmbeddedResource>();
        foreach (var r in module.Resources)
        {
            if (r is EmbeddedResource er && ShouldEncrypt(er.Name))
                targets.Add(er);
        }

        if (targets.Count == 0) return;

        var encryptedNames = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < targets.Count; i++)
        {
            var er = targets[i];
            var bytes = er.GetResourceData();
            var encrypted = Encrypt(bytes);
            // Replace the EmbeddedResource — Cecil's Resources collection holds them by index;
            // we remove the old and add the new with the same name and attributes.
            var idx = module.Resources.IndexOf(er);
            module.Resources.RemoveAt(idx);
            var newResource = new EmbeddedResource(er.Name, er.Attributes, encrypted);
            module.Resources.Insert(idx, newResource);
            encryptedNames.Add(er.Name);
        }

        // Inject decoder method R(Assembly, string) -> Stream onto the existing string-decoder type
        // if present, else a new type.
        var decoderType = FindOrCreateDecoderType();
        var decoder = EmitResourceDecoder(decoderType, encryptedNames);

        // Rewrite all callvirt Assembly::GetManifestResourceStream(string) -> call decoder
        RewriteCallSites(decoder, decoderType);
    }

    private static bool ShouldEncrypt(string name)
    {
        return name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] Encrypt(byte[] plain)
    {
        var enc = new byte[plain.Length];
        for (int i = 0; i < plain.Length; i++)
            enc[i] = (byte)(plain[i] ^ (Key + (i % 251)));
        return enc;
    }

    private TypeDefinition FindOrCreateDecoderType()
    {
        var module = _ctx.Module;
        // The StringEncryptionPass injects a public abstract sealed type at namespace ""
        // with a static method "D". Re-use it if it exists; otherwise create a fresh type.
        foreach (var t in module.Types)
        {
            if (string.IsNullOrEmpty(t.Namespace) &&
                t.IsAbstract && t.IsSealed &&
                t.Methods.Any(m => m.Name == "D" && m.IsStatic && m.ReturnType.FullName == "System.String"))
                return t;
        }
        var newType = new TypeDefinition(
            "",
            _ctx.NameAllocator.Next(),
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            module.TypeSystem.Object);
        module.Types.Add(newType);
        return newType;
    }

    private MethodDefinition EmitResourceDecoder(TypeDefinition decoderType, HashSet<string> encryptedNames)
    {
        var module = _ctx.Module;
        var ts = module.TypeSystem;

        var asmType = module.ImportReference(typeof(System.Reflection.Assembly));
        var streamType = module.ImportReference(typeof(System.IO.Stream));
        var memStreamType = module.ImportReference(typeof(System.IO.MemoryStream));

        var method = new MethodDefinition(
            "R",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            streamType);
        method.Parameters.Add(new ParameterDefinition("a", ParameterAttributes.None, asmType));
        method.Parameters.Add(new ParameterDefinition("n", ParameterAttributes.None, ts.String));
        decoderType.Methods.Add(method);

        var body = method.Body;
        body.InitLocals = true;
        var vStream = new VariableDefinition(streamType);
        var vBuf = new VariableDefinition(new ArrayType(ts.Byte));
        var vRead = new VariableDefinition(ts.Int32);
        var vJ = new VariableDefinition(ts.Int32);
        body.Variables.Add(vStream);
        body.Variables.Add(vBuf);
        body.Variables.Add(vRead);
        body.Variables.Add(vJ);

        var il = body.GetILProcessor();

        // Stream s = a.GetManifestResourceStream(n);
        var getStream = module.ImportReference(typeof(System.Reflection.Assembly).GetMethod(
            "GetManifestResourceStream", new[] { typeof(string) })!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, getStream);
        il.Emit(OpCodes.Stloc, vStream);

        // if (s == null) return null;
        var notNull = il.Create(OpCodes.Ldloc, vStream);
        il.Emit(OpCodes.Ldloc, vStream);
        il.Emit(OpCodes.Brtrue, notNull);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);

        // byte[] buf = new byte[(int)s.Length];
        il.Append(notNull);
        var streamLength = module.ImportReference(typeof(System.IO.Stream).GetProperty("Length")!.GetGetMethod()!);
        il.Emit(OpCodes.Callvirt, streamLength);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Newarr, ts.Byte);
        il.Emit(OpCodes.Stloc, vBuf);

        // int read = s.Read(buf, 0, buf.Length);
        var streamRead = module.ImportReference(typeof(System.IO.Stream).GetMethod(
            "Read", new[] { typeof(byte[]), typeof(int), typeof(int) })!);
        il.Emit(OpCodes.Ldloc, vStream);
        il.Emit(OpCodes.Ldloc, vBuf);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldloc, vBuf);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Callvirt, streamRead);
        il.Emit(OpCodes.Stloc, vRead);

        // s.Dispose();
        var streamDispose = module.ImportReference(typeof(System.IO.Stream).GetMethod("Dispose", Type.EmptyTypes)!);
        il.Emit(OpCodes.Ldloc, vStream);
        il.Emit(OpCodes.Callvirt, streamDispose);

        // for (int j = 0; j < read; j++) buf[j] ^= (byte)(Key + j % 251);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, vJ);
        var loopCond = il.Create(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Br, loopCond);

        var loopBody = il.Create(OpCodes.Ldloc, vBuf);
        il.Append(loopBody);
        il.Emit(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Ldelema, ts.Byte);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldind_U1);
        il.Emit(OpCodes.Ldc_I4, (int)Key);
        il.Emit(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Ldc_I4, 251);
        il.Emit(OpCodes.Rem);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I4, 0xFF);
        il.Emit(OpCodes.And);
        il.Emit(OpCodes.Xor);
        il.Emit(OpCodes.Conv_U1);
        il.Emit(OpCodes.Stind_I1);

        il.Emit(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, vJ);

        il.Append(loopCond);
        il.Emit(OpCodes.Ldloc, vRead);
        il.Emit(OpCodes.Blt, loopBody);

        // return new MemoryStream(buf, 0, read);
        var memCtor = module.ImportReference(typeof(System.IO.MemoryStream).GetConstructor(
            new[] { typeof(byte[]), typeof(int), typeof(int) })!);
        il.Emit(OpCodes.Ldloc, vBuf);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldloc, vRead);
        il.Emit(OpCodes.Newobj, memCtor);
        il.Emit(OpCodes.Ret);

        return method;
    }

    private void RewriteCallSites(MethodDefinition decoder, TypeDefinition decoderType)
    {
        var module = _ctx.Module;
        var decoderRef = module.ImportReference(decoder);

        foreach (var type in module.GetAllTypes())
        {
            if (type == decoderType) continue; // skip the decoder's own type — its callvirt is what reads the encrypted bytes
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                foreach (var ins in method.Body.Instructions)
                {
                    if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) &&
                        ins.Operand is MethodReference mr &&
                        mr.DeclaringType.FullName == "System.Reflection.Assembly" &&
                        mr.Name == "GetManifestResourceStream" &&
                        mr.Parameters.Count == 1 &&
                        mr.Parameters[0].ParameterType.FullName == "System.String")
                    {
                        ins.OpCode = OpCodes.Call;
                        ins.Operand = decoderRef;
                    }
                }
            }
        }
    }
}
