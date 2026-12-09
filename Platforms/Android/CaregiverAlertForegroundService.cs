using AplikacjaMobilna.Services;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;

namespace AplikacjaMobilna.Platforms.Android;

[Service(ForegroundServiceType = ForegroundService.TypeDataSync, Exported = false)]
public sealed class CaregiverAlertForegroundService : Service
{
    private const string MonitoringChannelId = "caregiver_monitoring";
    private const int MonitoringNotificationId = 4001;
    private const string MonitoringEnabledKey = "CaregiverAlertMonitoringEnabled";

    private readonly List<IDisposable> _subscriptions = new();
    private PowerManager.WakeLock? _wakeLock;
    private int _generation;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        CreateNotificationChannel();
        StartForegroundNotification();
        AcquireWakeLock();
        _ = StartListeningAsync();
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        StopListening();
        if (_wakeLock?.IsHeld == true)
            _wakeLock.Release();

        base.OnDestroy();
    }

    public static void StartMonitoring()
    {
        Preferences.Default.Set(MonitoringEnabledKey, true);
        var context = global::Android.App.Application.Context;
        var intent = new Intent(context, typeof(CaregiverAlertForegroundService));
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(intent);
        else
            context.StartService(intent);
    }

    public static void StopMonitoring()
    {
        Preferences.Default.Set(MonitoringEnabledKey, false);
        var context = global::Android.App.Application.Context;
        context.StopService(new Intent(context, typeof(CaregiverAlertForegroundService)));
    }

    private void StartForegroundNotification()
    {
        var openAppIntent = new Intent(this, typeof(MainActivity));
        openAppIntent.SetFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var pendingIntent = PendingIntent.GetActivity(
            this,
            4002,
            openAppIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var notification = new NotificationCompat.Builder(this, MonitoringChannelId)
            .SetContentTitle("Opieka aktywna — nasłuch alertów")
            .SetContentText("Aplikacja monitoruje powiadomienia o upadku i SOS w tle.")
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetContentIntent(pendingIntent)
            .SetOngoing(true)
            .SetPriority(NotificationCompat.PriorityLow)
            .Build();

        if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake)
            StartForeground(MonitoringNotificationId, notification, ForegroundService.TypeDataSync);
        else
            StartForeground(MonitoringNotificationId, notification);
    }

    private async Task StartListeningAsync()
    {
        StopListening();
        int currentGen = _generation;

        string caregiverKey = FirebaseAuthService.CurrentUserKey;
        if (string.IsNullOrWhiteSpace(caregiverKey) ||
            !string.Equals(FirebaseAuthService.CurrentRole, "Opiekun", StringComparison.OrdinalIgnoreCase))
        {
            StopSelf();
            return;
        }

        var seniors = await FirebaseAuthService.GetAssignedSeniorsAsync(caregiverKey);
        if (currentGen != _generation)
            return;

        foreach (var senior in seniors)
        {
            var existing = await FirebaseAuthService.GetExistingFallAlertIdsAsync(senior.Key);
            if (currentGen != _generation || !existing.Success)
                continue;

            var knownAlertIds = existing.AlertIds;
            var lockObj = new object();

            var sub = FirebaseAuthService.SubscribeToFallAlerts(
                senior.Key,
                (alertId, alert) =>
                {
                    if (currentGen != _generation)
                        return;

                    lock (lockObj)
                    {
                        if (!knownAlertIds.Add(alertId))
                            return;
                    }

                    if (string.Equals(alert.AlertType, "SOS", StringComparison.OrdinalIgnoreCase))
                    {
                        string title = "WEZWANIE SOS";
                        string message = $"{alert.Username} nacisnął przycisk SOS i pilnie potrzebuje pomocy!";
                        FallAlertNotifier.ShowSos(title, message, alertId);
                    }
                    else
                    {
                        string title = "Możliwy upadek seniora";
                        string message = $"{alert.Username} może potrzebować pomocy. Sprawdź jego sytuację.";
                        FallAlertNotifier.Show(title, message, alertId);
                    }
                },
                ex => System.Diagnostics.Debug.WriteLine($"Błąd strumienia alertów ({senior.Key}): {ex}"));

            if (currentGen == _generation)
                _subscriptions.Add(sub);
            else
                sub.Dispose();
        }
    }

    private void StopListening()
    {
        _generation++;
        foreach (var sub in _subscriptions)
            sub.Dispose();
        _subscriptions.Clear();
    }

    private void CreateNotificationChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        manager?.CreateNotificationChannel(new NotificationChannel(
            MonitoringChannelId,
            "Nasłuch alertów opiekuna",
            NotificationImportance.Low)
        {
            Description = "Stałe powiadomienie utrzymujące nasłuch alertów w tle"
        });
    }

    private void AcquireWakeLock()
    {
        var powerManager = (PowerManager?)GetSystemService(PowerService);
        if (powerManager != null && (_wakeLock == null || !_wakeLock.IsHeld))
        {
            _wakeLock = powerManager.NewWakeLock(WakeLockFlags.Partial, "CareLink::CaregiverAlertWakeLock");
            _wakeLock.Acquire();
        }
    }
}