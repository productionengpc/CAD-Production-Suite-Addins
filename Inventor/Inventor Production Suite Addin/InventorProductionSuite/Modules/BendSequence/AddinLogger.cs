using System.Globalization;
using System.Text;

namespace SheetMetalBendSequenceAddin;

/// <summary>
/// Thread-safe append logger writing to %APPDATA%\SheetMetalBendSequenceAddin\addin.log.
/// </summary>
public static class AddinLogger
{
    private static readonly object SyncLock = new();

    public static string AppDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SheetMetalBendSequenceAddin");

    public static string LogFilePath => Path.Combine(AppDataFolder, "addin.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        string full = ex is null
            ? message
            : $"{message} | {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}";
        Write("ERROR", full);
    }

    public static void LogBendPlanSummary(string partName, BendSequencePlan plan, string? drawingPath = null)
    {
        string drawPart = string.IsNullOrEmpty(drawingPath) ? "" : $" | Drawing: '{drawingPath}'";
        string msg = string.Format(
            CultureInfo.InvariantCulture,
            "BendPlan '{0}' | Thickness: {1:0.##} mm | Flat: {2:0.#} x {3:0.#} mm | Bends: {4} ({5} steps) | MaxTonnage: {6:0.#} t | Flips: {7} | Warnings: {8}{9}",
            partName,
            plan.Part.ThicknessMm,
            plan.Part.FlatWidthMm,
            plan.Part.FlatHeightMm,
            plan.Steps.Count,
            plan.TotalOperationSteps,
            plan.MaxStepTonnageMetricTons,
            plan.EstimatedPartFlips,
            plan.Warnings.Count,
            drawPart);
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
