using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class SharedLabelPatch
{
    internal static void Apply(ModuleDefinition module)
    {
        // TextBlockBase has separate measure and render slots. Recycled rows
        // can present identical labels in different slots or controls.
        // Let MewUI share its immutable, short labels through the existing
        // bounded content cache. Leave editor, inline and transient lifetimes alone.
        var block = module.GetType("Aprillz.MewUI.Controls.TextBlockBase");
        var slot = block.NestedTypes.Single(t => t.Name == "LayoutSlot" && t.IsNestedPrivate);
        // The layout cache is a sibling in this assembly. Keep the slot
        // internal so its type test needs neither reflection nor a public API.
        slot.IsNestedAssembly = true;
        var snapshot = module.GetType("Aprillz.MewUI.Text.TextLayoutRequestSnapshot");
        var method = module.GetType("Aprillz.MewUI.Text.ManagedTextLayoutCache").Methods.Single(m =>
            m.Name == "GetOrCreate" && m.Parameters.Count == 3 && m.Parameters[0].ParameterType == snapshot);
        var code = method.Body.Instructions;
        var policy = method.Parameters[1].ParameterType.Resolve();
        var owner = (int)policy.Fields.Single(f => f.Name == "Owner").Constant;
        var content = code.Single(i => i.Operand is MethodReference { Name: "get_Inlines" }).Previous;
        if (content.OpCode != OpCodes.Ldarg_1 || !code.Any(i =>
                i.Operand == content && i.OpCode == OpCodes.Bne_Un && i.Previous.OpCode == OpCodes.Ldc_I4_1) ||
            owner != 1)
            throw new InvalidOperationException("Review the MewUI content cache entry point.");

        var il = method.Body.GetILProcessor();
        var original = code[0];
        var label = il.Create(OpCodes.Ldarg_1);
        void Add(Instruction op) => il.InsertBefore(original, op);
        void Read(string property) => Add(il.Create(OpCodes.Callvirt, snapshot.Properties.Single(p => p.Name == property).GetMethod));

        Add(il.Create(OpCodes.Ldarg_2));
        Add(il.Create(OpCodes.Ldc_I4_1));
        Add(il.Create(OpCodes.Bne_Un_S, original));
        Add(il.Create(OpCodes.Ldarg_3));
        Add(il.Create(OpCodes.Isinst, block));
        Add(il.Create(OpCodes.Brtrue_S, label));
        Add(il.Create(OpCodes.Ldarg_3));
        Add(il.Create(OpCodes.Isinst, slot));
        Add(il.Create(OpCodes.Brfalse_S, original));
        Add(label);
        Read("Transient");
        Add(il.Create(OpCodes.Brtrue_S, original));
        Add(il.Create(OpCodes.Ldarg_1));
        // Pookie's emoji transformation can add inlines to plain labels.
        // Check the final snapshot after the transformation has run.
        Read("Inlines");
        Add(il.Create(OpCodes.Ldlen));
        Add(il.Create(OpCodes.Brtrue_S, original));
        Add(il.Create(OpCodes.Ldarg_1));
        Read("Text");
        Add(il.Create(OpCodes.Callvirt, module.GetMemberReferences().OfType<MethodReference>()
            .First(m => m.Name == "get_Length" && m.DeclaringType.MetadataType == MetadataType.String)));
        Add(il.Create(OpCodes.Ldc_I4, 256));
        Add(il.Create(OpCodes.Ble, content));
    }
}
