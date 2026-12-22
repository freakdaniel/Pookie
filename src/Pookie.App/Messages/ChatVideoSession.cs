using Pookie.Localization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Aprillz.MewUI;
using LibVLCSharp.Shared;
using VlcMedia = LibVLCSharp.Shared.Media;

namespace Pookie.App.Messages;

// One bounded video surface, no frame queue and no decrypted temporary file.
// LibVLC owns decoding/audio; only the UI thread touches the MewUI bitmap.
internal sealed unsafe class ChatVideoSession : IAsyncDisposable
{
    private readonly object nativeSync = new(), frameSync = new();
    private readonly object diagnosticSync = new();
    private readonly List<(string Module, string Reason)> nativeErrors = [];
    private int failureLogged;
    private readonly byte[] bytes;
    private LibVLC? vlc;
    private MediaPlayer? player;
    private VlcMedia? media;
    private StreamMediaInput? input;
    private MemoryStream? stream;
    private void* plane;
    private int width, height, pitch, naturalWidth, naturalHeight;
    private long frameVersion;
    internal bool HasFrame => Interlocked.Read(ref frameVersion) != 0;
    private bool disposed, preview, canvas;
    internal event Action? FrameReady;
    private static readonly object initialization = new();
    private readonly MediaPlayer.LibVLCVideoFormatCb setup;
    private readonly MediaPlayer.LibVLCVideoLockCb videoLock;
    private readonly MediaPlayer.LibVLCVideoUnlockCb videoUnlock;
    private readonly MediaPlayer.LibVLCVideoDisplayCb display;
    private ChatVideoSession(byte[] bytes)
    {
        this.bytes = bytes;
        setup = Configure; videoLock = Lock; videoUnlock = Unlock; display = Display;
    }
    internal static Task<ChatVideoSession> StartAsync(byte[] data, bool silent = false, bool preview = false, bool canvas = false)
    {
        // Capture before yielding: the account-scoped original cache can evict
        // and zero its buffers while the decoder worker is being scheduled.
        // Public Canvas clips have an immutable, in-memory owner across reopens.
        // Avoid cloning the whole MP4 on the UI thread for these clips.
        var owned = canvas ? data : data.ToArray();
        return Task.Run(() =>
        {
        var session = new ChatVideoSession(owned) { preview = preview, canvas = canvas };
        try
        {
            lock (initialization)
            {
                ChatVideoRuntime.Initialize();
            }
            session.vlc = new LibVLC("--no-video-title-show", "--no-osd", "--no-spu", "--no-lua", "--no-metadata-network-access", "--avcodec-hw=none");
            session.vlc.Log += (_, entry) =>
            {
                if (entry.Level != LogLevel.Error) return;
                // VLC probes several modules during successful playback too.
                // Retain bounded diagnostics and emit them only on real failure.
                try
                {
                    lock (session.diagnosticSync)
                    {
                        var detail = (entry.Module ?? "unknown", entry.Message);
                        if (session.nativeErrors.Contains(detail)) return;
                        if (session.nativeErrors.Count == 16) session.nativeErrors.RemoveAt(0);
                        session.nativeErrors.Add(detail);
                    }
                }
                catch { }
            };
            session.player = new MediaPlayer(session.vlc);
            session.player.SetVideoCallbacks(session.videoLock, session.videoUnlock, session.display);
            session.player.SetVideoFormatCallbacks(session.setup, null);
            session.stream = new MemoryStream(session.bytes, writable: false);
            session.input = new StreamMediaInput(session.stream);
            session.media = new VlcMedia(session.vlc, session.input);
            // The macOS runtime provides native MP4/MKV/AVI demuxers rather
            // than an avformat module; let VLC select one for the attachment.
            if (canvas)
            {
                // Keep decoded frames local to one worker. The video output may
                // already be closed when H.264 drains its reference frames.
                session.media.AddOption(":demux=mp4");
                session.media.AddOption(":avcodec-threads=1");
                session.media.AddOption(":no-avcodec-dr");
                session.media.AddOption(":input-repeat=65535");
            }
            else if (!OperatingSystem.IsMacOS()) session.media.AddOption(":demux=avformat");
            session.media.AddOption(":no-sub-autodetect-file");
            if (silent || canvas) session.media.AddOption(":no-audio");
            if (!session.player.Play(session.media)) throw new InvalidDataException(UiText.Get("chats.video.openFailed"));
            return session;
        }
        catch { session.LogNativeErrors(); session.DisposeCore(); throw; }
        });
    }
    internal void LogPlaybackFailure()
    {
        if (Interlocked.Exchange(ref failureLogged, 1) != 0) return;
        var state = Snapshot();
        Pookie.Logging.AppLog.For("Pookie.Video").Write(
            preview ? Serilog.Events.LogEventLevel.Debug : Serilog.Events.LogEventLevel.Error,
            "Не удалось прочитать видео: ошибка декодера={DecoderFailed}; конец потока={Ended}; время={Time}",
            state.Failed, state.Ended, state.Time);
        LogNativeErrors();
    }

    private void LogNativeErrors()
    {
        (string Module, string Reason)[] details;
        lock (diagnosticSync) details = nativeErrors.ToArray();
        foreach (var (module, reason) in details)
            Pookie.Logging.AppLog.For("Pookie.Video").Write(
                preview ? Serilog.Events.LogEventLevel.Debug : Serilog.Events.LogEventLevel.Error,
                "libVLC [{Module}]: {Reason}", module, reason);
    }
    private uint Configure(ref nint opaque, nint chroma, ref uint sourceWidth, ref uint sourceHeight, ref uint pitches, ref uint lines)
    {
        try
        {
            if (sourceWidth is 0 or > 32768 || sourceHeight is 0 or > 32768) return 0;
            if (canvas && (Math.Max(sourceWidth, sourceHeight) > 3840 || Math.Min(sourceWidth, sourceHeight) > 2160)) return 0;
            // The cover crops a square from the same frame used by the blurred backdrop.
            var scale = canvas
                ? Math.Min(1, Math.Min(400d / Math.Min(sourceWidth, sourceHeight), 720d / Math.Max(sourceWidth, sourceHeight)))
                : Math.Min(1, Math.Min((preview ? 380d : 1920d) / sourceWidth, (preview ? 380d : 1080d) / sourceHeight));
            lock (frameSync)
            {
                // Stop can finish a pending format negotiation. Keep callbacks
                // valid until the native player has stopped and been released.
                if (plane != null) NativeMemory.AlignedFree(plane);
                naturalWidth = (int)sourceWidth; naturalHeight = (int)sourceHeight;
                width = Math.Max(1, (int)(sourceWidth * scale)); height = Math.Max(1, (int)(sourceHeight * scale));
                pitch = (width * 4 + 31) & ~31;
                var rows = (height + 31) & ~31;
                plane = NativeMemory.AlignedAlloc((nuint)(pitch * rows), 32);
                if (plane == null) return 0;
                new Span<byte>(plane, pitch * rows).Clear();
                Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
                sourceWidth = (uint)width; sourceHeight = (uint)height; pitches = (uint)pitch; lines = (uint)rows;
                return 1;
            }
        }
        catch { return 0; } // Never unwind a managed exception through a native decoder callback.
    }
    private nint Lock(nint opaque, nint planes)
    { Monitor.Enter(frameSync); Marshal.WriteIntPtr(planes, (nint)plane); return 0; }
    private void Unlock(nint opaque, nint picture, nint planes) => Monitor.Exit(frameSync);
    private void Display(nint opaque, nint picture)
    {
        Interlocked.Increment(ref frameVersion);
        try { FrameReady?.Invoke(); }
        catch { } // The UI dispatcher may already be shutting down.
    }
    internal bool CopyFrame(ref WriteableBitmap? bitmap, ref long version)
    {
        // A busy decoder will signal another frame. Never block a player animation on a copy.
        if (canvas)
        {
            if (!Monitor.TryEnter(frameSync)) return false;
        }
        else Monitor.Enter(frameSync);
        try
        {
            var next = Interlocked.Read(ref frameVersion);
            if (disposed || plane == null || version == next || next == 0) return false;
            if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
            { bitmap?.Dispose(); bitmap = new WriteableBitmap(width, height, clear: false, hasAlpha: false); }
            using var write = bitmap.LockForWrite();
            var pixels = write.PixelsBgra32;
            for (var row = 0; row < height; row++)
            {
                var target = pixels.Slice(row * width * 4, width * 4);
                new ReadOnlySpan<byte>((byte*)plane + row * pitch, width * 4).CopyTo(target);
            }
            version = next; return true;
        }
        finally { Monitor.Exit(frameSync); }
    }
    internal (long Time, long Length, bool Playing, bool Failed, bool Ended) Snapshot()
    {
        lock (nativeSync)
            return player == null || disposed ? default : (player.Time, player.Length, player.IsPlaying, player.State == VLCState.Error, player.State == VLCState.Ended);
    }
    internal ImageSource? Poster()
    {
        lock (frameSync)
        {
            if (disposed || plane == null || Interlocked.Read(ref frameVersion) == 0) return null;
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++) new ReadOnlySpan<byte>((byte*)plane + y * pitch, width * 4).CopyTo(pixels.AsSpan(y * width * 4, width * 4));
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return ImageSource.FromBgraPixels(width, height, pixels);
        }
    }
    internal ChatVideoInfo? PreviewInfo()
    {
        var duration = Snapshot().Length;
        lock (frameSync)
        {
            if (disposed || plane == null || Interlocked.Read(ref frameVersion) == 0) return null;
            var scale = Math.Min(32d / width, 32d / height);
            var tw = Math.Max(1, (int)(width * scale)); var th = Math.Max(1, (int)(height * scale));
            var pixels = new byte[tw * th * 4];
            for (var y = 0; y < th; y++) for (var x = 0; x < tw; x++)
            {
                new ReadOnlySpan<byte>((byte*)plane + (y * height / th) * pitch + (x * width / tw) * 4, 4).CopyTo(pixels.AsSpan((y * tw + x) * 4, 4));
                pixels[(y * tw + x) * 4 + 3] = 255;
            }
            return new(naturalWidth, naturalHeight, Math.Clamp(duration, 0, 86400000), tw, th, pixels);
        }
    }
    internal Task SetPausedAsync(bool paused) => Task.Run(() =>
    {
        lock (nativeSync)
        {
            if (disposed || player == null) return;
            if (!paused && player.State == VLCState.Ended) { player.Stop(); player.Play(media!); }
            else player.SetPause(paused);
        }
    });
    internal Task ToggleAsync() => Task.Run(() =>
    {
        lock (nativeSync)
        {
            if (disposed || player == null) return;
            if (player.State == VLCState.Ended) { player.Stop(); player.Play(media!); }
            else player.SetPause(player.IsPlaying);
        }
    });
    internal void Seek(double fraction) { lock (nativeSync) { if (!disposed && player?.IsSeekable == true) player.Position = (float)Math.Clamp(fraction, 0, 1); } }
    internal void Volume(int volume) { lock (nativeSync) { if (!disposed && player != null) player.Volume = Math.Clamp(volume, 0, 100); } }
    internal bool Rate(double rate) { lock (nativeSync) return !disposed && player != null && player.SetRate((float)Math.Clamp(rate, .25, 2)) == 0; }
    internal (int Volume, double Rate) PlaybackSettings() { lock (nativeSync) return player == null || disposed ? default : (player.Volume, player.Rate); }
    internal void Mute(bool muted) { lock (nativeSync) { if (!disposed && player != null) player.Mute = muted; } }
    /// <inheritdoc/>
    public ValueTask DisposeAsync() => new(Task.Run(DisposeCore));
    private void DisposeCore()
    {
        lock (nativeSync)
        {
            if (disposed) return;
            lock (frameSync) disposed = true;
            try { player?.Stop(); }
            finally
            {
                player?.Dispose(); player = null; media?.Dispose(); input?.Dispose(); stream?.Dispose(); vlc?.Dispose();
                lock (frameSync) { if (plane != null) NativeMemory.AlignedFree(plane); plane = null; }
                if (!canvas) CryptographicOperations.ZeroMemory(bytes);
                GC.KeepAlive(setup); GC.KeepAlive(videoLock); GC.KeepAlive(videoUnlock); GC.KeepAlive(display);
            }
        }
    }
}
