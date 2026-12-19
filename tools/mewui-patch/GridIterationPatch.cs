using Mono.Cecil;
using Mono.Cecil.Cil;

// Grid repeatedly enumerates its own IReadOnlyList<T> row and column
// definitions while arranging scrolled content. These three loops assign
// sizes and offsets only. Use indices like the adjacent ApplyFinalSizes
// loop, avoiding a boxed enumerator per axis per pass.
internal static class GridIterationPatch
{
    internal static void Apply(ModuleDefinition module)
    {
        var grid = module.GetType("Aprillz.MewUI.Controls.Grid");
        Rewrite(grid.Methods.Single(m => m.Name == "CalculateOffsets"), 1);
        Rewrite(grid.Methods.Single(m => m.Name == "CommitActualSizes"), 2);
    }

    private static void Rewrite(MethodDefinition method, int loops)
    {
        var module = method.Module;
        var body = method.Body;
        var il = body.GetILProcessor();
        var handlers = body.ExceptionHandlers.ToArray();
        if (handlers.Length != loops) throw Unexpected(method);
        foreach (var handler in handlers)
        {
            var get = handler.TryStart.Previous.Previous;
            var current = handler.TryStart.Next.Next;
            var move = handler.HandlerStart.Previous.Previous.Previous;
            if (handler.HandlerType != ExceptionHandlerType.Finally ||
                get.Operand is not MethodReference { Name: "GetEnumerator" } ||
                current.Operand is not MethodReference { Name: "get_Current" } ||
                move.Operand is not MethodReference { Name: "MoveNext" } ||
                move.Next.OpCode != OpCodes.Brtrue_S || move.Next.Operand != current.Previous ||
                move.Next.Next.OpCode != OpCodes.Leave_S || move.Next.Next.Operand != handler.HandlerEnd)
                throw Unexpected(method);
            var arg = get.Previous.OpCode.Code switch
            {
                Code.Ldarg_0 => 0, Code.Ldarg_1 => 1, _ => throw Unexpected(method)
            };
            var index = body.Variables[get.Next.OpCode.Code switch
            {
                Code.Stloc_0 => 0, Code.Stloc_1 => 1, Code.Stloc_2 => 2, _ => throw Unexpected(method)
            }];
            if (method.Parameters[arg].ParameterType is not GenericInstanceType list ||
                list.ElementType.FullName != "System.Collections.Generic.IReadOnlyList`1")
                throw Unexpected(method);
            var item = module.ImportReference(typeof(IReadOnlyList<>).GetProperty("Item")!.GetMethod!);
            item.DeclaringType = list;
            var collection = new GenericInstanceType(module.ImportReference(typeof(IReadOnlyCollection<>)));
            collection.ElementType.Scope = list.ElementType.Scope;
            collection.GenericArguments.Add(list.GenericArguments[0]);
            var count = module.ImportReference(typeof(IReadOnlyCollection<>).GetProperty("Count")!.GetMethod!);
            count.DeclaringType = collection;

            // index = -1, Current becomes definitions[index].
            index.VariableType = module.TypeSystem.Int32;
            var load = get.Previous.OpCode;
            get.Previous.OpCode = OpCodes.Ldc_I4_M1;
            il.Remove(get);
            current.Previous.OpCode = load;
            il.InsertBefore(current, il.Create(OpCodes.Ldloc, index));
            current.Operand = item;

            // MoveNext becomes ++index < definitions.Count. No enumerator
            // remains for the compiler-generated finally to dispose.
            foreach (var instruction in new[] {
                il.Create(OpCodes.Ldc_I4_1), il.Create(OpCodes.Add), il.Create(OpCodes.Dup),
                il.Create(OpCodes.Stloc, index), il.Create(load)
            }) il.InsertBefore(move, instruction);
            move.Operand = count;
            move.Next.OpCode = OpCodes.Blt_S;
            body.ExceptionHandlers.Remove(handler);
            while (move.Next.Next != handler.HandlerEnd) il.Remove(move.Next.Next);
        }
    }

    private static InvalidOperationException Unexpected(MethodDefinition method) =>
        new($"Review the Grid.{method.Name} definition loops.");
}
