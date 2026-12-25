using ArxLens.Services;
using ArxLens.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.IO;

namespace ArxLens;

public partial class MainWindow : Window
{
    private readonly MainViewModel model;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = model = new MainViewModel(new SdkService(), new WindowsDesktop(this),
            new LibraryStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ArxLens", "library.json")));
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.Ready) && model.Ready) Query.Focus();
        };
    }

    private async void Start(object sender, RoutedEventArgs e)
    {
        Loaded -= Start;
        await model.ReloadAsync();
    }

    private void ScrollSelection(object sender, SelectionChangedEventArgs e)
    {
        if (Results.SelectedItem == null) return;
        Results.ScrollIntoView(Results.SelectedItem);
        Details.ScrollToTop();
    }


    private void TryExample(object sender, RoutedEventArgs e)
    {
        model.Tab = 0;
        model.Exact = false;
        model.Query = (string)((Button)sender).Content;
        Query.Focus();
        Query.SelectAll();
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control) model.Star.Execute(null);
        else if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control) model.Tab = 1;
        else if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Query.Focus();
            Query.SelectAll();
            model.Tab = 0;
        }
        else if ((Query.IsKeyboardFocusWithin || Results.IsKeyboardFocusWithin) && e.Key == Key.Enter &&
                 (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)))
            model.CopySelected(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        else if (e.Key == Key.Escape) { model.Tab = 0; model.Query = ""; Query.Focus(); }
        else if (Query.IsKeyboardFocusWithin && Results.Items.Count > 0 && e.Key is Key.Down or Key.Up)
        {
            model.Tab = 0;
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Results.Items.Count - 1);
        }
        else return;
        e.Handled = true;
    }
}




