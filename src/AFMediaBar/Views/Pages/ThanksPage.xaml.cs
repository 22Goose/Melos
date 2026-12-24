using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Utils;
using AFMediaBar.ViewModels.Pages;
using Wpf.Ui.Abstractions.Controls;
using Wpf.Ui.Appearance;

namespace AFMediaBar.Views.Pages
{
    /// <summary>
    /// 设置窗口中的「感谢名单」独立页面：实时展示公开致谢名单并提供自愿留名与补登记私信草稿工具。
    /// Dedicated "Supporters" page in Settings: displays the live public thank-you roll and opt-in alias registration draft helper.
    /// </summary>
    public partial class ThanksPage : INavigableView<ThanksViewModel>
    {
        private CancellationTokenSource? _pageRefreshCts;
        private bool _isSubscribed;

        /// <summary>感谢名单页视图模型。 / View model for the Supporters page.</summary>
        public ThanksViewModel ViewModel { get; }

        /// <summary>
        /// 创建感谢名单页并绑定主题与视图模型。
        /// Creates the Supporters page and connects its theme palette and view model.
        /// </summary>
        /// <param name="viewModel">注入的感谢名单页视图模型。 / Injected Supporters page view model.</param>
        public ThanksPage(ThanksViewModel viewModel)
        {
            ViewModel = viewModel;
            ViewModel.MarshalToUi = action =>
            {
                if (Dispatcher.CheckAccess())
                    action();
                else
                    _ = Dispatcher.BeginInvoke(action);
            };
            DataContext = this;

            InitializeComponent();
            ApplyAccentPalette();
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            ViewModel.Activate();
            ApplyAccentPalette();

            if (!_isSubscribed)
            {
                _isSubscribed = true;
                ApplicationThemeManager.Changed += OnThemeChanged;
                SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
            }

            SettingsRevealAnimator.Play(sender as Panel);
            TriggerRefresh(force: false);
        }

        private void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            CancelPendingRefresh();
            ViewModel.Deactivate();
            if (Registration.Template?.FindName("GroupExpander", Registration) is Expander expander)
                expander.SetCurrentValue(Expander.IsExpandedProperty, false);
            PageScroll.ScrollToTop();

            if (_isSubscribed)
            {
                _isSubscribed = false;
                ApplicationThemeManager.Changed -= OnThemeChanged;
                SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            }
        }

        private void Sleeve_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var clip = new RectangleGeometry(new Rect(e.NewSize), 16, 16);
            clip.Freeze();
            Sleeve.Clip = clip;
        }

        private void Register_Click(object sender, RoutedEventArgs e)
        {
            Registration.Expand();
            Registration.UpdateLayout();
            Registration.BringIntoView();
            ThanksAlias.Focus();
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.Query = string.Empty;
            if (RollSearch.IsVisible) RollSearch.Focus();
        }

        private void Previous_Click(object sender, RoutedEventArgs e) => ViewModel.PreviousPage();

        private void Next_Click(object sender, RoutedEventArgs e) => ViewModel.NextPage();

        private void RefreshRoll_Click(object sender, RoutedEventArgs e) =>
            TriggerRefresh(force: true);

        private void CopyThanks_Click(object sender, RoutedEventArgs e)
        {
            if (!ViewModel.CanCopyDraft || string.IsNullOrEmpty(ViewModel.DraftPreview))
                return;

            try
            {
                Clipboard.SetText(ViewModel.DraftPreview);
                ViewModel.RecordCopySucceeded();
            }
            catch (ExternalException)
            {
                ViewModel.RecordCopyFailed();
                ThanksDraft.Focus();
                ThanksDraft.SelectAll();
            }
        }

        private void TriggerRefresh(bool force)
        {
            CancelPendingRefresh();
            var cts = new CancellationTokenSource();
            _pageRefreshCts = cts;
            _ = ViewModel.RefreshAsync(force, cts.Token);
        }

        private void CancelPendingRefresh()
        {
            if (_pageRefreshCts is null)
                return;

            try { _pageRefreshCts.Cancel(); }
            catch (ObjectDisposedException) { }
            _pageRefreshCts.Dispose();
            _pageRefreshCts = null;
        }

        private void OnThemeChanged(ApplicationTheme theme, Color accent) =>
            Dispatcher.InvokeAsync(ApplyAccentPalette);

        private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
                Dispatcher.InvokeAsync(ApplyAccentPalette);
        }

        private void ApplyAccentPalette()
        {
            bool highContrast = SystemParameters.HighContrast;
            bool dark = SettingsGlassPalette.ResolveAppDarkMode();

            Record.Visibility = highContrast ? Visibility.Collapsed : Visibility.Visible;
            Resources["ThanksInkBrush"] = highContrast ? SystemColors.WindowTextBrush
                : FrozenBrush(dark ? Color.FromRgb(255, 222, 165) : Color.FromRgb(116, 67, 22));
            Resources["ThanksTitleBrush"] = highContrast ? SystemColors.WindowTextBrush
                : FrozenBrush(dark ? Color.FromRgb(255, 232, 189) : Color.FromRgb(66, 39, 23));
            Resources["ThanksPaperInkBrush"] = highContrast ? SystemColors.WindowTextBrush
                : FrozenBrush(dark ? Color.FromRgb(226, 210, 192) : Color.FromRgb(94, 63, 36));
            Resources["ThanksButtonInkBrush"] = highContrast ? SystemColors.WindowBrush
                : FrozenBrush(dark ? Color.FromRgb(53, 36, 24) : Color.FromRgb(255, 248, 228));
            if (highContrast)
            {
                Resources["ThanksHeroWashBrush"] = SystemColors.WindowBrush;
                return;
            }

            var center = new Point(0.82, 1.34);
            var wash = new RadialGradientBrush
            {
                Center = center, GradientOrigin = center, RadiusX = .96, RadiusY = 1.55,
                GradientStops =
                {
                    new GradientStop(dark ? Color.FromRgb(143, 92, 44) : Color.FromRgb(211, 166, 103), 0),
                    new GradientStop(dark ? Color.FromRgb(70, 46, 29) : Color.FromRgb(246, 225, 188), .53),
                    new GradientStop(dark ? Color.FromRgb(38, 29, 25) : Color.FromRgb(255, 246, 226), 1)
                }
            };
            wash.Freeze();
            Resources["ThanksHeroWashBrush"] = wash;
        }

        private static SolidColorBrush FrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

    }

    // Keep each alias intact. Centre each line independently, including the final short line.
    internal sealed class SupporterLines : Panel
    {
        private const double Gap = 28;
        private const double Leading = 10;

        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (UIElement child in InternalChildren)
                child.Measure(new Size(availableSize.Width, double.PositiveInfinity));

            return LayoutLines(availableSize.Width, arrange: false);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            LayoutLines(finalSize.Width, arrange: true);
            return finalSize;
        }

        private Size LayoutLines(double width, bool arrange)
        {
            double widest = 0, y = 0;
            for (int first = 0; first < InternalChildren.Count;)
            {
                int end = first;
                double used = 0, height = 0;
                while (end < InternalChildren.Count)
                {
                    Size size = InternalChildren[end].DesiredSize;
                    double next = used + (end == first ? 0 : Gap) + size.Width;
                    if (end > first && next > width) break;
                    used = next;
                    height = Math.Max(height, size.Height);
                    end++;
                }

                // Balance the final pair by actual advances, including wide Latin aliases.
                if (end < InternalChildren.Count)
                {
                    double tail = 0;
                    for (int i = end; i < InternalChildren.Count && tail <= width; i++)
                        tail += (i == end ? 0 : Gap) + InternalChildren[i].DesiredSize.Width;
                    while (end - first > 1)
                    {
                        double move = InternalChildren[end - 1].DesiredSize.Width + Gap;
                        if (tail + move > width || used - tail <= move) break;
                        used -= move;
                        tail += move;
                        end--;
                    }
                }

                if (first > 0) y += Leading;
                if (arrange)
                {
                    double x = Math.Max(0, (width - used) / 2);
                    for (int i = first; i < end; i++)
                    {
                        UIElement child = InternalChildren[i];
                        Size size = child.DesiredSize;
                        child.Arrange(new Rect(x, y + (height - size.Height) / 2, size.Width, size.Height));
                        x += size.Width + Gap;
                    }
                }
                widest = Math.Max(widest, used);
                y += height;
                first = end;
            }
            return new Size(widest, y);
        }
    }
}
