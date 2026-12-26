using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static class X11ScrollAxisPatch
{
    internal static void Apply(ModuleDefinition module)
    {
        var backend = module.GetType("Aprillz.MewUI.Platform.Linux.X11.X11WindowBackend");
        var cache = backend.Methods.Single(m => m.Name == "CacheXI2ScrollAxes");
        var axis = backend.NestedTypes.Single(t => t.Name == "XI2ScrollAxis");
        var device = module.GetType("Aprillz.MewUI.Native.XIDeviceInfo");
        var scroll = module.GetType("Aprillz.MewUI.Native.XIScrollClassInfo");
        var seed = CreateSeedMethod(module, backend, axis, device);

        // CacheXI2ScrollAxes already owns the XIQueryDevice result. Seed each
        // new axis before it is added to the dictionary, while classes are valid.
        cache.Body.SimplifyMacros();
        var insert = cache.Body.Instructions.Single(i => i.Operand is FieldReference
            { Name: "Increment" } field && field.DeclaringType == axis && i.OpCode == OpCodes.Stfld).Next;
        if (insert.Operand is not MethodReference { Name: "set_Item" })
            throw new InvalidOperationException("Review X11 scroll axis initialization for this MewUI build.");
        var il = cache.Body.GetILProcessor();
        il.InsertBefore(insert, il.Create(OpCodes.Dup));
        il.InsertBefore(insert, il.Create(OpCodes.Ldloc, cache.Body.Variables.Single(v => v.VariableType == device)));
        il.InsertBefore(insert, il.Create(OpCodes.Ldloc, cache.Body.Variables.Single(v => v.VariableType == scroll)));
        il.InsertBefore(insert, il.Create(OpCodes.Ldfld, scroll.Fields.Single(f => f.Name == "number")));
        il.InsertBefore(insert, il.Create(OpCodes.Call, seed));
        cache.Body.OptimizeMacros();

        // XI2 values accumulate across windows. Refresh on EnterNotify, even
        // when focus never changed. Leave ordinary motion and core buttons alone.
        var events = backend.Methods.Single(m => m.Name == "ProcessEvent");
        var first = events.Body.Instructions[0];
        il = events.Body.GetILProcessor();
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first, il.Create(OpCodes.Ldfld, module.GetType("Aprillz.MewUI.Native.XEvent").Fields.Single(f => f.Name == "type")));
        il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_7)); // EnterNotify
        il.InsertBefore(first, il.Create(OpCodes.Bne_Un_S, first));
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Ldfld, backend.Fields.Single(f => f.Name == "_xi2Enabled")));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse_S, first));
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Call, cache));
    }

    private static MethodDefinition CreateSeedMethod(ModuleDefinition module, TypeDefinition backend,
        TypeDefinition axis, TypeDefinition device)
    {
        var valuator = module.GetType("Aprillz.MewUI.Native.XIValuatorClassInfo");
        var seed = new MethodDefinition("PookieSeedScrollAxis", MethodAttributes.Private | MethodAttributes.Static, module.TypeSystem.Void);
        backend.Methods.Add(seed);
        seed.Parameters.Add(new ParameterDefinition(axis));
        seed.Parameters.Add(new ParameterDefinition(device));
        seed.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
        seed.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
        seed.Body.Variables.Add(new VariableDefinition(module.TypeSystem.IntPtr));

        // Find the XIValuatorClassInfo with the same number as this scroll
        // class. Class order is arbitrary. Without a match keep MewUI's lazy
        // first sample instead of treating an unknown counter as zero.
        var il = seed.Body.GetILProcessor();
        var next = il.Create(OpCodes.Ldloc_0);
        var done = il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldfld, device.Fields.Single(f => f.Name == "num_classes"));
        il.Emit(OpCodes.Stloc_0);
        il.Append(next);
        il.Emit(OpCodes.Brfalse_S, done);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldfld, device.Fields.Single(f => f.Name == "classes"));
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Sizeof, module.TypeSystem.IntPtr);
        il.Emit(OpCodes.Mul);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldind_I);
        il.Emit(OpCodes.Stloc_1);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Brfalse_S, next);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldind_I4);
        il.Emit(OpCodes.Ldc_I4_2); // XIValuatorClass
        il.Emit(OpCodes.Bne_Un_S, next);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldfld, valuator.Fields.Single(f => f.Name == "number"));
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Bne_Un_S, next);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldfld, valuator.Fields.Single(f => f.Name == "value"));
        il.Emit(OpCodes.Stfld, axis.Fields.Single(f => f.Name == "LastValue"));
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stfld, axis.Fields.Single(f => f.Name == "HasLastValue"));
        il.Append(done);
        return seed;
    }
}
