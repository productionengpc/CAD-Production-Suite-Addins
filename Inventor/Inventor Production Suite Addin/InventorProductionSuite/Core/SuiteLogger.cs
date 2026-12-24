using System.Text;

namespace InventorProductionSuite.Core;

public static class SuiteLogger
{
    private static readonly object SyncLock = new();

    public static string AppDataDirectory
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "InventorProductionSuite");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogFilePath => Path.Combine(AppDataDirectory, "production_suite.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        string full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";
        Write("ERROR", full);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (SyncLock)
            {
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Never crash Inventor over logging.
        }
    }
}
