using System.Windows;

namespace ProxyWhy;

public interface IUserDialogs
{
    void ShowText(string title, string text);
    void SetClipboard(string text);
    string? PickFolder();
    string? PickSavePath();
}

public sealed class WpfDialogs : IUserDialogs
{
    private readonly Window _owner;

    public WpfDialogs(Window owner) => _owner = owner;

    public void ShowText(string title, string text)
    {
        var window = new PacWindow(title, text) { Owner = _owner };
        window.ShowDialog();
    }

    public void SetClipboard(string text) => Clipboard.SetText(text);

    public string? PickFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Project folder for local git, npm, and pip settings"
        };
        return dialog.ShowDialog(_owner) == true ? dialog.FolderName : null;
    }

    public string? PickSavePath()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Proxwhy report",
            FileName = "proxwhy-report.md",
            Filter = "Markdown (*.md)|*.md|JSON (*.json)|*.json",
            AddExtension = true,
            OverwritePrompt = true
        };
        return dialog.ShowDialog(_owner) == true ? dialog.FileName : null;
    }
}
