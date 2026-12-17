
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Windows.UI.Xaml.Input;
using Windows.UI.Popups;

namespace Yumant
{
    public sealed partial class HomePage
    {
        private sealed class GraphNote
        {
            public StorageFile File;
            public string Title;
            public bool IsCurrentYearDiary;
            public bool IsCalendarDiary;
            public bool IsIndexNote;
            public bool IsProfilesNote;
            public bool IsPlacesNote;
            public int IncomingLinkCount;

            public readonly List<string> LinkNames =
                new List<string>();
        }

        private sealed class GraphCacheEntry
        {
            public long ModifiedTicks;
            public List<string> Links = new List<string>();
        }

        private sealed class GraphVisualNode
        {
            public string Title;
            public StorageFile File;

            public double X;
            public double Y;

            public double VelocityX;
            public double VelocityY;

            public double Phase;
            public double Radius;

            public int Index;

            public Ellipse Dot;
            public TextBlock Label;

            public bool IsMissing;
            public bool VisualAttached;
        }

        private sealed class GraphVisualEdge
        {
            public GraphVisualNode First;
            public GraphVisualNode Second;

            public int FirstIndex;
            public int SecondIndex;

            public Line Shape;
            public bool VisualAttached;
        }

        private const string GraphCacheFileName =
            "Yumant_DiaryGraphCache.dat";

        private Dictionary<string, GraphCacheEntry> graphCache =
            new Dictionary<string, GraphCacheEntry>(
                StringComparer.OrdinalIgnoreCase);

        // Titles of every file in the diary library, including date notes outside
        // the selected graph period. This prevents links to an existing off-period
        // note from being rendered as a missing (ghost) node.
        private readonly HashSet<string> graphKnownFileTitles =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private bool graphCacheLoaded;
        private bool graphRefreshRunning;
        private bool graphRefreshPending;
        private volatile int graphRefreshGeneration;
        private const string GraphLayoutCacheFileName = "Yumant_DiaryGraphLayout.dat";
        private readonly Dictionary<string, Tuple<double, double>> graphLayoutCache =
            new Dictionary<string, Tuple<double, double>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<GraphVisualNode> graphFixedLayoutNodes = new HashSet<GraphVisualNode>();
        private bool graphLayoutCacheLoaded;

        private bool graphAnimationRunning;
        private bool graphPaused;

        // Автоматическая остановка после стабилизации.
        private bool graphSettled;

        private long graphLastFrameTicks;
        private double graphFrameAccumulator;
        private double graphStableTime;

        private bool graphModelInitialized;
        private string graphModelSignature;

        private bool graphProgressGuardRunning;
        private double graphNodeScale = 1.0;
        private double graphDistanceScale = 1.0;
        private string graphContentMode = "Diary";
        private bool graphShowUnconnected;
        private bool graphOnlyCreated = true;

        private readonly List<GraphVisualNode> graphNodes =
            new List<GraphVisualNode>();

        private readonly List<GraphVisualEdge> graphEdges =
            new List<GraphVisualEdge>();

        // Перетаскивание узлов мышью и касанием.
        private GraphVisualNode graphDraggingNode;
        private uint graphDraggingPointerId;
        private double graphDragOffsetX;
        private double graphDragOffsetY;
        private double graphDragStartPointerX;
        private double graphDragStartPointerY;
        private bool graphDragMoved;
        private bool graphPointerHandlersAttached;
        private ManipulationModes graphPreviousScrollManipulationMode = ManipulationModes.System;
        private bool graphScrollManipulationModeSaved;
        private const double GraphDragThreshold = 8.0;

        private const double GraphCanvasWidth = 1300;
        private const double GraphCanvasHeight = 1000;

        private const double GraphCenterX = 650;
        private const double GraphCenterY = 450;

        private const double GraphRepulsion = 18000;
        private const double GraphSpringStrength = 0.018;
        private const double GraphDamping = 0.985;

        // ---------------------------------------------------------
        // ОПТИМИЗАЦИЯ ФИЗИКИ
        // ---------------------------------------------------------

        // Физика рассчитывается максимум 30 раз в секунду.
        private const double GraphSimulationInterval = 1.0 / 12.0; // 12 Гц: меньше нагрузка на Tegra 3

        // Пространственная сетка.
        private const double GraphSpatialCellSize = 200;

        // Отталкивание действует только на близкие узлы.
        private const double GraphRepulsionDistance = 300;

        // Скорость, ниже которой граф считается стабилизированным.
        private const double GraphStableSpeed = 2.0;

        // Сколько времени узлы должны оставаться спокойными.
        private const double GraphStableDuration = 1.5;

        // Переиспользуемые массивы сил.
        private double[] graphForceX = new double[0];
        private double[] graphForceY = new double[0];

        // Пространственная сетка.
        private readonly Dictionary<long, List<int>> graphSpatialGrid =
            new Dictionary<long, List<int>>();

        // Пул списков ячеек, чтобы не создавать их каждый кадр.
        private readonly List<List<int>> graphSpatialCellPool =
            new List<List<int>>();

        private int graphSpatialCellCount;

        // ---------------------------------------------------------
        // ПЕРЕКЛЮЧЕНИЕ СТРАНИЦЫ И СКРЫТИЕ ИНДИКАТОРА ЗАГРУЗКИ
        // ---------------------------------------------------------

        private async void OnHomePageChanged()
        {
            // Перед уходом из раздела «Проекты» сохраняем текст боковой заметки,
            // чтобы раздел «Заметки» сразу увидел созданный корневой файл проекта.
            if (!IsHomePageSelected("Projects"))
                await SaveCurrentProjectSidebarNoteAsync();

            // Сразу скрываем/показываем индикаторы, не дожидаясь завершения чтения графа.
            UpdateGraphPageChrome();

            if (IsHomePageSelected("Diary"))
            {
                await RefreshHomeFromCacheAsync();
            }
            else if (IsHomePageSelected("Projects"))
            {
                if (currentProjectFolder != null)
                {
                    // The root project note can also be edited from the Notes page.
                    // Reload it on re-entry so the sidebar never shows stale text or
                    // overwrites a newer version from the project-notes library.
                    await SaveCurrentProjectSidebarNoteAsync();
                    await LoadProjectSidebarNoteAsync(currentProjectFolder);
                    await ShowProjectChaptersAsync(currentProjectFolder);
                }
                else
                    await RefreshProjectsFromCacheAsync(null);
            }
            else if (IsHomePageSelected("Notes"))
            {
                await RefreshProjectNotesPageAsync();
            }
            else if (IsHomePageSelected("Statistics"))
            {
                await RefreshStatisticsAsync();
            }
            else if (IsHomePageSelected("Graph"))
            {
                await RefreshNotesGraphAsync();
            }
            else if (IsHomePageSelected("Summary"))
            {
                await RefreshYearlySummaryAsync();
            }

            // Даём XAML обновить активную область, затем применяем общий акцент.
            await Task.Yield();
            ApplyStoredAccentColor();
        }

        // Цвет подписей графа синхронизируется с темой независимо от того,
        // когда именно были созданы визуальные узлы.
        private Color GetGraphLabelForegroundColor()
        {
            // Graph labels use the same dark text tone as the active light palette,
            // while dark themes retain their original light foreground.
            return GetHomeThemeForeground();
        }

        private void UpdateGraphLabelTheme()
        {
            Brush brush = new SolidColorBrush(
                GetGraphLabelForegroundColor());

            if (GraphPageRoot != null)
                ApplyGraphTextForeground(GraphPageRoot, brush);

            // На случай, если часть узлов ещё не добавлена в Canvas.
            foreach (GraphVisualNode node in graphNodes)
            {
                if (node != null && node.Label != null)
                    node.Label.Foreground = brush;
            }
        }

        private void ApplyGraphTextForeground(
            DependencyObject element,
            Brush foreground)
        {
            if (element == null)
                return;

            TextBlock text = element as TextBlock;
            if (text != null)
                text.Foreground = foreground;

            Control control = element as Control;
            if (control != null)
                control.Foreground = foreground;

            int childCount =
                Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(element);

            for (int i = 0; i < childCount; i++)
            {
                ApplyGraphTextForeground(
                    Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(element, i),
                    foreground);
            }
        }

        private void EnsureGraphPointerHandlers()
        {
            if (NotesGraphCanvas == null || graphPointerHandlersAttached)
                return;

            // Захват выполняется на Canvas, чтобы ScrollViewer не забирал
            // touch-жест у узла во время перемещения на Surface RT.
            NotesGraphCanvas.AddHandler(
                UIElement.PointerPressedEvent,
                new PointerEventHandler(GraphCanvas_PointerPressed),
                true);
            NotesGraphCanvas.AddHandler(
                UIElement.PointerMovedEvent,
                new PointerEventHandler(GraphCanvas_PointerMoved),
                true);
            NotesGraphCanvas.AddHandler(
                UIElement.PointerReleasedEvent,
                new PointerEventHandler(GraphCanvas_PointerReleased),
                true);
            NotesGraphCanvas.AddHandler(
                UIElement.PointerCanceledEvent,
                new PointerEventHandler(GraphCanvas_PointerCanceled),
                true);
            NotesGraphCanvas.AddHandler(
                UIElement.PointerCaptureLostEvent,
                new PointerEventHandler(GraphCanvas_PointerCaptureLost),
                true);
            graphPointerHandlersAttached = true;
        }

        private GraphVisualNode FindGraphNodeFromPointerSource(object source)
        {
            DependencyObject current = source as DependencyObject;

            while (current != null && current != NotesGraphCanvas)
            {
                FrameworkElement element = current as FrameworkElement;
                if (element != null)
                {
                    GraphVisualNode node = element.Tag as GraphVisualNode;
                    if (node != null)
                        return node;
                }

                current = Windows.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
            }

            return null;
        }

        private void UpdateGraphPageChrome()
        {
            LoadGraphSettings();
            UpdateGraphPeriodText();
            bool graphPageSelected =
                IsHomePageSelected("Graph");

            if (graphPageSelected)
            {
                HideGraphPageProgress();

                if (!graphProgressGuardRunning)
                {
                    CompositionTarget.Rendering +=
                        GraphProgressGuard_Rendering;

                    graphProgressGuardRunning = true;
                }
            }
            else
            {
                if (graphProgressGuardRunning)
                {
                    CompositionTarget.Rendering -=
                        GraphProgressGuard_Rendering;

                    graphProgressGuardRunning = false;
                }

                bool showProgress = isSyncing;

                if (LoadingProgressBar != null)
                {
                    LoadingProgressBar.Visibility =
                        showProgress
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                }
            }

            UpdateGraphPeriodText();
            UpdateGraphPauseButton();
        }

        private void HideGraphPageProgress()
        {
            if (LoadingProgressBar != null)
                LoadingProgressBar.Visibility = Visibility.Collapsed;
        }

        private void GraphProgressGuard_Rendering(
            object sender,
            object e)
        {
            if (!isHomeActive ||
                !IsHomePageSelected("Graph"))
            {
                CompositionTarget.Rendering -=
                    GraphProgressGuard_Rendering;

                graphProgressGuardRunning = false;
                return;
            }

            HideGraphPageProgress();
        }

        // ---------------------------------------------------------
        // ПАУЗА И ПРОДОЛЖЕНИЕ
        // ---------------------------------------------------------

        // ---------------------------------------------------------
        // ТРЁХМЕСЯЧНЫЕ ПЕРИОДЫ ГРАФА
        // ---------------------------------------------------------

        // Первый день выбранного квартала (3 месяца: янв-мар, апр-июн, ...).
        private string graphPeriodMode = "Season";
        private DateTime graphPeriodStart = GetGraphPeriodStart(DateTime.Today, "Season");

        private static int GetGraphPeriodMonths(string mode)
        {
            if (mode == "HalfYear") return 6;
            if (mode == "Year") return 12;
            return 3;
        }

        private static DateTime GetGraphPeriodStart(DateTime date, string mode)
        {
            if (mode == "Year") return new DateTime(date.Year, 1, 1);
            if (mode == "HalfYear") return new DateTime(date.Year, date.Month <= 6 ? 1 : 7, 1);
            if (date.Month == 12 || date.Month <= 2)
                return new DateTime(date.Month == 12 ? date.Year : date.Year - 1, 12, 1);
            if (date.Month <= 5) return new DateTime(date.Year, 3, 1);
            if (date.Month <= 8) return new DateTime(date.Year, 6, 1);
            return new DateTime(date.Year, 9, 1);
        }

        private bool IsInGraphPeriod(DateTime date)
        {
            return date >= graphPeriodStart &&
                date < graphPeriodStart.AddMonths(GetGraphPeriodMonths(graphPeriodMode));
        }

        private void UpdateGraphPeriodText()
        {
            if (GraphPeriodText == null) return;
            DateTime end = graphPeriodStart.AddMonths(GetGraphPeriodMonths(graphPeriodMode)).AddDays(-1);
            System.Globalization.CultureInfo ru = new System.Globalization.CultureInfo("ru-RU");
            if (graphPeriodMode == "Season")
            {
                string[] seasons = new string[] { YumantLocalization.T("Зима"), YumantLocalization.T("Весна"), YumantLocalization.T("Лето"), YumantLocalization.T("Осень") };
                int month = graphPeriodStart.Month;
                int seasonIndex = month == 12 ? 0 : month == 3 ? 1 : month == 6 ? 2 : 3;
                string seasonYear = graphPeriodStart.Year.ToString();
                if (month == 12) seasonYear += "/" + end.Year.ToString();
                GraphPeriodText.Text = YumantLocalization.T(seasons[seasonIndex]) + " " + seasonYear;
            }
            else if (graphPeriodMode == "Year") GraphPeriodText.Text = graphPeriodStart.Year.ToString();
            else GraphPeriodText.Text = (graphPeriodStart.Month == 1 ? "I" : "II") + YumantLocalization.T(" полугодие ") + graphPeriodStart.Year.ToString();
            if (GraphPeriodNextButton != null)
                GraphPeriodNextButton.IsEnabled = graphPeriodStart < GetGraphPeriodStart(DateTime.Today, graphPeriodMode);
        }

        private void GraphPeriodModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GraphPeriodModeComboBox == null || GraphPeriodModeComboBox.SelectedItem == null) return;
            ComboBoxItem selected = GraphPeriodModeComboBox.SelectedItem as ComboBoxItem;
            if (selected == null || selected.Tag == null) return;
            string nextMode = selected.Tag.ToString();
            if (nextMode == graphPeriodMode) return;
            graphPeriodMode = nextMode;
            graphPeriodStart = GetGraphPeriodStart(graphPeriodStart, graphPeriodMode);
            graphModelInitialized = false;
            graphModelSignature = null;
            try
            {
                Windows.Storage.ApplicationData.Current.LocalSettings.Values["GraphPeriodMode"] = graphPeriodMode;
                Windows.Storage.ApplicationData.Current.LocalSettings.Values["GraphPeriodStart"] = graphPeriodStart.Ticks;
            }
            catch { }
            UpdateGraphPeriodText();
            var refresh = RefreshNotesGraphAsync();
        }

        private void LoadGraphSettings()
        {
            try
            {
                var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
                if (values.ContainsKey("GraphNodeScale")) graphNodeScale = Convert.ToDouble(values["GraphNodeScale"]);
                if (values.ContainsKey("GraphDistanceScale")) graphDistanceScale = Convert.ToDouble(values["GraphDistanceScale"]);
                if (values.ContainsKey("GraphContentMode")) graphContentMode = values["GraphContentMode"].ToString();
                if (values.ContainsKey("GraphShowUnconnected")) graphShowUnconnected = Convert.ToBoolean(values["GraphShowUnconnected"]);
                if (values.ContainsKey("GraphOnlyCreated")) graphOnlyCreated = Convert.ToBoolean(values["GraphOnlyCreated"]);
                if (values.ContainsKey("GraphPeriodMode")) graphPeriodMode = values["GraphPeriodMode"].ToString();
                if (values.ContainsKey("GraphPeriodStart")) graphPeriodStart = GetGraphPeriodStart(new DateTime(Convert.ToInt64(values["GraphPeriodStart"])), graphPeriodMode);
                else graphPeriodStart = GetGraphPeriodStart(DateTime.Today, graphPeriodMode);
                if (GraphPeriodModeComboBox != null)
                {
                    foreach (object value in GraphPeriodModeComboBox.Items)
                    {
                        ComboBoxItem item = value as ComboBoxItem;
                        if (item != null && item.Tag != null && item.Tag.ToString() == graphPeriodMode)
                        { GraphPeriodModeComboBox.SelectedItem = item; break; }
                    }
                    if (GraphPeriodModeComboBox.SelectedItem == null) GraphPeriodModeComboBox.SelectedIndex = 0;
                }
            }
            catch { }
        }

        private async void GraphSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            LoadGraphSettings();
            StackPanel panel = new StackPanel { Width = 360 };
            TextBlock heading = new TextBlock { Text = YumantLocalization.T("Состав графа"), FontSize = 16 }; panel.Children.Add(heading);
            ComboBox mode = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            mode.Items.Add(new ComboBoxItem { Content = YumantLocalization.T("Дневник"), Tag = "Diary" });
            mode.Items.Add(new ComboBoxItem { Content = YumantLocalization.T("Подробный граф"), Tag = "Detailed" });
            mode.Items.Add(new ComboBoxItem { Content = YumantLocalization.T("Полный граф"), Tag = "Full" });
            foreach (ComboBoxItem item in mode.Items) if ((string)item.Tag == graphContentMode) mode.SelectedItem = item;
            if (mode.SelectedItem == null) mode.SelectedIndex = 0; panel.Children.Add(mode);
            TextBlock nodeLabel = new TextBlock { Text = YumantLocalization.T("Размер узлов") }; panel.Children.Add(nodeLabel);
            Slider nodeSize = new Slider { Minimum = 0.6, Maximum = 1.8, StepFrequency = 0.1, Value = graphNodeScale }; panel.Children.Add(nodeSize);
            TextBlock distanceLabel = new TextBlock { Text = YumantLocalization.T("Расстояние между узлами") }; panel.Children.Add(distanceLabel);
            Slider distance = new Slider { Minimum = 0.65, Maximum = 1.8, StepFrequency = 0.05, Value = graphDistanceScale }; panel.Children.Add(distance);
            ToggleSwitch unconnected = new ToggleSwitch { Header = YumantLocalization.T("Показать объекты без связей"), IsOn = graphShowUnconnected, Visibility = graphContentMode == "Full" ? Visibility.Visible : Visibility.Collapsed };
            ToggleSwitch created = new ToggleSwitch { Header = YumantLocalization.T("Только созданные заметки"), IsOn = graphOnlyCreated, Visibility = graphContentMode == "Full" ? Visibility.Visible : Visibility.Collapsed };
            panel.Children.Add(unconnected); panel.Children.Add(created);
            TextBlock warning = new TextBlock { Text = YumantLocalization.T("Полный граф отключён на Surface RT / Surface 2 и слабых устройствах. Если модель процессора не удаётся надёжно определить, используйте режим Дневник или Подробный граф."), TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = new SolidColorBrush(Colors.Gray), Visibility = graphContentMode == "Full" ? Visibility.Visible : Visibility.Collapsed };
            mode.SelectionChanged += delegate { ComboBoxItem m = mode.SelectedItem as ComboBoxItem; bool full = m != null && (string)m.Tag == "Full"; unconnected.Visibility = full ? Visibility.Visible : Visibility.Collapsed; created.Visibility = full ? Visibility.Visible : Visibility.Collapsed; warning.Visibility = full ? Visibility.Visible : Visibility.Collapsed; };
            panel.Children.Add(warning);
            bool accepted = await ShowCompatDialogAsync(
                "Настройки графа",
                panel,
                "Применить",
                "Отмена");

            if (!accepted) return;
            ComboBoxItem selected = mode.SelectedItem as ComboBoxItem;
            graphContentMode = selected == null ? "Diary" : selected.Tag.ToString();
            if (graphContentMode == "Full" && IsLowEndGraphDevice())
            {
                MessageDialog blocked = new MessageDialog(YumantLocalization.T("Полный граф недоступен на Surface RT, Surface 2 и устройствах с процессорами ниже Intel Core i3. Выберите режим Дневник или Подробный граф.")); await blocked.ShowAsync(); graphContentMode = "Diary";
            }
            graphNodeScale = nodeSize.Value; graphDistanceScale = distance.Value;
            graphShowUnconnected = graphContentMode == "Full" && unconnected.IsOn;
            graphOnlyCreated = graphContentMode == "Full" ? created.IsOn : true;
            var values = Windows.Storage.ApplicationData.Current.LocalSettings.Values;
            values["GraphNodeScale"] = graphNodeScale; values["GraphDistanceScale"] = graphDistanceScale; values["GraphContentMode"] = graphContentMode; values["GraphShowUnconnected"] = graphShowUnconnected; values["GraphOnlyCreated"] = graphOnlyCreated;
            await RefreshNotesGraphAsync();
        }

        private bool IsLowEndGraphDevice()
        {
            try
            {
                string model = new Windows.Security.ExchangeActiveSyncProvisioning
                    .EasClientDeviceInformation().SystemProductName ?? "";

                // Явно блокируем полный граф на Surface RT и Surface 2.
                if (model.IndexOf("Surface RT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    model.IndexOf("Surface 2", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

                // Windows RT работает как 32-разрядный процесс. IntPtr.Size
                // доступен в целевом API и не требует AnalyticsInfo.
                // Это консервативная проверка: она также блокирует 32-bit Windows.
                if (IntPtr.Size == 4)
                    return true;

                // Не разрешаем полный граф на устройствах с менее чем четырьмя
                // логическими процессорами.
                if (Environment.ProcessorCount < 4)
                    return true;

                return false;
            }
            catch
            {
                // Если характеристики устройства определить не удалось,
                // выбираем безопасный облегчённый режим.
                return true;
            }
        }

        private async void GraphPeriodPreviousButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await ChangeGraphPeriodAsync(-GetGraphPeriodMonths(graphPeriodMode));
        }

        private async void GraphPeriodNextButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            await ChangeGraphPeriodAsync(GetGraphPeriodMonths(graphPeriodMode));
        }

        private async Task ChangeGraphPeriodAsync(int months)
        {
            DateTime next = graphPeriodStart.AddMonths(months);

            DateTime currentPeriod = GetGraphPeriodStart(DateTime.Today, graphPeriodMode);
            if (next > currentPeriod) return;

            graphPeriodStart = next;
            try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["GraphPeriodStart"] = graphPeriodStart.Ticks; } catch { }
            UpdateGraphPeriodText();

            // Другой период — другой набор записей: пересобираем модель.
            graphModelInitialized = false;
            graphModelSignature = null;
            await RefreshNotesGraphAsync();
        }

        private void GraphPauseButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            // Static graph: there is no running animation to pause.
            graphPaused = false;
            graphSettled = true;
            UpdateGraphPauseButton();
        }

        private async void GraphRefreshButton_Click(object sender, RoutedEventArgs e)
        {
            // Принудительное обновление: пересобираем модель из Index, Places,
            // Profiles и дневника. Сигнатура сбрасывается, чтобы не пропустить скан.
            graphModelInitialized = false;
            graphModelSignature = null;
            graphPaused = false;
            graphSettled = false;
            StopGraphAnimation();
            UpdateGraphPauseButton();
            await RefreshNotesGraphAsync();
        }

        private void LoadGraphNodesImmediately()
        {
            if (NotesGraphCanvas == null)
                return;

            EnsureGraphPointerHandlers();
            UpdateGraphLabelTheme();

            graphPaused = false;
            graphSettled = true;
            StopGraphAnimation();

            NotesGraphCanvas.Children.Clear();
            foreach (GraphVisualNode node in graphNodes)
                node.VisualAttached = false;
            foreach (GraphVisualEdge edge in graphEdges)
                edge.VisualAttached = false;

            // Все подписи выбранного периода добавляются сразу вместе с узлами.
            // Виртуализация подписей отключена: при ограничении модели тремя
            // месяцами их количество остаётся контролируемым.
            foreach (GraphVisualEdge edge in graphEdges)
            {
                edge.Shape.X1 = edge.First.X;
                edge.Shape.Y1 = edge.First.Y;
                edge.Shape.X2 = edge.Second.X;
                edge.Shape.Y2 = edge.Second.Y;
                NotesGraphCanvas.Children.Add(edge.Shape);
                edge.VisualAttached = true;
            }

            foreach (GraphVisualNode node in graphNodes)
            {
                NotesGraphCanvas.Children.Add(node.Dot);
                NotesGraphCanvas.Children.Add(node.Label);
                node.Label.Visibility = Visibility.Visible;
                node.VisualAttached = true;
                UpdateGraphNodePosition(node);
            }

            UpdateGraphVirtualization();
            UpdateGraphPauseButton();
        }

        private void UpdateGraphPauseButton()
        {
            if (GraphPauseButton == null)
                return;

            GraphPauseButton.Content = new SymbolIcon(Symbol.Pause);
            GraphPauseButton.IsEnabled = false;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(GraphPauseButton, YumantLocalization.T("Граф статичный"));
            ToolTipService.SetToolTip(GraphPauseButton, YumantLocalization.T("Граф статичный"));
        }

        // ---------------------------------------------------------
        // ОБНОВЛЕНИЕ ГРАФА
        // ---------------------------------------------------------

        // ---------------------------------------------------------
        // ПРОГРЕСС ЗАГРУЗКИ ГРАФА (только текст в углу страницы графа)
        // ---------------------------------------------------------

        private int graphProgressValue = -1;

        private void SetGraphProgress(int percent)
        {
            if (GraphProgressText == null)
                return;

            if (percent < 0)
                percent = 0;

            if (percent >= 100)
            {
                graphProgressValue = -1;
                GraphProgressText.Visibility = Visibility.Collapsed;
                return;
            }

            if (percent == graphProgressValue)
                return;

            graphProgressValue = percent;
            GraphProgressText.Text = YumantLocalization.T("Граф: ") + percent.ToString() + "%";
            GraphProgressText.Visibility = Visibility.Visible;
        }

        private async Task RefreshNotesGraphAsync()
        {
            if (NotesGraphCanvas == null) return;
            if (graphRefreshRunning)
            {
                graphRefreshPending = true;
                return;
            }

            int refreshGeneration = graphRefreshGeneration;
            graphRefreshRunning = true;
            UpdateGraphPeriodText();
            LoadGraphSettings();
            SetGraphProgress(0);

            try
            {
                List<GraphNote> notes = await CollectDiaryGraphNotesAsync(refreshGeneration);
                if (refreshGeneration != graphRefreshGeneration) return;

                SetGraphProgress(70);
                string newSignature = CreateGraphModelSignature(notes);

                if (graphModelInitialized &&
                    String.Equals(graphModelSignature, newSignature, StringComparison.Ordinal))
                    return;

                SetGraphProgress(80);
                await Task.Delay(20);
                if (refreshGeneration != graphRefreshGeneration) return;

                await LoadGraphLayoutCacheAsync(refreshGeneration);
                if (refreshGeneration != graphRefreshGeneration) return;

                BuildDiaryGraph(notes);
                await SaveGraphLayoutCacheAsync(refreshGeneration);
                if (refreshGeneration != graphRefreshGeneration) return;

                graphModelSignature = newSignature;
                graphModelInitialized = true;
            }
            catch
            {
            }
            finally
            {
                graphRefreshRunning = false;
                SetGraphProgress(100);
                if (graphRefreshPending && IsHomePageSelected("Graph"))
                {
                    graphRefreshPending = false;
                    var pendingRefresh = RefreshNotesGraphAsync();
                }
                else graphRefreshPending = false;
            }
        }

        private string CreateGraphModelSignature(
            List<GraphNote> notes)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("PERIOD|").Append(graphPeriodMode).Append('|').Append(graphPeriodStart.Ticks).AppendLine();

            if (notes == null)
                return builder.ToString();

            foreach (GraphNote note in notes
                .Where(n => n != null && n.File != null)
                .OrderBy(
                    n => n.File.Path,
                    StringComparer.OrdinalIgnoreCase))
            {
                builder.Append(
                    Convert.ToBase64String(
                        Encoding.UTF8.GetBytes(note.File.Path)));

                builder.Append('|');

                builder.Append(
                    Convert.ToBase64String(
                        Encoding.UTF8.GetBytes(note.Title ?? "")));

                builder.Append('|');
                builder.Append(note.IsIndexNote ? "1" : "0");

                builder.Append('|');
                builder.Append(note.IsProfilesNote ? "1" : "0");

                builder.Append('|');
                builder.Append(note.IsPlacesNote ? "1" : "0");

                builder.Append('|');
                builder.Append(note.IsCurrentYearDiary ? "1" : "0");

                foreach (string link in note.LinkNames
                    .OrderBy(
                        s => s,
                        StringComparer.OrdinalIgnoreCase))
                {
                    builder.Append('|');

                    builder.Append(
                        Convert.ToBase64String(
                            Encoding.UTF8.GetBytes(link)));
                }

                builder.AppendLine();
            }

            // Добавления/удаления файлов вне периода меняют только разрешение
            // ссылок (ghost или существующая заметка), поэтому этот набор тоже
            // входит в подпись модели и заставляет граф обновиться при изменении.
            builder.AppendLine("#KNOWN-FILE-TITLES#");
            foreach (string knownTitle in graphKnownFileTitles
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
            {
                builder.Append(Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(knownTitle ?? "")));
                builder.AppendLine();
            }

            return builder.ToString();
        }

        // ---------------------------------------------------------
        // СБОР ЗАМЕТОК ДНЕВНИКА И СПЕЦИАЛЬНЫХ ПАПОК
        // ---------------------------------------------------------

        private async Task<List<GraphNote>>
            CollectDiaryGraphNotesAsync(int refreshGeneration)
        {
            List<GraphNote> notes = new List<GraphNote>();
            if (refreshGeneration != graphRefreshGeneration) return notes;
            await LoadGraphCacheAsync(refreshGeneration);
            if (refreshGeneration != graphRefreshGeneration) return notes;

            HashSet<string> livePaths =
                new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);

            HashSet<string> addedPaths =
                new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);

            // Используем постоянный индекс дневника. Граф не запускает собственный
            // рекурсивный обход дерева при каждом открытии.
            List<StorageFile> files = new List<StorageFile>();
            foreach (StorageFile file in allDiaryFiles.Values)
            {
                if (file != null && addedPaths.Add(file.Path))
                    files.Add(file);
            }

            // Совместимость с кэшем прошлой версии: если общего индекса ещё нет,
            // берём ежедневные записи и прямое содержимое трёх специальных папок.
            if (files.Count == 0)
            {
                foreach (StorageFile file in diaryFiles.Values)
                    if (file != null && addedPaths.Add(file.Path)) files.Add(file);

                StorageFolder rootDiaryFolder = diaryFolder;
                string[] specialFolders = new string[] { "Index", "Profiles", "Places" };
                if (rootDiaryFolder != null)
                {
                    foreach (string folderName in specialFolders)
                    {
                        try
                        {
                            StorageFolder special = await rootDiaryFolder.GetFolderAsync(folderName);
                            if (refreshGeneration != graphRefreshGeneration) return notes;
                            IReadOnlyList<StorageFile> specialFiles = await special.GetFilesAsync();
                            if (refreshGeneration != graphRefreshGeneration) return notes;
                            foreach (StorageFile file in specialFiles)
                            {
                                if (file == null) continue;
                                string ext = System.IO.Path.GetExtension(file.Name);
                                if ((String.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase) ||
                                     String.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase)) && addedPaths.Add(file.Path))
                                    files.Add(file);
                            }
                        }
                        catch { }
                    }
                }
            }

            // Новые справочные заметки живут в разделе «Заметки», но участвуют в графе.
            // Если файл был безопасно скопирован из старой папки Дневника, оставляем
            // только новый экземпляр: иначе один объект появлялся бы в графе дважды.
            HashSet<string> newReferencePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> newReferenceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (projectNotesRootFolder != null)
            {
                try
                {
                    StorageFolder referencesRoot = await EnsureDiaryFilesFolderAsync();
                    if (refreshGeneration != graphRefreshGeneration) return notes;
                    string[] referenceNames = new string[] { "INDEX", "PROFILES", "PLACES" };
                    string[] categoryNames = new string[] { "Index", "Profiles", "Places" };
                    if (referencesRoot != null)
                    {
                        for (int i = 0; i < referenceNames.Length; i++)
                        {
                            try
                            {
                                StorageFolder referenceFolder = await referencesRoot.GetFolderAsync(referenceNames[i]);
                                if (refreshGeneration != graphRefreshGeneration) return notes;
                                List<StorageFile> referenceFiles = await GetSupportedFilesRecursiveAsync(referenceFolder);
                                if (refreshGeneration != graphRefreshGeneration) return notes;
                                foreach (StorageFile referenceFile in referenceFiles)
                                {
                                    if (referenceFile == null) continue;
                                    newReferencePaths.Add(referenceFile.Path);
                                    string title = System.IO.Path.GetFileNameWithoutExtension(referenceFile.Name);
                                    newReferenceKeys.Add(categoryNames[i] + "|" + title);
                                    if (addedPaths.Add(referenceFile.Path)) files.Add(referenceFile);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            if (newReferenceKeys.Count > 0)
            {
                files.RemoveAll(delegate(StorageFile file)
                {
                    if (file == null || newReferencePaths.Contains(file.Path)) return false;
                    string category = IsFolderDiaryNote(file, "Index") ? "Index" :
                        (IsFolderDiaryNote(file, "Profiles") ? "Profiles" :
                        (IsFolderDiaryNote(file, "Places") ? "Places" : String.Empty));
                    if (String.IsNullOrEmpty(category)) return false;
                    string title = System.IO.Path.GetFileNameWithoutExtension(file.Name);
                    return newReferenceKeys.Contains(category + "|" + title);
                });
            }

            // Запоминаем названия всех файлов библиотеки, в том числе тех,
            // чьи даты находятся вне выбранного периода. Ссылки на такие файлы
            // не должны превращаться в искусственные ghost-узлы.
            if (refreshGeneration != graphRefreshGeneration) return notes;
            graphKnownFileTitles.Clear();
            foreach (StorageFile knownFile in files)
            {
                if (knownFile == null) continue;
                string knownTitle = System.IO.Path.GetFileNameWithoutExtension(knownFile.Name);
                if (!String.IsNullOrWhiteSpace(knownTitle))
                    graphKnownFileTitles.Add(knownTitle);
            }

            bool cacheChanged = false;

            SetGraphProgress(5);
            int graphFilesDone = 0;

            foreach (StorageFile file in files)
            {
                if (refreshGeneration != graphRefreshGeneration) return notes;
                graphFilesDone++;
                SetGraphProgress(
                    5 + (int)(65.0 * graphFilesDone / Math.Max(1, files.Count)));

                if (file == null)
                    continue;

                livePaths.Add(file.Path);

                bool isIndex = IsFolderDiaryNote(file, "Index");
                bool isProfiles = IsFolderDiaryNote(file, "Profiles");
                bool isPlaces = IsFolderDiaryNote(file, "Places");

                DateTime diaryDate;
                bool isCalendarDiary = TryGetDiaryDate(file, out diaryDate);

                // Кандидаты графа: ежедневные записи только выбранных трёх
                // месяцев и заметки трёх справочных папок. Остальные файлы
                // остаются известными для разрешения ссылок, но не становятся узлами.
                if (isCalendarDiary && graphContentMode != "Full" && !IsInGraphPeriod(diaryDate))
                    continue;

                if (!isCalendarDiary && !isIndex && !isProfiles && !isPlaces && graphContentMode != "Full")
                    continue;

                try
                {
                    DateTime modified =
                        (await file.GetBasicPropertiesAsync())
                        .DateModified.DateTime;
                    if (refreshGeneration != graphRefreshGeneration) return notes;

                    GraphCacheEntry cached;

                    if (!graphCache.TryGetValue(
                        file.Path,
                        out cached) ||
                        cached.ModifiedTicks != modified.Ticks)
                    {
                        string content =
                            await FileIO.ReadTextAsync(file);
                        if (refreshGeneration != graphRefreshGeneration) return notes;

                        List<string> links =
                            ExtractWikiLinks(content);

                        graphCache[file.Path] =
                            new GraphCacheEntry
                            {
                                ModifiedTicks = modified.Ticks,
                                Links = links
                            };

                        cacheChanged = true;
                        cached = graphCache[file.Path];
                    }

                    bool isCurrentYear = isCalendarDiary && IsInGraphPeriod(diaryDate);

                    GraphNote note = new GraphNote
                    {
                        File = file,

                        Title =
                            System.IO.Path.GetFileNameWithoutExtension(
                                file.Name),

                        IsCurrentYearDiary = isCurrentYear,
                        IsCalendarDiary = isCalendarDiary,
                        IsIndexNote = isIndex,
                        IsProfilesNote = isProfiles,
                        IsPlacesNote = isPlaces
                    };

                    if (cached != null &&
                        cached.Links != null)
                    {
                        note.LinkNames.AddRange(cached.Links);
                    }

                    notes.Add(note);
                }
                catch
                {
                }
            }

            if (refreshGeneration != graphRefreshGeneration) return notes;
            foreach (string oldPath in graphCache.Keys
                .Where(p => !livePaths.Contains(p))
                .ToList())
            {
                graphCache.Remove(oldPath);
                cacheChanged = true;
            }

            if (cacheChanged && refreshGeneration == graphRefreshGeneration)
                await SaveGraphCacheAsync(refreshGeneration);

            return notes;
        }

        private bool IsFolderDiaryNote(
            StorageFile file,
            string folderName)
        {
            if (file == null || String.IsNullOrEmpty(folderName))
                return false;

            try
            {
                // Новый источник справочных заметок: Заметки\Файлы дневника\INDEX/PROFILES/PLACES.
                if (projectNotesRootFolder != null)
                {
                    string categoryName = folderName == "Index" ? "INDEX" :
                        (folderName == "Profiles" ? "PROFILES" :
                        (folderName == "Places" ? "PLACES" : folderName));
                    string referenceRoot = System.IO.Path.Combine(
                        System.IO.Path.Combine(projectNotesRootFolder.Path, "Файлы дневника"), categoryName).TrimEnd('\\', '/');
                    string referencePath = file.Path.TrimEnd('\\', '/');
                    if (referencePath.StartsWith(referenceRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
                        referencePath.StartsWith(referenceRoot + "/", StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                // Совместимость со старой структурой: Дневник\Index/Profiles/Places.
                if (diaryFolder != null)
                {
                    string root = diaryFolder.Path.TrimEnd('\\', '/');
                    string path = file.Path;
                    if (path.Length > root.Length &&
                        path.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                        (path[root.Length] == '\\' || path[root.Length] == '/'))
                    {
                        string relative = path.Substring(root.Length).TrimStart('\\', '/');
                        string firstSegment = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                        return String.Equals(firstSegment, folderName, StringComparison.OrdinalIgnoreCase);
                    }
                }

                string directory = System.IO.Path.GetDirectoryName(file.Path);
                string parentFolder = System.IO.Path.GetFileName(directory);
                return String.Equals(parentFolder, folderName, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static List<string> ExtractWikiLinks(
            string content)
        {
            List<string> links =
                new List<string>();

            if (String.IsNullOrEmpty(content))
                return links;

            MatchCollection matches =
                Regex.Matches(
                    content,
                    @"\[\[([^\[\]\r\n]+?)\]\]");

            foreach (Match match in matches)
            {
                string name =
                    match.Groups[1].Value.Trim();

                if (name.Length > 0 &&
                    !links.Contains(
                        name,
                        StringComparer.OrdinalIgnoreCase))
                {
                    links.Add(name);
                }
            }

            return links;
        }

        // ---------------------------------------------------------
        // КЭШ
        // ---------------------------------------------------------

        private void ResetNotesGraphMemoryCache()
        {
            graphRefreshGeneration++;
            graphRefreshPending = false;
            graphModelInitialized = false;
            graphModelSignature = null;
            graphCache.Clear();
            graphCacheLoaded = false;
            graphKnownFileTitles.Clear();
            graphLayoutCache.Clear();
            graphLayoutCacheLoaded = false;
            graphFixedLayoutNodes.Clear();
            StopGraphAnimation();
            graphNodes.Clear();
            graphEdges.Clear();
            if (NotesGraphCanvas != null) NotesGraphCanvas.Children.Clear();
        }

        private async Task LoadGraphCacheAsync(int refreshGeneration)
        {
            if (refreshGeneration != graphRefreshGeneration) return;
            if (graphCacheLoaded)
                return;

            graphCacheLoaded = true;

            try
            {
                StorageFile cacheFile =
                    await ApplicationData.Current.LocalFolder
                    .GetFileAsync(GraphCacheFileName);
                if (refreshGeneration != graphRefreshGeneration) return;

                string text =
                    await FileIO.ReadTextAsync(cacheFile);
                if (refreshGeneration != graphRefreshGeneration) return;

                foreach (string line in text.Split(
                    new char[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries))
                {
                    if (refreshGeneration != graphRefreshGeneration) return;
                    string[] parts = line.Split('|');

                    if (parts.Length < 3)
                        continue;

                    byte[] pathBytes =
                        Convert.FromBase64String(parts[0]);

                    string path =
                        Encoding.UTF8.GetString(
                            pathBytes,
                            0,
                            pathBytes.Length);

                    long ticks;

                    if (!long.TryParse(parts[1], out ticks))
                        continue;

                    List<string> links =
                        new List<string>();

                    foreach (string item in parts[2].Split(
                        new char[] { ',' },
                        StringSplitOptions.RemoveEmptyEntries))
                    {
                        try
                        {
                            byte[] linkBytes =
                                Convert.FromBase64String(item);

                            string link =
                                Encoding.UTF8.GetString(
                                    linkBytes,
                                    0,
                                    linkBytes.Length);

                            links.Add(link);
                        }
                        catch
                        {
                        }
                    }

                    graphCache[path] =
                        new GraphCacheEntry
                        {
                            ModifiedTicks = ticks,
                            Links = links
                        };
                }
            }
            catch
            {
            }
        }

        private async Task SaveGraphCacheAsync(int refreshGeneration = -1)
        {
            try
            {
                if (refreshGeneration >= 0 && refreshGeneration != graphRefreshGeneration) return;
                StringBuilder builder =
                    new StringBuilder();

                foreach (var pair in graphCache)
                {
                    builder.Append(
                        Convert.ToBase64String(
                            Encoding.UTF8.GetBytes(pair.Key)));

                    builder.Append('|');
                    builder.Append(pair.Value.ModifiedTicks);
                    builder.Append('|');

                    builder.Append(
                        String.Join(
                            ",",
                            pair.Value.Links.Select(
                                s => Convert.ToBase64String(
                                    Encoding.UTF8.GetBytes(s)))
                                .ToArray()));

                    builder.AppendLine();
                }

                if (refreshGeneration >= 0 && refreshGeneration != graphRefreshGeneration) return;
                StorageFile cacheFile =
                    await ApplicationData.Current.LocalFolder
                    .CreateFileAsync(
                        GraphCacheFileName,
                        CreationCollisionOption.ReplaceExisting);
                if (refreshGeneration >= 0 && refreshGeneration != graphRefreshGeneration) return;

                await FileIO.WriteTextAsync(
                    cacheFile,
                    builder.ToString());
            }
            catch
            {
            }
        }

        // ---------------------------------------------------------
        // ПОСТРОЕНИЕ ГРАФА
        // ---------------------------------------------------------

        private void BuildDiaryGraph(List<GraphNote> notes)
        {
            if (NotesGraphCanvas == null)
                return;

            if (notes == null)
                notes = new List<GraphNote>();

            NotesGraphCanvas.Width = GraphCanvasWidth;
            NotesGraphCanvas.Height = GraphCanvasHeight;

            Dictionary<string, GraphVisualNode> oldNodesByPath =
                new Dictionary<string, GraphVisualNode>(
                    StringComparer.OrdinalIgnoreCase);

            Dictionary<string, GraphVisualNode> oldMissingByTitle =
                new Dictionary<string, GraphVisualNode>(
                    StringComparer.OrdinalIgnoreCase);

            Dictionary<string, GraphVisualNode> oldNodesByTitle =
                new Dictionary<string, GraphVisualNode>(
                    StringComparer.OrdinalIgnoreCase);

            foreach (GraphVisualNode oldNode in graphNodes)
            {
                if (oldNode.File != null)
                {
                    oldNodesByPath[oldNode.File.Path] = oldNode;
                }
                else
                {
                    oldMissingByTitle[oldNode.Title] = oldNode;
                }

                if (!oldNodesByTitle.ContainsKey(oldNode.Title))
                    oldNodesByTitle[oldNode.Title] = oldNode;
            }

            HashSet<GraphVisualNode> previousNodeSet =
                new HashSet<GraphVisualNode>(graphNodes);

            HashSet<GraphVisualNode> reusedNodes =
                new HashSet<GraphVisualNode>();

            Dictionary<string, GraphNote> byTitle =
                new Dictionary<string, GraphNote>(
                    StringComparer.OrdinalIgnoreCase);

            foreach (GraphNote note in notes)
            {
                if (note == null ||
                    note.File == null ||
                    String.IsNullOrWhiteSpace(note.Title))
                {
                    continue;
                }

                if (!byTitle.ContainsKey(note.Title))
                    byTitle[note.Title] = note;
            }

            List<Tuple<GraphNote, GraphNote>> edges =
                new List<Tuple<GraphNote, GraphNote>>();

            HashSet<string> edgeKeys =
                new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);

            List<string> missing =
                new List<string>();

            foreach (GraphNote note in notes)
            {
                if (note == null || note.File == null)
                    continue;

                foreach (string targetName in note.LinkNames)
                {
                    GraphNote target;

                    if (byTitle.TryGetValue(
                        targetName,
                        out target))
                    {
                        if (target == note)
                            continue;

                        // В режиме «Дневник» показываем только связи, затрагивающие
                        // дневниковую запись. Подробный и полный режимы сохраняют
                        // также связи Index <-> Profiles <-> Places.
                        if (graphContentMode == "Diary" && !note.IsCalendarDiary && !target.IsCalendarDiary)
                            continue;

                        string firstPath = String.Compare(
                            note.File.Path,
                            target.File.Path,
                            StringComparison.OrdinalIgnoreCase) <= 0
                            ? note.File.Path
                            : target.File.Path;
                        string secondPath = String.Compare(
                            note.File.Path,
                            target.File.Path,
                            StringComparison.OrdinalIgnoreCase) <= 0
                            ? target.File.Path
                            : note.File.Path;
                        string key = firstPath + "->" + secondPath;

                        if (edgeKeys.Add(key))
                            edges.Add(Tuple.Create(note, target));
                    }
                }
            }

            // Оставляем только события выбранного периода и заметки, связанные
            // с ними напрямую. Не обходим цепочки справочных заметок: такая
            // транзитивная выборка подтягивала узлы из других периодов.
            HashSet<string> connectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<string>> adjacency = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (Tuple<GraphNote, GraphNote> edge in edges)
            {
                string a = edge.Item1.File.Path;
                string b = edge.Item2.File.Path;
                if (!adjacency.ContainsKey(a)) adjacency[a] = new List<string>();
                if (!adjacency.ContainsKey(b)) adjacency[b] = new List<string>();
                adjacency[a].Add(b);
                adjacency[b].Add(a);
            }

            Queue<string> connectedQueue = new Queue<string>();
            foreach (GraphNote note in notes)
            {
                if (note == null || note.File == null || !note.IsCalendarDiary)
                    continue;

                // События с реальными связями входят в периодную выборку.
                if (adjacency.ContainsKey(note.File.Path) && connectedPaths.Add(note.File.Path))
                    connectedQueue.Enqueue(note.File.Path);

                // Событие, содержащее только отсутствующие ссылки, тоже должно
                // показываться вместе со своими ghost-узлами.
                bool hasMissingLink = note.LinkNames.Any(name =>
                    !byTitle.ContainsKey(name) &&
                    !graphKnownFileTitles.Contains(name) &&
                    !IsKnownProjectTitle(name));
                if (hasMissingLink && connectedPaths.Add(note.File.Path))
                    connectedQueue.Enqueue(note.File.Path);
            }

            if (graphContentMode == "Full")
            {
                foreach (GraphNote note in notes)
                {
                    if (note == null || note.File == null || !adjacency.ContainsKey(note.File.Path)) continue;
                    if (connectedPaths.Add(note.File.Path)) connectedQueue.Enqueue(note.File.Path);
                }
            }

            while (connectedQueue.Count > 0)
            {
                string currentPath = connectedQueue.Dequeue();
                List<string> neighbours;
                if (!adjacency.TryGetValue(currentPath, out neighbours)) continue;
                foreach (string neighbour in neighbours)
                    if (connectedPaths.Add(neighbour)) connectedQueue.Enqueue(neighbour);
            }

            if (graphContentMode == "Full" && graphShowUnconnected)
                foreach (GraphNote note in notes) if (note != null && note.File != null) connectedPaths.Add(note.File.Path);

            if (graphContentMode == "Full" && graphOnlyCreated)
            {
                // Полный граф с этим флажком включает только реальные файлы;
                // ссылки на отсутствующие заметки не создают ghost-узлы.
                missing.Clear();
            }

            // Показываем только отсутствующие ссылки, сделанные самими
            // ежедневными заметками выбранного периода.
            missing = (graphContentMode == "Full" && graphOnlyCreated ? new List<GraphNote>() : notes)
                .Where(n => n != null && n.File != null &&
                    (graphContentMode == "Full" || n.IsCalendarDiary) && connectedPaths.Contains(n.File.Path))
                .SelectMany(n => n.LinkNames)
                .Where(name => !byTitle.ContainsKey(name) &&
                    !graphKnownFileTitles.Contains(name) &&
                    !IsKnownProjectTitle(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            List<GraphNote> connectedNotes =
                notes.Where(
                    note =>
                        note != null &&
                        note.File != null &&
                        connectedPaths.Contains(note.File.Path))
                .ToList();

            Dictionary<string, int> incomingCounts =
                new Dictionary<string, int>(
                    StringComparer.OrdinalIgnoreCase);

            // Считаем входящие связи для всех трёх типов справочных узлов.
            // Раньше это делалось только для Index, из-за чего узлы Profiles
            // и Places оставались одинакового маленького размера независимо
            // от количества дневниковых записей, которые на них ссылаются.
            foreach (Tuple<GraphNote, GraphNote> edge in edges)
            {
                GraphNote target = edge.Item2;
                if (target == null || target.File == null ||
                    (!target.IsIndexNote &&
                     !target.IsProfilesNote &&
                     !target.IsPlacesNote))
                {
                    continue;
                }

                string path = target.File.Path;

                if (!incomingCounts.ContainsKey(path))
                    incomingCounts[path] = 0;

                incomingCounts[path]++;
            }

            foreach (GraphNote note in connectedNotes)
            {
                if (note.IsIndexNote ||
                    note.IsProfilesNote ||
                    note.IsPlacesNote)
                {
                    int count;

                    note.IncomingLinkCount =
                        incomingCounts.TryGetValue(
                            note.File.Path,
                            out count)
                        ? count
                        : 0;
                }
            }

            // -----------------------------------------------------
            // ПОДГОТАВЛИВАЕМ НОВЫЙ СПИСОК УЗЛОВ
            // -----------------------------------------------------

            List<GraphVisualNode> nextNodes =
                new List<GraphVisualNode>();

            Dictionary<string, GraphVisualNode> visualByPath =
                new Dictionary<string, GraphVisualNode>(
                    StringComparer.OrdinalIgnoreCase);

            Dictionary<string, GraphVisualNode> visualByMissingTitle =
                new Dictionary<string, GraphVisualNode>(
                    StringComparer.OrdinalIgnoreCase);

            int existingIndex = 0;

            foreach (GraphNote note in connectedNotes)
            {
                Color fill;
                Color border;
                double diameter;

                if (note.IsIndexNote)
                {
                    fill = Color.FromArgb(
                        255, 255, 193, 7);

                    border = Color.FromArgb(
                        255, 255, 224, 130);

                    diameter =
                        14 + note.IncomingLinkCount * 1.2;
                }
                else if (note.IsProfilesNote)
                {
                    fill = Color.FromArgb(
                        255, 244, 67, 54);

                    border = Color.FromArgb(
                        255, 239, 154, 154);

                    diameter =
                        14 + note.IncomingLinkCount * 1.2;
                }
                else if (note.IsPlacesNote)
                {
                    fill = Color.FromArgb(
                        255, 76, 175, 80);

                    border = Color.FromArgb(
                        255, 165, 214, 167);

                    diameter =
                        14 + note.IncomingLinkCount * 1.2;
                }
                else if (note.IsCurrentYearDiary)
                {
                    fill = appliedAccentColor;
                    border = appliedAccentColor;
                    diameter = 13;
                }
                else
                {
                    fill = Color.FromArgb(
                        255, 80, 80, 80);

                    border = Color.FromArgb(
                        255, 115, 115, 115);

                    diameter = 11;
                }

                GraphVisualNode visual = null;

                if (!oldNodesByPath.TryGetValue(
                    note.File.Path,
                    out visual))
                {
                    oldMissingByTitle.TryGetValue(
                        note.Title,
                        out visual);
                }

                diameter *= graphNodeScale;
                bool isNewNode = visual == null;

                if (!isNewNode)
                {
                    reusedNodes.Add(visual);

                    UpdateGraphNodeVisual(
                        visual,
                        note.Title,
                        note.File,
                        diameter,
                        fill,
                        border,
                        false);
                }
                else
                {
                    // Circular seed positions are only initial coordinates; the
                    // offline solver arranges them using the actual links below.
                    double angle =
                        -Math.PI / 2 +
                        (2 * Math.PI * existingIndex /
                        Math.Max(1, connectedNotes.Count));
                    double radius = 300 + (existingIndex % 3) * 35;
                    double x = GraphCenterX + Math.Cos(angle) * radius;
                    double y = GraphCenterY + Math.Sin(angle) * radius;

                    visual = CreateGraphNode(
                        note.Title,
                        note.File,
                        x,
                        y,
                        diameter,
                        fill,
                        border,
                        false,
                        existingIndex);
                }

                visual.Index = nextNodes.Count;

                nextNodes.Add(visual);
                visualByPath[note.File.Path] = visual;

                existingIndex++;
            }

            // -----------------------------------------------------
            // ОТСУТСТВУЮЩИЕ ЗАМЕТКИ
            // -----------------------------------------------------

            for (int i = 0; i < missing.Count; i++)
            {
                string title = missing[i];

                double angle =
                    -Math.PI / 2 +
                    (2 * Math.PI * i / Math.Max(1, missing.Count));
                double x = GraphCenterX + Math.Cos(angle) * 465;
                double y = GraphCenterY + Math.Sin(angle) * 465;

                GraphVisualNode ghost = null;

                if (!oldMissingByTitle.TryGetValue(
                    title,
                    out ghost))
                {
                    GraphVisualNode previousWithTitle;

                    if (oldNodesByTitle.TryGetValue(
                        title,
                        out previousWithTitle) &&
                        !reusedNodes.Contains(previousWithTitle))
                    {
                        ghost = previousWithTitle;
                    }
                }

                if (ghost != null)
                {
                    reusedNodes.Add(ghost);

                    UpdateGraphNodeVisual(
                        ghost,
                        title,
                        null,
                        8,
                        Color.FromArgb(255, 75, 75, 75),
                        Color.FromArgb(255, 130, 130, 130),
                        true);
                }
                else
                {
                    ghost = CreateGraphNode(
                        title,
                        null,
                        x,
                        y,
                        8,
                        Color.FromArgb(255, 75, 75, 75),
                        Color.FromArgb(255, 130, 130, 130),
                        true,
                        nextNodes.Count);
                }

                ghost.Index = nextNodes.Count;

                nextNodes.Add(ghost);
                visualByMissingTitle[title] = ghost;
            }

            // -----------------------------------------------------
            // ОБНОВЛЯЕМ CANVAS
            // -----------------------------------------------------

            foreach (GraphVisualEdge oldEdge in graphEdges)
            {
                NotesGraphCanvas.Children.Remove(
                    oldEdge.Shape);
            }

            graphEdges.Clear();

            foreach (GraphVisualNode oldNode in graphNodes.ToList())
            {
                // Удаляем старые визуалы перед переиспользованием объектов,
                // чтобы избежать повторного добавления одного элемента в Canvas.
                NotesGraphCanvas.Children.Remove(oldNode.Dot);
                NotesGraphCanvas.Children.Remove(oldNode.Label);
                oldNode.VisualAttached = false;
            }

            graphNodes.Clear();
            graphNodes.AddRange(nextNodes);

            // Визуальные элементы подключаются только для области видимости.
            // Сами узлы и физика остаются в памяти, но Canvas не содержит тысячи UI-элементов.
            foreach (GraphVisualNode node in graphNodes)
            {
                node.VisualAttached = false;
                UpdateGraphNodePosition(node);
            }

            // Восстанавливаем сохранённую раскладку по стабильному ключу файла/ghost-узла.
            int restoredPositions = 0;
            graphFixedLayoutNodes.Clear();
            foreach (GraphVisualNode node in graphNodes)
            {
                Tuple<double, double> savedPosition;
                if (graphLayoutCache.TryGetValue(GetGraphLayoutKey(node), out savedPosition))
                {
                    node.X = savedPosition.Item1;
                    node.Y = savedPosition.Item2;
                    graphFixedLayoutNodes.Add(node);
                    restoredPositions++;
                }
            }

            // -----------------------------------------------------
            // ЛИНИИ МЕЖДУ СУЩЕСТВУЮЩИМИ ЗАМЕТКАМИ
            // -----------------------------------------------------

            foreach (Tuple<GraphNote, GraphNote> edge in edges)
            {
                GraphVisualNode first;
                GraphVisualNode second;

                if (!visualByPath.TryGetValue(
                    edge.Item1.File.Path,
                    out first))
                    continue;

                if (!visualByPath.TryGetValue(
                    edge.Item2.File.Path,
                    out second))
                    continue;

                AddGraphEdge(
                    first,
                    second,
                    Color.FromArgb(
                        150, 115, 115, 115),
                    1.1);
            }

            // -----------------------------------------------------
            // ЛИНИИ К ОТСУТСТВУЮЩИМ ЗАМЕТКАМ
            // -----------------------------------------------------

            foreach (GraphNote source in connectedNotes)
            {
                // Ghost-связи отображаются только у ежедневных событий периода.
                if (!source.IsCalendarDiary)
                    continue;

                foreach (string targetName in source.LinkNames)
                {
                    GraphVisualNode ghost;

                    if (!visualByMissingTitle.TryGetValue(
                        targetName,
                        out ghost))
                        continue;

                    GraphVisualNode sourceVisual;

                    if (!visualByPath.TryGetValue(
                        source.File.Path,
                        out sourceVisual))
                        continue;

                    AddGraphEdge(
                        sourceVisual,
                        ghost,
                        Color.FromArgb(
                            110, 135, 135, 135),
                        1);
                }
            }

            foreach (GraphVisualEdge edge in graphEdges)
            {
                Canvas.SetZIndex(edge.Shape, -1);
                edge.VisualAttached = false;
            }

            if (restoredPositions != graphNodes.Count)
                CalculateGraphStaticLayout();
            else
            {
                double maxX = graphNodes.Count == 0 ? GraphCanvasWidth : graphNodes.Max(n => n.X + n.Radius + 220.0);
                double maxY = graphNodes.Count == 0 ? GraphCanvasHeight : graphNodes.Max(n => n.Y + n.Radius + 220.0);
                NotesGraphCanvas.Width = Math.Max(GraphCanvasWidth, maxX);
                NotesGraphCanvas.Height = Math.Max(GraphCanvasHeight, maxY);
            }

            LoadGraphNodesImmediately();

            graphStableTime = 0;
            graphSettled = true;
            graphPaused = false;
            StopGraphAnimation();
            UpdateGraphPauseButton();
        }

        // ---------------------------------------------------------
        // ОБНОВЛЕНИЕ ВНЕШНЕГО ВИДА УЗЛА
        // ---------------------------------------------------------

        private void UpdateGraphNodeVisual(
            GraphVisualNode node,
            string title,
            StorageFile file,
            double diameter,
            Color fill,
            Color border,
            bool missing)
        {
            if (node == null)
                return;

            node.Title = title;
            node.File = file;
            node.IsMissing = missing;

            node.Radius = diameter / 2;

            node.Dot.Width = diameter;
            node.Dot.Height = diameter;

            node.Dot.Fill =
                new SolidColorBrush(fill);

            node.Dot.Stroke =
                new SolidColorBrush(border);

            node.Dot.Tag = node;
            node.Dot.IsHitTestVisible = true;

            node.Label.Text = title;
            node.Label.Foreground = new SolidColorBrush(
                GetGraphLabelForegroundColor());
        }

        // ---------------------------------------------------------
        // СОЗДАНИЕ ВИЗУАЛЬНЫХ ЭЛЕМЕНТОВ
        // ---------------------------------------------------------

        private GraphVisualNode CreateGraphNode(
            string title,
            StorageFile file,
            double x,
            double y,
            double diameter,
            Color fill,
            Color border,
            bool missing,
            int index)
        {
            GraphVisualNode node =
                new GraphVisualNode();

            node.Title = title;
            node.File = file;

            node.X = x;
            node.Y = y;

            node.VelocityX = 0;
            node.VelocityY = 0;

            node.Phase = index * 1.6180339887;

            node.Radius = diameter / 2;
            node.IsMissing = missing;

            Ellipse dot = new Ellipse
            {
                Width = diameter,
                Height = diameter,

                Fill = new SolidColorBrush(fill),
                Stroke = new SolidColorBrush(border),

                StrokeThickness = 1,

                Tag = node,
                IsHitTestVisible = true
            };
            dot.PointerEntered += GraphNode_PointerEntered;
            dot.PointerExited += GraphNode_PointerExited;

            node.Dot = dot;

            TextBlock label = new TextBlock
            {
                Text = title,

                Foreground = new SolidColorBrush(
                    GetGraphLabelForegroundColor()),

                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11,

                TextWrapping = TextWrapping.Wrap,

                TextAlignment =
                    Windows.UI.Xaml.TextAlignment.Center,

                Width = 140,
                MaxHeight = 40,

                IsHitTestVisible = false
            };

            node.Label = label;
            label.IsHitTestVisible = true;
            label.Tag = node;
            label.PointerEntered += GraphNode_PointerEntered;
            label.PointerExited += GraphNode_PointerExited;

            return node;
        }

        private void AddGraphEdge(
            GraphVisualNode first,
            GraphVisualNode second,
            Color color,
            double thickness)
        {
            Line line = new Line
            {
                Stroke = new SolidColorBrush(color),
                StrokeThickness = thickness
            };

            graphEdges.Add(
                new GraphVisualEdge
                {
                    First = first,
                    Second = second,

                    FirstIndex = first.Index,
                    SecondIndex = second.Index,

                    Shape = line
                });
        }

        private string GetGraphLayoutKey(GraphVisualNode node)
        {
            if (node == null) return String.Empty;
            string periodKey = graphPeriodMode + "|" + graphPeriodStart.Ticks.ToString() + "|";
            return periodKey + (node.File != null ? "FILE|" + node.File.Path : "MISSING|" + (node.Title ?? String.Empty));
        }

        private async Task LoadGraphLayoutCacheAsync(int refreshGeneration)
        {
            if (refreshGeneration != graphRefreshGeneration) return;
            if (graphLayoutCacheLoaded) return;
            graphLayoutCacheLoaded = true;
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(GraphLayoutCacheFileName);
                if (refreshGeneration != graphRefreshGeneration) return;
                string[] lines = (await FileIO.ReadTextAsync(file)).Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (refreshGeneration != graphRefreshGeneration) return;
                foreach (string line in lines)
                {
                    if (refreshGeneration != graphRefreshGeneration) return;
                    string[] parts = line.Split('|');
                    if (parts.Length != 3) continue;
                    byte[] keyBytes = Convert.FromBase64String(parts[0]);
                    string key = Encoding.UTF8.GetString(keyBytes, 0, keyBytes.Length);
                    double x, y;
                    if (Double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x) &&
                        Double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y))
                        graphLayoutCache[key] = Tuple.Create(x, y);
                }
            }
            catch { }
        }

        private async Task SaveGraphLayoutCacheAsync(int refreshGeneration = -1)
        {
            try
            {
                if (refreshGeneration >= 0 && refreshGeneration != graphRefreshGeneration) return;
                foreach (GraphVisualNode node in graphNodes)
                {
                    string key = GetGraphLayoutKey(node);
                    if (String.IsNullOrEmpty(key)) continue;
                    graphLayoutCache[key] = Tuple.Create(node.X, node.Y);
                }
                StringBuilder builder = new StringBuilder();
                foreach (var pair in graphLayoutCache.OrderBy(value => value.Key, StringComparer.OrdinalIgnoreCase))
                {
                    builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(pair.Key))).Append('|')
                        .Append(pair.Value.Item1.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                        .AppendLine(pair.Value.Item2.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                }
                if (refreshGeneration >= 0 && refreshGeneration != graphRefreshGeneration) return;
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(GraphLayoutCacheFileName, CreationCollisionOption.ReplaceExisting);
                if (refreshGeneration >= 0 && refreshGeneration != graphRefreshGeneration) return;
                await FileIO.WriteTextAsync(file, builder.ToString());
            }
            catch { }
        }

        private void UpdateGraphNodePosition(
            GraphVisualNode node)
        {
            if (node == null || !node.VisualAttached)
                return;

            Canvas.SetLeft(
                node.Dot,
                node.X - node.Radius);

            Canvas.SetTop(
                node.Dot,
                node.Y - node.Radius);

            Canvas.SetLeft(
                node.Label,
                node.X - 70);

            Canvas.SetTop(
                node.Label,
                node.Y + node.Radius + 3);
        }

        private void NotesGraphScrollViewer_ViewChanged(
            object sender,
            ScrollViewerViewChangedEventArgs e)
        {
            UpdateGraphVirtualization();
        }

        // Отрисовка узлов/связей в пределах viewport ScrollViewer.
        // Вне экрана элементы удаляются из Canvas, освобождая нагрузку на XAML renderer.
        // Offline force-directed layout. It uses the same relationship model as
        // the animated graph, but calculates coordinates before drawing anything.
        private void CalculateGraphStaticLayout()
        {
            int count = graphNodes.Count;
            if (count == 0)
                return;

            EnsureGraphForceCapacity(count);

            // Выполняем физический расчёт до создания визуальных элементов.
            // Пользователь сразу получает готовый граф, без движения узлов.
            const int iterations = 220;
            const double step = 0.035;
            const double maxMove = 12.0;
            double extraSpacing = 12.0 * graphDistanceScale;

            for (int iteration = 0; iteration < iterations; iteration++)
            {
                Array.Clear(graphForceX, 0, count);
                Array.Clear(graphForceY, 0, count);

                CalculateGraphRepulsion(count, graphForceX, graphForceY);

                // Связанные заметки сохраняют близость друг к другу.
                foreach (GraphVisualEdge edge in graphEdges)
                {
                    int a = edge.FirstIndex;
                    int b = edge.SecondIndex;
                    if (a < 0 || b < 0 || a >= count || b >= count)
                        continue;

                    double dx = edge.Second.X - edge.First.X;
                    double dy = edge.Second.Y - edge.First.Y;
                    double distance = Math.Sqrt(Math.Max(1.0, dx * dx + dy * dy));
                    double desired = (edge.First.IsMissing || edge.Second.IsMissing) ? 175.0 : 145.0;
                    double strength = (distance - desired) * GraphSpringStrength / Math.Max(0.5, graphDistanceScale);
                    double fx = dx / distance * strength;
                    double fy = dy / distance * strength;

                    graphForceX[a] += fx;
                    graphForceY[a] += fy;
                    graphForceX[b] -= fx;
                    graphForceY[b] -= fy;
                }

                double centerX = 0.0;
                double centerY = 0.0;
                for (int i = 0; i < count; i++)
                {
                    centerX += graphNodes[i].X;
                    centerY += graphNodes[i].Y;
                }
                centerX /= count;
                centerY /= count;

                for (int i = 0; i < count; i++)
                {
                    GraphVisualNode node = graphNodes[i];
                    if (graphFixedLayoutNodes.Contains(node)) continue;
                    double fx = graphForceX[i] - (node.X - centerX) * 0.0015;
                    double fy = graphForceY[i] - (node.Y - centerY) * 0.0015;
                    double mx = fx * step;
                    double my = fy * step;
                    double movement = Math.Sqrt(mx * mx + my * my);
                    if (movement > maxMove)
                    {
                        mx = mx / movement * maxMove;
                        my = my / movement * maxMove;
                    }
                    node.X += mx;
                    node.Y += my;
                }

                // Жёсткое устранение пересечений кружков. Проверяем только
                // соседние ячейки пространственной сетки, а не все пары узлов.
                BuildGraphSpatialGrid();
                for (int i = 0; i < count; i++)
                {
                    GraphVisualNode first = graphNodes[i];
                    int cellX = (int)Math.Floor(first.X / GraphSpatialCellSize);
                    int cellY = (int)Math.Floor(first.Y / GraphSpatialCellSize);

                    for (int ox = -1; ox <= 1; ox++)
                    {
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            List<int> cell;
                            if (!graphSpatialGrid.TryGetValue(GetGraphCellKey(cellX + ox, cellY + oy), out cell))
                                continue;

                            foreach (int j in cell)
                            {
                                if (j <= i)
                                    continue;

                                GraphVisualNode second = graphNodes[j];
                                double dx = second.X - first.X;
                                double dy = second.Y - first.Y;
                                double distanceSquared = dx * dx + dy * dy;
                                double minimum = first.Radius + second.Radius + extraSpacing;
                                if (distanceSquared >= minimum * minimum)
                                    continue;

                                double distance;
                                if (distanceSquared < 0.0001)
                                {
                                    // Детерминированное направление для совпавших координат.
                                    double angle = (i * 2.399963229728653) + j;
                                    dx = Math.Cos(angle);
                                    dy = Math.Sin(angle);
                                    distance = 1.0;
                                }
                                else
                                {
                                    distance = Math.Sqrt(distanceSquared);
                                    dx /= distance;
                                    dy /= distance;
                                }

                                double correction = (minimum - distance) * 0.52;
                                bool firstFixed = graphFixedLayoutNodes.Contains(first);
                                bool secondFixed = graphFixedLayoutNodes.Contains(second);
                                if (firstFixed && secondFixed) continue;
                                if (!firstFixed)
                                {
                                    first.X -= dx * (secondFixed ? correction * 2.0 : correction);
                                    first.Y -= dy * (secondFixed ? correction * 2.0 : correction);
                                }
                                if (!secondFixed)
                                {
                                    second.X += dx * (firstFixed ? correction * 2.0 : correction);
                                    second.Y += dy * (firstFixed ? correction * 2.0 : correction);
                                }
                            }
                        }
                    }
                }
            }

            // Переносим всю композицию в положительную область Canvas.
            double minX = graphNodes.Min(n => n.X - n.Radius);
            double minY = graphNodes.Min(n => n.Y - n.Radius);
            double maxX = graphNodes.Max(n => n.X + n.Radius);
            double maxY = graphNodes.Max(n => n.Y + n.Radius);
            const double padding = 220.0;
            if (graphFixedLayoutNodes.Count == 0)
            {
                double shiftX = padding - minX;
                double shiftY = padding - minY;
                foreach (GraphVisualNode node in graphNodes)
                {
                    node.X += shiftX;
                    node.Y += shiftY;
                }
                NotesGraphCanvas.Width = Math.Max(GraphCanvasWidth, maxX - minX + padding * 2.0);
                NotesGraphCanvas.Height = Math.Max(GraphCanvasHeight, maxY - minY + padding * 2.0);
            }
            else
            {
                NotesGraphCanvas.Width = Math.Max(GraphCanvasWidth, maxX + padding);
                NotesGraphCanvas.Height = Math.Max(GraphCanvasHeight, maxY + padding);
            }
        }

        private void UpdateGraphVirtualization()
        {
            if (NotesGraphCanvas == null)
                return;

            // Граф ограничен выбранным трёхмесячным периодом, поэтому все
            // подписи узлов остаются загруженными и видимыми одновременно.
            // Метод оставлен для существующих вызовов при прокрутке/масштабе.
            foreach (GraphVisualNode node in graphNodes)
            {
                if (node == null)
                    continue;

                if (!node.VisualAttached)
                {
                    NotesGraphCanvas.Children.Add(node.Dot);
                    node.VisualAttached = true;
                }

                if (!NotesGraphCanvas.Children.Contains(node.Label))
                    NotesGraphCanvas.Children.Add(node.Label);

                node.Label.Visibility = Visibility.Visible;
                UpdateGraphNodePosition(node);
            }

            foreach (GraphVisualEdge edge in graphEdges)
            {
                edge.Shape.X1 = edge.First.X;
                edge.Shape.Y1 = edge.First.Y;
                edge.Shape.X2 = edge.Second.X;
                edge.Shape.Y2 = edge.Second.Y;

                if (!edge.VisualAttached)
                {
                    NotesGraphCanvas.Children.Insert(0, edge.Shape);
                    edge.VisualAttached = true;
                }
            }
        }

        // ---------------------------------------------------------
        // АНИМАЦИЯ
        // ---------------------------------------------------------

        private void StartGraphAnimation()
        {
            // Animation deliberately disabled; layout is computed once before draw.
            graphAnimationRunning = false;
            graphSettled = true;
            UpdateGraphPauseButton();
        }

        private void StopGraphAnimation()
        {
            if (!graphAnimationRunning)
                return;

            CompositionTarget.Rendering -=
                GraphAnimation_Rendering;

            graphAnimationRunning = false;
            graphFrameAccumulator = 0;
        }

        private void GraphAnimation_Rendering(
            object sender,
            object e)
        {
            if (!graphAnimationRunning ||
                graphPaused)
                return;

            if (!IsHomePageSelected("Graph"))
            {
                graphLastFrameTicks = DateTime.UtcNow.Ticks;
                return;
            }

            if (graphNodes.Count == 0)
                return;

            long now = DateTime.UtcNow.Ticks;

            double delta =
                (now - graphLastFrameTicks) /
                (double)TimeSpan.TicksPerSecond;

            graphLastFrameTicks = now;

            if (delta > 0.1)
                delta = 0.1;

            if (delta <= 0)
                return;

            graphFrameAccumulator += delta;

            if (graphFrameAccumulator <
                GraphSimulationInterval)
            {
                return;
            }

            double simulationDelta =
                graphFrameAccumulator;

            graphFrameAccumulator = 0;

            SimulateGraphFrame(simulationDelta);
        }

        // ---------------------------------------------------------
        // РАСШИРЕНИЕ МАССИВОВ
        // ---------------------------------------------------------

        private void EnsureGraphForceCapacity(int count)
        {
            if (graphForceX.Length < count)
            {
                int newSize = Math.Max(
                    count,
                    Math.Max(16, graphForceX.Length * 2));

                Array.Resize(ref graphForceX, newSize);
                Array.Resize(ref graphForceY, newSize);
            }
        }

        // ---------------------------------------------------------
        // ПРОСТРАНСТВЕННАЯ СЕТКА
        // ---------------------------------------------------------

        private long GetGraphCellKey(int x, int y)
        {
            return ((long)x << 32) | (uint)y;
        }

        private void BuildGraphSpatialGrid()
        {
            graphSpatialGrid.Clear();

            // Сбрасываем ранее использованные ячейки.
            for (int i = 0; i < graphSpatialCellCount; i++)
            {
                graphSpatialCellPool[i].Clear();
            }

            graphSpatialCellCount = 0;

            for (int i = 0; i < graphNodes.Count; i++)
            {
                GraphVisualNode node = graphNodes[i];

                int cellX =
                    (int)Math.Floor(
                        node.X / GraphSpatialCellSize);

                int cellY =
                    (int)Math.Floor(
                        node.Y / GraphSpatialCellSize);

                long key = GetGraphCellKey(cellX, cellY);

                List<int> cell;

                if (!graphSpatialGrid.TryGetValue(
                    key,
                    out cell))
                {
                    if (graphSpatialCellCount <
                        graphSpatialCellPool.Count)
                    {
                        cell =
                            graphSpatialCellPool[
                                graphSpatialCellCount];
                    }
                    else
                    {
                        cell = new List<int>(8);
                        graphSpatialCellPool.Add(cell);
                    }

                    graphSpatialCellCount++;

                    graphSpatialGrid.Add(key, cell);
                }

                cell.Add(i);
            }
        }

        // ---------------------------------------------------------
        // ОПТИМИЗИРОВАННОЕ ОТТАЛКИВАНИЕ
        // ---------------------------------------------------------

        private void CalculateGraphRepulsion(
            int count,
            double[] forceX,
            double[] forceY)
        {
            BuildGraphSpatialGrid();

            double maxDistanceSquared =
                GraphRepulsionDistance * graphDistanceScale *
                GraphRepulsionDistance * graphDistanceScale;

            // Для каждой точки проверяем только соседние ячейки.
            for (int i = 0; i < count; i++)
            {
                GraphVisualNode first = graphNodes[i];

                int cellX =
                    (int)Math.Floor(
                        first.X / GraphSpatialCellSize);

                int cellY =
                    (int)Math.Floor(
                        first.Y / GraphSpatialCellSize);

                for (int offsetX = -2; offsetX <= 2; offsetX++)
                {
                    for (int offsetY = -2; offsetY <= 2; offsetY++)
                    {
                        long key = GetGraphCellKey(
                            cellX + offsetX,
                            cellY + offsetY);

                        List<int> cell;

                        if (!graphSpatialGrid.TryGetValue(
                            key,
                            out cell))
                        {
                            continue;
                        }

                        for (int k = 0; k < cell.Count; k++)
                        {
                            int j = cell[k];

                            // Каждую пару обрабатываем только один раз.
                            if (j <= i)
                                continue;

                            GraphVisualNode second =
                                graphNodes[j];

                            double dx = second.X - first.X;
                            double dy = second.Y - first.Y;

                            double distanceSquared =
                                dx * dx + dy * dy;

                            if (distanceSquared < 1)
                                distanceSquared = 1;

                            // Далёкие узлы не взаимодействуют.
                            if (distanceSquared >
                                maxDistanceSquared)
                            {
                                continue;
                            }

                            double distance =
                                Math.Sqrt(distanceSquared);

                            double minimumDistance =
                                first.Radius +
                                second.Radius +
                                28;

                            double strength =
                                GraphRepulsion /
                                distanceSquared;

                            if (distance < minimumDistance)
                            {
                                strength +=
                                    (minimumDistance - distance) *
                                    0.12;
                            }

                            double fx =
                                dx / distance * strength;

                            double fy =
                                dy / distance * strength;

                            forceX[i] -= fx;
                            forceY[i] -= fy;

                            forceX[j] += fx;
                            forceY[j] += fy;
                        }
                    }
                }
            }
        }

        // ---------------------------------------------------------
        // ФИЗИКА ГРАФА
        // ---------------------------------------------------------

        private void SimulateGraphFrame(double delta)
        {
            int count = graphNodes.Count;

            if (count == 0)
                return;

            EnsureGraphForceCapacity(count);

            Array.Clear(graphForceX, 0, count);
            Array.Clear(graphForceY, 0, count);

            // 1. Отталкивание через пространственную сетку.
            CalculateGraphRepulsion(
                count,
                graphForceX,
                graphForceY);

            // 2. Притяжение связанных заметок.
            foreach (GraphVisualEdge edge in graphEdges)
            {
                int firstIndex = edge.FirstIndex;
                int secondIndex = edge.SecondIndex;

                if (firstIndex < 0 ||
                    secondIndex < 0 ||
                    firstIndex >= count ||
                    secondIndex >= count)
                {
                    continue;
                }

                double dx =
                    edge.Second.X - edge.First.X;

                double dy =
                    edge.Second.Y - edge.First.Y;

                double distanceSquared =
                    dx * dx + dy * dy;

                if (distanceSquared < 1)
                    distanceSquared = 1;

                double distance =
                    Math.Sqrt(distanceSquared);

                double desiredDistance =
                    edge.First.IsMissing ||
                    edge.Second.IsMissing
                    ? 175
                    : 145;

                double difference =
                    distance - desiredDistance;

                double strength =
                    difference * GraphSpringStrength / Math.Max(0.5, graphDistanceScale);

                double fx =
                    dx / distance * strength;

                double fy =
                    dy / distance * strength;

                graphForceX[firstIndex] += fx;
                graphForceY[firstIndex] += fy;

                graphForceX[secondIndex] -= fx;
                graphForceY[secondIndex] -= fy;
            }

            // 3. Обновление скоростей и координат.
            double damping =
                Math.Pow(GraphDamping, delta * 60);

            double maximumSpeedSquared = 0;

            for (int i = 0; i < count; i++)
            {
                GraphVisualNode node = graphNodes[i];

                node.VelocityX +=
                    graphForceX[i] * delta;

                node.VelocityY +=
                    graphForceY[i] * delta;

                node.VelocityX *= damping;
                node.VelocityY *= damping;

                double speedSquared =
                    node.VelocityX * node.VelocityX +
                    node.VelocityY * node.VelocityY;

                double maxSpeed = 95;

                if (speedSquared > maxSpeed * maxSpeed)
                {
                    double speed =
                        Math.Sqrt(speedSquared);

                    node.VelocityX =
                        node.VelocityX / speed * maxSpeed;

                    node.VelocityY =
                        node.VelocityY / speed * maxSpeed;

                    speedSquared =
                        maxSpeed * maxSpeed;
                }

                if (speedSquared > maximumSpeedSquared)
                    maximumSpeedSquared = speedSquared;

                node.X += node.VelocityX * delta;
                node.Y += node.VelocityY * delta;

                if (node.VisualAttached)
                    UpdateGraphNodePosition(node);
            }

            // Пересчитываем состав Canvas только на каждом шаге физики, а не каждом кадре UI.
            UpdateGraphVirtualization();

            // Координаты линий обновляются только у видимых связей.
            foreach (GraphVisualEdge edge in graphEdges)
            {
                if (!edge.VisualAttached)
                    continue;

                edge.Shape.X1 = edge.First.X;
                edge.Shape.Y1 = edge.First.Y;
                edge.Shape.X2 = edge.Second.X;
                edge.Shape.Y2 = edge.Second.Y;
            }

            // 5. Проверка стабилизации.
            double stableSpeedSquared =
                GraphStableSpeed * GraphStableSpeed;

            if (maximumSpeedSquared <
                stableSpeedSquared)
            {
                graphStableTime += delta;
            }
            else
            {
                graphStableTime = 0;
            }

            if (graphStableTime >= GraphStableDuration)
            {
                SettleGraph();
            }
        }

        // ---------------------------------------------------------
        // АВТОМАТИЧЕСКАЯ ОСТАНОВКА
        // ---------------------------------------------------------

        private void SettleGraph()
        {
            if (graphSettled)
                return;

            for (int i = 0; i < graphNodes.Count; i++)
            {
                graphNodes[i].VelocityX = 0;
                graphNodes[i].VelocityY = 0;
            }

            graphSettled = true;
            graphStableTime = 0;

            StopGraphAnimation();

            UpdateGraphPauseButton();
        }

        // ---------------------------------------------------------
        // ПРОЕКТЫ НЕ ПОПАДАЮТ В ГРАФ
        // ---------------------------------------------------------

        private bool IsKnownProjectTitle(string title)
        {
            if (String.IsNullOrWhiteSpace(title))
                return false;

            foreach (string path in YumantCache.Files.Keys)
            {
                if (!IsPathInsideProjectRoot(path)) continue;
                string extension =
                    System.IO.Path.GetExtension(path);

                if (extension.Equals(
                        ".md",
                        StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(
                        ".markdown",
                        StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(
                        ".txt",
                        StringComparison.OrdinalIgnoreCase))
                {
                    string fileTitle =
                        System.IO.Path.GetFileNameWithoutExtension(
                            path);

                    DateTime diaryDate;

                    if (!DateTime.TryParseExact(
                        fileTitle,
                        "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None,
                        out diaryDate) &&
                        String.Equals(
                            fileTitle,
                            title,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // ---------------------------------------------------------
        // ОТКРЫТИЕ ЗАМЕТКИ
        // ---------------------------------------------------------

        private async Task CreateMissingGraphNoteAsync(string title)
        {
            if (diaryFolder == null || String.IsNullOrWhiteSpace(title)) return;

            string[] destinations = new string[] { "Index", "Profiles", "Places" };
            string folderName = await YumantDialogs.ShowChoiceAsync(
                "Создать заметку",
                "Заметки «" + title + "» ещё нет. Выбери папку назначения:",
                destinations,
                "Index",
                GetAccentColor());
            if (folderName == null) return;

            string errorMessage = null;
            try
            {
                StorageFolder targetFolder = await diaryFolder.CreateFolderAsync(folderName, CreationCollisionOption.OpenIfExists);
                string safeTitle = title.Trim();
                char[] invalid = System.IO.Path.GetInvalidFileNameChars();
                foreach (char invalidCharacter in invalid)
                    safeTitle = safeTitle.Replace(invalidCharacter, '_');
                safeTitle = safeTitle.Replace('/', '_').Replace('\\', '_').Trim();
                if (String.IsNullOrWhiteSpace(safeTitle))
                    throw new InvalidOperationException("Название заметки содержит недопустимые символы.");
                if (!safeTitle.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                    !safeTitle.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) safeTitle += ".md";

                // Поиск файла через перечисление исключает await внутри catch (C# 5 / VS2013).
                IReadOnlyList<StorageFile> existingFiles = await targetFolder.GetFilesAsync();
                StorageFile created = existingFiles.FirstOrDefault(file =>
                    String.Equals(file.Name, safeTitle, StringComparison.OrdinalIgnoreCase));
                bool isNewFile = created == null;
                if (isNewFile)
                    created = await targetFolder.CreateFileAsync(safeTitle, CreationCollisionOption.FailIfExists);

                allDiaryFiles[created.Path] = created;
                diaryScanFolders[targetFolder.Path] = targetFolder;
                if (isNewFile)
                    await FileIO.WriteTextAsync(created, String.Empty);
                await YumantCache.SaveDiaryAllFilesAsync(diaryFolder, allDiaryFiles);
                await YumantCache.SaveDiaryFoldersAsync(diaryFolder, diaryScanFolders.Values);
                graphCache.Remove(created.Path);
                await SaveGraphCacheAsync();
                await OpenEditorAsync(created);
                await RefreshNotesGraphAsync();
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось создать заметку: " + ex.Message;
            }

            if (!String.IsNullOrEmpty(errorMessage))
            {
                Windows.UI.Popups.MessageDialog error = new Windows.UI.Popups.MessageDialog(YumantLocalization.T(errorMessage));
                await error.ShowAsync();
            }
        }

        private void GraphCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (graphDraggingNode != null || NotesGraphCanvas == null)
                return;

            GraphVisualNode node = FindGraphNodeFromPointerSource(e.OriginalSource);
            if (node == null)
                return;

            // Для мыши принимаем только левую кнопку. Для пальца/пера
            // PointerDeviceType.Touch/Pen проходит без проверки кнопок.
            if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse &&
                !e.GetCurrentPoint(NotesGraphCanvas).Properties.IsLeftButtonPressed)
            {
                return;
            }

            // ScrollViewer может начать системную панораму раньше, чем дочерний
            // элемент получает PointerMoved. Отменяем прямую манипуляцию родителя.
            NotesGraphCanvas.CancelDirectManipulations();

            // На время перетаскивания отключаем распознавание жестов ScrollViewer.
            // После отпускания пальца исходный режим будет восстановлен.
            if (NotesGraphScrollViewer != null)
            {
                graphPreviousScrollManipulationMode =
                    NotesGraphScrollViewer.ManipulationMode;
                graphScrollManipulationModeSaved = true;
                NotesGraphScrollViewer.ManipulationMode = ManipulationModes.None;
            }

            if (!NotesGraphCanvas.CapturePointer(e.Pointer))
            {
                RestoreGraphScrollManipulationMode();
                return;
            }

            Windows.Foundation.Point position =
                e.GetCurrentPoint(NotesGraphCanvas).Position;

            graphDraggingNode = node;
            graphDraggingPointerId = e.Pointer.PointerId;
            graphDragOffsetX = node.X - position.X;
            graphDragOffsetY = node.Y - position.Y;
            graphDragStartPointerX = position.X;
            graphDragStartPointerY = position.Y;
            graphDragMoved = false;

            // Останавливаем всплытие pointer-жеста в ScrollViewer.
            e.Handled = true;
        }

        private void GraphCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (graphDraggingNode == null ||
                e.Pointer.PointerId != graphDraggingPointerId ||
                NotesGraphCanvas == null)
            {
                return;
            }

            // Пока Canvas удерживает pointer, ScrollViewer не должен
            // трактовать движение пальца как панорамирование холста.
            e.Handled = true;

            Windows.Foundation.Point position =
                e.GetCurrentPoint(NotesGraphCanvas).Position;

            double deltaX = position.X - graphDragStartPointerX;
            double deltaY = position.Y - graphDragStartPointerY;

            if (!graphDragMoved &&
                deltaX * deltaX + deltaY * deltaY <
                GraphDragThreshold * GraphDragThreshold)
            {
                return;
            }

            graphDragMoved = true;

            double minimumX = 72.0;
            double maximumX = Math.Max(minimumX, NotesGraphCanvas.Width - 72.0);
            double minimumY = graphDraggingNode.Radius + 4.0;
            double maximumY = Math.Max(
                minimumY,
                NotesGraphCanvas.Height - graphDraggingNode.Radius - 44.0);

            graphDraggingNode.X = Math.Max(
                minimumX,
                Math.Min(maximumX, position.X + graphDragOffsetX));
            graphDraggingNode.Y = Math.Max(
                minimumY,
                Math.Min(maximumY, position.Y + graphDragOffsetY));
            graphDraggingNode.VelocityX = 0;
            graphDraggingNode.VelocityY = 0;

            UpdateGraphNodePosition(graphDraggingNode);
            UpdateGraphNodeEdges(graphDraggingNode);
        }

        private void GraphCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            EndGraphNodeDrag(e, true);
        }

        private void GraphCanvas_PointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            EndGraphNodeDrag(e, false);
        }

        private void GraphCanvas_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            EndGraphNodeDrag(e, false);
        }

        private void EndGraphNodeDrag(
            PointerRoutedEventArgs e,
            bool completed)
        {
            if (graphDraggingNode == null ||
                e.Pointer.PointerId != graphDraggingPointerId)
            {
                return;
            }

            GraphVisualNode completedNode = graphDraggingNode;
            bool wasMoved = graphDragMoved;
            bool shouldActivate = completed && !graphDragMoved;

            // Сначала сбрасываем состояние, затем отпускаем capture:
            // PointerCaptureLost может прийти повторно при ReleasePointerCapture.
            graphDraggingNode = null;
            graphDraggingPointerId = 0;
            graphDragMoved = false;

            if (NotesGraphCanvas != null)
                NotesGraphCanvas.ReleasePointerCapture(e.Pointer);

            RestoreGraphScrollManipulationMode();

            if (completed)
                e.Handled = true;

            if (!shouldActivate)
            {
                foreach (GraphVisualNode node in graphNodes)
                {
                    node.Dot.Opacity = 1.0;
                    node.Label.Visibility = Visibility.Visible;
                    node.Label.Opacity = 1.0;
                }

                foreach (GraphVisualEdge edge in graphEdges)
                    edge.Shape.Opacity = 1.0;
            }

            // Короткое нажатие открывает заметку. Движение пальцем/мышью
            // только перемещает узел и не открывает его.
            if (wasMoved)
            {
                var saveLayout = SaveGraphLayoutCacheAsync();
            }
            if (shouldActivate)
                ActivateGraphNodeAsync(completedNode);
        }

        private void RestoreGraphScrollManipulationMode()
        {
            if (!graphScrollManipulationModeSaved)
                return;

            if (NotesGraphScrollViewer != null)
                NotesGraphScrollViewer.ManipulationMode =
                    graphPreviousScrollManipulationMode;

            graphScrollManipulationModeSaved = false;
        }

        private async void ActivateGraphNodeAsync(GraphVisualNode node)
        {
            if (node == null)
                return;

            if (node.File != null)
            {
                await OpenEditorAsync(node.File);
                return;
            }

            await CreateMissingGraphNoteAsync(node.Title);
        }

        private void UpdateGraphNodeEdges(GraphVisualNode node)
        {
            if (node == null)
                return;

            foreach (GraphVisualEdge edge in graphEdges)
            {
                if (!edge.VisualAttached)
                    continue;

                if (edge.First == node)
                {
                    edge.Shape.X1 = node.X;
                    edge.Shape.Y1 = node.Y;
                }

                if (edge.Second == node)
                {
                    edge.Shape.X2 = node.X;
                    edge.Shape.Y2 = node.Y;
                }
            }
        }

        private void GraphNode_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement; GraphVisualNode selected = element == null ? null : element.Tag as GraphVisualNode; if (selected == null) return;
            HashSet<GraphVisualNode> related = new HashSet<GraphVisualNode>(); related.Add(selected);
            foreach (GraphVisualEdge edge in graphEdges) if (edge.First == selected || edge.Second == selected) { related.Add(edge.First); related.Add(edge.Second); }
            foreach (GraphVisualNode node in graphNodes) { bool active = related.Contains(node); node.Dot.Opacity = active ? 1.0 : 0.18; node.Label.Visibility = Visibility.Visible; node.Label.Opacity = active ? 1.0 : 0.55; }
            foreach (GraphVisualEdge edge in graphEdges) edge.Shape.Opacity = related.Contains(edge.First) && related.Contains(edge.Second) ? 1.0 : 0.12;
        }

        private void GraphNode_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            // Не сбрасываем подсветку, пока захваченный указатель перетаскивает узел.
            if (graphDraggingNode != null)
                return;

            foreach (GraphVisualNode node in graphNodes) { node.Dot.Opacity = 1.0; node.Label.Visibility = Visibility.Visible; node.Label.Opacity = 1.0; }
            foreach (GraphVisualEdge edge in graphEdges) edge.Shape.Opacity = 1.0;
        }

    }
}
