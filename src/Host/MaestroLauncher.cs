using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

static class MaestroLauncher
{
    internal static bool ShouldLaunch(string? mode, Func<bool> hasBus) => mode switch
    {
        "hidmaestro" => true,
        null or "" or "auto" => !hasBus(),
        _ => false
    };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(nint window, string text, string title, uint flags);

    public static void Start()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            !Environment.UserInteractive || Environment.GetEnvironmentVariable("RemoteGameMaestroAutoStart") == "0") return;
        var directory = Path.Combine(AppContext.BaseDirectory, "Maestro");
        var exe = Path.Combine(directory, "MaestroBroker.exe");
        if (!File.Exists(exe) || !ShouldLaunch(Environment.GetEnvironmentVariable("RemoteGameXbox"), XboxPad.BusAvailable)) return;
        try
        {
            using (var existing = new PadPipe(maestro: true))
                if (existing.Ready) return;
            // Local confirmation only, never called from a stream or HTTP request.
            if (MessageBoxW(0, "仮想 Xbox パッド用に MaestroBroker を管理者権限で起動しますか？\n" +
                "HIDMaestro がドライバーの署名・導入・更新を行う場合があります。\n" +
                "信頼できる配布元と保存場所の場合のみ許可してください。\n" + exe,
                "RemoteGame", 0x124) != 6) return; // Yes/No, default No
            using var identity = WindowsIdentity.GetCurrent();
            var sid = identity.User ?? throw new InvalidOperationException();
            using var child = Process.Start(new ProcessStartInfo(exe)
            {
                WorkingDirectory = directory, UseShellExecute = true, Verb = "runas",
                Arguments = $"{sid.Value} --allow-driver-changes {Environment.ProcessId}"
            });
            if (child is null) return;
            for (int i = 0; i < 100 && !child.HasExited; i++)
            {
                using var probe = new PadPipe(maestro: true);
                if (probe.Ready) return;
                Thread.Sleep(100);
            }
            Console.Error.WriteLine("MaestroBroker 未接続。準備完了後に再接続してください。");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine("MaestroBroker を起動できなかったため、ホストのみ起動します。");
        }
    }
}
