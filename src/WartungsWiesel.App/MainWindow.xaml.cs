using System.Windows;
using System.Windows.Input;
using WartungsWiesel.App.ViewModels;

namespace WartungsWiesel.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    private WindowStyle _savedStyle;
    private ResizeMode _savedResizeMode;
    private WindowState _savedState;
    private Rect _savedBounds;

    public MainWindow()
    {
        InitializeComponent();

        _viewModel = new MainViewModel();
        _viewModel.FullscreenRequested += (_, _) => ToggleFullscreen();
        DataContext = _viewModel;

        Loaded += OnWindowLoaded;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.StartInitialScanAsync();
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _viewModel.IsFullscreen)
        {
            ExitFullscreen();
            e.Handled = true;
        }
    }

    private void ToggleFullscreen()
    {
        if (_viewModel.IsFullscreen)
            ExitFullscreen();
        else
            EnterFullscreen();
    }

    private void EnterFullscreen()
    {
        _savedStyle = WindowStyle;
        _savedResizeMode = ResizeMode;
        _savedState = WindowState;
        _savedBounds = new Rect(Left, Top, Width, Height);

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Normal;
        WindowState = WindowState.Maximized;
        _viewModel.IsFullscreen = true;
    }

    private void ExitFullscreen()
    {
        WindowStyle = _savedStyle == WindowStyle.None ? WindowStyle.SingleBorderWindow : _savedStyle;
        ResizeMode = _savedResizeMode == ResizeMode.NoResize ? ResizeMode.CanResize : _savedResizeMode;
        WindowState = _savedState;

        if (_savedState == WindowState.Normal && _savedBounds.Width > 200 && _savedBounds.Height > 200)
        {
            Left = _savedBounds.Left;
            Top = _savedBounds.Top;
            Width = _savedBounds.Width;
            Height = _savedBounds.Height;
        }

        _viewModel.IsFullscreen = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}
