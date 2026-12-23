using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using LumaTray.Services;
using LumaTray.UI;

namespace LumaTray;

internal static class Program
{
    private const string MutexName = "Local\\LumaTray_SingleInstance_Mutex";
    public static uint ShowWindowMessage { get; private set; }
    internal static volatile bool IsCrashExiting;

    [STAThread]
    private static void Main(string[] args)
    {
        ShowWindowMessage = NativeMethods.RegisterWindowMessage("LumaTray_ShowExistingInstance");

        using var singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            if (ShowWindowMessage != 0)
            {
                NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, ShowWindowMessage, IntPtr.Zero, IntPtr.Zero);
            }
            return;
        }

        ApplicationConfiguration.Initialize();

        bool startMinimizedArg = args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "/minimized", StringComparison.OrdinalIgnoreCase));

        var storageService = new StorageService();
        using var displayService = new DisplayColorService();

        void RestoreDisplayOnCrash(bool disposeService)
        {
            IsCrashExiting = true;
            try
            {
                displayService.ResetToSystemDefaults();
                if (disposeService)
                {
                    displayService.Dispose();
                }
            }
            catch
            {
                // Best-effort restore during crash handling
            }
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            RestoreDisplayOnCrash(disposeService: true);
            MessageBox.Show(
                $"LumaTray encountered an unexpected error and restored your default display settings:\n\n{e.Exception.Message}",
                "LumaTray Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            Application.Exit();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, _) => RestoreDisplayOnCrash(disposeService: false);

        displayService.Initialize();

        using var mainForm = new MainForm(displayService, storageService, startMinimizedArg);
        Application.Run(mainForm);
    }
}
