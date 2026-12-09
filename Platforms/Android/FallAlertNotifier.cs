using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;

namespace AplikacjaMobilna.Platforms.Android;

public static class FallAlertNotifier
{
    private const string FallChannelId = "fall_alerts";
    private const string SosChannelId = "sos_alerts";

    public static void Show(string title, string body, string alertId)
    {
        ShowNotification(
            FallChannelId,
            "Alerty o możliwym upadku",
            "Alerty o możliwym upadku podopiecznego",
            4101,
            title,
            body,
            alertId);
    }

    public static void ShowSos(string title, string body, string alertId)
    {
        ShowNotification(
            SosChannelId,
            "Wezwania SOS",
            "Pilne wezwania pomocy SOS od podopiecznego",
            4102,
            title,
            body,
            $"sos:{alertId}");
    }

    private static void ShowNotification(
        string channelId,
        string channelName,
        string channelDescription,
        int requestCode,
        string title,
        string body,
        string alertId)
    {
        var context = global::Android.App.Application.Context;
        EnsureNotificationChannel(context, channelId, channelName, channelDescription);

        var intent = new Intent(context, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var pendingIntent = PendingIntent.GetActivity(
            context,
            requestCode,
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var notification = new NotificationCompat.Builder(context, channelId)
            .SetContentTitle(title)
            .SetContentText(body)
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(body))
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogAlert)
            .SetPriority(NotificationCompat.PriorityMax)
            .SetCategory(NotificationCompat.CategoryAlarm)
            .SetAutoCancel(true)
            .SetContentIntent(pendingIntent)
            .Build();

        int notificationId = StringComparer.Ordinal.GetHashCode(alertId) & int.MaxValue;
        NotificationManagerCompat.From(context).Notify(notificationId, notification);
    }

    private static void EnsureNotificationChannel(
        Context context,
        string channelId,
        string channelName,
        string channelDescription)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;

        var channel = new NotificationChannel(channelId, channelName, NotificationImportance.High)
        {
            Description = channelDescription
        };
        channel.EnableVibration(true);
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        manager?.CreateNotificationChannel(channel);
    }
}