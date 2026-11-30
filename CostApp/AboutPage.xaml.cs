using CostApp.Services;

namespace CostApp;

public partial class AboutPage : ContentPage
{
    private readonly UpdateChecker _updateChecker = new();
    private string? _apkDownloadUrl;
    private string _releaseUrl = "https://github.com/smailmelki/CostApp/releases";

    public AboutPage()
    {
        InitializeComponent();
        VersionLabel.Text = $"الإصدار المثبت: {AppInfo.VersionString}";
    }

    private async void CheckUpdateButton_Clicked(object? sender, EventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        CheckActivity.IsVisible = true;
        CheckActivity.IsRunning = true;
        DownloadButton.IsVisible = false;
        StatusLabel.Text = "جارٍ الاتصال بـ GitHub للتحقق من الإصدار...";
        try
        {
            var result = await _updateChecker.CheckAsync();
            _apkDownloadUrl = result.ApkDownloadUrl;
            _releaseUrl = result.ReleaseUrl;
            StatusLabel.Text = result.Message;
            if (result.IsUpdateAvailable)
            {
                DownloadButton.Text = string.IsNullOrWhiteSpace(_apkDownloadUrl) ? "عرض الإصدار على GitHub" : "تنزيل التحديث";
                DownloadButton.IsVisible = true;
            }
            else if (string.IsNullOrWhiteSpace(result.LatestVersion))
            {
                DownloadButton.Text = "فتح صفحة الإصدارات";
                DownloadButton.IsVisible = true;
            }
        }
        catch (HttpRequestException)
        {
            StatusLabel.Text = "تعذّر الاتصال بـ GitHub. تحقق من الإنترنت ثم حاول مجدداً.";
        }
        catch (TaskCanceledException)
        {
            StatusLabel.Text = "انتهت مهلة الاتصال. حاول مجدداً.";
        }
        catch
        {
            StatusLabel.Text = "حدث خطأ أثناء التحقق. حاول مجدداً.";
        }
        finally
        {
            CheckActivity.IsRunning = false;
            CheckActivity.IsVisible = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async void DownloadButton_Clicked(object? sender, EventArgs e)
    {
        await Launcher.OpenAsync(string.IsNullOrWhiteSpace(_apkDownloadUrl) ? _releaseUrl : _apkDownloadUrl);
    }

    private async void GithubButton_Clicked(object? sender, EventArgs e)
    {
        await Launcher.OpenAsync("https://github.com/smailmelki/CostApp");
    }
}