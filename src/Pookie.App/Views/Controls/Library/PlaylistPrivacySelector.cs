using Pookie.Localization;
using Aprillz.MewUI.Controls;

namespace Pookie.App;

internal sealed class PlaylistPrivacySelector(Action<bool> select, bool compact = false)
    : SegmentedSelector("globe", UiText.Get("privacy.public"), "lock-simple", UiText.Get("privacy.private"), select, liquidGlass: true, compact: compact)
{
    internal Button Public => First;
    internal Button Private => Second;
}
