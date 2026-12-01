using CostApp.Services;

namespace CostApp;

public partial class AboutPage : ContentPage
{
    private const string LastCheckedPrefKey = "about_last_update_check_utc";
    private const string ProjectRepoUrl = "https://github.com/smailmelki/CostApp";
    private const string DefaultReleasesUrl = "https://github.com/smailmelki/CostApp/releases";

    private readonly UpdateChecker _updateChecker = new();
    private UpdateCheckResult? _latestResult;
    private string? _downloadedApkPath;
    private string _releaseUrl = DefaultReleasesUrl;
    private CancellationTokenSource? _operationCts;
    private bool _isDownloading;

    public AboutPage()
    {
        InitializeComponent();
        VersionLabel.Text = $"الإصدار المثبت: {AppInfo.VersionString} (Build {AppInfo.BuildString})";
        RefreshLastCheckedLabel();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        CancelActiveOperation();
    }

    private async void CheckUpdateButton_Clicked(object? sender, EventArgs e)
    {
        if (_isDownloading)
            return;

        CancelActiveOperation();
        _operationCts = new CancellationTokenSource();

        SetCheckingState(true);
        try
        {
            var result = await _updateChecker.CheckAsync(_operationCts.Token);
            _latestResult = result;
            _releaseUrl = result.ReleaseUrl;
            _downloadedApkPath = null;

            SaveLastCheckedTimestamp();
            StatusLabel.Text = result.Message;

            if (result.IsUpdateAvailable)
            {
                SetBadge("يتوفر تحديث", "#E3F2FD", "#1565C0", "#1A334D", "#90CAF9");
                PopulateReleaseDetails(result);

                if (AppUpdateInstaller.SupportsInAppInstall && !string.IsNullOrWhiteSpace(result.ApkDownloadUrl))
                {
                    PrimaryActionButton.Text = "تنزيل وتثبيت التحديث";
                    PrimaryActionButton.IsVisible = true;
                    OpenReleasePageButton.IsVisible = true;
                }
                else
                {
                    PrimaryActionButton.Text = string.IsNullOrWhiteSpace(result.ApkDownloadUrl)
                        ? "عرض الإصدار على GitHub"
                        : "تنزيل التحديث من المتصفح";
                    PrimaryActionButton.IsVisible = true;
                    OpenReleasePageButton.IsVisible = !string.IsNullOrWhiteSpace(result.ApkDownloadUrl);
                }
            }
            else if (string.IsNullOrWhiteSpace(result.LatestVersion))
            {
                SetBadge("لا توجد إصدارات", "#FFF8E1", "#8D6E00", "#3B3010", "#FFE082");
                ReleaseDetailsCard.IsVisible = false;
                PrimaryActionButton.IsVisible = false;
                OpenReleasePageButton.Text = "فتح صفحة الإصدارات";
                OpenReleasePageButton.IsVisible = true;
            }
            else
            {
                SetBadge("محدّث", "#E8F5E9", "#2E7D32", "#1B3A20", "#A5D6A7");
                ReleaseDetailsCard.IsVisible = false;
                PrimaryActionButton.IsVisible = false;
                OpenReleasePageButton.IsVisible = false;
            }
        }
        catch (OperationCanceledException) when (_operationCts?.IsCancellationRequested == true)
        {
            SetBadge("ملغى", "#F5F5F5", "#616161", "#333333", "#BDBDBD");
            StatusLabel.Text = "تم إلغاء التحقق من التحديث.";
        }
        catch (TaskCanceledException)
        {
            SetBadge("انتهت المهلة", "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            StatusLabel.Text = "انتهت مهلة الاتصال بـ GitHub. حاول مجدداً.";
        }
        catch (OperationCanceledException)
        {
            SetBadge("ملغى", "#F5F5F5", "#616161", "#333333", "#BDBDBD");
            StatusLabel.Text = "تم إلغاء التحقق من التحديث.";
        }
        catch (HttpRequestException ex)
        {
            SetBadge("تعذّر الاتصال", "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            StatusLabel.Text = ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests
                ? "تم تجاوز حد طلبات GitHub مؤقتاً. حاول بعد قليل أو افتح صفحة الإصدارات."
                : "تعذّر الاتصال بـ GitHub. تحقق من الإنترنت ثم حاول مجدداً.";
            OpenReleasePageButton.Text = "فتح صفحة الإصدارات";
            OpenReleasePageButton.IsVisible = true;
        }
        catch
        {
            SetBadge("خطأ", "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            StatusLabel.Text = "حدث خطأ غير متوقع أثناء التحقق من التحديث.";
        }
        finally
        {
            SetCheckingState(false);
        }
    }

    private async void PrimaryActionButton_Clicked(object? sender, EventArgs e)
    {
        if (_latestResult is null)
            return;

        if (!AppUpdateInstaller.SupportsInAppInstall || string.IsNullOrWhiteSpace(_latestResult.ApkDownloadUrl))
        {
            var targetUrl = string.IsNullOrWhiteSpace(_latestResult.ApkDownloadUrl)
                ? _releaseUrl
                : _latestResult.ApkDownloadUrl;
            await Launcher.OpenAsync(targetUrl);
            return;
        }

        if (!string.IsNullOrWhiteSpace(_downloadedApkPath) && File.Exists(_downloadedApkPath))
        {
            await LaunchApkInstallAsync(_downloadedApkPath);
            return;
        }

        await DownloadAndInstallApkAsync(_latestResult);
    }

    private async Task DownloadAndInstallApkAsync(UpdateCheckResult release)
    {
        if (string.IsNullOrWhiteSpace(release.ApkDownloadUrl))
            return;

        CancelActiveOperation();
        _operationCts = new CancellationTokenSource();
        _isDownloading = true;

        CheckUpdateButton.IsEnabled = false;
        PrimaryActionButton.IsVisible = false;
        DownloadProgressPanel.IsVisible = true;
        DownloadProgressBar.Progress = 0;
        DownloadPercentLabel.Text = "0%";
        DownloadProgressText.Text = "جارٍ بدء التنزيل...";
        SetBadge("جارٍ التنزيل", "#E3F2FD", "#1565C0", "#1A334D", "#90CAF9");

        var progress = new Progress<DownloadProgress>(p =>
        {
            if (p.Fraction is double fraction)
            {
                DownloadProgressBar.Progress = fraction;
                DownloadPercentLabel.Text = $"{(int)(fraction * 100)}%";
                DownloadProgressText.Text = $"{UpdateChecker.FormatBytes(p.BytesReceived)} / {UpdateChecker.FormatBytes(p.TotalBytes!.Value)}";
            }
            else
            {
                DownloadPercentLabel.Text = "...";
                DownloadProgressText.Text = $"تم تنزيل {UpdateChecker.FormatBytes(p.BytesReceived)}";
            }
        });

        try
        {
            _downloadedApkPath = await _updateChecker.DownloadApkAsync(
                release.ApkDownloadUrl,
                release.ApkFileName,
                release.ApkSizeBytes,
                release.ApkSha256,
                progress,
                _operationCts.Token);

            DownloadProgressPanel.IsVisible = false;
            SetBadge("جاهز للتثبيت", "#E8F5E9", "#2E7D32", "#1B3A20", "#A5D6A7");
            StatusLabel.Text = "اكتمل تنزيل التحديث بنجاح.";

            PrimaryActionButton.Text = "تثبيت التحديث الآن";
            PrimaryActionButton.IsVisible = true;

            await LaunchApkInstallAsync(_downloadedApkPath);
        }
        catch (OperationCanceledException)
        {
            DownloadProgressPanel.IsVisible = false;
            SetBadge("تم الإلغاء", "#FFF8E1", "#8D6E00", "#3B3010", "#FFE082");
            StatusLabel.Text = "تم إلغاء تنزيل التحديث.";
            PrimaryActionButton.Text = "إعادة التنزيل والتثبيت";
            PrimaryActionButton.IsVisible = true;
        }
        catch (InvalidDataException ex)
        {
            DownloadProgressPanel.IsVisible = false;
            SetBadge("ملف غير صالح", "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            StatusLabel.Text = ex.Message;
            PrimaryActionButton.Text = "إعادة المحاولة";
            PrimaryActionButton.IsVisible = true;
        }
        catch (Exception)
        {
            DownloadProgressPanel.IsVisible = false;
            SetBadge("فشل التنزيل", "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            StatusLabel.Text = "تعذّر تنزيل ملف التحديث. تحقق من الاتصال أو نزّله عبر المتصفح.";
            PrimaryActionButton.Text = "إعادة المحاولة";
            PrimaryActionButton.IsVisible = true;
        }
        finally
        {
            _isDownloading = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async Task LaunchApkInstallAsync(string apkPath)
    {
        var result = AppUpdateInstaller.TryInstallApk(apkPath);
        switch (result.Status)
        {
            case InstallLaunchStatus.Launched:
                StatusLabel.Text = "تم فتح مثبّت النظام. أكمل خطوات التثبيت من النافذة المنبثقة.";
                break;

            case InstallLaunchStatus.RequiresInstallPermission:
                var openSettings = await DialogService.DisplayAlertAsync(
                    "إذن التثبيت مطلوب",
                    "يتطلب نظام أندرويد السماح بتثبيت التطبيقات من هذا المصدر لإتمام التحديث. هل تريد فتح الإعدادات لتفعيله الآن؟",
                    "فتح الإعدادات",
                    "لاحقاً");

                if (openSettings)
                {
                    AppUpdateInstaller.OpenUnknownAppSourcesSettings();
                    StatusLabel.Text = "بعد تفعيل الإذن، عد إلى هنا واضغط على «تثبيت التحديث الآن».";
                }
                break;

            default:
                StatusLabel.Text = result.ErrorMessage ?? "تعذّر بدء التثبيت التلقائي. يمكنك التنزيل من المتصفح.";
                break;
        }
    }

    private void CancelDownloadButton_Clicked(object? sender, EventArgs e)
    {
        CancelActiveOperation();
    }

    private async void OpenReleasePageButton_Clicked(object? sender, EventArgs e)
    {
        await Launcher.OpenAsync(_releaseUrl);
    }

    private async void GithubButton_Clicked(object? sender, EventArgs e)
    {
        await Launcher.OpenAsync(ProjectRepoUrl);
    }

    private void PopulateReleaseDetails(UpdateCheckResult result)
    {
        ReleaseTitleLabel.Text = string.IsNullOrWhiteSpace(result.ReleaseName)
            ? $"الإصدار {result.LatestVersion}"
            : result.ReleaseName;

        var metaParts = new List<string> { $"الوسم: {result.LatestVersion}" };
        if (result.ApkSizeBytes is > 0)
            metaParts.Add($"الحجم: {UpdateChecker.FormatBytes(result.ApkSizeBytes.Value)}");
        if (result.PublishedAt is DateTimeOffset published)
            metaParts.Add($"تاريخ النشر: {published.ToLocalTime():yyyy-MM-dd}");

        ReleaseMetaLabel.Text = string.Join("  •  ", metaParts);
        ReleaseNotesLabel.Text = string.IsNullOrWhiteSpace(result.ReleaseNotes)
            ? "تحسينات عامة وإصلاحات للأخطاء."
            : result.ReleaseNotes;

        ReleaseDetailsCard.IsVisible = true;
    }

    private void SetCheckingState(bool isChecking)
    {
        CheckUpdateButton.IsEnabled = !isChecking;
        CheckingPanel.IsVisible = isChecking;
        CheckActivity.IsRunning = isChecking;

        if (isChecking)
        {
            PrimaryActionButton.IsVisible = false;
            OpenReleasePageButton.IsVisible = false;
            ReleaseDetailsCard.IsVisible = false;
            DownloadProgressPanel.IsVisible = false;
            StatusLabel.Text = "جارٍ التحقق من أحدث إصدار...";
            SetBadge("جارٍ الفحص", "#E3F2FD", "#1565C0", "#1A334D", "#90CAF9");
        }
    }

    private void SetBadge(string text, string lightBg, string lightFg, string darkBg, string darkFg)
    {
        StatusBadgeLabel.Text = text;
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        StatusBadge.BackgroundColor = Color.FromArgb(isDark ? darkBg : lightBg);
        StatusBadgeLabel.TextColor = Color.FromArgb(isDark ? darkFg : lightFg);
    }

    private void SaveLastCheckedTimestamp()
    {
        Preferences.Default.Set(LastCheckedPrefKey, DateTime.UtcNow.ToString("O"));
        RefreshLastCheckedLabel();
    }

    private void RefreshLastCheckedLabel()
    {
        var raw = Preferences.Default.Get(LastCheckedPrefKey, string.Empty);
        if (DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.RoundtripKind, out var utc))
        {
            var local = utc.ToLocalTime();
            LastCheckedLabel.Text = $"آخر فحص: {local:yyyy-MM-dd HH:mm}";
        }
        else
        {
            LastCheckedLabel.Text = "لم يتم الفحص بعد";
        }
    }

    private void CancelActiveOperation()
    {
        if (_operationCts is null)
            return;

        try
        {
            _operationCts.Cancel();
        }
        catch
        {
            // Ignore already-disposed CTS
        }
        finally
        {
            _operationCts.Dispose();
            _operationCts = null;
        }
    }
}
