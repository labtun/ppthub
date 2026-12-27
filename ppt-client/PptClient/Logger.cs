using System.Diagnostics;
using System.Text;

namespace PptClient;

public static class Logger
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
            .Append(" [").Append(level).Append("] ")
            .Append(message);
        if (ex != null)
        {
            line.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
            line.AppendLine().Append(ex.StackTrace);
        }
        var text = line.ToString();
        Debug.WriteLine(text);
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppConfig.LogDir);
                File.AppendAllText(Path.Combine(AppConfig.LogDir, $"client-{DateTime.Now:yyyyMMdd}.log"), text + Environment.NewLine);
            }
        }
        catch
        {
            // 日志失败不能影响主流程。
        }
    }
}
