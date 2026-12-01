namespace CostApp.Services;

public enum InstallLaunchStatus
{
    Launched,
    RequiresInstallPermission,
    UnsupportedPlatform,
    FileNotFound,
    Failed
}

public sealed record InstallLaunchResult(InstallLaunchStatus Status, string? ErrorMessage = null);

public static class AppUpdateInstaller
{
    public static bool SupportsInAppInstall =>
#if ANDROID
        true;
#else
        false;
#endif

    public static InstallLaunchResult TryInstallApk(string apkFilePath)
    {
        if (string.IsNullOrWhiteSpace(apkFilePath) || !File.Exists(apkFilePath))
            return new(InstallLaunchStatus.FileNotFound, "ملف التحديث غير موجود.");

#if ANDROID
        try
        {
            var context = Android.App.Application.Context;
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                var canInstall = context.PackageManager?.CanRequestPackageInstalls() ?? false;
                if (!canInstall)
                    return new(InstallLaunchStatus.RequiresInstallPermission);
            }

            var javaFile = new Java.IO.File(apkFilePath);
            var authority = $"{context.PackageName}.fileprovider";
            var apkUri = AndroidX.Core.Content.FileProvider.GetUriForFile(context, authority, javaFile);
            if (apkUri is null)
                return new(InstallLaunchStatus.Failed, "تعذّر إنشاء رابط آمن لملف التثبيت.");

            var installIntent = new Android.Content.Intent(Android.Content.Intent.ActionView);
            installIntent.SetDataAndType(apkUri, "application/vnd.android.package-archive");
            installIntent.AddFlags(Android.Content.ActivityFlags.GrantReadUriPermission);
            installIntent.AddFlags(Android.Content.ActivityFlags.NewTask);

            context.StartActivity(installIntent);
            return new(InstallLaunchStatus.Launched);
        }
        catch (Exception ex)
        {
            return new(InstallLaunchStatus.Failed, ex.Message);
        }
#else
        return new(InstallLaunchStatus.UnsupportedPlatform, "التثبيت المباشر متاح على أندرويد فقط.");
#endif
    }

    public static bool OpenUnknownAppSourcesSettings()
    {
#if ANDROID
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                var context = Android.App.Application.Context;
                var packageUri = Android.Net.Uri.Parse($"package:{context.PackageName}");
                var intent = new Android.Content.Intent(Android.Provider.Settings.ActionManageUnknownAppSources, packageUri);
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                context.StartActivity(intent);
                return true;
            }
        }
        catch
        {
            // Fallback below
        }
#endif
        return false;
    }
}
