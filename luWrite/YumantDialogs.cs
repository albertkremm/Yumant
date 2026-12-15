using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;

namespace Yumant
{
    /// <summary>
    /// Диалоги на основе Popup, совместимые с Windows 8.1 / Windows RT 8.1.
    /// </summary>
    internal static class YumantDialogs
    {
        public static async Task<string> ShowTextInputAsync(
            string title,
            string placeholder,
            string initialText,
            string confirmLabel,
            Color accentColor)
        {
            Popup popup = new Popup();
            Border border = CreateDialogBorder(360);
            StackPanel panel = new StackPanel();

            TextBlock heading = new TextBlock
            {
                Text = YumantLocalization.T(title),
                FontSize = 20,
                Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                Margin = new Thickness(0, 0, 0, 14)
            };
            TextBox input = new TextBox
            {
                Text = initialText ?? String.Empty,
                PlaceholderText = YumantLocalization.T(placeholder),
                FontSize = 15,
                Background = GetPaletteBrush("YumantSettingsBackgroundBrush", Color.FromArgb(255, 41, 41, 41)),
                Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                BorderBrush = GetPaletteBrush("YumantSettingsBorderBrush", Color.FromArgb(255, 104, 104, 104))
            };

            TaskCompletionSource<string> completion = new TaskCompletionSource<string>();
            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            string confirmName = YumantLocalization.T(String.IsNullOrEmpty(confirmLabel) ? "Применить" : confirmLabel);
            AppBarButton cancel = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                Label = YumantLocalization.T("Отмена"),
                Icon = new SymbolIcon(Symbol.Cancel),
                Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                Margin = new Thickness(0, 0, 8, 0)
            };
            AppBarButton confirm = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                Label = confirmName,
                Icon = new SymbolIcon(Symbol.Accept),
                Foreground = new SolidColorBrush(GetReadableAccentColor(accentColor))
            };
            ToolTipService.SetToolTip(cancel, YumantLocalization.T("Отмена"));
            ToolTipService.SetToolTip(confirm, confirmName);
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(cancel, YumantLocalization.T("Отмена"));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(confirm, confirmName);
            cancel.Click += delegate
            {
                completion.TrySetResult(null);
                popup.IsOpen = false;
            };
            confirm.Click += delegate
            {
                completion.TrySetResult(input.Text);
                popup.IsOpen = false;
            };

            buttons.Children.Add(cancel);
            buttons.Children.Add(confirm);
            panel.Children.Add(heading);
            panel.Children.Add(input);
            panel.Children.Add(buttons);
            border.Child = panel;
            popup.Child = border;
            CenterPopup(popup, 360, 190);
            popup.IsOpen = true;
            input.Focus(FocusState.Programmatic);
            return await completion.Task;
        }

        public static async Task<string> ShowChoiceAsync(
            string title,
            string prompt,
            IList<string> choices,
            string selectedValue,
            Color accentColor)
        {
            Popup popup = new Popup();
            Border border = CreateDialogBorder(380);
            StackPanel panel = new StackPanel();

            TextBlock heading = new TextBlock
            {
                Text = YumantLocalization.T(title),
                FontSize = 20,
                Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                Margin = new Thickness(0, 0, 0, 10)
            };
            TextBlock description = new TextBlock
            {
                Text = YumantLocalization.T(prompt),
                TextWrapping = TextWrapping.Wrap,
                Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                Margin = new Thickness(0, 0, 0, 12)
            };
            ComboBox combo = new ComboBox
            {
                Height = 38,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = GetPaletteBrush("YumantSettingsBackgroundBrush", Color.FromArgb(255, 41, 41, 41)),
                Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                BorderBrush = GetPaletteBrush("YumantSettingsBorderBrush", Color.FromArgb(255, 104, 104, 104))
            };

            if (choices != null)
            {
                foreach (string choice in choices)
                    combo.Items.Add(new ComboBoxItem
                    {
                        Content = YumantLocalization.T(choice),
                        Tag = choice,
                        Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                        Background = GetPaletteBrush("YumantSettingsPopupBackgroundBrush", Color.FromArgb(255, 43, 47, 55))
                    });
            }

            int selectedIndex = -1;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                ComboBoxItem choiceItem = combo.Items[i] as ComboBoxItem;
                if (choiceItem != null && String.Equals(choiceItem.Tag as string, selectedValue, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIndex = i;
                    break;
                }
            }
            combo.SelectedIndex = selectedIndex >= 0 ? selectedIndex : (combo.Items.Count > 0 ? 0 : -1);

            panel.Children.Add(heading);
            panel.Children.Add(description);
            panel.Children.Add(combo);

            TaskCompletionSource<string> completion = new TaskCompletionSource<string>();
            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            AppBarButton cancel = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                Label = YumantLocalization.T("Отмена"),
                Icon = new SymbolIcon(Symbol.Cancel),
                Foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White),
                Margin = new Thickness(0, 0, 8, 0)
            };
            AppBarButton confirm = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                Label = YumantLocalization.T("Создать"),
                Icon = new SymbolIcon(Symbol.Accept),
                Foreground = new SolidColorBrush(GetReadableAccentColor(accentColor))
            };
            ToolTipService.SetToolTip(cancel, YumantLocalization.T("Отмена"));
            ToolTipService.SetToolTip(confirm, YumantLocalization.T("Создать"));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(cancel, YumantLocalization.T("Отмена"));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(confirm, YumantLocalization.T("Создать"));
            cancel.Click += delegate
            {
                completion.TrySetResult(null);
                popup.IsOpen = false;
            };
            confirm.Click += delegate
            {
                ComboBoxItem selectedChoice = combo.SelectedItem as ComboBoxItem;
                completion.TrySetResult(selectedChoice == null ? null : selectedChoice.Tag as string);
                popup.IsOpen = false;
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(confirm);
            panel.Children.Add(buttons);

            border.Child = panel;
            popup.Child = border;
            CenterPopup(popup, 380, 240);
            popup.IsOpen = true;
            return await completion.Task;
        }

        private static Color GetReadableAccentColor(Color accent)
        {
            SolidColorBrush foreground = GetPaletteBrush("YumantSettingsForegroundBrush", Colors.White);
            Color foregroundColor = foreground.Color;
            if (foregroundColor.R < 128 && foregroundColor.G < 128 && foregroundColor.B < 128)
                return Color.FromArgb(255,
                    (byte)(accent.R * 0.72),
                    (byte)(accent.G * 0.72),
                    (byte)(accent.B * 0.72));
            return accent;
        }

        private static SolidColorBrush GetPaletteBrush(string key, Color fallback)
        {
            try
            {
                SolidColorBrush brush = Application.Current.Resources[key] as SolidColorBrush;
                if (brush != null) return brush;
            }
            catch { }
            return new SolidColorBrush(fallback);
        }

        private static Border CreateDialogBorder(double width)
        {
            return new Border
            {
                Width = width,
                Padding = new Thickness(20),
                Background = GetPaletteBrush("YumantSettingsBackgroundBrush", Color.FromArgb(255, 43, 47, 55)),
                BorderBrush = GetPaletteBrush("YumantSettingsBorderBrush", Color.FromArgb(255, 75, 80, 90)),
                BorderThickness = new Thickness(1)
            };
        }

        private static void CenterPopup(Popup popup, double width, double height)
        {
            Rect bounds = Window.Current.Bounds;
            popup.HorizontalOffset = Math.Max(0, (bounds.Width - width) / 2);
            popup.VerticalOffset = Math.Max(0, (bounds.Height - height) / 2);
        }
    }
}
