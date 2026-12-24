using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace MaysaPad;

internal static partial class Verification
{
    // Route WPF events on the off-screen window. Do not move the desktop pointer
    // or send input to another application.
    static bool RouteMouse(UIElement target,RoutedEvent route,MouseButton button=MouseButton.Left)
    {
        var ev=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,button){RoutedEvent=route};
        target.RaiseEvent(ev);
        return ev.Handled;
    }
    static void ClickBackground(UIElement target,MouseButton button=MouseButton.Left)
    {
        Assert(!RouteMouse(target,Mouse.PreviewMouseDownEvent,button),"Do not consume background clicks");
        RouteMouse(target,Mouse.MouseDownEvent,button);
        if (!RouteMouse(target,Mouse.PreviewMouseUpEvent,button)) RouteMouse(target,Mouse.MouseUpEvent,button);
    }

    static async Task SearchBackgroundChecks(MainWindow w)
    {
        var query=w.Search;
        var selection=w.Rows.SelectedItem;
        Assert(w.ClipShortcutsSuspended,"Typing suspends clip shortcuts");
        var gap=w.Favorites.TranslatePoint(new Point(w.Favorites.ActualWidth+12,w.Favorites.ActualHeight/2),w.Surface);
        var toolbar=(UIElement)w.Surface.InputHitTest(gap);
        ClickBackground(toolbar);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(!query.IsKeyboardFocusWithin && !query.IsFocused && FocusManager.GetFocusedElement(w)!=query &&
            w.SearchHint.IsVisible && !w.ClipShortcutsSuspended && w.Rows.SelectedItem==selection,
            "Clicking the toolbar gap releases both kinds of focus and restores the prompt");
        Render(w.SearchBox,"search-after-click",w.Background);

        Assert(w.Surface.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
            w.Surface.IsKeyboardFocusWithin && !w.Surface.IsKeyboardFocused,"Tab resumes in the window");
        KeyDown((UIElement)Keyboard.FocusedElement,Key.F,ModifierKeys.Control);
        query.Text="COUN";
        query.Select(1,2);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(!RouteMouse(query,Mouse.PreviewMouseDownEvent) && query.IsKeyboardFocused && query.SelectionLength==2,
            "Do not consume text selection");
        Assert(!RouteMouse(w.ClearQuery,Mouse.PreviewMouseDownEvent) && query.IsKeyboardFocused,
            "The clear button belongs to the editor");
        Assert(!RouteMouse(w.PreviewButton,Mouse.PreviewMouseDownEvent) && query.IsKeyboardFocused,
            "Interactive controls handle their own focus");
        var result=w.Rows.SelectedItem;
        var blank=w.Rows.TranslatePoint(new Point(22,w.Rows.ActualHeight-12),w.Surface);
        var below=(UIElement)w.Surface.InputHitTest(blank);
        ClickBackground(below);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(!query.IsFocused && !query.IsKeyboardFocusWithin && !w.ClipShortcutsSuspended &&
            query.Text=="COUN" && !w.SearchHint.IsVisible && w.ClearQuery.IsVisible &&
            w.Rows.Items.Count==1 && w.Rows.SelectedItem==result && !w.StopButton.IsEnabled,
            "Clicking below results preserves the filter and selection without playing audio");
        Render(w.SearchBox,"search-filter-unfocused",w.Background);

        Press(w.PauseButton);
        Press(w.ClearQuery);
        Assert(query.IsKeyboardFocused && w.Rows.SelectedItem==selection,"Clear restores selection and focus");
        ClickBackground(w.ClipTitle,MouseButton.Right);
        Assert(!query.IsFocused && w.ClipShortcutsSuspended,"Leaving search respects an explicit pause");
        Press(w.PauseButton);
        Assert(!w.ClipShortcutsSuspended,"Manual resume remains available");
        KeyDown(w.Surface,Key.Escape);
        var icon=w.SearchBox.TranslatePoint(new Point(16,w.SearchBox.ActualHeight/2),w.Surface);
        RouteMouse((UIElement)w.Surface.InputHitTest(icon),Mouse.PreviewMouseDownEvent);
        Assert(query.IsKeyboardFocused && w.ClipShortcutsSuspended && !w.SearchHint.IsVisible,
            "Clicking the magnifier restores search focus");
        Report("PASS Search background clicks, keyboard and logical focus, prompt, filter, selection and shortcut suspension");
    }
}
