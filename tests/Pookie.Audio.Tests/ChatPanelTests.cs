using Aprillz.MewUI;
using Pookie.App;
using Pookie.App.Messages;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ChatPanelTests
{
    [Theory]
    [InlineData(-209, false)]
    [InlineData(-208, true)]
    [InlineData(0, true)]
    [InlineData(304, true)]
    [InlineData(305, false)]
    public void GifPickerPreloadsOneRowBeyondTheViewport(double y, bool expected)
    {
        var tile = new Rect(0, y, 94, 104);
        var viewport = new Rect(0, 0, 300, 200);
        Assert.Equal(expected, ChatEmojiController.ShouldLoadPreview(104, tile, viewport));
    }

    [Fact]
    public void UnmeasuredGifTilesDoNotStartDownloads()
    {
        Assert.False(ChatEmojiController.ShouldLoadPreview(0, new(0, 0, 94, 104), new(0, 0, 300, 200)));
    }

    [Fact]
    public void GalleryUsesMediaTypeUnlessTheSenderChoseDocumentMode()
    {
        var photo = new MediaFile("picture", "image/jpeg", 500);
        var video = new MediaFile("clip", "video/mp4", 800);
        Assert.Equal(ChatInfoTab.Photos, ChatInfoController.TabFor(photo));
        Assert.Equal(ChatInfoTab.Video, ChatInfoController.TabFor(video));
        Assert.Equal(ChatInfoTab.Files, ChatInfoController.TabFor(photo with { AsFile = true }));
        Assert.Equal(ChatInfoTab.Files, ChatInfoController.TabFor(video with { AsFile = true }));
        Assert.Equal(ChatInfoTab.Files, ChatInfoController.TabFor(new("audio", "audio/ogg", 100)));
    }
}
