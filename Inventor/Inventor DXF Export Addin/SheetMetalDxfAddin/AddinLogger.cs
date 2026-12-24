using System.Globalization;
using System.Text;

namespace SheetMetalDxfAddin;

/// <summary>
/// Thread-safe append logger writing to %APPDATA%\SheetMetalDxfAddin\addin.log.
/// </summary>
public static class AddinLogger
{
    private static readonly object SyncLock = new();

    public static string AppDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SheetMetalDxfAddin");

    public static string LogFilePath => Path.Combine(AppDataFolder, "addin.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        string full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}";
        Write("ERROR", full);
    }

    public static void LogExportSummary(string partName, string outputPath, DxfProcessResult result)
    {
        string warnings = result.BuildWarningsSummary();
        string warnPart = string.IsNullOrEmpty(warnings) ? "" : $" | Warnings: {warnings}";
        string msg = string.Format(
            CultureInfo.InvariantCulture,
            "Exported '{0}' -> '{1}' | Flat: {2:0.##} x {3:0.##} mm | Pierces: {4}, CutLen: {5:0.#} mm | Bends: {6}, Notches: {7}, Polylines: {8}, GapsClosed: {9}, SkippedEndpoints: {10}{11}",
            partName,
            outputPath,
            result.PartWidthMm,
            result.PartHeightMm,
            result.PierceCount,
            result.TotalCutLengthMm,
            result.BendLinesFound,
            result.NotchesCut,
            result.PolylinesEmitted,
            result.GapsClosed,
            result.SkippedEndpoints,
            warnPart);
        Info(msg);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (SyncLock)
            {
                Directory.CreateDirectory(AppDataFolder);
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                string line = $"[{timestamp}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Never crash Inventor due to logging I/O issues.
        }
    }
}
