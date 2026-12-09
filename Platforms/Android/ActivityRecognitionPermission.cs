using Microsoft.Maui.ApplicationModel;

namespace AplikacjaMobilna.Platforms.Android;

public sealed class ActivityRecognitionPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        [(global::Android.Manifest.Permission.ActivityRecognition, true)];
}
