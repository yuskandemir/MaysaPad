using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace MaysaPad;

public partial class MainWindow
{
    internal bool ClipShortcutsSuspended=>paused || Overlay || Search.IsKeyboardFocusWithin || Search.ContextMenu?.IsOpen==true;

    // WPF leaves both the caret and logical focus in an editor on a background
    // click. Park focus inside the current layer without activating a list row,
    // changing the selection or inserting an extra stop in the Tab order.
    void ReleaseInputOnBackground(MouseButtonEventArgs e)
    {
        if (Touring || e.ChangedButton is not (MouseButton.Left or MouseButton.Right) ||
            e.OriginalSource is not Visual hit) return;

        UIElement surface;
        if (!Overlay && Search.IsKeyboardFocusWithin) surface=Surface;
        else if (DrawerLayer.IsVisible && DrawerLayer.IsHitTestVisible && Drawer.Child switch {
            EditWindow edit=>edit.ClipName.IsKeyboardFocusWithin || edit.Shortcut.IsKeyboardFocusWithin,
            SettingsWindow prefs=>prefs.StopShortcut.IsKeyboardFocusWithin || prefs.PanicShortcut.IsKeyboardFocusWithin,
            _=>false
        }) surface=Drawer;
        else return;

        for (DependencyObject? node=hit; node!=null; node=VisualTreeHelper.GetParent(node))
        {
            if (node==surface) {surface.Focus();return;}
            // Let the clicked control handle selection, dragging and focus.
            // Rows itself covers the blank space below the last clip.
            if (node==SearchBox || node==AuditionArea ||
                node is ButtonBase or TextBoxBase or ListBoxItem or RangeBase or ComboBox) return;
        }
    }

    void ConnectTextMenu(TextBox editor)
    {
        var menu=editor.ContextMenu;
        if(menu==null)return;
        var paste=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Tag,"paste"));
        // WPF's built-in Paste.CanExecute obtains the clipboard data object on
        // each command refresh. A busy or inaccessible clipboard must not bring
        // down an otherwise unrelated context menu.
        menu.Opened+=(_,_)=>{
            try {paste.IsEnabled=!editor.IsReadOnly && Clipboard.ContainsText();}
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException){
                paste.IsEnabled=false;
            }
            if(editor==Search)BindReport();
        };
        menu.Closed+=(_,_)=>{
            if(editor==Search)Dispatcher.BeginInvoke(()=>{if(!closed)BindReport();});
        };
        paste.Click+=(_,_)=>{
            if(editor.IsReadOnly)return;
            try {editor.Focus();editor.Paste();}
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException){
                Notify(Strings.Get("ClipboardUnavailable"),true);
            }
        };
    }

    Clip? selectionAnchor;
    Clip? lastVisible;
    static string FoldI(string s)=>s.Replace('ı','i').Replace('İ','I');
    static bool Match(string name,string query) => query.Length==0 ||
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(FoldI(name),FoldI(query),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)>=0;

    void FocusSearchFromSurface(object sender,MouseButtonEventArgs e)
    {
        // Let TextBox handle dragging the selection and double clicks on a word.
        if (e.OriginalSource is not Visual hit || hit==Search || Search.IsAncestorOf(hit) ||
            hit==ClearQuery || ClearQuery.IsAncestorOf(hit)) return;
        Search.Focus();
        e.Handled=true;
    }
    void ClearSearch(object sender,RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
    }
    void FocusResult()
    {
        if (Rows.SelectedItem is not Clip c) { AllClips.Focus();return; }
        selectionAnchor=c;
        Rows.ScrollIntoView(c);
        Rows.UpdateLayout();
        if (Rows.ItemContainerGenerator.ContainerFromItem(c) is ListBoxItem row) row.Focus();
        else Rows.Focus();
    }
    void EmptyActionClick(object sender,RoutedEventArgs e)
    {
        if (clips.Count==0) {AddClick(sender,e);return;}
        if (Search.Text.Trim().Length>0) ClearSearch(sender,e);
        else { TabClick(AllClips,e); FocusResult(); }
    }
    void SetEmptyView(bool empty,bool searching)
    {
        bool noLibrary=clips.Count==0;
        Rows.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
        EmptyState.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        Display.Visibility=Transport.Visibility=noLibrary?Visibility.Collapsed:Visibility.Visible;
        LibraryIllustration.Visibility=noLibrary?Visibility.Visible:Visibility.Collapsed;
        EmptyIcon.Visibility=noLibrary?Visibility.Collapsed:Visibility.Visible;
        if(empty) {
            EmptyIcon.Data=(Geometry)FindResource(searching?"ISearch":"IStar");
            Empty.Text=noLibrary?Strings.Get("DropHere"):searching?
                (fav?Strings.Get("NoFavoriteMatch"):Strings.Get("NoClipMatch")):Strings.Get("NoFavorites");
            EmptyAction.Content=noLibrary?Strings.Get("ChooseFiles"):searching?Strings.Get("ClearSearch"):Strings.Get("ShowAllClips");
        }
        Fit();
    }
    void UpdateActions(bool on)
    {
        // Keep both transport controls stationary. Accent the action available now.
        PreviewButton.Background=SendButton.Background=(Brush)FindResource("KeyFace");
        PreviewButton.Foreground=SendButton.Foreground=(Brush)FindResource("Fg");
        var active=on?SendButton:PreviewButton;
        active.Foreground=Color("#291308");
        active.Background=(Brush)FindResource("KeyFaceAccent");
        SendButton.ToolTip=on?Strings.Get("SendWithMic"):SendUnavailable;
    }
}
