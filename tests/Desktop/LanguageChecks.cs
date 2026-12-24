using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MaysaPad;

internal static partial class Verification
{
    static async Task LanguageChecks(string folder)
    {
        var english=Strings.Entries(false).Cast<DictionaryEntry>().ToDictionary(x=>(string)x.Key,x=>(string)x.Value!);
        var turkish=Strings.Entries(true).Cast<DictionaryEntry>().ToDictionary(x=>(string)x.Key,x=>(string)x.Value!);
        Assert(english.Count>300 && english.Keys.ToHashSet().SetEquals(turkish.Keys),"The locales must have identical keys");
        foreach(var key in english.Keys)
        {
            Assert(!string.IsNullOrWhiteSpace(turkish[key]) && !string.IsNullOrWhiteSpace(english[key]),"Empty "+key);
            Assert(System.Text.CompositeFormat.Parse(english[key]).MinimumArgumentCount==
                   System.Text.CompositeFormat.Parse(turkish[key]).MinimumArgumentCount,"Format "+key);
        }
        Report($"PASS {english.Count} English and Turkish resources with matching format parameters");
        var root=Path.Combine(folder,"Language");
        var initialCulture=CultureInfo.CurrentCulture;
        var initialUiCulture=CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("tr-TR");
            CultureInfo.CurrentUICulture=CultureInfo.CurrentCulture;
            var window=TourWindow(root,false);
            await Settle(480);
            void Check(bool tr)
            {
                window.UpdateLayout();
                Assert(Strings.Code==(tr?"tr":"en"),"Language code");
                var exitPrompt=new ExitDialog(false);
                try
                {
                    Assert(window.Language==Strings.Language && exitPrompt.Language==Strings.Language,
                        "The main window and the exit prompt expose the current screen reader language");
                }
                finally { exitPrompt.Close(); }
                Assert(window.AllClips.Content.ToString()==Strings.Get("Clips"),"Tab translation");
                Assert(window.SearchHint.Text==Strings.Get("Search") &&
                    AutomationProperties.GetName(window.Search)==Strings.Get("Search"),"Search accessibility");
                Assert(window.PowerText.Text==Strings.Get("StartMix"),"Start action "+window.PowerText.Text);
                Assert(window.Clock.Text==Strings.Get("StartTime"),"Clock "+window.Clock.Text);
                Assert(window.GainValue.Text==Strings.Percent(80),"Volume "+window.GainValue.Text);
                Assert(window.ClipTitle.Text==Strings.Get("Countdown"),"Factory clip "+window.ClipTitle.Text);
                Assert(((Clip)window.Rows.Items[1]).Name==Strings.Get("LevelUp"),"Second factory clip");
                Assert(((Clip)window.Rows.Items[2]).Name==Strings.Get("Notification"),"Third factory clip");
                Assert(MainWindow.PickerFilter.StartsWith(Strings.Get("AudioVideoFilter")),"Picker labels");
                Assert(window.Search.ContextMenu!.Items.OfType<MenuItem>().Any(x=>x.Header?.ToString()==Strings.Get("Copy")),"Context menu");
                using var tray=window.CreateTrayMenu();
                Assert(tray.Items[3].Text==Strings.Get("QuitApp"),"Tray menu");
                Assert(window.SilentTour,"Language change must not start the microphone or playback");
            }
            async Task<SettingsWindow> Open()
            {
                window.UseDemoDevices();
                Press(window.PrefsButton);
                await Settle(310);
                var panel=(SettingsWindow)window.Drawer.Child;
                panel.TourDeviceCase("normal");
                window.UpdateLayout();
                Assert((string)panel.LanguageChoice.SelectedValue==Strings.Code,"Saved choice");
                Assert(panel.LanguageChoice.ActualWidth>80 && panel.SaveButton.IsEnabled,"Usable language selector");
                if(window.Height<=470)
                {
                    var original=VisualTreeHelper.GetDpi(window);
                    foreach(double scale in new[]{1d,1.25,1.50,1.75,2})
                    {
                        VisualTreeHelper.SetRootDpi(window,new DpiScale(scale,scale));
                        window.InvalidateMeasure();
                        window.UpdateLayout();
                        foreach(var label in new[]{panel.MicLabel,panel.CableLabel,panel.MonitorDeviceLabel})
                        {
                            var width=new FormattedText(label.Text,Strings.Culture,FlowDirection.LeftToRight,
                                new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),
                                label.FontSize,label.Foreground,scale).WidthIncludingTrailingWhitespace;
                            Assert(label.ActualWidth>=width+5,$"Compact label clipped at {scale}x: {label.Text}");
                        }
                        Capture(window,$"devices-{Strings.Code}-{scale*100:0}");
                    }
                    VisualTreeHelper.SetRootDpi(window,original);
                    window.InvalidateMeasure();
                    window.UpdateLayout();
                }
                return panel;
            }
            Check(false);
            Assert(window.AllClips.Content.ToString()=="Clips" && window.PowerText.Text=="Start mixing","Independent English default");
            Capture(window,"library-en");
            var p=await Open();
            Capture(window,"devices-en");
            p.LanguageChoice.SelectedValue="tr";
            Press(FindAction(p,Strings.Get("Cancel")));
            await Settle(260);
            Check(false);
            p=await Open();
            p.LanguageChoice.SelectedValue="tr";
            Press(p.SaveButton);
            await Settle(330);
            Check(true);
            Assert(window.PowerText.Text==turkish["StartMix"],"Live Turkish");
            Capture(window,"library-tr");
            window.Search.Text="BILDIRIM";
            Assert(window.Rows.Items.Count==1 && ((Clip)window.Rows.Items[0]).Name==turkish["Notification"],"ASCII search in Turkish");
            window.Search.Clear();
            window.Guide.TestMotion=false;
            window.UseDemoDevices();
            window.StartTour();
            Assert(window.Guide.NextText.Text==turkish["GetStarted"],"Translated welcome action");
            for(int step=1;step<=TourView.LastStep;step++)
            {
                Press(window.Guide.Next);
                window.UpdateLayout();
                Assert(window.Guide.Step==step && window.Guide.NextText.Text==turkish[step==TourView.LastStep?"Finish":"Next"],"Turkish tour "+step);
            }
            Press(window.Guide.Next);
            Assert(window.SilentTour,"Translated tour remains silent");
            Report("PASS Turkish search and all translated quick tour steps");
            window.Close();
            window=TourWindow(root,false);
            await Settle(300);
            Check(true);
            window.Width=740; window.Height=470;
            p=await Open();
            Capture(window,"devices-tr-small");
            p.LanguageChoice.SelectedValue="en";
            Press(p.SaveButton);
            await Settle(310);
            Check(false);
            Capture(window,"library-en-small");
            p=await Open();
            Assert(p.LanguageChoice.IsEnabled,"English after switching back");
            Press(FindAction(p,Strings.Get("Cancel")));
            await Settle(270);
            Report("PASS compact English and Turkish device labels at 100 to 200 percent scale");
            window.Close();
            window=TourWindow(root,false);
            await Settle(320);
            Check(false);
            window.Close();
            Report("PASS English default on Turkish Windows settings, cancel, two live switches and two cold window opens");
            using (var library=new Library(root))
            {
                var renamed=library.Load()[1];
                renamed.Name="My own clip";
                renamed.Favorite=true;
                renamed.Hotkey="Alt+F8";
                library.Save(renamed);
                var untouched=library.Load()[0];
                untouched.Name=turkish["Countdown"];
                library.Save(untouched);
            }
            // Model a prior version where the language preference did not exist.
            using(var c=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder {
                DataSource=Path.Combine(root,"MaysaPad.db"),Pooling=false
            }.ToString()))
            {
                c.Open();
                using var command=c.CreateCommand();
                command.CommandText="UPDATE prefs SET data='{}' WHERE id=1";
                command.ExecuteNonQuery();
            }
            window=TourWindow(root,false);
            await Settle(330);
            Assert(Strings.Code=="en" && window.ClipTitle.Text=="Countdown","Legacy default");
            var previous=(Clip)window.Rows.Items[1];
            Assert(previous.Name=="My own clip" && previous.Favorite && previous.Hotkey=="Alt+F8","Legacy custom clip");
            var imported=new Clip{File=new string('A',64)+".wav",Name=turkish["Countdown"]};
            Strings.RefreshClip(imported);
            Assert(imported.Name==turkish["Countdown"],"Keep user's file name");
            window.Close();
            Report("PASS legacy preferences, original media IDs, user titles, favorites and shortcuts preserved");
        }
        finally
        {
            Strings.Apply("en");
            CultureInfo.CurrentUICulture=initialUiCulture;
            CultureInfo.CurrentCulture=initialCulture;
        }
    }
}
