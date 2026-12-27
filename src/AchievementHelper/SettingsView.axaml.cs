using AchievementHelper.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace AchievementHelper;

/// <summary>Dialog with the settings, shown over the games.</summary>
public sealed partial class SettingsView : UserControl
{
    private IInputElement? _focusBefore;

    public SettingsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as MainViewModel)?.ToggleSettingsCommand.Execute(null);
    }

    private async void OnModelsOpened(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            await viewModel.LoadAiModelsAsync();
    }

    // The keyboard goes into the dialog when it opens and back to where it was when it closes.
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty || TopLevel.GetTopLevel(this) is not { FocusManager: { } focus })
            return;

        if (IsVisible)
        {
            _focusBefore = focus.GetFocusedElement();
            Dispatcher.UIThread.Post(() => Tabs.Children.OfType<RadioButton>().FirstOrDefault(t => t.IsChecked == true)?.Focus());
        }
        else
        {
            _focusBefore?.Focus();
        }
    }
}
