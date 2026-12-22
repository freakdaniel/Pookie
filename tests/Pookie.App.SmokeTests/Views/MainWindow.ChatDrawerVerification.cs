using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class MainWindow
{
    private async Task VerifyChatDrawerStabilityAsync()
    {
        var nativeDpi = Window.Dpi;
        var nativeSize = Window.WindowSize;
        var peer = _chat.Page.Data.Recipient ?? throw new InvalidOperationException("Drawer fixture needs a selected peer.");
        var avatar = _chat.Page.Identity.Avatar.Source;
        const string readyUrl = "https://i1.sndcdn.com/drawer-ready-fixture.png";
        var readySource = ImageSource.FromBgraPixels(1,1,[120,180,70,255],hasAlpha:false);
        _artwork.Loader.ArtworkRequests[readyUrl] = Task.FromResult<ImageSource?>(readySource);
        _artwork.PlayerPalettes.Add(readySource,Task.FromResult(PlayerPalette.FromArtwork(readySource)));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            _chat.Page.Data.Recipient = peer with { AvatarUrl = readyUrl };
            _chat.Page.Identity.Avatar.Source = readySource;
            var body = _chat.Page.Info.Profile;
            foreach (var requestedWidth in new[] { 1280, 1840, 720 })
            {
                _chat.Page.Info.Close();
                await WaitForLikedLayoutAsync(() => !_chat.Page.Columns.Animating);
                typeof(Window).GetMethod("SetDpi",flags)!.Invoke(Window,[nativeDpi]);
                // This chat-only fixture deliberately exercises the compact
                // mode below the ordinary 760-DIP verification minimum.
                var width=requestedWidth<760 ? requestedWidth : VerificationWindowWidth(requestedWidth);
                Window.WindowSize = WindowSize.Resizable(width,900,minWidth:680,minHeight:600);
                await WaitForLikedLayoutAsync(() => Math.Abs(Window.ClientSize.Width-width)<1);
                foreach (var dpi in new uint[] { 96,110,144,192 })
                {
                    typeof(Window).GetMethod("SetDpi",flags)!.Invoke(Window,[dpi]);
                    Window.PerformLayout();await WaitForLoginFrameAsync();
                    var samples = new List<(double Panel,double Header,double Composer,int Sheen,int Profile)>();
                    void Sample()
                    {
                        if (!_chat.Page.Columns.Animating || _chat.Page.Columns.Reveal is <= .05 or >= .95) return;
                        samples.Add((Math.Round(_chat.Page.Info.Card.ActualWidth*Window.DpiScale,6),
                            Math.Round(_chat.Page.Identity.Card.ActualWidth*Window.DpiScale,6),
                            Math.Round(_chat.Page.Composer.Card.ActualWidth*Window.DpiScale,6),
                            _chat.Page.Info.Card.ReflectionRasterizations,_chat.Page.Info.ProfileBackdrop.Rasterizations));
                    }
                    Window.FrameRendered += Sample;
                    try
                    {
                        _chat.Page.Info.Open();
                        if (!ReferenceEquals(body,_chat.Page.Info.Body) || _chat.Page.Info.PanelTransition.Animating || _chat.Page.Info.MediaTransition.Animating)
                            throw new InvalidOperationException("Opening a closed profile rebuilt its body or animated an empty outgoing section.");
                        await WaitForLikedLayoutAsync(() => !_chat.Page.Columns.Animating && !_chat.Page.Info.ProfileBackdrop.Animating);
                        _chat.Page.Info.Close();
                        await WaitForLikedLayoutAsync(() => !_chat.Page.Columns.Animating);
                    }
                    finally { Window.FrameRendered -= Sample; }
                    if (samples.Count < 2 || samples.Select(s=>s.Panel).Distinct().Count()!=1 ||
                        samples.Select(s=>s.Header).Distinct().Count()!=1 || samples.Select(s=>s.Composer).Distinct().Count()!=1)
                        throw new InvalidOperationException($"Moving chat columns changed physical width at {dpi} DPI/{width} DIP: "+
                            string.Join(';',samples.Select(s=>$"{s.Panel}/{s.Header}/{s.Composer}")));
                    var painted = samples.Where(s=>s.Sheen>0 && s.Profile>0).ToArray();
                    if (painted.Length<2 || painted.Any(s=>s.Sheen!=painted[0].Sheen || s.Profile!=painted[0].Profile))
                        throw new InvalidOperationException($"Drawer recreated its glass/profile rasters while moving at {dpi} DPI/{width} DIP.");
                }
            }
            Console.WriteLine("CHAT_DRAWER_PIXELS_STABLE_OK: opening/closing, overlay/docked/compact, 96/110/144/192 DPI, stable reading widths and retained raster identities");
            typeof(Window).GetMethod("SetDpi",flags)!.Invoke(Window,[nativeDpi]);
            await VerifyChatDrawerRebindingAsync(peer);
        }
        finally
        {
            _chat.Page.Info.Close();
            _chat.Page.Data.Recipient = peer;_chat.Page.Identity.Avatar.Source = avatar;
            _artwork.Loader.ArtworkRequests[readyUrl] = Task.FromResult<ImageSource?>(null);
            typeof(Window).GetMethod("SetDpi",flags)!.Invoke(Window,[nativeDpi]);
            Window.WindowSize = nativeSize;
        }
    }

    private async Task VerifyChatDrawerRebindingAsync(Pookie.SoundCloud.SoundCloudUser peer)
    {
        const string oldUrl="https://i1.sndcdn.com/drawer-old-fixture.png", newUrl="https://i1.sndcdn.com/drawer-new-fixture.png";
        var oldSource=ImageSource.FromBgraPixels(1,1,[20,30,220,255],hasAlpha:false);
        var newSource=ImageSource.FromBgraPixels(1,1,[210,150,20,255],hasAlpha:false);
        var delayed=new TaskCompletionSource<PlayerPalette>(TaskCreationOptions.RunContinuationsAsynchronously);
        var expected=PlayerPalette.FromArtwork(newSource);
        _artwork.Loader.ArtworkRequests[oldUrl]=Task.FromResult<ImageSource?>(oldSource);
        _artwork.Loader.ArtworkRequests[newUrl]=Task.FromResult<ImageSource?>(newSource);
        _artwork.PlayerPalettes.Add(oldSource,delayed.Task);_artwork.PlayerPalettes.Add(newSource,Task.FromResult(expected));
        try
        {
            _chat.Page.Data.Recipient=peer with { AvatarUrl=oldUrl };_chat.Page.Identity.Avatar.Source=oldSource;
            _chat.Page.Info.Open();await WaitForLikedLayoutAsync(()=>!_chat.Page.Columns.Animating);
            var body=_chat.Page.Info.Body;
            _chat.Page.Info.Close();await WaitForLikedLayoutAsync(()=>!_chat.Page.Columns.Animating);
            _chat.Page.Data.Recipient=peer with { AvatarUrl=newUrl,Username="Новая привязка" };_chat.Page.Identity.Avatar.Source=newSource;
            _chat.Page.Info.Open();
            delayed.SetResult(PlayerPalette.FromArtwork(oldSource));
            await WaitForLikedLayoutAsync(()=>!_chat.Page.Columns.Animating && !_chat.Page.Info.ProfileBackdrop.Animating);
            if(!ReferenceEquals(body,_chat.Page.Info.Body) || _chat.Page.Info.ProfileBackdrop.Target!=expected ||
                !ReferenceEquals(_chat.Page.Info.Avatar.Source,newSource) || _chat.Page.Info.UserName.Text!="Новая привязка")
                throw new InvalidOperationException("Late palette from a previous opening overwrote the reused profile body.");
            _chat.Page.Info.Close();await WaitForLikedLayoutAsync(()=>!_chat.Page.Columns.Animating);
            _chat.Page.Info.Reset();
            if(_chat.Page.Info.Avatar.Source!=null || _chat.Page.Info.UserName.Text.Length!=0 || _chat.Page.Info.User!=null || _chat.Page.Info.MediaTransition.Children.Count!=0)
                throw new InvalidOperationException("Reset retained account data in the reusable profile body.");
            Console.WriteLine("CHAT_DRAWER_REBIND_OK: reused body, rejected late palette from the previous opening, account data cleared on reset");
        }
        finally
        {
            delayed.TrySetResult(PlayerPalette.FromArtwork(oldSource));
            _artwork.Loader.ArtworkRequests[oldUrl]=Task.FromResult<ImageSource?>(null);
            _artwork.Loader.ArtworkRequests[newUrl]=Task.FromResult<ImageSource?>(null);
        }
    }
}
