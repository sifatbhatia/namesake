using Microsoft.UI.Xaml;
using Windows.Graphics;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using Namesake.App.Services;
using Namesake.Core;

namespace Namesake.App.Views;

/// <summary>
/// Namesake's one real window. Single instance — opening it again brings the
/// same window forward, the way a tray utility should behave.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private static SettingsWindow? _instance;

    private bool _loading = true;

    public static void ShowOrActivate()
    {
        if (_instance != null)
        {
            try
            {
                _instance.AppWindow.Show(true);
                return;
            }
            catch
            {
                _instance = null;
            }
        }
        _instance = new SettingsWindow();
        _instance.Closed += (_, _) => _instance = null;
        _instance.Activate();
    }

    public SettingsWindow()
    {
        InitializeComponent();

        Title = "Namesake";
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.ResizeClient(new SizeInt32(620, 780));

        LoadSettings();
    }

    private void LoadSettings()
    {
        _loading = true;
        var s = SettingsService.Instance.Current;

        FolderLabel.Text = s.SaveFolder;
        AutoCopyToggle.IsOn = s.AutoCopy;
        CardToggle.IsOn = s.ShowCard;
        OcrToggle.IsOn = s.OcrNaming;
        AiToggle.IsOn = s.AiNamingEnabled;
        AiImageToggle.IsOn = s.AiSendImage;

        foreach (ComboBoxItem item in StylePicker.Items)
            item.IsEnabled = true;
        StylePicker.SelectedIndex = s.NamingStyle == NamingStyle.Dated ? 1 : 0;

        ProviderPicker.SelectedIndex = s.AiProvider switch
        {
            "anthropic" => 1,
            "gemini" => 2,
            _ => 0,
        };
        UpdateKeyState();

        _ = LoadStartupState();
        _loading = false;
    }

    private async Task LoadStartupState()
    {
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync("NamesakeStartup");
            StartupToggle.IsOn = task.State is Windows.ApplicationModel.StartupTaskState.Enabled
                                              or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        catch
        {
            StartupToggle.IsEnabled = false;
        }
    }

    private void UpdateKeyState()
    {
        var provider = SelectedProvider();
        KeyState.Text = VaultService.HasKey(provider) ? "a key is stored in the Windows vault" : "no key yet";
    }

    private string SelectedProvider() =>
        (ProviderPicker.SelectedItem as ComboBoxItem)?.Tag as string ?? "openai";

    private void Setting_Toggled(object sender, object args)
    {
        if (_loading) return;
        var s = SettingsService.Instance.Current;
        s.AutoCopy = AutoCopyToggle.IsOn;
        s.ShowCard = CardToggle.IsOn;
        s.OcrNaming = OcrToggle.IsOn;
        s.AiNamingEnabled = AiToggle.IsOn;
        s.AiSendImage = AiImageToggle.IsOn;
        s.NamingStyle = StylePicker.SelectedIndex == 1 ? NamingStyle.Dated : NamingStyle.Clean;
        SettingsService.Instance.Save();
    }

    private void Provider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        SettingsService.Instance.Current.AiProvider = SelectedProvider();
        SettingsService.Instance.Save();
        UpdateKeyState();
    }

    private async void PickFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        WinRT.Interop.InitializeWithWindow.Initialize(picker,
            WinRT.Interop.WindowNative.GetWindowHandle(this));
        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return;
        SettingsService.Instance.Current.SaveFolder = folder.Path;
        SettingsService.Instance.Save();
        FolderLabel.Text = folder.Path;
    }

    private async void SetKey_Click(object sender, RoutedEventArgs e)
    {
        var provider = SelectedProvider();
        var box = new TextBox { PlaceholderText = "paste the key — it goes straight to the Windows vault" };
        var dialog = new ContentDialog
        {
            Title = $"{(ProviderPicker.SelectedItem as ComboBoxItem)?.Content} key",
            Content = box,
            PrimaryButtonText = "save",
            CloseButtonText = "cancel",
            XamlRoot = Content.XamlRoot,
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        var key = box.Text.Trim();
        if (key.Length == 0)
        {
            VaultService.RemoveKey(provider);
        }
        else
        {
            VaultService.SetKey(provider, key);
        }
        UpdateKeyState();
    }

    private async void Startup_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync("NamesakeStartup");
            if (StartupToggle.IsOn)
            {
                var state = await task.RequestEnableAsync();
                if (state != Windows.ApplicationModel.StartupTaskState.Enabled)
                    StartupToggle.IsOn = false;
            }
            else
            {
                task.Disable();
            }
        }
        catch
        {
        }
    }
}
