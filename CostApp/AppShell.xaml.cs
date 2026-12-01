#if ANDROID
using Android.Content.Res;
#endif

namespace CostApp
{
    public partial class AppShell : Shell
    {
        private bool? _isCompactFlyout;

        public bool IsLightMode { get; set; }

        public AppShell()
        {
            InitializeComponent();
            DetectInitialTheme();
            BindingContext = this;
        }

        protected override void OnSizeAllocated(double width, double height)
        {
            base.OnSizeAllocated(width, height);
            if (width <= 0 || height <= 0)
                return;

            var shouldBeCompact = height < 520 || width > height;
            if (_isCompactFlyout == shouldBeCompact)
                return;

            _isCompactFlyout = shouldBeCompact;
            ApplyFlyoutLayout(shouldBeCompact);
        }

        private void ApplyFlyoutLayout(bool compact)
        {
            if (compact)
            {
                FlyoutHeaderContainer.Padding = new Thickness(12, 8);
                HeaderContentLayout.Orientation = StackOrientation.Horizontal;
                HeaderContentLayout.Spacing = 10;
                HeaderLogoBorder.StrokeThickness = 2;
                HeaderLogoBorder.Padding = new Thickness(4, 2);
                HeaderLogoImage.WidthRequest = 44;
                HeaderLogoImage.HeightRequest = 44;
                HeaderTitleLabel.FontSize = 13;

                FlyoutFooterContainer.Padding = new Thickness(8, 2);
                ThemeSwitchRow.Margin = new Thickness(4, 2);
                FooterCreditLabel.IsVisible = false;
            }
            else
            {
                FlyoutHeaderContainer.Padding = new Thickness(16);
                HeaderContentLayout.Orientation = StackOrientation.Vertical;
                HeaderContentLayout.Spacing = 6;
                HeaderLogoBorder.StrokeThickness = 3;
                HeaderLogoBorder.Padding = new Thickness(6, 4);
                HeaderLogoImage.WidthRequest = 100;
                HeaderLogoImage.HeightRequest = 90;
                HeaderTitleLabel.FontSize = 14;

                FlyoutFooterContainer.Padding = new Thickness(8, 4);
                ThemeSwitchRow.Margin = new Thickness(6);
                FooterCreditLabel.IsVisible = true;
            }
        }

        private void OnThemeSwitchToggled(object sender, ToggledEventArgs e)
        {
            if (Application.Current != null)
            {
                Application.Current.UserAppTheme = e.Value ? AppTheme.Light : AppTheme.Dark;
            }
        }

        private void DetectInitialTheme()
        {
#if ANDROID
            var uiModeFlags = Android.App.Application.Context?.Resources?.Configuration?.UiMode & UiMode.NightMask;
            IsLightMode = uiModeFlags == UiMode.NightNo;
#else
            IsLightMode = Application.Current?.RequestedTheme == AppTheme.Light;
#endif
        }
    }
}
