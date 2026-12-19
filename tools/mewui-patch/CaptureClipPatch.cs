using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class CaptureClipPatch
{
    internal static void Apply(ModuleDefinition module, TypeDefinition visual)
    {
        // Only change the nullable clip in CaptureKey. Never change _ambientClip,
        // the composition plan or the actual clip applied during replay.
        var scene = module.GetType("Aprillz.MewUI.Rendering.Retained.SceneCapture");
        var capture = scene.Methods.Single(m => m.Name == "CaptureVisual");
        var code = capture.Body.Instructions;
        var transform = capture.Parameters.Single(p => p.Name == "transform");
        var rect = module.GetType("Aprillz.MewUI.Rect");
        var test = code.First(i => i.Operand is MethodReference { Name: "get_HasValue" });
        if (capture.Parameters[2].ParameterType != visual || transform.ParameterType.FullName != "System.Numerics.Matrix3x2" ||
            test.Previous.Previous.Previous.Operand is not FieldReference { Name: "_ambientClip" } ||
            test.Next.OpCode != OpCodes.Brfalse_S || test.Next.Operand is not Instruction empty ||
            empty.Previous.OpCode != OpCodes.Br_S || empty.Previous.Previous.OpCode != OpCodes.Stloc_S ||
            empty.Previous.Previous.Operand is not VariableDefinition ambient || ambient.VariableType != rect ||
            empty.Previous.Operand is not Instruction relative || relative.Operand != ambient ||
            relative.Next.Next.Operand is not FieldReference { Name: "_clipFrame" })
            throw new InvalidOperationException("Review the ambient clip in SceneCapture.CaptureVisual.");

        var signature = new GenericInstanceType(module.ImportReference(typeof(Func<,,,>)));
        signature.GenericArguments.Add(visual);
        signature.GenericArguments.Add(rect);
        signature.GenericArguments.Add(transform.ParameterType);
        signature.GenericArguments.Add(module.TypeSystem.Boolean);
        var covered = new FieldDefinition("PookieClipCovered", FieldAttributes.Public | FieldAttributes.Static, signature);
        visual.Fields.Add(covered);
        var invoke = module.ImportReference(typeof(Func<,,,>).GetMethod("Invoke")!);
        invoke.DeclaringType = signature;

        // Only clipped borders can opt in. Avoid a delegate call for every
        // text run, button and container while walking the visual tree.
        var il = capture.Body.GetILProcessor();
        var original = empty.Previous;
        var hook = new VariableDefinition(signature);
        capture.Body.Variables.Add(hook);
        il.InsertBefore(original, il.Create(OpCodes.Ldarg_3));
        il.InsertBefore(original, il.Create(OpCodes.Isinst, module.GetType("Aprillz.MewUI.Controls.Border")));
        il.InsertBefore(original, il.Create(OpCodes.Brfalse_S, original));
        il.InsertBefore(original, il.Create(OpCodes.Ldsfld, covered));
        il.InsertBefore(original, il.Create(OpCodes.Stloc, hook));
        il.InsertBefore(original, il.Create(OpCodes.Ldloc, hook));
        il.InsertBefore(original, il.Create(OpCodes.Brfalse_S, original));
        il.InsertBefore(original, il.Create(OpCodes.Ldloc, hook));
        il.InsertBefore(original, il.Create(OpCodes.Ldarg_3));
        il.InsertBefore(original, il.Create(OpCodes.Ldloc, ambient));
        il.InsertBefore(original, il.Create(OpCodes.Ldarg_S, transform));
        il.InsertBefore(original, il.Create(OpCodes.Callvirt, invoke));
        il.InsertBefore(original, il.Create(OpCodes.Brtrue_S, empty));
    }
}
