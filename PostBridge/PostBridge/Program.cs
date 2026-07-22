using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace PostBridge
{
    public static class Program
    {
        private const string SingleInstanceKey = "PostBridge.SingleInstance";
        private static IntPtr _redirectEventHandle = IntPtr.Zero;

        [STAThread]
        private static int Main(string[] args)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            if (DecideRedirection())
                return 0;

            Microsoft.UI.Xaml.Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });

            return 0;
        }

        private static bool DecideRedirection()
        {
            var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            var keyInstance = AppInstance.FindOrRegisterForKey(SingleInstanceKey);

            if (keyInstance.IsCurrent)
            {
                keyInstance.Activated += OnActivated;
                return false;
            }

            RedirectActivationTo(activationArgs, keyInstance);
            return true;
        }

        private static void OnActivated(object? sender, AppActivationArguments args)
        {
            if (Microsoft.UI.Xaml.Application.Current is App app)
                app.OnRedirected();
        }

        private static void RedirectActivationTo(AppActivationArguments args, AppInstance keyInstance)
        {
            _redirectEventHandle = CreateEvent(IntPtr.Zero, true, false, null);

            Task.Run(() =>
            {
                keyInstance.RedirectActivationToAsync(args).AsTask().Wait();
                SetEvent(_redirectEventHandle);
            });

            _ = CoWaitForMultipleObjects(0, 0xFFFFFFFF, 1, new[] { _redirectEventHandle }, out _);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

        [DllImport("kernel32.dll")]
        private static extern bool SetEvent(IntPtr hEvent);

        [DllImport("ole32.dll")]
        private static extern uint CoWaitForMultipleObjects(uint dwFlags, uint dwMilliseconds, ulong nHandles, IntPtr[] pHandles, out uint dwIndex);
    }
}
