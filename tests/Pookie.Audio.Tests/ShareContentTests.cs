using System.Xml.Linq;
using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class ShareContentTests
{
    [Fact]
    public void TrackLinksNormalizeTheSchemeAndRejectOtherHostsAndCredentials()
    {
        Assert.Equal("https://soundcloud.com/artist/song", ShareContent.TrackLink("http://soundcloud.com:8080/artist/song")?.AbsoluteUri);
        Assert.Null(ShareContent.TrackLink("https://user@soundcloud.com/artist/song"));
        Assert.Null(ShareContent.TrackLink("https://soundcloud.com.example.org/artist/song"));
    }

    [Theory]
    [InlineData(false, false, 166)]
    [InlineData(true, false, 450)]
    [InlineData(false, true, 450)]
    public void WidgetKeepsPrivateLinkAndOmitsStartTime(bool visual, bool playlist, int height)
    {
        var url = new Uri("https://soundcloud.com/artist/song/s-example?secret_token=s-example#t=1:20");
        var html = ShareContent.BuildShareEmbed(url, visual, playlist, "#0ABCDF");
        var frame = XElement.Parse(html);
        Assert.Equal(height, (int)frame.Attribute("height")!);
        var source = (string)frame.Attribute("src")!;
        Assert.Contains(Uri.EscapeDataString(url.GetLeftPart(UriPartial.Query)), source);
        Assert.DoesNotContain("%23t", source);
        Assert.Contains("&color=%230abcdf&auto_play=false", source);
        Assert.EndsWith(visual ? "visual=true" : "visual=false", source);
    }

    [Fact]
    public void InvalidColorDoesNotProduceWidgetCode()
    {
        Assert.Empty(ShareContent.BuildShareEmbed(new("https://soundcloud.com/artist/song"), false, false, "#12345g"));
    }

    [Fact]
    public void MessagePreservesDraftAndDoesNotRepeatIdenticalContent()
    {
        const string link = "https://soundcloud.com/artist/song";
        var text = ShareContent.SharedMessageDraft("", "  Listen  ", link);
        Assert.Equal("Listen\n" + link, text);
        Assert.Equal(text, ShareContent.SharedMessageDraft(text, "Listen", link));
        Assert.Equal("draft\n" + text, ShareContent.SharedMessageDraft("draft  ", "Listen", link));
    }
}
