using System.Windows;
using System.Windows.Input;

namespace ProxyWhy;

public partial class PacWindow : ThemedWindow
{
    public PacWindow(string title, string text)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        DataContext = new PacText(text);
        Loaded += (_, _) => ThemeMotion.PlayDialog(Card);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragWindow(e);

    private sealed class PacText(string text)
    {
        public string Text { get; } = text;
    }
}
