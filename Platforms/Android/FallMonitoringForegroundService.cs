using AplikacjaMobilna.Services;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using Microsoft.Maui.Devices.Sensors;

namespace AplikacjaMobilna.Platforms.Android;

[Service(ForegroundServiceType = ForegroundService.TypeHealth, Exported = false)]
public sealed class FallMonitoringForegroundService : Service
{
    private const string MonitoringChannelId = "fall_monitoring";
    private const string AlertChannelId = "fall_alerts";
    private const string CancelFallAction = "AplikacjaMobilna.CANCEL_FALL_ALERT";
    private const int MonitoringNotificationId = 3001;
    private const int FallNotificationId = 3002;
    private const int ConfirmationSeconds = 30;
    private const string MonitoringEnabledKey = "FallMonitoringEnabled";
    private const string LastAlertTimeKey = "LastFallAlertUtcTicks";

    private readonly FallDetectionAlgorithm _detector = new();
    private CancellationTokenSource? _confirmationCancellation;
    private PowerManager.WakeLock? _wakeLock;
    private DateTime _lastAlertAtUtc = DateTime.MinValue;
    private bool _accelerometerStarted;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == CancelFallAction)
        {
            CancelPendingFall();
            return StartCommandResult.Sticky;
        }

        CreateNotificationChannels();
        long lastAlertTicks = Preferences.Default.Get(LastAlertTimeKey, 0L);
        if (lastAlertTicks > 0)
            _lastAlertAtUtc = new DateTime(lastAlertTicks, DateTimeKind.Utc);
        StartForegroundMonitoringNotification();
        AcquireWakeLock();
        StartAccelerometer();
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        _confirmationCancellation?.Cancel();
        _confirmationCancellation?.Dispose();
        if (_accelerometerStarted)
        {
            Accelerometer.Default.ReadingChanged -= OnAccelerometerReadingChanged;
            Accelerometer.Default.Stop();
            _accelerometerStarted = false;
        }

        if (_wakeLock?.IsHeld == true)
            _wakeLock.Release();

        base.OnDestroy();
    }

    public static void StartMonitoring()
    {
        Preferences.Default.Set(MonitoringEnabledKey, true);
        StartService();
    }

    public static void StopMonitoring()
    {
        Preferences.Default.Set(MonitoringEnabledKey, false);
        var context = global::Android.App.Application.Context;
        context.StopService(new Intent(context, typeof(FallMonitoringForegroundService)));
    }

    private static void StartService()
    {
        var context = global::Android.App.Application.Context;
        var intent = new Intent(context, typeof(FallMonitoringForegroundService));
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(intent);
        else
            context.StartService(intent);
    }

    private void StartForegroundMonitoringNotification()
    {
        var notification = new NotificationCompat.Builder(this, MonitoringChannelId)
            .SetContentTitle("Ochrona przed upadkiem aktywna")
            .SetContentText("Akcelerometr działa w tle. Monitorowanie wyłączysz przez wylogowanie.")
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetOngoing(true)
            .SetPriority(NotificationCompat.PriorityLow)
            .Build();

        if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake)
            StartForeground(MonitoringNotificationId, notification, ForegroundService.TypeHealth);
        else
            StartForeground(MonitoringNotificationId, notification);
    }

    private void StartAccelerometer()
    {
        if (_accelerometerStarted)
            return;

        if (!Accelerometer.Default.IsSupported)
        {
            Preferences.Default.Set(MonitoringEnabledKey, false);
            ShowLocalNotification(
                "Czujnik upadku niedostępny",
                "To urządzenie nie udostępnia akcelerometru.",
                FallNotificationId);
            StopSelf();
            return;
        }

        Accelerometer.Default.ReadingChanged += OnAccelerometerReadingChanged;
        Accelerometer.Default.Start(SensorSpeed.Game);
        _accelerometerStarted = true;
    }

    private void OnAccelerometerReadingChanged(object? sender, AccelerometerChangedEventArgs e)
    {
        if (_confirmationCancellation != null)
            return;

        var acceleration = e.Reading.Acceleration;
        bool possibleFall = _detector.AddReading(acceleration.X, acceleration.Y, acceleration.Z, DateTime.UtcNow);
        if (possibleFall && DateTime.UtcNow - _lastAlertAtUtc >= TimeSpan.FromMinutes(2))
            StartFallConfirmation();
    }

    private void StartFallConfirmation()
    {
        _confirmationCancellation = new CancellationTokenSource();
        var token = _confirmationCancellation.Token;
        _ = ConfirmFallAfterDelayAsync(token);
    }

    private async Task ConfirmFallAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            for (int remaining = ConfirmationSeconds; remaining > 0; remaining -= 5)
            {
                ShowFallCountdownNotification(remaining);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(5, remaining)), cancellationToken);
            }

            NotificationManagerCompat.From(this).Cancel(FallNotificationId);
            bool reported = await FirebaseAuthService.PublishFallAlertAsync();
            _lastAlertAtUtc = DateTime.UtcNow;
            Preferences.Default.Set(LastAlertTimeKey, _lastAlertAtUtc.Ticks);
            ShowLocalNotification(
                reported ? "Alert zapisany" : "Nie udało się wysłać alertu",
                reported
                    ? "Alert zapisano. Opiekun zobaczy go, gdy jego aplikacja będzie połączona i otwarta."
                    : "Nie można połączyć się z Firebase. Skontaktuj się bezpośrednio z opiekunem, jeśli potrzebujesz pomocy.",
                FallNotificationId);
        }
        catch (global::System.OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Fall alert failed: {ex}");
            ShowLocalNotification(
                "Nie udało się wysłać powiadomienia",
                "Sprawdź połączenie internetowe i skontaktuj się bezpośrednio z opiekunem.",
                FallNotificationId);
        }
        finally
        {
            _confirmationCancellation?.Dispose();
            _confirmationCancellation = null;
            _detector.Reset();
        }
    }

    private void ShowFallCountdownNotification(int secondsRemaining)
    {
        var cancelIntent = new Intent(this, typeof(FallMonitoringForegroundService));
        cancelIntent.SetAction(CancelFallAction);
        var cancelPendingIntent = PendingIntent.GetService(
            this,
            3003,
            cancelIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var notification = new NotificationCompat.Builder(this, AlertChannelId)
            .SetContentTitle("Czy wszystko w porządku?")
            .SetContentText($"Powiadomienie opiekuna za {secondsRemaining} s. Naciśnij Anuluj, jeśli to fałszywy alarm.")
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogAlert)
            .SetCategory(NotificationCompat.CategoryAlarm)
            .SetPriority(NotificationCompat.PriorityMax)
            .SetOngoing(true)
            .SetAutoCancel(false)
            .AddAction(global::Android.Resource.Drawable.IcMenuCloseClearCancel, "Anuluj", cancelPendingIntent)
            .Build();

        NotificationManagerCompat.From(this).Notify(FallNotificationId, notification);
    }

    private void ShowLocalNotification(string title, string body, int notificationId)
    {
        var notification = new NotificationCompat.Builder(this, AlertChannelId)
            .SetContentTitle(title)
            .SetContentText(body)
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogAlert)
            .SetCategory(NotificationCompat.CategoryAlarm)
            .SetPriority(NotificationCompat.PriorityMax)
            .SetAutoCancel(true)
            .Build();

        NotificationManagerCompat.From(this).Notify(notificationId, notification);
    }

    private void CancelPendingFall()
    {
        _confirmationCancellation?.Cancel();
        _detector.Reset();
        NotificationManagerCompat.From(this).Cancel(FallNotificationId);
    }

    private void CreateNotificationChannels()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        manager?.CreateNotificationChannel(new NotificationChannel(
            MonitoringChannelId,
            "Monitorowanie upadków",
            NotificationImportance.Low)
        {
            Description = "Widoczne powiadomienie informujące o działaniu czujnika upadku"
        });

        var alertChannel = new NotificationChannel(
            AlertChannelId,
            "Alarmy o możliwym upadku",
            NotificationImportance.High)
        {
            Description = "Alarm lokalny dla seniora i potwierdzenie wysłania alertu"
        };
        alertChannel.EnableVibration(true);
        manager?.CreateNotificationChannel(alertChannel);
    }

    private void AcquireWakeLock()
    {
        var powerManager = (PowerManager?)GetSystemService(PowerService);
        if (powerManager != null && (_wakeLock == null || !_wakeLock.IsHeld))
        {
            _wakeLock = powerManager.NewWakeLock(WakeLockFlags.Partial, "CareLink::FallMonitoringWakeLock");
            _wakeLock.Acquire();
        }
    }
}
