#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Pookie.Audio;

// Win32 ABI from mfapi.h, mfobjects.h, mfidl.h, mfmediaengine.h and
// mfcontentdecryptionmodule.h. COM interfaces below are implemented by Pookie.
internal static unsafe partial class MediaFoundationNative
{
    internal const int NotImplemented = unchecked((int)0x80004001);
    internal const int InvalidArgument = unchecked((int)0x80070057);
    internal const int InvalidStreamOperation = unchecked((int)0x80030001);
    internal const int StreamAccessDenied = unchecked((int)0x80030005);
    internal const int StreamReadFault = unchecked((int)0x8003001E);

    internal static readonly Guid Unknown = new("00000000-0000-0000-c000-000000000046");
    internal static readonly Guid Source = new("279a808d-aec7-40c8-9c6b-a6b492c78a66");
    internal static readonly Guid Activate = new("7fee9e9a-4a89-47a6-899c-b6a53a70fb67");
    internal static readonly Guid PmpHost = new("f70ca1a9-fdc7-4782-b994-adffb1c98606");
    private static readonly Guid Service = new("15320c45-ff80-484a-9dcb-0df894e69a01");

    internal static void Check(int hr, string operation)
    {
        if (hr < 0) throw new COMException($"Media Foundation: {operation} (0x{hr:X8}).", hr);
    }

    // Vtable slots include the three IUnknown methods. Keep the slot with
    // its named interface operation at the call site.
    internal static void* Slot(nint instance, int index) => (*(void***)instance)[index];
    internal static int Call(nint instance, int slot) => ((delegate* unmanaged[Stdcall]<nint, int>)Slot(instance, slot))(instance);
    internal static int Call(nint instance, int slot, nint argument) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(instance, slot))(instance, argument);
    internal static int Call(nint instance, int slot, nint first, nint second) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Slot(instance, slot))(instance, first, second);

    internal static ComReference Query(nint instance, Guid id, string operation)
    {
        Check(Marshal.QueryInterface(instance, in id, out var value), operation);
        return new(value);
    }

    internal static int GetCdmService(nint services, Guid iid, nint* value)
    {
        var service = Service;
        return ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Slot(services, 3))(services, &service, &iid, value);
    }

    internal static ComReference Export<T>(T value) where T : class => new((nint)ComInterfaceMarshaller<T>.ConvertToUnmanaged(value));

    internal static void SetAttribute(nint attributes, Guid key, uint value) =>
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, int>)Slot(attributes, 21))(attributes, &key, value), "IMFAttributes.SetUINT32");

    internal static void SetAttribute(nint attributes, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Slot(attributes, 24))(attributes, &key, &value), "IMFAttributes.SetGUID");

    internal static void SetAttribute(nint attributes, Guid key, nint value) =>
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint, int>)Slot(attributes, 27))(attributes, &key, value), "IMFAttributes.SetUnknown");

    [LibraryImport("ole32.dll")]
    internal static partial int CoInitializeEx(nint reserved, uint mode);

    [LibraryImport("ole32.dll")]
    internal static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    internal static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint value);

    [LibraryImport("ole32.dll")]
    internal static partial int CreateStreamOnHGlobal(nint memory, int deleteOnRelease, out nint stream);

    [LibraryImport("combase.dll")]
    internal static partial int RoGetAgileReference(int options, in Guid iid, nint value, out nint reference);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFShutdown();

    [LibraryImport("mfplat.dll")]
    internal static partial int MFCreateAttributes(out nint attributes, uint initialSize);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFCreateAsyncResult(nint value, nint callback, nint state, out nint result);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFCreateMFByteStreamOnStream(nint stream, out nint byteStream);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFCreateSourceResolver(out nint resolver);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFSerializeAttributesToStream(nint attributes, uint options, nint stream);

    [LibraryImport("propsys.dll")]
    internal static partial int PSCreateMemoryPropertyStore(in Guid iid, out nint store);
}

internal sealed class ComReference(nint value) : IDisposable
{
    internal nint Value { get; private set; } = value;

    internal void TakeFrom(ComReference reference) => Value = reference.Detach();

    internal nint Detach()
    {
        var pointer = Value;
        Value = 0;
        return pointer;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        var pointer = Detach();
        if (pointer != 0) Marshal.Release(pointer);
    }
}

[GeneratedComInterface, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
internal partial interface IAgileObject;

[GeneratedComInterface, Guid("0000000c-0000-0000-c000-000000000046")]
internal unsafe partial interface IEncryptedMediaStream
{
    /// <summary>Copies available stream bytes and reports the number read</summary>
    /// <param name="buffer">Address of the transfer buffer</param>
    /// <param name="count">Number of bytes requested</param>
    /// <param name="read">Receives the number of bytes read</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Read(void* buffer, uint count, uint* read);
    /// <summary>Requests a write to the stream. Playback streams are read-only</summary>
    /// <param name="buffer">Address of the transfer buffer</param>
    /// <param name="count">Number of bytes requested</param>
    /// <param name="written">Receives the number of bytes written</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Write(void* buffer, uint count, uint* written);
    /// <summary>Repositions the stream relative to the selected origin</summary>
    /// <param name="move">Signed displacement in bytes</param>
    /// <param name="origin">Reference point for the displacement</param>
    /// <param name="position">Receives the new absolute byte offset</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Seek(long move, uint origin, long* position);
    /// <summary>Requests a length change on the underlying stream</summary>
    /// <param name="size">Requested stream length in bytes</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int SetSize(ulong size);
    /// <summary>Requests a byte range transfer to another stream</summary>
    /// <param name="stream">Destination stream</param>
    /// <param name="count">Number of bytes requested</param>
    /// <param name="read">Receives the number of bytes read</param>
    /// <param name="written">Receives the number of bytes written</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int CopyTo(nint stream, ulong count, ulong* read, ulong* written);
    /// <summary>Requests persistence of pending changes</summary>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Commit(uint flags);
    /// <summary>Requests rollback of uncommitted changes</summary>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Revert();
    /// <summary>Requests exclusive or shared access to a byte range</summary>
    /// <param name="offset">Start of the region in bytes</param>
    /// <param name="count">Number of bytes requested</param>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int LockRegion(ulong offset, ulong count, uint flags);
    /// <summary>Releases a previously requested range lock</summary>
    /// <param name="offset">Start of the region in bytes</param>
    /// <param name="count">Number of bytes requested</param>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int UnlockRegion(ulong offset, ulong count, uint flags);
    /// <summary>Reports stream capabilities and byte length</summary>
    /// <param name="stat">Receives the stream metadata</param>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Stat(StreamStat* stat, uint flags);
    /// <summary>Requests an independent cursor over the same media</summary>
    /// <param name="stream">Receives the new stream interface</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Clone(nint* stream);
}

// STATSTG from objidl.h. The name remains null for the virtual stream.
[StructLayout(LayoutKind.Sequential)]
internal struct StreamStat
{
    internal nint Name;
    internal uint Type;
    internal long Size;
    internal System.Runtime.InteropServices.ComTypes.FILETIME Modified, Created, Accessed;
    internal uint Mode, Locks;
    internal Guid Class;
    internal uint State, Reserved;
}

[GeneratedComInterface, Guid("3f96ee40-ad81-4096-8470-59a4b770f89a")]
internal unsafe partial interface ICdmSessionCallbacks
{
    /// <summary>Receives a session message from the platform media engine</summary>
    /// <param name="type">Kind of session message</param>
    /// <param name="message">Native message payload</param>
    /// <param name="length">Message size in bytes</param>
    /// <param name="url">Destination URL supplied by the session</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int KeyMessage(int type, byte* message, uint length, nint url);
    /// <summary>Signals that the session's key status must be refreshed</summary>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int KeyStatusChanged();
}

[GeneratedComInterface, Guid("84d2054a-3aa1-4728-a3b0-440a418cf49c")]
internal unsafe partial interface IPmpHostApp
{
    /// <summary>Acquires a lifetime reference to the protected media process</summary>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int LockProcess();
    /// <summary>Releases a previously acquired process reference</summary>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int UnlockProcess();
    /// <summary>Requests a platform component by class and interface identifier</summary>
    /// <param name="id">Native class identifier</param>
    /// <param name="stream">Stream interface for the operation</param>
    /// <param name="iid">Requested interface identifier</param>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int ActivateClassById(char* id, nint stream, Guid* iid, nint* value);
}

/// <summary>Native Media Foundation source contract for protected playback</summary>
[GeneratedComInterface, Guid("279a808d-aec7-40c8-9c6b-a6b492c78a66")]
public unsafe partial interface IProtectedMediaSource
{
    // IMFMediaEventGenerator slots precede IMFMediaSource slots.
    /// <summary>Retrieves the next event from the media source</summary>
    /// <param name="flags">Native operation flags</param>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetEvent(uint flags, nint* value);
    /// <summary>Registers the callback for the next source event</summary>
    /// <param name="callback">Completion callback</param>
    /// <param name="state">Caller state passed to the callback</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int BeginGetEvent(nint callback, nint state);
    /// <summary>Completes an asynchronous source event request</summary>
    /// <param name="result">Completed asynchronous operation</param>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int EndGetEvent(nint result, nint* value);
    /// <summary>Enqueues a source event with its status and optional payload</summary>
    /// <param name="type">Media type or event identifier</param>
    /// <param name="extendedType">Extended event type identifier</param>
    /// <param name="status">Operation status code</param>
    /// <param name="value">Optional event payload</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int QueueEvent(uint type, Guid* extendedType, int status, nint value);
    /// <summary>Reports the capabilities of the media source</summary>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetCharacteristics(uint* value);
    /// <summary>Returns the presentation and stream descriptors for playback</summary>
    /// <param name="descriptor">Presentation descriptor for the selected streams</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int CreatePresentationDescriptor(nint* descriptor);
    /// <summary>Starts or seeks the presentation at the requested position</summary>
    /// <param name="descriptor">Presentation descriptor for the selected streams</param>
    /// <param name="format">Time format identifier</param>
    /// <param name="position">Requested start time in the selected format</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Start(nint descriptor, Guid* format, nint position);
    /// <summary>Stops the active presentation</summary>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Stop();
    /// <summary>Suspends the active presentation</summary>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Pause();
    /// <summary>Shuts down the source and rejects further playback operations</summary>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int Shutdown();
}

/// <summary>Provides input trust authorities to the platform media pipeline</summary>
[GeneratedComInterface, Guid("542612c4-a1b8-4632-b521-de11ea64a0b0")]
public unsafe partial interface ITrustedMediaInput
{
    /// <summary>Requests the trust authority associated with the selected input stream</summary>
    /// <param name="stream">Input stream identifier</param>
    /// <param name="iid">Requested interface identifier</param>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetInputTrustAuthority(uint stream, Guid* iid, nint* value);
}

[GeneratedComInterface, Guid("2f69d622-20b5-41e9-afdf-89ced1dda04e")]
internal unsafe partial interface IMediaEngineExtension
{
    /// <summary>Reports playback support for the requested MIME type</summary>
    /// <param name="audioOnly">Whether to consider audio playback only</param>
    /// <param name="mime">Media type string</param>
    /// <param name="result">Receives the level of playback support</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int CanPlayType(int audioOnly, nint mime, int* result);
    /// <summary>Starts resolving a source for the media engine</summary>
    /// <param name="url">Address of the media resource</param>
    /// <param name="stream">Stream interface for the operation</param>
    /// <param name="type">Kind of media object to create</param>
    /// <param name="cancel">Cancellation cookie for object creation</param>
    /// <param name="callback">Completion callback</param>
    /// <param name="state">Caller state passed to the callback</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int BeginCreateObject(nint url, nint stream, int type, nint* cancel, nint callback, nint state);
    /// <summary>Requests cancellation of a pending source resolution</summary>
    /// <param name="cancel">Cancellation cookie for object creation</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int CancelObjectCreation(nint cancel);
    /// <summary>Retrieves the result of an asynchronous resolution</summary>
    /// <param name="result">Completed asynchronous operation</param>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int EndCreateObject(nint result, nint* value);
}

[GeneratedComInterface, Guid("acf92459-6a61-42bd-b57c-b43e51203cb0")]
internal partial interface IContentProtectionManager
{
    /// <summary>Starts the platform's content enablement operation</summary>
    /// <param name="activate">Content enabler activation object</param>
    /// <param name="topology">Playback topology requiring authorization</param>
    /// <param name="callback">Completion callback</param>
    /// <param name="state">Caller state passed to the callback</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int BeginEnableContent(nint activate, nint topology, nint callback, nint state);
    /// <summary>Returns the completion status of the enablement operation</summary>
    /// <param name="result">Completed asynchronous operation</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int EndEnableContent(nint result);
}

[GeneratedComInterface, Guid("45694947-c741-434b-a79e-474c12d93d2f")]
internal unsafe partial interface IMediaProtectionProperties
{
    // IInspectable slots, followed by the WinRT IMediaProtectionManager slots.
    /// <summary>Requests the interface identifiers exposed by this object</summary>
    /// <param name="count">Receives the number of supported interfaces</param>
    /// <param name="iids">Receives the array of interface identifiers</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetIids(uint* count, Guid** iids);
    /// <summary>Requests the WinRT runtime class name</summary>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetRuntimeClassName(nint* value);
    /// <summary>Queries the WinRT trust level</summary>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetTrustLevel(int* value);
    /// <summary>Registers a service request handler and returns its subscription token</summary>
    /// <param name="handler">Native event handler</param>
    /// <param name="token">Registration token for this handler</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int AddServiceRequested(nint handler, long* token);
    /// <summary>Removes a service request handler by token</summary>
    /// <param name="token">Registration token for this handler</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int RemoveServiceRequested(long token);
    /// <summary>Registers a reboot notification handler</summary>
    /// <param name="handler">Native event handler</param>
    /// <param name="token">Registration token for this handler</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int AddRebootNeeded(nint handler, long* token);
    /// <summary>Removes a reboot handler by token</summary>
    /// <param name="token">Registration token for this handler</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int RemoveRebootNeeded(long token);
    /// <summary>Registers a component loading failure handler</summary>
    /// <param name="handler">Native event handler</param>
    /// <param name="token">Registration token for this handler</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int AddComponentLoadFailed(nint handler, long* token);
    /// <summary>Removes a component failure handler by token</summary>
    /// <param name="token">Registration token for this handler</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int RemoveComponentLoadFailed(long token);
    /// <summary>Retrieves the platform media protection property set</summary>
    /// <param name="value">Address of the operation result</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetProperties(nint* value);
}

[GeneratedComInterface, Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5")]
internal partial interface IMediaEngineNotify
{
    /// <summary>Receives a platform media event code and its associated values</summary>
    /// <param name="eventCode">Media engine event identifier</param>
    /// <param name="first">First event-specific argument</param>
    /// <param name="second">Second event-specific argument</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int EventNotify(uint eventCode, nuint first, uint second);
}
#endif
