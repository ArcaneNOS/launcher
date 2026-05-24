using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Launcher.Obfuscator.Passes;

/// <summary>
/// Replaces a small number of simple int-only methods with calls to a tiny stack-based
/// bytecode interpreter that's injected into the module. Each virtualized method's body
/// becomes one call to the interpreter; the original logic lives in a byte array.
///
/// Deliberately limited to keep AV heuristics happy:
///   * Tiny opcode set (≤ 30 ops), all simple int32 stack operations.
///   * Clean switch-based dispatcher — looks like any hand-written state machine.
///   * No reflection.Emit, no Marshal, no native crypto, no anti-debug.
///   * No "exec arbitrary IL" opcode — the VM cannot run anything the obfuscator
///     didn't translate at build time.
///   * Hard cap of <see cref="MaxVirtualizedPerAssembly"/> methods. Too many calls
///     into a single dispatcher would itself be a heuristic signal.
///   * Translation is conservative: any IL the translator doesn't fully understand
///     causes the method to be skipped.
///
/// Methods that qualify are pure-int helpers — arithmetic, bit-twiddling, simple
/// branches and loops over ints. Anything touching reference types, exceptions,
/// generics, async, or anything else gets skipped.
/// </summary>
internal sealed class VirtualizationPass
{
    private const int MaxVirtualizedPerAssembly = 20;

    private readonly ObfuscationContext _ctx;

    public VirtualizationPass(ObfuscationContext ctx) => _ctx = ctx;

    public void Run()
    {
        var candidates = new List<MethodDefinition>();
        foreach (var type in _ctx.Module.GetAllTypes())
        {
            if (type.IsInterface || type.HasGenericParameters) continue;
            if (Preservation.IsCompilerGenerated(type)) continue;
            foreach (var method in type.Methods)
            {
                if (IsCandidate(method)) candidates.Add(method);
                if (candidates.Count >= MaxVirtualizedPerAssembly * 4) break;
            }
            if (candidates.Count >= MaxVirtualizedPerAssembly * 4) break;
        }

        if (candidates.Count == 0) return;

        // Lazy-inject the dispatcher only if we actually have something to virtualize.
        MethodDefinition? dispatcher = null;
        int virtualized = 0;

        foreach (var method in candidates)
        {
            if (virtualized >= MaxVirtualizedPerAssembly) break;
            if (!TryTranslate(method, out var bytecode)) continue;

            dispatcher ??= InjectDispatcher();
            ReplaceWithDispatcherCall(method, bytecode!, dispatcher);
            virtualized++;
        }

        if (_ctx.Options.Verbose && virtualized > 0)
            Console.WriteLine($"  virtualize: {virtualized} methods");
    }

    // ---------------------------------------------------------------------
    // Eligibility
    // ---------------------------------------------------------------------

    private static bool IsCandidate(MethodDefinition method)
    {
        if (!method.HasBody) return false;
        if (method.IsConstructor || method.IsAbstract) return false;
        if (method.IsPInvokeImpl) return false;
        if (method.IsRuntimeSpecialName || method.IsSpecialName) return false;
        if (method.IsVirtual || method.HasOverrides) return false;
        if (method.HasGenericParameters) return false;
        if (Preservation.IsCompilerGenerated(method)) return false;
        if (method.Body.ExceptionHandlers.Count > 0) return false;
        // No ref / out params; no pointer types; non-primitive locals.
        if (!IsPureInt32(method.ReturnType) && method.ReturnType.FullName != "System.Void") return false;
        foreach (var p in method.Parameters)
            if (!IsPureInt32(p.ParameterType)) return false;
        foreach (var v in method.Body.Variables)
            if (!IsPureInt32(v.VariableType)) return false;
        // Skip extremely small methods — wrap pass already obscures them at zero VM cost.
        if (method.Body.Instructions.Count < 5) return false;
        // Skip extremely large methods — the dispatcher cost amortizes poorly.
        if (method.Body.Instructions.Count > 80) return false;
        // Skip instance methods that touch `this` — we'd need to box the receiver, which
        // pulls in reference-type handling. Keep v1 pure.
        if (!method.IsStatic) return false;
        return true;
    }

    private static bool IsPureInt32(TypeReference t)
    {
        return t.FullName == "System.Int32";
    }

    // ---------------------------------------------------------------------
    // Translation
    // ---------------------------------------------------------------------

    // Opcode table — kept tight on purpose.
    private const byte OpPushArg = 0x01;
    private const byte OpPushI4 = 0x02;
    private const byte OpStLoc = 0x10;
    private const byte OpLdLoc = 0x11;
    private const byte OpAdd = 0x20;
    private const byte OpSub = 0x21;
    private const byte OpMul = 0x22;
    private const byte OpDiv = 0x23;
    private const byte OpRem = 0x24;
    private const byte OpAnd = 0x25;
    private const byte OpOr = 0x26;
    private const byte OpXor = 0x27;
    private const byte OpShl = 0x28;
    private const byte OpShr = 0x29;
    private const byte OpNeg = 0x2A;
    private const byte OpNot = 0x2B;
    private const byte OpCeq = 0x30;
    private const byte OpClt = 0x31;
    private const byte OpCgt = 0x32;
    private const byte OpBr = 0x40;
    private const byte OpBrTrue = 0x41;
    private const byte OpBrFalse = 0x42;
    private const byte OpDup = 0x50;
    private const byte OpPop = 0x51;
    private const byte OpRet = 0x60;
    private const byte OpRetV = 0x61;

    private static bool TryTranslate(MethodDefinition method, out byte[]? bytecode)
    {
        bytecode = null;
        var instructions = method.Body.Instructions.ToList();
        var buf = new List<byte>();
        var offsetMap = new Dictionary<Instruction, int>(ReferenceEqualityComparer.Instance);
        // Two-pass: first pass emits with placeholder branch offsets, recording each instruction's
        // bytecode position; second pass patches the branch offsets.
        var pendingPatches = new List<(int patchOffset, Instruction target)>();

        foreach (var ins in instructions)
        {
            offsetMap[ins] = buf.Count;
            var op = ins.OpCode;

            // ldarg.* → PUSHARG
            if (op == OpCodes.Ldarg_0) { buf.Add(OpPushArg); buf.Add(0); continue; }
            if (op == OpCodes.Ldarg_1) { buf.Add(OpPushArg); buf.Add(1); continue; }
            if (op == OpCodes.Ldarg_2) { buf.Add(OpPushArg); buf.Add(2); continue; }
            if (op == OpCodes.Ldarg_3) { buf.Add(OpPushArg); buf.Add(3); continue; }
            if (op == OpCodes.Ldarg_S || op == OpCodes.Ldarg)
            {
                var p = (ParameterDefinition)ins.Operand;
                if (p.Index < 0 || p.Index >= 255) return false;
                buf.Add(OpPushArg); buf.Add((byte)p.Index); continue;
            }

            // ldc.i4.* → PUSHI4
            if (TryReadInt32Constant(ins, out int constValue)) { buf.Add(OpPushI4); WriteI4(buf, constValue); continue; }

            // stloc.* → STLOC
            if (op == OpCodes.Stloc_0) { buf.Add(OpStLoc); buf.Add(0); continue; }
            if (op == OpCodes.Stloc_1) { buf.Add(OpStLoc); buf.Add(1); continue; }
            if (op == OpCodes.Stloc_2) { buf.Add(OpStLoc); buf.Add(2); continue; }
            if (op == OpCodes.Stloc_3) { buf.Add(OpStLoc); buf.Add(3); continue; }
            if (op == OpCodes.Stloc_S || op == OpCodes.Stloc)
            {
                var v = (VariableDefinition)ins.Operand;
                if (v.Index < 0 || v.Index >= 16) return false;
                buf.Add(OpStLoc); buf.Add((byte)v.Index); continue;
            }

            // ldloc.* → LDLOC
            if (op == OpCodes.Ldloc_0) { buf.Add(OpLdLoc); buf.Add(0); continue; }
            if (op == OpCodes.Ldloc_1) { buf.Add(OpLdLoc); buf.Add(1); continue; }
            if (op == OpCodes.Ldloc_2) { buf.Add(OpLdLoc); buf.Add(2); continue; }
            if (op == OpCodes.Ldloc_3) { buf.Add(OpLdLoc); buf.Add(3); continue; }
            if (op == OpCodes.Ldloc_S || op == OpCodes.Ldloc)
            {
                var v = (VariableDefinition)ins.Operand;
                if (v.Index < 0 || v.Index >= 16) return false;
                buf.Add(OpLdLoc); buf.Add((byte)v.Index); continue;
            }

            // Arithmetic / bitwise
            if (op == OpCodes.Add) { buf.Add(OpAdd); continue; }
            if (op == OpCodes.Sub) { buf.Add(OpSub); continue; }
            if (op == OpCodes.Mul) { buf.Add(OpMul); continue; }
            if (op == OpCodes.Div) { buf.Add(OpDiv); continue; }
            if (op == OpCodes.Rem) { buf.Add(OpRem); continue; }
            if (op == OpCodes.And) { buf.Add(OpAnd); continue; }
            if (op == OpCodes.Or) { buf.Add(OpOr); continue; }
            if (op == OpCodes.Xor) { buf.Add(OpXor); continue; }
            if (op == OpCodes.Shl) { buf.Add(OpShl); continue; }
            if (op == OpCodes.Shr) { buf.Add(OpShr); continue; }
            if (op == OpCodes.Neg) { buf.Add(OpNeg); continue; }
            if (op == OpCodes.Not) { buf.Add(OpNot); continue; }

            // Comparisons
            if (op == OpCodes.Ceq) { buf.Add(OpCeq); continue; }
            if (op == OpCodes.Clt) { buf.Add(OpClt); continue; }
            if (op == OpCodes.Cgt) { buf.Add(OpCgt); continue; }

            // Branches → emit opcode + 2-byte signed placeholder
            if (op == OpCodes.Br || op == OpCodes.Br_S)
            { buf.Add(OpBr); pendingPatches.Add((buf.Count, (Instruction)ins.Operand)); buf.Add(0); buf.Add(0); continue; }
            if (op == OpCodes.Brtrue || op == OpCodes.Brtrue_S)
            { buf.Add(OpBrTrue); pendingPatches.Add((buf.Count, (Instruction)ins.Operand)); buf.Add(0); buf.Add(0); continue; }
            if (op == OpCodes.Brfalse || op == OpCodes.Brfalse_S)
            { buf.Add(OpBrFalse); pendingPatches.Add((buf.Count, (Instruction)ins.Operand)); buf.Add(0); buf.Add(0); continue; }

            // Stack manipulation
            if (op == OpCodes.Dup) { buf.Add(OpDup); continue; }
            if (op == OpCodes.Pop) { buf.Add(OpPop); continue; }

            // Returns
            if (op == OpCodes.Ret)
            {
                buf.Add(method.ReturnType.FullName == "System.Void" ? OpRetV : OpRet);
                continue;
            }

            // Nop is harmless to drop.
            if (op == OpCodes.Nop) continue;

            // Anything else: bail out conservatively.
            return false;
        }

        // Patch branch offsets. Bytecode offset is relative to "next instruction" so the dispatcher
        // can compute `pc += offset` after reading both bytes.
        foreach (var (patchOffset, target) in pendingPatches)
        {
            if (!offsetMap.TryGetValue(target, out var targetBytecodeOffset)) return false;
            int rel = targetBytecodeOffset - (patchOffset + 2);
            if (rel < short.MinValue || rel > short.MaxValue) return false;
            buf[patchOffset] = (byte)(rel & 0xFF);
            buf[patchOffset + 1] = (byte)((rel >> 8) & 0xFF);
        }

        bytecode = buf.ToArray();
        return true;
    }

    private static bool TryReadInt32Constant(Instruction ins, out int value)
    {
        var op = ins.OpCode;
        if (op == OpCodes.Ldc_I4_M1) { value = -1; return true; }
        if (op == OpCodes.Ldc_I4_0) { value = 0; return true; }
        if (op == OpCodes.Ldc_I4_1) { value = 1; return true; }
        if (op == OpCodes.Ldc_I4_2) { value = 2; return true; }
        if (op == OpCodes.Ldc_I4_3) { value = 3; return true; }
        if (op == OpCodes.Ldc_I4_4) { value = 4; return true; }
        if (op == OpCodes.Ldc_I4_5) { value = 5; return true; }
        if (op == OpCodes.Ldc_I4_6) { value = 6; return true; }
        if (op == OpCodes.Ldc_I4_7) { value = 7; return true; }
        if (op == OpCodes.Ldc_I4_8) { value = 8; return true; }
        if (op == OpCodes.Ldc_I4_S) { value = (sbyte)ins.Operand; return true; }
        if (op == OpCodes.Ldc_I4) { value = (int)ins.Operand; return true; }
        value = 0;
        return false;
    }

    private static void WriteI4(List<byte> buf, int value)
    {
        buf.Add((byte)(value & 0xFF));
        buf.Add((byte)((value >> 8) & 0xFF));
        buf.Add((byte)((value >> 16) & 0xFF));
        buf.Add((byte)((value >> 24) & 0xFF));
    }

    // ---------------------------------------------------------------------
    // Dispatcher injection
    // ---------------------------------------------------------------------

    private MethodDefinition InjectDispatcher()
    {
        var module = _ctx.Module;
        var ts = module.TypeSystem;
        var int32 = ts.Int32;
        var intArray = new ArrayType(int32);
        var byteArray = new ArrayType(ts.Byte);

        var typeName = _ctx.NameAllocator.Next();
        var type = new TypeDefinition(
            "",
            typeName,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            ts.Object);
        module.Types.Add(type);

        var method = new MethodDefinition(
            "V",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            int32);
        method.Parameters.Add(new ParameterDefinition("c", ParameterAttributes.None, byteArray));
        method.Parameters.Add(new ParameterDefinition("a", ParameterAttributes.None, intArray));
        type.Methods.Add(method);

        var body = method.Body;
        body.InitLocals = true;

        // Locals: int[] stack (size 32), int sp, int[] locals (size 16), int pc, then scratch i32 a/b/r.
        var vStack = new VariableDefinition(intArray);
        var vSp = new VariableDefinition(int32);
        var vLocals = new VariableDefinition(intArray);
        var vPc = new VariableDefinition(int32);
        var vA = new VariableDefinition(int32);
        var vB = new VariableDefinition(int32);
        body.Variables.Add(vStack);
        body.Variables.Add(vSp);
        body.Variables.Add(vLocals);
        body.Variables.Add(vPc);
        body.Variables.Add(vA);
        body.Variables.Add(vB);

        var il = body.GetILProcessor();

        // stack = new int[32]
        il.Emit(OpCodes.Ldc_I4, 32);
        il.Emit(OpCodes.Newarr, int32);
        il.Emit(OpCodes.Stloc, vStack);
        // locals = new int[16]
        il.Emit(OpCodes.Ldc_I4, 16);
        il.Emit(OpCodes.Newarr, int32);
        il.Emit(OpCodes.Stloc, vLocals);
        // sp = 0, pc = 0
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, vSp);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, vPc);

        // loop: while (pc < code.Length) { switch (code[pc++]) { ... } }
        var loopHead = il.Create(OpCodes.Ldloc, vPc);
        il.Append(loopHead);
        il.Emit(OpCodes.Ldarg_0);   // code
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);

        // Branch out of loop when pc >= len → ret 0 (unreachable in well-formed bytecode but
        // satisfies the verifier and acts as a safety hatch).
        var exitNoVal = il.Create(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Bge, exitNoVal);

        // read opcode
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldelem_U1);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, vPc);   // pc++

        // Build the switch dispatch. We'll build a chain of explicit comparisons rather than a
        // true `switch` opcode — opcode IDs are sparse and a switch needs a dense table. Linear
        // chain is fine for ≤30 ops.

        var cases = new Dictionary<byte, Instruction>();

        // Helper to declare a case landing pad: marker instruction, comparison branch.
        void AddCase(byte opcode, Instruction landingPad) => cases[opcode] = landingPad;

        // Pre-create all landing pads (nop placeholders). We'll append their actual code later.
        var padPushArg = il.Create(OpCodes.Nop); AddCase(OpPushArg, padPushArg);
        var padPushI4 = il.Create(OpCodes.Nop); AddCase(OpPushI4, padPushI4);
        var padStLoc = il.Create(OpCodes.Nop); AddCase(OpStLoc, padStLoc);
        var padLdLoc = il.Create(OpCodes.Nop); AddCase(OpLdLoc, padLdLoc);
        var padAdd = il.Create(OpCodes.Nop); AddCase(OpAdd, padAdd);
        var padSub = il.Create(OpCodes.Nop); AddCase(OpSub, padSub);
        var padMul = il.Create(OpCodes.Nop); AddCase(OpMul, padMul);
        var padDiv = il.Create(OpCodes.Nop); AddCase(OpDiv, padDiv);
        var padRem = il.Create(OpCodes.Nop); AddCase(OpRem, padRem);
        var padAnd = il.Create(OpCodes.Nop); AddCase(OpAnd, padAnd);
        var padOr = il.Create(OpCodes.Nop); AddCase(OpOr, padOr);
        var padXor = il.Create(OpCodes.Nop); AddCase(OpXor, padXor);
        var padShl = il.Create(OpCodes.Nop); AddCase(OpShl, padShl);
        var padShr = il.Create(OpCodes.Nop); AddCase(OpShr, padShr);
        var padNeg = il.Create(OpCodes.Nop); AddCase(OpNeg, padNeg);
        var padNot = il.Create(OpCodes.Nop); AddCase(OpNot, padNot);
        var padCeq = il.Create(OpCodes.Nop); AddCase(OpCeq, padCeq);
        var padClt = il.Create(OpCodes.Nop); AddCase(OpClt, padClt);
        var padCgt = il.Create(OpCodes.Nop); AddCase(OpCgt, padCgt);
        var padBr = il.Create(OpCodes.Nop); AddCase(OpBr, padBr);
        var padBrTrue = il.Create(OpCodes.Nop); AddCase(OpBrTrue, padBrTrue);
        var padBrFalse = il.Create(OpCodes.Nop); AddCase(OpBrFalse, padBrFalse);
        var padDup = il.Create(OpCodes.Nop); AddCase(OpDup, padDup);
        var padPop = il.Create(OpCodes.Nop); AddCase(OpPop, padPop);
        var padRet = il.Create(OpCodes.Nop); AddCase(OpRet, padRet);
        var padRetV = il.Create(OpCodes.Nop); AddCase(OpRetV, padRetV);

        // Dispatch chain: top of stack has the opcode. Compare against each case key and beq to pad.
        // After all comparisons, fall through to exitNoVal (defensive — invalid opcode just exits).
        // We `dup` the opcode for each beq so it stays on stack for the next comparison.
        foreach (var kv in cases)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, (int)kv.Key);
            il.Emit(OpCodes.Beq, kv.Value);
        }
        il.Emit(OpCodes.Pop);   // discard the unmatched opcode
        il.Emit(OpCodes.Br, exitNoVal);

        // --- Case bodies ---
        // Each case body MUST start by `pop`ping the duplicated opcode that lingered on the stack
        // from the dispatch chain, before doing its work, then `br loopHead`.
        EmitPushArg(il, padPushArg, vPc, vStack, vSp, loopHead);
        EmitPushI4(il, padPushI4, vPc, vStack, vSp, loopHead);
        EmitStLoc(il, padStLoc, vPc, vLocals, vStack, vSp, loopHead);
        EmitLdLoc(il, padLdLoc, vPc, vLocals, vStack, vSp, loopHead);
        EmitBinary(il, padAdd, vStack, vSp, vA, vB, OpCodes.Add, loopHead);
        EmitBinary(il, padSub, vStack, vSp, vA, vB, OpCodes.Sub, loopHead);
        EmitBinary(il, padMul, vStack, vSp, vA, vB, OpCodes.Mul, loopHead);
        EmitBinary(il, padDiv, vStack, vSp, vA, vB, OpCodes.Div, loopHead);
        EmitBinary(il, padRem, vStack, vSp, vA, vB, OpCodes.Rem, loopHead);
        EmitBinary(il, padAnd, vStack, vSp, vA, vB, OpCodes.And, loopHead);
        EmitBinary(il, padOr,  vStack, vSp, vA, vB, OpCodes.Or, loopHead);
        EmitBinary(il, padXor, vStack, vSp, vA, vB, OpCodes.Xor, loopHead);
        EmitBinary(il, padShl, vStack, vSp, vA, vB, OpCodes.Shl, loopHead);
        EmitBinary(il, padShr, vStack, vSp, vA, vB, OpCodes.Shr, loopHead);
        EmitUnary(il, padNeg, vStack, vSp, vA, OpCodes.Neg, loopHead);
        EmitUnary(il, padNot, vStack, vSp, vA, OpCodes.Not, loopHead);
        EmitCompare(il, padCeq, vStack, vSp, vA, vB, OpCodes.Ceq, loopHead);
        EmitCompare(il, padClt, vStack, vSp, vA, vB, OpCodes.Clt, loopHead);
        EmitCompare(il, padCgt, vStack, vSp, vA, vB, OpCodes.Cgt, loopHead);
        EmitBr(il, padBr, vPc, loopHead);
        EmitBrCond(il, padBrTrue, vPc, vStack, vSp, takeIfNonZero: true, loopHead);
        EmitBrCond(il, padBrFalse, vPc, vStack, vSp, takeIfNonZero: false, loopHead);
        EmitDup(il, padDup, vStack, vSp, vA, loopHead);
        EmitPop(il, padPop, vSp, loopHead);
        // RET — return top of stack
        il.Append(padRet);
        il.Emit(OpCodes.Pop);   // discard opcode duplicate from dispatch
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Ret);
        // RETV — void return; produce dummy 0
        il.Append(padRetV);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);

        il.Append(exitNoVal);   // ldc.i4.0 placeholder
        il.Emit(OpCodes.Ret);

        return method;
    }

    private static void EmitPushArg(ILProcessor il, Instruction pad, VariableDefinition vPc,
        VariableDefinition vStack, VariableDefinition vSp, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);   // discard opcode duplicate
        // stack[sp++] = args[code[pc++]]
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldelem_U1);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vSp);
        Increment(il, vPc);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitPushI4(ILProcessor il, Instruction pad, VariableDefinition vPc,
        VariableDefinition vStack, VariableDefinition vSp, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // Read 4 little-endian bytes from code[pc..pc+4] into int32, push, pc += 4
        // We use BitConverter.ToInt32(byte[], int).
        var toInt32 = il.Body.Method.Module.ImportReference(
            typeof(BitConverter).GetMethod(nameof(BitConverter.ToInt32), new[] { typeof(byte[]), typeof(int) })!);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Call, toInt32);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vSp);
        // pc += 4
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldc_I4_4);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, vPc);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitStLoc(ILProcessor il, Instruction pad, VariableDefinition vPc,
        VariableDefinition vLocals, VariableDefinition vStack, VariableDefinition vSp, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // locals[code[pc++]] = stack[--sp]
        il.Emit(OpCodes.Ldloc, vLocals);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldelem_U1);
        il.Emit(OpCodes.Ldloc, vStack);
        Decrement(il, vSp);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vPc);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitLdLoc(ILProcessor il, Instruction pad, VariableDefinition vPc,
        VariableDefinition vLocals, VariableDefinition vStack, VariableDefinition vSp, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // stack[sp++] = locals[code[pc++]]
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldloc, vLocals);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldelem_U1);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vSp);
        Increment(il, vPc);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitBinary(ILProcessor il, Instruction pad, VariableDefinition vStack,
        VariableDefinition vSp, VariableDefinition vA, VariableDefinition vB, OpCode op, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // b = stack[--sp]; a = stack[--sp]; stack[sp++] = a OP b;
        Decrement(il, vSp);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stloc, vB);
        Decrement(il, vSp);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stloc, vA);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldloc, vA);
        il.Emit(OpCodes.Ldloc, vB);
        il.Emit(op);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vSp);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitUnary(ILProcessor il, Instruction pad, VariableDefinition vStack,
        VariableDefinition vSp, VariableDefinition vA, OpCode op, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // a = stack[--sp]; stack[sp++] = OP a
        Decrement(il, vSp);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stloc, vA);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldloc, vA);
        il.Emit(op);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vSp);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitCompare(ILProcessor il, Instruction pad, VariableDefinition vStack,
        VariableDefinition vSp, VariableDefinition vA, VariableDefinition vB, OpCode cmpOp, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // Same pattern as EmitBinary but the operation pushes 0/1.
        Decrement(il, vSp);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stloc, vB);
        Decrement(il, vSp);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stloc, vA);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldloc, vA);
        il.Emit(OpCodes.Ldloc, vB);
        il.Emit(cmpOp);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vSp);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitBr(ILProcessor il, Instruction pad, VariableDefinition vPc, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // pc += (short)((code[pc] | (code[pc+1] << 8))) + 2
        // i.e. read signed 16-bit offset, add 2 for the offset bytes themselves.
        ReadShortOffsetAndAdvance(il, vPc);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitBrCond(ILProcessor il, Instruction pad, VariableDefinition vPc,
        VariableDefinition vStack, VariableDefinition vSp, bool takeIfNonZero, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);   // discard opcode duplicate from dispatch chain
        // val = stack[--sp]
        Decrement(il, vSp);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldelem_I4);
        // Decide: if val (nonzero for brtrue / zero for brfalse) → take branch
        var takeLabel = il.Create(OpCodes.Nop);
        var notTakenLabel = il.Create(OpCodes.Nop);
        if (takeIfNonZero) il.Emit(OpCodes.Brtrue, takeLabel);
        else il.Emit(OpCodes.Brfalse, takeLabel);
        il.Emit(OpCodes.Br, notTakenLabel);

        // Taken: pc = pc + 2 + signedOffset
        il.Append(takeLabel);
        ReadShortOffsetAndAdvance(il, vPc);
        il.Emit(OpCodes.Br, loopHead);

        // Not taken: pc += 2
        il.Append(notTakenLabel);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldc_I4_2);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, vPc);
        il.Emit(OpCodes.Br, loopHead);
    }

    /// <summary>
    /// Sets pc = pc + 2 + signed16(code[pc]). Assumes empty stack on entry. Leaves empty stack.
    /// </summary>
    private static void ReadShortOffsetAndAdvance(ILProcessor il, VariableDefinition vPc)
    {
        // Stack: [oldPc + 2]
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldc_I4_2);
        il.Emit(OpCodes.Add);
        // Stack: [oldPc + 2, lowByte]
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldelem_U1);
        // Stack: [oldPc + 2, lowByte, highByte << 8]
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, vPc);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldelem_U1);
        il.Emit(OpCodes.Ldc_I4_8);
        il.Emit(OpCodes.Shl);
        // Stack: [oldPc + 2, combined16]
        il.Emit(OpCodes.Or);
        // Sign-extend: (val << 16) >> 16 (arithmetic shift right)
        il.Emit(OpCodes.Ldc_I4, 16);
        il.Emit(OpCodes.Shl);
        il.Emit(OpCodes.Ldc_I4, 16);
        il.Emit(OpCodes.Shr);
        // Stack: [(oldPc + 2) + signedOffset]
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, vPc);
    }

    private static void EmitDup(ILProcessor il, Instruction pad, VariableDefinition vStack,
        VariableDefinition vSp, VariableDefinition vA, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        // a = stack[sp-1]; stack[sp++] = a
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Stloc, vA);
        il.Emit(OpCodes.Ldloc, vStack);
        il.Emit(OpCodes.Ldloc, vSp);
        il.Emit(OpCodes.Ldloc, vA);
        il.Emit(OpCodes.Stelem_I4);
        Increment(il, vSp);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void EmitPop(ILProcessor il, Instruction pad, VariableDefinition vSp, Instruction loopHead)
    {
        il.Append(pad);
        il.Emit(OpCodes.Pop);
        Decrement(il, vSp);
        il.Emit(OpCodes.Br, loopHead);
    }

    private static void Increment(ILProcessor il, VariableDefinition v)
    {
        il.Emit(OpCodes.Ldloc, v);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, v);
    }

    private static void Decrement(ILProcessor il, VariableDefinition v)
    {
        il.Emit(OpCodes.Ldloc, v);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Stloc, v);
    }

    // ---------------------------------------------------------------------
    // Method body replacement
    // ---------------------------------------------------------------------

    private void ReplaceWithDispatcherCall(MethodDefinition method, byte[] bytecode, MethodDefinition dispatcher)
    {
        var module = _ctx.Module;
        var ts = module.TypeSystem;
        var byteArr = new ArrayType(ts.Byte);
        var intArr = new ArrayType(ts.Int32);

        // Add a static readonly field holding the bytecode blob, populated at module cctor or
        // inline via Convert.FromBase64String. Inline is simpler.
        var body = method.Body;
        body.Variables.Clear();
        body.ExceptionHandlers.Clear();
        body.Instructions.Clear();
        body.InitLocals = false;
        body.MaxStackSize = method.Parameters.Count + 8;

        var il = body.GetILProcessor();

        // code = Convert.FromBase64String("...")
        var fromBase64 = module.ImportReference(
            typeof(Convert).GetMethod(nameof(Convert.FromBase64String), new[] { typeof(string) })!);
        il.Emit(OpCodes.Ldstr, Convert.ToBase64String(bytecode));
        il.Emit(OpCodes.Call, fromBase64);

        // args = new int[N] { p0, p1, ... }
        il.Emit(OpCodes.Ldc_I4, method.Parameters.Count);
        il.Emit(OpCodes.Newarr, ts.Int32);
        for (int i = 0; i < method.Parameters.Count; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldarg, method.Parameters[i]);
            il.Emit(OpCodes.Stelem_I4);
        }

        // result = V(code, args)
        il.Emit(OpCodes.Call, dispatcher);

        // If method is void, pop the int result. Otherwise return it as-is (already int).
        if (method.ReturnType.FullName == "System.Void")
        {
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
        }
        else
        {
            il.Emit(OpCodes.Ret);
        }
    }
}
