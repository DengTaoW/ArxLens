using ArxLens.Services;
using ArxLens.ViewModels;
using Microsoft.Win32;
using System.Windows;

namespace ArxLens;

public partial class SdkManager : Window
{
    private readonly CatalogEditor editor;
    public SdkCatalog? Result { get; private set; }

    public SdkManager(SdkCatalog source)
    {
        InitializeComponent();
        DataContext = editor = new CatalogEditor(source);
    }

    private void Edit(Action action)
    {
        try
        {
            action();
            if (editor.Selected != null) Entries.ScrollIntoView(editor.Selected);
        }
        catch (ArgumentException ex) { MessageBox.Show(this, ex.Message, "管理 SDK"); }
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择 ObjectARX SDK 根目录" };
        if (picker.ShowDialog(this) == true) Edit(() => editor.Add(picker.FolderName));
    }

    private void Rename(object sender, RoutedEventArgs e) => Edit(editor.Rename);
    private void Remove(object sender, RoutedEventArgs e) => Edit(editor.Remove);
    private void Apply(object sender, RoutedEventArgs e)
    {
        Edit(() => Result = editor.Apply());
        if (Result != null) DialogResult = true;
    }
}
