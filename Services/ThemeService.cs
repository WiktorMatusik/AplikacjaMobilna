using Microsoft.Maui.ApplicationModel;

namespace AplikacjaMobilna.Services;

public static class ThemeService
{
    private const string DarkModeKey = "IsDarkMode";
    private const string AutoBrightnessKey = "AutoBrightnessTheme";
    private const string FontScaleKey = "FontScale";

    // Progi z histerezą (lx): poniżej 25 lx -> ciemny, powyżej 80 lx -> jasny
    private const float DarkThresholdLux = 25f;
    private const float LightThresholdLux = 80f;

    public static event Action? ThemeSettingsChanged;

    public static float? LastLux { get; private set; }
    public static bool IsLightSensorAvailable { get; private set; } = true;

#if ANDROID
    private static Android.Hardware.SensorManager? _sensorManager;
    private static Android.Hardware.Sensor? _lightSensor;
    private static LightSensorListener? _sensorListener;
#endif

    public static bool IsDarkMode
    {
        get => Preferences.Default.Get(DarkModeKey, false);
        set
        {
            Preferences.Default.Set(DarkModeKey, value);
            ApplyTheme();
            ThemeSettingsChanged?.Invoke();
        }
    }

    public static bool AutoBrightnessTheme
    {
        get => Preferences.Default.Get(AutoBrightnessKey, false);
        set
        {
            Preferences.Default.Set(AutoBrightnessKey, value);
            if (value)
            {
                StartAmbientLightMonitoring();
            }
            else
            {
                StopAmbientLightMonitoring();
            }
            ThemeSettingsChanged?.Invoke();
        }
    }

    public static double FontScale
    {
        get => Preferences.Default.Get(FontScaleKey, 1.0);
        set
        {
            Preferences.Default.Set(FontScaleKey, value);
            ApplyTheme();
        }
    }

    public static void SetManualDarkMode(bool darkMode)
    {
        if (AutoBrightnessTheme)
        {
            Preferences.Default.Set(AutoBrightnessKey, false);
            StopAmbientLightMonitoring();
        }

        IsDarkMode = darkMode;
    }

    public static void UpdateAmbientLightLux(float lux)
    {
        if (float.IsNaN(lux) || lux < 0f)
            return;

        LastLux = lux;
        IsLightSensorAvailable = true;

        if (!AutoBrightnessTheme)
            return;

        bool? targetDark = null;
        if (lux < DarkThresholdLux)
            targetDark = true;
        else if (lux >= LightThresholdLux)
            targetDark = false;

        if (targetDark.HasValue && targetDark.Value != IsDarkMode)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                Preferences.Default.Set(DarkModeKey, targetDark.Value);
                ApplyTheme();
                ThemeSettingsChanged?.Invoke();
            });
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(() => ThemeSettingsChanged?.Invoke());
        }
    }

    public static void StartAmbientLightMonitoring()
    {
        if (!AutoBrightnessTheme)
            return;

#if ANDROID
        try
        {
            var context = Android.App.Application.Context;
            _sensorManager ??= context.GetSystemService(Android.Content.Context.SensorService) as Android.Hardware.SensorManager;
            _lightSensor ??= _sensorManager?.GetDefaultSensor(Android.Hardware.SensorType.Light);

            if (_sensorManager == null || _lightSensor == null)
            {
                IsLightSensorAvailable = false;
                ThemeSettingsChanged?.Invoke();
                return;
            }

            IsLightSensorAvailable = true;
            _sensorListener ??= new LightSensorListener();
            _sensorManager.RegisterListener(_sensorListener, _lightSensor, Android.Hardware.SensorDelay.Normal);
        }
        catch
        {
            IsLightSensorAvailable = false;
        }
#else
        IsLightSensorAvailable = false;
#endif
    }

    public static void StopAmbientLightMonitoring()
    {
#if ANDROID
        try
        {
            if (_sensorManager != null && _sensorListener != null)
            {
                _sensorManager.UnregisterListener(_sensorListener);
            }
        }
        catch { }
#endif
    }

    public static void ApplyTheme()
    {
        var resources = Application.Current?.Resources;
        if (resources == null) return;

        bool dark = IsDarkMode;
        double scale = FontScale;

        // Kolory globalne
        resources["AppBackgroundColor"] = dark ? Color.FromArgb("#000000") : Color.FromArgb("#F1F5F9");
        resources["CardBackgroundColor"] = dark ? Color.FromArgb("#121212") : Color.FromArgb("#FFFFFF");
        resources["SecondaryCardColor"] = dark ? Color.FromArgb("#1E1E1E") : Color.FromArgb("#F8FAFC");
        resources["CardBorderColor"] = dark ? Color.FromArgb("#333333") : Color.FromArgb("#E2E8F0");
        resources["PrimaryTextColor"] = dark ? Color.FromArgb("#FFFFFF") : Color.FromArgb("#0F172A");
        resources["SecondaryTextColor"] = dark ? Color.FromArgb("#CCCCCC") : Color.FromArgb("#64748B");
        resources["AccentColor"] = dark ? Color.FromArgb("#14B8A6") : Color.FromArgb("#0F766E");
        resources["CaregiverCardBg"] = dark ? Color.FromArgb("#172554") : Color.FromArgb("#EFF6FF");
        resources["CaregiverCardBorder"] = dark ? Color.FromArgb("#1D4ED8") : Color.FromArgb("#BFDBFE");
        resources["CaregiverTitleColor"] = dark ? Color.FromArgb("#FFFFFF") : Color.FromArgb("#1E3A8A");
        resources["CaregiverSubColor"] = dark ? Color.FromArgb("#93C5FD") : Color.FromArgb("#2563EB");
        // Kolory paska nawigacji
        resources["NavBarBgColor"] = dark ? Color.FromArgb("#1E1E1E") : Color.FromArgb("#0F766E");
        resources["NavBarTextColor"] = Color.FromArgb("#FFFFFF");

        // Rozmiary czcionek skalowane dynamicznie
        resources["FontSmall"] = 12.0 * scale;
        resources["FontBody"] = 15.0 * scale;
        resources["FontMedium"] = 18.0 * scale;
        resources["FontLarge"] = 22.0 * scale;
        resources["FontTitle"] = 26.0 * scale;
        resources["FontHero"] = 38.0 * scale;
    }

#if ANDROID
    private sealed class LightSensorListener : Java.Lang.Object, Android.Hardware.ISensorEventListener
    {
        public void OnAccuracyChanged(Android.Hardware.Sensor? sensor, Android.Hardware.SensorStatus accuracy)
        {
        }

        public void OnSensorChanged(Android.Hardware.SensorEvent? e)
        {
            if (e?.Sensor?.Type == Android.Hardware.SensorType.Light && e.Values is { Count: > 0 })
            {
                UpdateAmbientLightLux(e.Values[0]);
            }
        }
    }
#endif
}