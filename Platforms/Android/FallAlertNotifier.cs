using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;

namespace AplikacjaMobilna.Platforms.Android;

public static class FallAlertNotifier
{
    private const string ChannelId = "fall_alerts";

    public static void Show(string title, string body, string alertId)
    {
        var context = global::Android.App.Application.Context;
        EnsureNotificationChannel(context);

        var intent = new Intent(context, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var pendingIntent = PendingIntent.GetActivity(
            context,
            4101,
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var notification = new NotificationCompat.Builder(context, ChannelId)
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

    private static void EnsureNotificationChannel(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;

        var channel = new NotificationChannel(ChannelId, "Alerty o możliwym upadku", NotificationImportance.High)
        {
            Description = "Alerty o możliwym upadku podopiecznego"
        };
        channel.EnableVibration(true);
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        manager?.CreateNotificationChannel(channel);
    }
}
