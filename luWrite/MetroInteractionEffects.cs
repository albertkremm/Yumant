using Windows.UI.Xaml;

namespace Yumant
{
    /// <summary>
    /// Совместимый no-op маркер. Внешние scale-анимации отключены,
    /// чтобы кнопки использовали штатные состояния Windows 8/WinRT
    /// и не выходили за границы своих контейнеров.
    /// </summary>
    public static class MetroInteractionEffects
    {
        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached(
                "IsEnabled",
                typeof(bool),
                typeof(MetroInteractionEffects),
                new PropertyMetadata(false));

        public static bool GetIsEnabled(DependencyObject element)
        {
            if (element == null) return false;
            return (bool)element.GetValue(IsEnabledProperty);
        }

        public static void SetIsEnabled(DependencyObject element, bool value)
        {
            if (element == null) return;
            element.SetValue(IsEnabledProperty, value);
        }
    }
}
