#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using static Pookie.Audio.MediaFoundationNative;

namespace Pookie.Audio;

// A synchronous, in-place PCM effect. Media Engine's SetVolume only attenuates;
// the transform supplies the additional gain before the renderer's 0..1 control.
[GeneratedComClass]
internal sealed unsafe partial class PlayReadyVolumeTransform : IVolumeTransform, IAgileObject, IDisposable
{
    private const int TypeNotSet = unchecked((int)0xc00d6d60), NeedInput = unchecked((int)0xc00d6d72);
    private const int InvalidType = unchecked((int)0xc00d36b4), NoTypes = unchecked((int)0xc00d36b9);
    private readonly Lock gate = new();
    private nint inputType, outputType, sample;
    private bool floating = true;
    private float gain = 1;
    private int receivedSamples;
    private bool appliedBoost;
    internal float Gain { set => Volatile.Write(ref gain, value); }
    internal bool IsProcessing => Volatile.Read(ref receivedSamples) != 0;
    internal bool AppliedBoost => Volatile.Read(ref appliedBoost);
    private static readonly Guid Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid Audio = new("73647561-0000-0010-8000-00aa00389b71"), Float = new("00000003-0000-0010-8000-00aa00389b71"), Pcm = new("00000001-0000-0010-8000-00aa00389b71");
    [StructLayout(LayoutKind.Sequential)] private struct InputInfo
    {
        /// <summary>Maximum processing latency in 100-nanosecond units</summary>
        public long Latency;
        /// <summary>Input requirements, buffer size, lookahead and alignment</summary>
        public uint Flags, Size, Lookahead, Alignment;
    }
    [StructLayout(LayoutKind.Sequential)] private struct OutputInfo
    {
        /// <summary>Output requirements, buffer size and alignment</summary>
        public uint Flags, Size, Alignment;
    }
    [StructLayout(LayoutKind.Sequential)] private struct OutputBuffer
    {
        /// <summary>Output stream identifier</summary>
        public uint Stream;
        /// <summary>Pointer to the output media sample</summary>
        public nint Sample;
        /// <summary>Processing status for this output buffer</summary>
        public uint Status;
        /// <summary>Collection of events associated with the sample</summary>
        public nint Events;
    }
    /// <inheritdoc/>
    public int GetStreamLimits(out uint a, out uint b, out uint c, out uint d) { a = b = c = d = 1; return 0; }
    /// <inheritdoc/>
    public int GetStreamCount(out uint inputs, out uint outputs) { inputs = outputs = 1; return 0; }
    /// <inheritdoc/>
    public int GetStreamIDs(uint a, nint b, uint c, nint d) => NotImplemented;
    /// <inheritdoc/>
    public int GetInputStreamInfo(uint id, nint info) { if (id != 0 || info == 0) return InvalidArgument; *(InputInfo*)info = new() { Flags = 1 | 2 | 8 | 0x800 }; return 0; }
    /// <inheritdoc/>
    public int GetOutputStreamInfo(uint id, nint info) { if (id != 0 || info == 0) return InvalidArgument; *(OutputInfo*)info = new() { Flags = 1 | 2 | 0x100 }; return 0; }
    /// <inheritdoc/>
    public int GetAttributes(out nint value) { value = 0; return NotImplemented; }
    /// <inheritdoc/>
    public int GetInputStreamAttributes(uint id, out nint value) { value = 0; return NotImplemented; }
    /// <inheritdoc/>
    public int GetOutputStreamAttributes(uint id, out nint value) { value = 0; return NotImplemented; }
    /// <inheritdoc/>
    public int DeleteInputStream(uint id) => NotImplemented;
    /// <inheritdoc/>
    public int AddInputStreams(uint count, nint ids) => NotImplemented;
    /// <inheritdoc/>
    public int GetInputAvailableType(uint id, uint index, out nint type)
    {
        type = 0;
        if (id != 0) return InvalidArgument;
        if (index > 1) return NoTypes;
        var hr = MFCreateMediaType(out type);
        if (hr < 0) return hr;
        try { SetAttribute(type, Major, Audio); SetAttribute(type, Subtype, index == 0 ? Float : Pcm);
            SetAttribute(type, new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), index == 0 ? 32u : 16u); return 0; }
        catch (COMException error) { Release(ref type); return error.HResult; }
    }
    /// <inheritdoc/>
    public int GetOutputAvailableType(uint id, uint index, out nint type)
    { lock (gate) { type = 0; if (id != 0) return InvalidArgument; if (index != 0) return NoTypes; if (inputType == 0) return TypeNotSet; type = inputType; Marshal.AddRef(type); return 0; } }
    /// <inheritdoc/>
    public int SetInputType(uint id, nint type, uint flags)
    {
        lock (gate)
        {
            if (id != 0 || flags > 1) return InvalidArgument;
            if (sample != 0) return unchecked((int)0xc00d36b2);
            if (type != 0 && !ValidType(type, out _)) return InvalidType;
            if (type != 0 && outputType != 0 && !SameType(type, outputType)) return InvalidType;
            if (flags == 0) { Release(ref inputType); inputType = type; if (type != 0) { Marshal.AddRef(type); ValidType(type, out floating); } }
            return 0;
        }
    }
    /// <inheritdoc/>
    public int SetOutputType(uint id, nint type, uint flags)
    {
        lock (gate)
        {
            if (id != 0 || flags > 1) return InvalidArgument;
            if (type != 0 && (!ValidType(type, out _) || inputType != 0 && !SameType(type, inputType))) return InvalidType;
            if (flags == 0) { Release(ref outputType); outputType = type; if (type != 0) Marshal.AddRef(type); }
            return 0;
        }
    }
    /// <inheritdoc/>
    public int GetInputCurrentType(uint id, out nint type) { lock (gate) { type = inputType; return CurrentType(id, ref type); } }
    /// <inheritdoc/>
    public int GetOutputCurrentType(uint id, out nint type) { lock (gate) { type = outputType; return CurrentType(id, ref type); } }
    private static int CurrentType(uint id, ref nint type) { if (id != 0) { type = 0; return InvalidArgument; } if (type == 0) return TypeNotSet; Marshal.AddRef(type); return 0; }
    /// <inheritdoc/>
    public int GetInputStatus(uint id, out uint flags) { lock (gate) { flags = sample == 0 ? 1u : 0; return id == 0 ? 0 : InvalidArgument; } }
    /// <inheritdoc/>
    public int GetOutputStatus(out uint flags) { lock (gate) { flags = sample != 0 ? 1u : 0; return 0; } }
    /// <inheritdoc/>
    public int SetOutputBounds(long lower, long upper) => NotImplemented;
    /// <inheritdoc/>
    public int ProcessEvent(uint id, nint value) => NotImplemented;
    /// <inheritdoc/>
    public int ProcessMessage(uint message, nuint parameter) { lock (gate) { if (message == 0) Release(ref sample); return 0; } }
    /// <inheritdoc/>
    public int ProcessInput(uint id, nint value, uint flags)
    {
        lock (gate)
        {
            if (id != 0 || flags != 0 || value == 0) return InvalidArgument;
            if (inputType == 0 || outputType == 0) return TypeNotSet;
            if (sample != 0) return unchecked((int)0xc00d36b0);
            sample = value; Marshal.AddRef(sample); Volatile.Write(ref receivedSamples, 1); return 0;
        }
    }
    /// <inheritdoc/>
    public int ProcessOutput(uint flags, uint count, nint buffers, out uint status)
    {
        lock (gate)
        {
            status = 0;
            if (flags != 0 || count != 1 || buffers == 0) return InvalidArgument;
            if (sample == 0) return NeedInput;
            try
            {
                var factor = Volatile.Read(ref gain);
                if (factor > 1)
                {
                    nint buffer;
                    Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(sample, 41))(sample, &buffer), "IMFSample.ConvertToContiguousBuffer");
                    using var owned = new ComReference(buffer);
                    byte* data; uint capacity, length;
                    Check(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, &capacity, &length), "IMFMediaBuffer.Lock");
                    try
                    {
                        if (floating)
                        {
                            var samples = new Span<float>(data, checked((int)length / 4));
                            for (var i = 0; i < samples.Length; i++) samples[i] = Math.Clamp(samples[i] * factor, -1, 1);
                        }
                        else
                        {
                            var samples = new Span<short>(data, checked((int)length / 2));
                            for (var i = 0; i < samples.Length; i++) samples[i] = (short)Math.Clamp(samples[i] * factor, short.MinValue, short.MaxValue);
                        }
                    }
                    finally { Check(Call(buffer, 4), "IMFMediaBuffer.Unlock"); }
                    if (length > 0) Volatile.Write(ref appliedBoost, true);
                }
                var output = (OutputBuffer*)buffers;
                output->Sample = sample; output->Status = 0; output->Events = 0;
                sample = 0; // The Media Engine now owns the sample reference.
                return 0;
            }
            catch (Exception error) { Release(ref sample); return error.HResult; }
        }
    }
    private static bool ValidType(nint type, out bool floating)
    {
        floating = false;
        if (GetGuid(type, Major, out var major) < 0 || major != Audio || GetGuid(type, Subtype, out var subtype) < 0) return false;
        var bitsKey = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"); uint bits;
        if (((delegate* unmanaged[Stdcall]<nint, Guid*, uint*, int>)Slot(type, 7))(type, &bitsKey, &bits) < 0) return false;
        floating = subtype == Float;
        return floating ? bits == 32 : subtype == Pcm && bits == 16;
    }
    private static bool SameType(nint a, nint b)
    { uint flags; return ((delegate* unmanaged[Stdcall]<nint, nint, uint*, int>)Slot(a, 35))(a, b, &flags) == 0; }
    private static int GetGuid(nint type, Guid key, out Guid value)
    { value = default; fixed (Guid* output = &value) return ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Slot(type, 10))(type, &key, output); }
    private static void Release(ref nint value) { if (value != 0) { Marshal.Release(value); value = 0; } }
    /// <inheritdoc/>
    public void Dispose() { lock (gate) { Release(ref sample); Release(ref inputType); Release(ref outputType); } }
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMediaType(out nint type);
}

[GeneratedComInterface, Guid("bf94c121-5b05-4e6f-8000-ba598961414d")]
internal partial interface IVolumeTransform
{
    /// <summary>Reports the supported range of input and output stream counts</summary>
    /// <param name="a">Receives the minimum number of inputs</param>
    /// <param name="b">Receives the maximum number of inputs</param>
    /// <param name="c">Receives the minimum number of outputs</param>
    /// <param name="d">Receives the maximum number of outputs</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetStreamLimits(out uint a, out uint b, out uint c, out uint d);
    /// <summary>Returns the number of active inputs and outputs</summary>
    /// <param name="inputs">Receives the current input count</param>
    /// <param name="outputs">Receives the current output count</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetStreamCount(out uint inputs, out uint outputs);
    /// <summary>Requests explicit stream identifiers for the transform</summary>
    /// <param name="a">Capacity of the input identifier array</param>
    /// <param name="b">Destination for input identifiers</param>
    /// <param name="c">Capacity of the output identifier array</param>
    /// <param name="d">Destination for output identifiers</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetStreamIDs(uint a, nint b, uint c, nint d);
    /// <summary>Reports sample requirements for the input stream</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="info">Receives the stream buffer requirements</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetInputStreamInfo(uint id, nint info);
    /// <summary>Reports allocation requirements for the output stream</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="info">Receives the stream buffer requirements</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetOutputStreamInfo(uint id, nint info);
    /// <summary>Requests transform-wide attributes</summary>
    /// <param name="attributes">Receives the attribute store</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetAttributes(out nint attributes);
    /// <summary>Requests attributes for one input stream</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="attributes">Receives the attribute store</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetInputStreamAttributes(uint id, out nint attributes);
    /// <summary>Requests attributes for one output stream</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="attributes">Receives the attribute store</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetOutputStreamAttributes(uint id, out nint attributes);
    /// <summary>Requests removal of a dynamic input stream</summary>
    /// <param name="id">Stream identifier</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int DeleteInputStream(uint id);
    /// <summary>Requests additional input streams</summary>
    /// <param name="count">Number of streams to add</param>
    /// <param name="ids">Array of new stream identifiers</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int AddInputStreams(uint count, nint ids);
    /// <summary>Enumerates candidate input formats by index</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="index">Zero-based media type index</param>
    /// <param name="type">Media type or event identifier</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetInputAvailableType(uint id, uint index, out nint type);
    /// <summary>Enumerates candidate output formats by index</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="index">Zero-based media type index</param>
    /// <param name="type">Media type or event identifier</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetOutputAvailableType(uint id, uint index, out nint type);
    /// <summary>Tests or selects the input media format according to the flags</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="type">Media type or event identifier</param>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int SetInputType(uint id, nint type, uint flags);
    /// <summary>Tests or selects the output media format according to the flags</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="type">Media type or event identifier</param>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int SetOutputType(uint id, nint type, uint flags);
    /// <summary>Returns the negotiated input format</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="type">Media type or event identifier</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetInputCurrentType(uint id, out nint type);
    /// <summary>Returns the negotiated output format</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="type">Media type or event identifier</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetOutputCurrentType(uint id, out nint type);
    /// <summary>Reports whether another sample can be accepted</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetInputStatus(uint id, out uint flags);
    /// <summary>Reports whether a processed sample is available</summary>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int GetOutputStatus(out uint flags);
    /// <summary>Requests a time interval for output samples</summary>
    /// <param name="lower">Earliest permitted output timestamp</param>
    /// <param name="upper">Latest permitted output timestamp</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int SetOutputBounds(long lower, long upper);
    /// <summary>Forwards a media event to an input stream</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="value">Incoming media event</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int ProcessEvent(uint id, nint value);
    /// <summary>Delivers pipeline control messages, including flush requests</summary>
    /// <param name="message">Transform control message identifier</param>
    /// <param name="parameter">Message-specific argument</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int ProcessMessage(uint message, nuint parameter);
    /// <summary>Submits a sample for gain processing</summary>
    /// <param name="id">Stream identifier</param>
    /// <param name="value">Incoming media sample</param>
    /// <param name="flags">Native operation flags</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int ProcessInput(uint id, nint value, uint flags);
    /// <summary>Retrieves the processed sample and output status</summary>
    /// <param name="flags">Native operation flags</param>
    /// <param name="count">Number of output buffers</param>
    /// <param name="buffers">Array of output buffer descriptors</param>
    /// <param name="status">Operation status code</param>
    /// <returns>HRESULT indicating success or the reason for failure</returns>
    [PreserveSig] int ProcessOutput(uint flags, uint count, nint buffers, out uint status);
}
#endif
