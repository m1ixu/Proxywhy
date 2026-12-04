namespace ProxyWhy.Core;

public sealed class FileLogger : IAppLogger
{
    private readonly string _directory;
    private readonly long _maxBytes;
    private readonly object _gate = new();

    public FileLogger(string? directory = null, long maxBytes = 256 * 1024)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProxyWhy",
            "logs");
        _maxBytes = maxBytes;
    }

    public string DirectoryPath => _directory;

    public void Info(string message) => Write("INFO", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            var line = $"{DateTimeOffset.Now:O} {level} {CredentialMasker.Mask(message)}";
            if (exception != null)
            {
                line += " " + CredentialMasker.Mask(exception.GetType().Name + ": " + exception.Message);
                if (exception.InnerException != null)
                    line += " inner " + CredentialMasker.Mask(exception.InnerException.GetType().Name + ": " + exception.InnerException.Message);
            }
            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                var path = Path.Combine(_directory, "proxwhy.log");
                if (File.Exists(path) && new FileInfo(path).Length > _maxBytes)
                    Roll(path);
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must not take the app down.
        }
    }

    private void Roll(string path)
    {
        var oldest = Path.Combine(_directory, "proxwhy.2.log");
        var middle = Path.Combine(_directory, "proxwhy.1.log");
        if (File.Exists(oldest))
            File.Delete(oldest);
        if (File.Exists(middle))
            File.Move(middle, oldest);
        File.Move(path, middle);
    }
}
