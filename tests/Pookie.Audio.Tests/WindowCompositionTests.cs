using System.Reflection;
using Pookie.App;
using Xunit;

namespace Pookie.Audio.Tests;

public sealed class WindowCompositionTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [Fact]
    public void WindowComponentsAndSharedStateHaveNoDependencyCycles()
    {
        var components = typeof(MainWindow).GetFields(Instance).Select(field => field.FieldType).ToHashSet();
        Assert.Contains(typeof(WindowRuntime), components);
        Assert.Contains(typeof(PageNavigation), components);
        var complete = new HashSet<Type>();
        var path = new List<Type>();
        foreach (var component in components) Visit(component);

        void Visit(Type component)
        {
            if (complete.Contains(component)) return;
            Assert.False(path.Contains(component),
                string.Join(" -> ", path.Append(component).Select(type => type.Name)));
            path.Add(component);
            foreach (var field in component.GetFields(Instance))
            {
                var type = field.FieldType;
                if (type.DeclaringType == component && type.Name == "Dependencies")
                {
                    foreach (var input in type.GetProperties())
                        CheckInput(input.PropertyType);
                }
                else CheckInput(type);
            }
            path.RemoveAt(path.Count - 1);
            complete.Add(component);
        }

        void CheckInput(Type type)
        {
            Assert.NotEqual(typeof(MainWindow), type);
            if (components.Contains(type)) Visit(type);
            // A factory returning an entire controller still couples the caller to it.
            foreach (var argument in type.GetGenericArguments()) CheckInput(argument);
        }
    }

    [Fact]
    public void AccountAndNavigationStateAreLocalToOneWindow()
    {
        var account = new WindowAccount(allowPreview: false);
        var other = new WindowAccount(allowPreview: false);
        var navigation = new WindowNavigation();
        var otherNavigation = new WindowNavigation();

        account.SignedIn.Value = true;
        navigation.CurrentPage.Value = Page.Chats;
        navigation.Pagination.RecordFailure("cursor");

        Assert.True(account.CanUseWorkspace);
        Assert.False(other.CanUseWorkspace);
        Assert.True(new WindowAccount(allowPreview: true).CanUseWorkspace);
        Assert.Equal(Page.Home, otherNavigation.CurrentPage.Value);
        Assert.Null(otherNavigation.Pagination.FailedCursor);
    }
}
