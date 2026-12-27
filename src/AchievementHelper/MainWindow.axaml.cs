using AchievementHelper.Localization;
using AchievementHelper.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AchievementHelper;

public sealed partial class MainWindow : Window
{
    private GridLength _gamesWidth;

    public MainWindow()
    {
        InitializeComponent();
        GamesPanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
                FitGamesColumn();
        };
    }

    // The splitter gives the column a fixed width, so hiding the panel alone would leave a gap.
    private void FitGamesColumn()
    {
        var column = Workspace.ColumnDefinitions[0];
        if (GamesPanel.IsVisible)
        {
            column.MinWidth = 230;
            column.Width = _gamesWidth;
        }
        else
        {
            _gamesWidth = column.Width;
            column.MinWidth = 0;
            column.Width = new GridLength(0);
        }
    }

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is not MainViewModel viewModel)
            return;

        try
        {
            await viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            viewModel.ErrorMessage = L.T("Error al inicializar: {0}", ex.Message);
            viewModel.IsSettingsExpanded = true;
        }
    }
}
