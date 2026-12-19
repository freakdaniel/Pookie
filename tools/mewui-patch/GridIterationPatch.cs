using Mono.Cecil;
using Mono.Cecil.Cil;

// Avoid allocating predicates and boxed IReadOnlyList<T> enumerators in
// repeated Grid measure and arrange passes over the same placements.
internal static class GridIterationPatch
{
    internal static void Apply(ModuleDefinition module)
    {
        var grid = module.GetType("Aprillz.MewUI.Controls.Grid");
        RemovePredicates(grid);
        Rewrite(grid.Methods.Single(m => m.Name == "ComputeMeasureSizes"), 2);
        Rewrite(grid.Methods.Single(m => m.Name == "HasGroup"), 1);
        Rewrite(grid.Methods.Single(m => m.Name == "MeasurePlacements"), 1);
        Rewrite(grid.Methods.Single(m => m.Name == "InitializeMeasureSizes"), 1);
        Rewrite(grid.Methods.Single(m => m.Name == "CalculateOffsets"), 1);
        Rewrite(grid.Methods.Single(m => m.Name == "CommitActualSizes"), 2);
    }

    // GetCellGroup is called for every placement on every measure pass.
    // Its four predicates differ only by a constraint flag and a grid unit.
    // Pass these values directly into the same short-circuiting SpanHas loop.
    private static void RemovePredicates(TypeDefinition grid)
    {
        var group = grid.Methods.Single(m => m.Name == "GetCellGroup");
        var span = grid.Methods.Single(m => m.Name == "SpanHas");
        var unit = grid.Methods.Single(m => m.Name == "GetMeasureUnitType");
        var il = group.Body.GetILProcessor();
        var code = group.Body.Instructions;
        var calls = code.Where(i => i.Operand is GenericInstanceMethod { Name: "SpanHas" }).ToArray();
        if (calls.Length != 4 || code[0].OpCode != OpCodes.Newobj ||
            code[4].Operand is not FieldReference { Name: "finiteHeight" } ||
            code[7].Operand is not FieldReference { Name: "finiteWidth" } ||
            span.Parameters[3].ParameterType is not GenericInstanceType { ElementType.Name: "Func`2" })
            throw Unexpected(group);

        // Each generated predicate loads one captured flag, calls
        // GetMeasureUnitType and compares its result with a constant.
        foreach (var call in calls)
        {
            var create = call.Previous;
            var target = create.Previous;
            var receiver = target.Previous;
            if (create.OpCode != OpCodes.Newobj || target.OpCode != OpCodes.Ldftn ||
                receiver.OpCode != OpCodes.Ldloc_0 || target.Operand is not MethodDefinition predicate ||
                predicate.Body.Instructions is not [_, _, { Operand: FieldReference flag }, var convert, var value, var compare, _] ||
                convert.Operand != unit || compare.OpCode != OpCodes.Ceq ||
                value.OpCode.Code is not (Code.Ldc_I4_0 or Code.Ldc_I4_1 or Code.Ldc_I4_2))
                throw Unexpected(group);

            receiver.OpCode = OpCodes.Ldarg_S;
            receiver.Operand = group.Parameters.Single(p => p.Name == flag.Name);
            target.OpCode = value.OpCode;
            target.Operand = null;
            il.Remove(create);
        }
        for (int i = 0; i < 8; i++) il.Remove(code[0]); // closure and captured flags

        // T is always a RowDefinition or ColumnDefinition. Constrain it just
        // like ComputeMeasureSizes<T> so the JIT can use the reference directly.
        var definition = span.GenericParameters.Single();
        definition.Constraints.Add(new GenericParameterConstraint(unit.Parameters[0].ParameterType));
        span.Parameters[3].ParameterType = grid.Module.TypeSystem.Boolean;
        var expected = new ParameterDefinition(unit.ReturnType);
        span.Parameters.Add(expected);
        var invoke = span.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "Invoke" });
        var load = span.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldarg_3);
        if (invoke.Previous.Operand is not MethodReference { Name: "get_Item" } ||
            !span.Body.Instructions.Any(i => i.OpCode == OpCodes.Blt_S && i.Operand == load)) throw Unexpected(span);
        il = span.Body.GetILProcessor();
        load.OpCode = OpCodes.Nop; // loop target
        il.InsertBefore(invoke, il.Create(OpCodes.Box, definition));
        il.InsertBefore(invoke, il.Create(OpCodes.Ldarg_3));
        il.InsertBefore(invoke, il.Create(OpCodes.Call, unit));
        il.InsertBefore(invoke, il.Create(OpCodes.Ldarg_S, expected));
        invoke.OpCode = OpCodes.Ceq;
        invoke.Operand = null;
    }

    private static void Rewrite(MethodDefinition method, int loops)
    {
        var module = method.Module;
        var body = method.Body;
        var il = body.GetILProcessor();
        var handlers = body.ExceptionHandlers.Where(h =>
            h.TryStart.Previous.Previous.Operand is MethodReference { Name: "GetEnumerator",
                DeclaringType: GenericInstanceType { ElementType.FullName: "System.Collections.Generic.IEnumerable`1" } }).ToArray();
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
                move.Next.OpCode.Code is not (Code.Brtrue_S or Code.Brtrue) || move.Next.Operand != current.Previous ||
                move.Next.Next.OpCode != OpCodes.Leave_S || move.Next.Next.Operand != handler.HandlerEnd)
                throw Unexpected(method);
            var arg = get.Previous.OpCode.Code switch
            {
                Code.Ldarg_0 => 0, Code.Ldarg_1 => 1, Code.Ldarg_2 => 2, _ => throw Unexpected(method)
            };
            if (method.HasThis) arg--;
            if (arg < 0 || handler.TryStart.OpCode.Code is not (Code.Br or Code.Br_S))
                throw Unexpected(method);
            var index = body.Variables[get.Next.OpCode.Code switch
            {
                Code.Stloc_0 => 0, Code.Stloc_1 => 1, Code.Stloc_2 => 2,
                Code.Stloc_S => ((VariableDefinition)get.Next.Operand).Index, _ => throw Unexpected(method)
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
            move.Next.OpCode = OpCodes.Blt;
            handler.TryStart.OpCode = OpCodes.Br;
            for (var op = handler.TryStart; op != move; op = op.Next)
                if (op.OpCode == OpCodes.Leave_S) op.OpCode = OpCodes.Br_S;
            body.ExceptionHandlers.Remove(handler);
            while (move.Next.Next != handler.HandlerEnd) il.Remove(move.Next.Next);
        }
    }

    private static InvalidOperationException Unexpected(MethodDefinition method) =>
        new($"Review the Grid.{method.Name} definition loops.");
}
