using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Pookie.Localization;
using Pookie.SoundCloud;

namespace Pookie.App;

/// <summary>Provides confirmation prompts and error messages shared by window views.</summary>
internal static class WindowFeedback
{
    internal static async Task<bool> ConfirmAsync(string message, string detail, Window owner) =>
        await MessageBox.PromptAsync(new MessageBoxOptions
        {
            Owner = owner, Title = "Pookie", Message = message, Detail = detail, Icon = PromptIconKind.Question,
            Buttons = [new(UiText.Get("common.yes"), MessageButtonRole.Accept), new(UiText.Get("common.no"), MessageButtonRole.Reject)]
        }) == true;

    internal static string FriendlyError(Exception error) => error is SoundCloudException or InvalidOperationException ? error.Message :
        error is HttpRequestException ? UiText.Get("soundcloud.connection.networkError") : UiText.Get("common.error.retry");
}
