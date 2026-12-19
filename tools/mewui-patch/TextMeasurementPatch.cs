using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class TextMeasurementPatch
{
    internal static void Apply(ModuleDefinition module)
    {
        // A measure pass and the following arrange can shape the same text.
        // Offer the host the completed scalar advances before releasing the
        // request. No native handle or pooled destination escapes the call.
        var type = module.GetType("Aprillz.MewUI.Rendering.DirectWrite.DirectWriteTextMeasure");
        var fill = type.Methods.Single(m => m.Name == "FillPrefixAdvances");
        var parameters = fill.Parameters;
        var body = fill.Body;
        var start = body.Instructions[0];
        var end = body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
        if (parameters.Count != 7 || parameters[3].ParameterType.FullName != "System.ReadOnlySpan`1<System.Char>" ||
            parameters[6].ParameterType.FullName != "System.Span`1<System.Double>" || end != body.Instructions.Last() ||
            end.Previous.OpCode != OpCodes.Endfinally)
            throw new InvalidOperationException("Review DirectWrite advance measurement.");

        var factory = module.GetType("Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsFactory");
        MeasureLabels(module, factory);
        var kind = module.TypeSystem;
        var (field, invoke) = AddCallback(factory, "PookieTextAdvances", typeof(Func<,,,,,,,,>),
            kind.Object, kind.Single, kind.Double, kind.Int32, kind.Int32, parameters[3].ParameterType,
            parameters[6].ParameterType, kind.Boolean, kind.Boolean);
        var il = body.GetILProcessor();

        var cache = new VariableDefinition(field.FieldType);
        body.Variables.Add(cache);
        void Hook(Instruction at, bool store)
        {
            void Add(Instruction op) => il.InsertBefore(at, op);
            if (!store)
            {
                Add(il.Create(OpCodes.Ldsfld, field));
                Add(il.Create(OpCodes.Stloc, cache));
            }
            Add(il.Create(OpCodes.Ldloc, cache));
            Add(il.Create(OpCodes.Brfalse_S, at));
            Add(il.Create(OpCodes.Ldloc, cache));
            Add(il.Create(OpCodes.Ldarg_1)); // DirectWriteFont
            Add(il.Create(OpCodes.Ldarg_S, parameters[4])); // pixelsPerDip
            Add(il.Create(OpCodes.Ldarg_S, parameters[5])); // letterSpacing
            AddFontVersions(module, Add);
            Add(il.Create(OpCodes.Ldarg_3)); // text
            Add(il.Create(OpCodes.Ldarg_S, parameters[6])); // advances
            Add(il.Create(store ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
            Add(il.Create(OpCodes.Callvirt, invoke));
            if (store) Add(il.Create(OpCodes.Pop));
            else
            {
                Add(il.Create(OpCodes.Brfalse_S, at));
                Add(il.Create(OpCodes.Ret));
            }
        }

        Hook(start, false);
        // Keep the existing leave target and exception-handler boundary.
        end.OpCode = OpCodes.Nop;
        var done = il.Create(OpCodes.Ret);
        il.Append(done);
        Hook(done, true);
    }

    // Only the Direct2D measurement context's unconstrained single-line
    // request. Rendering also has a MeasureText overload with other inputs.
    private static void MeasureLabels(ModuleDefinition module, TypeDefinition factory)
    {
        var type = module.GetType("Aprillz.MewUI.Rendering.Direct2D.Direct2DMeasurementContext");
        var method = type.Methods.Single(m => m.Name == "MeasureText" && m.Parameters.Count == 3);
        var body = method.Body;
        var start = body.Instructions[0];
        var end = body.Instructions.Last();
        var size = method.ReturnType;
        var empty = body.Instructions.Single(i => i.Operand is FieldReference { Name: "Empty" }).Operand as FieldReference;
        var scale = type.Fields.Single(f => f.Name == "_pixelsPerDip");
        if (end.OpCode != OpCodes.Ret || end.Previous.Operand is not MethodReference { Name: "get_MeasuredSize" } ||
            size.FullName != "Aprillz.MewUI.Size" || empty?.DeclaringType.FullName != size.FullName ||
            method.Parameters[0].ParameterType.FullName != "System.ReadOnlySpan`1<System.Char>" ||
            body.Instructions.Any(i => i.OpCode == OpCodes.Ldarg_3 || i.Operand == method.Parameters[2]))
            throw new InvalidOperationException("Review Direct2D's unconstrained label measurement.");
        var isEmpty = module.ImportReference(size.Resolve().Properties.Single(p => p.Name == "IsEmpty").GetMethod);
        var kind = module.TypeSystem;
        var (field, invoke) = AddCallback(factory, "PookieTextSize", typeof(Func<,,,,,,>),
            kind.Object, kind.Single, kind.Int32, kind.Int32, method.Parameters[0].ParameterType, size, size);
        var cache = new VariableDefinition(field.FieldType);
        var value = new VariableDefinition(size);
        body.Variables.Add(cache);
        body.Variables.Add(value);
        var il = body.GetILProcessor();
        void Hook(Instruction at, bool write)
        {
            void Add(Instruction op) => il.InsertBefore(at, op);
            if (write)
            {
                Add(il.Create(OpCodes.Dup));
                Add(il.Create(OpCodes.Stloc, value));
            }
            else
            {
                Add(il.Create(OpCodes.Ldsfld, field));
                Add(il.Create(OpCodes.Stloc, cache));
            }
            Add(il.Create(OpCodes.Ldloc, cache));
            Add(il.Create(OpCodes.Brfalse_S, at));
            Add(il.Create(OpCodes.Ldloc, cache));
            Add(il.Create(OpCodes.Ldarg_2));
            Add(il.Create(OpCodes.Ldarg_0));
            Add(il.Create(OpCodes.Ldfld, scale));
            AddFontVersions(module, Add);
            Add(il.Create(OpCodes.Ldarg_1));
            Add(write ? il.Create(OpCodes.Ldloc, value) : il.Create(OpCodes.Ldsfld, empty));
            Add(il.Create(OpCodes.Callvirt, invoke));
            if (write) Add(il.Create(OpCodes.Pop));
            else
            {
                Add(il.Create(OpCodes.Stloc, value));
                Add(il.Create(OpCodes.Ldloca, value));
                Add(il.Create(OpCodes.Call, isEmpty));
                Add(il.Create(OpCodes.Brtrue_S, at));
                Add(il.Create(OpCodes.Ldloc, value));
                Add(il.Create(OpCodes.Ret));
            }
        }
        Hook(start, false);
        Hook(end, true);
    }

    private static (FieldDefinition, MethodReference) AddCallback(TypeDefinition factory, string name,
        Type callback, params TypeReference[] arguments)
    {
        var module = factory.Module;
        var signature = new GenericInstanceType(module.ImportReference(callback));
        signature.ElementType.Scope = module.TypeSystem.CoreLibrary;
        foreach (var argument in arguments) signature.GenericArguments.Add(argument);
        var field = new FieldDefinition(name, FieldAttributes.Public | FieldAttributes.Static, signature);
        factory.Fields.Add(field);
        var invoke = module.ImportReference(callback.GetMethod("Invoke")!);
        invoke.DeclaringType = signature;
        return (field, invoke);
    }

    private static void AddFontVersions(ModuleDefinition module, Action<Instruction> add)
    {
        foreach (var owner in new[] { "FontFallback", "FontRegistry" })
        {
            var version = module.GetMemberReferences().OfType<MethodReference>()
                .Single(m => m.Name == "get_Version" && m.DeclaringType.Name == owner);
            add(Instruction.Create(OpCodes.Call, version));
        }
    }
}
