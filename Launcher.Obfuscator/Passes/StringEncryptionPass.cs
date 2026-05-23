using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Encrypts all string literals. Replaces every `ldstr "..."` with `ldc.i4 idx; call string D(int)`.
/// A decoder type is injected with an encrypted blob, decrypted at runtime via XOR.
/// </summary>
internal sealed class StringEncryptionPass
{
    private readonly ObfuscationContext _ctx;

    public StringEncryptionPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        var strings = new List<string>();
        var indexByString = new Dictionary<string, int>(StringComparer.Ordinal);
        var sites = new List<(MethodBody body, Instruction ins, int idx)>();

        foreach (var type in _ctx.Module.GetAllTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                foreach (var ins in method.Body.Instructions)
                {
                    if (ins.OpCode != OpCodes.Ldstr) continue;
                    if (ins.Operand is not string s) continue;
                    if (!indexByString.TryGetValue(s, out int idx))
                    {
                        idx = strings.Count;
                        strings.Add(s);
                        indexByString[s] = idx;
                    }
                    sites.Add((method.Body, ins, idx));
                }
            }
        }

        if (sites.Count == 0) return;

        byte key = (byte)_ctx.Rng.Next(1, 256);
        var (blob, offsets) = BuildBlob(strings, key);
        var decoderMethod = DecoderTypeInjector.Inject(_ctx.Module, blob, offsets, key, _ctx.NameAllocator);
        var decoderRef = _ctx.Module.ImportReference(decoderMethod);

        foreach (var (body, ins, idx) in sites)
        {
            // Mutate the original ldstr in place to ldc.i4 idx, then insert call after it.
            ins.OpCode = OpCodes.Ldc_I4;
            ins.Operand = idx;
            body.GetILProcessor().InsertAfter(ins, Instruction.Create(OpCodes.Call, decoderRef));
        }
    }

    private static (byte[] blob, int[] offsets) BuildBlob(List<string> strings, byte key)
    {
        using var ms = new MemoryStream();
        var offsets = new int[strings.Count];
        for (int i = 0; i < strings.Count; i++)
        {
            offsets[i] = (int)ms.Position;
            var bytes = System.Text.Encoding.UTF8.GetBytes(strings[i]);
            ms.WriteByte((byte)(bytes.Length & 0xFF));
            ms.WriteByte((byte)((bytes.Length >> 8) & 0xFF));
            ms.WriteByte((byte)((bytes.Length >> 16) & 0xFF));
            ms.WriteByte((byte)((bytes.Length >> 24) & 0xFF));
            ms.Write(bytes, 0, bytes.Length);
        }
        var raw = ms.ToArray();
        for (int p = 0; p < raw.Length; p++)
            raw[p] ^= (byte)(key + (p % 251));
        return (raw, offsets);
    }
}

/// <summary>
/// Builds a runtime decoder type and injects it into the target module.
/// </summary>
internal static class DecoderTypeInjector
{
    public static MethodDefinition Inject(ModuleDefinition module, byte[] blob, int[] offsets, byte key, NameAllocator names)
    {
        var ts = module.TypeSystem;
        var objectType = ts.Object;
        var stringType = ts.String;
        var int32 = ts.Int32;
        var byteArr = new ArrayType(ts.Byte);
        var intArr = new ArrayType(int32);
        var strArr = new ArrayType(stringType);

        var typeName = names.Next();
        var type = new TypeDefinition(
            "",
            typeName,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            objectType);
        module.Types.Add(type);

        var fBlob = new FieldDefinition(names.Next(), FieldAttributes.Private | FieldAttributes.Static, byteArr);
        var fOffsets = new FieldDefinition(names.Next(), FieldAttributes.Private | FieldAttributes.Static, intArr);
        var fCache = new FieldDefinition(names.Next(), FieldAttributes.Private | FieldAttributes.Static, strArr);
        type.Fields.Add(fBlob);
        type.Fields.Add(fOffsets);
        type.Fields.Add(fCache);

        EmitStaticConstructor(module, type, fBlob, fOffsets, fCache, blob, offsets);
        var decode = EmitDecodeMethod(module, type, fBlob, fOffsets, fCache, key);
        return decode;
    }

    private static void EmitStaticConstructor(ModuleDefinition module, TypeDefinition type,
        FieldDefinition fBlob, FieldDefinition fOffsets, FieldDefinition fCache,
        byte[] blob, int[] offsets)
    {
        var ts = module.TypeSystem;
        var cctor = new MethodDefinition(".cctor",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName | MethodAttributes.HideBySig,
            ts.Void);
        type.Methods.Add(cctor);
        var il = cctor.Body.GetILProcessor();

        // _b = Convert.FromBase64String("<base64>");
        var convertFromBase64 = module.ImportReference(typeof(Convert).GetMethod(nameof(Convert.FromBase64String), new[] { typeof(string) })!);
        il.Emit(OpCodes.Ldstr, Convert.ToBase64String(blob));
        il.Emit(OpCodes.Call, convertFromBase64);
        il.Emit(OpCodes.Stsfld, fBlob);

        // _o = new int[N]; _o[i] = offsets[i];
        il.Emit(OpCodes.Ldc_I4, offsets.Length);
        il.Emit(OpCodes.Newarr, ts.Int32);
        il.Emit(OpCodes.Stsfld, fOffsets);
        for (int i = 0; i < offsets.Length; i++)
        {
            il.Emit(OpCodes.Ldsfld, fOffsets);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldc_I4, offsets[i]);
            il.Emit(OpCodes.Stelem_I4);
        }

        // _c = new string[N];
        il.Emit(OpCodes.Ldc_I4, offsets.Length);
        il.Emit(OpCodes.Newarr, ts.String);
        il.Emit(OpCodes.Stsfld, fCache);

        il.Emit(OpCodes.Ret);
    }

    private static MethodDefinition EmitDecodeMethod(ModuleDefinition module, TypeDefinition type,
        FieldDefinition fBlob, FieldDefinition fOffsets, FieldDefinition fCache, byte key)
    {
        var ts = module.TypeSystem;
        var decode = new MethodDefinition("D",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            ts.String);
        decode.Parameters.Add(new ParameterDefinition("i", ParameterAttributes.None, ts.Int32));
        type.Methods.Add(decode);

        var body = decode.Body;
        body.InitLocals = true;
        var vOff = new VariableDefinition(ts.Int32);
        var vLen = new VariableDefinition(ts.Int32);
        var vBuf = new VariableDefinition(new ArrayType(ts.Byte));
        var vJ = new VariableDefinition(ts.Int32);
        var vResult = new VariableDefinition(ts.String);
        body.Variables.Add(vOff);
        body.Variables.Add(vLen);
        body.Variables.Add(vBuf);
        body.Variables.Add(vJ);
        body.Variables.Add(vResult);

        var il = body.GetILProcessor();

        // _c[i] cache check: cached = _c[i]; if (cached != null) return cached;
        il.Emit(OpCodes.Ldsfld, fCache);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldelem_Ref);
        il.Emit(OpCodes.Stloc, vResult);
        il.Emit(OpCodes.Ldloc, vResult);
        var loadOffsets = il.Create(OpCodes.Ldsfld, fOffsets);
        il.Emit(OpCodes.Brfalse, loadOffsets);
        il.Emit(OpCodes.Ldloc, vResult);
        il.Emit(OpCodes.Ret);

        // off = _o[i]
        il.Append(loadOffsets);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stloc, vOff);

        // len = decode4bytes(off)
        EmitReadDecodedInt32(il, fBlob, vOff, vLen, key);

        // buf = new byte[len]
        il.Emit(OpCodes.Ldloc, vLen);
        il.Emit(OpCodes.Newarr, ts.Byte);
        il.Emit(OpCodes.Stloc, vBuf);

        // for (j=0; j<len; j++) buf[j] = decode(off+4+j)
        EmitDecodeLoop(il, fBlob, vOff, vLen, vBuf, vJ, key);

        // result = Encoding.UTF8.GetString(buf)
        var encUtf8 = module.ImportReference(typeof(System.Text.Encoding).GetProperty("UTF8")!.GetGetMethod()!);
        var encGet = module.ImportReference(typeof(System.Text.Encoding).GetMethod("GetString", new[] { typeof(byte[]) })!);
        il.Emit(OpCodes.Call, encUtf8);
        il.Emit(OpCodes.Ldloc, vBuf);
        il.Emit(OpCodes.Callvirt, encGet);
        il.Emit(OpCodes.Stloc, vResult);

        // _c[i] = result;
        il.Emit(OpCodes.Ldsfld, fCache);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vResult);
        il.Emit(OpCodes.Stelem_Ref);

        il.Emit(OpCodes.Ldloc, vResult);
        il.Emit(OpCodes.Ret);

        return decode;
    }

    private static void EmitReadDecodedInt32(ILProcessor il, FieldDefinition fBlob, VariableDefinition vOff, VariableDefinition vLen, byte key)
    {
        EmitDecodedByte(il, fBlob, vOff, 0, key);
        EmitDecodedByte(il, fBlob, vOff, 1, key);
        il.Emit(OpCodes.Ldc_I4_8);
        il.Emit(OpCodes.Shl);
        il.Emit(OpCodes.Or);
        EmitDecodedByte(il, fBlob, vOff, 2, key);
        il.Emit(OpCodes.Ldc_I4, 16);
        il.Emit(OpCodes.Shl);
        il.Emit(OpCodes.Or);
        EmitDecodedByte(il, fBlob, vOff, 3, key);
        il.Emit(OpCodes.Ldc_I4, 24);
        il.Emit(OpCodes.Shl);
        il.Emit(OpCodes.Or);
        il.Emit(OpCodes.Stloc, vLen);
    }

    private static void EmitDecodedByte(ILProcessor il, FieldDefinition fBlob, VariableDefinition vOff, int extra, byte key)
    {
        // (bytes[off+extra]) ^ ((key + ((off+extra) % 251)) & 0xFF)
        il.Emit(OpCodes.Ldsfld, fBlob);
        il.Emit(OpCodes.Ldloc, vOff);
        il.Emit(OpCodes.Ldc_I4, extra);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldelem_U1);

        il.Emit(OpCodes.Ldc_I4, (int)key);
        il.Emit(OpCodes.Ldloc, vOff);
        il.Emit(OpCodes.Ldc_I4, extra);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I4, 251);
        il.Emit(OpCodes.Rem);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I4, 0xFF);
        il.Emit(OpCodes.And);

        il.Emit(OpCodes.Xor);
        il.Emit(OpCodes.Ldc_I4, 0xFF);
        il.Emit(OpCodes.And);
    }

    private static void EmitDecodeLoop(ILProcessor il, FieldDefinition fBlob, VariableDefinition vOff, VariableDefinition vLen, VariableDefinition vBuf, VariableDefinition vJ, byte key)
    {
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, vJ);

        var cond = il.Create(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Br, cond);

        var loopBody = il.Create(OpCodes.Ldloc, vBuf);
        il.Append(loopBody);
        il.Emit(OpCodes.Ldloc, vJ);

        // index into blob: off + 4 + j
        il.Emit(OpCodes.Ldsfld, fBlob);
        il.Emit(OpCodes.Ldloc, vOff);
        il.Emit(OpCodes.Ldc_I4_4);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldelem_U1);

        // XOR with (key + ((off+4+j) % 251)) & 0xFF
        il.Emit(OpCodes.Ldc_I4, (int)key);
        il.Emit(OpCodes.Ldloc, vOff);
        il.Emit(OpCodes.Ldc_I4_4);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I4, 251);
        il.Emit(OpCodes.Rem);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I4, 0xFF);
        il.Emit(OpCodes.And);

        il.Emit(OpCodes.Xor);
        il.Emit(OpCodes.Conv_U1);
        il.Emit(OpCodes.Stelem_I1);

        il.Emit(OpCodes.Ldloc, vJ);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, vJ);

        il.Append(cond);
        il.Emit(OpCodes.Ldloc, vLen);
        il.Emit(OpCodes.Blt, loopBody);
    }
}
