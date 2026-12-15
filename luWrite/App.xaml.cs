
using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Controls;

namespace Yumant
{
    sealed partial class App : Application
    {
        internal static string PendingSearchQuery;

        // Windows 8.1 Search contract activation. The HomePage consumes
        // this value and applies it to the current Projects or Notes list.
        protected override void OnSearchActivated(SearchActivatedEventArgs args)
        {
            Frame rootFrame = GetRootFrame();
            PendingSearchQuery = args == null ? String.Empty : args.QueryText;
            if (!rootFrame.Navigate(typeof(HomePage), null))
                throw new Exception(YumantLocalization.T("Не удалось открыть Yumant для поиска."));
            Window.Current.Activate();
        }

        // Windows 8.1-compatible access to the system accent resource.
        // UISettings.GetColorValue is a Windows 10 API and must not be used by this project.
        internal static Color GetSystemAccentColor()
        {
            try
            {
                object value = Application.Current.Resources["YumantSystemAccentBrush"];
                SolidColorBrush brush = value as SolidColorBrush;
                if (brush != null) return brush.Color;
                if (value is Color) return (Color)value;
            }
            catch { }
            // Legacy Windows 8.1 fallback (Blueberry accent).
            return Color.FromArgb(255, 0, 120, 215);
        }

        // ComboBox controls are deliberately independent from the selected app theme:
        // the collapsed value, dropdown items and glyphs always use black on white.
        internal static void ApplyDropdownComboBoxPalette(ComboBox combo)
        {
            if (combo == null) return;

            Brush foreground = new SolidColorBrush(Colors.Black);
            Brush background = new SolidColorBrush(Colors.White);
            Brush border = new SolidColorBrush(Color.FromArgb(255, 183, 183, 183));

            combo.Foreground = foreground;
            combo.Background = background;
            combo.BorderBrush = border;

            try
            {
                if (Application.Current != null && Application.Current.Resources != null)
                {
                    Style itemStyle = Application.Current.Resources["YumantDropdownItemStyle"] as Style;
                    if (itemStyle != null) combo.ItemContainerStyle = itemStyle;
                }
            }
            catch { }

            for (int i = 0; i < combo.Items.Count; i++)
            {
                ComboBoxItem item = combo.Items[i] as ComboBoxItem;
                if (item != null) ApplyDropdownItemPalette(item);
            }
        }

        internal static void ApplyDropdownItemPalette(ComboBoxItem item)
        {
            if (item == null) return;

            Brush foreground = new SolidColorBrush(Colors.Black);
            item.Foreground = foreground;
            item.Background = new SolidColorBrush(Colors.White);

            DependencyObject content = item.Content as DependencyObject;
            if (content != null) ApplyDropdownContentForeground(content, foreground);
        }

        private static void ApplyDropdownContentForeground(DependencyObject element, Brush foreground)
        {
            if (element == null) return;

            TextBlock text = element as TextBlock;
            if (text != null) text.Foreground = foreground;

            Control control = element as Control;
            if (control != null) control.Foreground = foreground;

            SymbolIcon symbol = element as SymbolIcon;
            if (symbol != null) symbol.Foreground = foreground;

            try
            {
                int count = Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(element);
                for (int i = 0; i < count; i++)
                {
                    ApplyDropdownContentForeground(
                        Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(element, i), foreground);
                }
            }
            catch { }
        }

        // Updates mutable application brushes so WinRT popups and controls created
        // after a theme switch use the same palette as already-visible elements.
        internal static void ApplyUiPalette(bool lightTheme, Color foreground, Color controlBackground,
            Color border, Color subtleForeground, Color accent)
        {
            Color settingsForeground = lightTheme ? foreground : Colors.White;
            Color settingsToggleForeground = lightTheme ? foreground : Color.FromArgb(255, 240, 240, 240);
            SetBrushColor("YumantSettingsForegroundBrush", settingsForeground);
            SetBrushColor("YumantSettingsToggleForegroundBrush", settingsToggleForeground);
            Color popupBackground = lightTheme ? controlBackground : Color.FromArgb(255, 43, 43, 43);
            Color popupBorder = lightTheme ? border : Color.FromArgb(255, 110, 110, 110);
            Color disabledForeground = lightTheme ? subtleForeground : Color.FromArgb(255, 136, 136, 136);

            SetBrushColor("YumantSettingsBackgroundBrush", controlBackground);
            SetBrushColor("YumantSettingsPopupBackgroundBrush", popupBackground);
            SetBrushColor("YumantSettingsBorderBrush", border);
            SetBrushColor("YumantSettingsSubtleForegroundBrush", subtleForeground);
            SetBrushColor("YumantSettingsSelectedBackgroundBrush", lightTheme ? GetLightAccentSurface(accent, controlBackground) : Color.FromArgb(255, 90, 90, 90));

            // Explicitly synchronize native button glyphs and labels. This is
            // important for AppBarButton controls whose Foreground is inherited
            // from the Windows 8.1 theme template rather than set in XAML.
            SetBrushColor("AppBarItemForegroundThemeBrush", foreground);
            SetBrushColor("AppBarItemPointerOverForegroundThemeBrush", foreground);
            SetBrushColor("AppBarItemPressedForegroundThemeBrush", foreground);
            SetBrushColor("AppBarItemDisabledForegroundThemeBrush", disabledForeground);
            SetBrushColor("ButtonForegroundThemeBrush", foreground);
            SetBrushColor("ButtonPointerOverForegroundThemeBrush", foreground);
            SetBrushColor("ButtonPressedForegroundThemeBrush", foreground);
            SetBrushColor("ButtonDisabledForegroundThemeBrush", disabledForeground);
            SetBrushColor("TextBoxForegroundThemeBrush", foreground);
            SetBrushColor("TextBoxBackgroundThemeBrush", controlBackground);
            SetBrushColor("TextBoxBorderThemeBrush", border);
            SetBrushColor("TextBoxPlaceholderTextThemeBrush", subtleForeground);
            SetBrushColor("PasswordBoxForegroundThemeBrush", foreground);
            SetBrushColor("PasswordBoxBackgroundThemeBrush", controlBackground);
            SetBrushColor("PasswordBoxBorderThemeBrush", border);
            SetBrushColor("ComboBoxForegroundThemeBrush", Colors.Black);
            SetBrushColor("ComboBoxBackgroundThemeBrush", Colors.White);
            SetBrushColor("ComboBoxBorderThemeBrush", Color.FromArgb(255, 183, 183, 183));
            SetBrushColor("ListViewItemForegroundThemeBrush", foreground);
            SetBrushColor("ListViewItemPointerOverForegroundThemeBrush", foreground);
            SetBrushColor("ListViewItemSelectedForegroundThemeBrush", lightTheme ? foreground : Colors.White);
            SetBrushColor("ListViewItemSelectedBackgroundThemeBrush", lightTheme ? GetLightAccentSurface(accent, controlBackground) : Color.FromArgb(255, 90, 90, 90));
            SetBrushColor("MenuFlyoutItemForegroundThemeBrush", foreground);
            SetBrushColor("MenuFlyoutItemPointerOverForegroundThemeBrush", foreground);
            SetBrushColor("MenuFlyoutItemPressedForegroundThemeBrush", foreground);
            SetBrushColor("MenuFlyoutItemDisabledForegroundThemeBrush", disabledForeground);
            SetBrushColor("MenuFlyoutPresenterBackgroundThemeBrush", controlBackground);
            SetBrushColor("MenuFlyoutPresenterBorderThemeBrush", border);
            SetBrushColor("ToggleSwitchContentForegroundThemeBrush", foreground);
            SetBrushColor("ToggleSwitchHeaderForegroundThemeBrush", foreground);

            SetBrushColor("ComboBoxPopupBackgroundThemeBrush", Colors.White);
            SetBrushColor("ComboBoxPopupBorderThemeBrush", Color.FromArgb(255, 183, 183, 183));
            SetBrushColor("ComboBoxPopupForegroundThemeBrush", Colors.Black);
            SetBrushColor("ComboBoxItemForegroundThemeBrush", Colors.Black);
            SetBrushColor("ComboBoxItemSelectedForegroundThemeBrush", Colors.Black);
            SetBrushColor("ComboBoxItemPointerOverForegroundThemeBrush", Colors.Black);
            SetBrushColor("ComboBoxItemSelectedPointerOverForegroundThemeBrush", Colors.Black);
            SetBrushColor("ComboBoxItemDisabledForegroundThemeBrush", Colors.Black);
            SetBrushColor("ComboBoxItemSelectedBackgroundThemeBrush", Colors.White);
            SetBrushColor("ComboBoxItemPointerOverBackgroundThemeBrush", Colors.White);
            SetBrushColor("ComboBoxItemSelectedPointerOverBackgroundThemeBrush", Colors.White);
        }

        private static Color GetLightAccentSurface(Color accent, Color baseColor)
        {
            // A pale tint preserves the selected accent while blending into the
            // active light surface (plain, sepia or Solarized Light).
            return Color.FromArgb(255,
                (byte)(accent.R * 0.24 + baseColor.R * 0.76),
                (byte)(accent.G * 0.24 + baseColor.G * 0.76),
                (byte)(accent.B * 0.24 + baseColor.B * 0.76));
        }

        private static void SetBrushColor(string key, Color color)
        {
            try
            {
                if (Application.Current == null || Application.Current.Resources == null) return;
                SolidColorBrush brush = Application.Current.Resources[key] as SolidColorBrush;
                if (brush != null) brush.Color = color;
            }
            catch { }
        }
        public App()
        {
            YumantLocalization.Initialize();
            this.InitializeComponent();
            this.UnhandledException += App_UnhandledException;
            this.Suspending += OnSuspending;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
#if DEBUG
            if (System.Diagnostics.Debugger.IsAttached)
            {
                this.DebugSettings.EnableFrameRateCounter = true;
            }
#endif

            Frame rootFrame = GetRootFrame();

            if (rootFrame.Content == null)
            {
                rootFrame.Navigate(typeof(HomePage), e.Arguments);
            }

            Window.Current.Activate();
        }

        protected override void OnFileActivated(FileActivatedEventArgs e)
        {
            Frame rootFrame = GetRootFrame();

            if (e.Files != null && e.Files.Count > 0)
            {
                rootFrame.Navigate(typeof(HomePage), e.Files[0]);
            }
            else if (rootFrame.Content == null)
            {
                rootFrame.Navigate(typeof(HomePage), null);
            }

            Window.Current.Activate();
        }


        // Печатаем полное исключение и стек вызовов перед завершением приложения.
        // Не помечаем исключение как обработанное: это только диагностика, а не
        // попытка продолжить работу с потенциально повреждённым состоянием UI.
        private void App_UnhandledException(object sender, Windows.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            try
            {
                System.Diagnostics.Debug.WriteLine("========== YUMANT UNHANDLED EXCEPTION ==========");
                System.Diagnostics.Debug.WriteLine("Message: " + (e == null ? "<null>" : e.Message));
                if (e != null && e.Exception != null)
                    System.Diagnostics.Debug.WriteLine(e.Exception.ToString());
                System.Diagnostics.Debug.WriteLine("================================================");
            }
            catch { }
        }

        private Frame GetRootFrame()
        {
            Frame rootFrame = Window.Current.Content as Frame;

            if (rootFrame == null)
            {
                rootFrame = new Frame();

                rootFrame.Language = YumantLocalization.CultureName;

                Window.Current.Content = rootFrame;
            }

            return rootFrame;
        }

        private void OnSuspending(
            object sender,
            SuspendingEventArgs e)
        {
            var deferral =
                e.SuspendingOperation.GetDeferral();

            deferral.Complete();
        }
    }
}
