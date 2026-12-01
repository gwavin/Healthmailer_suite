using System.Drawing;
using System.Runtime.Versioning;
using System.Windows.Forms;
using PrintRxerV3.Notifications;

namespace PrintRxerV3.App;

[SupportedOSPlatform("windows")]
public static class WindowsInformationAlert
{
    private const int DefaultDisplayMilliseconds = 5000;

    public static void Show(UserNotificationMessage message, bool waitForCompletion = false)
    {
        ArgumentNullException.ThrowIfNull(message);

        Thread alertThread = new(() => RunAlertLoop(message))
        {
            IsBackground = !waitForCompletion,
            Name = "printRxer-ToastAlert"
        };
        alertThread.SetApartmentState(ApartmentState.STA);
        alertThread.Start();

        if (waitForCompletion)
        {
            alertThread.Join(DefaultDisplayMilliseconds + 1500);
        }
    }

    private static void RunAlertLoop(UserNotificationMessage message)
    {
        try
        {
            using NotifyIcon notifyIcon = new()
            {
                Icon = SystemIcons.Information,
                Text = "printRxer",
                Visible = true,
                BalloonTipTitle = message.Title,
                BalloonTipText = message.Body,
                BalloonTipIcon = ToolTipIcon.Info
            };

            using ApplicationContext context = new();
            using System.Windows.Forms.Timer closeTimer = new() { Interval = DefaultDisplayMilliseconds + 300 };
            void Complete(object? sender, EventArgs args)
            {
                closeTimer.Stop();
                notifyIcon.Visible = false;
                context.ExitThread();
            }

            closeTimer.Tick += Complete;
            notifyIcon.BalloonTipClosed += Complete;
            notifyIcon.BalloonTipClicked += Complete;
            closeTimer.Start();
            notifyIcon.ShowBalloonTip(DefaultDisplayMilliseconds);
            Application.Run(context);
        }
        catch
        {
            // Non-critical desktop notification failure must never interrupt print processing.
        }
    }
}
