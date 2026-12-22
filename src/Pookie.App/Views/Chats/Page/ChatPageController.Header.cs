using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed partial class ChatPageController
{
    internal ChatHeaderView Header = null!;

    internal FrameworkElement ChatHeaderButton()
    {
        Header = new(() => { if (app.Page.Value != Page.Chats) app.Run(() => app.Pages.OpenAsync(Page.Chats)); }, shell.NavInk, shell.NavHover);
        app.Page.Changed += RefreshHeader;
        app.SignedIn.Changed += RefreshChatHeaderBadge;
        RefreshHeader();
        RefreshChatHeaderBadge();
        return Header.Button;
    }

    private void RefreshHeader() => Header.Button.SetSelected(app.Page.Value == Page.Chats);

    internal void RefreshChatHeaderBadge() => Header?.UpdateBadge(app.SignedIn.Value ? Data.Unread.TotalBadge : "");
}
