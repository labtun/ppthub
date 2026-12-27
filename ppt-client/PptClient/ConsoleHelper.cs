using System.Runtime.InteropServices;
using System.Text;

namespace PptClient;

public static class ConsoleHelper
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    public static void Attach()
    {
        if (!AttachConsole(AttachParentProcess))
        {
            AllocConsole();
        }
        try
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), Encoding.UTF8) { AutoFlush = true };
            Console.SetOut(stdout);
            var stderr = new StreamWriter(Console.OpenStandardError(), Encoding.UTF8) { AutoFlush = true };
            Console.SetError(stderr);
        }
        catch
        {
            // ignore
        }
    }
}
