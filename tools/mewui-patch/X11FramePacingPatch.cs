using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class X11FramePacingPatch
{
    internal static void Apply(ModuleDefinition module)
    {
        const string prefix = "Aprillz.MewUI.Platform.Linux.X11.";
        var backend = module.GetType(prefix + "X11WindowBackend");
        var host = module.GetType(prefix + "X11PlatformHost");
        var backendHost = backend.Fields.Single(field => field.Name == "_host" && field.FieldType == host);
        var refreshRate = host.Methods.Single(method => method.Name == "GetDisplayRefreshHz");
        var render = backend.Methods.Single(method => method.Name == "RenderIfNeeded");

        // XWayland's virtual screen can report 15 Hz for a 155 Hz output.
        // Prefer the active output for both animations and invalidated frames.
        // Zero retains the original RandR lookup and its fallback.
        var outputHz = new FieldDefinition("PookieOutputRefreshHz", FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Int32);
        host.Fields.Add(outputHz);
        var original = refreshRate.Body.Instructions[0];
        var rate = refreshRate.Body.GetILProcessor();
        rate.InsertBefore(original, rate.Create(OpCodes.Ldsfld, outputHz));
        rate.InsertBefore(original, rate.Create(OpCodes.Brfalse_S, original));
        rate.InsertBefore(original, rate.Create(OpCodes.Ldsfld, outputHz));
        rate.InsertBefore(original, rate.Create(OpCodes.Ret));

        // The loop is already paced by the output clock. With XWayland
        // waiting again in GLX can consume the following refresh as well.
        var draw = backend.Methods.Single(method => method.Name == "Render");
        var surface = draw.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Newobj &&
            instruction.Operand is MethodReference { DeclaringType.Name: "X11GLWindowSurface" });
        if (((MethodReference)surface.Operand).Parameters[^1].ParameterType.MetadataType != MetadataType.Boolean)
            throw new InvalidOperationException("Review X11 immediate presentation for this MewUI build.");
        var submit = draw.Body.GetILProcessor();
        submit.InsertBefore(surface, submit.Create(OpCodes.Ldsfld, outputHz));
        submit.InsertBefore(surface, submit.Create(OpCodes.Ldc_I4_0));
        submit.InsertBefore(surface, submit.Create(OpCodes.Cgt));
        submit.InsertBefore(surface, submit.Create(OpCodes.Or));

        // Match the pinned backend's expression: 16 * Stopwatch.Frequency / 1000.
        var start = render.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Ldc_I4_S &&
            Convert.ToInt32(instruction.Operand) == 16);
        var expression = render.Body.Instructions.SkipWhile(instruction => instruction != start)
            .TakeWhile(instruction => instruction.OpCode != OpCodes.Div).ToArray();
        var frequency = expression.Select(instruction => instruction.Operand).OfType<FieldReference>()
            .Single(field => field.Name == "Frequency" && field.DeclaringType.FullName == "System.Diagnostics.Stopwatch");
        var divide = expression[^1].Next;
        if (!expression.Any(instruction => instruction.OpCode == OpCodes.Mul) ||
            !expression.Any(instruction => instruction.OpCode == OpCodes.Ldc_I4 && Equals(instruction.Operand, 1000)) ||
            divide?.OpCode != OpCodes.Div)
            throw new InvalidOperationException("Review X11 invalidation frame pacing for this MewUI build.");

        var interval = new MethodDefinition("PookieInvalidatedFrameInterval", MethodAttributes.Assembly, module.TypeSystem.Int64);
        host.Methods.Add(interval);
        interval.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
        var il = interval.Body.GetILProcessor();
        var fallback = Instruction.Create(OpCodes.Ldc_I4_S, (sbyte)16);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, refreshRate);
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Ldc_I4_S, (sbyte)60);
        il.Emit(OpCodes.Ble, fallback);
        il.Emit(OpCodes.Ldsfld, frequency);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Div);
        il.Emit(OpCodes.Ret);
        il.Append(fallback);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Ldsfld, frequency);
        il.Emit(OpCodes.Mul);
        il.Emit(OpCodes.Ldc_I4, 1000);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Div);
        il.Emit(OpCodes.Ret);

        // Keep the backend's existing deadline accumulation and idle polling.
        // Only the interval changes, so an idle window still stops repainting.
        start.OpCode = OpCodes.Ldarg_0;
        start.Operand = null;
        foreach (var instruction in expression.Skip(1).Append(divide))
        {
            instruction.OpCode = OpCodes.Nop;
            instruction.Operand = null;
        }
        il = render.Body.GetILProcessor();
        var loadHost = Instruction.Create(OpCodes.Ldfld, backendHost);
        il.InsertAfter(start, loadHost);
        il.InsertAfter(loadHost, Instruction.Create(OpCodes.Call, interval));

    }
}
