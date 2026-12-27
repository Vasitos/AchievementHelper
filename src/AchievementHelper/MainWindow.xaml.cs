using System.Windows;
using AchievementHelper.ViewModels;

namespace AchievementHelper;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"Error al inicializar: {ex.Message}";
            _viewModel.IsSettingsExpanded = true;
        }
    }
}
