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
        displayService.Initialize();

        using var mainForm = new MainForm(displayService, storageService, startMinimizedArg);
        Application.Run(mainForm);
    }
}
