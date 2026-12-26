using Mono.Cecil;
using Mono.Cecil.Cil;

// Patch our build's private copy, never the NuGet cache. Keep the workaround
// pinned to the inspected implementation and fail if its contract changes.
// The X11 offscreen text cleanup is fixed upstream and is no longer patched.
if (args.Length != 3) throw new ArgumentException("Expected input, output and reference-list paths.");
var input = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
using var resolver = new DefaultAssemblyResolver();
foreach (var directory in File.ReadAllLines(args[2]).Select(Path.GetDirectoryName).Append(Path.GetDirectoryName(typeof(object).Assembly.Location)).OfType<string>().Distinct())
    resolver.AddSearchDirectory(directory);
using var assembly = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { AssemblyResolver = resolver });
var information = assembly.CustomAttributes.Single(a => a.AttributeType.FullName == "System.Reflection.AssemblyInformationalVersionAttribute").ConstructorArguments[0].Value as string;
if (assembly.Name.Name == "Aprillz.MewVG.Metal")
    MetalStoragePatch.Apply(assembly, information);
else if (assembly.Name.Version != new Version(0,23,0,0) || information?.Contains("8dca070e732989d33e18a095d7b8e7e1070a0619", StringComparison.Ordinal) != true)
    throw new InvalidOperationException("Review Pookie's MewUI extensions for this dependency version.");
if (assembly.Name.Name == "Aprillz.MewUI.Platform.X11")
{
    X11FramePacingPatch.Apply(assembly.MainModule);
    X11ScrollAxisPatch.Apply(assembly.MainModule);
}
else if (assembly.Name.Name == "Aprillz.MewUI.Backend.MewVG.X11")
    SeparateFilteredGlyphs(assembly.MainModule);
else if (assembly.Name.Name == "Aprillz.MewUI.Platform.Win32")
    ScheduleWindowsFrames(assembly.MainModule);
else if (assembly.Name.Name == "Aprillz.MewUI.Backend.Direct2D")
{
    ReleaseLostWindowTargets(assembly.MainModule);
    AddPreferredAdapter(assembly.MainModule);
    AllowRetainedShaderInputs(assembly.MainModule);
    ReuseClipLayers(assembly.MainModule);
    RegisterExplicitFontFiles(assembly.MainModule);
    PreserveNestedTextMode(assembly.MainModule);
    TextMeasurementPatch.Apply(assembly.MainModule);
}
else if (assembly.Name.Name == "Aprillz.MewUI")
{
    var module = assembly.MainModule;
    // Secondary surfaces have their own viewport. Culling there must not mark
    // a live window node offscreen or discard its cached resources.
    var visual = module.Types.Single(t => t.FullName == "Aprillz.MewUI.Controls.UIElement");
    // Let the moving player panel use the same per-draw fade as MewUI's
    // TransitionContentControl, without an offscreen surface per video frame.
    var transitionSlot = module.GetType("Aprillz.MewUI.Controls.TransitionContentControl")
        .NestedTypes.Single(t => t.Name == "TransitionSlot");
    foreach (var type in new[] { visual, transitionSlot })
        type.Methods.Single(m => m.Name == "get_ChildAlpha" && m.IsAssembly && m.IsVirtual).IsFamilyOrAssembly = true;
    // A zero-alpha child is omitted from its parent's retained plan. State-only
    // invalidation stops at that culled child and cannot bring it back. Opacity
    // changes must also invalidate composition, without forcing a layout pass.
    var changed = visual.Methods.Single(method => method.Name == "OnMewPropertyChanged");
    var opacityBranch = changed.Body.Instructions.ToList().FindIndex(instruction =>
        instruction.Operand is FieldReference { Name: "OpacityProperty" });
    if (opacityBranch < 0) throw new InvalidOperationException("Unexpected opacity property IL.");
    var opacityDirty = changed.Body.Instructions.Skip(opacityBranch).First(instruction =>
        instruction.Operand is MethodReference { Name: "RaiseRenderDirty" });
    var dirtyKind = module.GetType("Aprillz.MewUI.Rendering.Retained.RenderDirtyKind");
    if (opacityDirty.Previous.OpCode != OpCodes.Ldc_I4_4 ||
        Convert.ToInt32(dirtyKind.Fields.Single(field => field.Name == "State").Constant) != 4 ||
        Convert.ToInt32(dirtyKind.Fields.Single(field => field.Name == "Composition").Constant) != 2)
        throw new InvalidOperationException("Review retained opacity invalidation IL.");
    opacityDirty.Previous.OpCode = OpCodes.Ldc_I4_6;
    var captureDepth = new FieldDefinition("PookieCaptureDepth", FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Int32);
    captureDepth.CustomAttributes.Add(new CustomAttribute(module.ImportReference(typeof(ThreadStaticAttribute).GetConstructor(Type.EmptyTypes)!)));
    visual.Fields.Add(captureDepth);
    var render = visual.Methods.Single(m => m.Name == "Render");
    AddPopupCompositorHooks(module, visual);
    BorrowTextRuns(module, visual);
    SharedLabelPatch.Apply(module);
    AllowViewportWidth(module);
    AllowRowEstimates(module);
    GridIterationPatch.Apply(module);
    BoundOpacityLayers(module, visual);
    CaptureClipPatch.Apply(module, visual);
    StabilizeRelativeOrigins(module, visual);
    AddWindowFrameHooks(module);
    AddFrameSurfaceHeadroom(module);
    KeepRepaintShortcut(module);
    foreach (var call in render.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name is "MarkSubtreeCulled" or "MarkCulledWhileCaching" or "MarkRendered").ToArray())
    {
        var entry = call.Previous;
        if (entry.OpCode != OpCodes.Ldarg_0) throw new InvalidOperationException("Unexpected viewport notification IL.");
        var check = Instruction.Create(OpCodes.Ldsfld, captureDepth);
        foreach (var instruction in render.Body.Instructions)
            if (ReferenceEquals(instruction.Operand, entry)) instruction.Operand = check;
        var il = render.Body.GetILProcessor();
        il.InsertBefore(entry, check);
        il.InsertBefore(entry, Instruction.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(entry, Instruction.Create(OpCodes.Bgt, call.Next));
    }
    // RenderCullViewport is already in surface coordinates in this revision.
    // Transforming it again misplaces opacity surfaces during cropped captures.
    var opacity = visual.Methods.Single(m => m.Name == "BeginOpacityGroup");
    var transformReach = opacity.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "TransformRect");
    if (transformReach.Previous.Operand is not MethodReference { Name: "GetTransform" } || transformReach.Previous.Previous.OpCode != OpCodes.Ldarg_1)
        throw new InvalidOperationException("Unexpected opacity viewport IL.");
    foreach (var instruction in new[] { transformReach.Previous.Previous, transformReach.Previous, transformReach })
    { instruction.OpCode = OpCodes.Nop; instruction.Operand = null; }
    var request = module.Types.Single(t => t.FullName == "Aprillz.MewUI.Text.TextLayoutRequest");
    const string hookName = "PookieTextLayoutTransform";
    if (request.Fields.Any(f => f.Name == hookName)) throw new InvalidOperationException("Text transform is already installed.");
    var delegateType = new GenericInstanceType(module.ImportReference(typeof(Func<,>)));
    delegateType.GenericArguments.Add(request); delegateType.GenericArguments.Add(request);
    var hook = new FieldDefinition(hookName, FieldAttributes.Public | FieldAttributes.Static, delegateType);
    request.Fields.Add(hook);
    var invoke = module.ImportReference(typeof(Func<,>).GetMethod("Invoke")!);
    invoke.DeclaringType = delegateType;
    var engine = module.Types.Single(t => t.FullName == "Aprillz.MewUI.Text.ManagedTextEngine");
    foreach (var name in new[] { "CreateLayout", "GetOrCreateLayout" })
    {
        var method = engine.Methods.Single(m => m.Name == name && m.Parameters[0].ParameterType.FullName == request.FullName);
        var il = method.Body.GetILProcessor(); var first = method.Body.Instructions[0];
        var instructions = new List<Instruction> {
            Instruction.Create(OpCodes.Ldsfld, hook), Instruction.Create(OpCodes.Brfalse, first),
            Instruction.Create(OpCodes.Ldsfld, hook), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Callvirt, invoke), Instruction.Create(OpCodes.Starg, method.Parameters[0]) };
        if (name == "GetOrCreateLayout")
        {
            // Framework measurement helpers use Content caching without an owner.
            // MewUI forbids inline objects in that cache. Keep owner-backed labels
            // cached as usual; use an uncached layout for the ownerless helper.
            var run = module.Types.Single(t => t.FullName == "Aprillz.MewUI.Text.InlineRun");
            var collection = new GenericInstanceType(module.ImportReference(typeof(IReadOnlyCollection<>)));
            collection.GenericArguments.Add(run);
            var count = module.ImportReference(typeof(IReadOnlyCollection<>).GetProperty("Count")!.GetMethod!);
            count.DeclaringType = collection;
            var getter = request.Properties.Single(p => p.Name == "Inlines").GetMethod;
            instructions.AddRange([
                Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Brtrue, first),
                Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Callvirt, getter),
                Instruction.Create(OpCodes.Callvirt, count), Instruction.Create(OpCodes.Brfalse, first),
                Instruction.Create(OpCodes.Ldc_I4_2), Instruction.Create(OpCodes.Starg, method.Parameters[1]) ]);
        }
        foreach (var instruction in instructions) il.InsertBefore(first, instruction);
        method.Body.MaxStackSize = Math.Max(2, method.Body.MaxStackSize);
    }
}
else if (assembly.Name.Name != "Aprillz.MewVG.Metal") throw new InvalidOperationException("Unsupported Pookie patch target.");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var temporary = output + "." + Environment.ProcessId + ".tmp";
assembly.Write(temporary);
// Avoid making every incremental build recopy the dependency.
if (File.Exists(output) && File.ReadAllBytes(output).AsSpan().SequenceEqual(File.ReadAllBytes(temporary))) File.Delete(temporary);
else File.Move(temporary, output, overwrite: true);
Console.WriteLine($"Applied Pookie extension to {assembly.Name.Name}.");

static void SeparateFilteredGlyphs(ModuleDefinition module)
{
    // AddPlaced extends a filtered quad by one texel. With a single shared
    // gutter, linear filtering can reach the next glyph's ink. Give each
    // glyph its own clear texel, keeping the existing one-texel outer border.
    var atlas = module.GetType("Aprillz.MewUI.Rendering.MewVG.MewVGGlyphAtlas");
    var plot = atlas.NestedTypes.Single(t => t.Name == "Plot");
    var code = plot.Methods.Single(m => m.Name == "TryAllocate").Body.Instructions;
    var advance = code.Single(i => i.Operand is MethodReference { Name: "set_NextX", DeclaringType.Name: "Shelf" });
    var first = code.Single(i => i.Operand is MethodReference { Name: ".ctor", DeclaringType.Name: "Shelf" });
    var down = code.Single(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference { Name: "_nextShelfY" });
    foreach (var add in new[] { advance.Previous, first.Previous, down.Previous.Previous })
    {
        if (add.OpCode != OpCodes.Add || add.Previous.OpCode != OpCodes.Ldc_I4_1)
            throw new InvalidOperationException("Review MewVG glyph atlas spacing.");
        add.Previous.OpCode = OpCodes.Ldc_I4_2;
    }
}

static void ScheduleWindowsFrames(ModuleDefinition module)
{
    var host = module.GetType("Aprillz.MewUI.Platform.Win32.Win32PlatformHost");
    var pump = host.Methods.Single(m => m.Name == "PumpLoop");
    var budget = pump.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "WaitForFrameBudget" });
    var divide = pump.Body.Instructions.Single(i => i.OpCode == OpCodes.Div);
    if (divide.Next.Operand is not VariableDefinition ticks || divide.Previous.Previous.Operand is not VariableDefinition fps ||
        ticks.VariableType.Name != "Int64" || fps.VariableType.Name != "Int32" ||
        budget.Previous.Previous.Previous.Previous.OpCode != OpCodes.Ldloc_3 ||
        pump.Body.Variables[3].VariableType.Name != "Int64")
        throw new InvalidOperationException("Review Win32 pump frame deadline.");
    var signature = (GenericInstanceType)module.ImportReference(typeof(Func<long, int, long>));
    signature.ElementType.Scope = module.TypeSystem.CoreLibrary;
    var schedule = new FieldDefinition("PookieSchedule", FieldAttributes.Public | FieldAttributes.Static, signature);
    host.Fields.Add(schedule);
    var invoke = module.ImportReference(typeof(Func<long, int, long>).GetMethod("Invoke")!);
    invoke.DeclaringType = signature;
    var resume = divide.Next.Next;
    var il = pump.Body.GetILProcessor();
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Ldsfld, schedule), il.Create(OpCodes.Brfalse_S, resume),
        il.Create(OpCodes.Ldsfld, schedule), il.Create(OpCodes.Ldloc_3), il.Create(OpCodes.Ldloc_S, fps),
        il.Create(OpCodes.Callvirt, invoke), il.Create(OpCodes.Stloc_S, ticks)
    }) il.InsertBefore(resume, instruction);
}

static void AllowRowEstimates(ModuleDefinition module)
{
    // A tall first row should not cause dozens of music players to be
    // created before its height is known. Keep MewUI's normal overscan,
    // viewport preference and measured heights. Apply only at creation.
    var items = module.GetType("Aprillz.MewUI.Controls.ItemsControl");
    var variable = module.GetType("Aprillz.MewUI.Controls.VariableHeightItemsPresenter");
    var hint = new FieldDefinition("PookieEstimatedRowHeight", FieldAttributes.Public, module.TypeSystem.Double);
    var initial = new FieldDefinition("_pookieInitialEstimate", FieldAttributes.Assembly, module.TypeSystem.Double);
    items.Fields.Add(hint);
    variable.Fields.Add(initial);

    var init = items.Methods.Single(m => m.Name == "InitializePresenter");
    var il = init.Body.GetILProcessor();
    var start = init.Body.Instructions.First();
    var target = new VariableDefinition(variable);
    init.Body.Variables.Add(target);
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Ldarg_1), il.Create(OpCodes.Isinst, variable), il.Create(OpCodes.Stloc, target),
        il.Create(OpCodes.Ldloc, target), il.Create(OpCodes.Brfalse_S, start),
        il.Create(OpCodes.Ldloc, target), il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, hint),
        il.Create(OpCodes.Stfld, initial)
    }) il.InsertBefore(start, instruction);

    var estimate = variable.Methods.Single(m => m.Name == "GetRunningEstimateOrDefault");
    var fallback = estimate.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "get_EstimatedItemHeight" });
    if (fallback.Previous.OpCode != OpCodes.Ldarg_0 || fallback.Next.OpCode != OpCodes.Br_S)
        throw new InvalidOperationException("Review the initial variable height estimate.");
    il = estimate.Body.GetILProcessor();
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Dup), il.Create(OpCodes.Ldfld, initial), il.Create(OpCodes.Ldc_R8, 0d),
        il.Create(OpCodes.Ble_Un_S, fallback), il.Create(OpCodes.Ldfld, initial), il.Create(OpCodes.Br_S, fallback.Next)
    }) il.InsertBefore(fallback, instruction);
}

static void AllowViewportWidth(ModuleDefinition module)
{
    // Fixed-height presenters measure every item label to obtain a natural
    // horizontal extent. Pookie's vertical, templated lists use a finite
    // viewport for the row width and never scroll horizontally.
    var items = module.GetType("Aprillz.MewUI.Controls.ItemsControl");
    var measure = items.Methods.Single(m => m.Name == "MeasureItems");
    var fills = measure.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "get_FillsAvailableWidth" });
    if (fills.Previous.Operand is not FieldDefinition { Name: "_presenter" } ||
        fills.Next.OpCode != OpCodes.Br_S || fills.Next.Next.OpCode != OpCodes.Ldc_I4_0)
        throw new InvalidOperationException("Review ItemsControl's finite width branch.");
    var viewport = new FieldDefinition("PookieUseViewportWidth", FieldAttributes.Public, module.TypeSystem.Boolean);
    items.Fields.Add(viewport);
    var il = measure.Body.GetILProcessor();
    var next = fills.Next;
    il.InsertBefore(next, il.Create(OpCodes.Ldarg_0));
    il.InsertBefore(next, il.Create(OpCodes.Ldfld, viewport));
    il.InsertBefore(next, il.Create(OpCodes.Or));
}

static void StabilizeRelativeOrigins(ModuleDefinition module, TypeDefinition visual)
{
    // At 125% DPI (y + dy) - (parentY + dy) can differ from y - parentY
    // by a few ULPs. Point.Equals is exact. Only normalize the two relative
    // offsets used as invalidation keys, never the arranged/painted bounds.
    var capture = module.GetType("Aprillz.MewUI.Rendering.Retained.SceneCapture");
    var round = module.ImportReference(typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!);
    foreach (var key in new[] { visual.Methods.Single(m => m.Name == "StoreOriginInParent"),
        capture.Methods.Single(m => m.Name == "Relative") })
    {
        var offsets = key.Body.Instructions.Where(i => i.OpCode == OpCodes.Sub).ToArray();
        if (offsets.Length != 2 || offsets.Any(i => i.Previous.Operand is not MethodReference { Name: "get_Y" or "get_X" }))
            throw new InvalidOperationException("Review layout origin comparison.");
        var il = key.Body.GetILProcessor();
        foreach (var sub in offsets)
        {
            var precision = il.Create(OpCodes.Ldc_I4_8);
            il.InsertAfter(sub, precision);
            il.InsertAfter(precision, il.Create(OpCodes.Call, round));
        }
    }
    // The same rounding error at the bottom of a scrolled rectangle
    // turns a 240-pixel cache into a 241-pixel cache on alternate frames.
    // Quantize only the physical coordinates before sizing and blitting.
    foreach (var name in new[] { "EnsureCache", "RenderCached" })
    {
        var method = visual.Methods.Single(m => m.Name == name);
        var snap = method.Body.Instructions.Where(i =>
            i.Operand is MethodReference { Name: "Floor" or "Ceiling", DeclaringType.FullName: "System.Math" }).ToArray();
        if (snap.Length != (name == "EnsureCache" ? 4 : 2) || snap.Any(i => i.Previous.OpCode != OpCodes.Mul))
            throw new InvalidOperationException("Review bitmap cache pixel snapping.");
        var il = method.Body.GetILProcessor();
        foreach (var call in snap)
        {
            il.InsertBefore(call, il.Create(OpCodes.Ldc_I4_8));
            il.InsertBefore(call, il.Create(OpCodes.Call, round));
        }
    }
}

static void PreserveNestedTextMode(ModuleDefinition module)
{
    // A cached artwork or glass pass borrows its parent's device context.
    // Switching to an alpha bitmap selects grayscale. Restore the actual
    // parent mode, including any enclosing opacity layer, with the target.
    var type = module.GetType("Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsContext");
    var target = type.Fields.Single(f => f.Name == "_renderTarget");
    var native = module.GetType("Aprillz.MewUI.Native.Direct2D.D2D1VTable");
    var get = native.Methods.Single(m => m.Name == "GetTextAntialiasMode");
    var set = native.Methods.Single(m => m.Name == "SetTextAntialiasMode");
    var saved = new FieldDefinition("_pookiePreviousTextMode", FieldAttributes.Private, get.ReturnType);
    type.Fields.Add(saved);
    var begin = type.Methods.Single(m => m.Name == "BeginGpuPixelSurfaceFrame");
    var end = type.Methods.Single(m => m.Name == "OnEndFrame");
    var before = begin.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "GetTarget" });
    var after = end.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "SetTarget" });
    if (before.Previous.Operand is not FieldReference { Name: "_previousDeviceTarget" } ||
        after.Previous.Operand is not FieldReference { Name: "_previousDeviceTarget" })
        throw new InvalidOperationException("Review nested Direct2D state restoration.");
    var il = begin.Body.GetILProcessor();
    var next = before.Next;
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, target),
        il.Create(OpCodes.Call, get), il.Create(OpCodes.Stfld, saved)
    }) il.InsertBefore(next, instruction);

    il = end.Body.GetILProcessor();
    next = after.Next;
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, target),
        il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, saved), il.Create(OpCodes.Call, set)
    }) il.InsertBefore(next, instruction);
}

static void RegisterExplicitFontFiles(ModuleDefinition module)
{
    // Pookie registers the bundled faces explicitly. DirectWrite already
    // loops over every registered file. Re-enumerating the temp directory
    // on every DPI/size miss stalls the UI and can find unrelated files.
    // Keep family discovery for fonts requested by a file path.
    var factory = module.GetType("Aprillz.MewUI.Rendering.DirectWrite.DirectWriteFontFactory");
    var resolve = factory.Methods.Single(m => m.Name == "ResolveWithCollection");
    var registered = resolve.Body.Instructions.Single(i =>
        i.Operand is MethodReference { Name: "EnsurePrivateFontFamily" } &&
        i.Previous.OpCode == OpCodes.Ldelem_Ref && i.Next.OpCode == OpCodes.Pop);
    registered.Operand = module.GetType("Aprillz.MewUI.Native.Win32Fonts").Methods
        .Single(m => m.Name == "EnsurePrivateFont" && m.Parameters.Count == 1);
}

static void ReuseClipLayers(ModuleDefinition module)
{
    // ID2D1DeviceContext::PushLayer accepts a null layer and pools the
    // resources with the device's effects. The legacy render-target overload
    // still requires an explicit layer. Keep its failure path intact.
    var type = module.GetType("Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsContext");
    var device = type.Fields.Single(f => f.Name == "_deviceContext");
    foreach (var name in new[] { "SetClipRoundedRectCore", "SetClipPathCore" })
    {
        var method = type.Methods.Single(m => m.Name == name);
        var call = method.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "CreateLayer" });
        var target = call.Previous.Previous;
        var test = call.Next.Next.Next.Next;
        if (!method.Body.InitLocals || call.Previous.Operand is not VariableDefinition ||
            target.Operand is not FieldReference { Name: "_renderTarget" } ||
            target.Previous.OpCode != OpCodes.Ldarg_0 || test.OpCode != OpCodes.Brtrue_S ||
            test.Operand is not Instruction success || success.Previous.OpCode != OpCodes.Ret)
            throw new InvalidOperationException("Review Direct2D clip layer allocation.");
        var il = method.Body.GetILProcessor();
        il.InsertBefore(target, il.Create(OpCodes.Ldfld, device));
        il.InsertBefore(target, il.Create(OpCodes.Brtrue_S, success));
        il.InsertBefore(target, il.Create(OpCodes.Ldarg_0));
    }
}

static void ReleaseLostWindowTargets(ModuleDefinition module)
{
    // In 0.23.0 device loss releases only RenderTarget before clearing the dictionary.
    // Reuse the normal eviction path so the HWND's previous swap chain is released too.
    var factory = module.GetType("Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsFactory");
    var target = factory.NestedTypes.Single(type => type.Name == "CachedWindowTarget");
    var dispose = target.Methods.Single(method => method.Name == "DisposeNativeHandles" && !method.HasParameters);
    var invalidate = factory.Methods.Single(method => method.Name == "InvalidateAllFactoryRenderTargetsForDeviceLost");
    var read = invalidate.Body.Instructions.Single(instruction =>
        instruction.OpCode == OpCodes.Ldfld && instruction.Operand is FieldReference { Name: "RenderTarget" } field &&
        field.DeclaringType.FullName == target.FullName);
    var release = read.Next;
    if (release.OpCode != OpCodes.Call || release.Operand is not MethodReference { Name: "Release", DeclaringType.Name: "ComHelpers" } ||
        release.Next.OpCode != OpCodes.Pop || dispose.ReturnType.MetadataType != MetadataType.Void)
        throw new InvalidOperationException("Review Direct2D lost window target cleanup.");
    read.OpCode = OpCodes.Callvirt;
    read.Operand = dispose;
    var il = invalidate.Body.GetILProcessor();
    il.Remove(release.Next);
    il.Remove(release);
}

// A context that also implements IImageFilterExecutor can supply an input
// retained from the previous pass. All other shader calls keep this backend's
// executor, including fallback and scratch-surface ownership.
static void AllowRetainedShaderInputs(ModuleDefinition module)
{
    var type = module.GetType("Aprillz.MewUI.Rendering.Direct2D.Direct2DImageFilterExecutor");
    var shader = type.Methods.Single(method => method.Name == "TryGpuShader");
    var call = shader.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "ExecuteInputs" });
    var context = call.Previous;
    var backend = context.Previous;
    var executor = ((MethodReference)call.Operand).Parameters[0].ParameterType;
    if (context.OpCode != OpCodes.Ldarg_2 || backend.OpCode != OpCodes.Ldarg_0 ||
        executor.Name != "IImageFilterExecutor")
        throw new InvalidOperationException("Review Direct2D shader input execution.");
    var il = shader.Body.GetILProcessor();
    il.InsertBefore(backend, Instruction.Create(OpCodes.Ldarg_2));
    il.InsertBefore(backend, Instruction.Create(OpCodes.Isinst, executor));
    il.InsertBefore(backend, Instruction.Create(OpCodes.Dup));
    il.InsertBefore(backend, Instruction.Create(OpCodes.Brtrue, context));
    il.InsertBefore(backend, Instruction.Create(OpCodes.Pop));
}

// Only the hardware attempt gets an optional DXGI adapter. Keep the factory's
// original flags, device lifecycle, default hardware retry and WARP fallback.
static void AddPreferredAdapter(ModuleDefinition module)
{
    var factory = module.GetType("Aprillz.MewUI.Rendering.Direct2D.Direct2DGraphicsFactory");
    var create = factory.Methods.Single(m => m.Name == "TryCreateInternalD3D11Device");
    var calls = create.Body.Instructions.Where(i => i.OpCode == OpCodes.Call &&
        i.Operand is MethodReference { Name: "D3D11CreateDevice" }).ToArray();
    if (calls.Length != 2 || calls[0].Operand is not MethodReference native || native.Parameters.Count != 10)
        throw new InvalidOperationException("Review Direct2D device creation.");
    var field = new FieldDefinition("PookiePreferredAdapter", FieldAttributes.Public | FieldAttributes.Static,
        module.TypeSystem.IntPtr);
    factory.Fields.Add(field);
    var wrapper = new MethodDefinition("CreatePreferredDevice", MethodAttributes.Private | MethodAttributes.Static,
        native.ReturnType);
    foreach (var parameter in native.Parameters) wrapper.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
    factory.Methods.Add(wrapper);
    var il = wrapper.Body.GetILProcessor();
    var fallback = Instruction.Create(OpCodes.Ldarg_0);
    var done = Instruction.Create(OpCodes.Ret);
    il.Emit(OpCodes.Ldsfld, field);
    il.Emit(OpCodes.Brfalse, fallback);
    il.Emit(OpCodes.Ldsfld, field);
    il.Emit(OpCodes.Ldc_I4_0); // D3D_DRIVER_TYPE_UNKNOWN for an explicit adapter
    foreach (var parameter in wrapper.Parameters.Skip(2)) il.Emit(OpCodes.Ldarg, parameter);
    il.Emit(OpCodes.Call, native);
    il.Emit(OpCodes.Dup);
    il.Emit(OpCodes.Ldc_I4_0);
    il.Emit(OpCodes.Bge, done);
    il.Emit(OpCodes.Pop);
    il.Append(fallback);
    foreach (var parameter in wrapper.Parameters.Skip(1)) il.Emit(OpCodes.Ldarg, parameter);
    il.Emit(OpCodes.Call, native);
    il.Append(done);
    calls[0].Operand = wrapper;

    // The Win32 pump already paces active animations to the monitor. Let the
    // compositor display the latest completed frame without a second vblank
    // wait on the UI thread, keeping the normal idle and dirty-frame scheduling.
    var present = factory.Methods.Single(m => m.Name == "PresentCachedWindowTarget");
    var swap = present.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
        i.Operand is MethodReference { Name: "Present", DeclaringType.Name: "Dxgi" });
    if (swap.Previous.OpCode != OpCodes.Ldc_I4_0)
        throw new InvalidOperationException("Review DXGI Present flags.");
    var immediate = new FieldDefinition("PookieCompositorPacing", FieldAttributes.Public | FieldAttributes.Static,
        module.TypeSystem.Boolean);
    factory.Fields.Add(immediate);
    il = present.Body.GetILProcessor();
    var flags = swap.Previous;
    il.InsertBefore(flags, Instruction.Create(OpCodes.Ldsfld, immediate));
    il.InsertBefore(flags, Instruction.Create(OpCodes.Brfalse, flags));
    il.InsertBefore(flags, Instruction.Create(OpCodes.Pop));
    il.InsertBefore(flags, Instruction.Create(OpCodes.Ldc_I4_0));
    // Pace only an actual window swap. This runs before the factory lock,
    // after drawing and the retained-frame blit have both been submitted.
    var action = (GenericInstanceType)module.ImportReference(typeof(Action<nint>));
    action.ElementType.Scope = module.TypeSystem.CoreLibrary;
    var submit = new FieldDefinition("PookieBeforePresent", FieldAttributes.Public | FieldAttributes.Static, action);
    factory.Fields.Add(submit);
    var invoke = module.ImportReference(typeof(Action<nint>).GetMethod("Invoke")!);
    invoke.DeclaringType = action;
    var start = present.Body.Instructions[0];
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Ldsfld, submit), il.Create(OpCodes.Brfalse_S, start),
        il.Create(OpCodes.Ldsfld, submit), il.Create(OpCodes.Ldarg_1), il.Create(OpCodes.Callvirt, invoke)
    }) il.InsertBefore(start, instruction);
}

// Pookie exposes repaint highlighting as a remappable command even in AOT.
// Retain only the outline/tint renderer, without the reflection-based DevTools.
static void KeepRepaintShortcut(ModuleDefinition module)
{
    var window = module.GetType("Aprillz.MewUI.Window");
    foreach (var name in new[] { "get_DirtyRegionOverlayEnabled", "TryRenderFrameWithOverlay" })
    {
        var method = window.Methods.Single(m => m.Name == name);
        var gate = method.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
            i.Operand is MethodReference { Name: "get_IsSupported", DeclaringType.Name: "DevToolsGate" });
        gate.OpCode = OpCodes.Ldc_I4_1;
        gate.Operand = null;
    }
}

static void BorrowTextRuns(ModuleDefinition module, TypeDefinition visual)
{
    // A one-shot page cache normally realizes every DirectWrite layout a
    // second time. After a non-transient local miss, try the window's cache
    // with the exact same key. Return a hit for this synchronous draw only.
    // The window remains the sole owner. Never copy or dispose its lease.
    var text = module.GetType("Aprillz.MewUI.Text.ManagedTextRenderContext");
    var get = text.Methods.Single(m => m.Name == "GetOrCreateRun");
    var context = text.Fields.Single(f => f.Name == "_context");
    var runs = text.Fields.Single(f => f.Name == "_runs");
    var lookup = get.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "TryGetValue" });
    if (lookup.Next.OpCode != OpCodes.Brfalse_S || lookup.Next.Operand is not Instruction miss ||
        lookup.Previous.Operand is not VariableDefinition { Index: 1 } cached ||
        lookup.Previous.Previous.OpCode != OpCodes.Ldloc_0 || lookup.Next.Next.OpCode != OpCodes.Ldloc_1 ||
        lookup.Next.Next.Next.OpCode != OpCodes.Ret || lookup.Next.Next.Next.Next != miss)
        throw new InvalidOperationException("Review text realization lifetime.");
    var signature = new GenericInstanceType(module.ImportReference(typeof(Func<,>)));
    signature.GenericArguments.Add(context.FieldType);
    signature.GenericArguments.Add(module.GetType("Aprillz.MewUI.Text.ITextRenderContext"));
    var source = new FieldDefinition("PookieTextSource", FieldAttributes.Public | FieldAttributes.Static, signature);
    visual.Fields.Add(source);
    var invoke = module.ImportReference(typeof(Func<,>).GetMethod("Invoke")!);
    invoke.DeclaringType = signature;
    var peer = new VariableDefinition(text);
    get.Body.Variables.Add(peer);
    var il = get.Body.GetILProcessor();
    var start = il.Create(OpCodes.Ldsfld, source);
    lookup.Next.Operand = start;
    foreach (var instruction in new[]
    {
        start, il.Create(OpCodes.Brfalse_S, miss),
        il.Create(OpCodes.Ldsfld, source), il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, context),
        il.Create(OpCodes.Callvirt, invoke), il.Create(OpCodes.Isinst, text), il.Create(OpCodes.Stloc_S, peer),
        il.Create(OpCodes.Ldloc_S, peer), il.Create(OpCodes.Brfalse_S, miss),
        il.Create(OpCodes.Ldloc_S, peer), il.Create(OpCodes.Ldfld, runs),
        il.Create(OpCodes.Ldloc_0), il.Create(OpCodes.Ldloca_S, cached),
        il.Create(OpCodes.Callvirt, (MethodReference)lookup.Operand), il.Create(OpCodes.Brfalse_S, miss),
        il.Create(OpCodes.Ldloc_1), il.Create(OpCodes.Ret)
    }) il.InsertBefore(miss, instruction);
}

static void BoundOpacityLayers(ModuleDefinition module, TypeDefinition visual)
{
    // OpacityGroup already computes the complete ink extent for software
    // compositing. Forward it to the native group path as well. Never apply
    // this to the fallback for an empty extent or a readable offscreen pass.
    var group = module.GetType("Aprillz.MewUI.Rendering.OpacityGroup");
    var begin = group.Methods.Single(m => m.Name == "Begin");
    var end = group.Methods.Single(m => m.Name == "End");
    var open = begin.Body.Instructions.First(i => i.Operand is MethodReference { Name: "BeginOpacity" });
    var close = end.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "EndOpacity" });
    var graphics = begin.Parameters[0].ParameterType.Resolve();
    if (begin.Body.Variables[0].VariableType != group || begin.Parameters[3].ParameterType.Name != "Rect" ||
        open.Next.OpCode != OpCodes.Ldloc_0 || close.Next.OpCode != OpCodes.Ret ||
        close.Previous.Operand is not FieldDefinition { Name: "_outer" } outer)
        throw new InvalidOperationException("Review native group opacity.");
    var signature = new GenericInstanceType(module.ImportReference(typeof(Func<,,>)));
    signature.GenericArguments.Add(graphics);
    signature.GenericArguments.Add(begin.Parameters[3].ParameterType);
    signature.GenericArguments.Add(module.TypeSystem.Boolean);
    var clip = new FieldDefinition("PookieClipOpacity", FieldAttributes.Public | FieldAttributes.Static, signature);
    visual.Fields.Add(clip);
    var invoke = module.ImportReference(typeof(Func<,,>).GetMethod("Invoke")!);
    invoke.DeclaringType = signature;
    var clipped = new FieldDefinition("_pookieClipped", FieldAttributes.Private, module.TypeSystem.Boolean);
    group.Fields.Add(clipped);
    var il = begin.Body.GetILProcessor();
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Ldsfld, clip), il.Create(OpCodes.Brfalse_S, open),
        il.Create(OpCodes.Ldloca_S, begin.Body.Variables[0]),
        il.Create(OpCodes.Ldsfld, clip), il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldarg_3),
        il.Create(OpCodes.Callvirt, invoke), il.Create(OpCodes.Stfld, clipped)
    }) il.InsertBefore(open, instruction);

    il = end.Body.GetILProcessor();
    var done = close.Next;
    foreach (var instruction in new[]
    {
        il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, clipped), il.Create(OpCodes.Brfalse_S, done),
        il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, outer),
        il.Create(OpCodes.Callvirt, graphics.Methods.Single(m => m.Name == "Restore"))
    }) il.InsertBefore(done, instruction);
}

static void AddPopupCompositorHooks(ModuleDefinition module, TypeDefinition visual)
{
    // Run the backdrop at the layer's place in the finished scene. The popup
    // layer samples the parent, and the card paints inside its opacity group.
    var renderer = module.GetType("Aprillz.MewUI.Rendering.Retained.FrameRenderer");
    var replay = renderer.Methods.Single(method => method.Name == "ReplayEntries");
    var element = replay.Parameters[1].ParameterType.Resolve().Properties.Single(property => property.Name == "Element").GetMethod;
    var graphics = replay.Parameters[2].ParameterType;
    var drawType = new GenericInstanceType(module.ImportReference(typeof(Action<,>)));
    drawType.GenericArguments.Add(visual);
    drawType.GenericArguments.Add(graphics);
    var draw = new FieldDefinition("PookieBeforeReplay", FieldAttributes.Public | FieldAttributes.Static, drawType);
    visual.Fields.Add(draw);
    var drawInvoke = module.ImportReference(typeof(Action<,>).GetMethod("Invoke")!);
    drawInvoke.DeclaringType = drawType;
    var il = replay.Body.GetILProcessor();
    var first = replay.Body.Instructions[0];
    foreach (var instruction in new[]
    {
        Instruction.Create(OpCodes.Ldarg_3), Instruction.Create(OpCodes.Brtrue, first),
        Instruction.Create(OpCodes.Ldsfld, draw), Instruction.Create(OpCodes.Brfalse, first),
        Instruction.Create(OpCodes.Ldsfld, draw), Instruction.Create(OpCodes.Ldarg_1),
        Instruction.Create(OpCodes.Callvirt, element), Instruction.Create(OpCodes.Ldarg_2),
        Instruction.Create(OpCodes.Callvirt, drawInvoke)
    }) il.InsertBefore(first, instruction);

    // A partial repaint must also erase the old popup inside its sampling
    // footprint, otherwise an undamaged part can feed back into the glass.
    var window = module.GetType("Aprillz.MewUI.Window");
    var sceneField = window.Fields.Single(field => field.Name == "_renderScene");
    var scene = sceneField.FieldType.Resolve();
    var dirtyRegion = scene.Properties.Single(property => property.Name == "DirtyRegion").GetMethod;
    var areas = dirtyRegion.ReturnType.Resolve().Properties.Single(property => property.Name == "Areas").GetMethod;
    var addDirty = scene.Methods.Single(method => method.Name == "AddDirtyRect");
    // Optional arguments are a C# call-site feature. Action<Rect> needs a
    // real one-argument method. A popup damage rect has no single owner.
    if (addDirty.Parameters.Count != 2 || addDirty.Parameters[0].ParameterType.Name != "Rect" ||
        addDirty.Parameters[1].ParameterType != visual || !addDirty.Parameters[1].IsOptional)
        throw new InvalidOperationException("Review AddDirtyRect contract.");
    var bridge = new MethodDefinition("PookieAddDirtyRect", MethodAttributes.Assembly, module.TypeSystem.Void);
    scene.Methods.Add(bridge);
    bridge.Parameters.Add(new("bounds", ParameterAttributes.None, addDirty.Parameters[0].ParameterType));
    var bridgeIl = bridge.Body.GetILProcessor();
    bridgeIl.Emit(OpCodes.Ldarg_0);
    bridgeIl.Emit(OpCodes.Ldarg_1);
    bridgeIl.Emit(OpCodes.Ldnull);
    bridgeIl.Emit(OpCodes.Call, addDirty);
    bridgeIl.Emit(OpCodes.Ret);
    var addType = new GenericInstanceType(module.ImportReference(typeof(Action<>)));
    addType.GenericArguments.Add(addDirty.Parameters[0].ParameterType);
    var addConstructor = module.ImportReference(typeof(Action<>).GetConstructors().Single());
    addConstructor.DeclaringType = addType;
    // The coalesced rectangles only describe where to repaint. Keep the
    // original areas and their drawing owners so the app can distinguish a
    // popup's own animation from changes underneath it, as RenderScene does.
    var originals = scene.Fields.Single(field => field.Name == "_addedDirtyAreas");
    var owners = scene.Fields.Single(field => field.Name == "_addedDirtyOwners");
    originals.IsAssembly = owners.IsAssembly = true;
    var dirtyType = new GenericInstanceType(module.ImportReference(typeof(Action<,,,,,>)));
    dirtyType.GenericArguments.Add(window);
    dirtyType.GenericArguments.Add(areas.ReturnType);
    dirtyType.GenericArguments.Add(addType);
    dirtyType.GenericArguments.Add(originals.FieldType);
    dirtyType.GenericArguments.Add(owners.FieldType);
    dirtyType.GenericArguments.Add(module.TypeSystem.Boolean);
    var expand = new FieldDefinition("PookiePopupDamage", FieldAttributes.Public | FieldAttributes.Static, dirtyType);
    window.Fields.Add(expand);
    var dirtyInvoke = module.ImportReference(typeof(Action<,,,,,>).GetMethod("Invoke")!);
    dirtyInvoke.DeclaringType = dirtyType;
    var update = window.Methods.Single(method => method.Name == "UpdateRetainedScene");
    var dirtyCheck = update.Body.Instructions.First(instruction => instruction.Operand is MethodReference { Name: "get_IsFullyDirty" });
    var entry = dirtyCheck.Previous.Previous;
    if (entry.OpCode != OpCodes.Ldarg_0 || dirtyCheck.Previous.Operand != sceneField)
        throw new InvalidOperationException("Unexpected retained dirty region IL.");
    var check = Instruction.Create(OpCodes.Ldsfld, expand);
    foreach (var instruction in update.Body.Instructions)
        if (ReferenceEquals(instruction.Operand, entry)) instruction.Operand = check;
    il = update.Body.GetILProcessor();
    foreach (var instruction in new[]
    {
        check, Instruction.Create(OpCodes.Brfalse, entry),
        Instruction.Create(OpCodes.Ldsfld, expand), Instruction.Create(OpCodes.Ldarg_0),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, sceneField),
        Instruction.Create(OpCodes.Callvirt, dirtyRegion), Instruction.Create(OpCodes.Callvirt, areas),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, sceneField),
        Instruction.Create(OpCodes.Ldftn, bridge), Instruction.Create(OpCodes.Newobj, addConstructor),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, sceneField),
        Instruction.Create(OpCodes.Ldfld, originals),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, sceneField),
        Instruction.Create(OpCodes.Ldfld, owners),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, sceneField),
        Instruction.Create(OpCodes.Callvirt, (MethodReference)dirtyCheck.Operand),
        Instruction.Create(OpCodes.Callvirt, dirtyInvoke)
    }) il.InsertBefore(entry, instruction);
}

static void AddWindowFrameHooks(ModuleDefinition module)
{
    var window = module.GetType("Aprillz.MewUI.Window");
    var method = window.Methods.Single(m => m.Name == "RenderFrame" &&
        m.Parameters is [{ ParameterType.Name: "IWindowSurface" }]);
    var hold = new FieldDefinition("PookieHoldWindowFrame", FieldAttributes.Public, module.ImportReference(typeof(Func<bool>)));
    var presented = new FieldDefinition("PookieWindowFramePresented", FieldAttributes.Public, module.ImportReference(typeof(Action)));
    window.Fields.Add(hold);
    window.Fields.Add(presented);
    // Let an opaque animation draw straight into its own window target. Like
    // ToggleDirtyRegionOverlay, forget the old surface before switching back.
    // Otherwise an unchanged rectangle could still contain a pre-animation frame.
    var direct = new FieldDefinition("PookiePresentDirectly", FieldAttributes.Public, hold.FieldType);
    window.Fields.Add(direct);
    var retained = window.Methods.Single(m => m.Name == "TryRenderFrameThroughRetainedSurface");
    var first = retained.Body.Instructions[0];
    var presentIl = retained.Body.GetILProcessor();
    foreach (var instruction in new[]
    {
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, direct),
        Instruction.Create(OpCodes.Brfalse, first),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, direct),
        Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Func<bool>).GetMethod("Invoke")!)),
        Instruction.Create(OpCodes.Brfalse, first),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldnull),
        Instruction.Create(OpCodes.Stfld, window.Fields.Single(f => f.Name == "_preservingTarget")),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldc_I4_1),
        Instruction.Create(OpCodes.Stfld, window.Fields.Single(f => f.Name == "_presentedFrameLost")),
        Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret)
    }) presentIl.InsertBefore(first, instruction);

    var il = method.Body.GetILProcessor();
    var start = method.Body.Instructions[0];
    var render = Instruction.Create(OpCodes.Ldarg_0);
    foreach (var instruction in new[]
    {
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, hold),
        Instruction.Create(OpCodes.Brfalse, start), render, Instruction.Create(OpCodes.Ldfld, hold),
        Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Func<bool>).GetMethod("Invoke")!)),
        Instruction.Create(OpCodes.Brfalse, start), Instruction.Create(OpCodes.Ret)
    }) il.InsertBefore(start, instruction);

    // The retained surface's FrameRendered callback precedes the outer
    // swap-chain present. Run this hook once the window frame returns.
    var end = method.Body.Instructions[^1];
    if (end.OpCode != OpCodes.Ret) throw new InvalidOperationException("Unexpected window render epilogue.");
    var hook = Instruction.Create(OpCodes.Ldarg_0);
    foreach (var instruction in method.Body.Instructions)
        if (ReferenceEquals(instruction.Operand, end)) instruction.Operand = hook;
    foreach (var handler in method.Body.ExceptionHandlers)
        if (ReferenceEquals(handler.HandlerEnd, end)) handler.HandlerEnd = hook;
    foreach (var instruction in new[]
    {
        hook, Instruction.Create(OpCodes.Ldfld, presented), Instruction.Create(OpCodes.Brfalse, end),
        Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, presented),
        Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Action).GetMethod("Invoke")!))
    }) il.InsertBefore(end, instruction);

    var yield = new FieldDefinition("PookieYieldDispatcher", FieldAttributes.Public | FieldAttributes.Static, hold.FieldType);
    window.Fields.Add(yield);
    var queue = module.GetType("Aprillz.MewUI.Platform.DispatcherQueue");
    var hasWork = queue.Properties.Single(p => p.Name == "HasWork").GetMethod;
    var scan = hasWork.Body.Instructions[0];
    il = hasWork.Body.GetILProcessor();
    // Tell the Win32 wake handler not to repost itself while the native
    // resize timer or input owns this message-loop turn. Work stays queued.
    foreach (var instruction in new[]
    {
        Instruction.Create(OpCodes.Ldsfld, yield), Instruction.Create(OpCodes.Brfalse, scan),
        Instruction.Create(OpCodes.Ldsfld, yield),
        Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Func<bool>).GetMethod("Invoke")!)),
        Instruction.Create(OpCodes.Brfalse, scan), Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret)
    }) il.InsertBefore(scan, instruction);

    var drain = queue.Methods.Single(m => m.Name == "Process");
    var nextItem = drain.Body.Instructions.First(i => i.Operand is MethodReference { Name: "HasWorkAbove" }).Previous.Previous;
    var complete = drain.Body.Instructions.Single(i => i.Operand is MethodReference { Name: "NotifyDrainCompleted" }).Previous.Previous;
    if (nextItem.OpCode != OpCodes.Ldarg_0 || complete.OpCode != OpCodes.Ldloc_0)
        throw new InvalidOperationException("Unexpected dispatcher queue IL.");
    var check = Instruction.Create(OpCodes.Ldsfld, yield);
    foreach (var instruction in drain.Body.Instructions)
        if (ReferenceEquals(instruction.Operand, nextItem)) instruction.Operand = check;
    il = drain.Body.GetILProcessor();
    foreach (var instruction in new[]
    {
        check, Instruction.Create(OpCodes.Brfalse, nextItem), Instruction.Create(OpCodes.Ldsfld, yield),
        Instruction.Create(OpCodes.Callvirt, module.ImportReference(typeof(Func<bool>).GetMethod("Invoke")!)),
        Instruction.Create(OpCodes.Brtrue, complete)
    }) il.InsertBefore(nextItem, instruction);
}

static void AddFrameSurfaceHeadroom(ModuleDefinition module)
{
    var window = module.GetType("Aprillz.MewUI.Window");
    var slack = new FieldDefinition("PookieFrameSlack", FieldAttributes.Public, module.TypeSystem.Int32);
    window.Fields.Add(slack);
    var acquire = window.Methods.Single(m => m.Name == "AcquireRetainedFrameSurface");
    var target = acquire.Parameters[0].ParameterType.Resolve();
    var width = target.Properties.Single(p => p.Name == "PixelWidth").GetMethod;
    var height = target.Properties.Single(p => p.Name == "PixelHeight").GetMethod;
    var fits = new MethodDefinition("PookieFrameFits", MethodAttributes.Private | MethodAttributes.Static, module.TypeSystem.Boolean);
    fits.Parameters.Add(new(module.TypeSystem.Int32));
    fits.Parameters.Add(new(module.TypeSystem.Int32));
    fits.Parameters.Add(new(window));
    window.Methods.Add(fits);
    var il = fits.Body.GetILProcessor();
    var tooSmall = Instruction.Create(OpCodes.Ldc_I4_0);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Blt, tooSmall);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Sub);
    il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldfld, slack); il.Emit(OpCodes.Cgt);
    il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ceq); il.Emit(OpCodes.Ret);
    il.Append(tooSmall); il.Emit(OpCodes.Ret);

    var checks = acquire.Body.Instructions.Where(i => i.OpCode == OpCodes.Bne_Un_S &&
        i.Previous.Operand is MethodReference { Name: "get_PixelWidth" or "get_PixelHeight" }).ToArray();
    if (checks.Length != 2) throw new InvalidOperationException("Unexpected retained surface size checks.");
    il = acquire.Body.GetILProcessor();
    foreach (var branch in checks)
    {
        il.InsertBefore(branch, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(branch, Instruction.Create(OpCodes.Call, fits));
        branch.OpCode = OpCodes.Brfalse;
    }

    // Allocate spare pixels while keeping actual client dimensions for layout.
    foreach (var dimension in new[] { width.Name, height.Name })
    {
        var next = acquire.Body.Instructions.Last(i => i.Operand is MethodReference m && m.Name == dimension).Next;
        il.InsertBefore(next, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(next, Instruction.Create(OpCodes.Ldfld, slack));
        il.InsertBefore(next, Instruction.Create(OpCodes.Ldc_I4_2));
        il.InsertBefore(next, Instruction.Create(OpCodes.Div));
        il.InsertBefore(next, Instruction.Create(OpCodes.Add));
    }

    var graphics = module.GetType("Aprillz.MewUI.Rendering.IGraphicsContext");
    var rectangle = module.GetType("Aprillz.MewUI.Rect");
    var drawImage = graphics.Methods.Single(m => m.Name == "DrawImage" && m.Parameters is
        [{ ParameterType.Name: "IImage" }, { ParameterType.Name: "Rect" }, { ParameterType.Name: "Rect" }]);
    var rect = rectangle.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 4 &&
        m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.Double));
    var drawFrame = new MethodDefinition("PookieDrawFrame", MethodAttributes.Private | MethodAttributes.Static, module.TypeSystem.Void);
    foreach (var type in new TypeReference[] { graphics, drawImage.Parameters[0].ParameterType, rectangle, target })
        drawFrame.Parameters.Add(new(type));
    window.Methods.Add(drawFrame);
    il = drawFrame.Body.GetILProcessor();
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
    il.Emit(OpCodes.Ldc_R8, 0d); il.Emit(OpCodes.Ldc_R8, 0d);
    il.Emit(OpCodes.Ldarg_3); il.Emit(OpCodes.Callvirt, width); il.Emit(OpCodes.Conv_R8);
    il.Emit(OpCodes.Ldarg_3); il.Emit(OpCodes.Callvirt, height); il.Emit(OpCodes.Conv_R8);
    il.Emit(OpCodes.Newobj, rect); il.Emit(OpCodes.Callvirt, drawImage); il.Emit(OpCodes.Ret);

    // The copy must crop the spare backing pixels at a 1:1 scale.
    foreach (var (name, expected) in new[] { ("TryRenderFrameThroughRetainedSurface", 2), ("TryRenderFrameWithOverlay", 1) })
    {
        var method = window.Methods.Single(m => m.Name == name);
        var copies = method.Body.Instructions.Where(i => i.Operand is MethodReference { Name: "DrawImage", Parameters.Count: 2 }).ToArray();
        if (copies.Length != expected) throw new InvalidOperationException("Unexpected retained surface present calls.");
        il = method.Body.GetILProcessor();
        foreach (var copy in copies)
        {
            il.InsertBefore(copy, Instruction.Create(OpCodes.Ldarg_1));
            copy.OpCode = OpCodes.Call;
            copy.Operand = drawFrame;
        }
    }
}
