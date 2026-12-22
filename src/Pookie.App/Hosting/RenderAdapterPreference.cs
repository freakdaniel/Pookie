using System.Runtime.InteropServices;
using Tmds.DBus.Protocol;
#if WINDOWS
using Aprillz.MewUI.Rendering.Direct2D;
#endif

namespace Pookie.App.Hosting;

// Set before the first window or font can initialize the graphics factory.
internal sealed partial class RenderAdapterPreference : IDisposable
{
    internal static RenderAdapterPreference? Apply()
    {
#if WINDOWS
        Direct2DGraphicsFactory.PookieCompositorPacing = Environment.GetEnvironmentVariable("POOKIE_DXGI_SYNC") != "1";
#endif
        if (string.Equals(Environment.GetEnvironmentVariable("POOKIE_GPU"), "system", StringComparison.OrdinalIgnoreCase))
            return null;
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134))
        {
            var adapter = HighPerformanceAdapter();
            if (adapter == 0) return null;
            Direct2DGraphicsFactory.PookiePreferredAdapter = adapter;
            return new RenderAdapterPreference();
        }
#endif
        if (OperatingSystem.IsLinux()) PreferOffload();
        return null;
    }

    // A desktop launcher may already have set up PRIME. For direct launches
    // ask the system service which GPU and driver combination supports offload.
    private static readonly string[] OffloadKeys =
        ["DRI_PRIME", "__NV_PRIME_RENDER_OFFLOAD", "__GLX_VENDOR_LIBRARY_NAME",
         "__NV_PRIME_RENDER_OFFLOAD_PROVIDER", "__VK_LAYER_NV_optimus"];

    private static void PreferOffload()
    {
        if (OffloadKeys.Any(key => Environment.GetEnvironmentVariable(key) != null) ||
            Environment.GetEnvironmentVariable("LIBGL_ALWAYS_SOFTWARE") != null ||
            DBusAddress.System is not { } address) return;
        try
        {
            using var bus = new DBusConnection(address);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            bus.ConnectAsync().AsTask().WaitAsync(timeout.Token).GetAwaiter().GetResult();
            const string service = "net.hadess.SwitcherooControl";
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: service, path: "/net/hadess/SwitcherooControl",
                @interface: "org.freedesktop.DBus.Properties", member: "Get", signature: "ss");
            writer.WriteString(service);
            writer.WriteString("GPUs");
            var variables = bus.CallMethodAsync(writer.CreateMessage(), static (message, _) =>
            {
                var reader = message.GetBodyReader();
                reader.ReadSignature("aa{sv}");
                var gpus = reader.ReadArrayStart(DBusType.Array);
                while (reader.HasNext(gpus))
                {
                    var gpu = reader.ReadDictionaryOfStringToVariantValue();
                    if (gpu.TryGetValue("Default", out var main) && !main.GetBool() &&
                        (!gpu.TryGetValue("Discrete", out var discrete) || discrete.GetBool()) &&
                        gpu.TryGetValue("Environment", out var environment)) return environment.GetArray<string>();
                }
                return Array.Empty<string>();
            }).WaitAsync(timeout.Token).GetAwaiter().GetResult();
            // Native GLX reads libc's environment, not the managed copy.
            if (variables.Length % 2 != 0) return;
            for (var i = 0; i < variables.Length; i += 2)
                if (OffloadKeys.Contains(variables[i])) SetEnv(variables[i], variables[i + 1], 0);
        }
        catch (Exception error)
        {
            // No switcheroo-control service, sandboxed bus or older interface.
            System.Diagnostics.Debug.WriteLine(error);
        }
    }

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetEnv(string name, string value, int overwrite);

#if WINDOWS
    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid iid, out nint factory);

    private static unsafe nint HighPerformanceAdapter()
    {
        var factoryId = new Guid("c1b6694f-ff09-44a9-b03c-77900a0a1d17"); // IDXGIFactory6
        if (CreateDXGIFactory1(in factoryId, out var factory) < 0 || factory == 0) return 0;
        try
        {
            var adapterId = new Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0"); // IDXGIAdapter
            var enumerate = (delegate* unmanaged[Stdcall]<nint, uint, uint, Guid*, nint*, int>)(*(nint**)factory)[29];
            nint adapter = 0;
            const uint highPerformance = 2;
            return enumerate(factory, 0, highPerformance, &adapterId, &adapter) >= 0 ? adapter : 0;
        }
        finally { Marshal.Release(factory); }
    }
#endif

    /// <inheritdoc/>
    public void Dispose()
    {
#if WINDOWS
        var adapter = Interlocked.Exchange(ref Direct2DGraphicsFactory.PookiePreferredAdapter, 0);
        if (adapter != 0) Marshal.Release(adapter);
#endif
    }
}
