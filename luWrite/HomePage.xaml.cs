using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Foundation;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.ApplicationModel.Search;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;
using Windows.UI.Notifications;
using Windows.UI.Popups;
using Windows.Data.Xml.Dom;
using Windows.UI.Core;
using Windows.System;
using Windows.UI.ApplicationSettings;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml.Navigation;

namespace Yumant
{
    public sealed partial class HomePage : Page
    {
        private const string StorageRootTokenKey = "Yumant_StorageRootToken";
        private const string StorageRootToken = "Yumant_StorageRoot";
        private const string StorageDiaryFolderName = "Дневник";
        private const string StorageProjectsFolderName = "Проекты";
        private const string StorageNotesFolderName = "Заметки";
        private StorageFolder storageRootFolder;
        private const string DiaryFolderTokenKey = "Yumant_DiaryFolder";
        private const string DiaryFolderToken = "Yumant_DiaryFolderToken";
        private const string EmbeddedFontName = "iA Writer Mono S";
        private const string ProjectsFolderTokenKey = "Yumant_ProjectsFolder";
        private const string LastFileToken = "Yumant_LastDocument";
        private const string LastFileTokenKey = "Yumant_LastOpenedFile";
        private const string ProjectsToken = "Yumant_ProjectsRoot";

        private StorageFolder diaryFolder;
        private StorageFolder projectsFolder;

        // Сохраняем исходные цвета элементов всей главной части приложения,
        // чтобы светлая тема могла менять палитру, а тёмная возвращала её точно.
        private readonly Dictionary<TextBlock, Brush> lightTileTextForegrounds =
            new Dictionary<TextBlock, Brush>();
        private readonly Dictionary<Control, Brush> lightTileControlForegrounds =
            new Dictionary<Control, Brush>();
        private readonly Dictionary<Border, Brush> lightTileBorderBackgrounds =
            new Dictionary<Border, Brush>();
        private readonly Dictionary<Control, Brush> lightTileControlBackgrounds =
            new Dictionary<Control, Brush>();
        private readonly Dictionary<Panel, Brush> lightTilePanelBackgrounds =
            new Dictionary<Panel, Brush>();
        private readonly Dictionary<Border, Brush> lightTileBorderBrushes =
            new Dictionary<Border, Brush>();
        private readonly Dictionary<Control, Brush> lightTileControlBorderBrushes =
            new Dictionary<Control, Brush>();

        private DateTime calendarMonth;
        private bool animateNextDiaryCalendarText;
        private double diaryCalendarTextDirection = 1.0;
        private double diaryTextAnimationDirection = 1.0;
        private readonly Dictionary<TextBlock, Storyboard> diaryTextAnimations =
            new Dictionary<TextBlock, Storyboard>();

        private readonly Dictionary<string, StorageFile> diaryFiles =
            new Dictionary<string, StorageFile>();

        private readonly Dictionary<string, int> diaryWordCounts =
            new Dictionary<string, int>();

        // Постоянный индекс всех заметок дневника и списка известных папок.
        // Нужен также графу: в нём участвуют не только ежедневные файлы.
        private readonly Dictionary<string, StorageFile> allDiaryFiles =
            new Dictionary<string, StorageFile>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, StorageFolder> diaryScanFolders =
            new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> diaryFolderModifiedTicks =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private bool diaryFolderIndexLoaded;
        private bool forceFullDiaryScan;
        private bool quickHomeOnlyIndex;
        private DateTime displayedDiaryDate = DateTime.Today;
        private bool showingDiaryYearStats;
        private bool calendarExpandedForTwoMonths;

        private StorageFolder currentProjectFolder;
        // Root of the selected project and the currently browsed folder are kept separately.
        private StorageFolder currentProjectBrowseFolder;
        private readonly Stack<StorageFolder> projectBrowseFolderStack = new Stack<StorageFolder>();
        private StorageFolder projectNotesRootFolder;
        private StorageFolder currentProjectNotesFolder;
        private readonly Stack<StorageFolder> projectNotesFolderStack = new Stack<StorageFolder>();

        // Заметка проекта хранится в корне «Заметок из проектов» и связана
        // с папкой проекта через одноимённый .link-файл.
        private StorageFolder currentProjectSidebarNoteProjectFolder;
        private StorageFile currentProjectSidebarNoteFile;
        private DispatcherTimer projectSidebarNoteSaveTimer;
        private readonly SemaphoreSlim projectSidebarNoteSaveGate = new SemaphoreSlim(1, 1);
        private bool isLoadingProjectSidebarNote;
        private bool projectSidebarNoteDirty;
        private bool projectInfoPanelVisible = true;
        private int currentProjectInfoWordCount;
        private int currentProjectInfoGoalWords;

        // Каждое новое построение списка отменяет визуальную часть предыдущего.
        // Это предотвращает задвоение карточек при одновременном обновлении из нескольких событий.
        private int projectsRenderVersion;
        private int projectNotesRenderVersion;
        private volatile int storageScanGeneration;
        private volatile int projectScanGeneration;

        private sealed class ExplorerDragRequest
        {
            public StackPanel Parent;
            public StackPanel Item;
            public string OrderKey;
        }

        private sealed class ExplorerDragState
        {
            public UIElement Handle;
            public StackPanel Parent;
            public StackPanel Item;
            public string OrderKey;
            public uint PointerId;
            public double StartY;
            public int TargetIndex;
            public TranslateTransform Translation;
            public bool IsDragging;
        }


        private ExplorerDragState activeExplorerDrag;
        private const string ProjectNotesFolderName = "Заметки из проектов";
        private const string DiaryFilesFolderName = "Файлы дневника";
        private static readonly string[] DiaryReferenceFolderNames = new string[] { "INDEX", "PROFILES", "PLACES" };
        private const string ProjectNotesRootToken = "Yumant_NotesRoot";
        private const string ProjectNotesRootTokenKey = "Yumant_NotesRootToken";
        private const string LegacyProjectNotesRootToken = "Yumant_ProjectNotesRoot";
        private const string LegacyProjectNotesRootTokenKey = "Yumant_ProjectNotesRootToken";

        private bool initialized;
        private bool isStartupStorageSelectionRunning;
        private bool hasAppliedStartupHomePage;

        private static readonly string[] AllHomeSectionKeys = new string[]
        {
            "Diary", "Projects", "Notes", "Summary", "Statistics", "Graph"
        };

        // Текущий раздел; FlipView больше не используется как навигационный контейнер.
        private string currentHomePageKey = "Diary";
        private string lastPrimaryHomePageKey = "Diary";
        private Visibility pageSelectorPreviousBottomBarVisibility = Visibility.Visible;
        private bool isPageSelectorClosing;

        // Защита от повторного запуска синхронизации
        private bool isSyncing;
        private bool isLoadingHomeSettings;
        private bool isWebDavOperationRunning;
        private WebDavProgressInfo lastWebDavProgressInfo;
        // Единый лимит дисковых операций для параллельных сканов дневника,
        // проектов и заметок. На Surface RT не создаём три независимые очереди I/O.
        private readonly SemaphoreSlim libraryScanThrottle = new SemaphoreSlim(4, 4);

        // Отложенное скрытие числового процента после завершения сканирования.
        // Версия отменяет предыдущий таймер, если началось новое сканирование.
        private int scanProgressHideVersion;
        private bool isSettingsCharmRegistered;
        private SearchPane homeSearchPane;
        private bool isSearchPaneRegistered;
        private const int SearchScopeNone = 0;
        private const int SearchScopeProjects = 1;
        private const int SearchScopeNotes = 2;
        private int activeSearchScope = SearchScopeNone;
        private bool isUpdatingSearchAdapter;
        private string pendingSearchQueryAfterStorage;
        private DispatcherTimer homeClockTimer;

        // Фоновая синхронизация выполняется при запуске и по явной команде.
        // Периодического обхода библиотеки больше нет.
        private bool isHomeActive;
        private bool isDiaryScanRunning;
        private bool initialSyncStarted;
        private bool returnHomeSyncRunning;
        private int anniversaryRefreshVersion;
        private const string HomePreviewCacheSettingKey = "Yumant_HomePreviewSnapshot";
        private int homePreviewRefreshVersion;

        // Проектная библиотека держит список папок и открытых файлов в памяти.
        // Повторные переходы по разделам не перечисляют всё дерево диска.
        private readonly Dictionary<string, StorageFolder> projectFolderCache =
            new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<StorageFile>> projectFilesByFolder =
            new Dictionary<string, List<StorageFile>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<StorageFile> projectRootFilesCache = new List<StorageFile>();
        private bool projectFolderCacheLoaded;
        private bool projectRootFilesCacheLoaded;
        private bool projectFolderTreeLoaded;
        private bool projectFolderIndexHadMissing;
        private readonly Dictionary<string, StorageFolder> projectKnownFolders =
            new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> projectFolderModifiedTicks =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private bool notesFolderTreeLoaded;
        private string notesFolderTreeRootPath;
        private readonly Dictionary<string, StorageFolder> notesKnownFolders =
            new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> notesFolderModifiedTicks =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        // Текущий акцент также используется при построении узлов графа.
        private Color appliedAccentColor = Color.FromArgb(255, 190, 105, 35);
        private const string ProjectFolderIndexSettingKey = "Yumant_ProjectFolderIndex";
        private const string ProjectScanRootSettingKey = "Yumant_ProjectScanRoot";

        private readonly List<string> homeAvailableFonts = new List<string>
        {
            EmbeddedFontName, "Segoe UI", "Arial", "Calibri", "Cambria",
            "Consolas", "Courier New", "Georgia", "Tahoma", "Times New Roman", "Verdana"
        };

        private bool IsHomePageSelected(string pageKey)
        {
            return String.Equals(currentHomePageKey, pageKey, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsPrimaryHomePage(string pageKey)
        {
            return pageKey == "Diary" || pageKey == "Projects" || pageKey == "Notes";
        }

        private void ApplyHomePageOrder()
        {
            RebuildHomePageItems();
        }

        private List<string> GetHomeSectionOrder()
        {
            string saved = ReadStringSetting("HomeSectionOrder", "Diary|Projects|Notes|Summary|Statistics|Graph");
            List<string> order = saved.Split('|')
                .Where(x => AllHomeSectionKeys.Contains(x))
                .Distinct()
                .ToList();
            foreach (string key in AllHomeSectionKeys)
                if (!order.Contains(key)) order.Add(key);
            return order;
        }

        private string GetHomeSectionTitle(string key)
        {
            switch (key)
            {
                case "Diary": return YumantLocalization.T("Дневник");
                case "Projects": return YumantLocalization.T("Проекты");
                case "Notes": return YumantLocalization.T("Заметки");
                case "Summary": return YumantLocalization.T("Итоги");
                case "Statistics": return YumantLocalization.T("Статистика");
                case "Graph": return YumantLocalization.T("Граф");
                default: return key;
            }
        }

        private void PopulateHomeSectionOrderPanel()
        {
            if (HomeSectionOrderPanel == null) return;
            HomeSectionOrderPanel.Children.Clear();
            List<string> order = GetHomeSectionOrder();

            for (int i = 0; i < order.Count; i++)
            {
                string key = order[i];
                Grid row = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 52 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock title = new TextBlock
                {
                    Text = (i + 1).ToString() + ".  " + GetHomeSectionTitle(key),
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 14,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 236, 236, 236)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(title, 0);
                row.Children.Add(title);

                StackPanel buttons = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                AppBarButton up = new AppBarButton
                {
                    Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                    IsCompact = true,
                    Label = YumantLocalization.T("Переместить выше"),
                    Icon = new SymbolIcon(Symbol.Up),
                    Tag = key + "|UP",
                    Margin = new Thickness(2, 0, 2, 0),
                    IsEnabled = i > 0
                };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(up, YumantLocalization.T("Переместить выше"));
                ToolTipService.SetToolTip(up, YumantLocalization.T("Переместить выше"));
                up.Click += HomeSectionOrderMove_Click;
                SymbolIcon downIcon = new SymbolIcon(Symbol.Up);
                downIcon.RenderTransform = new RotateTransform { Angle = 180.0 };
                downIcon.RenderTransformOrigin = new Point(0.5, 0.5);
                AppBarButton down = new AppBarButton
                {
                    Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                    IsCompact = true,
                    Label = YumantLocalization.T("Переместить ниже"),
                    Icon = downIcon,
                    Tag = key + "|DOWN",
                    Margin = new Thickness(2, 0, 0, 0),
                    IsEnabled = i < order.Count - 1
                };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(down, YumantLocalization.T("Переместить ниже"));
                ToolTipService.SetToolTip(down, YumantLocalization.T("Переместить ниже"));
                down.Click += HomeSectionOrderMove_Click;
                buttons.Children.Add(up);
                buttons.Children.Add(down);
                Grid.SetColumn(buttons, 1);
                row.Children.Add(buttons);
                HomeSectionOrderPanel.Children.Add(row);
            }
        }

        private void HomeSectionOrderMove_Click(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null || button.Tag == null) return;
            string[] parts = button.Tag.ToString().Split('|');
            if (parts.Length != 2) return;

            List<string> order = GetHomeSectionOrder();
            int index = order.IndexOf(parts[0]);
            if (index < 0) return;
            int target = parts[1] == "UP" ? index - 1 : index + 1;
            if (target < 0 || target >= order.Count) return;

            string value = order[index];
            order.RemoveAt(index);
            order.Insert(target, value);
            SaveSetting("HomeSectionOrder", String.Join("|", order.ToArray()));
            PopulateHomeSectionOrderPanel();
            ApplyHomePageOrder();
        }

        private bool IsHomePageAvailable(string pageKey)
        {
            if (pageKey == "Projects") return ReadBooleanSetting("ShowProjectsPage", true);
            if (pageKey == "Notes") return ReadBooleanSetting("ShowNotesPage", true);
            return AllHomeSectionKeys.Contains(pageKey);
        }

        private void ApplyStartupHomePageSelection()
        {
            if (hasAppliedStartupHomePage) return;
            string pageKey = ReadStringSetting("HomeStartPage", "Diary");
            if (!IsHomePageAvailable(pageKey)) pageKey = "Diary";
            currentHomePageKey = pageKey;
            SetActiveSearchScopeForPage(pageKey);
            lastPrimaryHomePageKey = IsPrimaryHomePage(pageKey) ? pageKey : "Diary";
            hasAppliedStartupHomePage = true;
            RebuildHomePageItems();
        }

        private void ApplyHomePageVisibility()
        {
            string previous = currentHomePageKey;
            RebuildHomePageItems();
            if (!String.Equals(previous, currentHomePageKey, StringComparison.OrdinalIgnoreCase))
                OnHomePageChanged();
        }

        private void RebuildHomePageItems()
        {
            if (HomePagesHost == null || DiaryPageItem == null || ProjectsPageItem == null ||
                NotesPageItem == null || StatisticsPageItem == null || GraphPageItem == null || SummaryPageItem == null)
                return;

            bool showProjects = ReadBooleanSetting("ShowProjectsPage", true);
            bool showNotes = ReadBooleanSetting("ShowNotesPage", true);

            if (currentHomePageKey == "Projects" && !showProjects)
                currentHomePageKey = "Diary";
            if (currentHomePageKey == "Notes" && !showNotes)
                currentHomePageKey = "Diary";
            if (!IsPrimaryHomePage(currentHomePageKey) &&
                currentHomePageKey != "Statistics" && currentHomePageKey != "Graph" && currentHomePageKey != "Summary")
                currentHomePageKey = "Diary";

            DiaryPageItem.Visibility = IsHomePageSelected("Diary") ? Visibility.Visible : Visibility.Collapsed;
            ProjectsPageItem.Visibility = showProjects && IsHomePageSelected("Projects") ? Visibility.Visible : Visibility.Collapsed;
            NotesPageItem.Visibility = showNotes && IsHomePageSelected("Notes") ? Visibility.Visible : Visibility.Collapsed;
            StatisticsPageItem.Visibility = IsHomePageSelected("Statistics") ? Visibility.Visible : Visibility.Collapsed;
            GraphPageItem.Visibility = IsHomePageSelected("Graph") ? Visibility.Visible : Visibility.Collapsed;
            SummaryPageItem.Visibility = IsHomePageSelected("Summary") ? Visibility.Visible : Visibility.Collapsed;

            UpdatePageSelectorItems();
        }

        private void UpdatePageSelectorItems()
        {
            if (PageSelectorItemsPanel == null)
                return;

            PageSelectorItemsPanel.Children.Clear();
            bool showProjects = ReadBooleanSetting("ShowProjectsPage", true);
            bool showNotes = ReadBooleanSetting("ShowNotesPage", true);
            List<string> order = GetHomeSectionOrder();

            foreach (string key in order)
            {
                if (key == "Diary") PageSelectorItemsPanel.Children.Add(PageSelectorDiaryButton);
                else if (key == "Projects" && showProjects) PageSelectorItemsPanel.Children.Add(PageSelectorProjectsButton);
                else if (key == "Notes" && showNotes) PageSelectorItemsPanel.Children.Add(PageSelectorNotesButton);
                else if (key == "Summary") PageSelectorItemsPanel.Children.Add(PageSelectorSummaryButton);
                else if (key == "Statistics") PageSelectorItemsPanel.Children.Add(PageSelectorStatisticsButton);
                else if (key == "Graph") PageSelectorItemsPanel.Children.Add(PageSelectorGraphButton);
            }

            UpdatePageSelectorColors();
        }

        private void UpdatePageSelectorColors()
        {
            if (PageSelectorItemsPanel == null)
                return;

            SolidColorBrush normalBrush = new SolidColorBrush(GetHomeThemeForeground());
            SolidColorBrush accentBrush = GetAccentBrush();
            SolidColorBrush transparentBrush = new SolidColorBrush(Colors.Transparent);

            foreach (UIElement element in PageSelectorItemsPanel.Children)
            {
                Button item = element as Button;
                if (item == null || item.Tag == null)
                    continue;

                bool selected = String.Equals(
                    item.Tag.ToString(),
                    currentHomePageKey,
                    StringComparison.OrdinalIgnoreCase);

                item.Background = transparentBrush;
                item.BorderBrush = transparentBrush;
                item.BorderThickness = new Thickness(0);
                item.FontWeight = Windows.UI.Text.FontWeights.Light;
                item.Foreground = selected ? (Brush)accentBrush : normalBrush;
                SetPageSelectorItemTextBrush(item, selected ? (Brush)accentBrush : normalBrush);

                item.PointerEntered -= PageSelectorItem_PointerEntered;
                item.PointerExited -= PageSelectorItem_PointerExited;
                item.PointerEntered += PageSelectorItem_PointerEntered;
                item.PointerExited += PageSelectorItem_PointerExited;
            }
        }

        private void SetPageSelectorItemTextBrush(Button item, Brush brush)
        {
            if (item == null)
                return;

            TextBlock text = item.Content as TextBlock;
            if (text != null)
            {
                text.Foreground = brush;
                text.FontWeight = Windows.UI.Text.FontWeights.Light;
                text.FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI");
                text.FontSize = 42;
            }

            SymbolIcon icon = item.Content as SymbolIcon;
            if (icon != null)
                icon.Foreground = brush;
        }

        private SolidColorBrush GetLighterAccentBrush()
        {
            if (IsLightHomeTheme())
                return new SolidColorBrush(GetHomeAccentTextColor());

            Color accent = appliedAccentColor;
            byte red = (byte)Math.Min(255, accent.R + (255 - accent.R) * 28 / 100);
            byte green = (byte)Math.Min(255, accent.G + (255 - accent.G) * 28 / 100);
            byte blue = (byte)Math.Min(255, accent.B + (255 - accent.B) * 28 / 100);
            return new SolidColorBrush(Color.FromArgb(255, red, green, blue));
        }

        private void PageSelectorItem_PointerEntered(
            object sender,
            PointerRoutedEventArgs e)
        {
            Button item = sender as Button;
            if (item == null)
                return;

            SolidColorBrush hoverBrush = GetLighterAccentBrush();
            item.Background = new SolidColorBrush(Colors.Transparent);
            item.BorderBrush = new SolidColorBrush(Colors.Transparent);
            item.Foreground = hoverBrush;
            item.FontWeight = Windows.UI.Text.FontWeights.Light;
            SetPageSelectorItemTextBrush(item, hoverBrush);
        }

        private void PageSelectorItem_PointerExited(
            object sender,
            PointerRoutedEventArgs e)
        {
            Button item = sender as Button;
            if (item == null || item.Tag == null)
                return;

            bool selected = String.Equals(
                item.Tag.ToString(),
                currentHomePageKey,
                StringComparison.OrdinalIgnoreCase);

            Brush foreground = selected
                ? (Brush)GetAccentBrush()
                : new SolidColorBrush(GetHomeThemeForeground());

            item.Background = new SolidColorBrush(Colors.Transparent);
            item.BorderBrush = new SolidColorBrush(Colors.Transparent);
            item.Foreground = foreground;
            item.FontWeight = Windows.UI.Text.FontWeights.Light;
            SetPageSelectorItemTextBrush(item, foreground);
        }

        private Color GetHomeThemeForeground()
        {
            // Keep neutral text aligned with the selected light palette.
            // Accent-colored labels remain accent-colored.
            string theme = ReadStringSetting("Theme", "Standard");
            if (theme == "Sepia") return Color.FromArgb(255, 35, 29, 18);
            if (theme == "SolarizedLight") return Color.FromArgb(255, 54, 76, 82);
            return IsLightHomeTheme()
                ? Color.FromArgb(255, 25, 25, 25)
                : Color.FromArgb(255, 236, 236, 236);
        }

        private void HomePageVisibility_Toggled(object sender, RoutedEventArgs e)
        {
            if (isLoadingHomeSettings) return;
            SaveSetting("ShowProjectsPage", ShowProjectsPageToggle == null || ShowProjectsPageToggle.IsOn);
            SaveSetting("ShowNotesPage", ShowNotesPageToggle == null || ShowNotesPageToggle.IsOn);
            string startPage = ReadStringSetting("HomeStartPage", "Diary");
            if (!IsHomePageAvailable(startPage)) SaveSetting("HomeStartPage", "Diary");
            ApplyHomePageVisibility();
            if (HomeStartPageComboBox != null)
            {
                string selectedStart = ReadStringSetting("HomeStartPage", "Diary");
                foreach (ComboBoxItem option in HomeStartPageComboBox.Items)
                {
                    if (option.Tag != null && option.Tag.ToString() == selectedStart)
                    {
                        isLoadingHomeSettings = true;
                        HomeStartPageComboBox.SelectedItem = option;
                        isLoadingHomeSettings = false;
                        break;
                    }
                }
            }
        }

        private void HomeStartPageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoadingHomeSettings || HomeStartPageComboBox == null) return;
            ComboBoxItem item = HomeStartPageComboBox.SelectedItem as ComboBoxItem;
            if (item == null || item.Tag == null) return;
            string pageKey = item.Tag.ToString();
            if (!IsHomePageAvailable(pageKey))
            {
                pageKey = "Diary";
                isLoadingHomeSettings = true;
                foreach (ComboBoxItem option in HomeStartPageComboBox.Items)
                {
                    if (option.Tag != null && option.Tag.ToString() == pageKey)
                    {
                        HomeStartPageComboBox.SelectedItem = option;
                        break;
                    }
                }
                isLoadingHomeSettings = false;
            }
            SaveSetting("HomeStartPage", pageKey);
        }

        private void HomePageTitleButton_Click(object sender, RoutedEventArgs e)
        {
            ShowPageSelector();
        }

        private void HomePageTitleText_Tapped(object sender, TappedRoutedEventArgs e)
        {
            ShowPageSelector();
            if (e != null) e.Handled = true;
        }

        private void ShowMainSections_Click(object sender, RoutedEventArgs e)
        {
            ShowPageSelector();
        }

        private void ShowStatisticsPage_Click(object sender, RoutedEventArgs e)
        {
            SetHomePage("Statistics");
        }

        private void ShowGraphPage_Click(object sender, RoutedEventArgs e)
        {
            SetHomePage("Graph");
        }

        private void ReturnToMainPage_Click(object sender, RoutedEventArgs e)
        {
            string target = lastPrimaryHomePageKey;
            if (target == "Projects" && !ReadBooleanSetting("ShowProjectsPage", true)) target = "Diary";
            if (target == "Notes" && !ReadBooleanSetting("ShowNotesPage", true)) target = "Diary";
            SetHomePage(target);
        }

        private void PageSelectorItem_Click(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null || button.Tag == null) return;
            SetHomePage(button.Tag.ToString());
            HidePageSelector();
        }

        private void PageSelectorCancel_Click(object sender, RoutedEventArgs e)
        {
            HidePageSelector();
        }

        private void PageSelectorOverlay_Tapped(object sender, TappedRoutedEventArgs e)
        {
            // Нажатия по кнопкам списка должны обрабатываться их Click-событием.
            // Любое касание за пределами пунктов закрывает полноэкранный список.
            DependencyObject current = e.OriginalSource as DependencyObject;
            while (current != null)
            {
                Button item = current as Button;
                if (item != null && item.Tag != null)
                {
                    string key = item.Tag.ToString();
                    if (key == "Diary" || key == "Projects" || key == "Notes" ||
                        key == "Statistics" || key == "Graph" || key == "Summary")
                    {
                        e.Handled = true;
                        return;
                    }
                }

                if (Object.ReferenceEquals(current, PageSelectorOverlay))
                    break;

                current = VisualTreeHelper.GetParent(current);
            }

            HidePageSelector();
            e.Handled = true;
        }

        private void SetHomePage(string pageKey)
        {
            if (pageKey == "Projects" && !ReadBooleanSetting("ShowProjectsPage", true)) return;
            if (pageKey == "Notes" && !ReadBooleanSetting("ShowNotesPage", true)) return;
            if (!IsPrimaryHomePage(pageKey) && pageKey != "Statistics" && pageKey != "Graph" && pageKey != "Summary") return;

            // При каждом новом входе в «Итоги» пересчитываем данные: за время,
            // проведённое в редакторе, дневниковые записи могли измениться.
            if (pageKey == "Summary" && !IsHomePageSelected("Summary"))
                InvalidateYearlySummaryCache();

            if (IsPrimaryHomePage(pageKey))
                lastPrimaryHomePageKey = pageKey;
            else if (IsPrimaryHomePage(currentHomePageKey))
                lastPrimaryHomePageKey = currentHomePageKey;

            if (String.Equals(currentHomePageKey, pageKey, StringComparison.OrdinalIgnoreCase))
            {
                UpdatePageSelectorColors();
                if (pageKey == "Diary")
                {
                    var resetToday = ResetTodayTileToCurrentDateAsync();
                }
                return;
            }

            currentHomePageKey = pageKey;
            SetActiveSearchScopeForPage(pageKey);
            RebuildHomePageItems();
            OnHomePageChanged();
            ApplyStoredTheme();
            if (pageKey == "Diary")
            {
                var resetToday = ResetTodayTileToCurrentDateAsync();
            }
        }

        private TranslateTransform GetPageSelectorOverlayTransform()
        {
            if (PageSelectorOverlay == null) return null;
            TranslateTransform transform = PageSelectorOverlay.RenderTransform as TranslateTransform;
            if (transform == null)
            {
                transform = new TranslateTransform();
                PageSelectorOverlay.RenderTransform = transform;
            }
            return transform;
        }

        private void ShowPageSelector()
        {
            if (PageSelectorOverlay == null || PageSelectorOverlay.Visibility == Visibility.Visible)
                return;

            UpdatePageSelectorItems();
            AppBar bottomBar = this.BottomAppBar as AppBar;
            if (bottomBar != null)
            {
                bottomBar.IsOpen = false;
                pageSelectorPreviousBottomBarVisibility = bottomBar.Visibility;
                bottomBar.Visibility = Visibility.Collapsed;
            }

            isPageSelectorClosing = false;
            PageSelectorOverlay.Visibility = Visibility.Visible;
            PageSelectorOverlay.Opacity = 0;
            TranslateTransform selectorTransform = GetPageSelectorOverlayTransform();
            if (selectorTransform != null)
                selectorTransform.X = -42;

            Storyboard show = new Storyboard();
            DoubleAnimation fade = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(240),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, PageSelectorOverlay);
            Storyboard.SetTargetProperty(fade, "Opacity");
            show.Children.Add(fade);

            if (selectorTransform != null)
            {
                DoubleAnimation slide = new DoubleAnimation
                {
                    From = -42,
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(280),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(slide, selectorTransform);
                Storyboard.SetTargetProperty(slide, "X");
                show.Children.Add(slide);
            }
            show.Begin();
        }

        private void HidePageSelector()
        {
            if (PageSelectorOverlay == null || PageSelectorOverlay.Visibility != Visibility.Visible || isPageSelectorClosing)
                return;

            isPageSelectorClosing = true;
            TranslateTransform selectorTransform = GetPageSelectorOverlayTransform();
            Storyboard hide = new Storyboard();
            DoubleAnimation fade = new DoubleAnimation
            {
                From = PageSelectorOverlay.Opacity,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(160),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            Storyboard.SetTarget(fade, PageSelectorOverlay);
            Storyboard.SetTargetProperty(fade, "Opacity");
            hide.Children.Add(fade);

            if (selectorTransform != null)
            {
                DoubleAnimation slide = new DoubleAnimation
                {
                    From = selectorTransform.X,
                    To = -24,
                    Duration = TimeSpan.FromMilliseconds(180),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };
                Storyboard.SetTarget(slide, selectorTransform);
                Storyboard.SetTargetProperty(slide, "X");
                hide.Children.Add(slide);
            }

            hide.Completed += delegate
            {
                PageSelectorOverlay.Visibility = Visibility.Collapsed;
                PageSelectorOverlay.Opacity = 0;
                if (selectorTransform != null) selectorTransform.X = -42;
                isPageSelectorClosing = false;
                AppBar bottomBar = this.BottomAppBar as AppBar;
                if (bottomBar != null) bottomBar.Visibility = pageSelectorPreviousBottomBarVisibility;
            };
            hide.Begin();
        }

        private void HomeDashboardGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (HomeDashboardGrid == null || HomeCalendarTile == null || TodayTile == null || AnniversaryTile == null)
                return;

            bool previousDualCalendarState = calendarExpandedForTwoMonths;
            bool portrait = HomeDashboardGrid.ActualHeight > HomeDashboardGrid.ActualWidth;
            bool narrow = HomeDashboardGrid.ActualWidth < 760 || portrait;
            bool calendarVisible = !narrow && !ReadBooleanSetting("HideCalendarTile", false);
            bool todayVisible = !ReadBooleanSetting("HideTodayTile", false);
            bool anniversaryVisible = !ReadBooleanSetting("HideAnniversaryTile", false);

            HomeCalendarTile.Visibility = calendarVisible ? Visibility.Visible : Visibility.Collapsed;
            TodayTile.Visibility = todayVisible ? Visibility.Visible : Visibility.Collapsed;
            AnniversaryTile.Visibility = anniversaryVisible ? Visibility.Visible : Visibility.Collapsed;

            HomeDashboardGrid.ColumnDefinitions.Clear();
            HomeDashboardGrid.RowDefinitions.Clear();
            calendarExpandedForTwoMonths = calendarVisible && !todayVisible;

            if (narrow)
            {
                HomeCalendarSecondGrid.Visibility = Visibility.Collapsed;
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                int visibleCount = (todayVisible ? 1 : 0) + (anniversaryVisible ? 1 : 0);
                if (visibleCount == 2)
                {
                    HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.1, GridUnitType.Star) });
                    HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                    Grid.SetRow(TodayTile, 0);
                    Grid.SetRow(AnniversaryTile, 1);
                    TodayTile.Margin = new Thickness(0, 0, 0, 10);
                    AnniversaryTile.Margin = new Thickness(0, 10, 0, 0);
                }
                else
                {
                    HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                    if (todayVisible)
                    {
                        Grid.SetRow(TodayTile, 0);
                        TodayTile.Margin = new Thickness(0);
                    }
                    if (anniversaryVisible)
                    {
                        Grid.SetRow(AnniversaryTile, 0);
                        AnniversaryTile.Margin = new Thickness(0);
                    }
                }
                Grid.SetColumn(TodayTile, 0);
                Grid.SetColumnSpan(TodayTile, 1);
                Grid.SetColumn(AnniversaryTile, 0);
                Grid.SetColumnSpan(AnniversaryTile, 1);
                HomeCalendarTile.Margin = new Thickness(0);
                return;
            }

            int visibleTiles = (calendarVisible ? 1 : 0) + (todayVisible ? 1 : 0) + (anniversaryVisible ? 1 : 0);
            if (visibleTiles == 3)
            {
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
                HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(HomeCalendarTile, 0); Grid.SetColumnSpan(HomeCalendarTile, 1);
                Grid.SetColumn(TodayTile, 1); Grid.SetColumnSpan(TodayTile, 1);
                Grid.SetColumn(AnniversaryTile, 2); Grid.SetColumnSpan(AnniversaryTile, 1);
                HomeCalendarTile.Margin = new Thickness(0, 0, 10, 0);
                TodayTile.Margin = new Thickness(10, 0, 10, 0);
                AnniversaryTile.Margin = new Thickness(10, 0, 0, 0);
            }
            else if (visibleTiles == 2 && anniversaryVisible)
            {
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
                HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                if (calendarVisible)
                {
                    Grid.SetColumn(HomeCalendarTile, 0); Grid.SetColumnSpan(HomeCalendarTile, 2);
                    HomeCalendarTile.Margin = new Thickness(0, 0, 10, 0);
                }
                if (todayVisible)
                {
                    Grid.SetColumn(TodayTile, 0); Grid.SetColumnSpan(TodayTile, 2);
                    TodayTile.Margin = new Thickness(0, 0, 10, 0);
                }
                Grid.SetColumn(AnniversaryTile, 2); Grid.SetColumnSpan(AnniversaryTile, 1);
                AnniversaryTile.Margin = new Thickness(10, 0, 0, 0);
            }
            else if (visibleTiles == 2)
            {
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                if (calendarVisible)
                {
                    Grid.SetColumn(HomeCalendarTile, 0); Grid.SetColumnSpan(HomeCalendarTile, 1);
                    Grid.SetColumn(TodayTile, 1); Grid.SetColumnSpan(TodayTile, 1);
                }
                else
                {
                    Grid.SetColumn(TodayTile, 0); Grid.SetColumnSpan(TodayTile, 1);
                    Grid.SetColumn(AnniversaryTile, 1); Grid.SetColumnSpan(AnniversaryTile, 1);
                }
                HomeCalendarTile.Margin = new Thickness(0, 0, 10, 0);
                TodayTile.Margin = new Thickness(10, 0, 10, 0);
                AnniversaryTile.Margin = new Thickness(10, 0, 0, 0);
            }
            else if (visibleTiles == 1)
            {
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                if (calendarVisible) { Grid.SetColumn(HomeCalendarTile, 0); Grid.SetColumnSpan(HomeCalendarTile, 1); HomeCalendarTile.Margin = new Thickness(0); }
                if (todayVisible) { Grid.SetColumn(TodayTile, 0); Grid.SetColumnSpan(TodayTile, 1); TodayTile.Margin = new Thickness(0); }
                if (anniversaryVisible) { Grid.SetColumn(AnniversaryTile, 0); Grid.SetColumnSpan(AnniversaryTile, 1); AnniversaryTile.Margin = new Thickness(0); }
            }
            else
            {
                HomeDashboardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                HomeDashboardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            }

            HomeCalendarSecondGrid.Visibility = calendarExpandedForTwoMonths && !showingDiaryYearStats
                ? Visibility.Visible : Visibility.Collapsed;
            if (HomeCalendarGrid != null)
            {
                if (calendarExpandedForTwoMonths)
                {
                    HomeCalendarGrid.Margin = new Thickness(0, 0, 8, 0);
                    HomeCalendarSecondGrid.Margin = new Thickness(8, 0, 0, 0);
                }
                else
                {
                    HomeCalendarGrid.Margin = new Thickness(0);
                    HomeCalendarSecondGrid.Margin = new Thickness(0);
                }
            }
            if (HomeCalendarGrid != null &&
                (HomeCalendarGrid.Children.Count == 0 || previousDualCalendarState != calendarExpandedForTwoMonths))
                BuildHomeCalendar();
        }


        private void ProjectsGoalsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (ProjectsGoalsGrid == null)
                return;
            bool landscape = false;
            try
            {
                Windows.Graphics.Display.DisplayOrientations orientation =
                    Windows.Graphics.Display.DisplayInformation.GetForCurrentView().CurrentOrientation;
                landscape = orientation == Windows.Graphics.Display.DisplayOrientations.Landscape ||
                    orientation == Windows.Graphics.Display.DisplayOrientations.LandscapeFlipped;
            }
            catch { landscape = ProjectsGoalsGrid.ActualWidth >= 900; }
            bool fourAcross = landscape;
            ProjectsGoalsGrid.ColumnDefinitions.Clear();
            ProjectsGoalsGrid.RowDefinitions.Clear();
            // Все четыре периода располагаются в ряд только в горизонтальной ориентации.
            int columns = fourAcross ? 4 : 1;
            for (int i = 0; i < columns; i++)
                ProjectsGoalsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int rows = fourAcross ? 1 : 4;
            for (int i = 0; i < rows; i++)
                ProjectsGoalsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 4; i++)
            {
                Grid child = ProjectsGoalsGrid.Children[i] as Grid;
                if (child == null) continue;
                Grid.SetColumn(child, fourAcross ? i : 0);
                Grid.SetRow(child, fourAcross ? 0 : i);
            }
        }

        public HomePage()
        {
            InitializeComponent();
            TranslateHomeVisualTree();
            ApplyHomePageOrder();

            object savedProjectInfoVisibility = ReadSetting("Yumant_ShowProjectInfoPanel");
            bool parsedProjectInfoVisibility;
            if (savedProjectInfoVisibility != null &&
                Boolean.TryParse(savedProjectInfoVisibility.ToString(), out parsedProjectInfoVisibility))
                projectInfoPanelVisible = parsedProjectInfoVisibility;

            projectSidebarNoteSaveTimer = new DispatcherTimer();
            projectSidebarNoteSaveTimer.Interval = TimeSpan.FromMilliseconds(650);
            projectSidebarNoteSaveTimer.Tick += ProjectSidebarNoteSaveTimer_Tick;
            ApplyProjectInfoPanelLayout(false);

            // При перелистывании годовых рекордов заново применяем палитру:
            // FlipView создаёт визуальное дерево выбранной страницы отдельно.
            if (RecordsFlipView != null)
                RecordsFlipView.SelectionChanged += RecordsFlipView_SelectionChanged;

            this.NavigationCacheMode =
                Windows.UI.Xaml.Navigation.NavigationCacheMode.Required;

            calendarMonth = new DateTime(
                DateTime.Today.Year,
                DateTime.Today.Month,
                1
            );

            TodayDateText.Text = DateTime.Today.ToString("d MMMM yyyy");
            displayedDiaryDate = DateTime.Today;
            homeClockTimer = new DispatcherTimer(); homeClockTimer.Interval = TimeSpan.FromSeconds(30); homeClockTimer.Tick += delegate { UpdateHomeFooterClock(); }; homeClockTimer.Start();
            UpdateHomeFooterClock();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            TranslateHomeVisualTree();
            isHomeActive = true;
            RegisterHomeSearchPane();
            SetActiveSearchScopeForPage(currentHomePageKey);
            bool searchActivationHandled = false;
            string pendingSearchQuery = App.PendingSearchQuery;
            if (pendingSearchQuery != null)
            {
                App.PendingSearchQuery = null;
                searchActivationHandled = true;
                if (initialized)
                    ApplyExternalSearchQuery(pendingSearchQuery);
                else
                    pendingSearchQueryAfterStorage = pendingSearchQuery;
            }
            Window.Current.CoreWindow.KeyDown -= HomePage_CoreWindow_KeyDown;
            Window.Current.CoreWindow.KeyDown += HomePage_CoreWindow_KeyDown;
            if (homeClockTimer != null) homeClockTimer.Start();
            UpdateHomeFooterClock();

            if (!isSettingsCharmRegistered)
            {
                SettingsPane.GetForCurrentView().CommandsRequested += Settings_CommandsRequested;
                isSettingsCharmRegistered = true;
            }

            // При возврате из редактора не запускаем полное сканирование.
            // Карточки обновляются из уже изменённого общего кэша слов.
            if (!searchActivationHandled && initialized && HomePagesHost != null && IsHomePageSelected("Projects"))
            {
                if (currentProjectFolder != null)
                {
                    var refreshProject = ShowProjectChaptersAsync(currentProjectFolder);
                }
                else
                {
                    var refreshProjects = RefreshProjectsFromCacheAsync(null);
                }
            }
            else if (!searchActivationHandled && initialized && HomePagesHost != null && IsHomePageSelected("Notes"))
            {
                var refreshNotes = RefreshProjectNotesPageAsync();
            }
            else if (!searchActivationHandled && initialized && HomePagesHost != null && IsHomePageSelected("Statistics"))
            {
                var refreshStatistics = RefreshStatisticsAsync();
            }
            else if (!searchActivationHandled && initialized && HomePagesHost != null && IsHomePageSelected("Summary"))
            {
                InvalidateYearlySummaryCache();
                var refreshSummary = RefreshYearlySummaryAsync();
            }
            else if (!searchActivationHandled && initialized && HomePagesHost != null && IsHomePageSelected("Graph"))
            {
                var refreshGraph = RefreshNotesGraphAsync();
            }
            else if (!searchActivationHandled && initialized && HomePagesHost != null && IsHomePageSelected("Diary"))
            {
                var refreshToday = ResetTodayTileToCurrentDateAsync();
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            isHomeActive = false;
            UnregisterHomeSearchPane();
            Window.Current.CoreWindow.KeyDown -= HomePage_CoreWindow_KeyDown;
            if (homeClockTimer != null) homeClockTimer.Stop();
            if (projectSidebarNoteSaveTimer != null) projectSidebarNoteSaveTimer.Stop();
            var saveProjectSidebarNote = SaveCurrentProjectSidebarNoteAsync();

            if (isSettingsCharmRegistered)
            {
                SettingsPane.GetForCurrentView().CommandsRequested -= Settings_CommandsRequested;
                isSettingsCharmRegistered = false;
            }

            HideHomeSettings();
            if (PageSelectorOverlay != null && PageSelectorOverlay.Visibility == Visibility.Visible)
                HidePageSelector();
        }

        private void UpdateHomeFooterClock()
        {
            if (HomeFooterDateTimeText != null) HomeFooterDateTimeText.Text = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
        }

        private void HomePage_CoreWindow_KeyDown(CoreWindow sender, KeyEventArgs args)
        {
            if (PageSelectorOverlay != null && PageSelectorOverlay.Visibility == Visibility.Visible &&
                args.VirtualKey == VirtualKey.Escape)
            {
                args.Handled = true;
                HidePageSelector();
                return;
            }

            bool control = (sender.GetKeyState(VirtualKey.Control) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
            if (!control) return;
            if (args.VirtualKey == VirtualKey.L || args.VirtualKey == VirtualKey.D)
            {
                args.Handled = true;
                string current = ReadStringSetting("Theme", "Standard");
                string next = current == "Light" ? "Black" : "Light";
                SaveSetting("Theme", next); ApplyStoredTheme();
            }
        }

        private void Settings_CommandsRequested(SettingsPane sender, SettingsPaneCommandsRequestedEventArgs args)
        {
            SettingsCommand settingsCommand = new SettingsCommand("YumantHomeSettings", YumantLocalization.T("Параметры"), delegate
            {
                ShowHomeSettings();
            });
            args.Request.ApplicationCommands.Add(settingsCommand);

            SettingsCommand helpCommand = new SettingsCommand("Help", YumantLocalization.T("Справка"), delegate
            {
                ShowTextFlyout(AppInfo.HelpTitle, AppInfo.HelpText);
            });
            args.Request.ApplicationCommands.Add(helpCommand);

            SettingsCommand aboutCommand = new SettingsCommand("About", YumantLocalization.T("О программе"), delegate
            {
                ShowTextFlyout(AppInfo.AboutTitle, AppInfo.AboutText);
            });
            args.Request.ApplicationCommands.Add(aboutCommand);
        }

        // Настройки открываются на весь экран поверх страницы
        // и по-прежнему вызываются из панели Charms (Параметры).
        // Категории настроек реализованы на базовых Grid/Button/ScrollViewer,
        // поддерживаемых Windows 8.1 Store Apps.
        private void HomeSettingsCategoryButton_Click(object sender, RoutedEventArgs e)
        {
            Button selected = sender as Button;
            int index;
            if (selected == null || !Int32.TryParse(Convert.ToString(selected.Tag), out index)) return;
            SetHomeSettingsCategory(index);
        }

        private void SetHomeSettingsCategory(int index)
        {
            HomeSettingsGeneralPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            HomeSettingsEditorPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            HomeSettingsHomePanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            HomeSettingsStoragePanel.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
            HomeSettingsResetPanel.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;

            Brush accent = null;
            try { accent = this.Resources["YumantAccentBrush"] as Brush; } catch { }
            if (accent == null) accent = new SolidColorBrush(Color.FromArgb(255, 190, 105, 35));
            Brush normal = new SolidColorBrush(Color.FromArgb(255, 189, 189, 189));
            Brush transparent = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            foreach (UIElement element in HomeSettingsCategoryBar.Children)
            {
                Button tab = element as Button;
                if (tab == null) continue;
                int tabIndex;
                if (!Int32.TryParse(Convert.ToString(tab.Tag), out tabIndex)) continue;
                bool active = tabIndex == index;
                tab.Foreground = active ? accent : normal;
                tab.BorderBrush = active ? accent : transparent;
                tab.FontWeight = active ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal;
            }
        }

        private void ShowHomeSettings()
        {
            InitializeHomeSettings();
            RestoreWebDavSettingsToControls();

            AppBar bottomBar = this.BottomAppBar as AppBar;
            if (bottomBar != null)
                bottomBar.IsOpen = false;

            SetHomeSettingsCategory(0);
            HomeSettingsHost.Visibility = Visibility.Visible;
        }

        private void HomeBottomSettings_Click(object sender, RoutedEventArgs e)
        {
            ShowHomeSettings();
        }

        private void HideHomeSettings()
        {
            if (HomeSettingsHost != null)
                HomeSettingsHost.Visibility = Visibility.Collapsed;
        }

        private void HomeSettingsBack_Click(object sender, RoutedEventArgs e)
        {
            HideHomeSettings();
        }

        private async void ResetProgram_Click(object sender, RoutedEventArgs e)
        {
            MessageDialog dialog = new MessageDialog(
                YumantLocalization.T("Сбросит настройки, выбранные папки, служебные индексы и историю статистики. Документы дневника, проекты, заметки и резервные копии на диске не удаляются. После сброса Yumant закроется; при следующем запуске потребуется выбрать хранилище заново."),
                YumantLocalization.T("Сброс программы"));

            UICommand resetCommand = new UICommand(YumantLocalization.T("Сбросить"));
            UICommand cancelCommand = new UICommand(YumantLocalization.T("Отмена"));
            dialog.Commands.Add(resetCommand);
            dialog.Commands.Add(cancelCommand);
            dialog.DefaultCommandIndex = 1;
            dialog.CancelCommandIndex = 1;

            IUICommand result = await dialog.ShowAsync();
            if (!Object.ReferenceEquals(result, resetCommand)) return;

            string resetError = null;
            try
            {
                try { ApplicationData.Current.LocalSettings.Values.Clear(); }
                catch { }
                try { StorageApplicationPermissions.FutureAccessList.Clear(); }
                catch { }
                await YumantCache.ResetProgramDataAsync();
                Windows.UI.Xaml.Application.Current.Exit();
            }
            catch (Exception ex)
            {
                resetError = "Не удалось полностью сбросить программу: " + ex.Message;
            }

            // C# 5 does not allow await inside catch blocks.
            if (!String.IsNullOrEmpty(resetError))
                await ShowMessageAsync(resetError);
        }

        private void ShowTextFlyout(string title, string text)
        {
            SettingsFlyout flyout = new SettingsFlyout();
            flyout.Title = title;
            bool lightFlyout = IsLightHomeTheme();
            Color flyoutForeground = lightFlyout
                ? (ReadStringSetting("Theme", "Standard") == "Sepia" ? Color.FromArgb(255, 35, 29, 18)
                    : ReadStringSetting("Theme", "Standard") == "SolarizedLight" ? Color.FromArgb(255, 54, 76, 82)
                    : Color.FromArgb(255, 25, 25, 25))
                : Color.FromArgb(255, 236, 236, 236);
            flyout.Background = new SolidColorBrush(lightFlyout ? GetLightTileBackgroundColor() : Color.FromArgb(255, 29, 29, 29));

            ScrollViewer scrollViewer = new ScrollViewer();
            scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

            TextBlock textBlock = new TextBlock();
            textBlock.Text = text;
            textBlock.TextWrapping = TextWrapping.Wrap;
            textBlock.Foreground = new SolidColorBrush(flyoutForeground);
            textBlock.FontFamily = new FontFamily("Segoe UI");
            textBlock.FontSize = 14;
            textBlock.Margin = new Thickness(20);

            if (String.Equals(title, AppInfo.AboutTitle, StringComparison.Ordinal))
            {
                StackPanel aboutPanel = new StackPanel();
                aboutPanel.Children.Add(textBlock);
                AppBarButton github = new AppBarButton
                {
                    Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                    Label = YumantLocalization.T("Открыть GitHub Yumant"),
                    Icon = new SymbolIcon(Symbol.Link),
                    Foreground = new SolidColorBrush(flyoutForeground),
                    Margin = new Thickness(20, 0, 20, 20),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(github, YumantLocalization.T("Открыть GitHub Yumant"));
                ToolTipService.SetToolTip(github, YumantLocalization.T("Открыть GitHub Yumant"));
                github.Click += async (s, e) =>
                {
                    await Launcher.LaunchUriAsync(new Uri("https://github.com/albertkremm/yumant"));
                };
                aboutPanel.Children.Add(github);
                scrollViewer.Content = aboutPanel;
            }
            else scrollViewer.Content = textBlock;
            flyout.Content = scrollViewer;

            flyout.Show();
        }

        private void RecordsFlipView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyLightThemeTileStyle();
        }

        private async void HomePage_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            // Первый запуск не допускается без выбранного хранилища.
            // При повторном запуске ранее выданный доступ восстанавливается без диалога.
            if (!initialized)
            {
                if (isStartupStorageSelectionRunning) return;
                isStartupStorageSelectionRunning = true;

                // Сначала строим лёгкую оболочку и применяем оформление, чтобы
                // системный выбор папки не появлялся поверх пустого окна.
                BuildHomeCalendar();
                ApplyStoredTheme();
                InitializeHomeSettings();
                ApplyStoredAccentColor();
                RestoreWebDavSettingsToControls();

                bool storageReady = false;
                string storageInitError = null;
                try
                {
                    storageReady = await EnsureStorageRootForStartupAsync();
                }
                catch (Exception ex)
                {
                    storageInitError = ex.Message;
                }
                if (!String.IsNullOrEmpty(storageInitError))
                    await ShowMessageAsync("Не удалось подготовить хранилище: " + storageInitError);

                if (!storageReady || storageRootFolder == null)
                {
                    isStartupStorageSelectionRunning = false;
                    return;
                }

                initialized = true;
                isStartupStorageSelectionRunning = false;
                ApplyStartupHomePageSelection();
                ApplyPendingSearchQueryBeforeInitialSync();

                // Сначала показываем сохранённый снимок центральной плитки из LocalSettings.
                // Это не требует обращения к папке дневника и не ждёт сканирования диска.
                RestoreHomePreviewSnapshot();

                await Task.Yield();

                // Загружаем только кэш дневника, который нужен первому экрану.
                // Папки и файлы проектов не трогаем до фоновой синхронизации.
                await RestoreDiaryFolderForImmediateHomeAsync();

                // Не загружаем тяжёлую общую статистику проектов перед первым кадром.
                // Главный экран уже может показать текущую дату и текст из индекса дневника.
                RebuildDiaryWordCounts();
                await ResetTodayTileToCurrentDateAsync();
                if (IsHomePageSelected("Notes")) await RefreshProjectNotesPageAsync();

                StartInitialBackgroundSync();
                if (ReadBooleanSetting("WebDavAutoBackup", false)) { var autoBackup = CreateWebDavBackupAsync(); }
                return;
            }

            ApplyStoredTheme();
            InitializeHomeSettings();
            ApplyStoredAccentColor();
            if (ReadBooleanSetting("WebDavAutoBackup", false)) { var autoBackup = CreateWebDavBackupAsync(); }

            // Сначала показываем сохранённые индексы, затем запускаем лёгкую инкрементальную
            // сверку всех частей хранилища: изменённые файлы перечитываются, неизменённые — нет.
            if (HomePagesHost != null && IsHomePageSelected("Projects"))
            {
                if (currentProjectFolder != null)
                    await ShowProjectChaptersAsync(currentProjectFolder);
                else
                    await RefreshProjectsFromCacheAsync(null);
            }
            else if (HomePagesHost != null && IsHomePageSelected("Diary"))
            {
                await RefreshHomeFromCacheAsync();
            }
            else if (HomePagesHost != null && IsHomePageSelected("Notes"))
            {
                await RefreshProjectNotesPageAsync();
            }
            else if (HomePagesHost != null && IsHomePageSelected("Graph"))
            {
                await RefreshNotesGraphAsync();
            }

            StartReturnHomeIncrementalSync();
        }

        private async Task ResetTodayTileToCurrentDateAsync()
        {
            // Сбрасываем выбранный пользователем прошлый день при входе на дневник.
            displayedDiaryDate = DateTime.Today;
            await UpdateTodayPreviewAsync();
            var anniversaryRefresh = UpdateAnniversariesAsync();
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                BuildHomeCalendar();
                BuildYearlyDiaryStats();
            });
        }

        private async Task RefreshHomeFromCacheAsync()
        {
            RebuildDiaryWordCounts();
            await UpdateTodayPreviewAsync();
            var anniversaryRefresh = UpdateAnniversariesAsync();
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                BuildHomeCalendar();
                BuildYearlyDiaryStats();
            });
        }

        private bool IsLightHomeTheme()
        {
            string theme = ReadStringSetting("Theme", "Standard");
            return theme == "Light" || theme == "Sepia" || theme == "SolarizedLight";
        }

        private Color GetLightTileBackgroundColor()
        {
            string theme = ReadStringSetting("Theme", "Standard");
            if (theme == "Sepia") return Color.FromArgb(255, 249, 242, 222);
            if (theme == "SolarizedLight") return Color.FromArgb(255, 255, 252, 242);
            return Color.FromArgb(255, 241, 241, 241);
        }

        private bool IsLightNeutralText(Brush brush)
        {
            SolidColorBrush solid = brush as SolidColorBrush;
            if (solid == null || solid.Color.A == 0) return false;
            Color c = solid.Color;
            if (c.R == appliedAccentColor.R && c.G == appliedAccentColor.G &&
                c.B == appliedAccentColor.B)
                return false;
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            int min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max >= 120 && (max - min) <= 28;
        }

        private bool IsLightNeutralBorder(Brush brush)
        {
            SolidColorBrush solid = brush as SolidColorBrush;
            if (solid == null || solid.Color.A == 0) return false;
            Color c = solid.Color;
            if (c.R == appliedAccentColor.R && c.G == appliedAccentColor.G &&
                c.B == appliedAccentColor.B) return false;
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            int min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max >= 120 && (max - min) <= 32;
        }

        private Color GetLightAnniversaryCardBackgroundColor()
        {
            Color baseColor = GetLightTileBackgroundColor();
            return Color.FromArgb(255,
                (byte)Math.Max(0, baseColor.R - 9),
                (byte)Math.Max(0, baseColor.G - 9),
                (byte)Math.Max(0, baseColor.B - 9));
        }

        private bool IsDarkTileSurface(Brush brush)
        {
            SolidColorBrush solid = brush as SolidColorBrush;
            if (solid == null || solid.Color.A < 220) return false;

            Color c = solid.Color;
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            int min = Math.Min(c.R, Math.Min(c.G, c.B));

            // Only neutral dark surfaces are converted. Accent-colored cards,
            // chart series and other intentionally colored elements stay intact.
            if (max - min > 34) return false;
            if (Math.Abs(c.R - appliedAccentColor.R) < 3 &&
                Math.Abs(c.G - appliedAccentColor.G) < 3 &&
                Math.Abs(c.B - appliedAccentColor.B) < 3) return false;
            return max < 145;
        }

        private Color GetLightAccentTileBackgroundColor()
        {
            // Blend the accent into the active light surface so the Today tile
            // fits Light, Sepia and Solarized Light rather than looking like a
            // separate white card in the warmer palettes.
            Color baseColor = GetLightTileBackgroundColor();
            return Color.FromArgb(255,
                (byte)(appliedAccentColor.R * 0.24 + baseColor.R * 0.76),
                (byte)(appliedAccentColor.G * 0.24 + baseColor.G * 0.76),
                (byte)(appliedAccentColor.B * 0.24 + baseColor.B * 0.76));
        }

        private Color GetLightThemeBorderColor()
        {
            string theme = ReadStringSetting("Theme", "Standard");
            if (theme == "Sepia") return Color.FromArgb(255, 205, 190, 151);
            if (theme == "SolarizedLight") return Color.FromArgb(255, 190, 183, 160);
            return Color.FromArgb(255, 205, 205, 205);
        }

        private Color GetLightThemeControlBackgroundColor()
        {
            string theme = ReadStringSetting("Theme", "Standard");
            if (theme == "Sepia") return Color.FromArgb(255, 255, 249, 232);
            if (theme == "SolarizedLight") return Color.FromArgb(255, 255, 252, 242);
            return Color.FromArgb(255, 255, 255, 255);
        }

        private void ApplyLightThemeTileStyle()
        {
            bool lightTheme = IsLightHomeTheme();
            Brush tileBackground = new SolidColorBrush(GetLightTileBackgroundColor());
            Brush controlBackground = new SolidColorBrush(GetLightThemeControlBackgroundColor());
            Brush blackText = new SolidColorBrush(
                ReadStringSetting("Theme", "Standard") == "Sepia"
                    ? Color.FromArgb(255, 35, 29, 18)
                    : ReadStringSetting("Theme", "Standard") == "SolarizedLight"
                        ? Color.FromArgb(255, 54, 76, 82)
                        : Color.FromArgb(255, 25, 25, 25));
            Brush borderBrush = new SolidColorBrush(GetLightThemeBorderColor());
            HashSet<FrameworkElement> visited = new HashSet<FrameworkElement>();

            // Apply the palette to the complete HomePage visual tree: diary,
            // Today tile, calendar, projects, notes, statistics, graph and settings.
            // TextBlocks themselves remain transparent; only real container/control
            // surfaces are recolored.
            DependencyObject root = this.Content as DependencyObject;
            if (root != null)
                ApplyLightThemeToTile(root, lightTheme, tileBackground, controlBackground,
                    blackText, borderBrush, visited);

            if (TodayTile != null)
            {
                Brush originalTodayBackground;
                if (!lightTileBorderBackgrounds.TryGetValue(TodayTile, out originalTodayBackground))
                {
                    originalTodayBackground = TodayTile.Background;
                    lightTileBorderBackgrounds[TodayTile] = originalTodayBackground;
                }
                TodayTile.Background = lightTheme
                    ? new SolidColorBrush(GetLightAccentTileBackgroundColor())
                    : originalTodayBackground;
            }

            // Anniversary cards are generated dynamically. Their lighter surface
            // gives each entry a quiet separation without placing a background
            // directly behind individual text runs.
            if (AnniversaryPanel != null)
            {
                for (int i = 0; i < AnniversaryPanel.Children.Count; i++)
                {
                    Border anniversaryCard = AnniversaryPanel.Children[i] as Border;
                    if (anniversaryCard != null)
                    {
                        anniversaryCard.Background = new SolidColorBrush(
                            lightTheme
                                ? GetLightAnniversaryCardBackgroundColor()
                                : Color.FromArgb(255, 43, 47, 55));
                    }
                }
            }

            foreach (TextBlock item in lightTileTextForegrounds.Keys.ToList())
                if (!visited.Contains(item)) lightTileTextForegrounds.Remove(item);
            foreach (Control item in lightTileControlForegrounds.Keys.ToList())
                if (!visited.Contains(item)) lightTileControlForegrounds.Remove(item);
            foreach (Border item in lightTileBorderBackgrounds.Keys.ToList())
                if (!visited.Contains(item)) lightTileBorderBackgrounds.Remove(item);
            foreach (Control item in lightTileControlBackgrounds.Keys.ToList())
                if (!visited.Contains(item)) lightTileControlBackgrounds.Remove(item);
            foreach (Panel item in lightTilePanelBackgrounds.Keys.ToList())
                if (!visited.Contains(item)) lightTilePanelBackgrounds.Remove(item);
            foreach (Border item in lightTileBorderBrushes.Keys.ToList())
                if (!visited.Contains(item)) lightTileBorderBrushes.Remove(item);
            foreach (Control item in lightTileControlBorderBrushes.Keys.ToList())
                if (!visited.Contains(item)) lightTileControlBorderBrushes.Remove(item);
        }

        private void ApplyHomeThemeToMenuFlyout(MenuFlyout menu)
        {
            if (menu == null) return;

            // Context menus use a fixed light palette in every application theme.
            // This prevents white text from appearing on the light MenuFlyout
            // surface when the rest of Yumant uses a dark theme.
            SolidColorBrush foreground = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));

            foreach (object entry in menu.Items)
            {
                MenuFlyoutItem item = entry as MenuFlyoutItem;
                if (item != null)
                {
                    item.RequestedTheme = ElementTheme.Light;
                    item.Foreground = foreground;
                }

                ToggleMenuFlyoutItem toggleItem = entry as ToggleMenuFlyoutItem;
                if (toggleItem != null)
                {
                    toggleItem.RequestedTheme = ElementTheme.Light;
                    toggleItem.Foreground = foreground;
                }
            }
        }

        // Popups live outside the Page visual tree, so they receive the same
        // light palette explicitly before being opened. Semi-transparent dimming
        // overlays are preserved by IsDarkTileSurface.
        private void ApplyHomeThemeToPopup(DependencyObject popupRoot)
        {
            if (popupRoot == null || !IsLightHomeTheme()) return;
            Brush tileBackground = new SolidColorBrush(GetLightTileBackgroundColor());
            Brush controlBackground = new SolidColorBrush(GetLightThemeControlBackgroundColor());
            Brush darkText = new SolidColorBrush(GetHomeThemeForeground());
            Brush borderBrush = new SolidColorBrush(GetLightThemeBorderColor());
            HashSet<FrameworkElement> visited = new HashSet<FrameworkElement>();
            ApplyLightThemeToTile(popupRoot, true, tileBackground, controlBackground,
                darkText, borderBrush, visited);
        }

        private void ApplyLightThemeToTile(
            DependencyObject element,
            bool lightTheme,
            Brush tileBackground,
            Brush controlBackground,
            Brush darkText,
            Brush lightBorderBrush,
            HashSet<FrameworkElement> visited)
        {
            if (element == null) return;

            FrameworkElement frameworkElement = element as FrameworkElement;
            if (frameworkElement != null)
                visited.Add(frameworkElement);

            Border border = element as Border;
            if (border != null)
            {
                Brush originalBackground;
                if (!lightTileBorderBackgrounds.TryGetValue(border, out originalBackground))
                {
                    originalBackground = border.Background;
                    lightTileBorderBackgrounds[border] = originalBackground;
                }
                border.Background = lightTheme && IsDarkTileSurface(originalBackground)
                    ? tileBackground : originalBackground;

                Brush originalBorderBrush;
                if (!lightTileBorderBrushes.TryGetValue(border, out originalBorderBrush))
                {
                    originalBorderBrush = border.BorderBrush;
                    lightTileBorderBrushes[border] = originalBorderBrush;
                }
                border.BorderBrush = lightTheme &&
                    (IsDarkTileSurface(originalBorderBrush) || IsLightNeutralBorder(originalBorderBrush))
                    ? lightBorderBrush : originalBorderBrush;
            }

            Panel panel = element as Panel;
            if (panel != null)
            {
                Brush originalBackground;
                if (!lightTilePanelBackgrounds.TryGetValue(panel, out originalBackground))
                {
                    originalBackground = panel.Background;
                    lightTilePanelBackgrounds[panel] = originalBackground;
                }
                panel.Background = lightTheme && IsDarkTileSurface(originalBackground)
                    ? tileBackground : originalBackground;
            }

            Control control = element as Control;
            if (control != null)
            {
                Brush originalForeground;
                if (!lightTileControlForegrounds.TryGetValue(control, out originalForeground))
                {
                    originalForeground = control.Foreground;
                    lightTileControlForegrounds[control] = originalForeground;
                }
                // ButtonBase also receives an explicit theme foreground because
                // some Windows 8.1 AppBarButton templates do not expose their
                // inherited foreground through Control.Foreground.
                bool isButton = control is ButtonBase;
                bool isInput = control is TextBox || control is PasswordBox || control is ComboBox;
                control.Foreground = lightTheme && (isButton || (isInput && originalForeground == null) || IsLightNeutralText(originalForeground))
                    ? darkText : originalForeground;

                Brush originalBackground;
                if (!lightTileControlBackgrounds.TryGetValue(control, out originalBackground))
                {
                    originalBackground = control.Background;
                    lightTileControlBackgrounds[control] = originalBackground;
                }
                control.Background = lightTheme && (IsDarkTileSurface(originalBackground) || (isInput && originalBackground == null))
                    ? controlBackground : originalBackground;

                Brush originalBorderBrush;
                if (!lightTileControlBorderBrushes.TryGetValue(control, out originalBorderBrush))
                {
                    originalBorderBrush = control.BorderBrush;
                    lightTileControlBorderBrushes[control] = originalBorderBrush;
                }
                control.BorderBrush = lightTheme && (IsDarkTileSurface(originalBorderBrush) ||
                    IsLightNeutralBorder(originalBorderBrush) || (isInput && originalBorderBrush == null))
                    ? lightBorderBrush : originalBorderBrush;
            }

            TextBlock textBlock = element as TextBlock;
            if (textBlock != null)
            {
                Brush originalForeground;
                if (!lightTileTextForegrounds.TryGetValue(textBlock, out originalForeground))
                {
                    originalForeground = textBlock.Foreground;
                    lightTileTextForegrounds[textBlock] = originalForeground;
                }
                textBlock.Foreground = lightTheme && IsLightNeutralText(originalForeground)
                    ? darkText : originalForeground;
            }

            int childCount = Windows.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(element);
            for (int i = 0; i < childCount; i++)
            {
                ApplyLightThemeToTile(
                    Windows.UI.Xaml.Media.VisualTreeHelper.GetChild(element, i),
                    lightTheme, tileBackground, controlBackground, darkText, lightBorderBrush, visited);
            }
        }

        private void ApplyStoredTheme()
        {
            bool lightTheme = IsLightHomeTheme();
            string theme = ReadStringSetting("Theme", "Standard");
            Color background = lightTheme
                ? (theme == "Sepia" ? Color.FromArgb(255, 242, 228, 185)
                    : theme == "SolarizedLight" ? Color.FromArgb(255, 253, 246, 227)
                    : Color.FromArgb(255, 245, 245, 245))
                : (theme == "Black" ? Colors.Black : Color.FromArgb(255, 29, 29, 29));
            Color foreground = lightTheme
                ? (theme == "Sepia" ? Color.FromArgb(255, 35, 29, 18)
                    : theme == "SolarizedLight" ? Color.FromArgb(255, 54, 76, 82)
                    : Color.FromArgb(255, 25, 25, 25))
                : Color.FromArgb(255, 236, 236, 236);
            Color controlBackground = lightTheme ? GetLightThemeControlBackgroundColor() : Color.FromArgb(255, 41, 41, 41);
            Color border = lightTheme ? GetLightThemeBorderColor() : Color.FromArgb(255, 104, 104, 104);
            Color subtle = lightTheme ? Color.FromArgb(255, 105, 105, 105) : Color.FromArgb(255, 170, 170, 170);

            this.RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark;
            if (ProjectsPageItem != null)
                ProjectsPageItem.RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark;
            if (NotesPageItem != null)
                NotesPageItem.RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark;
            if (HomeSettingsHost != null)
                HomeSettingsHost.RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark;
            SolidColorBrush accentBrush = GetAccentBrush();
            accentBrush.Color = lightTheme
                ? Color.FromArgb(255,
                    (byte)(appliedAccentColor.R * 0.72),
                    (byte)(appliedAccentColor.G * 0.72),
                    (byte)(appliedAccentColor.B * 0.72))
                : appliedAccentColor;
            ApplyStatisticsAccentColor(accentBrush.Color);
            App.ApplyUiPalette(lightTheme, foreground, controlBackground, border, subtle, appliedAccentColor);

            // Reapply all controls and container surfaces, then set the two main
            // page backgrounds to the exact selected theme color. Text has no
            // background of its own anywhere in this pass.
            ApplyLightThemeTileStyle();
            UpdateGraphLabelTheme();

            SolidColorBrush backgroundBrush = new SolidColorBrush(background);
            this.Background = backgroundBrush;

            Grid root = this.Content as Grid;
            if (root != null)
                root.Background = backgroundBrush;
            if (HomePagesHost != null)
                HomePagesHost.Background = backgroundBrush;
            if (PageSelectorOverlay != null)
                PageSelectorOverlay.Background = backgroundBrush;
            UpdatePageSelectorColors();

            AppBar bottomBar = this.BottomAppBar as AppBar;
            if (bottomBar != null)
            {
                bottomBar.Background = backgroundBrush;
                bottomBar.Foreground = new SolidColorBrush(foreground);
            }
        }

        private void InitializeHomeSettings()
        {
            isLoadingHomeSettings = true;

            if (HomeLanguageComboBox != null)
                HomeLanguageComboBox.SelectedIndex = YumantLocalization.IsEnglish ? 1 : 0;

            HomeFontFamilyComboBox.Items.Clear();
            foreach (string fontName in homeAvailableFonts)
                HomeFontFamilyComboBox.Items.Add(fontName);

            string startPage = ReadStringSetting("HomeStartPage", "Diary");
            if (!IsHomePageAvailable(startPage)) startPage = "Diary";
            foreach (ComboBoxItem option in HomeStartPageComboBox.Items)
            {
                if (option.Tag != null && option.Tag.ToString() == startPage)
                {
                    HomeStartPageComboBox.SelectedItem = option;
                    break;
                }
            }
            PopulateHomeSectionOrderPanel();
            ShowProjectsPageToggle.IsOn = ReadBooleanSetting("ShowProjectsPage", true);
            ShowNotesPageToggle.IsOn = ReadBooleanSetting("ShowNotesPage", true);
            ApplyHomePageVisibility();

            string selectedFont = ReadStringSetting("SelectedFont", EmbeddedFontName);
            if (!homeAvailableFonts.Contains(selectedFont)) selectedFont = EmbeddedFontName;
            HomeFontFamilyComboBox.SelectedItem = selectedFont;

            double fontSize = ReadDoubleSetting("FontSize", 16);
            fontSize = Math.Max(HomeFontSizeSlider.Minimum, Math.Min(HomeFontSizeSlider.Maximum, fontSize));
            HomeFontSizeSlider.Value = fontSize;
            HomeFontSizeValueText.Text = ((int)fontSize).ToString();

            double editorWidth = ReadDoubleSetting("EditorWidth", 760);
            editorWidth = Math.Max(HomeEditorWidthSlider.Minimum, Math.Min(HomeEditorWidthSlider.Maximum, editorWidth));
            HomeEditorWidthSlider.Value = editorWidth;
            HomeEditorWidthValueText.Text = ((int)editorWidth).ToString() + " px";

            string theme = ReadStringSetting("Theme", "Standard");
            if (theme != "Standard" && theme != "Black" && theme != "Light" && theme != "Sepia" && theme != "SolarizedLight" && theme != "SolarizedBlack" && theme != "SolarizedRed" && theme != "SolarizedGray")
                theme = "Standard";
            HomeThemeComboBox.SelectedIndex = theme == "Standard" ? 0 : theme == "Black" ? 1 : theme == "Light" ? 2 : theme == "Sepia" ? 3 : theme == "SolarizedLight" ? 4 : theme == "SolarizedBlack" ? 5 : theme == "SolarizedRed" ? 6 : 7;

            string accentHex = NormalizeAccentHex(ReadStringSetting("AccentColor", "#BE6923"));
            SelectAccentComboItem(HomeAccentColorComboBox, accentHex);
            ComboBoxItem selectedAccentItem = HomeAccentColorComboBox.SelectedItem as ComboBoxItem;
            if (selectedAccentItem != null && selectedAccentItem.Tag != null)
            {
                string paletteAccent = NormalizeAccentHex(selectedAccentItem.Tag.ToString());
                if (!String.Equals(paletteAccent, accentHex, StringComparison.OrdinalIgnoreCase))
                    SaveSetting("AccentColor", paletteAccent);
            }

            HideHomeDiaryPreviewToggle.IsOn = ReadBooleanSetting("HideHomeDiaryPreview", false);
            HideCalendarTileToggle.IsOn = ReadBooleanSetting("HideCalendarTile", false);
            HideTodayTileToggle.IsOn = ReadBooleanSetting("HideTodayTile", false);
            HideAnniversaryTileToggle.IsOn = ReadBooleanSetting("HideAnniversaryTile", false);
            ApplyHomePrivacySettings();
            HomeMarkdownFormattingToggle.IsOn = ReadBooleanSetting("MarkdownFormattingEnabled", true);
            HomeSentenceFocusToggle.IsOn = ReadBooleanSetting("SentenceFocusEnabled", false);
            if (HomeDailyGoalTextBox != null)
                HomeDailyGoalTextBox.Text = ReadDailyGoal().ToString();

            object folderToken = ReadSetting(DiaryFolderTokenKey);
            HomeDiaryFolderText.Text = folderToken == null ? YumantLocalization.T("Не выбрана") : YumantLocalization.T("Папка подключена");

            isLoadingHomeSettings = false;
        }

        private string ReadStringSetting(string key, string defaultValue)
        {
            object value = ReadSetting(key);
            return value == null ? defaultValue : value.ToString();
        }

        private double ReadDoubleSetting(string key, double defaultValue)
        {
            object value = ReadSetting(key);
            if (value == null) return defaultValue;
            try { return Convert.ToDouble(value); }
            catch { return defaultValue; }
        }

        private bool ReadBooleanSetting(string key, bool defaultValue)
        {
            object value = ReadSetting(key);
            if (value == null) return defaultValue;
            try { return Convert.ToBoolean(value); }
            catch { return defaultValue; }
        }

        private void HomeFontFamilyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoadingHomeSettings || HomeFontFamilyComboBox.SelectedItem == null) return;
            SaveSetting("SelectedFont", HomeFontFamilyComboBox.SelectedItem.ToString());
        }

        private void HomeFontSizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (HomeFontSizeValueText == null) return;
            HomeFontSizeValueText.Text = ((int)e.NewValue).ToString();
            if (!isLoadingHomeSettings) SaveSetting("FontSize", e.NewValue);
        }

        private void HomeEditorWidthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (HomeEditorWidthValueText == null) return;
            HomeEditorWidthValueText.Text = ((int)e.NewValue).ToString() + " px";
            if (!isLoadingHomeSettings) SaveSetting("EditorWidth", e.NewValue);
        }

        private void HomePrivacyToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (isLoadingHomeSettings) return;
            SaveSetting("HideHomeDiaryPreview", HideHomeDiaryPreviewToggle.IsOn);
            SaveSetting("HideCalendarTile", HideCalendarTileToggle.IsOn);
            SaveSetting("HideTodayTile", HideTodayTileToggle.IsOn);
            SaveSetting("HideAnniversaryTile", HideAnniversaryTileToggle.IsOn);
            ApplyHomePrivacySettings();
            BuildHomeCalendar();
        }

        private void ApplyHomePrivacySettings()
        {
            if (TodayPreviewText != null) TodayPreviewText.Visibility = ReadBooleanSetting("HideHomeDiaryPreview", false) ? Visibility.Collapsed : Visibility.Visible;
            if (HomeDashboardGrid != null && HomeDashboardGrid.ActualWidth > 0)
                HomeDashboardGrid_SizeChanged(HomeDashboardGrid, null);
        }

        private void HomeLanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoadingHomeSettings || HomeLanguageComboBox == null) return;
            ComboBoxItem item = HomeLanguageComboBox.SelectedItem as ComboBoxItem;
            if (item == null || item.Tag == null) return;
            string language = item.Tag.ToString();
            if (!YumantLocalization.SetLanguage(language)) return;

            TranslateHomeVisualTree();
            if (TodayDateText != null)
                TodayDateText.Text = displayedDiaryDate.ToString("d MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
            BuildHomeCalendar();
            var refreshPreview = UpdateTodayPreviewAsync();
            var refreshAnniversaries = UpdateAnniversariesAsync();
            BuildYearlyDiaryStats();
            if (IsHomePageSelected("Summary"))
            {
                InvalidateYearlySummaryCache();
                var refreshSummary = RefreshYearlySummaryAsync();
            }
            else if (IsHomePageSelected("Statistics"))
            {
                var refreshStatistics = RefreshStatisticsAsync();
            }
            else if (IsHomePageSelected("Graph"))
            {
                var refreshGraph = RefreshNotesGraphAsync();
            }
        }

        private void TranslateHomeVisualTree()
        {
            YumantLocalization.TranslateVisualTree(this);
            if (HomeSettingsHost != null)
                YumantLocalization.TranslateVisualTree(HomeSettingsHost);
        }

        private void HomeThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoadingHomeSettings || HomeThemeComboBox.SelectedItem == null) return;
            ComboBoxItem item = HomeThemeComboBox.SelectedItem as ComboBoxItem;
            if (item == null) return;
            string theme = item.Tag == null ? "Standard" : item.Tag.ToString();
            if (theme != "Standard" && theme != "Black" && theme != "Light" && theme != "Sepia" &&
                theme != "SolarizedLight" && theme != "SolarizedBlack" && theme != "SolarizedRed" && theme != "SolarizedGray")
                theme = "Standard";
            SaveSetting("Theme", theme);
            ApplyStoredTheme();
        }

        private void HomeAccentColorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoadingHomeSettings || HomeAccentColorComboBox == null || HomeAccentColorComboBox.SelectedItem == null) return;

            ComboBoxItem item = HomeAccentColorComboBox.SelectedItem as ComboBoxItem;
            if (item == null || item.Tag == null) return;

            string hex = NormalizeAccentHex(item.Tag.ToString());
            SaveSetting("AccentColor", hex);
            ApplyStoredAccentColor();
        }

        private string NormalizeAccentHex(string value)
        {
            if (String.IsNullOrEmpty(value)) return "#BE6923";
            value = value.Trim();
            if (String.Equals(value, "SYSTEM", StringComparison.OrdinalIgnoreCase)) return "SYSTEM";
            if (!value.StartsWith("#")) value = "#" + value;
            if (value.Length != 7) return "#BE6923";
            try
            {
                Convert.ToByte(value.Substring(1, 2), 16);
                Convert.ToByte(value.Substring(3, 2), 16);
                Convert.ToByte(value.Substring(5, 2), 16);
                return value.ToUpperInvariant();
            }
            catch { return "#BE6923"; }
        }

        private Color ParseAccentColor(string hex)
        {
            hex = NormalizeAccentHex(hex);
            if (hex == "SYSTEM")
            {
                return App.GetSystemAccentColor();
            }
            byte red = Convert.ToByte(hex.Substring(1, 2), 16);
            byte green = Convert.ToByte(hex.Substring(3, 2), 16);
            byte blue = Convert.ToByte(hex.Substring(5, 2), 16);
            return Color.FromArgb(255, red, green, blue);
        }

        private Color GetAccentColor()
        {
            return ParseAccentColor(ReadStringSetting("AccentColor", "#BE6923"));
        }

        private Color GetHomeAccentTextColor()
        {
            Color accent = GetAccentColor();
            if (!IsLightHomeTheme()) return accent;
            return Color.FromArgb(255,
                (byte)(accent.R * 0.72),
                (byte)(accent.G * 0.72),
                (byte)(accent.B * 0.72));
        }

        private SolidColorBrush GetAccentBrush()
        {
            SolidColorBrush brush = this.Resources["YumantAccentBrush"] as SolidColorBrush;
            if (brush == null)
            {
                brush = new SolidColorBrush(GetAccentColor());
                this.Resources["YumantAccentBrush"] = brush;
            }
            return brush;
        }

        private void SelectAccentComboItem(ComboBox comboBox, string hex)
        {
            if (comboBox == null) return;

            ComboBoxItem defaultItem = null;
            foreach (object value in comboBox.Items)
            {
                ComboBoxItem item = value as ComboBoxItem;
                if (item == null || item.Tag == null) continue;

                string itemColor = NormalizeAccentHex(item.Tag.ToString());
                if (String.Equals(itemColor, hex, StringComparison.OrdinalIgnoreCase))
                {
                    comboBox.SelectedItem = item;
                    return;
                }
                if (String.Equals(itemColor, "#BE6923", StringComparison.OrdinalIgnoreCase))
                    defaultItem = item;
            }

            // Legacy manually entered colors are no longer offered as a choice.
            // Select the Yumant palette default instead of injecting a custom row.
            if (defaultItem != null)
                comboBox.SelectedItem = defaultItem;
            else if (comboBox.Items.Count > 0)
                comboBox.SelectedIndex = 0;
        }

        private void ApplyStoredAccentColor()
        {
            Color accent = GetAccentColor();
            SolidColorBrush accentBrush = GetAccentBrush();
            bool lightTheme = IsLightHomeTheme();
            Color accentForText = lightTheme
                ? Color.FromArgb(255,
                    (byte)(accent.R * 0.72),
                    (byte)(accent.G * 0.72),
                    (byte)(accent.B * 0.72))
                : accent;

            // Accent text/icons become a readable darker shade in light themes.
            // The central tile receives a separate pale tint in ApplyLightThemeTileStyle.
            accentBrush.Color = accentForText;

            if (TodayTile != null) TodayTile.Background = accentBrush;

            Button saveDailyGoalButton = FindName("SaveDailyGoalButton") as Button;
            if (saveDailyGoalButton != null) saveDailyGoalButton.Foreground = accentBrush;

            if (ProjectsGoalDayTitle != null) ProjectsGoalDayTitle.Foreground = accentBrush;
            if (ProjectsGoalWeekTitle != null) ProjectsGoalWeekTitle.Foreground = accentBrush;
            if (ProjectsGoalMonthTitle != null) ProjectsGoalMonthTitle.Foreground = accentBrush;
            if (ProjectsGoalYearTitle != null) ProjectsGoalYearTitle.Foreground = accentBrush;
            ApplyStatisticsAccentColor(accentForText);
            if (LoadingProgressBar != null) LoadingProgressBar.Foreground = accentBrush;

            // Graph.cs uses this value when it creates diary nodes.
            appliedAccentColor = accent;
            Color foreground = lightTheme
                ? (ReadStringSetting("Theme", "Standard") == "Sepia" ? Color.FromArgb(255, 35, 29, 18)
                    : ReadStringSetting("Theme", "Standard") == "SolarizedLight" ? Color.FromArgb(255, 54, 76, 82)
                    : Color.FromArgb(255, 25, 25, 25))
                : Color.FromArgb(255, 236, 236, 236);
            Color controlBackground = lightTheme ? GetLightThemeControlBackgroundColor() : Color.FromArgb(255, 41, 41, 41);
            Color border = lightTheme ? GetLightThemeBorderColor() : Color.FromArgb(255, 104, 104, 104);
            Color subtle = lightTheme ? Color.FromArgb(255, 105, 105, 105) : Color.FromArgb(255, 170, 170, 170);
            App.ApplyUiPalette(lightTheme, foreground, controlBackground, border, subtle, appliedAccentColor);
            ApplyLightThemeTileStyle();
            UpdateGraphLabelTheme();
            UpdatePageSelectorColors();
        }

        private void HomeMarkdownFormattingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (isLoadingHomeSettings || HomeMarkdownFormattingToggle == null) return;
            SaveSetting("MarkdownFormattingEnabled", HomeMarkdownFormattingToggle.IsOn);
        }

        private void HomeSentenceFocusToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (isLoadingHomeSettings || HomeSentenceFocusToggle == null) return;
            SaveSetting("SentenceFocusEnabled", HomeSentenceFocusToggle.IsOn);
        }



        private int ReadDailyGoal()
        {
            object value = ReadSetting("Yumant_DailyWordGoal");
            int goal;
            if (value != null && Int32.TryParse(value.ToString(), out goal) && goal > 0 && goal <= 1000000)
                return goal;
            return 1000;
        }

        private async void SaveDailyGoal_Click(object sender, RoutedEventArgs e)
        {
            int goal;
            if (HomeDailyGoalTextBox == null ||
                !Int32.TryParse(HomeDailyGoalTextBox.Text.Trim(), out goal) ||
                goal < 1 || goal > 1000000)
            {
                await ShowMessageAsync("Укажи цель от 1 до 1 000 000 слов в день.");
                return;
            }

            SaveSetting("Yumant_DailyWordGoal", goal);
            int daysInYear = DateTime.IsLeapYear(DateTime.Today.Year) ? 366 : 365;
            SaveSetting("Yumant_ProjectYearGoal_" + DateTime.Today.Year.ToString(), goal * daysInYear);
            await RefreshStatisticsAsync();
            BuildYearlyDiaryStats();
        }

        private async void HomeChooseDiaryFolderButton_Click(object sender, RoutedEventArgs e)
        {
            FolderPicker picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add("*");

            StorageFolder selectedFolder = await picker.PickSingleFolderAsync();
            if (selectedFolder == null) return;

            string errorMessage = null;

            try
            {
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(
                    DiaryFolderToken, selectedFolder);

                SaveSetting(DiaryFolderTokenKey, DiaryFolderToken);

                diaryFolder = selectedFolder;
                HomeDiaryFolderText.Text = selectedFolder.Name;

                diaryFiles.Clear();
                allDiaryFiles.Clear();
                diaryScanFolders.Clear();
                diaryFolderIndexLoaded = false;
                forceFullDiaryScan = true;

                await YumantCache.InvalidateDiaryCachesAsync();

                // Сканирование идёт в фоновом потоке, интерфейс не блокируется.
                await RunDiaryScanPassAsync(true, 0, false);
                forceFullDiaryScan = false;

                // Процент скрывается сам через секунду после достижения 100%.
                RebuildDiaryWordCounts();
                await RefreshHomeAsync();
            }
            catch (Exception ex)
            {
                errorMessage =
                    "Не удалось подключить папку дневника:\n" + ex.Message;
            }

            if (errorMessage != null)
            {
                Windows.UI.Popups.MessageDialog dialog =
                    new Windows.UI.Popups.MessageDialog(YumantLocalization.T(errorMessage));

                await dialog.ShowAsync();
            }
        }




        private void ResetProjectScanState()
        {
            projectScanGeneration++;
            projectsRenderVersion++;
            projectNotesRenderVersion++;
            projectFolderCache.Clear();
            projectFilesByFolder.Clear();
            projectRootFilesCache.Clear();
            projectKnownFolders.Clear();
            projectFolderModifiedTicks.Clear();
            projectFolderTreeLoaded = false;
            projectFolderIndexHadMissing = true;
            projectFolderCacheLoaded = false;
            projectRootFilesCacheLoaded = false;
            currentProjectFolder = null;
            currentProjectBrowseFolder = null;
            projectBrowseFolderStack.Clear();
        }

        private void ResetStorageScanState()
        {
            storageScanGeneration++;
            diaryFiles.Clear();
            diaryWordCounts.Clear();
            allDiaryFiles.Clear();
            diaryScanFolders.Clear();
            diaryFolderModifiedTicks.Clear();
            diaryFolderIndexLoaded = false;
            forceFullDiaryScan = true;
            quickHomeOnlyIndex = false;

            ResetProjectScanState();

            notesKnownFolders.Clear();
            notesFolderModifiedTicks.Clear();
            notesFolderTreeLoaded = false;
            notesFolderTreeRootPath = null;

            currentProjectNotesFolder = projectNotesRootFolder;
            projectNotesFolderStack.Clear();
            if (projectNotesRootFolder != null)
                projectNotesFolderStack.Push(projectNotesRootFolder);
        }

        private bool IsCurrentProjectScan(int generation, StorageFolder root)
        {
            return generation == projectScanGeneration && root != null && projectsFolder != null &&
                String.Equals(root.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsCurrentStorageScan(int generation, StorageFolder root)
        {
            return generation == storageScanGeneration && root != null && projectNotesRootFolder != null &&
                String.Equals(root.Path, projectNotesRootFolder.Path, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsCurrentDiskSync(int storageGeneration, int projectGeneration)
        {
            return storageGeneration == storageScanGeneration && projectGeneration == projectScanGeneration;
        }

        private async Task SyncDiskInBackgroundAsync(bool forceProjectScan = false, bool forceAllStorageScan = false)
        {
            int syncStorageGeneration = storageScanGeneration;
            int syncProjectGeneration = projectScanGeneration;
            bool projectCacheChanged = false;

            // A changed storage root invalidates every path-based index. Rebuild
            // each library from disk instead of mixing entries from old folders.
            if (forceAllStorageScan)
            {
                ResetStorageScanState();
                syncStorageGeneration = storageScanGeneration;
                syncProjectGeneration = projectScanGeneration;
                await YumantCache.ResetForStorageChangeAsync();
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
                SaveSetting(ProjectScanRootSettingKey, String.Empty);
                SaveSetting(ProjectFolderIndexSettingKey, String.Empty);
                SaveSetting(HomePreviewCacheSettingKey, String.Empty);
                InvalidateYearlySummaryCache();
                ResetNotesGraphMemoryCache();
            }
            else if (forceProjectScan)
            {
                await YumantCache.LoadAsync();
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
                ResetProjectScanState();
                syncProjectGeneration = projectScanGeneration;
                if (projectsFolder != null)
                    YumantCache.RemovePathTree(projectsFolder.Path);
                await YumantCache.InvalidateProjectIndexesAsync();
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
                SaveSetting(ProjectScanRootSettingKey, String.Empty);
                SaveSetting(ProjectFolderIndexSettingKey, String.Empty);
            }

            ShowScanProgressStart();
            UpdateScanProgress(0, 0, 0, 0);

            // Общий файл кэша может быть большим. Читаем его только после показа домашней страницы.
            await YumantCache.LoadAsync();
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
            await RestoreStorageRootAsync();
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;

            // 1. Восстанавливаем папку дневника и сразу очищаем интерфейс от старых путей.
            await RestoreDiaryFolderAsync();
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;

            RebuildDiaryWordCounts();
            await UpdateTodayPreviewAsync();
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
            var anniversaryRefresh = UpdateAnniversariesAsync();
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
                BuildHomeCalendar();
                BuildYearlyDiaryStats();
            });
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;

            int diaryTotal = allDiaryFiles.Count;
            int diaryDone = 0;

            // Запускаем дневник первым, но не ждём его завершения: проекты и заметки
            // перечисляются параллельно с чтением изменённых файлов дневника.
            Task<bool> diaryScanTask = diaryFolder == null
                ? Task.FromResult(false)
                : RunDiaryScanPassAsync(true, 0, false);

            // Восстанавливаем папки проектов и заметок из единого хранилища.
            await RestoreProjectsFolderAsync();
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
            if (projectNotesRootFolder == null)
            {
                projectNotesRootFolder = await GetLegacyFolderAsync(ProjectNotesRootTokenKey);
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
            }
            StorageFolder notesScanRoot = projectNotesRootFolder != null ? projectNotesRootFolder : storageRootFolder;
            Task<bool> notesScanTask = notesScanRoot == null
                ? Task.FromResult(false)
                : ScanNotesRootForCacheAsync(notesScanRoot);

            int projectTotal = 0;
            int projectDone = 0;
            if (projectsFolder != null)
            {
                Tuple<int, bool> projectScan = await ScanProjectsIncrementallyAsync(diaryDone, diaryTotal);
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
                projectTotal = projectScan.Item1;
                projectDone = projectTotal;
                projectCacheChanged = projectScan.Item2;
            }

            if (diaryScanTask != null)
            {
                await diaryScanTask;
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
                diaryTotal = allDiaryFiles.Count;
                diaryDone = diaryTotal;
            }
            if (notesScanTask != null)
            {
                await notesScanTask;
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
            }

            if (projectCacheChanged)
                await YumantCache.SaveAsync();
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;

            // 4. Не загружаем индекс StorageFile для всего раздела проектов,
            // пока пользователь находится на дневнике. Карточки проектов будут
            // мгновенно собраны из индекса при первом переходе на эту страницу.
            if (HomePagesHost != null && IsHomePageSelected("Projects"))
            {
                if (currentProjectFolder != null)
                    await ShowProjectChaptersAsync(currentProjectFolder);
                else
                    await RefreshProjectsFromCacheAsync(projectFolderCache);
                if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
            }

            // Живую плитку обновляем только если список проектов уже восстановлен
            // или только что был просканирован впервые.
            var tileUpdate = UpdateAppTileAsync(projectFolderCache);
            BuildHomeCalendar();

            if (HomePagesHost != null && IsHomePageSelected("Statistics"))
                await RefreshStatisticsAsync();
            else if (HomePagesHost != null && IsHomePageSelected("Graph"))
                await RefreshNotesGraphAsync();
            else if (HomePagesHost != null && IsHomePageSelected("Summary"))
            {
                InvalidateYearlySummaryCache();
                await RefreshYearlySummaryAsync();
            }
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;

            await RefreshHomeFromCacheAsync();
            if (!IsCurrentDiskSync(syncStorageGeneration, syncProjectGeneration)) return;
            ApplyStoredTheme();

            UpdateScanProgress(diaryTotal, diaryTotal, projectDone, projectTotal, true);
        }

        private async Task LoadProjectFolderTreeAsync(int scanGeneration, StorageFolder scanRoot)
        {
            if (scanRoot == null || !IsCurrentProjectScan(scanGeneration, scanRoot)) return;
            if (projectFolderTreeLoaded) return;
            projectKnownFolders.Clear();
            projectFolderIndexHadMissing = false;
            bool restored = false;
            try
            {
                StorageFile index = await ApplicationData.Current.LocalFolder.GetFileAsync("Yumant_ProjectFoldersIndex.dat");
                if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return;
                string[] lines = (await FileIO.ReadTextAsync(index)).Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return;
                if (lines.Length > 0 && lines[0].StartsWith("ROOT|", StringComparison.Ordinal))
                {
                    string savedRoot = DecodeBase64Utf8(lines[0].Substring(5));
                    if (String.Equals(savedRoot, scanRoot.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        projectKnownFolders[scanRoot.Path] = scanRoot;
                        restored = true;
                        for (int i = 1; i < lines.Length; i++)
                        {
                            try
                            {
                                string relative = DecodeBase64Utf8(lines[i]);
                                string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                                StorageFolder current = scanRoot;
                                foreach (string segment in segments)
                                {
                                    current = await current.GetFolderAsync(segment);
                                    if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return;
                                }
                                projectKnownFolders[current.Path] = current;
                            }
                            catch { if (IsCurrentProjectScan(scanGeneration, scanRoot)) projectFolderIndexHadMissing = true; }
                        }
                    }
                }
            }
            catch { restored = false; }

            if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return;
            if (!restored)
            {
                projectKnownFolders.Clear();
                projectKnownFolders[scanRoot.Path] = scanRoot;
                projectFolderModifiedTicks.Clear();
                projectFolderIndexHadMissing = true;
                projectFolderTreeLoaded = true;
                return;
            }

            projectFolderCache.Clear();
            foreach (StorageFolder folder in projectKnownFolders.Values)
            {
                if (String.Equals(folder.Path, scanRoot.Path, StringComparison.OrdinalIgnoreCase)) continue;
                string parent = System.IO.Path.GetDirectoryName(folder.Path);
                if (String.Equals(parent, scanRoot.Path, StringComparison.OrdinalIgnoreCase))
                    projectFolderCache[folder.Name] = folder;
            }
            projectFolderCacheLoaded = true;
            projectFolderModifiedTicks.Clear();
            Dictionary<string, long> ticks = await YumantCache.LoadFolderTicksAsync(scanRoot, "Yumant_ProjectFolderTicks.dat");
            if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return;
            if (ticks != null) foreach (var pair in ticks) projectFolderModifiedTicks[pair.Key] = pair.Value;
            projectFolderTreeLoaded = true;
        }

        private async Task SaveProjectFolderTreeAsync()
        {
            if (projectsFolder == null) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|").AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(projectsFolder.Path)));
                foreach (StorageFolder folder in projectKnownFolders.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase))
                {
                    if (folder == null || String.Equals(folder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase) ||
                        folder.Path.Length <= projectsFolder.Path.Length) continue;
                    string relative = folder.Path.Substring(projectsFolder.Path.Length).TrimStart('\\', '/');
                    builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                }
                StorageFile index = await ApplicationData.Current.LocalFolder.CreateFileAsync("Yumant_ProjectFoldersIndex.dat", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(index, builder.ToString());
            }
            catch { }
        }

        private string GetProjectNameFromPath(string filePath)
        {
            if (String.IsNullOrEmpty(filePath) || projectsFolder == null || filePath.Length <= projectsFolder.Path.Length) return null;
            string rootPath = projectsFolder.Path.TrimEnd('\\', '/');
            if (!filePath.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase) &&
                !filePath.StartsWith(rootPath + "/", StringComparison.OrdinalIgnoreCase)) return null;
            string relative = filePath.Substring(rootPath.Length).TrimStart('\\', '/');
            int separator = relative.IndexOfAny(new char[] { '\\', '/' });
            return separator < 0 ? null : relative.Substring(0, separator);
        }

        private string GetProjectNameForFile(StorageFile file)
        {
            return file == null ? null : GetProjectNameFromPath(file.Path);
        }

        private string GetProjectNameForFile(StorageFile file, StorageFolder root)
        {
            if (file == null || root == null || file.Path.Length <= root.Path.Length) return null;
            string rootPath = root.Path.TrimEnd('\\', '/');
            if (!file.Path.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase) &&
                !file.Path.StartsWith(rootPath + "/", StringComparison.OrdinalIgnoreCase)) return null;
            string relative = file.Path.Substring(rootPath.Length).TrimStart('\\', '/');
            int separator = relative.IndexOfAny(new char[] { '\\', '/' });
            return separator < 0 ? null : relative.Substring(0, separator);
        }

        private async Task<HashSet<string>> LoadProjectFilePathIndexAsync(int scanGeneration, StorageFolder scanRoot)
        {
            if (scanRoot == null || !IsCurrentProjectScan(scanGeneration, scanRoot)) return null;
            try
            {
                StorageFile index = await ApplicationData.Current.LocalFolder.GetFileAsync(ProjectFilesIndexFileName);
                if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return null;
                string[] lines = (await FileIO.ReadTextAsync(index)).Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return null;
                if (lines.Length == 0 || !lines[0].StartsWith("ROOT|", StringComparison.Ordinal)) return null;
                string savedRoot = DecodeBase64Utf8(lines[0].Substring(5));
                if (!String.Equals(savedRoot, scanRoot.Path, StringComparison.OrdinalIgnoreCase)) return null;
                HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in lines.Skip(1))
                {
                    string[] parts = line.Split('|');
                    if (parts.Length != 3 || parts[0] != "F") continue;
                    string projectName = DecodeBase64Utf8(parts[1]);
                    string relative = DecodeBase64Utf8(parts[2]);
                    string path = scanRoot.Path.TrimEnd('\\', '/');
                    if (!String.IsNullOrEmpty(projectName)) path += "\\" + projectName;
                    path += "\\" + relative.TrimStart('\\', '/');
                    paths.Add(path);
                }
                return paths;
            }
            catch { return null; }
        }

        private async Task<Tuple<int, bool>> ScanProjectsIncrementallyAsync(int diaryDone, int diaryTotal)
        {
            int scanGeneration = projectScanGeneration;
            StorageFolder scanRoot = projectsFolder;
            if (scanRoot == null) return Tuple.Create(0, false);
            await LoadProjectFolderTreeAsync(scanGeneration, scanRoot);
            if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
            HashSet<string> cachedProjectPaths = await LoadProjectFilePathIndexAsync(scanGeneration, scanRoot);
            if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
            HashSet<string> previousFolderPaths = new HashSet<string>(projectKnownFolders.Keys, StringComparer.OrdinalIgnoreCase);
            HashSet<string> previousTopFolderNames = new HashSet<string>(projectFolderCache.Keys, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, long> previousFolderTicks = new Dictionary<string, long>(projectFolderModifiedTicks, StringComparer.OrdinalIgnoreCase);

            Dictionary<string, StorageFolder> scannedFolders = new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, long> scannedTicks = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, StorageFolder> scannedTopFolders = new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<StorageFile>> scannedFilesByFolder = new Dictionary<string, List<StorageFile>>(StringComparer.OrdinalIgnoreCase);
            List<StorageFile> scannedRootFiles = new List<StorageFile>();
            List<StorageFile> allFiles = new List<StorageFile>();

            Queue<StorageFolder> queue = new Queue<StorageFolder>();
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (StorageFolder known in projectKnownFolders.Values)
                if (known != null && visited.Add(known.Path)) queue.Enqueue(known);
            if (visited.Add(scanRoot.Path)) queue.Enqueue(scanRoot);

            while (queue.Count > 0)
            {
                if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
                StorageFolder current = queue.Dequeue();
                bool folderChanged = true;
                try
                {
                    Windows.Storage.FileProperties.BasicProperties properties = await current.GetBasicPropertiesAsync();
                    if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
                    long currentTicks = properties.DateModified.DateTime.Ticks;
                    long knownTicks;
                    folderChanged = !projectFolderModifiedTicks.TryGetValue(current.Path, out knownTicks) || knownTicks != currentTicks;
                    scannedTicks[current.Path] = currentTicks;
                    scannedFolders[current.Path] = current;
                }
                catch { continue; }

                try
                {
                    IReadOnlyList<StorageFile> directFiles = await current.GetFilesAsync();
                    if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
                    foreach (StorageFile file in directFiles)
                    {
                        if (!IsSupportedProjectFile(file)) continue;
                        allFiles.Add(file);
                        if (String.Equals(current.Path, scanRoot.Path, StringComparison.OrdinalIgnoreCase))
                            scannedRootFiles.Add(file);
                        else
                        {
                            string projectName = GetProjectNameForFile(file, scanRoot);
                            StorageFolder topFolder;
                            if (!String.IsNullOrEmpty(projectName) && scannedTopFolders.TryGetValue(projectName, out topFolder))
                            {
                                List<StorageFile> list;
                                if (!scannedFilesByFolder.TryGetValue(topFolder.Path, out list))
                                { list = new List<StorageFile>(); scannedFilesByFolder[topFolder.Path] = list; }
                                list.Add(file);
                            }
                        }
                    }
                }
                catch { }

                if (folderChanged)
                {
                    try
                    {
                        IReadOnlyList<StorageFolder> children = await current.GetFoldersAsync();
                        if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
                        foreach (StorageFolder child in children)
                        {
                            if (String.Equals(current.Path, scanRoot.Path, StringComparison.OrdinalIgnoreCase))
                                scannedTopFolders[child.Name] = child;
                            if (visited.Add(child.Path)) queue.Enqueue(child);
                        }
                    }
                    catch { }
                }

                if (String.Equals(current.Path, scanRoot.Path, StringComparison.OrdinalIgnoreCase) && !folderChanged)
                {
                    foreach (StorageFolder knownTop in projectFolderCache.Values)
                        if (!scannedTopFolders.ContainsKey(knownTop.Name)) scannedTopFolders[knownTop.Name] = knownTop;
                }
            }

            // Rebuild top-level project grouping from all discovered paths, including cached nested folders.
            foreach (StorageFolder folder in scannedFolders.Values)
            {
                if (String.Equals(folder.Path, scanRoot.Path, StringComparison.OrdinalIgnoreCase)) continue;
                string parent = System.IO.Path.GetDirectoryName(folder.Path);
                if (String.Equals(parent, scanRoot.Path, StringComparison.OrdinalIgnoreCase))
                    scannedTopFolders[folder.Name] = folder;
            }
            scannedFilesByFolder.Clear();
            foreach (StorageFile file in allFiles)
            {
                string projectName = GetProjectNameForFile(file, scanRoot);
                if (String.IsNullOrEmpty(projectName)) continue;
                StorageFolder topFolder;
                if (!scannedTopFolders.TryGetValue(projectName, out topFolder)) continue;
                List<StorageFile> list;
                if (!scannedFilesByFolder.TryGetValue(topFolder.Path, out list))
                { list = new List<StorageFile>(); scannedFilesByFolder[topFolder.Path] = list; }
                list.Add(file);
            }

            int[] done = new int[] { 0 };
            IProgress<int> progress = new Progress<int>(delegate(int completed)
            {
                UpdateScanProgress(diaryDone, diaryTotal, completed, allFiles.Count);
            });
            bool cacheChanged = false;
            const int batchSize = 32;
            for (int offset = 0; offset < allFiles.Count; offset += batchSize)
            {
                List<Task<bool>> tasks = new List<Task<bool>>();
                int limit = Math.Min(allFiles.Count, offset + batchSize);
                for (int i = offset; i < limit; i++)
                {
                    StorageFile file = allFiles[i];
                    tasks.Add(ScanProjectFileForCacheAsync(file, GetProjectNameForFile(file, scanRoot), libraryScanThrottle, progress, done, scanGeneration, scanRoot));
                }
                bool[] results = await Task.WhenAll(tasks);
                if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
                if (results.Any(value => value)) cacheChanged = true;
            }

            if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
            HashSet<string> livePaths = new HashSet<string>(allFiles.Select(file => file.Path), StringComparer.OrdinalIgnoreCase);
            string rootPath = scanRoot.Path.TrimEnd('\\', '/');
            foreach (var cachedPair in YumantCache.GetSnapshot())
            {
                string cachedPath = cachedPair.Key;
                if ((cachedPath.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase) || cachedPath.StartsWith(rootPath + "/", StringComparison.OrdinalIgnoreCase)) &&
                    !livePaths.Contains(cachedPath))
                {
                    YumantCache.Remove(cachedPath);
                    cacheChanged = true;
                }
            }

            bool folderTreeChanged = projectFolderIndexHadMissing || !previousFolderPaths.SetEquals(scannedFolders.Keys);
            bool topFolderIndexChanged = !previousTopFolderNames.SetEquals(scannedTopFolders.Keys);
            bool folderTicksChanged = previousFolderTicks.Count != scannedTicks.Count ||
                previousFolderTicks.Any(pair => !scannedTicks.ContainsKey(pair.Key) || scannedTicks[pair.Key] != pair.Value);
            bool fileIndexChanged = cachedProjectPaths == null || !cachedProjectPaths.SetEquals(livePaths);

            if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
            projectKnownFolders.Clear();
            foreach (var pair in scannedFolders) projectKnownFolders[pair.Key] = pair.Value;
            projectFolderModifiedTicks.Clear();
            foreach (var pair in scannedTicks) projectFolderModifiedTicks[pair.Key] = pair.Value;
            projectFolderCache.Clear();
            foreach (var pair in scannedTopFolders) projectFolderCache[pair.Key] = pair.Value;
            projectFilesByFolder.Clear();
            foreach (var pair in scannedFilesByFolder) projectFilesByFolder[pair.Key] = pair.Value;
            projectRootFilesCache.Clear();
            projectRootFilesCache.AddRange(scannedRootFiles);
            projectFolderCacheLoaded = true;
            projectRootFilesCacheLoaded = true;
            projectFolderTreeLoaded = true;
            projectFolderIndexHadMissing = false;

            if (topFolderIndexChanged && IsCurrentProjectScan(scanGeneration, scanRoot)) await SaveProjectFolderIndexAsync();
            if (fileIndexChanged && IsCurrentProjectScan(scanGeneration, scanRoot)) await SaveProjectFilesIndexAsync();
            if (folderTreeChanged && IsCurrentProjectScan(scanGeneration, scanRoot)) await SaveProjectFolderTreeAsync();
            if ((folderTicksChanged || folderTreeChanged) && IsCurrentProjectScan(scanGeneration, scanRoot))
                await YumantCache.SaveFolderTicksAsync(scanRoot, projectFolderModifiedTicks, "Yumant_ProjectFolderTicks.dat");
            if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return Tuple.Create(0, false);
            SaveSetting(ProjectScanRootSettingKey, scanRoot.Path);
            if (cacheChanged) await YumantCache.SaveAsync();
            return Tuple.Create(allFiles.Count, cacheChanged);
        }

        private async Task LoadNotesFolderTreeAsync(StorageFolder root, int scanGeneration)
        {
            if (root == null || !IsCurrentStorageScan(scanGeneration, root)) return;
            if (notesFolderTreeLoaded && String.Equals(notesFolderTreeRootPath, root.Path, StringComparison.OrdinalIgnoreCase)) return;
            notesKnownFolders.Clear();
            notesFolderModifiedTicks.Clear();
            bool restored = false;
            try
            {
                StorageFile index = await ApplicationData.Current.LocalFolder.GetFileAsync("Yumant_NotesFoldersIndex.dat");
                if (!IsCurrentStorageScan(scanGeneration, root)) return;
                string[] lines = (await FileIO.ReadTextAsync(index)).Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (!IsCurrentStorageScan(scanGeneration, root)) return;
                if (lines.Length > 0 && lines[0].StartsWith("ROOT|", StringComparison.Ordinal))
                {
                    string savedRoot = DecodeBase64Utf8(lines[0].Substring(5));
                    if (String.Equals(savedRoot, root.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        notesKnownFolders[root.Path] = root;
                        restored = true;
                        for (int i = 1; i < lines.Length; i++)
                        {
                            try
                            {
                                string relative = DecodeBase64Utf8(lines[i]);
                                string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                                StorageFolder current = root;
                                foreach (string segment in segments)
                                {
                                    current = await current.GetFolderAsync(segment);
                                    if (!IsCurrentStorageScan(scanGeneration, root)) return;
                                }
                                notesKnownFolders[current.Path] = current;
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { restored = false; }
            if (!IsCurrentStorageScan(scanGeneration, root)) return;
            if (!restored)
            {
                notesKnownFolders.Clear();
                notesKnownFolders[root.Path] = root;
                notesFolderModifiedTicks.Clear();
            }
            else
            {
                Dictionary<string, long> ticks = await YumantCache.LoadFolderTicksAsync(root, "Yumant_NotesFolderTicks.dat");
                if (!IsCurrentStorageScan(scanGeneration, root)) return;
                if (ticks != null) foreach (var pair in ticks) notesFolderModifiedTicks[pair.Key] = pair.Value;
            }
            notesFolderTreeRootPath = root.Path;
            notesFolderTreeLoaded = true;
        }

        private async Task SaveNotesFolderTreeAsync(StorageFolder root)
        {
            if (root == null) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|").AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(root.Path)));
                foreach (StorageFolder folder in notesKnownFolders.Values.OrderBy(value => value.Path, StringComparer.OrdinalIgnoreCase))
                {
                    if (folder == null || String.Equals(folder.Path, root.Path, StringComparison.OrdinalIgnoreCase) || folder.Path.Length <= root.Path.Length) continue;
                    string relative = folder.Path.Substring(root.Path.Length).TrimStart('\\', '/');
                    builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                }
                StorageFile index = await ApplicationData.Current.LocalFolder.CreateFileAsync("Yumant_NotesFoldersIndex.dat", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(index, builder.ToString());
            }
            catch { }
        }

        private async Task<bool> ScanNotesRootForCacheAsync(StorageFolder root)
        {
            int scanGeneration = storageScanGeneration;
            if (root == null || !IsCurrentStorageScan(scanGeneration, root)) return false;
            bool changed = false;
            try
            {
                await LoadNotesFolderTreeAsync(root, scanGeneration);
                if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                List<StorageFile> files = new List<StorageFile>();
                Dictionary<string, StorageFolder> scannedFolders = new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, long> scannedTicks = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                Queue<StorageFolder> folders = new Queue<StorageFolder>();
                HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (StorageFolder known in notesKnownFolders.Values)
                    if (known != null && visited.Add(known.Path)) folders.Enqueue(known);
                if (visited.Add(root.Path)) folders.Enqueue(root);

                while (folders.Count > 0)
                {
                    if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                    StorageFolder current = folders.Dequeue();
                    bool folderChanged = true;
                    try
                    {
                        Windows.Storage.FileProperties.BasicProperties properties = await current.GetBasicPropertiesAsync();
                        if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                        long currentTicks = properties.DateModified.DateTime.Ticks;
                        long knownTicks;
                        folderChanged = !notesFolderModifiedTicks.TryGetValue(current.Path, out knownTicks) || knownTicks != currentTicks;
                        scannedTicks[current.Path] = currentTicks;
                        scannedFolders[current.Path] = current;
                    }
                    catch { continue; }

                    try
                    {
                        IReadOnlyList<StorageFile> directFiles = await current.GetFilesAsync();
                        if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                        foreach (StorageFile candidate in directFiles)
                            if (IsSupportedProjectFile(candidate)) files.Add(candidate);
                    }
                    catch { }

                    if (folderChanged)
                    {
                        try
                        {
                            IReadOnlyList<StorageFolder> children = await current.GetFoldersAsync();
                            if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                            foreach (StorageFolder child in children)
                            {
                                if (storageRootFolder != null && String.Equals(root.Path, storageRootFolder.Path, StringComparison.OrdinalIgnoreCase) &&
                                    String.Equals(current.Path, root.Path, StringComparison.OrdinalIgnoreCase) &&
                                    (String.Equals(child.Name, StorageDiaryFolderName, StringComparison.OrdinalIgnoreCase) ||
                                     String.Equals(child.Name, StorageProjectsFolderName, StringComparison.OrdinalIgnoreCase))) continue;
                                if (visited.Add(child.Path)) folders.Enqueue(child);
                            }
                        }
                        catch { }
                    }
                }

                HashSet<string> liveNotePaths = new HashSet<string>(files.Select(file => file.Path), StringComparer.OrdinalIgnoreCase);
                Dictionary<string, YumantCache.CacheEntry> snapshot = YumantCache.GetSnapshot();
                int[] done = new int[] { 0 };
                const int batchSize = 32;
                for (int offset = 0; offset < files.Count; offset += batchSize)
                {
                    List<Task<bool>> tasks = new List<Task<bool>>();
                    int limit = Math.Min(files.Count, offset + batchSize);
                    for (int i = offset; i < limit; i++)
                    {
                        StorageFile file = files[i];
                        tasks.Add(Task.Run(async delegate
                        {
                            await libraryScanThrottle.WaitAsync();
                            try
                            {
                                try
                                {
                                    if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                                    Windows.Storage.FileProperties.BasicProperties props = await file.GetBasicPropertiesAsync();
                                    if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                                    YumantCache.CacheEntry cached;
                                    bool needsRead = !snapshot.TryGetValue(file.Path, out cached) ||
                                        cached.LastModified != props.DateModified.DateTime ||
                                        !String.Equals(cached.ProjectName ?? String.Empty, "__YUMANT_NOTES__", StringComparison.OrdinalIgnoreCase);
                                    if (!needsRead) return false;
                                    string text = await FileIO.ReadTextAsync(file);
                                    if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                                    YumantCache.Update(file.Path, props.DateModified.DateTime, CountWords(text), "__YUMANT_NOTES__");
                                    return true;
                                }
                                catch { return false; }
                            }
                            finally { Interlocked.Increment(ref done[0]); libraryScanThrottle.Release(); }
                        }));
                    }
                    bool[] results = await Task.WhenAll(tasks);
                    if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                    if (results.Any(value => value)) changed = true;
                }

                if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                string notesRootPath = root.Path.TrimEnd('\\', '/');
                foreach (var cachedPair in snapshot)
                {
                    if (!String.Equals(cachedPair.Value.ProjectName, "__YUMANT_NOTES__", StringComparison.OrdinalIgnoreCase)) continue;
                    string cachedPath = cachedPair.Key;
                    if ((cachedPath.StartsWith(notesRootPath + "\\", StringComparison.OrdinalIgnoreCase) ||
                         cachedPath.StartsWith(notesRootPath + "/", StringComparison.OrdinalIgnoreCase)) &&
                        !liveNotePaths.Contains(cachedPath))
                    {
                        YumantCache.Remove(cachedPath);
                        changed = true;
                    }
                }

                if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                notesKnownFolders.Clear();
                foreach (var pair in scannedFolders) notesKnownFolders[pair.Key] = pair.Value;
                notesFolderModifiedTicks.Clear();
                foreach (var pair in scannedTicks) notesFolderModifiedTicks[pair.Key] = pair.Value;
                notesFolderTreeRootPath = root.Path;
                notesFolderTreeLoaded = true;
                if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                await SaveNotesFolderTreeAsync(root);
                if (!IsCurrentStorageScan(scanGeneration, root)) return false;
                await YumantCache.SaveFolderTicksAsync(root, notesFolderModifiedTicks, "Yumant_NotesFolderTicks.dat");
                if (changed && IsCurrentStorageScan(scanGeneration, root)) await YumantCache.SaveAsync();
            }
            catch { }
            return changed;
        }

        private bool IsPathInsideProjectRoot(string path)
        {
            if (projectsFolder == null || String.IsNullOrEmpty(path)) return false;
            string root = projectsFolder.Path.TrimEnd('\\', '/');
            return path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsProjectScanInitializedForCurrentRoot()
        {
            if (projectsFolder == null) return false;
            object saved = ReadSetting(ProjectScanRootSettingKey);
            return saved != null && String.Equals(saved.ToString(), projectsFolder.Path, StringComparison.OrdinalIgnoreCase);
        }

        private async Task EnsureProjectFolderCacheAsync()
        {
            if (projectFolderCacheLoaded || projectsFolder == null) return;

            projectFolderCache.Clear();
            bool restored = false;
            object stored = ReadSetting(ProjectFolderIndexSettingKey);
            if (stored != null)
            {
                try
                {
                    string[] lines = stored.ToString().Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length > 0 && lines[0].StartsWith("ROOT|", StringComparison.Ordinal))
                    {
                        string rootPath = DecodeBase64Utf8(lines[0].Substring(5));
                        if (String.Equals(rootPath, projectsFolder.Path, StringComparison.OrdinalIgnoreCase))
                        {
                            for (int i = 1; i < lines.Length; i++)
                            {
                                try
                                {
                                    string name = DecodeBase64Utf8(lines[i]);
                                    StorageFolder folder = await projectsFolder.GetFolderAsync(name);
                                    projectFolderCache[folder.Name] = folder;
                                }
                                catch { }
                            }
                            restored = true;
                        }
                    }
                }
                catch { }
            }

            if (!restored)
            {
                try
                {
                    IReadOnlyList<StorageFolder> folders = await projectsFolder.GetFoldersAsync();
                    foreach (StorageFolder folder in folders)
                        projectFolderCache[folder.Name] = folder;
                }
                catch { }
            }

            projectFolderCacheLoaded = true;
            await SaveProjectFolderIndexAsync();

            // Восстанавливаем пути известных файлов из постоянного индекса.
            // В обычном запуске это исключает повторный рекурсивный обход дерева.
            if (!projectRootFilesCacheLoaded)
                await LoadProjectFilesIndexAsync();

            // Совместимость с кэшами прежних версий: если индекса ещё нет,
            // один раз читаем только корневые файлы, затем сохраняем снимок.
            if (!projectRootFilesCacheLoaded)
            {
                projectRootFilesCache.Clear();
                try
                {
                    IReadOnlyList<StorageFile> rootFiles = await projectsFolder.GetFilesAsync();
                    foreach (StorageFile file in rootFiles)
                        if (IsSupportedProjectFile(file)) projectRootFilesCache.Add(file);
                }
                catch { }
                projectRootFilesCacheLoaded = true;
                await SaveProjectFilesIndexAsync();
            }
        }

        private async Task SaveProjectFolderIndexAsync()
        {
            if (projectsFolder == null) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|");
                builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(projectsFolder.Path)));
                foreach (string name in projectFolderCache.Keys.OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase))
                    builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(name)));
                SaveSetting(ProjectFolderIndexSettingKey, builder.ToString());
            }
            catch { }
            await Task.FromResult(0);
        }

        private const string ProjectFilesIndexFileName = "Yumant_ProjectFilesIndex.dat";

        private async Task LoadProjectFilesIndexAsync()
        {
            if (projectsFolder == null) return;

            try
            {
                StorageFile index = await ApplicationData.Current.LocalFolder.GetFileAsync(ProjectFilesIndexFileName);
                string content = await FileIO.ReadTextAsync(index);
                string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0 || !lines[0].StartsWith("ROOT|", StringComparison.Ordinal)) return;

                string savedRoot = DecodeBase64Utf8(lines[0].Substring(5));
                if (!String.Equals(savedRoot, projectsFolder.Path, StringComparison.OrdinalIgnoreCase)) return;

                projectFilesByFolder.Clear();
                projectRootFilesCache.Clear();

                foreach (string line in lines.Skip(1))
                {
                    try
                    {
                        string[] parts = line.Split('|');
                        if (parts.Length != 3 || parts[0] != "F") continue;

                        string projectName = DecodeBase64Utf8(parts[1]);
                        string relative = DecodeBase64Utf8(parts[2]);
                        if (String.IsNullOrEmpty(relative)) continue;

                        StorageFolder projectRootFolder = projectsFolder;
                        if (!String.IsNullOrEmpty(projectName))
                        {
                            if (!projectFolderCache.TryGetValue(projectName, out projectRootFolder))
                                projectRootFolder = await projectsFolder.GetFolderAsync(projectName);
                            projectFolderCache[projectName] = projectRootFolder;
                        }
                        StorageFolder currentFolder = projectRootFolder;

                        string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                        if (segments.Length == 0) continue;
                        for (int i = 0; i < segments.Length - 1; i++)
                            currentFolder = await currentFolder.GetFolderAsync(segments[i]);
                        StorageFile file = await currentFolder.GetFileAsync(segments[segments.Length - 1]);

                        if (String.IsNullOrEmpty(projectName))
                            projectRootFilesCache.Add(file);
                        else
                        {
                            List<StorageFile> files;
                            if (!projectFilesByFolder.TryGetValue(projectRootFolder.Path, out files))
                            {
                                files = new List<StorageFile>();
                                projectFilesByFolder[projectRootFolder.Path] = files;
                            }
                            files.Add(file);
                        }
                    }
                    catch { }
                }

                projectRootFilesCacheLoaded = true;
            }
            catch
            {
                // Нет индекса старой версии: вызывающая сторона выполнит
                // одноразовое восстановление, затем запишет новый индекс.
                projectRootFilesCacheLoaded = false;
            }
        }

        private async Task SaveProjectFilesIndexAsync()
        {
            if (projectsFolder == null) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|");
                builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(projectsFolder.Path)));

                foreach (var pair in projectFilesByFolder)
                {
                    StorageFolder folder = null;
                    foreach (StorageFolder known in projectFolderCache.Values)
                    {
                        if (String.Equals(known.Path, pair.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            folder = known;
                            break;
                        }
                    }
                    if (folder == null) continue;

                    foreach (StorageFile file in pair.Value)
                    {
                        if (file == null || file.Path.Length <= folder.Path.Length) continue;
                        string relative = file.Path.Substring(folder.Path.Length).TrimStart('\\', '/');
                        builder.Append("F|");
                        builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(folder.Name)));
                        builder.Append("|");
                        builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                    }
                }

                foreach (StorageFile file in projectRootFilesCache)
                {
                    if (file == null || file.Path.Length <= projectsFolder.Path.Length) continue;
                    string relative = file.Path.Substring(projectsFolder.Path.Length).TrimStart('\\', '/');
                    builder.Append("F||");
                    builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                }

                StorageFile index = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    ProjectFilesIndexFileName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(index, builder.ToString());
            }
            catch { }
        }

        private async Task RegisterProjectFileInCacheAsync(StorageFolder folder, StorageFile file)
        {
            if (folder == null || file == null) return;
            List<StorageFile> files;
            if (!projectFilesByFolder.TryGetValue(folder.Path, out files))
            {
                files = new List<StorageFile>();
                if (!String.Equals(folder.Path, projectsFolder == null ? String.Empty : projectsFolder.Path, StringComparison.OrdinalIgnoreCase))
                {
                    try { files = await GetSupportedFilesRecursiveAsync(folder); }
                    catch { files = new List<StorageFile>(); }
                }
                projectFilesByFolder[folder.Path] = files;
            }
            if (!files.Any(existing => String.Equals(existing.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
                files.Add(file);

            if (projectsFolder != null && String.Equals(folder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase))
            {
                if (!projectRootFilesCache.Any(existing => String.Equals(existing.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
                    projectRootFilesCache.Add(file);
                projectRootFilesCacheLoaded = true;
            }

            // ProjectName in the global cache is always the first directory below
            // the Projects root. A nested folder must never appear as a new project.
            string projectName = GetProjectNameFromPath(file.Path);
            if (!String.IsNullOrEmpty(projectName))
            {
                StorageFolder topProjectFolder = null;
                if (!projectFolderCache.TryGetValue(projectName, out topProjectFolder))
                {
                    try
                    {
                        topProjectFolder = await projectsFolder.GetFolderAsync(projectName);
                        projectFolderCache[projectName] = topProjectFolder;
                    }
                    catch { }
                }
                if (topProjectFolder != null)
                {
                    List<StorageFile> topProjectFiles;
                    if (projectFilesByFolder.TryGetValue(topProjectFolder.Path, out topProjectFiles) &&
                        !topProjectFiles.Any(existing => String.Equals(existing.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
                        topProjectFiles.Add(file);
                }
            }
            try
            {
                var props = await file.GetBasicPropertiesAsync();
                YumantCache.Update(file.Path, props.DateModified.DateTime, 0, projectName);
                await YumantCache.SaveAsync();
                await SaveProjectFilesIndexAsync();
            }
            catch { }
        }

        private void UpdateScanProgress(
            int diaryDone,
            int diaryTotal,
            int projectDone,
            int projectTotal,
            bool isComplete = false)
        {
            int totalFiles = diaryTotal + projectTotal;
            int totalDone = diaryDone + projectDone;

            if (isComplete)
            {
                SetScanProgressValue(100);
                return;
            }

            int overallPercent = totalFiles > 0
                ? (int)Math.Round((double)totalDone * 100 / totalFiles)
                : 0;

            // Во время промежуточного этапа дневник может закончиться раньше проектов.
            // Не показываем 100% и не запускаем скрытие до завершения всей синхронизации.
            overallPercent = Math.Max(0, Math.Min(99, overallPercent));
            SetScanProgressValue(overallPercent);
        }

        private void ShowScanProgressStart()
        {
            scanProgressHideVersion++;
            if (LoadingProgressBar == null) return;
            LoadingProgressBar.Value = 0;
            LoadingProgressBar.Foreground = GetAccentBrush();
            LoadingProgressBar.Visibility = Visibility.Visible;
        }

        private void SetScanProgressValue(int percent)
        {
            if (LoadingProgressBar == null) return;
            percent = Math.Max(0, Math.Min(100, percent));
            LoadingProgressBar.Value = percent;
            LoadingProgressBar.Foreground = GetAccentBrush();
            LoadingProgressBar.Visibility = Visibility.Visible;

            int requestVersion = ++scanProgressHideVersion;
            if (percent >= 100)
                HideScanProgressBarAfterDelayAsync(requestVersion);
        }

        private async void HideScanProgressBarAfterDelayAsync(int requestVersion)
        {
            await Task.Delay(1000);
            if (requestVersion != scanProgressHideVersion) return;
            if (LoadingProgressBar != null && LoadingProgressBar.Value >= 100)
                LoadingProgressBar.Visibility = Visibility.Collapsed;
        }

        private void HideScanProgressText()
        {
            scanProgressHideVersion++;
            if (LoadingProgressBar != null)
                LoadingProgressBar.Visibility = Visibility.Collapsed;
        }

        private async Task RenderFromCacheAsync(Dictionary<string, StorageFolder> projectFolders)
        {
            RebuildDiaryWordCounts();
            await RefreshProjectsFromCacheAsync(projectFolders);
            var ignored = UpdateAppTileAsync(projectFolders);
        }

        private async Task RefreshProjectsFromCacheAsync(Dictionary<string, StorageFolder> projectFolders)
        {
            int renderVersion = ++projectsRenderVersion;
            ProjectsPanel.Children.Clear();
            // Если первичная синхронизация уже восстанавливает папку проектов,
            // не запускаем второй параллельный доступ к FutureAccessList.
            if (projectsFolder == null && isSyncing) return;
            if (projectsFolder == null)
                await RestoreProjectsFolderAsync();
            if (renderVersion != projectsRenderVersion || projectsFolder == null) return;
            await SaveCurrentProjectSidebarNoteAsync();
            currentProjectFolder = null;
            currentProjectBrowseFolder = null;
            projectBrowseFolderStack.Clear();
            currentProjectSidebarNoteProjectFolder = null;
            currentProjectSidebarNoteFile = null;
            ApplyProjectInfoPanelLayout(false);
            if (ProjectsBackButton != null) ProjectsBackButton.Visibility = Visibility.Visible;
            if (ProjectsPageTitleText != null) ProjectsPageTitleText.Text = YumantLocalization.T("Проекты");

            await EnsureProjectFolderCacheAsync();
            if (renderVersion != projectsRenderVersion) return;

            Dictionary<string, ProjectInfo> projects = new Dictionary<string, ProjectInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in projectFolderCache)
            {
                projects[pair.Key] = new ProjectInfo
                {
                    Name = pair.Key,
                    Folder = pair.Value,
                    WordCount = 0,
                    FileCount = 0,
                    LastModified = DateTime.MinValue
                };
            }

            // Карточки строятся по кэшированным данным. Никаких рекурсивных обходов
            // каталогов здесь нет: они выполняются при первом индексе или ручном обновлении.
            foreach (var kvp in YumantCache.Files)
            {
                if (!IsPathInsideProjectRoot(kvp.Key)) continue;
                // Always group by the first directory below Projects. Older cache versions
                // could store a nested folder name here and render the same project twice.
                string projectName = GetProjectNameFromPath(kvp.Key);
                if (String.IsNullOrEmpty(projectName)) continue;

                ProjectInfo project;
                if (!projects.TryGetValue(projectName, out project))
                {
                    StorageFolder folder = null;
                    if (projectFolders != null) projectFolders.TryGetValue(projectName, out folder);
                    if (folder == null) projectFolderCache.TryGetValue(projectName, out folder);
                    if (folder == null)
                    {
                        try { folder = await projectsFolder.GetFolderAsync(projectName); }
                        catch { }
                        if (renderVersion != projectsRenderVersion) return;
                    }
                    if (folder == null) continue;
                    projectFolderCache[projectName] = folder;
                    project = new ProjectInfo { Name = projectName, Folder = folder, LastModified = DateTime.MinValue };
                    projects[projectName] = project;
                }

                project.WordCount += kvp.Value.WordCount;
                project.FileCount++;
                if (kvp.Value.LastModified > project.LastModified)
                    project.LastModified = kvp.Value.LastModified;
            }

            string projectQuery = ProjectsSearchBox == null ? String.Empty : ProjectsSearchBox.Text.Trim();
            List<ProjectInfo> sortedProjects = projects.Values
                .Where(project => String.IsNullOrEmpty(projectQuery) ||
                    ContainsSearchText(project.Name, projectQuery) ||
                    ContainsSearchText(GetProjectType(project.Folder), projectQuery) ||
                    ContainsSearchText(GetProjectDescription(project.Folder), projectQuery))
                .OrderByDescending(project => project.LastModified)
                .ThenBy(project => project.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            List<object> projectFolderOrder = ApplyExplorerItemOrder(
                sortedProjects.Where(project => project.Folder != null).Select(project => (object)project.Folder).ToList(),
                GetProjectFoldersOrderKey(projectsFolder));

            foreach (StorageFolder orderedFolder in projectFolderOrder)
            {
                if (renderVersion != projectsRenderVersion) return;
                ProjectInfo project = sortedProjects.FirstOrDefault(value => value.Folder != null &&
                    String.Equals(value.Folder.Path, orderedFolder.Path, StringComparison.OrdinalIgnoreCase));
                if (project == null) continue;
                project.GoalWords = GetProjectGoal(project.Folder);
                project.NotifiedGoal = GetProjectNotifiedGoal(project.Folder);
                AddProjectCard(project);
            }

            ProjectInfo rootProject = null;
            foreach (StorageFile file in projectRootFilesCache)
            {
                if (rootProject == null)
                    rootProject = new ProjectInfo { Name = "Корень проектов", Folder = projectsFolder, LastModified = DateTime.MinValue, IsRoot = true };

                rootProject.FileCount++;
                YumantCache.CacheEntry entry;
                if (YumantCache.Files.TryGetValue(file.Path, out entry))
                {
                    rootProject.WordCount += entry.WordCount;
                    if (entry.LastModified > rootProject.LastModified) rootProject.LastModified = entry.LastModified;
                }
            }

            if (rootProject != null) AddProjectCard(rootProject);

            if (sortedProjects.Count == 0 && rootProject == null)
            {
                TextBlock empty = new TextBlock
                {
                    Text = YumantLocalization.T("Пока нет проектов и файлов."),
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 140, 146, 155)),
                    FontSize = 15
                };
                ProjectsPanel.Children.Add(empty);
            }

            if (renderVersion == projectsRenderVersion)
            {
                await SaveProjectFolderIndexAsync();
                if (renderVersion == projectsRenderVersion)
                    ApplyLightThemeTileStyle();
            }
        }

        // =====================================================
        // ЖИВАЯ ПЛИТКА
        // =====================================================

        private async Task UpdateAppTileAsync(Dictionary<string, StorageFolder> projectFolders)
        {
            try
            {
                TileUpdater updater = TileUpdateManager.CreateTileUpdaterForApplication();
                updater.Clear();
                XmlDocument tileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare150x150Text03);
                XmlNodeList textElements = tileXml.GetElementsByTagName("text");
                DateTime now = DateTime.Now;
                textElements[0].InnerText = now.Day.ToString("00");
                if (textElements.Length > 1) textElements[1].InnerText = now.ToString("MMMM", new System.Globalization.CultureInfo("ru-RU")).ToUpperInvariant();
                if (textElements.Length > 2) textElements[2].InnerText = now.Year.ToString();
                TileNotification notification = new TileNotification(tileXml);
                notification.ExpirationTime = DateTimeOffset.Now.AddDays(1);
                updater.Update(notification);
            }
            catch { }
            await Task.Yield();
        }

        private void AddTileSlide(TileUpdater updater, string title, string percent, string detail)
        {
            XmlDocument tileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare150x150Text04);
            XmlNodeList textElements = tileXml.GetElementsByTagName("text");
            textElements[0].InnerText = title;
            textElements[1].InnerText = percent;
            textElements[2].InnerText = detail;
            textElements[3].InnerText = "";

            TileNotification tileNotification = new TileNotification(tileXml);
            updater.Update(tileNotification);
        }

        private async Task<int> GetTodayProjectsWordsAsync()
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync("Yumant_WordStatistics.log");
                string content = await FileIO.ReadTextAsync(file);
                string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                int sum = 0;
                DateTime today = DateTime.Today;
                foreach (var line in lines)
                {
                    string[] parts = line.Split('|');
                    if (parts.Length == 3 && parts[1] == "Projects")
                    {
                        long ticks;
                        int w;
                        if (long.TryParse(parts[0], out ticks) && int.TryParse(parts[2], out w))
                        {
                            if (new DateTime(ticks).Date == today) sum += w;
                        }
                    }
                }
                return sum;
            }
            catch { return 0; }
        }

        // =====================================================
        // ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ И НАСТРОЙКИ
        // =====================================================

        private object ReadSetting(string key)
        {
            try { return ApplicationData.Current.LocalSettings.Values[key]; }
            catch { return null; }
        }

        private void SaveSetting(string key, object value)
        {
            try { ApplicationData.Current.LocalSettings.Values[key] = value; }
            catch { }
        }

        private string GetProjectSettingsKey(StorageFolder folder)
        {
            if (folder == null) return "";
            string path = folder.Path;
            path = path.Replace("\\", "_").Replace("/", "_").Replace(":", "_");
            return path;
        }

        private string GetProjectType(StorageFolder folder)
        {
            object value = ReadSetting("Yumant_ProjectType_" + GetProjectSettingsKey(folder));
            return value == null ? String.Empty : value.ToString();
        }

        private void SaveProjectType(StorageFolder folder, string value)
        {
            SaveSetting("Yumant_ProjectType_" + GetProjectSettingsKey(folder), value ?? String.Empty);
        }

        private string GetProjectDescription(StorageFolder folder)
        { object value = ReadSetting("Yumant_ProjectDescription_" + GetProjectSettingsKey(folder)); return value == null ? String.Empty : value.ToString(); }

        private void SaveProjectDescription(StorageFolder folder, string value)
        { SaveSetting("Yumant_ProjectDescription_" + GetProjectSettingsKey(folder), value ?? String.Empty); }

        private static readonly string[] ProjectIconKeys = new string[]
        {
            "folder", "document", "book", "calendar", "globe", "person",
            "place", "star", "profile", "list", "note", "link",
            "music", "code", "camera", "film", "briefcase", "heart", "home", "idea",
            "map", "science", "tools", "target", "game", "food", "writing", "finance",
            "archive", "chart", "chat", "cloud", "flag", "lightbulb", "gift", "rocket",
            "laptop", "headphones", "palette", "airplane", "school", "microscope",
            "newspaper", "database", "calculator", "shield", "puzzle", "mountain",
            "coffee", "language", "package", "trophy"
        };

        // Поддерживаем старые настройки, в которых сохранялись PUA-символы Segoe UI Symbol.
        // Новые настройки хранят только ключ PNG-ресурса, поэтому отображение не зависит от шрифта.
        private string NormalizeProjectIconKey(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "folder";

            for (int i = 0; i < ProjectIconKeys.Length; i++)
            {
                if (String.Equals(value, ProjectIconKeys[i], StringComparison.OrdinalIgnoreCase))
                    return ProjectIconKeys[i];
            }

            string[] oldGlyphs = new string[]
            {
                "\uE8B7", "\uE8A5", "\uE8A7", "\uE8D2", "\uE80F", "\uE909",
                "\uE734", "\uE71D", "\uE77B", "\uE8D4", "\uE80C", "\uE8B9"
            };
            for (int i = 0; i < oldGlyphs.Length; i++)
            {
                if (String.Equals(value, oldGlyphs[i], StringComparison.Ordinal))
                    return ProjectIconKeys[i];
            }

            return "folder";
        }

        private string GetProjectIcon(StorageFolder folder)
        {
            object value = ReadSetting("Yumant_ProjectIcon_" + GetProjectSettingsKey(folder));
            string key = NormalizeProjectIconKey(value == null ? null : value.ToString());

            // Однократно переводим старое значение на новый формат хранения.
            if (value == null || !String.Equals(value.ToString(), key, StringComparison.OrdinalIgnoreCase))
                SaveProjectIcon(folder, key);

            return key;
        }

        private void SaveProjectIcon(StorageFolder folder, string value)
        {
            SaveSetting("Yumant_ProjectIcon_" + GetProjectSettingsKey(folder), NormalizeProjectIconKey(value));
        }

        private Image CreateProjectIconImage(string iconKey, double size)
        {
            string safeKey = NormalizeProjectIconKey(iconKey);
            Image image = new Image
            {
                Width = size,
                Height = size,
                Stretch = Windows.UI.Xaml.Media.Stretch.Uniform,
                Source = new BitmapImage(new Uri("ms-appx:///Assets/ProjectIcons/" + safeKey + ".png"))
            };
            return image;
        }

        private string GetFileType(StorageFile file)
        {
            if (file == null) return String.Empty;
            object value = ReadSetting("Yumant_FileType_" + FileGoalSettings.GetKey(file));
            return value == null ? String.Empty : value.ToString();
        }

        private void SaveFileType(StorageFile file, string value)
        {
            if (file != null) SaveSetting("Yumant_FileType_" + FileGoalSettings.GetKey(file), value ?? String.Empty);
        }

        private string GetProjectFileOrderKey(StorageFolder folder)
        {
            return "Yumant_ProjectFileOrder_" + GetProjectSettingsKey(folder);
        }

        private string GetProjectNotesItemOrderKey(StorageFolder folder)
        {
            return "Yumant_ProjectNotesItemOrder_" + GetProjectSettingsKey(folder);
        }

        private string GetProjectFoldersOrderKey(StorageFolder folder)
        {
            return "Yumant_ProjectFoldersOrder_" + GetProjectSettingsKey(folder);
        }

        private string GetExplorerItemPath(object item)
        {
            StorageFile file = item as StorageFile;
            if (file != null) return file.Path;
            StorageFolder folder = item as StorageFolder;
            if (folder != null) return folder.Path;
            return null;
        }

        private List<object> ApplyExplorerItemOrder(List<object> items, string settingKey)
        {
            if (items == null) return new List<object>();
            List<string> savedOrder = new List<string>();
            object saved = ReadSetting(settingKey);
            if (saved != null)
            {
                foreach (string value in saved.ToString().Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    try
                    {
                        byte[] bytes = Convert.FromBase64String(value);
                        savedOrder.Add(Encoding.UTF8.GetString(bytes, 0, bytes.Length));
                    }
                    catch { }
                }
            }

            return items.Select((item, index) => new
            {
                Item = item,
                OriginalIndex = index,
                SavedIndex = savedOrder.FindIndex(path => String.Equals(path, GetExplorerItemPath(item), StringComparison.OrdinalIgnoreCase))
            })
            .OrderBy(value => value.SavedIndex >= 0 ? value.SavedIndex : savedOrder.Count + value.OriginalIndex)
            .ThenBy(value => value.OriginalIndex)
            .Select(value => value.Item)
            .ToList();
        }

        private bool IsExplorerItemContainer(FrameworkElement element)
        {
            return element != null && (element.Tag is StorageFile || element.Tag is StorageFolder);
        }

        private void SaveExplorerItemOrder(StackPanel parent, string settingKey)
        {
            if (parent == null || String.IsNullOrEmpty(settingKey)) return;
            List<string> paths = new List<string>();
            foreach (UIElement child in parent.Children)
            {
                FrameworkElement item = child as FrameworkElement;
                if (item == null || !IsExplorerItemContainer(item)) continue;
                string path = GetExplorerItemPath(item.Tag);
                if (!String.IsNullOrEmpty(path))
                    paths.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(path)));
            }
            SaveSetting(settingKey, String.Join("|", paths.ToArray()));
        }

        private Border CreateExplorerCardSurface(object tag, UIElement content)
        {
            Border surface = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Tag = tag,
                Child = content,
                RequestedTheme = ElementTheme.Dark,
                IsTapEnabled = true
            };

            string accessibleName = String.Empty;
            StorageFile file = tag as StorageFile;
            StorageFolder folder = tag as StorageFolder;
            if (file != null) accessibleName = file.Name;
            else if (folder != null) accessibleName = folder.Name;
            if (!String.IsNullOrEmpty(accessibleName))
            {
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(surface, accessibleName);
                ToolTipService.SetToolTip(surface, accessibleName);
            }
            return surface;
        }

        private void ApplyExplorerListTransitions(StackPanel panel)
        {
            if (panel == null) return;
            TransitionCollection transitions = new TransitionCollection();
            transitions.Add(new EntranceThemeTransition
            {
                FromVerticalOffset = 10,
                IsStaggeringEnabled = false
            });
            transitions.Add(new RepositionThemeTransition());
            panel.ChildrenTransitions = transitions;
        }

        private Border CreateExplorerDragHandle(StackPanel parent, StackPanel item, string settingKey)
        {
            Border handle = new Border
            {
                Width = 32,
                Height = 38,
                Margin = new Thickness(0, 0, 8, 0),
                Background = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "⋮⋮",
                    FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI Symbol"),
                    FontSize = 21,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 125, 132, 143)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            handle.Tag = new ExplorerDragRequest { Parent = parent, Item = item, OrderKey = settingKey };
            handle.PointerPressed += ExplorerDragHandle_PointerPressed;
            handle.PointerMoved += ExplorerDragHandle_PointerMoved;
            handle.PointerReleased += ExplorerDragHandle_PointerReleased;
            handle.PointerCaptureLost += ExplorerDragHandle_PointerCaptureLost;
            return handle;
        }

        private void ExplorerDragHandle_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            FrameworkElement handle = sender as FrameworkElement;
            ExplorerDragRequest request = handle == null ? null : handle.Tag as ExplorerDragRequest;
            if (request == null || request.Parent == null || request.Item == null) return;

            if (activeExplorerDrag != null)
                FinishExplorerDrag(false);

            Point position = e.GetCurrentPoint(request.Parent).Position;
            activeExplorerDrag = new ExplorerDragState
            {
                Handle = sender as UIElement,
                Parent = request.Parent,
                Item = request.Item,
                OrderKey = request.OrderKey,
                PointerId = e.Pointer.PointerId,
                StartY = position.Y,
                TargetIndex = request.Parent.Children.IndexOf(request.Item),
                IsDragging = false
            };

            if (!((UIElement)sender).CapturePointer(e.Pointer))
                activeExplorerDrag = null;
            e.Handled = true;
        }

        private void ExplorerDragHandle_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            ExplorerDragState state = activeExplorerDrag;
            if (state == null || state.Handle != sender || state.PointerId != e.Pointer.PointerId) return;

            Point position = e.GetCurrentPoint(state.Parent).Position;
            if (!state.IsDragging)
            {
                if (Math.Abs(position.Y - state.StartY) < 8) return;
                state.IsDragging = true;
                state.Item.Opacity = 0.62;
                state.Translation = new TranslateTransform();
                state.Item.RenderTransform = state.Translation;
            }

            // Во время движения визуально перемещаем строку трансформацией,
            // не удаляя её из visual tree: так Pointer Capture не теряется на RT.
            state.Translation.Y = position.Y - state.StartY;

            int insertIndex = state.Parent.Children.Count;
            for (int i = 0; i < state.Parent.Children.Count; i++)
            {
                FrameworkElement sibling = state.Parent.Children[i] as FrameworkElement;
                if (sibling == null || sibling == state.Item || !IsExplorerItemContainer(sibling)) continue;

                try
                {
                    Point top = sibling.TransformToVisual(state.Parent).TransformPoint(new Point(0, 0));
                    double center = top.Y + sibling.ActualHeight / 2.0;
                    if (position.Y < center)
                    {
                        insertIndex = i;
                        break;
                    }
                }
                catch { }
            }
            state.TargetIndex = insertIndex;
            e.Handled = true;
        }

        private void ExplorerDragHandle_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            ExplorerDragState state = activeExplorerDrag;
            if (state == null || state.Handle != sender || state.PointerId != e.Pointer.PointerId) return;
            FinishExplorerDrag(true);
            try { ((UIElement)sender).ReleasePointerCapture(e.Pointer); } catch { }
            e.Handled = true;
        }

        private void ExplorerDragHandle_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            ExplorerDragState state = activeExplorerDrag;
            if (state == null || state.Handle != sender) return;
            FinishExplorerDrag(true);
        }

        private void FinishExplorerDrag(bool saveOrder)
        {
            ExplorerDragState state = activeExplorerDrag;
            if (state == null) return;
            activeExplorerDrag = null;
            if (state.Item != null)
            {
                state.Item.Opacity = 1.0;
                state.Item.RenderTransform = null;
            }
            if (state.IsDragging)
            {
                int oldIndex = state.Parent.Children.IndexOf(state.Item);
                if (oldIndex >= 0)
                {
                    int targetIndex = state.TargetIndex;
                    state.Parent.Children.RemoveAt(oldIndex);
                    if (targetIndex > oldIndex) targetIndex--;
                    if (targetIndex < 0) targetIndex = 0;
                    if (targetIndex > state.Parent.Children.Count) targetIndex = state.Parent.Children.Count;
                    state.Parent.Children.Insert(targetIndex, state.Item);
                }
                if (saveOrder)
                    SaveExplorerItemOrder(state.Parent, state.OrderKey);
            }
        }



        private List<StorageFile> ApplyProjectFileOrder(StorageFolder folder, List<StorageFile> files)
        {
            if (folder == null || files == null) return files ?? new List<StorageFile>();
            object saved = ReadSetting(GetProjectFileOrderKey(folder));
            List<string> order = new List<string>();
            if (saved != null)
            {
                foreach (string item in saved.ToString().Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    try
                    {
                        byte[] bytes = Convert.FromBase64String(item);
                        order.Add(Encoding.UTF8.GetString(bytes, 0, bytes.Length));
                    }
                    catch { }
                }
            }
            return files.OrderBy(f =>
            {
                int index = order.FindIndex(p => String.Equals(p, f.Path, StringComparison.OrdinalIgnoreCase));
                return index < 0 ? Int32.MaxValue : index;
            }).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }


        private bool IsSupportedProjectFile(StorageFile file)
        {
            if (file == null) return false;
            string ext = file.FileType.ToLowerInvariant();
            return ext == ".md" || ext == ".txt" || ext == ".markdown";
        }

        private void ProjectCard_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            FrameworkElement target = sender as FrameworkElement;
            StorageFolder folder = target == null ? null : target.Tag as StorageFolder;
            if (folder == null) return;
            bool isRoot = projectsFolder != null &&
                String.Equals(folder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase);
            e.Handled = true;

            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem createFile = new MenuFlyoutItem { Text = YumantLocalization.T("Создать файл") };

            MetroInteractionEffects.SetIsEnabled(createFile, true);
            createFile.Click += async (s, args) => await CreateProjectFileAsync(folder);
            menu.Items.Add(createFile);

            if (!isRoot)
            {
                MenuFlyoutItem createFolder = new MenuFlyoutItem { Text = YumantLocalization.T("Создать папку внутри") };

                MetroInteractionEffects.SetIsEnabled(createFolder, true);
                createFolder.Click += async (s, args) => await CreateProjectSubfolderAsync(folder);
                menu.Items.Add(createFolder);
                MenuFlyoutItem rename = new MenuFlyoutItem { Text = YumantLocalization.T("Переименовать") };

                MetroInteractionEffects.SetIsEnabled(rename, true);
                rename.Click += async (s, args) => await RenameProjectFolderAsync(folder);
                menu.Items.Add(rename);
                MenuFlyoutItem goal = new MenuFlyoutItem { Text = YumantLocalization.T("Цель") };

                MetroInteractionEffects.SetIsEnabled(goal, true);
                goal.Click += async (s, args) => await SetProjectGoalAsync(folder);
                menu.Items.Add(goal);

                MenuFlyoutItem export = new MenuFlyoutItem { Text = YumantLocalization.T("Экспорт") };


                MetroInteractionEffects.SetIsEnabled(export, true);
                export.Click += async (s, args) => await ShowProjectExportOptionsAsync(folder);
                menu.Items.Add(export);

                MenuFlyoutItem properties = new MenuFlyoutItem { Text = YumantLocalization.T("Описание и значок") };


                MetroInteractionEffects.SetIsEnabled(properties, true);
                properties.Click += async (s, args) =>
                {
                    await EditProjectMetadataAsync(folder);
                    if (currentProjectFolder != null)
                        await ShowProjectChaptersAsync(currentProjectFolder);
                    else
                        await RefreshProjectsFromCacheAsync(null);
                };
                menu.Items.Add(properties);

                MenuFlyoutItem delete = new MenuFlyoutItem { Text = YumantLocalization.T("Удалить папку") };


                MetroInteractionEffects.SetIsEnabled(delete, true);
                delete.Click += async (s, args) => await DeleteProjectFolderAsync(folder);
                menu.Items.Add(delete);
            }
            ApplyHomeThemeToMenuFlyout(menu);
            menu.ShowAt(target);
        }

        private async void ProjectDetails_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            StorageFolder folder = element == null ? null : element.Tag as StorageFolder;
            if (folder != null) await ShowProjectChaptersAsync(folder);
        }

        private async Task SetProjectGoalAsync(StorageFolder folder)
        {
            if (folder == null) return;
            int currentGoal = GetProjectGoal(folder);
            string initial = currentGoal > 0 ? currentGoal.ToString() : String.Empty;
            string value = await ShowTextInputAsync("Цель проекта", "Количество слов (0 — без цели)", "Сохранить", initial);
            if (value == null) return;
            int goal = 0;
            if (!String.IsNullOrWhiteSpace(value) && (!Int32.TryParse(value.Trim(), out goal) || goal < 0))
            {
                await ShowMessageAsync("Введи целое неотрицательное число. 0 отключает цель.");
                return;
            }
            if (goal != currentGoal)
            {
                SaveProjectGoal(folder, goal);
                SaveProjectNotifiedGoal(folder, 0);
            }
            if (currentProjectFolder != null)
                await ShowProjectChaptersAsync(currentProjectFolder);
            else
                await RefreshProjectsFromCacheAsync(null);
            var ignored = UpdateAppTileAsync(null);
        }

        private async Task ShowProjectExportOptionsAsync(StorageFolder folder)
        {
            if (folder == null) return;
            ComboBox format = new ComboBox { MinWidth = 230, Height = 40 };
            format.Items.Add(new ComboBoxItem { Content = YumantLocalization.T("Текстовый файл (.txt)"), Tag = "txt" });
            format.Items.Add(new ComboBoxItem { Content = YumantLocalization.T("Документ Word (.docx)"), Tag = "docx" });
            format.SelectedIndex = 0;
            bool accepted = await ShowCompatDialogAsync("Экспорт проекта", format, "Продолжить", "Отмена");
            if (!accepted) return;
            ComboBoxItem selectedFormat = format.SelectedItem as ComboBoxItem;
            bool asDocx = selectedFormat != null && String.Equals(selectedFormat.Tag as string, "docx", StringComparison.OrdinalIgnoreCase);
            await ExportProjectTextAsync(folder, asDocx);
        }

        private async Task CreateProjectFileAsync(StorageFolder projectFolder)
        {
            if (projectFolder == null) return;
            string name = await ShowTextInputAsync("Создать файл", "Название файла");
            if (name == null) return;
            name = name.Trim();
            if (String.IsNullOrWhiteSpace(name)) { await ShowMessageAsync("Введи название файла."); return; }
            if (!IsValidStorageName(name)) { await ShowMessageAsync("Название содержит недопустимые символы."); return; }
            if (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase))
                name = System.IO.Path.GetFileNameWithoutExtension(name) + ".md";
            else
                name += ".md";

            string createFileError = null;
            try
            {
                StorageFile file = await projectFolder.CreateFileAsync(name, CreationCollisionOption.FailIfExists);
                await RegisterProjectFileInCacheAsync(projectFolder, file);
                if (currentProjectFolder != null)
                    await NavigateToProjectBrowseFolderAsync(projectFolder);
                else
                    await RefreshProjectsFromCacheAsync(null);
                await OpenEditorAsync(file);
            }
            catch (Exception ex)
            {
                createFileError = "Не удалось создать файл. Возможно, имя уже занято.\n\n" + ex.Message;
            }
            if (createFileError != null)
                await ShowMessageAsync(createFileError);
        }

        private async Task CreateProjectSubfolderAsync(StorageFolder parentFolder)
        {
            if (parentFolder == null) return;
            string name = await ShowTextInputAsync("Новая папка", "Название папки");
            if (name == null) return;
            name = name.Trim();
            if (String.IsNullOrWhiteSpace(name) || !IsValidStorageName(name))
            {
                await ShowMessageAsync("Укажи допустимое название папки.");
                return;
            }

            string errorMessage = null;
            try
            {
                await parentFolder.CreateFolderAsync(name, CreationCollisionOption.FailIfExists);
                projectFilesByFolder.Remove(currentProjectFolder == null ? String.Empty : currentProjectFolder.Path);
                await SaveProjectFilesIndexAsync();
                if (currentProjectFolder != null)
                    await NavigateToProjectBrowseFolderAsync(parentFolder);
                else
                    await RefreshProjectsFromCacheAsync(null);
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось создать папку: " + ex.Message;
            }
            if (!String.IsNullOrEmpty(errorMessage))
                await ShowMessageAsync(errorMessage);
        }

        private async Task DeleteProjectFolderAsync(StorageFolder folder)
        {
            if (folder == null || projectsFolder == null || String.Equals(folder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase)) return;
            MessageDialog confirm = new MessageDialog(YumantLocalization.T("Удалить папку «") + folder.Name + YumantLocalization.T("» вместе со всеми вложенными файлами и папками?"));
            confirm.Commands.Add(new UICommand(YumantLocalization.T("Удалить")));
            confirm.Commands.Add(new UICommand(YumantLocalization.T("Отмена")));
            confirm.DefaultCommandIndex = 1;
            confirm.CancelCommandIndex = 1;
            IUICommand choice = await confirm.ShowAsync();
            if (choice == null || choice.Label != YumantLocalization.T("Удалить")) return;

            string deletedPath = folder.Path.TrimEnd('\\', '/');
            string prefix = deletedPath + (deletedPath.IndexOf('\\') >= 0 ? "\\" : "/");
            StorageFolder parent = null;
            try { parent = await folder.GetParentAsync(); } catch { }
            string errorMessage = null;
            try
            {
                await folder.DeleteAsync(StorageDeleteOption.PermanentDelete);
                string[] folderKeys = projectFilesByFolder.Keys.Where(k =>
                    String.Equals(k, deletedPath, StringComparison.OrdinalIgnoreCase) ||
                    k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (string key in folderKeys) projectFilesByFolder.Remove(key);
                projectRootFilesCache.RemoveAll(f => f != null &&
                    (String.Equals(f.Path, deletedPath, StringComparison.OrdinalIgnoreCase) || f.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
                string[] projectKeys = projectFolderCache.Where(pair =>
                    String.Equals(pair.Value.Path, deletedPath, StringComparison.OrdinalIgnoreCase) ||
                    pair.Value.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray();
                foreach (string key in projectKeys) projectFolderCache.Remove(key);
                YumantCache.RemovePathTree(deletedPath);
                await YumantCache.SaveAsync();
                await SaveProjectFolderIndexAsync();
                await SaveProjectFilesIndexAsync();

                bool selectedProjectDeleted = currentProjectFolder != null &&
                    (String.Equals(currentProjectFolder.Path.TrimEnd('\\', '/'), deletedPath, StringComparison.OrdinalIgnoreCase) ||
                     currentProjectFolder.Path.TrimEnd('\\', '/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                bool browseDeleted = currentProjectBrowseFolder != null &&
                    (String.Equals(currentProjectBrowseFolder.Path.TrimEnd('\\', '/'), deletedPath, StringComparison.OrdinalIgnoreCase) ||
                     currentProjectBrowseFolder.Path.TrimEnd('\\', '/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

                if (selectedProjectDeleted)
                {
                    currentProjectFolder = null;
                    currentProjectBrowseFolder = null;
                    projectBrowseFolderStack.Clear();
                    await RefreshProjectsFromCacheAsync(null);
                }
                else if (currentProjectFolder != null && browseDeleted && parent != null)
                {
                    await NavigateToProjectBrowseFolderAsync(parent);
                }
                else if (currentProjectFolder != null)
                {
                    await ShowProjectChaptersAsync(currentProjectFolder);
                }
                else
                {
                    await RefreshProjectsFromCacheAsync(null);
                }
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось удалить папку: " + ex.Message;
            }
            if (!String.IsNullOrEmpty(errorMessage))
                await ShowMessageAsync(errorMessage);
        }

        private Task EditProjectMetadataAsync(StorageFolder folder)
        {
            return EditFolderMetadataAsync(folder, true);
        }

        private async Task EditFolderMetadataAsync(StorageFolder folder, bool includeProjectType)
        {
            if (folder == null) return;

            Popup popup = new Popup();
            Border border = new Border
            {
                Width = 420,
                Padding = new Thickness(20),
                Background = new SolidColorBrush(Color.FromArgb(255, 39, 42, 48)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 75, 80, 90)),
                BorderThickness = new Thickness(1)
            };
            StackPanel panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = YumantLocalization.T(includeProjectType ? "Папка проекта" : "Папка заметок"),
                FontSize = 21,
                Foreground = new SolidColorBrush(Colors.White),
                Margin = new Thickness(0, 0, 0, 14)
            });
            panel.Children.Add(new TextBlock
            {
                Text = YumantLocalization.T("Описание"),
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 190, 196, 205)),
                Margin = new Thickness(0, 0, 0, 5)
            });
            TextBox description = new TextBox
            {
                Text = GetProjectDescription(folder),
                PlaceholderText = YumantLocalization.T(includeProjectType ? "Что хранится в этом проекте…" : "Что хранится в этой папке заметок…"),
                FontSize = 14,
                AcceptsReturn = true,
                Height = 88,
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(description);

            TextBox type = null;
            if (includeProjectType)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = YumantLocalization.T("Тип проекта"),
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 190, 196, 205)),
                    Margin = new Thickness(0, 12, 0, 5)
                });
                type = new TextBox
                {
                    Text = GetProjectType(folder),
                    PlaceholderText = YumantLocalization.T("Например: роман, исследование, работа"),
                    FontSize = 14
                };
                panel.Children.Add(type);
            }

            panel.Children.Add(new TextBlock
            {
                Text = YumantLocalization.T("Значок"),
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 190, 196, 205)),
                Margin = new Thickness(0, 12, 0, 5)
            });

            ComboBox icon = new ComboBox { Height = 42, MinWidth = 250 };
            string[] labels = new string[]
            {
                "Папка", "Документ", "Книга", "Календарь", "Мир", "Контакт", "Место", "Избранное", "Профиль", "Список", "Заметка", "Ссылка", "Музыка", "Код", "Фото", "Кино", "Работа", "Личное", "Дом", "Идеи", "Путешествия", "Наука", "Инструменты", "Цели", "Игры", "Кулинария", "Письмо", "Финансы", "Архив", "Аналитика", "Общение", "Облако", "Важное", "Концепция", "Подарки", "Запуск", "Ноутбук", "Наушники", "Искусство", "Самолёт", "Образование", "Микроскоп", "Газета", "База данных", "Калькулятор", "Защита", "Головоломка", "Горы", "Кофе", "Языки", "Посылка", "Награда"
            };
            for (int i = 0; i < ProjectIconKeys.Length; i++)
            {
                StackPanel iconItem = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Image preview = CreateProjectIconImage(ProjectIconKeys[i], 27);
                preview.Margin = new Thickness(0, 0, 11, 0);
                iconItem.Children.Add(preview);
                iconItem.Children.Add(new TextBlock
                {
                    Text = labels[i],
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 14
                });
                icon.Items.Add(new ComboBoxItem
                {
                    Content = iconItem,
                    Tag = ProjectIconKeys[i],
                    Height = 38
                });
            }
            string currentIcon = GetProjectIcon(folder);
            for (int i = 0; i < icon.Items.Count; i++)
            {
                ComboBoxItem item = icon.Items[i] as ComboBoxItem;
                if (item != null && String.Equals(item.Tag as string, currentIcon, StringComparison.OrdinalIgnoreCase))
                {
                    icon.SelectedIndex = i;
                    break;
                }
            }
            if (icon.SelectedIndex < 0) icon.SelectedIndex = 0;
            panel.Children.Add(icon);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            AppBarButton cancel = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                IsCompact = true,
                Label = YumantLocalization.T("Отмена"),
                Icon = new SymbolIcon(Symbol.Cancel),
                Margin = new Thickness(0, 0, 8, 0),
            };
            ToolTipService.SetToolTip(cancel, YumantLocalization.T("Отмена"));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(cancel, YumantLocalization.T("Отмена"));
            AppBarButton save = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                IsCompact = true,
                Label = YumantLocalization.T("Сохранить"),
                Icon = new SymbolIcon(Symbol.Save),
                Foreground = GetAccentBrush(),
            };
            ToolTipService.SetToolTip(save, YumantLocalization.T("Сохранить"));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(save, YumantLocalization.T("Сохранить"));
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            panel.Children.Add(buttons);
            border.Child = panel;
            popup.Child = border;

            Windows.Foundation.Rect bounds = Window.Current.Bounds;
            popup.HorizontalOffset = Math.Max(0, (bounds.Width - 420) / 2);
            popup.VerticalOffset = Math.Max(0, (bounds.Height - Math.Min(bounds.Height - 32, 560)) / 2);

            TaskCompletionSource<bool> done = new TaskCompletionSource<bool>();
            cancel.Click += delegate
            {
                done.TrySetResult(false);
                popup.IsOpen = false;
            };
            save.Click += delegate
            {
                if (includeProjectType && type != null)
                    SaveProjectType(folder, type.Text.Trim());
                SaveProjectDescription(folder, description.Text.Trim());
                ComboBoxItem chosen = icon.SelectedItem as ComboBoxItem;
                SaveProjectIcon(folder, chosen == null ? "folder" : chosen.Tag.ToString());
                done.TrySetResult(true);
                popup.IsOpen = false;
            };

            ApplyHomeThemeToPopup(popup.Child as DependencyObject);
            popup.IsOpen = true;
            await done.Task;
        }

        private void FileCard_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            FrameworkElement target = sender as FrameworkElement;
            StorageFile file = target == null ? null : target.Tag as StorageFile;
            if (file == null) return;
            e.Handled = true;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem fileType = new MenuFlyoutItem { Text = YumantLocalization.T("Тип файла") };

            MetroInteractionEffects.SetIsEnabled(fileType, true);
            fileType.Click += async (s, args) =>
            {
                string type = await ShowTextInputAsync("Тип файла", "Например: глава, черновик, персонаж", "Сохранить", GetFileType(file));
                if (type == null) return;
                SaveFileType(file, type.Trim());
                if (currentProjectFolder != null) await ShowProjectChaptersAsync(currentProjectFolder);
            };
            MenuFlyoutItem goal = new MenuFlyoutItem { Text = YumantLocalization.T("Цель") };

            MetroInteractionEffects.SetIsEnabled(goal, true);
            goal.Click += async (s, args) => await SetFileGoalForContextAsync(file);
            MenuFlyoutItem delete = new MenuFlyoutItem { Text = YumantLocalization.T("Удалить файл") };

            MetroInteractionEffects.SetIsEnabled(delete, true);
            delete.Click += async (s, args) => await DeleteProjectFileAsync(file);
            MenuFlyoutItem rename = new MenuFlyoutItem { Text = YumantLocalization.T("Переименовать") };

            MetroInteractionEffects.SetIsEnabled(rename, true);
            rename.Click += async (s, args) => await RenameProjectFileAsync(file);
            menu.Items.Add(fileType);
            menu.Items.Add(goal);
            menu.Items.Add(rename);
            menu.Items.Add(delete);
            ApplyHomeThemeToMenuFlyout(menu);
            menu.ShowAt(target);
        }

        private async Task SetFileGoalForContextAsync(StorageFile file)
        {
            if (file == null) return;
            int currentGoal = GetFileGoal(file);
            string initial = currentGoal > 0 ? currentGoal.ToString() : String.Empty;
            string input = await ShowTextInputAsync("Цель файла «" + System.IO.Path.GetFileNameWithoutExtension(file.Name) + "»", "Слов (0 — без цели)", "Сохранить", initial);
            if (input == null) return;
            int goal = 0;
            if (!String.IsNullOrWhiteSpace(input) && (!Int32.TryParse(input.Trim(), out goal) || goal < 0))
            {
                await ShowMessageAsync("Введи целое неотрицательное число. 0 отключает цель.");
                return;
            }
            SaveFileGoal(file, goal);
            if (currentProjectFolder != null) await ShowProjectChaptersAsync(currentProjectFolder);
        }

        private async Task DeleteProjectFileAsync(StorageFile file)
        {
            if (file == null) return;
            MessageDialog confirm = new MessageDialog(YumantLocalization.T("Удалить файл «") + file.Name + YumantLocalization.T("»?"));
            confirm.Commands.Add(new UICommand(YumantLocalization.T("Удалить")));
            confirm.Commands.Add(new UICommand(YumantLocalization.T("Отмена")));
            confirm.DefaultCommandIndex = 1;
            confirm.CancelCommandIndex = 1;
            IUICommand choice = await confirm.ShowAsync();
            if (choice == null || choice.Label != YumantLocalization.T("Удалить")) return;
            string errorMessage = null;
            try
            {
                string path = file.Path;
                await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
                YumantCache.Remove(path);
                foreach (List<StorageFile> cachedFiles in projectFilesByFolder.Values)
                    cachedFiles.RemoveAll(f => f != null && String.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
                projectRootFilesCache.RemoveAll(f => f != null && String.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
                await YumantCache.SaveAsync();
                await SaveProjectFilesIndexAsync();
                if (currentProjectFolder != null) await ShowProjectChaptersAsync(currentProjectFolder);
                else await RefreshProjectsFromCacheAsync(null);
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось удалить файл: " + ex.Message;
            }

            if (!String.IsNullOrEmpty(errorMessage))
                await ShowMessageAsync(errorMessage);
        }

        private string StripMarkdownFormatting(string text)
        {
            if (String.IsNullOrEmpty(text)) return String.Empty;
            string value = text.Replace("\r\n", "\n").Replace("\r", "\n");

            // Убираем только разметку, сохраняя текст, переносы строк и содержимое кода.
            value = Regex.Replace(value, @"^\s*```[^\n]*\n?", String.Empty, RegexOptions.Multiline);
            value = Regex.Replace(value, @"^\s{0,3}#{1,6}\s+", String.Empty, RegexOptions.Multiline);
            value = Regex.Replace(value, @"^\s*>\s?", String.Empty, RegexOptions.Multiline);
            value = Regex.Replace(value, @"^\s*[-+*]\s+", "", RegexOptions.Multiline);
            value = Regex.Replace(value, @"^\s*\d+[.)]\s+", "", RegexOptions.Multiline);
            value = Regex.Replace(value, @"!\[([^\]]*)\]\([^)]*\)", "$1");
            value = Regex.Replace(value, @"\[([^\]]+)\]\([^)]*\)", "$1");
            value = Regex.Replace(value, @"\[\[([^\]|#]+)(?:#[^\]|]+)?(?:\|([^\]]+))?\]\]", delegate(Match match)
            {
                return match.Groups[2].Success ? match.Groups[2].Value : match.Groups[1].Value;
            });
            value = Regex.Replace(value, @"`([^`]+)`", "$1");
            value = Regex.Replace(value, @"(^|[^\\])\*\*(.+?)\*\*(?=$|[^\\])", "$1$2");
            value = Regex.Replace(value, @"(^|[^\\])__(.+?)__(?=$|[^\\])", "$1$2");
            value = Regex.Replace(value, @"(^|[^\\])[\*_](.+?)[\*_](?=$|[^\\])", "$1$2");
            value = Regex.Replace(value, @"~~(.+?)~~", "$1");
            value = Regex.Replace(value, @"<[^>]+>", String.Empty);
            value = Regex.Replace(value, @"[ \t]+\n", "\n");
            return value.Trim();
        }

        private async Task ExportProjectTextAsync(StorageFolder folder, bool asDocx)
        {
            if (folder == null) return;
            List<StorageFile> files = await GetSupportedFilesRecursiveAsync(folder);
            files = ApplyProjectFileOrder(folder, files);

            if (!asDocx)
            {
                StringBuilder textExport = new StringBuilder();
                foreach (StorageFile file in files)
                {
                    try
                    {
                        string raw = await FileIO.ReadTextAsync(file);
                        string plain = StripMarkdownFormatting(raw);
                        string normalized = plain.Replace("\r\n", "\n").Replace("\r", "\n");
                        string[] paragraphs = Regex.Split(normalized, @"\n\s*\n");
                        List<string> cleanParagraphs = paragraphs.Select(value => Regex.Replace(value, @"\s*\n\s*", " ").Trim())
                            .Where(value => value.Length > 0).ToList();
                        textExport.AppendLine(System.IO.Path.GetFileNameWithoutExtension(file.Name));
                        textExport.AppendLine();
                        textExport.Append(String.Join(Environment.NewLine + Environment.NewLine, cleanParagraphs.ToArray()));
                        textExport.AppendLine();
                        textExport.AppendLine();
                        textExport.AppendLine(new String('-', 60));
                        textExport.AppendLine();
                    }
                    catch { }
                }
                FileSavePicker picker = new FileSavePicker();
                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.SuggestedFileName = folder.Name + "_export";
                picker.FileTypeChoices.Add(YumantLocalization.T("Текстовый файл"), new List<string> { ".txt" });
                StorageFile output = await picker.PickSaveFileAsync();
                if (output != null) await FileIO.WriteTextAsync(output, textExport.ToString());
                return;
            }

            FileSavePicker docxPicker = new FileSavePicker();
            docxPicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            docxPicker.SuggestedFileName = folder.Name + "_export";
            docxPicker.FileTypeChoices.Add(YumantLocalization.T("Документ Word"), new List<string> { ".docx" });
            StorageFile docxFile = await docxPicker.PickSaveFileAsync();
            if (docxFile == null) return;

            string exportErrorMessage = null;
            try
            {
                string contentXml =
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                    "</Types>";
                string relsXml =
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                    "</Relationships>";
                StringBuilder documentXml = new StringBuilder();
                documentXml.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                documentXml.Append("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>");

                foreach (StorageFile file in files)
                {
                    string raw;
                    try { raw = await FileIO.ReadTextAsync(file); }
                    catch { continue; }
                    AppendDocxParagraph(documentXml, System.IO.Path.GetFileNameWithoutExtension(file.Name), 1);
                    string normalized = raw.Replace("\r\n", "\n").Replace("\r", "\n");
                    string[] lines = normalized.Split('\n');
                    StringBuilder paragraph = new StringBuilder();
                    foreach (string sourceLine in lines)
                    {
                        string line = sourceLine.Trim();
                        if (String.IsNullOrWhiteSpace(line))
                        {
                            if (paragraph.Length > 0)
                            {
                                AppendDocxParagraph(documentXml, StripMarkdownFormatting(paragraph.ToString()), 0);
                                paragraph.Length = 0;
                            }
                            continue;
                        }
                        Match heading = Regex.Match(line, @"^(#{1,6})\s+(.+)$");
                        if (heading.Success)
                        {
                            if (paragraph.Length > 0)
                            {
                                AppendDocxParagraph(documentXml, StripMarkdownFormatting(paragraph.ToString()), 0);
                                paragraph.Length = 0;
                            }
                            AppendDocxParagraph(documentXml, StripMarkdownFormatting(heading.Groups[2].Value), heading.Groups[1].Length + 1);
                        }
                        else
                        {
                            if (paragraph.Length > 0) paragraph.Append(' ');
                            paragraph.Append(line);
                        }
                    }
                    if (paragraph.Length > 0) AppendDocxParagraph(documentXml, StripMarkdownFormatting(paragraph.ToString()), 0);
                }

                // A4; novel manuscript layout: Times New Roman 14 pt, 1.5 spacing,
                // first-line indent 1.25 cm, 3 cm left / 1.5 cm right margins.
                documentXml.Append("<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"850\" w:bottom=\"1134\" w:left=\"1701\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr>");
                documentXml.Append("</w:body></w:document>");

                List<DocxZipPart> parts = new List<DocxZipPart>();
                parts.Add(CreateDocxZipPart("[Content_Types].xml", contentXml));
                parts.Add(CreateDocxZipPart("_rels/.rels", relsXml));
                parts.Add(CreateDocxZipPart("word/document.xml", documentXml.ToString()));
                byte[] packageBytes = BuildStoredZip(parts);
                using (Stream output = await docxFile.OpenStreamForWriteAsync())
                {
                    output.SetLength(0);
                    output.Position = 0;
                    output.Write(packageBytes, 0, packageBytes.Length);
                    await output.FlushAsync();
                }
            }
            catch (Exception ex) { exportErrorMessage = "Не удалось создать DOCX: " + ex.Message; }
            if (!String.IsNullOrEmpty(exportErrorMessage)) await ShowMessageAsync(exportErrorMessage);
        }

        private void AppendDocxParagraph(StringBuilder xml, string text, int headingLevel)
        {
            if (text == null) text = String.Empty;
            xml.Append("<w:p><w:pPr>");
            if (headingLevel > 0)
            {
                xml.Append("<w:keepNext/>");
                xml.Append("<w:spacing w:before=\"240\" w:after=\"120\"/>");
                xml.Append(headingLevel == 1 ? "<w:jc w:val=\"center\"/>" : "<w:jc w:val=\"left\"/>");
            }
            else
            {
                xml.Append("<w:spacing w:after=\"0\" w:line=\"360\" w:lineRule=\"auto\"/>");
                xml.Append("<w:ind w:firstLine=\"709\"/>");
                xml.Append("<w:jc w:val=\"both\"/>");
            }
            xml.Append("</w:pPr>");
            if (text.Length > 0)
            {
                int fontSize = headingLevel == 1 ? 32 : headingLevel == 2 ? 30 : headingLevel == 3 ? 28 :
                    headingLevel == 4 ? 26 : headingLevel == 5 ? 24 : headingLevel == 6 ? 22 : 20;
                xml.Append("<w:r><w:rPr><w:rFonts w:ascii=\"Times New Roman\" w:hAnsi=\"Times New Roman\" w:eastAsia=\"Times New Roman\"/>");
                if (headingLevel > 0) xml.Append("<w:b/>");
                xml.Append("<w:sz w:val=\"").Append(headingLevel > 0 ? fontSize.ToString() : "28").Append("\"/>");
                xml.Append("</w:rPr><w:t xml:space=\"preserve\">").Append(EscapeXmlText(text)).Append("</w:t></w:r>");
            }
            xml.Append("</w:p>");
        }

        private sealed class DocxZipPart
        {
            public string Name;
            public byte[] Data;
            public uint Crc;
            public uint Offset;
        }

        private DocxZipPart CreateDocxZipPart(string name, string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            return new DocxZipPart { Name = name, Data = data, Crc = CalculateCrc32(data), Offset = 0 };
        }

        private string EscapeXmlText(string value)
        {
            if (value == null) return String.Empty;
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private uint CalculateCrc32(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = 0; i < data.Length; i++)
            {
                crc ^= data[i];
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
            return ~crc;
        }

        private byte[] BuildStoredZip(List<DocxZipPart> parts)
        {
            using (MemoryStream memory = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(memory, Encoding.UTF8))
            {
                foreach (DocxZipPart part in parts)
                {
                    byte[] name = Encoding.UTF8.GetBytes(part.Name);
                    part.Offset = (uint)memory.Position;
                    writer.Write((uint)0x04034B50);
                    writer.Write((ushort)20);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0x0021);
                    writer.Write(part.Crc);
                    writer.Write((uint)part.Data.Length);
                    writer.Write((uint)part.Data.Length);
                    writer.Write((ushort)name.Length);
                    writer.Write((ushort)0);
                    writer.Write(name);
                    writer.Write(part.Data);
                }

                uint centralOffset = (uint)memory.Position;
                foreach (DocxZipPart part in parts)
                {
                    byte[] name = Encoding.UTF8.GetBytes(part.Name);
                    writer.Write((uint)0x02014B50);
                    writer.Write((ushort)20);
                    writer.Write((ushort)20);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0x0021);
                    writer.Write(part.Crc);
                    writer.Write((uint)part.Data.Length);
                    writer.Write((uint)part.Data.Length);
                    writer.Write((ushort)name.Length);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((uint)0);
                    writer.Write(part.Offset);
                    writer.Write(name);
                }
                uint centralSize = (uint)memory.Position - centralOffset;
                writer.Write((uint)0x06054B50);
                writer.Write((ushort)0);
                writer.Write((ushort)0);
                writer.Write((ushort)parts.Count);
                writer.Write((ushort)parts.Count);
                writer.Write(centralSize);
                writer.Write(centralOffset);
                writer.Write((ushort)0);
                writer.Flush();
                return memory.ToArray();
            }
        }

        private int GetProjectGoal(StorageFolder folder)
        {
            string key = GetProjectSettingsKey(folder);
            if (String.IsNullOrEmpty(key)) return 0;
            object value = ReadSetting("Yumant_ProjectGoal_" + key);
            int goal;
            if (value != null && Int32.TryParse(value.ToString(), out goal) && goal > 0) return goal;
            return 0;
        }

        private int GetProjectNotifiedGoal(StorageFolder folder)
        {
            string key = GetProjectSettingsKey(folder);
            if (String.IsNullOrEmpty(key)) return 0;
            object value = ReadSetting("Yumant_ProjectGoalNotified_" + key);
            int goal;
            if (value != null && Int32.TryParse(value.ToString(), out goal) && goal > 0) return goal;
            return 0;
        }

        private void SaveProjectGoal(StorageFolder folder, int goal)
        {
            string key = GetProjectSettingsKey(folder);
            if (String.IsNullOrEmpty(key)) return;
            SaveSetting("Yumant_ProjectGoal_" + key, goal);
        }

        private void SaveProjectNotifiedGoal(StorageFolder folder, int goal)
        {
            string key = GetProjectSettingsKey(folder);
            if (String.IsNullOrEmpty(key)) return;
            SaveSetting("Yumant_ProjectGoalNotified_" + key, goal);
        }

        private int GetFileGoal(StorageFile file)
        {
            return FileGoalSettings.Get(file);
        }

        private void SaveFileGoal(StorageFile file, int goal)
        {
            FileGoalSettings.Set(file, goal);
        }

        private async void SaveProjectGoalFromDetails_Click(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            TextBox input = button.Tag as TextBox;
            if (input == null) return;
            StorageFolder folder = input.Tag as StorageFolder;
            if (folder == null) return;

            int newGoal = 0;
            if (!String.IsNullOrWhiteSpace(input.Text))
            {
                if (!Int32.TryParse(input.Text.Trim(), out newGoal) || newGoal < 0)
                {
                    await ShowMessageAsync("Введи целое положительное число или 0 для отключения цели.");
                    return;
                }
            }

            int oldGoal = GetProjectGoal(folder);
            if (oldGoal != newGoal)
            {
                SaveProjectGoal(folder, newGoal);
                SaveProjectNotifiedGoal(folder, 0);
            }
            await ShowProjectChaptersAsync(folder);
            var ignored = UpdateAppTileAsync(null);
        }

        private async void SetFileGoal_Click(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            StorageFile file = button.Tag as StorageFile;
            if (file == null) return;
            if (currentProjectFolder == null) return;

            int currentGoal = GetFileGoal(file);

            string title = "Цель файла «" + System.IO.Path.GetFileNameWithoutExtension(file.Name) + "»";
            string placeholder = "Слов (0 — без цели)";
            string initial = currentGoal > 0 ? currentGoal.ToString() : "";

            string input = await ShowTextInputAsync(title, placeholder, "Сохранить", initial);
            if (input == null) return;

            input = input.Trim();
            int newGoal = 0;

            if (!String.IsNullOrWhiteSpace(input))
            {
                if (!Int32.TryParse(input, out newGoal) || newGoal < 0)
                {
                    await ShowMessageAsync("Введи целое положительное число или 0 для отключения цели.");
                    return;
                }
            }

            if (GetFileGoal(file) != newGoal)
            {
                SaveFileGoal(file, newGoal);
            }

            await ShowProjectChaptersAsync(currentProjectFolder);
        }

        private async Task ShowProjectGoalNotificationAsync(ProjectInfo project)
        {
            if (project == null || project.GoalWords <= 0 || project.WordCount < project.GoalWords) return;
            if (project.NotifiedGoal == project.GoalWords) return;

            Windows.UI.Popups.MessageDialog dialog =
                new Windows.UI.Popups.MessageDialog(
                    YumantLocalization.T("Поздравляем!") + "\n\n" + YumantLocalization.T("Проект «") + project.Name + YumantLocalization.T("» достиг цели!") + "\n\n" +
                    YumantLocalization.T("Написано слов: ") + project.WordCount.ToString() + "\n" + YumantLocalization.T("Цель: ") + project.GoalWords.ToString(),
                    YumantLocalization.T("Цель проекта достигнута"));
            await dialog.ShowAsync();
            SaveProjectNotifiedGoal(project.Folder, project.GoalWords);
        }

        private FrameworkElement CreateProgressCircle(double percentage, double size)
        {
            return CreateProgressCircle(
                percentage,
                size,
                GetAccentBrush(),
                new SolidColorBrush(Color.FromArgb(255, 65, 71, 81)),
                new SolidColorBrush(Color.FromArgb(255, 236, 236, 236)));
        }

        private FrameworkElement CreateProgressCircle(double percentage, double size,
            Brush progressBrush, Brush trackBrush, Brush textBrush)
        {
            if (percentage < 0) percentage = 0;
            if (percentage > 1) percentage = 1;

            Grid container = new Grid();
            container.Width = size;
            container.Height = size;

            double strokeThickness = Math.Max(4, size * 0.075);
            Ellipse bg = new Ellipse();
            bg.Stroke = trackBrush;
            bg.StrokeThickness = strokeThickness;
            container.Children.Add(bg);

            TextBlock percentText = new TextBlock();
            percentText.Text = Math.Round(percentage * 100).ToString() + "%";
            percentText.Foreground = textBrush;
            percentText.FontSize = Math.Max(10, Math.Min(22, size * 0.23));
            percentText.FontFamily = new FontFamily("Segoe UI Semilight");
            percentText.HorizontalAlignment = HorizontalAlignment.Center;
            percentText.VerticalAlignment = VerticalAlignment.Center;
            container.Children.Add(percentText);

            if (percentage > 0)
            {
                if (percentage >= 0.999)
                {
                    Ellipse fg = new Ellipse();
                    fg.Stroke = progressBrush;
                    fg.StrokeThickness = strokeThickness;
                    container.Children.Add(fg);
                }
                else
                {
                    Windows.UI.Xaml.Shapes.Path path = new Windows.UI.Xaml.Shapes.Path();
                    path.Stroke = progressBrush;
                    path.StrokeThickness = strokeThickness;
                    path.StrokeStartLineCap = PenLineCap.Flat;
                    path.StrokeEndLineCap = PenLineCap.Flat;

                    double radius = (size / 2.0) - (strokeThickness / 2.0);
                    double center = size / 2.0;
                    double angle = percentage * 360.0;
                    double radians = (angle - 90) * Math.PI / 180.0;
                    double startX = center;
                    double startY = center - radius;
                    double endX = center + radius * Math.Cos(radians);
                    double endY = center + radius * Math.Sin(radians);

                    PathFigure figure = new PathFigure();
                    figure.StartPoint = new Windows.Foundation.Point(startX, startY);

                    ArcSegment arc = new ArcSegment();
                    arc.Point = new Windows.Foundation.Point(endX, endY);
                    arc.Size = new Windows.Foundation.Size(radius, radius);
                    arc.IsLargeArc = angle > 180;
                    arc.SweepDirection = SweepDirection.Clockwise;

                    figure.Segments.Add(arc);
                    PathGeometry geometry = new PathGeometry();
                    geometry.Figures.Add(figure);
                    path.Data = geometry;
                    container.Children.Add(path);
                }
            }
            return container;
        }

        private async Task RestoreStorageRootAsync()
        {
            if (storageRootFolder != null) return;
            object token = ReadSetting(StorageRootTokenKey);
            if (token == null) return;
            try
            {
                storageRootFolder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token.ToString());
                diaryFolder = await storageRootFolder.CreateFolderAsync(StorageDiaryFolderName, CreationCollisionOption.OpenIfExists);
                projectsFolder = await storageRootFolder.CreateFolderAsync(StorageProjectsFolderName, CreationCollisionOption.OpenIfExists);
                projectNotesRootFolder = await storageRootFolder.CreateFolderAsync(StorageNotesFolderName, CreationCollisionOption.OpenIfExists);
                if (currentProjectNotesFolder == null ||
                    String.Equals(currentProjectNotesFolder.Path, storageRootFolder.Path, StringComparison.OrdinalIgnoreCase))
                {
                    currentProjectNotesFolder = projectNotesRootFolder;
                    projectNotesFolderStack.Clear();
                    projectNotesFolderStack.Push(projectNotesRootFolder);
                }
                await EnsureDiaryFilesFolderAsync();
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(DiaryFolderToken, diaryFolder);
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(ProjectsToken, projectsFolder);
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(ProjectNotesRootToken, projectNotesRootFolder);
                SaveSetting(DiaryFolderTokenKey, DiaryFolderToken);
                SaveSetting(ProjectsFolderTokenKey, ProjectsToken);
                SaveSetting(ProjectNotesRootTokenKey, ProjectNotesRootToken);
                if (StorageRootText != null) StorageRootText.Text = storageRootFolder.Path;
                if (HomeDiaryFolderText != null) HomeDiaryFolderText.Text = storageRootFolder.Name;
            }
            catch
            {
                storageRootFolder = null;
                diaryFolder = null;
                projectsFolder = null;
                projectNotesRootFolder = null;
                if (StorageRootText != null) StorageRootText.Text = YumantLocalization.T("Хранилище недоступно");
            }
        }

        private async Task<StorageFolder> GetLegacyFolderAsync(string settingKey)
        {
            try
            {
                object token = ReadSetting(settingKey);
                if (token != null) return await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token.ToString());
            }
            catch { }
            return null;
        }

        private async Task CopyFolderContentsAsync(StorageFolder source, StorageFolder destination)
        {
            if (source == null || destination == null || StoragePathsOverlap(source.Path, destination.Path)) return;
            IReadOnlyList<StorageFile> files = null;
            IReadOnlyList<StorageFolder> folders = null;
            try { files = await source.GetFilesAsync(); } catch { files = new List<StorageFile>(); }
            foreach (StorageFile file in files)
            {
                try
                {
                    StorageFile existing = await destination.GetFileAsync(file.Name);
                    if (existing != null) continue;
                }
                catch { }
                try { await file.CopyAsync(destination, file.Name, NameCollisionOption.FailIfExists); } catch { }
            }
            try { folders = await source.GetFoldersAsync(); } catch { folders = new List<StorageFolder>(); }
            foreach (StorageFolder child in folders)
            {
                StorageFolder target = null;
                try { target = await destination.CreateFolderAsync(child.Name, CreationCollisionOption.OpenIfExists); } catch { }
                if (target != null) await CopyFolderContentsAsync(child, target);
            }
        }

        private string CreateProjectNoteFileNameForPath(string sourcePath, string sourceFileName)
        {
            var buffer = Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary(sourcePath, Windows.Security.Cryptography.BinaryStringEncoding.Utf8);
            var provider = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm(Windows.Security.Cryptography.Core.HashAlgorithmNames.Sha256);
            string hash = Windows.Security.Cryptography.CryptographicBuffer.EncodeToHexString(provider.HashData(buffer));
            string baseName = System.IO.Path.GetFileNameWithoutExtension(sourceFileName ?? "Заметка");
            baseName = Regex.Replace(baseName, @"[^\p{L}\p{N}_ -]", "_").Trim();
            if (baseName.Length > 36) baseName = baseName.Substring(0, 36);
            if (String.IsNullOrWhiteSpace(baseName)) baseName = "Проект";
            return baseName + "__" + hash.Substring(0, 12) + ".md";
        }

        private async Task MigrateProjectNoteLinksAsync(StorageFolder oldProjects, StorageFolder newProjects, StorageFolder oldNotes, StorageFolder newNotes)
        {
            if (oldProjects == null || newProjects == null || oldNotes == null || newNotes == null ||
                StoragePathsOverlap(oldProjects.Path, newProjects.Path) || StoragePathsOverlap(oldNotes.Path, newNotes.Path)) return;
            StorageFolder oldProjectNotes = null;
            StorageFolder newProjectNotes = null;
            try { oldProjectNotes = await oldNotes.GetFolderAsync(ProjectNotesFolderName); } catch { }
            if (oldProjectNotes == null) return;
            try { newProjectNotes = await newNotes.CreateFolderAsync(ProjectNotesFolderName, CreationCollisionOption.OpenIfExists); } catch { }
            if (newProjectNotes == null) return;

            IReadOnlyList<StorageFile> links = null;
            try { links = await oldProjectNotes.GetFilesAsync(); } catch { return; }
            foreach (StorageFile link in links.Where(file => file.Name.EndsWith(".link", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    string oldPath = (await FileIO.ReadTextAsync(link)).Trim();
                    string oldRoot = oldProjects.Path.TrimEnd('\\', '/');
                    if (!oldPath.StartsWith(oldRoot + "\\", StringComparison.OrdinalIgnoreCase) &&
                        !oldPath.StartsWith(oldRoot + "/", StringComparison.OrdinalIgnoreCase)) continue;
                    string relative = oldPath.Substring(oldRoot.Length).TrimStart('\\', '/');
                    string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (segments.Length == 0) continue;
                    StorageFolder current = newProjects;
                    for (int i = 0; i < segments.Length - 1; i++) current = await current.GetFolderAsync(segments[i]);
                    StorageFile newSource = await current.GetFileAsync(segments[segments.Length - 1]);
                    string newNoteName = CreateProjectNoteFileNameForPath(newSource.Path, newSource.Name);
                    string oldNoteName = link.Name.Substring(0, link.Name.Length - ".link".Length);
                    StorageFile oldNote = await oldProjectNotes.GetFileAsync(oldNoteName);
                    StorageFile newNote = null;
                    try { newNote = await newProjectNotes.GetFileAsync(newNoteName); } catch { }
                    if (newNote == null)
                    {
                        string noteText = await FileIO.ReadTextAsync(oldNote);
                        newNote = await newProjectNotes.CreateFileAsync(newNoteName, CreationCollisionOption.FailIfExists);
                        await FileIO.WriteTextAsync(newNote, noteText);
                    }
                    StorageFile newLink = await newProjectNotes.CreateFileAsync(newNoteName + ".link", CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteTextAsync(newLink, newSource.Path);

                    // Если старый каталог был скопирован в новое хранилище,
                    // убираем только дубликаты внутри новой копии. Исходник не трогаем.
                    if (!String.Equals(oldProjectNotes.Path, newProjectNotes.Path, StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(oldNoteName, newNoteName, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            StorageFile copiedOldNote = await newProjectNotes.GetFileAsync(oldNoteName);
                            if (!String.Equals(copiedOldNote.Path, oldNote.Path, StringComparison.OrdinalIgnoreCase))
                                await copiedOldNote.DeleteAsync(StorageDeleteOption.PermanentDelete);
                        }
                        catch { }
                        try
                        {
                            StorageFile copiedOldLink = await newProjectNotes.GetFileAsync(oldNoteName + ".link");
                            if (!String.Equals(copiedOldLink.Path, link.Path, StringComparison.OrdinalIgnoreCase))
                                await copiedOldLink.DeleteAsync(StorageDeleteOption.PermanentDelete);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        private string GetSha256HexForPath(string path)
        {
            var buffer = Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary(path, Windows.Security.Cryptography.BinaryStringEncoding.Utf8);
            var provider = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm(Windows.Security.Cryptography.Core.HashAlgorithmNames.Sha256);
            return Windows.Security.Cryptography.CryptographicBuffer.EncodeToHexString(provider.HashData(buffer));
        }

        private async Task MigrateLegacyLocalProjectNotesAsync(StorageFolder oldProjects, StorageFolder newProjects, StorageFolder newNotes)
        {
            if (oldProjects == null || newProjects == null || newNotes == null ||
                StoragePathsOverlap(oldProjects.Path, newProjects.Path)) return;
            StorageFolder newProjectNotes = null;
            try { newProjectNotes = await newNotes.CreateFolderAsync(ProjectNotesFolderName, CreationCollisionOption.OpenIfExists); } catch { }
            if (newProjectNotes == null) return;
            List<StorageFile> oldFiles = null;
            try { oldFiles = await GetSupportedFilesRecursiveAsync(oldProjects); } catch { return; }
            foreach (StorageFile oldSource in oldFiles)
            {
                try
                {
                    string relative = oldSource.Path.Substring(oldProjects.Path.Length).TrimStart('\\', '/');
                    string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (segments.Length == 0) continue;
                    StorageFolder current = newProjects;
                    for (int i = 0; i < segments.Length - 1; i++) current = await current.GetFolderAsync(segments[i]);
                    StorageFile newSource = await current.GetFileAsync(segments[segments.Length - 1]);
                    string oldHash = GetSha256HexForPath(oldSource.Path);
                    StorageFile legacyNote = null;
                    try { legacyNote = await ApplicationData.Current.LocalFolder.GetFileAsync("ProjectNote_" + oldHash + ".txt"); } catch { }
                    if (legacyNote == null) continue;
                    string noteText = await FileIO.ReadTextAsync(legacyNote);
                    string newNoteName = CreateProjectNoteFileNameForPath(newSource.Path, newSource.Name);
                    StorageFile newNote = null;
                    try { newNote = await newProjectNotes.GetFileAsync(newNoteName); } catch { }
                    if (newNote == null)
                    {
                        newNote = await newProjectNotes.CreateFileAsync(newNoteName, CreationCollisionOption.FailIfExists);
                        await FileIO.WriteTextAsync(newNote, noteText);
                    }
                    StorageFile link = await newProjectNotes.CreateFileAsync(newNoteName + ".link", CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteTextAsync(link, newSource.Path);
                }
                catch { }
            }
        }

        private string RewriteStoredPathOrder(string value, string oldRoot, string newRoot)
        {
            if (String.IsNullOrEmpty(value) || String.IsNullOrEmpty(oldRoot) || String.IsNullOrEmpty(newRoot)) return value;
            List<string> rewritten = new List<string>();
            foreach (string part in value.Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string path = DecodeBase64Utf8(part);
                    if (path.StartsWith(oldRoot.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith(oldRoot.TrimEnd('\\', '/') + "/", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(path, oldRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        path = newRoot.TrimEnd('\\', '/') + path.Substring(oldRoot.TrimEnd('\\', '/').Length);
                    }
                    rewritten.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(path)));
                }
                catch { rewritten.Add(part); }
            }
            return String.Join("|", rewritten.ToArray());
        }

        private void CopyMigratedSetting(string oldKey, string newKey, string oldRoot, string newRoot, bool isPathList)
        {
            if (String.IsNullOrEmpty(oldKey) || String.IsNullOrEmpty(newKey)) return;
            object oldValue = ReadSetting(oldKey);
            if (oldValue == null || ReadSetting(newKey) != null) return;
            object value = oldValue;
            if (isPathList) value = RewriteStoredPathOrder(oldValue.ToString(), oldRoot, newRoot);
            SaveSetting(newKey, value);
        }

        private async Task MigrateFolderMetadataAsync(StorageFolder oldFolder, StorageFolder newFolder, bool isProjectsTree, bool isNotesTree)
        {
            if (oldFolder == null || newFolder == null || StoragePathsOverlap(oldFolder.Path, newFolder.Path)) return;

            string oldKey = GetProjectSettingsKey(oldFolder);
            string newKey = GetProjectSettingsKey(newFolder);
            string[] scalarPrefixes = new string[]
            {
                "Yumant_ProjectType_", "Yumant_ProjectDescription_", "Yumant_ProjectIcon_",
                "Yumant_ProjectGoal_", "Yumant_ProjectGoalNotified_"
            };
            foreach (string prefix in scalarPrefixes)
                CopyMigratedSetting(prefix + oldKey, prefix + newKey, oldFolder.Path, newFolder.Path, false);

            CopyMigratedSetting("Yumant_ProjectFileOrder_" + oldKey, "Yumant_ProjectFileOrder_" + newKey,
                oldFolder.Path, newFolder.Path, true);
            if (isProjectsTree)
                CopyMigratedSetting("Yumant_ProjectFoldersOrder_" + oldKey, "Yumant_ProjectFoldersOrder_" + newKey,
                    oldFolder.Path, newFolder.Path, true);
            if (isNotesTree)
                CopyMigratedSetting("Yumant_ProjectNotesItemOrder_" + oldKey, "Yumant_ProjectNotesItemOrder_" + newKey,
                    oldFolder.Path, newFolder.Path, true);

            try
            {
                IReadOnlyList<StorageFile> oldFiles = await oldFolder.GetFilesAsync();
                foreach (StorageFile oldFile in oldFiles)
                {
                    int goal = FileGoalSettings.Get(oldFile);
                    if (goal <= 0) continue;
                    try
                    {
                        StorageFile newFile = await newFolder.GetFileAsync(oldFile.Name);
                        FileGoalSettings.Set(newFile, goal);
                    }
                    catch { }
                }
            }
            catch { }

            try
            {
                IReadOnlyList<StorageFolder> oldFolders = await oldFolder.GetFoldersAsync();
                foreach (StorageFolder oldChild in oldFolders)
                {
                    StorageFolder newChild = null;
                    try { newChild = await newFolder.GetFolderAsync(oldChild.Name); } catch { }
                    if (newChild != null)
                        await MigrateFolderMetadataAsync(oldChild, newChild, false, isNotesTree);
                }
            }
            catch { }
        }

        private bool IsPathWithinFolder(string path, string folderPath)
        {
            if (String.IsNullOrEmpty(path) || String.IsNullOrEmpty(folderPath)) return false;
            string root = folderPath.TrimEnd('\\', '/');
            return path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        }

        private bool StoragePathsOverlap(string first, string second)
        {
            if (String.IsNullOrEmpty(first) || String.IsNullOrEmpty(second)) return false;
            string a = first.TrimEnd('\\', '/');
            string b = second.TrimEnd('\\', '/');
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase) ||
                a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) ||
                a.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase) ||
                b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase) ||
                b.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase);
        }

        private async void ChooseStorageRoot_Click(object sender, RoutedEventArgs e)
        {
            FolderPicker picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add("*");

            StorageFolder selected = null;
            string pickerError = null;
            try { selected = await picker.PickSingleFolderAsync(); }
            catch (Exception ex)
            {
                pickerError = ex.Message;
            }
            if (!String.IsNullOrEmpty(pickerError))
            {
                await ShowMessageAsync("Не удалось открыть выбор папки: " + pickerError);
                return;
            }
            if (selected == null) return;

            string storageError = await ConfigureStorageRootAsync(selected);
            if (!String.IsNullOrEmpty(storageError))
            {
                await ShowMessageAsync("Не удалось создать хранилище: " + storageError);
                return;
            }

            await SyncDiskInBackgroundAsync(true, true);
            if (IsHomePageSelected("Notes")) await RefreshProjectNotesPageAsync();
        }

        private async Task<bool> EnsureStorageRootForStartupAsync()
        {
            await RestoreStorageRootAsync();
            if (storageRootFolder != null) return true;

            bool showWelcome = true;
            while (storageRootFolder == null)
            {
                if (showWelcome)
                {
                    await ShowMessageAsync(
                        "Добро пожаловать в Yumant!\n\n" +
                        "Для работы приложения необходимо выбрать папку-хранилище. " +
                        "В ней Yumant создаст папки «Дневник», «Проекты» и «Заметки».\n\n" +
                        "Выбор папки обязателен: без хранилища приложение не сможет сохранять ваши записи.");
                    showWelcome = false;
                }

                StorageFolder selected = null;
                string pickerError = null;
                try
                {
                    FolderPicker picker = new FolderPicker();
                    picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                    picker.FileTypeFilter.Add("*");
                    selected = await picker.PickSingleFolderAsync();
                }
                catch (Exception ex)
                {
                    pickerError = ex.Message;
                }
                if (!String.IsNullOrEmpty(pickerError))
                {
                    await ShowMessageAsync("Не удалось открыть выбор папки: " + pickerError + "\nПовторите выбор хранилища.");
                    continue;
                }

                if (selected == null)
                {
                    await ShowMessageAsync(
                        "Папка-хранилище ещё не выбрана. Чтобы пользоваться Yumant, необходимо выбрать папку. " +
                        "Окно выбора будет открыто снова.");
                    continue;
                }

                string error = await ConfigureStorageRootAsync(selected);
                if (!String.IsNullOrEmpty(error))
                {
                    await ShowMessageAsync("Не удалось использовать эту папку как хранилище: " + error + "\nВыберите другую папку.");
                    continue;
                }
            }

            return storageRootFolder != null;
        }

        private void ClearStorageBoundSettings()
        {
            string[] prefixes = new string[]
            {
                // Project metadata is tied to the previous storage root.
                "Yumant_Project",
                "Yumant_FileGoal_",
                "Yumant_FileType_",
                "Yumant_Caret_"
            };

            try
            {
                IDictionary<string, object> values = ApplicationData.Current.LocalSettings.Values;
                List<string> removeKeys = new List<string>();
                foreach (KeyValuePair<string, object> pair in values)
                {
                    for (int i = 0; i < prefixes.Length; i++)
                    {
                        if (pair.Key.StartsWith(prefixes[i], StringComparison.Ordinal))
                        {
                            removeKeys.Add(pair.Key);
                            break;
                        }
                    }
                }
                foreach (string key in removeKeys)
                    values.Remove(key);

                values.Remove(LastFileTokenKey);
                values.Remove(LegacyProjectNotesRootTokenKey);
                values.Remove(HomePreviewCacheSettingKey);
                values.Remove(ProjectScanRootSettingKey);
                values.Remove(ProjectFolderIndexSettingKey);
            }
            catch
            {
            }

            try { StorageApplicationPermissions.FutureAccessList.Remove(LastFileToken); }
            catch { }
            try { StorageApplicationPermissions.FutureAccessList.Remove(LegacyProjectNotesRootToken); }
            catch { }
        }

        private async Task<string> ConfigureStorageRootAsync(StorageFolder selected)
        {
            if (selected == null) return "Папка не выбрана.";

            // Invalidate all in-flight work before changing any root references.
            storageScanGeneration++;
            projectScanGeneration++;
            projectsRenderVersion++;
            projectNotesRenderVersion++;
            ResetNotesGraphMemoryCache();

            try
            {
                // Если хранилище уже было назначено, выбор другой папки означает
                // переключение на самостоятельную библиотеку. Старые документы
                // остаются на прежнем диске и не копируются в новую библиотеку.
                // Копирование выполняется только при первом переходе со старой
                // схемы отдельных папок к единому хранилищу.
                object previousStorageToken = ReadSetting(StorageRootTokenKey);
                bool isFirstStorageSetup = previousStorageToken == null;
                StorageFolder previousStorageRoot = await GetLegacyFolderAsync(StorageRootTokenKey);
                bool storageRootChanged = !isFirstStorageSetup &&
                    (previousStorageRoot == null ||
                     !String.Equals(previousStorageRoot.Path, selected.Path, StringComparison.OrdinalIgnoreCase));

                StorageFolder oldDiary = await GetLegacyFolderAsync(DiaryFolderTokenKey);
                StorageFolder oldProjects = await GetLegacyFolderAsync(ProjectsFolderTokenKey);
                StorageFolder oldNotes = await GetLegacyFolderAsync(ProjectNotesRootTokenKey);
                bool resetWritingHistory = storageRootChanged ||
                    (isFirstStorageSetup && (oldDiary != null || oldProjects != null || oldNotes != null));

                if (previousStorageRoot != null &&
                    !String.Equals(previousStorageRoot.Path, selected.Path, StringComparison.OrdinalIgnoreCase) &&
                    StoragePathsOverlap(previousStorageRoot.Path, selected.Path))
                {
                    return "Выберите отдельную папку-хранилище. Новая папка не должна находиться внутри старого хранилища или содержать его.";
                }

                if (isFirstStorageSetup &&
                    ((oldDiary != null && String.Equals(oldDiary.Path, selected.Path, StringComparison.OrdinalIgnoreCase)) ||
                     (oldProjects != null && String.Equals(oldProjects.Path, selected.Path, StringComparison.OrdinalIgnoreCase)) ||
                     (oldNotes != null && String.Equals(oldNotes.Path, selected.Path, StringComparison.OrdinalIgnoreCase))))
                {
                    return "Выберите отдельную папку для хранилища, а не одну из уже подключённых папок дневника, проектов или заметок.";
                }

                StorageFolder diary = await selected.CreateFolderAsync(StorageDiaryFolderName, CreationCollisionOption.OpenIfExists);
                StorageFolder projects = await selected.CreateFolderAsync(StorageProjectsFolderName, CreationCollisionOption.OpenIfExists);
                StorageFolder notes = await selected.CreateFolderAsync(StorageNotesFolderName, CreationCollisionOption.OpenIfExists);

                if (isFirstStorageSetup &&
                    ((oldDiary != null && IsPathWithinFolder(diary.Path, oldDiary.Path)) ||
                     (oldProjects != null && IsPathWithinFolder(projects.Path, oldProjects.Path)) ||
                     (oldNotes != null && IsPathWithinFolder(notes.Path, oldNotes.Path))))
                {
                    return "Выбранная папка находится внутри одной из старых папок. Выберите отдельную папку-хранилище вне старых каталогов.";
                }

                if (isFirstStorageSetup)
                {
                    if (oldDiary != null && !String.Equals(oldDiary.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                        await CopyFolderContentsAsync(oldDiary, diary);
                    if (oldProjects != null && !String.Equals(oldProjects.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                        await CopyFolderContentsAsync(oldProjects, projects);
                    if (oldNotes != null && !String.Equals(oldNotes.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                        await CopyFolderContentsAsync(oldNotes, notes);
                    if (oldDiary != null && !String.Equals(oldDiary.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                        await MigrateFolderMetadataAsync(oldDiary, diary, false, false);
                    if (oldProjects != null && !String.Equals(oldProjects.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                        await MigrateFolderMetadataAsync(oldProjects, projects, true, false);
                    if (oldNotes != null && !String.Equals(oldNotes.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                        await MigrateFolderMetadataAsync(oldNotes, notes, false, true);
                    await MigrateProjectNoteLinksAsync(oldProjects, projects, oldNotes, notes);
                    await MigrateLegacyLocalProjectNotesAsync(oldProjects, projects, notes);
                }

                storageRootFolder = selected;
                diaryFolder = diary;
                projectsFolder = projects;
                projectNotesRootFolder = notes;
                currentProjectNotesFolder = notes;
                projectNotesFolderStack.Clear();
                projectNotesFolderStack.Push(notes);
                SaveSetting("Yumant_DiaryReferenceFoldersMigrated", false);
                await EnsureDiaryFilesFolderAsync();
                await CopySupportedRootNotesAsync(selected, notes);
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(StorageRootToken, selected);
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(DiaryFolderToken, diary);
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(ProjectsToken, projects);
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(ProjectNotesRootToken, notes);
                SaveSetting(StorageRootTokenKey, StorageRootToken);
                SaveSetting(DiaryFolderTokenKey, DiaryFolderToken);
                SaveSetting(ProjectsFolderTokenKey, ProjectsToken);
                SaveSetting(ProjectNotesRootTokenKey, ProjectNotesRootToken);

                if (storageRootChanged)
                    ClearStorageBoundSettings();

                // Empty every in-memory index and all app-local path-based caches.
                // The next sync rebuilds diary, projects, notes and graph only from
                // the newly selected root. Original documents are never deleted.
                ResetStorageScanState();
                ResetNotesGraphMemoryCache();
                await YumantCache.ResetForStorageChangeAsync(resetWritingHistory);
                SaveSetting(ProjectScanRootSettingKey, String.Empty);
                SaveSetting(ProjectFolderIndexSettingKey, String.Empty);
                SaveSetting(HomePreviewCacheSettingKey, String.Empty);
                InvalidateYearlySummaryCache();
                if (StorageRootText != null) StorageRootText.Text = selected.Path;
                if (HomeDiaryFolderText != null) HomeDiaryFolderText.Text = selected.Name;
                return null;
            }
            catch (Exception ex)
            {
                storageRootFolder = null;
                diaryFolder = null;
                projectsFolder = null;
                projectNotesRootFolder = null;
                currentProjectNotesFolder = null;
                projectNotesFolderStack.Clear();
                return ex.Message;
            }
        }

        private async Task RestoreDiaryFolderForImmediateHomeAsync()
        {
            await RestoreStorageRootAsync();
            if (storageRootFolder != null)
            {
                if (HomeDiaryFolderText != null) HomeDiaryFolderText.Text = diaryFolder == null ? YumantLocalization.T("Хранилище не готово") : diaryFolder.Name;
                if (diaryFolder == null) return;
                string key = displayedDiaryDate.Date.ToString("yyyy-MM-dd");
                StorageFile selectedFile = null;
                string[] extensions = new string[] { ".md", ".txt", ".markdown" };
                foreach (string extension in extensions)
                {
                    try { selectedFile = await diaryFolder.GetFileAsync(key + extension); break; }
                    catch { }
                }
                if (selectedFile != null) diaryFiles[key] = selectedFile;
                quickHomeOnlyIndex = true;
                return;
            }

            object value = ReadSetting(DiaryFolderTokenKey);
            if (value == null) return;

            try
            {
                diaryFolder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(value.ToString());
                if (HomeDiaryFolderText != null) HomeDiaryFolderText.Text = diaryFolder.Name;

                // Первый кадр зависит только от одной выбранной дневниковой записи.
                // Полный индекс всех заметок будет восстановлен уже в фоне.
                string key = displayedDiaryDate.Date.ToString("yyyy-MM-dd");
                StorageFile selectedFile = null;
                string[] extensions = new string[] { ".md", ".txt", ".markdown" };
                foreach (string extension in extensions)
                {
                    try
                    {
                        selectedFile = await diaryFolder.GetFileAsync(key + extension);
                        break;
                    }
                    catch { }
                }
                if (selectedFile != null)
                    diaryFiles[key] = selectedFile;

                // До восстановления полного индекса словарь намеренно неполный.
                // Не позволяем ленивой загрузке отдельных дней перезаписать кэш целиком.
                quickHomeOnlyIndex = true;
            }
            catch
            {
                diaryFolder = null;
                if (HomeDiaryFolderText != null) HomeDiaryFolderText.Text = YumantLocalization.T("Папка недоступна");
            }
        }

        private async Task RestoreDiaryFolderAsync()
        {
            object value = ReadSetting(DiaryFolderTokenKey);
            if (value == null) return;

            try
            {
                StorageFolder restored = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(value.ToString());

                bool sameFolder = diaryFolder != null &&
                    String.Equals(diaryFolder.Path, restored.Path, StringComparison.OrdinalIgnoreCase);

                diaryFolder = restored;
                if (HomeDiaryFolderText != null) HomeDiaryFolderText.Text = diaryFolder.Name;

                // Сохранённый индекс нужен для мгновенного старта. Все три файла
                // индекса должны существовать, иначе выполняется восстановительный полный обход.
                bool dailyIndexAvailable = sameFolder && diaryFiles.Count > 0 && !quickHomeOnlyIndex;
                if (!sameFolder || diaryFiles.Count == 0 || quickHomeOnlyIndex)
                {
                    Dictionary<string, StorageFile> cachedIndex = await YumantCache.LoadDiaryIndexAsync(diaryFolder);
                    dailyIndexAvailable = cachedIndex != null;
                    diaryFiles.Clear();
                    if (cachedIndex != null)
                    {
                        foreach (var pair in cachedIndex) diaryFiles[pair.Key] = pair.Value;
                    }
                }
                quickHomeOnlyIndex = false;

                if (!sameFolder || allDiaryFiles.Count == 0)
                {
                    Dictionary<string, StorageFile> cachedAll = await YumantCache.LoadDiaryAllFilesAsync(diaryFolder);
                    if (cachedAll != null)
                    {
                        allDiaryFiles.Clear();
                        foreach (var pair in cachedAll) allDiaryFiles[pair.Key] = pair.Value;
                    }
                    List<StorageFolder> cachedFolders = await YumantCache.LoadDiaryFoldersAsync(diaryFolder);
                    if (cachedFolders != null)
                    {
                        diaryScanFolders.Clear();
                        foreach (StorageFolder folder in cachedFolders) diaryScanFolders[folder.Path] = folder;
                    }
                    Dictionary<string, long> cachedFolderTicks = await YumantCache.LoadFolderTicksAsync(diaryFolder, "Yumant_DiaryFolderTicks.dat");
                    diaryFolderModifiedTicks.Clear();
                    if (cachedFolderTicks != null)
                        foreach (var pair in cachedFolderTicks) diaryFolderModifiedTicks[pair.Key] = pair.Value;
                    diaryFolderIndexLoaded = dailyIndexAvailable && cachedAll != null && cachedFolders != null;
                    forceFullDiaryScan = !diaryFolderIndexLoaded;
                }
            }
            catch
            {
                diaryFolder = null;
                diaryFolderIndexLoaded = false;
                forceFullDiaryScan = true;
                if (HomeDiaryFolderText != null) HomeDiaryFolderText.Text = YumantLocalization.T("Папка недоступна");
            }
        }

        private async Task RestoreProjectsFolderAsync()
        {
            if (storageRootFolder != null)
            {
                try { projectsFolder = await storageRootFolder.GetFolderAsync(StorageProjectsFolderName); }
                catch { projectsFolder = null; }
                if (projectsFolder == null)
                    projectsFolder = await storageRootFolder.CreateFolderAsync(StorageProjectsFolderName, CreationCollisionOption.OpenIfExists);
                return;
            }
            object value = ReadSetting(ProjectsFolderTokenKey);
            if (value == null) return;

            try
            {
                projectsFolder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(value.ToString());
            }
            catch { projectsFolder = null; }
        }

        private async Task<bool> ScanProjectFileForCacheAsync(
            StorageFile file,
            string projectName,
            SemaphoreSlim throttle,
            IProgress<int> progress,
            int[] done,
            int scanGeneration,
            StorageFolder scanRoot)
        {
            await throttle.WaitAsync();
            bool changed = false;
            try
            {
                try
                {
                    if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return false;
                    Windows.Storage.FileProperties.BasicProperties props = await file.GetBasicPropertiesAsync();
                    if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return false;
                    YumantCache.CacheEntry cached;
                    bool needsRead = !YumantCache.TryGetEntry(file.Path, out cached) ||
                        cached.LastModified != props.DateModified.DateTime ||
                        !String.Equals(cached.ProjectName ?? String.Empty, projectName ?? String.Empty, StringComparison.OrdinalIgnoreCase);
                    if (needsRead)
                    {
                        string text = await FileIO.ReadTextAsync(file);
                        int words = await Task.Run(() => CountWords(text));
                        if (!IsCurrentProjectScan(scanGeneration, scanRoot)) return false;
                        YumantCache.Update(file.Path, props.DateModified.DateTime, words, projectName);
                        changed = true;
                    }
                }
                catch { }
                return changed;
            }
            finally
            {
                int completed = Interlocked.Increment(ref done[0]);
                if (progress != null) progress.Report(completed);
                throttle.Release();
            }
        }

        private async Task<List<StorageFile>> GetSupportedFilesRecursiveAsync(StorageFolder folder)
        {
            List<StorageFile> result = new List<StorageFile>();
            if (folder == null) return result;
            Queue<StorageFolder> queue = new Queue<StorageFolder>();
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            queue.Enqueue(folder);
            visited.Add(folder.Path);

            while (queue.Count > 0)
            {
                StorageFolder current = queue.Dequeue();
                try
                {
                    IReadOnlyList<StorageFile> files = await current.GetFilesAsync();
                    foreach (StorageFile file in files)
                    {
                        string extension = file.FileType.ToLowerInvariant();
                        if (extension == ".md" || extension == ".txt" || extension == ".markdown")
                            result.Add(file);
                    }
                }
                catch { }
                try
                {
                    IReadOnlyList<StorageFolder> folders = await current.GetFoldersAsync();
                    foreach (StorageFolder child in folders)
                        if (child != null && visited.Add(child.Path)) queue.Enqueue(child);
                }
                catch { }
            }
            return result;
        }

        private bool TryGetDiaryDate(StorageFile file, out DateTime date)
        {
            date = DateTime.MinValue;
            if (file == null || IsFolderDiaryNote(file, "Index") ||
                IsFolderDiaryNote(file, "Profiles") || IsFolderDiaryNote(file, "Places"))
                return false;
            string name = System.IO.Path.GetFileNameWithoutExtension(file.Name);
            return DateTime.TryParseExact(name, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date);
        }

        private async Task RefreshHomeAsync()
        {
            await UpdateTodayPreviewAsync();
            var anniversaryRefresh = UpdateAnniversariesAsync();
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                BuildHomeCalendar();
                BuildYearlyDiaryStats();
            });
        }

        private void RestoreHomePreviewSnapshot()
        {
            object saved = ReadSetting(HomePreviewCacheSettingKey);
            if (saved == null) return;

            try
            {
                string[] parts = saved.ToString().Split('|');
                if (parts.Length < 3) return;

                DateTime selectedDate;
                if (!DateTime.TryParseExact(parts[0], "yyyyMMdd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out selectedDate))
                    return;

                // Разрешаем выбирать любые даты, включая будущие.
                displayedDiaryDate = selectedDate.Date;

                string preview = DecodeBase64Utf8(parts[2]);
                string linkTags = parts.Length > 3 ? DecodeBase64Utf8(parts[3]) : String.Empty;
                bool hasFile = parts[1] == "1";

                // Миграция старого снимка: ссылки, ранее попавшие в превью,
                // переносим в отдельную строку тегов без повторного чтения файла.
                if (String.IsNullOrWhiteSpace(linkTags))
                    preview = MakeHomePreview(preview, out linkTags);

                AnimateDiaryTextSwap(TodayDateText, displayedDiaryDate.ToString("d MMMM yyyy"), diaryTextAnimationDirection);
                AnimateDiaryTextSwap(TodayHeadingText, displayedDiaryDate.Date == DateTime.Today
                    ? YumantLocalization.T("СЕГОДНЯ")
                    : displayedDiaryDate.ToString("dddd").ToUpperInvariant(), diaryTextAnimationDirection);
                string previewText = String.IsNullOrEmpty(preview)
                    ? (hasFile ? (String.IsNullOrEmpty(linkTags) ? YumantLocalization.T("Запись пока пустая.") : String.Empty) : YumantLocalization.T("За этот день записи ещё нет."))
                    : preview;
                AnimateDiaryTextSwap(TodayPreviewText, previewText, diaryTextAnimationDirection);
                UpdateTodayLinkTags(linkTags, diaryTextAnimationDirection);
                TodayOpenButton.Icon = new SymbolIcon(hasFile ? Symbol.OpenFile : Symbol.Add);

                TodayPreviousDayButton.IsEnabled = displayedDiaryDate.Date > DateTime.MinValue.Date;
                TodayNextDayButton.IsEnabled = displayedDiaryDate.Date < DateTime.MaxValue.Date;
            }
            catch
            {
                // Повреждённый или старый снимок не мешает загрузке настоящей записи.
            }
        }

        private void SaveHomePreviewSnapshot(DateTime selectedDate, bool hasFile, string preview, string linkTags)
        {
            try
            {
                string encodedPreview = Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(preview ?? String.Empty));
                string encodedLinks = Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(linkTags ?? String.Empty));
                // Старые трёхчастные снимки читаются по-прежнему; четвёртая
                // часть хранит отдельную строку тегов для быстрого запуска.
                string value = selectedDate.ToString("yyyyMMdd") + "|" +
                    (hasFile ? "1" : "0") + "|" + encodedPreview + "|" + encodedLinks;
                SaveSetting(HomePreviewCacheSettingKey, value);
            }
            catch { }
        }

        private void UpdateTodayLinkTags(string linkTags, double direction)
        {
            if (TodayLinksPanel == null || TodayLinksBorder == null) return;

            TodayLinksPanel.Children.Clear();
            List<string> tags = ParseHomePreviewTags(linkTags);

            // Акцентная кисть объявлена в ресурсах этой страницы, а не Application.Resources.
            // Поэтому берём её из ресурсов HomePage, чтобы сохранить выбранный цвет плитки.
            Brush tagForeground = Resources["YumantAccentBrush"] as Brush;
            if (tagForeground == null)
                tagForeground = TodayTile == null ? null : TodayTile.Background as Brush;
            if (tagForeground == null)
                tagForeground = new SolidColorBrush(Color.FromArgb(255, 190, 105, 35));

            // Каждая подпись Markdown-ссылки отображается одной Metro-меткой:
            // тёмно-серый фон, акцентный текст, квадратные углы.
            Brush tagBackground = new SolidColorBrush(Color.FromArgb(255, 51, 51, 51));

            foreach (string tagText in tags)
            {
                TextBlock label = new TextBlock
                {
                    Text = tagText.ToUpperInvariant(),
                    Foreground = tagForeground,
                    FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI Semibold"),
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                };

                // Одна Markdown-ссылка — одна цельная метка, даже если подпись состоит
                // из нескольких слов. WrapGrid размещает метки подряд и переносит
                // целую метку на следующую строку в пределах левой части плитки.
                Border tag = new Border
                {
                    Background = tagBackground,
                    Padding = new Thickness(7, 3, 7, 3),
                    Margin = new Thickness(0, 0, 6, 5),
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = label
                };

                TodayLinksPanel.Children.Add(tag);
                // Анимируется только текст внутри метки; фон и положение плиток не двигаются.
                AnimateDiaryTextElement(label, direction);
            }

            TodayLinksBorder.Visibility = tags.Count == 0
                ? Visibility.Collapsed : Visibility.Visible;
            ApplyLightThemeTileStyle();
        }

        private List<string> ParseHomePreviewTags(string linkTags)
        {
            List<string> result = new List<string>();
            if (String.IsNullOrWhiteSpace(linkTags)) return result;

            // Новый формат хранит одну подпись Markdown-ссылки целиком на строку.
            // Старый формат кэша использовал запятые как разделители между тегами.
            // Пробелы внутри подписи не разделяют её: "МОЙ НОВЫЙ ПРОЕКТ" — одна метка.
            string normalized = linkTags.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] values = normalized.IndexOf('\n') >= 0
                ? normalized.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                : Regex.Split(normalized, @"\s*,\s*");

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in values)
            {
                string phrase = Regex.Replace(raw ?? String.Empty, @"\s+", " ").Trim();
                if (phrase.Length == 0 || !seen.Add(phrase)) continue;
                result.Add(phrase);
            }
            return result;
        }

        private string MakeHomePreview(string text, out string linkTags)
        {
            linkTags = String.Empty;
            if (String.IsNullOrWhiteSpace(text)) return YumantLocalization.T("Пустая запись.");

            List<string> tags = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Изображения не превращаем в теги: в превью оставляем только alt-текст.
            string withoutImages = Regex.Replace(text,
                @"!\[(?<alt>[^\]]*)\]\((?:<[^>]+>|[^)]+)\)",
                delegate(Match match) { return match.Groups["alt"].Value; });

            // Ссылки, используемые редактором: Markdown [текст](адрес),
            // внутренние [[страница|подпись]] / [[страница]] и короткие [теги].
            // Одна общая замена сохраняет порядок ссылок в исходной записи.
            const string linkPattern =
                @"(?<markdown>(?<!!)\[(?<markdownLabel>[^\]]+)\]\((?:<[^>]+>|[^)]+)\))" +
                @"|(?<wiki>\[\[(?<wikiTarget>[^\]|#]+)(?:#[^\]|]+)?(?:\|(?<wikiLabel>[^\]]+))?\]\])" +
                @"|(?<short>(?<!!)(?<!\[)\[(?<shortLabel>[^\[\]]+)\](?!\]))";

            string withoutLinks = Regex.Replace(withoutImages, linkPattern, delegate(Match match)
            {
                if (match.Groups["markdown"].Success)
                    AddHomePreviewTag(tags, seen, match.Groups["markdownLabel"].Value);
                else if (match.Groups["wiki"].Success)
                {
                    string label = match.Groups["wikiLabel"].Success
                        ? match.Groups["wikiLabel"].Value : match.Groups["wikiTarget"].Value;
                    AddHomePreviewTag(tags, seen, label);
                }
                else if (match.Groups["short"].Success)
                    AddHomePreviewTag(tags, seen, match.Groups["shortLabel"].Value);

                return String.Empty;
            });

            // Храним отдельные подписи тегов по строкам; интерфейс отображает
            // каждую подпись самостоятельной цветной меткой с автоматическим переносом.
            linkTags = String.Join("\n", tags.ToArray());
            if (String.IsNullOrWhiteSpace(withoutLinks)) return String.Empty;

            // Удаляем разделители, которые остались между вынесенными ссылками,
            // и пробелы перед пунктуацией, чтобы в превью не появлялись «, .».
            withoutLinks = Regex.Replace(withoutLinks, @"\s+,\s+", " ");
            withoutLinks = Regex.Replace(withoutLinks, @"\s+([,.;:!?])", "$1");
            withoutLinks = Regex.Replace(withoutLinks, @"[,;:]+\s*([.!?])", "$1");
            withoutLinks = Regex.Replace(withoutLinks, @"^\s*[,;:!?\.]+\s*", String.Empty);
            if (String.IsNullOrWhiteSpace(withoutLinks)) return String.Empty;
            return MakePreview(withoutLinks);
        }

        private void AddHomePreviewTag(List<string> tags, HashSet<string> seen, string rawLabel)
        {
            if (String.IsNullOrWhiteSpace(rawLabel)) return;
            string label = StripMarkdownFormatting(rawLabel).Trim();
            label = Regex.Replace(label, @"\s+", " ").Trim(' ', ',', ';');
            if (label.Length == 0 || !seen.Add(label)) return;
            tags.Add(label);
        }

        private async Task UpdateTodayPreviewAsync()
        {
            int requestVersion = ++homePreviewRefreshVersion;
            // Можно листать календарь в обе стороны без ограничения сегодняшним днём.
            DateTime selectedDate = displayedDiaryDate.Date;
            string key = selectedDate.ToString("yyyy-MM-dd");
            StorageFile file;

            // При быстром запуске в памяти может быть только запись выбранной даты.
            // Подгружаем соседние дни лениво, не дожидаясь полного фонового индекса.
            if (!diaryFiles.TryGetValue(key, out file) && diaryFolder != null)
            {
                string[] extensions = new string[] { ".md", ".txt", ".markdown" };
                foreach (string extension in extensions)
                {
                    try
                    {
                        file = await diaryFolder.GetFileAsync(key + extension);
                        break;
                    }
                    catch { }
                }

                if (file != null)
                {
                    diaryFiles[key] = file;
                    allDiaryFiles[file.Path] = file;
                    if (diaryFolder != null)
                        diaryScanFolders[diaryFolder.Path] = diaryFolder;
                    // Сохраняем дополнение индекса только после восстановления полного снимка.
                    // Пока quickHomeOnlyIndex=true, полный кэш будет обновлён фоновой синхронизацией.
                    if (!quickHomeOnlyIndex)
                    {
                        try
                        {
                            await YumantCache.SaveDiaryIndexAsync(diaryFolder, diaryFiles);
                            await YumantCache.SaveDiaryAllFilesAsync(diaryFolder, allDiaryFiles);
                            await YumantCache.SaveDiaryFoldersAsync(diaryFolder, diaryScanFolders.Values);
                        }
                        catch { }
                    }
                }
            }

            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (requestVersion != homePreviewRefreshVersion) return;
                AnimateDiaryTextSwap(TodayDateText, selectedDate.ToString("d MMMM yyyy"), diaryTextAnimationDirection);
                AnimateDiaryTextSwap(TodayHeadingText, selectedDate.Date == DateTime.Today ? YumantLocalization.T("СЕГОДНЯ") : selectedDate.ToString("dddd").ToUpperInvariant(), diaryTextAnimationDirection);
                TodayPreviousDayButton.IsEnabled = selectedDate.Date > DateTime.MinValue.Date;
                TodayNextDayButton.IsEnabled = selectedDate.Date < DateTime.MaxValue.Date;
            });

            if (diaryFiles.TryGetValue(key, out file))
            {
                string text = String.Empty;
                bool success = false;

                try
                {
                    text = await FileIO.ReadTextAsync(file);
                    success = true;
                }
                catch
                {
                    success = false;
                }

                if (requestVersion != homePreviewRefreshVersion) return;

                string linkTags = String.Empty;
                string preview = success
                    ? (String.IsNullOrWhiteSpace(text) ? YumantLocalization.T("Запись пока пустая.") : MakeHomePreview(text, out linkTags))
                    : YumantLocalization.T("Не удалось прочитать запись.");

                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (requestVersion != homePreviewRefreshVersion) return;
                    AnimateDiaryTextSwap(TodayPreviewText, preview, diaryTextAnimationDirection);
                    UpdateTodayLinkTags(linkTags, diaryTextAnimationDirection);
                    TodayOpenButton.Icon = new SymbolIcon(Symbol.OpenFile);
                });
                SaveHomePreviewSnapshot(selectedDate, true, preview, linkTags);
            }
            else
            {
                string preview = selectedDate.Date == DateTime.Today
                    ? YumantLocalization.T("За сегодня записи ещё нет.")
                    : YumantLocalization.T("За этот день записи ещё нет.");

                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (requestVersion != homePreviewRefreshVersion) return;
                    AnimateDiaryTextSwap(TodayPreviewText, preview, diaryTextAnimationDirection);
                    UpdateTodayLinkTags(String.Empty, diaryTextAnimationDirection);
                    TodayOpenButton.Icon = new SymbolIcon(Symbol.Add);
                });
                SaveHomePreviewSnapshot(selectedDate, false, preview, String.Empty);
            }
        }

        private async Task UpdateAnniversariesAsync()
        {
            int requestVersion = ++anniversaryRefreshVersion;
            DateTime selectedDate = displayedDiaryDate.Date;

            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (AnniversaryTitleText != null)
                {
                    if (selectedDate == DateTime.Today)
                    {
                        AnniversaryTitleText.Text = YumantLocalization.T("В ЭТОТ ДЕНЬ");
                    }
                    else
                    {
                        System.Globalization.CultureInfo dateCulture =
                            new System.Globalization.CultureInfo(YumantLocalization.IsEnglish ? "en-US" : "ru-RU");
                        string titleDate = selectedDate.ToString("d MMMM yyyy", dateCulture);
                        AnniversaryTitleText.Text = YumantLocalization.T("В ЭТОТ ДЕНЬ (") +
                            titleDate.ToUpperInvariant() + ")";
                    }
                }
            });

            if (diaryFolder == null)
            {
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (requestVersion != anniversaryRefreshVersion) return;
                    AnniversaryPanel.Children.Clear();
                    AddEmptyAnniversaryText("Сначала выбери папку дневника в настройках редактора.");
                    ApplyLightThemeTileStyle();
                });
                return;
            }

            bool found = false;
            List<UIElement> cards = new List<UIElement>();
            var snapshot = diaryFiles.ToList();

            for (int years = 1; years <= 30; years++)
            {
                if (requestVersion != anniversaryRefreshVersion) return;
                DateTime date;
                try { date = selectedDate.AddYears(-years); }
                catch { continue; }

                string key = date.ToString("yyyy-MM-dd");
                StorageFile file = null;
                foreach (var pair in snapshot)
                {
                    if (pair.Key == key) { file = pair.Value; break; }
                }
                if (file == null) continue;

                found = true;
                string text = String.Empty;
                try { text = await FileIO.ReadTextAsync(file); }
                catch { }

                Border card = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(255, 43, 47, 55)),
                    CornerRadius = new CornerRadius(0),
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 0, 0, 9),
                    Tag = file,
                    IsTapEnabled = true
                };
                ToolTipService.SetToolTip(card, YumantLocalization.T("Открыть запись"));
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(card,
                    YumantLocalization.T("Открыть запись за ") + date.ToString("d MMMM yyyy"));
                card.Tapped += AnniversaryCard_Tapped;
                StackPanel content = new StackPanel();
                TextBlock title = new TextBlock
                {
                    Text = date.ToString("d MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture) + " · " + years.ToString() + " " + YumantLocalization.T("г. назад"),
                    Foreground = GetAccentBrush(),
                    FontSize = 13,
                    FontWeight = Windows.UI.Text.FontWeights.SemiBold
                };
                TextBlock preview = new TextBlock
                {
                    Text = MakePreview(text),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 191, 197, 206)),
                    FontSize = 12,
                    Margin = new Thickness(0, 6, 0, 0)
                };
                content.Children.Add(title);
                content.Children.Add(preview);
                card.Child = content;
                cards.Add(card);
            }


            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (requestVersion != anniversaryRefreshVersion) return;
                AnniversaryPanel.Children.Clear();
                if (found)
                {
                    foreach (UIElement card in cards) AnniversaryPanel.Children.Add(card);
                }
                else
                {
                    AddEmptyAnniversaryText(YumantLocalization.T("За ") + selectedDate.ToString("d MMMM", System.Globalization.CultureInfo.CurrentCulture) + " " + YumantLocalization.T("в прошлые годы записей пока нет."));
                }
                ApplyLightThemeTileStyle();
            });
        }


        private void AddEmptyAnniversaryText(string text)
        {
            TextBlock block = new TextBlock();
            block.Text = YumantLocalization.T(text);
            block.TextWrapping = TextWrapping.Wrap;
            block.FontSize = 13;
            block.Foreground = new SolidColorBrush(Color.FromArgb(255, 140, 146, 155));
            AnniversaryPanel.Children.Add(block);
        }

        private string RemoveSquareBracketedPreviewContent(string text)
        {
            if (String.IsNullOrEmpty(text)) return String.Empty;
            string value = text;

            // Remove reference-style link definitions and complete inline links,
            // including their destinations, before stripping all bracket contents.
            value = Regex.Replace(value, @"^[ \t]{0,3}\[[^\]]+\]:[^\r\n]*", String.Empty, RegexOptions.Multiline);
            value = Regex.Replace(value,
                @"!?\[(?:[^\[\]]|\[[^\[\]]*\])*\]\((?:<[^>]+>|(?:[^()]|\([^()]*\))*)\)",
                String.Empty);
            value = Regex.Replace(value,
                @"!\[(?:[^\[\]]|\[[^\[\]]*\])*\]", String.Empty);

            // A single pass removes every square-bracketed fragment, including
            // nested wiki links and ordinary tags, without repeated regex scans.
            StringBuilder result = new StringBuilder(value.Length);
            int bracketDepth = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (ch == '[')
                {
                    bracketDepth++;
                    continue;
                }
                if (ch == ']' && bracketDepth > 0)
                {
                    bracketDepth--;
                    continue;
                }
                if (bracketDepth == 0)
                    result.Append(ch);
            }

            return result.ToString();
        }

        private string MakePreview(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return YumantLocalization.T("Пустая запись.");
            string previewSource = RemoveSquareBracketedPreviewContent(text);
            string clean = StripMarkdownFormatting(previewSource);
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
            if (clean.Length > 650) clean = clean.Substring(0, 650) + "...";
            return clean;
        }

        private async void AnniversaryCard_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Border card = sender as Border;
            if (card == null) return;
            StorageFile file = card.Tag as StorageFile;
            if (file != null)
                await OpenEditorAsync(file);
            if (e != null) e.Handled = true;
        }

        private void PreviousMonth_Click(object sender, RoutedEventArgs e)
        {
            animateNextDiaryCalendarText = true;
            diaryCalendarTextDirection = -1.0;
            diaryTextAnimationDirection = -1.0;
            calendarMonth = calendarMonth.AddMonths(-1);
            BuildHomeCalendar();
        }

        private void NextMonth_Click(object sender, RoutedEventArgs e)
        {
            animateNextDiaryCalendarText = true;
            diaryCalendarTextDirection = 1.0;
            diaryTextAnimationDirection = 1.0;
            calendarMonth = calendarMonth.AddMonths(1);
            BuildHomeCalendar();
        }

        // Кнопка «Сегодня» в шапке календаря возвращает календарь к текущему
        // месяцу и синхронизирует выбранную дату с плиткой дневника.
        private async void TodayCalendarButton_Click(object sender, RoutedEventArgs e)
        {
            showingDiaryYearStats = false;
            calendarMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            diaryTextAnimationDirection = 1.0;
            await ResetTodayTileToCurrentDateAsync();
        }

        private void AnimateDiaryTextSwap(TextBlock textBlock, string newText, double direction)
        {
            if (textBlock == null) return;
            string value = newText ?? String.Empty;
            if (String.Equals(textBlock.Text, value, StringComparison.Ordinal)) return;

            textBlock.Text = value;
            AnimateDiaryTextElement(textBlock, direction);
        }

        private void AnimateDiaryTextElement(TextBlock textBlock, double direction)
        {
            if (textBlock == null) return;

            Storyboard previous;
            if (diaryTextAnimations.TryGetValue(textBlock, out previous))
            {
                previous.Stop();
                diaryTextAnimations.Remove(textBlock);
            }

            TranslateTransform transform = textBlock.RenderTransform as TranslateTransform;
            if (transform == null)
            {
                transform = new TranslateTransform();
                textBlock.RenderTransform = transform;
            }

            double startOffset = direction < 0 ? -8.0 : 8.0;
            transform.X = startOffset;
            textBlock.Opacity = 0.0;

            Storyboard animation = new Storyboard();
            DoubleAnimation fade = new DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(220),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fade, textBlock);
            Storyboard.SetTargetProperty(fade, "Opacity");
            animation.Children.Add(fade);

            DoubleAnimation slide = new DoubleAnimation
            {
                From = startOffset,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(220),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(slide, transform);
            Storyboard.SetTargetProperty(slide, "X");
            animation.Children.Add(slide);

            animation.Completed += delegate
            {
                Storyboard activeAnimation;
                if (diaryTextAnimations.TryGetValue(textBlock, out activeAnimation) &&
                    Object.ReferenceEquals(activeAnimation, animation))
                {
                    textBlock.Opacity = 1.0;
                    transform.X = 0.0;
                    diaryTextAnimations.Remove(textBlock);
                }
            };
            diaryTextAnimations[textBlock] = animation;
            animation.Begin();
        }

        private void BuildHomeCalendar()
        {
            if (HomeCalendarGrid == null) return;
            bool animateCalendarText = animateNextDiaryCalendarText;
            double calendarTextDirection = diaryCalendarTextDirection;
            animateNextDiaryCalendarText = false;
            bool showTwoMonths = calendarExpandedForTwoMonths && TodayTile != null &&
                TodayTile.Visibility == Visibility.Collapsed;

            HomeCalendarContentGrid.ColumnDefinitions.Clear();
            if (showTwoMonths)
            {
                HomeCalendarContentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                HomeCalendarContentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(HomeCalendarGrid, 0);
                Grid.SetColumn(HomeCalendarSecondGrid, 1);
                Grid.SetColumnSpan(YearlyDiaryStatsScrollViewer, 2);
            }
            else
            {
                HomeCalendarContentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(HomeCalendarGrid, 0);
                Grid.SetColumn(HomeCalendarSecondGrid, 0);
                Grid.SetColumnSpan(YearlyDiaryStatsScrollViewer, 1);
            }

            HomeCalendarGrid.Visibility = showingDiaryYearStats ? Visibility.Collapsed : Visibility.Visible;
            HomeCalendarSecondGrid.Visibility = showTwoMonths && !showingDiaryYearStats
                ? Visibility.Visible : Visibility.Collapsed;
            string monthTitle = showingDiaryYearStats
                ? YumantLocalization.T("Календарь")
                : (showTwoMonths
                    ? calendarMonth.AddMonths(-1).ToString("MMMM yyyy") + " — " + calendarMonth.ToString("MMMM yyyy")
                    : calendarMonth.ToString("MMMM yyyy"));
            AnimateDiaryTextSwap(MonthTitleText, monthTitle, calendarTextDirection);
            CalendarMonthNavigationPanel.Visibility = showingDiaryYearStats
                ? Visibility.Collapsed
                : Visibility.Visible;

            if (showTwoMonths)
            {
                BuildCalendarMonthGrid(HomeCalendarGrid, calendarMonth.AddMonths(-1), animateCalendarText, calendarTextDirection);
                BuildCalendarMonthGrid(HomeCalendarSecondGrid, calendarMonth, animateCalendarText, calendarTextDirection);
            }
            else
            {
                HomeCalendarSecondGrid.Children.Clear();
                HomeCalendarSecondGrid.RowDefinitions.Clear();
                HomeCalendarSecondGrid.ColumnDefinitions.Clear();
                BuildCalendarMonthGrid(HomeCalendarGrid, calendarMonth, animateCalendarText, calendarTextDirection);
            }
            ApplyLightThemeTileStyle();
        }

        private void BuildCalendarMonthGrid(Grid target, DateTime month, bool animateText, double animationDirection)
        {
            if (target == null) return;
            List<TextBlock> calendarDayText = new List<TextBlock>();
            target.Children.Clear();
            target.RowDefinitions.Clear();
            target.ColumnDefinitions.Clear();

            for (int i = 0; i < 7; i++)
                target.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            target.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25) });
            target.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            string[] weekdays = YumantLocalization.IsEnglish
                ? new string[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" }
                : new string[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };
            for (int i = 0; i < 7; i++)
            {
                TextBlock weekday = new TextBlock();
                weekday.Text = weekdays[i];
                weekday.FontSize = 11;
                weekday.Foreground = new SolidColorBrush(Color.FromArgb(255, 140, 146, 155));
                weekday.HorizontalAlignment = HorizontalAlignment.Center;
                weekday.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(weekday, i);
                Grid.SetRow(weekday, 0);
                target.Children.Add(weekday);
            }

            Grid daysGrid = new Grid();
            for (int i = 0; i < 7; i++)
                daysGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 6; i++)
                daysGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            int firstDay = ((int)month.DayOfWeek + 6) % 7;
            int daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
            for (int day = 1; day <= daysInMonth; day++)
            {
                DateTime date = new DateTime(month.Year, month.Month, day);
                int index = firstDay + day - 1;
                int row = index / 7;
                int column = index % 7;

                StackPanel cell = new StackPanel();
                cell.VerticalAlignment = VerticalAlignment.Center;
                cell.HorizontalAlignment = HorizontalAlignment.Center;

                TextBlock number = new TextBlock();
                number.Text = day.ToString();
                number.FontSize = 14;
                number.Foreground = new SolidColorBrush(
                    date.Date == DateTime.Today
                        ? GetHomeAccentTextColor()
                        : Color.FromArgb(255, 220, 220, 220));
                number.FontWeight = date.Date == DateTime.Today
                    ? Windows.UI.Text.FontWeights.SemiBold : Windows.UI.Text.FontWeights.Normal;
                number.HorizontalAlignment = HorizontalAlignment.Center;
                calendarDayText.Add(number);

                // Текущая дата выделяется только цветом и начертанием числа.
                // Отдельная рамка вокруг ячейки не создаётся.
                cell.Children.Add(number);

                TextBlock dot = new TextBlock();
                int wordCount = 0;
                diaryWordCounts.TryGetValue(date.ToString("yyyy-MM-dd"), out wordCount);
                if (wordCount >= 300) dot.Text = "●●●";
                else if (wordCount >= 200) dot.Text = "●●";
                else if (wordCount > 0) dot.Text = "●";
                else dot.Text = " ";
                dot.FontSize = 7;
                dot.Foreground = GetAccentBrush();
                dot.HorizontalAlignment = HorizontalAlignment.Center;
                calendarDayText.Add(dot);

                cell.Children.Add(dot);
                Grid daySurface = new Grid();
                daySurface.Background = new SolidColorBrush(Colors.Transparent);
                daySurface.Tag = date;
                daySurface.Margin = new Thickness(1);
                daySurface.IsTapEnabled = true;
                daySurface.Children.Add(cell);
                daySurface.Tapped += CalendarDate_Tapped;
                Grid.SetRow(daySurface, row);
                Grid.SetColumn(daySurface, column);
                daysGrid.Children.Add(daySurface);
            }
            Grid.SetRow(daysGrid, 1);
            Grid.SetColumnSpan(daysGrid, 7);
            target.Children.Add(daysGrid);

            if (animateText)
            {
                foreach (TextBlock dayText in calendarDayText)
                    AnimateDiaryTextElement(dayText, animationDirection);
            }
        }


        private async void CalendarDate_Tapped(object sender, TappedRoutedEventArgs e)
        {
            Grid daySurface = sender as Grid;
            if (daySurface == null) return;

            DateTime date = (DateTime)daySurface.Tag;

            // Календарь только выбирает дату. Он никогда не открывает редактор
            // и не создаёт файл дневника — это можно сделать отдельной кнопкой
            // «Открыть запись» на соседней плитке.
            double animationDirection = date.Date < displayedDiaryDate.Date ? -18 : 18;
            displayedDiaryDate = date.Date;
            diaryTextAnimationDirection = animationDirection < 0 ? -1.0 : 1.0;


            await UpdateTodayPreviewAsync();
            var anniversaryRefresh = UpdateAnniversariesAsync();
        }

        private async void TodayPreviousDay_Click(object sender, RoutedEventArgs e)
        {
            if (displayedDiaryDate.Date > DateTime.MinValue.Date)
            {
                displayedDiaryDate = displayedDiaryDate.AddDays(-1);
                diaryTextAnimationDirection = -1.0;
                await UpdateTodayPreviewAsync();
                var anniversaryRefresh = UpdateAnniversariesAsync();
            }
        }

        private async void TodayNextDay_Click(object sender, RoutedEventArgs e)
        {
            if (displayedDiaryDate.Date < DateTime.MaxValue.Date)
            {
                displayedDiaryDate = displayedDiaryDate.AddDays(1);
                diaryTextAnimationDirection = 1.0;
                await UpdateTodayPreviewAsync();
                var anniversaryRefresh = UpdateAnniversariesAsync();
            }
        }

        private void DiaryCalendarStatsHeader_Tapped(object sender, TappedRoutedEventArgs e)
        {
            DiaryCalendarStatsToggle_Click(sender, null);
            if (e != null) e.Handled = true;
        }

        private void DiaryCalendarStatsToggle_Click(object sender, RoutedEventArgs e)
        {
            showingDiaryYearStats = !showingDiaryYearStats;
            YearlyDiaryStatsScrollViewer.Visibility = showingDiaryYearStats ? Visibility.Visible : Visibility.Collapsed;
            if (showingDiaryYearStats)
            {
                HomeCalendarGrid.Visibility = Visibility.Collapsed;
                HomeCalendarSecondGrid.Visibility = Visibility.Collapsed;
                AnimateDiaryTextSwap(MonthTitleText, "Календарь", diaryCalendarTextDirection);
                CalendarMonthNavigationPanel.Visibility = Visibility.Collapsed;
                BuildYearlyDiaryStats();
            }
            else
            {
                BuildHomeCalendar();
            }
        }

        private void BuildYearlyDiaryStats()
        {
            if (YearlyDiaryStatsPanel == null) return;
            YearlyDiaryStatsPanel.Children.Clear();
            var years = new SortedDictionary<int, int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
            foreach (var pair in diaryFiles)
            {
                DateTime date;
                if (!DateTime.TryParseExact(pair.Key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date)) continue;
                YumantCache.CacheEntry entry;
                if (!YumantCache.Files.TryGetValue(pair.Value.Path, out entry)) continue;
                if (!years.ContainsKey(date.Year)) years[date.Year] = 0;
                years[date.Year] += entry.WordCount;
            }
            if (years.Count == 0)
            {
                YearlyDiaryStatsPanel.Children.Add(new TextBlock { Text = YumantLocalization.T("Пока нет годовой статистики дневника."), Foreground = new SolidColorBrush(Colors.Gray), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
                ApplyLightThemeTileStyle();
                return;
            }
            foreach (var year in years)
            {
                int notes = diaryFiles.Keys.Count(k => k.StartsWith(year.Key.ToString() + "-", StringComparison.Ordinal));
                Border card = new Border { Background = new SolidColorBrush(Color.FromArgb(255, 48, 48, 48)), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8) };
                StackPanel content = new StackPanel();
                content.Children.Add(new TextBlock { Text = year.Key.ToString(), FontSize = 20, Foreground = GetAccentBrush(), FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe UI Semibold") });
                content.Children.Add(new TextBlock { Text = year.Value.ToString("N0") + " " + YumantLocalization.T("слов") + " · " + notes.ToString("N0") + " " + YumantLocalization.T("записей"), FontSize = 14, Foreground = new SolidColorBrush(Colors.White), Margin = new Thickness(0, 4, 0, 0) });
                card.Child = content;
                YearlyDiaryStatsPanel.Children.Add(card);
            }
            ApplyLightThemeTileStyle();
        }

        private async void TodayOpenButton_Click(object sender, RoutedEventArgs e)
        {
            if (diaryFolder == null)
            {
                Windows.UI.Popups.MessageDialog dialog = new Windows.UI.Popups.MessageDialog(YumantLocalization.T("Сначала выбери папку дневника в параметрах редактора."));
                await dialog.ShowAsync();
                return;
            }

            string key = displayedDiaryDate.Date.ToString("yyyy-MM-dd");
            StorageFile file;

            if (!diaryFiles.TryGetValue(key, out file))
            {
                file = await diaryFolder.CreateFileAsync(key + ".md", CreationCollisionOption.OpenIfExists);
                diaryFiles[key] = file;
                allDiaryFiles[file.Path] = file;
                if (diaryFolder != null) diaryScanFolders[diaryFolder.Path] = diaryFolder;
                await YumantCache.SaveDiaryIndexAsync(diaryFolder, diaryFiles);
                await YumantCache.SaveDiaryAllFilesAsync(diaryFolder, allDiaryFiles);
                await YumantCache.SaveDiaryFoldersAsync(diaryFolder, diaryScanFolders.Values);
            }
            await UpdateTodayPreviewAsync();
            var anniversaryRefresh = UpdateAnniversariesAsync();
            await OpenEditorAsync(file);
        }

        // Возврат из открытого проекта к общему списку всех проектов.
        // Используется кнопкой ProjectsRootButton из HomePage.xaml.
        private async void ProjectsRoot_Click(object sender, RoutedEventArgs e)
        {
            currentProjectFolder = null;
            currentProjectBrowseFolder = null;
            projectBrowseFolderStack.Clear();
            await RefreshProjectsFromCacheAsync(null);
        }

        private async void ChooseProjectsFolder_Click(object sender, RoutedEventArgs e)
        {
            FolderPicker picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add("*");

            StorageFolder folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;

            string errorMessage = null;

            try
            {
                string previousProjectsPath = projectsFolder == null ? null : projectsFolder.Path;
                await YumantCache.LoadAsync();
                if (!String.IsNullOrEmpty(previousProjectsPath) &&
                    !String.Equals(previousProjectsPath, folder.Path, StringComparison.OrdinalIgnoreCase))
                {
                    YumantCache.RemovePathTree(previousProjectsPath);
                    await YumantCache.SaveAsync();
                }

                StorageApplicationPermissions.FutureAccessList.AddOrReplace(ProjectsToken, folder);
                SaveSetting(ProjectsFolderTokenKey, ProjectsToken);
                projectsFolder = folder;
                projectFolderCache.Clear();
                projectFilesByFolder.Clear();
                projectRootFilesCache.Clear();
                projectFolderCacheLoaded = false;
                projectRootFilesCacheLoaded = false;
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось подключить папку проектов:\n" + ex.Message;
            }

            if (errorMessage != null)
            {
                Windows.UI.Popups.MessageDialog dialog = new Windows.UI.Popups.MessageDialog(YumantLocalization.T(errorMessage));
                await dialog.ShowAsync();
                return;
            }

            await SyncDiskInBackgroundAsync(true);
        }

        private void ProjectsAdd_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout menu = new MenuFlyout();
            if (currentProjectFolder == null)
            {
                MenuFlyoutItem newProject = new MenuFlyoutItem { Text = YumantLocalization.T("Новый проект") };

                MetroInteractionEffects.SetIsEnabled(newProject, true);
                newProject.Click += CreateProject_Click;
                menu.Items.Add(newProject);
                MenuFlyoutItem newFile = new MenuFlyoutItem { Text = YumantLocalization.T("Новый файл в корне") };

                MetroInteractionEffects.SetIsEnabled(newFile, true);
                newFile.Click += async (s, args) =>
                {
                    if (projectsFolder != null) await CreateProjectFileAsync(projectsFolder);
                };
                menu.Items.Add(newFile);
            }
            else
            {
                StorageFolder target = currentProjectBrowseFolder ?? currentProjectFolder;
                MenuFlyoutItem newFolder = new MenuFlyoutItem { Text = YumantLocalization.T("Новая папка") };

                MetroInteractionEffects.SetIsEnabled(newFolder, true);
                newFolder.Click += async (s, args) => await CreateProjectSubfolderAsync(target);
                menu.Items.Add(newFolder);
                MenuFlyoutItem newFile = new MenuFlyoutItem { Text = YumantLocalization.T("Новый файл") };

                MetroInteractionEffects.SetIsEnabled(newFile, true);
                newFile.Click += async (s, args) => await CreateProjectFileAsync(target);
                menu.Items.Add(newFile);
            }
            if (CreateProjectButton != null)
            {
                ApplyHomeThemeToMenuFlyout(menu);
                menu.ShowAt(CreateProjectButton);
            }
        }

        private void ApplyPendingSearchQueryBeforeInitialSync()
        {
            if (pendingSearchQueryAfterStorage == null)
                return;

            string query = pendingSearchQueryAfterStorage;
            pendingSearchQueryAfterStorage = null;

            string destination;
            if (String.Equals(currentHomePageKey, "Notes", StringComparison.OrdinalIgnoreCase) &&
                IsHomePageAvailable("Notes"))
                destination = "Notes";
            else if (IsHomePageAvailable("Projects"))
                destination = "Projects";
            else if (IsHomePageAvailable("Notes"))
                destination = "Notes";
            else
                return;

            currentHomePageKey = destination;
            SetActiveSearchScopeForPage(destination);

            isUpdatingSearchAdapter = true;
            if (destination == "Projects" && ProjectsSearchBox != null)
                ProjectsSearchBox.Text = query;
            else if (destination == "Notes" && ProjectNotesSearchBox != null)
                ProjectNotesSearchBox.Text = query;
            isUpdatingSearchAdapter = false;

            // The normal startup pipeline now renders the selected section:
            // Notes right below, Projects after the initial cached disk scan.
            RebuildHomePageItems();
        }

        private void ApplyExternalSearchQuery(string query)
        {
            string destination;
            if (String.Equals(currentHomePageKey, "Notes", StringComparison.OrdinalIgnoreCase) &&
                IsHomePageAvailable("Notes"))
            {
                destination = "Notes";
            }
            else if (IsHomePageAvailable("Projects"))
            {
                destination = "Projects";
            }
            else if (IsHomePageAvailable("Notes"))
            {
                destination = "Notes";
            }
            else
            {
                return;
            }

            bool alreadyOnDestination = String.Equals(
                currentHomePageKey, destination, StringComparison.OrdinalIgnoreCase);

            // Set the hidden query adapter before the page refresh so only one
            // cached list refresh is started, even on slower ARM devices.
            isUpdatingSearchAdapter = true;
            if (destination == "Projects" && ProjectsSearchBox != null)
                ProjectsSearchBox.Text = query ?? String.Empty;
            else if (destination == "Notes" && ProjectNotesSearchBox != null)
                ProjectNotesSearchBox.Text = query ?? String.Empty;
            isUpdatingSearchAdapter = false;

            SetHomePage(destination);
            if (alreadyOnDestination)
            {
                if (destination == "Projects")
                {
                    if (currentProjectFolder != null)
                    {
                        var refresh = ShowProjectChaptersAsync(currentProjectFolder);
                    }
                    else
                    {
                        var refresh = RefreshProjectsFromCacheAsync(null);
                    }
                }
                else
                {
                    var refresh = RefreshProjectNotesPageAsync();
                }
            }
        }

        private void SetActiveSearchScopeForPage(string pageKey)
        {
            if (String.Equals(pageKey, "Projects", StringComparison.OrdinalIgnoreCase))
                activeSearchScope = SearchScopeProjects;
            else if (String.Equals(pageKey, "Notes", StringComparison.OrdinalIgnoreCase))
                activeSearchScope = SearchScopeNotes;
            else
                activeSearchScope = SearchScopeNone;
        }

        private void RegisterHomeSearchPane()
        {
            if (isSearchPaneRegistered) return;
            try
            {
                homeSearchPane = SearchPane.GetForCurrentView();
                if (homeSearchPane == null) return;
                homeSearchPane.QuerySubmitted -= HomeSearchPane_QuerySubmitted;
                homeSearchPane.QuerySubmitted += HomeSearchPane_QuerySubmitted;
                isSearchPaneRegistered = true;
            }
            catch
            {
                homeSearchPane = null;
                isSearchPaneRegistered = false;
            }
        }

        private void UnregisterHomeSearchPane()
        {
            if (homeSearchPane != null && isSearchPaneRegistered)
            {
                try { homeSearchPane.QuerySubmitted -= HomeSearchPane_QuerySubmitted; }
                catch { }
            }
            homeSearchPane = null;
            isSearchPaneRegistered = false;
        }

        private void ShowHomeSearchPane(int scope)
        {
            activeSearchScope = scope;
            RegisterHomeSearchPane();
            try
            {
                if (homeSearchPane != null)
                    homeSearchPane.Show();
            }
            catch { }
        }

        private void ProjectsSearchButton_Click(object sender, RoutedEventArgs e)
        {
            ShowHomeSearchPane(SearchScopeProjects);
        }

        private void ProjectNotesSearchButton_Click(object sender, RoutedEventArgs e)
        {
            ShowHomeSearchPane(SearchScopeNotes);
        }

        private void HomeSearchPane_QuerySubmitted(SearchPane sender, SearchPaneQuerySubmittedEventArgs args)
        {
            string query = args == null || args.QueryText == null ? String.Empty : args.QueryText.Trim();
            int scope = activeSearchScope;
            if (scope == SearchScopeNone)
            {
                if (IsHomePageSelected("Projects")) scope = SearchScopeProjects;
                else if (IsHomePageSelected("Notes")) scope = SearchScopeNotes;
            }

            // Hidden TextBoxes are only adapters to the already-tested filter pipeline.
            // The visible UI is the native Windows SearchPane, not an in-page search field.
            if (scope == SearchScopeProjects && ProjectsSearchBox != null)
                ProjectsSearchBox.Text = query;
            else if (scope == SearchScopeNotes && ProjectNotesSearchBox != null)
                ProjectNotesSearchBox.Text = query;
        }

        private void ProjectsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (isUpdatingSearchAdapter) return;
            if (currentProjectFolder == null)
            {
                var ignored = RefreshProjectsFromCacheAsync(null);
            }
            else
            {
                var ignored = ShowProjectChaptersAsync(currentProjectFolder);
            }
        }

        private void ProjectNotesSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (isUpdatingSearchAdapter) return;
            var ignored = RefreshProjectNotesPageAsync();
        }

        private bool ContainsSearchText(string value, string query)
        {
            return !String.IsNullOrEmpty(value) && !String.IsNullOrEmpty(query) &&
                value.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private async void CreateProject_Click(object sender, RoutedEventArgs e)
        {
            if (projectsFolder == null)
            {
                await ShowMessageAsync("Сначала выбери папку, внутри которой будут храниться проекты.");
                return;
            }

            await EnsureProjectFolderCacheAsync();
            string name = await ShowTextInputAsync("Новый проект", "Название проекта");
            if (name == null) return;
            name = name.Trim();

            if (String.IsNullOrWhiteSpace(name)) { await ShowMessageAsync("Введи название проекта."); return; }
            if (!IsValidStorageName(name)) { await ShowMessageAsync("Название содержит недопустимые символы."); return; }

            string errorMessage = null;
            StorageFolder createdFolder = null;
            StorageFolder parentFolder = currentProjectFolder == null ? projectsFolder : (currentProjectBrowseFolder ?? currentProjectFolder);
            try
            {
                createdFolder = await parentFolder.CreateFolderAsync(name, CreationCollisionOption.FailIfExists);
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось создать проект.\n\nВозможно, проект с таким названием уже существует.\n\n" + ex.Message;
            }

            if (errorMessage != null)
            {
                await ShowMessageAsync(errorMessage);
                return;
            }

            if (createdFolder != null)
            {
                projectFilesByFolder[createdFolder.Path] = new List<StorageFile>();
                if (String.Equals(parentFolder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase))
                {
                    projectFolderCache[createdFolder.Name] = createdFolder;
                    projectFolderCacheLoaded = true;
                    await SaveProjectFolderIndexAsync();
                    await RefreshProjectsFromCacheAsync(null);
                }
                else
                {
                    await ShowProjectChaptersAsync(parentFolder);
                }
            }
        }

        private async Task<string> ShowTextInputAsync(string title, string placeholder, string confirmLabel = "Создать", string initialText = null)
        {
            Popup popup = new Popup();
            Border border = new Border { Width = 360, Padding = new Thickness(20), Background = new SolidColorBrush(Color.FromArgb(255, 43, 47, 55)), BorderBrush = new SolidColorBrush(Color.FromArgb(255, 75, 80, 90)), BorderThickness = new Thickness(1) };
            StackPanel panel = new StackPanel();
            TextBlock heading = new TextBlock { Text = YumantLocalization.T(title), FontSize = 20, Foreground = new SolidColorBrush(Colors.White), Margin = new Thickness(0, 0, 0, 15) };
            TextBox input = new TextBox { PlaceholderText = YumantLocalization.T(placeholder), FontSize = 15 };
            if (!String.IsNullOrEmpty(initialText)) input.Text = initialText;
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            AppBarButton cancel = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                IsCompact = true,
                Label = YumantLocalization.T("Отмена"),
                Icon = new SymbolIcon(Symbol.Cancel),
                Margin = new Thickness(0, 0, 8, 0),
            };
            AppBarButton create = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                IsCompact = true,
                Label = YumantLocalization.T("Подтвердить"),
                Icon = new SymbolIcon(Symbol.Accept),
                Foreground = GetAccentBrush(),
            };
            ToolTipService.SetToolTip(cancel, YumantLocalization.T("Отмена"));
            ToolTipService.SetToolTip(create, YumantLocalization.T(confirmLabel));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(cancel, YumantLocalization.T("Отмена"));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(create, YumantLocalization.T(confirmLabel));

            buttons.Children.Add(cancel);
            buttons.Children.Add(create);
            panel.Children.Add(heading);
            panel.Children.Add(input);
            panel.Children.Add(buttons);
            border.Child = panel;
            popup.Child = border;

            Windows.Foundation.Rect bounds = Window.Current.Bounds;
            popup.HorizontalOffset = Math.Max(0, (bounds.Width - 360) / 2);
            popup.VerticalOffset = Math.Max(0, (bounds.Height - 170) / 2);

            TaskCompletionSource<string> completion = new TaskCompletionSource<string>();
            create.Click += (s, e) => { completion.TrySetResult(input.Text); popup.IsOpen = false; };
            cancel.Click += (s, e) => { completion.TrySetResult(null); popup.IsOpen = false; };

            ApplyHomeThemeToPopup(popup.Child as DependencyObject);
            popup.IsOpen = true;
            input.Focus(FocusState.Programmatic);
            return await completion.Task;
        }

        private bool IsValidStorageName(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return false;
            if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return false;
            if (name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0 || name.IndexOf(':') >= 0) return false;
            return true;
        }

        private async Task ShowMessageAsync(string message)
        {
            Windows.UI.Popups.MessageDialog dialog = new Windows.UI.Popups.MessageDialog(YumantLocalization.T(message));
            await dialog.ShowAsync();
        }

        private int CountWords(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            int count = 0;
            bool inWord = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i])) { inWord = false; }
                else if (!inWord) { inWord = true; count++; }
            }
            return count;
        }

        private void AddProjectCard(ProjectInfo project)
        {
            if (project == null || project.Folder == null) return;

            StackPanel item = new StackPanel
            {
                Tag = project.IsRoot ? null : (object)project.Folder,
                Margin = new Thickness(0, 0, 0, 6)
            };
            Border card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 36, 39, 45)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 58, 62, 70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(12, 10, 12, 10),
                Tag = project.Folder
            };
            card.RightTapped += ProjectCard_RightTapped;

            Grid layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel details = new StackPanel
            {
                Tag = project.Folder,
                IsTapEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel heading = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Image projectIcon = CreateProjectIconImage(GetProjectIcon(project.Folder), 34);
            projectIcon.Margin = new Thickness(0, 0, 13, 0);
            heading.Children.Add(projectIcon);
            heading.Children.Add(new TextBlock
            {
                Text = project.IsRoot ? YumantLocalization.T("Файлы в корне проектов") : project.Name,
                FontSize = 19,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 242, 242, 242)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            details.Children.Add(heading);

            string projectType = project.IsRoot ? String.Empty : GetProjectType(project.Folder);
            if (!String.IsNullOrWhiteSpace(projectType))
                details.Children.Add(new TextBlock
                {
                    Text = projectType,
                    FontSize = 12,
                    Margin = new Thickness(47, 2, 0, 0),
                    Foreground = GetAccentBrush()
                });

            string description = project.IsRoot ? String.Empty : GetProjectDescription(project.Folder);
            if (!String.IsNullOrWhiteSpace(description))
                details.Children.Add(new TextBlock
                {
                    Text = description,
                    FontSize = 12,
                    Margin = new Thickness(47, 3, 6, 0),
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 166, 172, 181)),
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 42
                });

            string statsText = project.FileCount == 0 ? YumantLocalization.T("Пока нет файлов") :
                project.WordCount.ToString("N0") + YumantLocalization.T(" слов  ·  ") + project.FileCount.ToString("N0") + YumantLocalization.T(" файлов") +
                (project.LastModified == DateTime.MinValue ? String.Empty : "  ·  " + project.LastModified.ToString("dd.MM.yyyy"));
            details.Children.Add(new TextBlock
            {
                Text = statsText,
                FontSize = 12,
                Margin = new Thickness(47, 4, 0, 0),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 143, 150, 160))
            });

            Border openProjectButton = CreateExplorerCardSurface(project.Folder, details);
            openProjectButton.Tapped += async (sender, args) => await ShowProjectChaptersAsync(project.Folder);
            openProjectButton.RightTapped += ProjectCard_RightTapped;
            Grid.SetColumn(openProjectButton, 0);
            layout.Children.Add(openProjectButton);
            if (!project.IsRoot && project.GoalWords > 0)
            {
                FrameworkElement progress = CreateProgressCircle((double)project.WordCount / project.GoalWords, 42);
                progress.VerticalAlignment = VerticalAlignment.Center;
                progress.Margin = new Thickness(10, 0, 12, 0);
                Grid.SetColumn(progress, 1);
                layout.Children.Add(progress);
                details.Children.Add(new TextBlock
                {
                    Text = YumantLocalization.T("Цель: ") + project.GoalWords.ToString("N0") + " слов",
                    FontSize = 11,
                    Margin = new Thickness(47, 3, 0, 0),
                    Foreground = GetAccentBrush()
                });
            }

            if (!project.IsRoot)
            {
                Border dragHandle = CreateExplorerDragHandle(ProjectsPanel, item, GetProjectFoldersOrderKey(projectsFolder));
                dragHandle.Margin = new Thickness(6, 0, 5, 0);
                Grid.SetColumn(dragHandle, 2);
                layout.Children.Add(dragHandle);
            }
            TextBlock openHint = new TextBlock
            {
                Text = "›",
                FontSize = 28,
                FontFamily = new FontFamily("Segoe UI Light"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 111, 118, 128)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 3, 0)
            };
            Grid.SetColumn(openHint, 3);
            layout.Children.Add(openHint);
            card.Child = layout;
            item.Children.Add(card);
            ProjectsPanel.Children.Add(item);
        }



        private async Task RegisterLastOpenedProjectFileAsync(StorageFolder projectFolder, bool isRoot)
        {
            if (projectFolder == null) return;
            try
            {
                await EnsureProjectFolderCacheAsync();
                StorageFile lastFile = await StorageApplicationPermissions.FutureAccessList.GetFileAsync(LastFileToken);
                if (!IsSupportedProjectFile(lastFile)) return;

                bool belongsToFolder = false;
                if (isRoot)
                {
                    string parent = System.IO.Path.GetDirectoryName(lastFile.Path);
                    belongsToFolder = String.Equals(parent, projectFolder.Path, StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    string prefix = projectFolder.Path.TrimEnd('\\', '/') + "\\";
                    belongsToFolder = lastFile.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                        lastFile.Path.StartsWith(projectFolder.Path.TrimEnd('\\', '/') + "/", StringComparison.OrdinalIgnoreCase);
                }
                if (!belongsToFolder) return;

                List<StorageFile> files;
                if (isRoot)
                {
                    files = projectRootFilesCache;
                    projectRootFilesCacheLoaded = true;
                }
                else if (!projectFilesByFolder.TryGetValue(projectFolder.Path, out files))
                {
                    files = await GetSupportedFilesRecursiveAsync(projectFolder);
                    projectFilesByFolder[projectFolder.Path] = files;
                }

                if (!files.Any(item => String.Equals(item.Path, lastFile.Path, StringComparison.OrdinalIgnoreCase)))
                    files.Add(lastFile);

                try
                {
                    var props = await lastFile.GetBasicPropertiesAsync();
                    YumantCache.CacheEntry cached;
                    if (!YumantCache.Files.TryGetValue(lastFile.Path, out cached) ||
                        cached.LastModified != props.DateModified.DateTime)
                    {
                        string text = await FileIO.ReadTextAsync(lastFile);
                        int words = await Task.Run(() => CountWords(text));
                        string projectName = isRoot ? null : projectFolder.Name;
                        YumantCache.Update(lastFile.Path, props.DateModified.DateTime, words, projectName);
                        await YumantCache.SaveAsync();
                    }
                }
                catch { }

                await SaveProjectFilesIndexAsync();
            }
            catch { }
        }

        private async Task NavigateToProjectBrowseFolderAsync(StorageFolder folder)
        {
            if (folder == null || currentProjectFolder == null) return;
            string rootPath = currentProjectFolder.Path.TrimEnd('\\', '/');
            string targetPath = folder.Path.TrimEnd('\\', '/');
            if (!String.Equals(targetPath, rootPath, StringComparison.OrdinalIgnoreCase) &&
                !targetPath.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase) &&
                !targetPath.StartsWith(rootPath + "/", StringComparison.OrdinalIgnoreCase)) return;

            List<StorageFolder> ancestry = new List<StorageFolder>();
            StorageFolder current = folder;
            while (current != null)
            {
                ancestry.Insert(0, current);
                if (String.Equals(current.Path.TrimEnd('\\', '/'), rootPath, StringComparison.OrdinalIgnoreCase))
                    break;
                try { current = await current.GetParentAsync(); }
                catch { current = null; }
            }
            if (ancestry.Count == 0 || !String.Equals(ancestry[0].Path.TrimEnd('\\', '/'), rootPath, StringComparison.OrdinalIgnoreCase))
                return;

            projectBrowseFolderStack.Clear();
            foreach (StorageFolder item in ancestry)
                projectBrowseFolderStack.Push(item);
            currentProjectBrowseFolder = folder;
            await ShowProjectChaptersAsync(currentProjectFolder);
        }

        private async void ProjectExplorerFolderCard_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            StorageFolder folder = element == null ? null : element.Tag as StorageFolder;
            if (folder == null || currentProjectFolder == null) return;
            await NavigateToProjectBrowseFolderAsync(folder);
        }

        private void ProjectsContentGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool projectAvailable = currentProjectFolder != null && projectsFolder != null &&
                !String.Equals(currentProjectFolder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase);
            ApplyProjectInfoPanelLayout(projectAvailable);
        }

        private void ApplyProjectInfoPanelLayout(bool projectAvailable)
        {
            if (ProjectsInfoPanel == null || ProjectsContentGrid == null ||
                ProjectsContentGrid.ColumnDefinitions.Count < 2 ||
                ProjectsContentGrid.RowDefinitions.Count < 2 ||
                ProjectsInfoPanelToggleButton == null || ProjectsExplorerScrollViewer == null)
                return;

            bool verticalLayout = ProjectsContentGrid.ActualHeight > ProjectsContentGrid.ActualWidth;
            bool showPanel = projectAvailable && projectInfoPanelVisible;

            ProjectsInfoPanelToggleButton.Visibility = projectAvailable
                ? Visibility.Visible : Visibility.Collapsed;
            ProjectsInfoPanel.Visibility = showPanel ? Visibility.Visible : Visibility.Collapsed;

            if (verticalLayout)
            {
                // В портретной ориентации файловый менеджер сверху, панель проекта снизу.
                ProjectsContentGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                ProjectsContentGrid.ColumnDefinitions[1].Width = new GridLength(0);
                ProjectsContentGrid.RowDefinitions[0].Height = showPanel
                    ? new GridLength(2, GridUnitType.Star)
                    : new GridLength(1, GridUnitType.Star);
                ProjectsContentGrid.RowDefinitions[1].Height = showPanel
                    ? new GridLength(3, GridUnitType.Star)
                    : new GridLength(0);

                Grid.SetRow(ProjectsExplorerScrollViewer, 0);
                Grid.SetColumn(ProjectsExplorerScrollViewer, 0);
                Grid.SetColumnSpan(ProjectsExplorerScrollViewer, 2);
                Grid.SetRowSpan(ProjectsExplorerScrollViewer, 1);

                Grid.SetRow(ProjectsInfoPanel, 1);
                Grid.SetColumn(ProjectsInfoPanel, 0);
                Grid.SetColumnSpan(ProjectsInfoPanel, 2);
                Grid.SetRowSpan(ProjectsInfoPanel, 1);
                ProjectsInfoPanel.Margin = new Thickness(0, 12, 0, 0);
            }
            else
            {
                // В горизонтальной ориентации сохраняем пропорцию файловый менеджер/панель 60/40.
                ProjectsContentGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
                ProjectsContentGrid.RowDefinitions[1].Height = new GridLength(0);
                ProjectsContentGrid.ColumnDefinitions[0].Width = showPanel
                    ? new GridLength(3, GridUnitType.Star)
                    : new GridLength(1, GridUnitType.Star);
                ProjectsContentGrid.ColumnDefinitions[1].Width = showPanel
                    ? new GridLength(2, GridUnitType.Star)
                    : new GridLength(0);

                Grid.SetRow(ProjectsExplorerScrollViewer, 0);
                Grid.SetColumn(ProjectsExplorerScrollViewer, 0);
                Grid.SetColumnSpan(ProjectsExplorerScrollViewer, 1);
                Grid.SetRowSpan(ProjectsExplorerScrollViewer, 1);

                Grid.SetRow(ProjectsInfoPanel, 0);
                Grid.SetColumn(ProjectsInfoPanel, 1);
                Grid.SetColumnSpan(ProjectsInfoPanel, 1);
                Grid.SetRowSpan(ProjectsInfoPanel, 1);
                ProjectsInfoPanel.Margin = new Thickness(12, 0, 0, 0);
            }

            string label = showPanel ? "Скрыть панель проекта" : "Показать панель проекта";
            ToolTipService.SetToolTip(ProjectsInfoPanelToggleButton, YumantLocalization.T(label));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(
                ProjectsInfoPanelToggleButton, YumantLocalization.T(label));
        }

        private void ProjectsInfoPanelToggle_Click(object sender, RoutedEventArgs e)
        {
            projectInfoPanelVisible = !projectInfoPanelVisible;
            SaveSetting("Yumant_ShowProjectInfoPanel", projectInfoPanelVisible);
            bool projectAvailable = currentProjectFolder != null && projectsFolder != null &&
                !String.Equals(currentProjectFolder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase);
            ApplyProjectInfoPanelLayout(projectAvailable);
        }

        private void UpdateProjectInfoPanel(StorageFolder projectFolder, int fileCount, int wordCount, int goalWords)
        {
            if (projectFolder == null || ProjectsInfoNameText == null) return;

            ProjectsInfoNameText.Text = projectFolder.Name;

            if (ProjectsInfoIconImage != null)
            {
                Image projectIcon = CreateProjectIconImage(GetProjectIcon(projectFolder), 42);
                ProjectsInfoIconImage.Source = projectIcon.Source;
            }

            string projectType = GetProjectType(projectFolder);
            if (ProjectsInfoTypeText != null)
                ProjectsInfoTypeText.Text = String.IsNullOrWhiteSpace(projectType)
                    ? YumantLocalization.T("Не указан") : projectType;

            string projectDescription = GetProjectDescription(projectFolder);
            if (ProjectsInfoDescriptionText != null)
                ProjectsInfoDescriptionText.Text = String.IsNullOrWhiteSpace(projectDescription)
                    ? YumantLocalization.T("Описание не добавлено") : projectDescription;

            ProjectsInfoWordsText.Text = wordCount.ToString("N0");
            ProjectsInfoFilesText.Text = fileCount.ToString("N0");

            // ГОСТ Р 7.0.3-2006: 40 000 печатных знаков — около 22–23
            // машинописных страниц. Для приблизительного пересчёта слов
            // используем округлённую оценку около 300 слов на страницу.
            int approximateBookPages = wordCount <= 0
                ? 0
                : (int)Math.Ceiling(wordCount / 300.0);
            if (ProjectsInfoPagesText != null)
                ProjectsInfoPagesText.Text = approximateBookPages.ToString("N0");

            if (ProjectsInfoGoalValueText != null)
            {
                if (goalWords > 0)
                {
                    int goalPercent = (int)Math.Round((double)wordCount * 100.0 / goalWords);
                    ProjectsInfoGoalValueText.Text = wordCount.ToString("N0") + " / " +
                        goalWords.ToString("N0") + " · " + goalPercent.ToString() + "%";
                }
                else
                {
                    ProjectsInfoGoalValueText.Text = wordCount.ToString("N0") + " / —";
                }
            }

            currentProjectInfoWordCount = wordCount;
            currentProjectInfoGoalWords = goalWords;
        }

        private void ProjectsInfoGoal_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (currentProjectFolder == null || projectsFolder == null ||
                String.Equals(currentProjectFolder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase))
                return;
            e.Handled = true;
            var ignored = SetProjectGoalAsyncFromInfoPanel();
        }

        private async Task SetProjectGoalAsyncFromInfoPanel()
        {
            if (currentProjectFolder != null)
                await SetProjectGoalAsync(currentProjectFolder);
        }

        private void ProjectsInfoNoteTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (isLoadingProjectSidebarNote || currentProjectSidebarNoteProjectFolder == null ||
                ProjectsInfoNoteTextBox == null || projectSidebarNoteSaveTimer == null)
                return;

            projectSidebarNoteDirty = true;
            projectSidebarNoteSaveTimer.Stop();
            projectSidebarNoteSaveTimer.Start();
        }

        private async void ProjectSidebarNoteSaveTimer_Tick(object sender, object e)
        {
            if (projectSidebarNoteSaveTimer != null)
                projectSidebarNoteSaveTimer.Stop();
            await SaveCurrentProjectSidebarNoteAsync();
        }

        private async Task<StorageFolder> GetExistingProjectNotesFolderAsync()
        {
            if (projectNotesRootFolder == null)
            {
                try
                {
                    object token = ReadSetting(ProjectNotesRootTokenKey);
                    if (token != null)
                        projectNotesRootFolder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token.ToString());
                }
                catch { projectNotesRootFolder = null; }
            }

            if (projectNotesRootFolder == null)
            {
                try
                {
                    object legacyToken = ReadSetting(LegacyProjectNotesRootTokenKey);
                    if (legacyToken != null)
                    {
                        StorageFolder legacy = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(legacyToken.ToString());
                        if (legacy != null)
                        {
                            try
                            {
                                StorageFolder parent = await legacy.GetParentAsync();
                                projectNotesRootFolder = parent ?? legacy;
                            }
                            catch { projectNotesRootFolder = legacy; }
                        }
                    }
                }
                catch { projectNotesRootFolder = null; }
            }

            if (projectNotesRootFolder == null) return null;
            try
            {
                return await projectNotesRootFolder.GetFolderAsync(ProjectNotesFolderName);
            }
            catch { return null; }
        }

        private async Task<StorageFile> FindProjectRootNoteAsync(StorageFolder notesFolder, StorageFolder projectFolder)
        {
            if (notesFolder == null || projectFolder == null) return null;
            IReadOnlyList<StorageFile> files;
            try { files = await notesFolder.GetFilesAsync(); }
            catch { return null; }

            foreach (StorageFile linkFile in files)
            {
                if (!linkFile.Name.EndsWith(".link", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    string linkedPath = (await FileIO.ReadTextAsync(linkFile)).Trim();
                    if (!String.Equals(linkedPath, projectFolder.Path, StringComparison.OrdinalIgnoreCase)) continue;
                    string noteName = linkFile.Name.Substring(0, linkFile.Name.Length - ".link".Length);
                    return await notesFolder.GetFileAsync(noteName);
                }
                catch { }
            }
            return null;
        }

        private async Task UpdateProjectRootNoteLinkAsync(string oldProjectPath, StorageFolder renamedProjectFolder)
        {
            if (String.IsNullOrWhiteSpace(oldProjectPath) || renamedProjectFolder == null) return;
            StorageFolder notesFolder = await GetExistingProjectNotesFolderAsync();
            if (notesFolder == null) return;

            IReadOnlyList<StorageFile> files;
            try { files = await notesFolder.GetFilesAsync(); }
            catch { return; }

            foreach (StorageFile linkFile in files)
            {
                if (!linkFile.Name.EndsWith(".link", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    string linkedPath = (await FileIO.ReadTextAsync(linkFile)).Trim();
                    if (!String.Equals(linkedPath, oldProjectPath, StringComparison.OrdinalIgnoreCase)) continue;
                    await FileIO.WriteTextAsync(linkFile, renamedProjectFolder.Path);
                    return;
                }
                catch { }
            }
        }

        private async Task<StorageFile> GetOrCreateProjectRootNoteAsync(StorageFolder projectFolder)
        {
            if (projectFolder == null) return null;
            StorageFolder notesFolder = await GetProjectNotesFolderAsync();
            if (notesFolder == null) return null;

            StorageFile linkedNote = await FindProjectRootNoteAsync(notesFolder, projectFolder);
            if (linkedNote != null) return linkedNote;

            string baseName = Regex.Replace(projectFolder.Name, @"[^\p{L}\p{N}_ -]", "_").Trim();
            if (String.IsNullOrWhiteSpace(baseName)) baseName = "Проект";
            if (baseName.Length > 72) baseName = baseName.Substring(0, 72).Trim();
            string preferredName = baseName + ".md";
            StorageFile noteFile = null;
            bool preferredNameAlreadyExists = false;

            // Сначала проверяем, занято ли обычное имя. Отдельный catch здесь
            // намеренно не содержит await: компилятор VS2013 использует C# 5.
            try
            {
                StorageFile existing = await notesFolder.GetFileAsync(preferredName);
                preferredNameAlreadyExists = (existing != null);
            }
            catch
            {
                // Файл обычно отсутствует. Создание будет выполнено ниже.
            }

            if (preferredNameAlreadyExists)
            {
                // Не перезаписываем обычную заметку пользователя с совпавшим именем.
                string fallbackName = CreateProjectNoteFileNameForPath(projectFolder.Path, projectFolder.Name);
                noteFile = await notesFolder.CreateFileAsync(
                    fallbackName, CreationCollisionOption.OpenIfExists);
            }
            else
            {
                bool preferredCreationFailed = false;
                try
                {
                    noteFile = await notesFolder.CreateFileAsync(
                        preferredName, CreationCollisionOption.OpenIfExists);
                }
                catch
                {
                    // Запоминаем необходимость резервного имени и выполняем await
                    // уже после catch, что совместимо с C# 5.
                    preferredCreationFailed = true;
                }

                if (preferredCreationFailed)
                {
                    string fallbackName = CreateProjectNoteFileNameForPath(projectFolder.Path, projectFolder.Name);
                    noteFile = await notesFolder.CreateFileAsync(
                        fallbackName, CreationCollisionOption.OpenIfExists);
                }
            }

            if (noteFile == null) return null;
            StorageFile link = await notesFolder.CreateFileAsync(
                noteFile.Name + ".link", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(link, projectFolder.Path);
            return noteFile;
        }

        private async Task LoadProjectSidebarNoteAsync(StorageFolder projectFolder)
        {
            if (projectSidebarNoteSaveTimer != null)
                projectSidebarNoteSaveTimer.Stop();

            isLoadingProjectSidebarNote = true;
            projectSidebarNoteDirty = false;
            currentProjectSidebarNoteProjectFolder = projectFolder;
            currentProjectSidebarNoteFile = null;
            if (ProjectsInfoNoteTextBox != null)
                ProjectsInfoNoteTextBox.Text = String.Empty;

            try
            {
                StorageFolder notesFolder = await GetExistingProjectNotesFolderAsync();
                StorageFile noteFile = await FindProjectRootNoteAsync(notesFolder, projectFolder);
                if (noteFile != null)
                {
                    string content = await FileIO.ReadTextAsync(noteFile);
                    currentProjectSidebarNoteFile = noteFile;
                    if (ProjectsInfoNoteTextBox != null)
                        ProjectsInfoNoteTextBox.Text = content;
                }
            }
            catch { }
            finally
            {
                isLoadingProjectSidebarNote = false;
                projectSidebarNoteDirty = false;
            }
        }

        private async Task SaveCurrentProjectSidebarNoteAsync()
        {
            if (projectSidebarNoteSaveTimer != null)
                projectSidebarNoteSaveTimer.Stop();
            if (isLoadingProjectSidebarNote || !projectSidebarNoteDirty ||
                currentProjectSidebarNoteProjectFolder == null || ProjectsInfoNoteTextBox == null)
                return;

            StorageFolder targetProject = currentProjectSidebarNoteProjectFolder;
            string content = ProjectsInfoNoteTextBox.Text ?? String.Empty;
            if (currentProjectSidebarNoteFile == null && String.IsNullOrWhiteSpace(content))
            {
                projectSidebarNoteDirty = false;
                return;
            }

            bool savedSuccessfully = false;
            await projectSidebarNoteSaveGate.WaitAsync();
            try
            {
                StorageFile noteFile = currentProjectSidebarNoteFile;
                if (noteFile == null)
                    noteFile = await GetOrCreateProjectRootNoteAsync(targetProject);
                if (noteFile != null)
                {
                    await FileIO.WriteTextAsync(noteFile, content);
                    savedSuccessfully = true;
                    if (currentProjectSidebarNoteProjectFolder != null &&
                        String.Equals(currentProjectSidebarNoteProjectFolder.Path, targetProject.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        currentProjectSidebarNoteFile = noteFile;
                        projectSidebarNoteDirty = !String.Equals(
                            ProjectsInfoNoteTextBox.Text ?? String.Empty, content, StringComparison.Ordinal);
                    }
                }
            }
            catch { }
            finally
            {
                projectSidebarNoteSaveGate.Release();
            }

            if (savedSuccessfully && projectSidebarNoteDirty && projectSidebarNoteSaveTimer != null)
            {
                projectSidebarNoteSaveTimer.Stop();
                projectSidebarNoteSaveTimer.Start();
            }
        }

        private async Task ShowProjectChaptersAsync(StorageFolder projectFolder)
        {
            if (projectFolder == null) return;
            bool sameProject = currentProjectFolder != null &&
                String.Equals(currentProjectFolder.Path, projectFolder.Path, StringComparison.OrdinalIgnoreCase);
            if (!sameProject)
            {
                await SaveCurrentProjectSidebarNoteAsync();
                currentProjectFolder = projectFolder;
                currentProjectBrowseFolder = projectFolder;
                projectBrowseFolderStack.Clear();
                projectBrowseFolderStack.Push(projectFolder);
                currentProjectSidebarNoteProjectFolder = null;
                currentProjectSidebarNoteFile = null;
            }
            if (currentProjectBrowseFolder == null) currentProjectBrowseFolder = projectFolder;
            if (projectBrowseFolderStack.Count == 0) projectBrowseFolderStack.Push(currentProjectBrowseFolder);

            int renderVersion = ++projectsRenderVersion;
            ProjectsPanel.Children.Clear();
            if (ProjectsBackButton != null) ProjectsBackButton.Visibility = Visibility.Visible;
            if (ProjectsPageTitleText != null)
            {
                bool atProjectsRoot = projectsFolder != null && currentProjectBrowseFolder != null &&
                    String.Equals(currentProjectBrowseFolder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase);
                ProjectsPageTitleText.Text = atProjectsRoot || currentProjectBrowseFolder == null
                    ? "Проекты" : currentProjectBrowseFolder.Name;
            }

            bool isRoot = projectsFolder != null &&
                String.Equals(projectFolder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase);
            ApplyProjectInfoPanelLayout(!isRoot);
            if (!isRoot && !sameProject)
                await LoadProjectSidebarNoteAsync(projectFolder);
            await RegisterLastOpenedProjectFileAsync(projectFolder, isRoot);
            if (renderVersion != projectsRenderVersion) return;

            List<StorageFile> cachedFiles;
            if (isRoot)
            {
                await EnsureProjectFolderCacheAsync();
                if (renderVersion != projectsRenderVersion) return;
                cachedFiles = projectRootFilesCache.ToList();
            }
            else if (!projectFilesByFolder.TryGetValue(projectFolder.Path, out cachedFiles))
            {
                cachedFiles = await GetSupportedFilesRecursiveAsync(projectFolder);
                if (renderVersion != projectsRenderVersion) return;
                projectFilesByFolder[projectFolder.Path] = cachedFiles;
                await SaveProjectFilesIndexAsync();
                if (renderVersion != projectsRenderVersion) return;
            }

            int totalWords = 0;
            foreach (StorageFile file in cachedFiles)
            {
                YumantCache.CacheEntry cached;
                if (YumantCache.Files.TryGetValue(file.Path, out cached)) totalWords += cached.WordCount;
            }

            Border totalCard = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 31, 34, 40)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 58, 62, 70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid totalLayout = new Grid();
            totalLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            totalLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            totalLayout.Children.Add(new TextBlock
            {
                Text = totalWords.ToString("N0") + YumantLocalization.T(" слов"),
                FontSize = 16,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                Foreground = GetAccentBrush(),
                VerticalAlignment = VerticalAlignment.Center
            });
            int projectGoal = isRoot ? 0 : GetProjectGoal(projectFolder);
            if (!isRoot)
                UpdateProjectInfoPanel(projectFolder, cachedFiles.Count, totalWords, projectGoal);
            if (projectGoal > 0)
            {
                TextBlock goalText = new TextBlock
                {
                    Text = YumantLocalization.T("Цель ") + projectGoal.ToString("N0"),
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 166, 172, 181)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0)
                };
                Grid.SetColumn(goalText, 1);
                totalLayout.Children.Add(goalText);
            }
            totalCard.Child = totalLayout;
            ProjectsPanel.Children.Add(totalCard);

            StackPanel explorerPanel = new StackPanel();
            await RenderProjectExplorerFolderContentsAsync(currentProjectBrowseFolder, explorerPanel, 0, renderVersion);
            if (renderVersion != projectsRenderVersion) return;
            ProjectsPanel.Children.Add(explorerPanel);
            ApplyLightThemeTileStyle();
        }



        private async Task RenderProjectExplorerFolderContentsAsync(StorageFolder folder, StackPanel target, int depth, int renderVersion)
        {
            if (folder == null || target == null || renderVersion != projectsRenderVersion) return;
            ApplyExplorerListTransitions(target);

            List<StorageFolder> childFolders = new List<StorageFolder>();
            List<StorageFile> childFiles = new List<StorageFile>();
            try { childFolders = (await folder.GetFoldersAsync()).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); }
            catch { }
            if (renderVersion != projectsRenderVersion) return;
            try
            {
                childFiles = (await folder.GetFilesAsync())
                    .Where(IsSupportedProjectFile)
                    .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch { }
            if (renderVersion != projectsRenderVersion) return;

            List<object> entries = new List<object>();
            entries.AddRange(childFolders.Cast<object>());
            entries.AddRange(childFiles.Cast<object>());
            entries = ApplyExplorerItemOrder(entries, GetProjectFileOrderKey(folder));
            string query = ProjectsSearchBox == null ? String.Empty : ProjectsSearchBox.Text.Trim();
            if (!String.IsNullOrEmpty(query))
            {
                entries = entries.Where(entry =>
                {
                    StorageFolder candidateFolder = entry as StorageFolder;
                    if (candidateFolder != null)
                        return ContainsSearchText(candidateFolder.Name, query) ||
                               ContainsSearchText(GetProjectDescription(candidateFolder), query) ||
                               ContainsSearchText(GetProjectType(candidateFolder), query);
                    StorageFile candidateFile = entry as StorageFile;
                    return candidateFile != null &&
                        (ContainsSearchText(candidateFile.Name, query) || ContainsSearchText(GetFileType(candidateFile), query));
                }).ToList();
            }

            foreach (object entry in entries)
            {
                if (renderVersion != projectsRenderVersion) return;
                StorageFolder childFolder = entry as StorageFolder;
                if (childFolder != null)
                {
                    AddProjectExplorerFolderCard(folder, childFolder, target, depth);
                    continue;
                }

                StorageFile file = entry as StorageFile;
                if (file != null)
                {
                    int words = 0;
                    YumantCache.CacheEntry cached;
                    if (YumantCache.Files.TryGetValue(file.Path, out cached))
                        words = cached.WordCount;
                    AddChapterCard(folder, file, words, target, depth);
                }
            }

            if (entries.Count == 0 && renderVersion == projectsRenderVersion)
            {
                target.Children.Add(new TextBlock
                {
                    Text = YumantLocalization.T("В этой папке пока нет файлов или подпапок."),
                    FontSize = 13,
                    Margin = new Thickness(depth * 20 + 4, 6, 0, 10),
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 140, 146, 155)),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        private void AddProjectExplorerFolderCard(StorageFolder parentFolder, StorageFolder folder, StackPanel target, int depth)
        {
            StackPanel item = new StackPanel
            {
                Tag = folder,
                Margin = new Thickness(depth * 10, 0, 0, 6)
            };
            Border card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 36, 39, 45)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 58, 62, 70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(11, 9, 12, 9),
                Tag = folder
            };
            card.RightTapped += ProjectCard_RightTapped;

            Grid layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel details = new StackPanel
            {
                Tag = folder,
                IsTapEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel heading = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Image icon = CreateProjectIconImage(GetProjectIcon(folder), 30);
            icon.Margin = new Thickness(0, 0, 12, 0);
            heading.Children.Add(icon);
            heading.Children.Add(new TextBlock
            {
                Text = folder.Name,
                FontSize = 17,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 238, 238, 238)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            details.Children.Add(heading);

            string folderType = GetProjectType(folder);
            if (!String.IsNullOrWhiteSpace(folderType))
                details.Children.Add(new TextBlock
                {
                    Text = folderType,
                    FontSize = 11,
                    Margin = new Thickness(42, 3, 0, 0),
                    Foreground = GetAccentBrush()
                });

            string description = GetProjectDescription(folder);
            if (!String.IsNullOrWhiteSpace(description))
                details.Children.Add(new TextBlock
                {
                    Text = description,
                    FontSize = 12,
                    Margin = new Thickness(42, 3, 4, 0),
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 160, 167, 177)),
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 40
                });

            int folderGoal = GetProjectGoal(folder);
            if (folderGoal > 0)
                details.Children.Add(new TextBlock
                {
                    Text = YumantLocalization.T("Цель: ") + folderGoal.ToString("N0") + " слов",
                    FontSize = 11,
                    Margin = new Thickness(42, 3, 0, 0),
                    Foreground = GetAccentBrush()
                });

            Border dragHandle = CreateExplorerDragHandle(target, item, GetProjectFileOrderKey(parentFolder));
            dragHandle.Margin = new Thickness(5, 0, 5, 0);
            Grid.SetColumn(dragHandle, 1);
            TextBlock chevron = new TextBlock
            {
                Text = "›",
                FontSize = 26,
                FontFamily = new FontFamily("Segoe UI Light"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 111, 118, 128)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 4, 0)
            };
            Grid.SetColumn(chevron, 2);
            Border openFolderButton = CreateExplorerCardSurface(folder, details);
            openFolderButton.Tapped += async (sender, args) => await NavigateToProjectBrowseFolderAsync(folder);
            openFolderButton.RightTapped += ProjectCard_RightTapped;
            Grid.SetColumn(openFolderButton, 0);
            layout.Children.Add(openFolderButton);
            layout.Children.Add(dragHandle);
            layout.Children.Add(chevron);
            card.Child = layout;
            item.Children.Add(card);
            target.Children.Add(item);
        }

        private void AddChapterCard(StorageFolder parentFolder, StorageFile file, int words, StackPanel target, int depth)
        {
            StackPanel item = new StackPanel
            {
                Tag = file,
                Margin = new Thickness(depth * 20, 0, 0, 8)
            };
            Border card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 32, 35, 41)),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(13),
                Tag = file
            };
            card.RightTapped += FileCard_RightTapped;

            Grid layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            int fileGoal = GetFileGoal(file);
            StackPanel details = new StackPanel { Tag = file, IsTapEnabled = true };
            TextBlock name = new TextBlock
            {
                Text = System.IO.Path.GetFileNameWithoutExtension(file.Name),
                FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 236, 236, 236)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            TextBlock stats = new TextBlock
            {
                Text = fileGoal > 0 ? words.ToString("N0") + " / " + fileGoal.ToString("N0") + YumantLocalization.T(" слов") : words.ToString() + YumantLocalization.T(" слов"),
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 150, 156, 165))
            };
            details.Children.Add(name);
            details.Children.Add(stats);

            string fileType = GetFileType(file);
            if (!String.IsNullOrWhiteSpace(fileType))
                details.Children.Add(new TextBlock { Text = fileType, FontSize = 11, Margin = new Thickness(0, 3, 0, 0), Foreground = GetAccentBrush() });

            Border dragHandle = CreateExplorerDragHandle(target, item, GetProjectFileOrderKey(parentFolder));

            Border openFileButton = CreateExplorerCardSurface(file, details);
            openFileButton.Tapped += async (sender, args) => await OpenEditorAsync(file);
            openFileButton.RightTapped += FileCard_RightTapped;
            Grid.SetColumn(openFileButton, 0);
            layout.Children.Add(openFileButton);
            if (fileGoal > 0)
            {
                FrameworkElement chart = CreateProgressCircle((double)words / fileGoal, 40);
                chart.Margin = new Thickness(12, 0, 0, 0);
                chart.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(chart, 1);
                layout.Children.Add(chart);
                Grid.SetColumn(dragHandle, 2);
            }
            else
            {
                Grid.SetColumn(dragHandle, 1);
                Grid.SetColumnSpan(dragHandle, 2);
            }
            layout.Children.Add(dragHandle);
            card.Child = layout;
            item.Children.Add(card);
            target.Children.Add(item);
        }

        private async void ProjectFileDetails_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            StorageFile file = element == null ? null : element.Tag as StorageFile;
            if (file != null) await OpenEditorAsync(file);
        }



        private void ProjectBack_Click(object sender, RoutedEventArgs e)
        {
            if (currentProjectFolder == null)
            {
                ShowPageSelector();
                return;
            }
            if (projectBrowseFolderStack.Count > 1)
            {
                projectBrowseFolderStack.Pop();
                currentProjectBrowseFolder = projectBrowseFolderStack.Peek();
                var ignoredFolder = ShowProjectChaptersAsync(currentProjectFolder);
                return;
            }
            currentProjectFolder = null;
            currentProjectBrowseFolder = null;
            projectBrowseFolderStack.Clear();
            var ignored = RefreshProjectsFromCacheAsync(null);
        }



        private void RestoreWebDavSettingsToControls()
        {
            if (WebDavUrlTextBox == null) return;
            WebDavUrlTextBox.Text = ReadStringSetting("WebDavUrl", "");
            WebDavUserTextBox.Text = ReadStringSetting("WebDavUser", "");
            WebDavPasswordBox.Password = "";
            try { Windows.Security.Credentials.PasswordCredential credential = new Windows.Security.Credentials.PasswordVault().Retrieve("Yumant.WebDav", WebDavUserTextBox.Text); credential.RetrievePassword(); WebDavPasswordBox.Password = credential.Password; } catch { }
            WebDavRemoteFolderTextBox.Text = ReadStringSetting("WebDavRemoteFolder", "YumantBackups");
            WebDavAutoBackupToggle.IsOn = ReadBooleanSetting("WebDavAutoBackup", false);
            if (WebDavShowProgressToggle != null)
                WebDavShowProgressToggle.IsOn = ReadBooleanSetting("WebDavShowProgress", true);
            string date = ReadStringSetting("WebDavLastBackupDate", "");
            WebDavStatusText.Text = YumantLocalization.T(String.IsNullOrEmpty(date) ? "Последняя копия: ещё не создавалась" : "Последняя копия: ") + (String.IsNullOrEmpty(date) ? String.Empty : date);
            RefreshWebDavProgressVisibility();
        }

        private void SaveWebDavSettings()
        {
            SaveSetting("WebDavUrl", WebDavUrlTextBox.Text.Trim());
            SaveSetting("WebDavUser", WebDavUserTextBox.Text.Trim());
            try { Windows.Security.Credentials.PasswordVault vault = new Windows.Security.Credentials.PasswordVault(); try { vault.Remove(vault.Retrieve("Yumant.WebDav", WebDavUserTextBox.Text.Trim())); } catch { } if (!String.IsNullOrEmpty(WebDavPasswordBox.Password)) vault.Add(new Windows.Security.Credentials.PasswordCredential("Yumant.WebDav", WebDavUserTextBox.Text.Trim(), WebDavPasswordBox.Password)); } catch { }
            SaveSetting("WebDavRemoteFolder", WebDavRemoteFolderTextBox.Text.Trim());
        }

        private async Task<Dictionary<string, StorageFolder>> GetWebDavBackupRootsAsync()
        {
            Dictionary<string, StorageFolder> roots = new Dictionary<string, StorageFolder>();
            if (storageRootFolder != null)
            {
                roots["Storage"] = storageRootFolder;
                return roots;
            }
            object diaryToken = ReadSetting(DiaryFolderTokenKey);
            object projectToken = ReadSetting(ProjectsFolderTokenKey);
            object notesToken = ReadSetting(ProjectNotesRootTokenKey);
            if (diaryToken != null) try { roots["Diary"] = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(diaryToken.ToString()); } catch { }
            if (projectToken != null) try { roots["Projects"] = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(projectToken.ToString()); } catch { }
            if (notesToken != null) try { roots["Notes"] = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(notesToken.ToString()); } catch { }
            return roots;
        }

        private void WebDavAutoBackupToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!isLoadingHomeSettings && WebDavAutoBackupToggle != null)
                SaveSetting("WebDavAutoBackup", WebDavAutoBackupToggle.IsOn);
        }

        private void WebDavShowProgressToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (WebDavShowProgressToggle == null) return;
            SaveSetting("WebDavShowProgress", WebDavShowProgressToggle.IsOn);
            RefreshWebDavProgressVisibility();
        }

        private void RefreshWebDavProgressVisibility()
        {
            if (WebDavProgressPanel == null) return;
            bool show = WebDavShowProgressToggle == null
                ? ReadBooleanSetting("WebDavShowProgress", true)
                : WebDavShowProgressToggle.IsOn;
            WebDavProgressPanel.Visibility = show && lastWebDavProgressInfo != null
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private IProgress<WebDavProgressInfo> CreateWebDavProgressReporter()
        {
            return new Progress<WebDavProgressInfo>(delegate(WebDavProgressInfo info)
            {
                UpdateWebDavProgressDisplay(info);
            });
        }

        private void UpdateWebDavProgressDisplay(WebDavProgressInfo info)
        {
            if (info == null) return;
            lastWebDavProgressInfo = info;

            if (WebDavProgressStageText != null)
                WebDavProgressStageText.Text = YumantLocalization.T(info.Stage);
            if (WebDavProgressPercentText != null)
                WebDavProgressPercentText.Text = info.Percent.ToString() + "%";
            if (WebDavProgressBar != null)
            {
                WebDavProgressBar.Value = info.Percent;
                WebDavProgressBar.Foreground = GetAccentBrush();
            }
            if (WebDavProgressDetailText != null)
            {
                string count = info.TotalFiles > 0
                    ? "Файлов: " + info.CompletedFiles.ToString() + " из " + info.TotalFiles.ToString()
                    : String.Empty;
                if (!String.IsNullOrEmpty(info.Detail))
                    count = String.IsNullOrEmpty(count) ? info.Detail : count + " · " + info.Detail;
                WebDavProgressDetailText.Text = count;
            }
            RefreshWebDavProgressVisibility();
        }

        private void BeginWebDavProgress(string stage)
        {
            UpdateWebDavProgressDisplay(new WebDavProgressInfo(stage, "Подготовка операции", 0, 0, 0));
        }

        private void SetWebDavProgressError(Exception ex)
        {
            int percent = lastWebDavProgressInfo == null ? 0 : lastWebDavProgressInfo.Percent;
            int completed = lastWebDavProgressInfo == null ? 0 : lastWebDavProgressInfo.CompletedFiles;
            int total = lastWebDavProgressInfo == null ? 0 : lastWebDavProgressInfo.TotalFiles;
            UpdateWebDavProgressDisplay(new WebDavProgressInfo("Ошибка синхронизации", ex == null ? "Неизвестная ошибка" : ex.Message, percent, completed, total));
        }

        private async void WebDavCreateBackup_Click(object sender, RoutedEventArgs e)
        {
            await CreateWebDavBackupAsync();
        }

        private async Task CreateWebDavBackupAsync()
        {
            if (isWebDavOperationRunning) return;
            isWebDavOperationRunning = true;
            try
            {
                BeginWebDavProgress("Подготовка резервной копии WebDAV");
                if (WebDavUrlTextBox == null) return;
                SaveWebDavSettings();
                if (String.IsNullOrWhiteSpace(WebDavUrlTextBox.Text)) throw new Exception("Укажи адрес WebDAV.");
                Dictionary<string, StorageFolder> roots = await GetWebDavBackupRootsAsync();
                if (roots.Count == 0) throw new Exception("Сначала выбери папки Дневника, Проектов и/или Заметок.");
                if (WebDavStatusText != null) WebDavStatusText.Text = YumantLocalization.T("Создание резервной копии WebDAV…");
                using (WebDavBackupService service = new WebDavBackupService(WebDavUrlTextBox.Text, WebDavUserTextBox.Text, WebDavPasswordBox.Password, CreateWebDavProgressReporter()))
                {
                    string remote = await service.CreateBackupAsync(WebDavRemoteFolderTextBox.Text, roots);
                    SaveSetting("WebDavLastBackupPath", remote);
                    string date = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
                    SaveSetting("WebDavLastBackupDate", date);
                    UpdateWebDavProgressDisplay(new WebDavProgressInfo("Резервная копия завершена", "Все файлы переданы на сервер", 100,
                        lastWebDavProgressInfo == null ? 0 : lastWebDavProgressInfo.TotalFiles,
                        lastWebDavProgressInfo == null ? 0 : lastWebDavProgressInfo.TotalFiles));
                    if (WebDavStatusText != null) WebDavStatusText.Text = YumantLocalization.T("Последняя копия: ") + date;
                }
            }
            catch (Exception ex)
            {
                SetWebDavProgressError(ex);
                if (WebDavStatusText != null) WebDavStatusText.Text = YumantLocalization.T("Ошибка WebDAV: ") + ex.Message;
            }
            finally
            {
                isWebDavOperationRunning = false;
            }
        }

        private async void WebDavRestoreBackup_Click(object sender, RoutedEventArgs e)
        {
            if (isWebDavOperationRunning) return;
            try
            {
                SaveWebDavSettings();
                string remote = ReadStringSetting("WebDavLastBackupPath", "");
                if (String.IsNullOrWhiteSpace(remote)) throw new Exception("На этом устройстве ещё нет сохранённого пути резервной копии. Сначала создай копию здесь.");
                Windows.UI.Popups.MessageDialog confirm = new Windows.UI.Popups.MessageDialog(YumantLocalization.T("Файлы из последней копии будут восстановлены поверх одноимённых файлов. Остальные файлы не удаляются."), YumantLocalization.T("Восстановление WebDAV"));
                confirm.Commands.Add(new Windows.UI.Popups.UICommand(YumantLocalization.T("Восстановить")));
                confirm.Commands.Add(new Windows.UI.Popups.UICommand(YumantLocalization.T("Отмена")));
                confirm.DefaultCommandIndex = 1;
                confirm.CancelCommandIndex = 1;
                Windows.UI.Popups.IUICommand choice = await confirm.ShowAsync();
                if (choice == null || choice.Label != YumantLocalization.T("Восстановить")) return;

                Dictionary<string, StorageFolder> roots = await GetWebDavBackupRootsAsync();
                if (roots.Count == 0) throw new Exception("Не найдены локальные папки для восстановления.");
                if (isWebDavOperationRunning) return;
                isWebDavOperationRunning = true;
                BeginWebDavProgress("Подготовка восстановления WebDAV");
                if (WebDavStatusText != null) WebDavStatusText.Text = YumantLocalization.T("Восстановление резервной копии WebDAV…");
                try
                {
                    using (WebDavBackupService service = new WebDavBackupService(WebDavUrlTextBox.Text, WebDavUserTextBox.Text, WebDavPasswordBox.Password, CreateWebDavProgressReporter()))
                    {
                        await service.RestoreBackupAsync(remote, roots);
                    }
                    UpdateWebDavProgressDisplay(new WebDavProgressInfo("Восстановление завершено", "Все файлы обработаны", 100,
                        lastWebDavProgressInfo == null ? 0 : lastWebDavProgressInfo.TotalFiles,
                        lastWebDavProgressInfo == null ? 0 : lastWebDavProgressInfo.TotalFiles));
                    if (WebDavStatusText != null) WebDavStatusText.Text = YumantLocalization.T("Резервная копия восстановлена: ") + ReadStringSetting("WebDavLastBackupDate", "");
                    await RefreshHomeFromCacheAsync();
                }
                finally
                {
                    isWebDavOperationRunning = false;
                }
            }
            catch (Exception ex)
            {
                SetWebDavProgressError(ex);
                if (WebDavStatusText != null) WebDavStatusText.Text = YumantLocalization.T("Ошибка восстановления: ") + ex.Message;
            }
            finally
            {
                isWebDavOperationRunning = false;
            }
        }

        private async Task EnsureProjectNotesRootAsync()
        {
            if (projectNotesRootFolder == null)
            {
                try
                {
                    object token = ReadSetting(ProjectNotesRootTokenKey);
                    if (token != null) projectNotesRootFolder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token.ToString());
                }
                catch { projectNotesRootFolder = null; }
            }

            // Поддерживаем старую настройку: раньше в список записывалась вложенная папка
            // «Заметки к Проектам». По возможности возвращаемся к выбранной пользователем
            // родительской папке и сохраняем новый токен, не трогая старые файлы.
            if (projectNotesRootFolder == null)
            {
                try
                {
                    object legacyToken = ReadSetting(LegacyProjectNotesRootTokenKey);
                    if (legacyToken != null)
                    {
                        StorageFolder legacy = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(legacyToken.ToString());
                        if (String.Equals(legacy.Name, "Заметки к Проектам", StringComparison.OrdinalIgnoreCase))
                        {
                            StorageFolder parent = await legacy.GetParentAsync();
                            projectNotesRootFolder = parent ?? legacy;
                        }
                        else projectNotesRootFolder = legacy;
                    }
                }
                catch { projectNotesRootFolder = null; }
            }

            if (projectNotesRootFolder == null)
            {
                FolderPicker picker = new FolderPicker();
                picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                picker.FileTypeFilter.Add(".md");
                picker.FileTypeFilter.Add(".txt");
                StorageFolder chosen = await picker.PickSingleFolderAsync();
                if (chosen == null) return;
                projectNotesRootFolder = chosen;
            }

            try
            {
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(ProjectNotesRootToken, projectNotesRootFolder);
                SaveSetting(ProjectNotesRootTokenKey, ProjectNotesRootToken);
            }
            catch { }

            try
            {
                await projectNotesRootFolder.CreateFolderAsync(
                    ProjectNotesFolderName,
                    CreationCollisionOption.OpenIfExists);
            }
            catch { }

            if (currentProjectNotesFolder == null ||
                (storageRootFolder != null && String.Equals(currentProjectNotesFolder.Path, storageRootFolder.Path, StringComparison.OrdinalIgnoreCase)))
            {
                currentProjectNotesFolder = projectNotesRootFolder;
                projectNotesFolderStack.Clear();
                projectNotesFolderStack.Push(currentProjectNotesFolder);
            }

            await EnsureDiaryFilesFolderAsync();
        }

        private async Task<StorageFolder> EnsureDiaryFilesFolderAsync()
        {
            if (projectNotesRootFolder == null) return null;

            StorageFolder diaryFilesRoot = await projectNotesRootFolder.CreateFolderAsync(
                DiaryFilesFolderName, CreationCollisionOption.OpenIfExists);

            StorageFolder[] targets = new StorageFolder[DiaryReferenceFolderNames.Length];
            for (int i = 0; i < DiaryReferenceFolderNames.Length; i++)
            {
                targets[i] = await diaryFilesRoot.CreateFolderAsync(
                    DiaryReferenceFolderNames[i], CreationCollisionOption.OpenIfExists);
            }

            // One-time, non-destructive migration from the old locations inside
            // Дневник. Source folders are kept intact for rollback and backups.
            if (!ReadBooleanSetting("Yumant_DiaryReferenceFoldersMigrated", false) && diaryFolder != null)
            {
                string[] oldNames = new string[] { "Index", "Profiles", "Places" };
                for (int i = 0; i < oldNames.Length; i++)
                {
                    try
                    {
                        StorageFolder oldFolder = await diaryFolder.GetFolderAsync(oldNames[i]);
                        await CopyFolderContentsAsync(oldFolder, targets[i]);
                    }
                    catch { }
                }
                SaveSetting("Yumant_DiaryReferenceFoldersMigrated", true);
            }

            return diaryFilesRoot;
        }

        private async Task CopySupportedRootNotesAsync(StorageFolder source, StorageFolder destination)
        {
            if (source == null || destination == null ||
                String.Equals(source.Path, destination.Path, StringComparison.OrdinalIgnoreCase)) return;

            try
            {
                IReadOnlyList<StorageFile> files = await source.GetFilesAsync();
                foreach (StorageFile file in files)
                {
                    if (!String.Equals(file.FileType, ".md", StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(file.FileType, ".txt", StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(file.FileType, ".markdown", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        StorageFile existing = await destination.GetFileAsync(file.Name);
                        if (existing != null) continue;
                    }
                    catch { }
                    try { await file.CopyAsync(destination, file.Name, NameCollisionOption.FailIfExists); }
                    catch { }
                }
            }
            catch { }
        }

        private bool IsInsideDiaryFilesFolder(StorageFolder folder)
        {
            if (folder == null || projectNotesRootFolder == null) return false;
            string root = System.IO.Path.Combine(projectNotesRootFolder.Path, DiaryFilesFolderName).TrimEnd('\\', '/');
            string path = folder.Path.TrimEnd('\\', '/');
            return String.Equals(path, root, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsDiaryFilesRootFolder(StorageFolder folder)
        {
            if (folder == null || projectNotesRootFolder == null) return false;
            string root = System.IO.Path.Combine(projectNotesRootFolder.Path, DiaryFilesFolderName).TrimEnd('\\', '/');
            return String.Equals(folder.Path.TrimEnd('\\', '/'), root, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsProtectedDiaryReferenceFolder(StorageFolder folder)
        {
            if (folder == null || projectNotesRootFolder == null) return false;
            string root = System.IO.Path.Combine(projectNotesRootFolder.Path, DiaryFilesFolderName).TrimEnd('\\', '/');
            string path = folder.Path.TrimEnd('\\', '/');
            if (String.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
            string parent = System.IO.Path.GetDirectoryName(path);
            return String.Equals(parent, root, StringComparison.OrdinalIgnoreCase);
        }

        private async Task<StorageFolder> GetProjectNotesFolderAsync()
        {
            await EnsureProjectNotesRootAsync();
            if (projectNotesRootFolder == null) return null;
            return await projectNotesRootFolder.CreateFolderAsync(ProjectNotesFolderName, CreationCollisionOption.OpenIfExists);
        }

        private bool IsInsideProjectNotesFolder(StorageFolder folder)
        {
            if (folder == null || projectNotesRootFolder == null) return false;
            string expected = System.IO.Path.Combine(projectNotesRootFolder.Path, ProjectNotesFolderName).TrimEnd('\\', '/');
            string actual = folder.Path.TrimEnd('\\', '/');
            return String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase) ||
                actual.StartsWith(expected + "\\", StringComparison.OrdinalIgnoreCase) ||
                actual.StartsWith(expected + "/", StringComparison.OrdinalIgnoreCase);
        }

        private async Task RefreshProjectNotesPageAsync()
        {
            if (ProjectNotesItemsPanel == null)
                return;

            int renderVersion = ++projectNotesRenderVersion;
            ProjectNotesItemsPanel.RightTapped -= ProjectNotesItemsPanel_RightTapped;
            ProjectNotesItemsPanel.RightTapped += ProjectNotesItemsPanel_RightTapped;
            ProjectNotesItemsPanel.Children.Clear();

            if (projectNotesRootFolder == null)
            {
                try
                {
                    object token = ReadSetting(ProjectNotesRootTokenKey);
                    if (token != null) projectNotesRootFolder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token.ToString());
                }
                catch { projectNotesRootFolder = null; }
                if (renderVersion != projectNotesRenderVersion) return;

                if (projectNotesRootFolder == null)
                {
                    try
                    {
                        object oldToken = ReadSetting(LegacyProjectNotesRootTokenKey);
                        if (oldToken != null)
                        {
                            StorageFolder legacy = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(oldToken.ToString());
                            if (renderVersion != projectNotesRenderVersion) return;
                            if (String.Equals(legacy.Name, "Заметки к Проектам", StringComparison.OrdinalIgnoreCase))
                            {
                                StorageFolder parent = await legacy.GetParentAsync();
                                if (renderVersion != projectNotesRenderVersion) return;
                                projectNotesRootFolder = parent ?? legacy;
                            }
                            else projectNotesRootFolder = legacy;
                            StorageApplicationPermissions.FutureAccessList.AddOrReplace(ProjectNotesRootToken, projectNotesRootFolder);
                            SaveSetting(ProjectNotesRootTokenKey, ProjectNotesRootToken);
                        }
                    }
                    catch { projectNotesRootFolder = null; }
                }

                if (projectNotesRootFolder != null &&
                    (currentProjectNotesFolder == null ||
                     (storageRootFolder != null && String.Equals(currentProjectNotesFolder.Path, storageRootFolder.Path, StringComparison.OrdinalIgnoreCase))))
                {
                    currentProjectNotesFolder = projectNotesRootFolder;
                    projectNotesFolderStack.Clear();
                    projectNotesFolderStack.Push(currentProjectNotesFolder);
                }
            }

            if (renderVersion != projectNotesRenderVersion) return;
            bool insideProjectNotes = IsInsideProjectNotesFolder(currentProjectNotesFolder);
            if (ProjectNotesNewFileButton != null)
                ProjectNotesNewFileButton.Visibility = insideProjectNotes || IsInsideDiaryFilesFolder(currentProjectNotesFolder) || currentProjectNotesFolder == null ? Visibility.Collapsed : Visibility.Visible;
            if (ProjectNotesUpButton != null)
            {
                ProjectNotesUpButton.IsEnabled = true;
                ProjectNotesUpButton.Visibility = Visibility.Visible;
            }
            if (NotesPageTitleText != null)
            {
                bool atNotesRoot = currentProjectNotesFolder == null || projectNotesRootFolder == null ||
                    String.Equals(currentProjectNotesFolder.Path.TrimEnd('\\', '/'),
                                  projectNotesRootFolder.Path.TrimEnd('\\', '/'),
                                  StringComparison.OrdinalIgnoreCase);
                NotesPageTitleText.Text = atNotesRoot ? YumantLocalization.T("Заметки") : currentProjectNotesFolder.Name;
            }

            if (currentProjectNotesFolder == null)
            {
                Border emptyCard = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(255, 32, 35, 41)),
                    CornerRadius = new CornerRadius(0),
                    Padding = new Thickness(18),
                    Margin = new Thickness(0, 0, 0, 10)
                };
                emptyCard.Child = new TextBlock
                {
                    Text = YumantLocalization.T("Папка хранения ещё не выбрана. При создании первой заметки программа предложит выбрать основное расположение."),
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 190, 196, 205)),
                    FontSize = 14,
                    TextWrapping = TextWrapping.Wrap
                };
                if (renderVersion == projectNotesRenderVersion)
                {
                    ProjectNotesItemsPanel.Children.Add(emptyCard);
                    ApplyLightThemeTileStyle();
                }
                return;
            }

            try
            {
                await RenderProjectNotesFolderContentsAsync(currentProjectNotesFolder, ProjectNotesItemsPanel, 0, renderVersion);
            }
            catch
            {
            }
            if (renderVersion == projectNotesRenderVersion)
                ApplyLightThemeTileStyle();
        }

        private async Task RenderProjectNotesFolderContentsAsync(StorageFolder parentFolder, StackPanel target, int depth, int renderVersion)
        {
            if (parentFolder == null || target == null || renderVersion != projectNotesRenderVersion) return;
            ApplyExplorerListTransitions(target);

            List<StorageFolder> folders = new List<StorageFolder>();
            List<StorageFile> files = new List<StorageFile>();
            try
            {
                folders = (await parentFolder.GetFoldersAsync()).Where(f =>
                    storageRootFolder == null || !String.Equals(parentFolder.Path, storageRootFolder.Path, StringComparison.OrdinalIgnoreCase) ||
                    (!String.Equals(f.Name, StorageDiaryFolderName, StringComparison.OrdinalIgnoreCase) &&
                     !String.Equals(f.Name, StorageProjectsFolderName, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                if (IsDiaryFilesRootFolder(parentFolder))
                    folders = folders.Where(f => DiaryReferenceFolderNames.Contains(f.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                folders = folders.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch { }
            if (renderVersion != projectNotesRenderVersion) return;
            try
            {
                files = IsDiaryFilesRootFolder(parentFolder) ? new List<StorageFile>() :
                    (await parentFolder.GetFilesAsync())
                    .Where(file => String.Equals(file.FileType, ".md", StringComparison.OrdinalIgnoreCase) ||
                                   String.Equals(file.FileType, ".txt", StringComparison.OrdinalIgnoreCase) ||
                                   String.Equals(file.FileType, ".markdown", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch { }
            if (renderVersion != projectNotesRenderVersion) return;

            List<object> entries = new List<object>();
            entries.AddRange(folders.Cast<object>());
            entries.AddRange(files.Cast<object>());
            entries = ApplyExplorerItemOrder(entries, GetProjectNotesItemOrderKey(parentFolder));
            string query = ProjectNotesSearchBox == null ? String.Empty : ProjectNotesSearchBox.Text.Trim();
            if (!String.IsNullOrEmpty(query))
            {
                entries = entries.Where(entry =>
                {
                    StorageFolder candidateFolder = entry as StorageFolder;
                    if (candidateFolder != null)
                        return ContainsSearchText(candidateFolder.Name, query) || ContainsSearchText(GetProjectDescription(candidateFolder), query);
                    StorageFile candidateFile = entry as StorageFile;
                    return candidateFile != null && ContainsSearchText(candidateFile.Name, query);
                }).ToList();
            }

            foreach (object entry in entries)
            {
                if (renderVersion != projectNotesRenderVersion) return;
                StorageFolder childFolder = entry as StorageFolder;
                if (childFolder != null)
                {
                    AddProjectNoteFolderCard(childFolder, parentFolder, target, depth);
                    continue;
                }

                StorageFile file = entry as StorageFile;
                if (file != null)
                {
                    string linkedProject = String.Empty;
                    try
                    {
                        StorageFile meta = await parentFolder.GetFileAsync(file.Name + ".link");
                        linkedProject = await FileIO.ReadTextAsync(meta);
                    }
                    catch { }
                    if (renderVersion != projectNotesRenderVersion) return;
                    AddProjectNoteFileCard(file, linkedProject, parentFolder, target, depth);
                }
            }

            if (entries.Count == 0 && renderVersion == projectNotesRenderVersion)
            {
                target.Children.Add(new TextBlock
                {
                    Text = YumantLocalization.T("В этой папке пока нет заметок и подпапок."),
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 150, 156, 165)),
                    FontSize = 13,
                    Margin = new Thickness(depth * 18 + 4, 6, 0, 10),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        private void AddProjectNoteFolderCard(StorageFolder folder, StorageFolder parentFolder, StackPanel target, int depth)
        {
            StackPanel item = new StackPanel { Tag = folder, Margin = new Thickness(depth * 10, 0, 0, 6) };
            Border card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 36, 39, 45)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 58, 62, 70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(11, 9, 12, 9),
                Tag = folder
            };
            card.RightTapped += ProjectNotesFolder_RightTapped;
            Grid layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel details = new StackPanel { Tag = folder, IsTapEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            StackPanel heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Image icon = CreateProjectIconImage(GetProjectIcon(folder), 30);
            icon.Margin = new Thickness(0, 0, 12, 0);
            heading.Children.Add(icon);
            heading.Children.Add(new TextBlock
            {
                Text = folder.Name,
                FontSize = 17,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 240, 240, 240)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            details.Children.Add(heading);
            string description = GetProjectDescription(folder);
            if (!String.IsNullOrWhiteSpace(description))
                details.Children.Add(new TextBlock
                {
                    Text = description,
                    FontSize = 12,
                    Margin = new Thickness(42, 4, 4, 0),
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 160, 167, 177)),
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 42
                });
            TextBlock chevron = new TextBlock
            {
                Text = "›", FontSize = 26, FontFamily = new FontFamily("Segoe UI Light"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 111, 118, 128)),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 5, 0)
            };
            Border dragHandle = CreateExplorerDragHandle(target, item, GetProjectNotesItemOrderKey(parentFolder));
            dragHandle.Margin = new Thickness(6, 0, 5, 0);
            Grid.SetColumn(dragHandle, 1);
            Grid.SetColumn(chevron, 2);
            Border openNotesFolderButton = CreateExplorerCardSurface(folder, details);
            openNotesFolderButton.Tapped += async (sender, args) => await OpenProjectNotesFolderAsync(folder);
            openNotesFolderButton.RightTapped += ProjectNotesFolder_RightTapped;
            Grid.SetColumn(openNotesFolderButton, 0);
            layout.Children.Add(openNotesFolderButton);
            layout.Children.Add(dragHandle);
            layout.Children.Add(chevron);
            card.Child = layout;
            item.Children.Add(card);
            target.Children.Add(item);
        }

        private string FormatProjectNoteLink(string linkedProject)
        {
            if (String.IsNullOrWhiteSpace(linkedProject)) return String.Empty;
            string value = linkedProject.Trim();
            try
            {
                if (projectsFolder != null && value.StartsWith(projectsFolder.Path, StringComparison.OrdinalIgnoreCase))
                    value = value.Substring(projectsFolder.Path.Length).TrimStart('\\', '/');
            }
            catch { }
            return value;
        }

        private void AddProjectNoteFileCard(StorageFile file, string linkedProject, StorageFolder parentFolder, StackPanel target, int depth)
        {
            StackPanel item = new StackPanel
            {
                Tag = file,
                Margin = new Thickness(depth * 10, 0, 0, 6)
            };
            Border card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 32, 35, 41)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 58, 62, 70)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(12, 10, 12, 10),
                Tag = file
            };
            card.RightTapped += ProjectNotesFile_RightTapped;

            Grid layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border dragHandle = CreateExplorerDragHandle(target, item, GetProjectNotesItemOrderKey(parentFolder));
            Grid.SetColumn(dragHandle, 0);
            layout.Children.Add(dragHandle);

            StackPanel details = new StackPanel { Tag = file, IsTapEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            StackPanel heading = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            bool isTextFile = String.Equals(file.FileType, ".txt", StringComparison.OrdinalIgnoreCase);
            TextBlock fileIcon = new TextBlock
            {
                Text = isTextFile ? "TXT" : "MD",
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 12,
                FontWeight = Windows.UI.Text.FontWeights.SemiBold,
                Width = 36,
                Foreground = isTextFile ? new SolidColorBrush(Colors.White) : GetAccentBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
            fileIcon.Margin = new Thickness(0, 0, 12, 0);
            heading.Children.Add(fileIcon);
            heading.Children.Add(new TextBlock
            {
                Text = file.DisplayName,
                FontSize = 17,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 236, 236, 236)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            details.Children.Add(heading);

            string info = YumantLocalization.T(isTextFile ? "Текстовый файл" : "Markdown");
            if (file.DateCreated != DateTimeOffset.MinValue)
                info += "  ·  " + file.DateCreated.ToString("dd.MM.yyyy");
            details.Children.Add(new TextBlock
            {
                Text = info,
                FontSize = 12,
                Margin = new Thickness(48, 4, 0, 0),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 150, 156, 165))
            });

            if (!String.IsNullOrWhiteSpace(linkedProject))
                details.Children.Add(new TextBlock
                {
                    Text = YumantLocalization.T("Связанный проект: ") + FormatProjectNoteLink(linkedProject),
                    FontSize = 12,
                    Margin = new Thickness(48, 3, 0, 0),
                    Foreground = GetAccentBrush(),
                    TextWrapping = TextWrapping.Wrap
                });

            Border openNoteButton = CreateExplorerCardSurface(file, details);
            openNoteButton.Tapped += async (sender, args) => await OpenEditorAsync(file);
            openNoteButton.RightTapped += ProjectNotesFile_RightTapped;
            Grid.SetColumn(openNoteButton, 1);
            layout.Children.Add(openNoteButton);
            TextBlock chevron = new TextBlock
            {
                Text = "›",
                FontSize = 25,
                FontFamily = new FontFamily("Segoe UI Light"),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 111, 118, 128)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 3, 0)
            };
            Grid.SetColumn(chevron, 2);
            layout.Children.Add(chevron);
            card.Child = layout;
            item.Children.Add(card);
            target.Children.Add(item);
        }

        // Совместный диалог на основе Popup: ContentDialog отсутствует
        // в используемом проектом API Windows 8.1 / Windows RT 8.1.
        private async Task<bool> ShowCompatDialogAsync(
            string title,
            UIElement content,
            string primaryText,
            string secondaryText)
        {
            TaskCompletionSource<bool> completion =
                new TaskCompletionSource<bool>();

            Popup popup = new Popup();

            double width = Window.Current.Bounds.Width;
            double height = Window.Current.Bounds.Height;

            Grid overlay = new Grid
            {
                Width = width,
                Height = height,
                Background = new SolidColorBrush(
                    Color.FromArgb(150, 0, 0, 0))
            };

            Border dialogBorder = new Border
            {
                Width = Math.Min(460, Math.Max(280, width - 32)),
                MaxHeight = Math.Max(240, height - 40),
                Padding = new Thickness(20),
                Background = new SolidColorBrush(
                    Color.FromArgb(255, 40, 40, 40)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            StackPanel dialogLayout = new StackPanel();

            TextBlock heading = new TextBlock
            {
                Text = YumantLocalization.T(title),
                FontSize = 22,
                Margin = new Thickness(0, 0, 0, 16),
                Foreground = new SolidColorBrush(Colors.White),
                TextWrapping = TextWrapping.Wrap
            };

            ScrollViewer contentScroller = new ScrollViewer
            {
                MaxHeight = Math.Max(120, height - 180),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = content
            };

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 20, 0, 0)
            };

            AppBarButton cancelButton = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                IsCompact = true,
                Label = YumantLocalization.T("Отмена"),
                Icon = new SymbolIcon(Symbol.Cancel),
                Margin = new Thickness(0, 0, 8, 0),
            };

            AppBarButton acceptButton = new AppBarButton
            {
                Style = Application.Current.Resources["CompactIconAppBarButtonStyle"] as Style,
                IsCompact = true,
                Label = YumantLocalization.T("Подтвердить"),
                Icon = new SymbolIcon(Symbol.Accept),
            };
            ToolTipService.SetToolTip(cancelButton, YumantLocalization.T(secondaryText));
            ToolTipService.SetToolTip(acceptButton, YumantLocalization.T(primaryText));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(cancelButton, YumantLocalization.T(secondaryText));
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(acceptButton, YumantLocalization.T(primaryText));

            cancelButton.Click += delegate
            {
                popup.IsOpen = false;
                completion.TrySetResult(false);
            };

            acceptButton.Click += delegate
            {
                popup.IsOpen = false;
                completion.TrySetResult(true);
            };

            buttons.Children.Add(cancelButton);
            buttons.Children.Add(acceptButton);

            dialogLayout.Children.Add(heading);
            dialogLayout.Children.Add(contentScroller);
            dialogLayout.Children.Add(buttons);

            dialogBorder.Child = dialogLayout;
            overlay.Children.Add(dialogBorder);

            popup.Child = overlay;
            ApplyHomeThemeToPopup(popup.Child as DependencyObject);
            popup.IsOpen = true;

            return await completion.Task;
        }

        private void ProjectNotesNewFile_Click(object sender, RoutedEventArgs e)
        {
            if (currentProjectNotesFolder == null ||
                IsInsideProjectNotesFolder(currentProjectNotesFolder) ||
                IsDiaryFilesRootFolder(currentProjectNotesFolder) ||
                IsInsideDiaryFilesFolder(currentProjectNotesFolder))
                return;

            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem createNote = new MenuFlyoutItem { Text = YumantLocalization.T("Новая заметка") };

            MetroInteractionEffects.SetIsEnabled(createNote, true);
            createNote.Click += async (s, args) => await CreateProjectNotesFileAsync(currentProjectNotesFolder);
            MenuFlyoutItem createFolder = new MenuFlyoutItem { Text = YumantLocalization.T("Новая папка") };

            MetroInteractionEffects.SetIsEnabled(createFolder, true);
            createFolder.Click += async (s, args) => await CreateProjectNotesFolderAsync(currentProjectNotesFolder);
            menu.Items.Add(createNote);
            menu.Items.Add(createFolder);
            if (ProjectNotesNewFileButton != null)
            {
                ApplyHomeThemeToMenuFlyout(menu);
                menu.ShowAt(ProjectNotesNewFileButton);
            }
        }

        private void ProjectNotesFile_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            FrameworkElement target = sender as FrameworkElement;
            StorageFile file = target == null ? null : target.Tag as StorageFile;
            if (file == null) return;
            e.Handled = true;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem rename = new MenuFlyoutItem { Text = YumantLocalization.T("Переименовать") };

            MetroInteractionEffects.SetIsEnabled(rename, true);
            rename.Click += async (s, args) => await RenameProjectNotesFileAsync(file);
            menu.Items.Add(rename);
            MenuFlyoutItem delete = new MenuFlyoutItem { Text = YumantLocalization.T("Удалить") };

            MetroInteractionEffects.SetIsEnabled(delete, true);
            delete.Click += async (s, args) =>
            {
                MessageDialog confirm = new MessageDialog(YumantLocalization.T("Удалить файл «") + file.Name + YumantLocalization.T("»?"));
                confirm.Commands.Add(new UICommand(YumantLocalization.T("Удалить"))); confirm.Commands.Add(new UICommand(YumantLocalization.T("Отмена")));
                confirm.DefaultCommandIndex = 1; confirm.CancelCommandIndex = 1;
                IUICommand choice = await confirm.ShowAsync();
                if (choice == null || choice.Label != YumantLocalization.T("Удалить")) return;
                string errorMessage = null;
                try
                {
                    await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
                    try
                    {
                        string parentPath = System.IO.Path.GetDirectoryName(file.Path);
                        StorageFolder parentFolder = await StorageFolder.GetFolderFromPathAsync(parentPath);
                        StorageFile meta = await parentFolder.GetFileAsync(file.Name + ".link");
                        await meta.DeleteAsync();
                    }
                    catch { }
                    await RefreshProjectNotesPageAsync();
                }
                catch (Exception ex)
                {
                    errorMessage = "Не удалось удалить файл: " + ex.Message;
                }

                if (!String.IsNullOrEmpty(errorMessage))
                    await ShowMessageAsync(errorMessage);
            };
            menu.Items.Add(delete);
            ApplyHomeThemeToMenuFlyout(menu);
            menu.ShowAt(target);
        }

        private async void ProjectNotesFolderCard_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            StorageFolder folder = element == null ? null : element.Tag as StorageFolder;
            if (folder != null) await OpenProjectNotesFolderAsync(folder);
        }

        private async void ProjectNotesFileCard_Tapped(object sender, TappedRoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            StorageFile file = element == null ? null : element.Tag as StorageFile;
            if (file != null) await OpenEditorAsync(file);
        }

        private void ProjectNotesItemsPanel_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (currentProjectNotesFolder == null || IsDiaryFilesRootFolder(currentProjectNotesFolder) ||
                IsInsideProjectNotesFolder(currentProjectNotesFolder) || IsInsideDiaryFilesFolder(currentProjectNotesFolder)) return;
            e.Handled = true;
            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem createFolder = new MenuFlyoutItem { Text = YumantLocalization.T("Создать папку") };

            MetroInteractionEffects.SetIsEnabled(createFolder, true);
            createFolder.Click += async (s, args) => await CreateProjectNotesFolderAsync(currentProjectNotesFolder);
            menu.Items.Add(createFolder);
            MenuFlyoutItem createNote = new MenuFlyoutItem { Text = YumantLocalization.T("Создать заметку") };

            MetroInteractionEffects.SetIsEnabled(createNote, true);
            createNote.Click += async (s, args) => await CreateProjectNotesFileAsync(currentProjectNotesFolder);
            menu.Items.Add(createNote);
            ApplyHomeThemeToMenuFlyout(menu);
            menu.ShowAt(ProjectNotesItemsPanel);
        }

        private async Task CreateProjectNotesFolderAsync(StorageFolder parent)
        {
            if (parent == null || IsDiaryFilesRootFolder(parent) || IsInsideProjectNotesFolder(parent) || IsInsideDiaryFilesFolder(parent)) return;
            TextBox name = new TextBox { PlaceholderText = YumantLocalization.T("Название папки") };
            bool accepted = await ShowCompatDialogAsync("Новая папка", name, "Создать", "Отмена");
            if (!accepted || String.IsNullOrWhiteSpace(name.Text)) return;
            string folderName = name.Text.Trim();
            if (!IsValidStorageName(folderName)) { await ShowMessageAsync("Укажи допустимое имя папки."); return; }
            string createFolderError = null;
            try { await parent.CreateFolderAsync(folderName, CreationCollisionOption.FailIfExists); }
            catch (Exception ex) { createFolderError = "Не удалось создать папку: " + ex.Message; }
            if (createFolderError != null)
                await ShowMessageAsync(createFolderError);
            await RefreshProjectNotesPageAsync();
        }

        private async Task CreateProjectNotesFileAsync(StorageFolder parent)
        {
            if (parent == null || IsDiaryFilesRootFolder(parent) || IsInsideProjectNotesFolder(parent) || IsInsideDiaryFilesFolder(parent)) return;
            TextBox name = new TextBox { PlaceholderText = YumantLocalization.T("Название заметки без расширения") };
            bool accepted = await ShowCompatDialogAsync("Новая заметка", name, "Создать", "Отмена");
            if (!accepted || String.IsNullOrWhiteSpace(name.Text)) return;
            string fileName = name.Text.Trim();
            if (!IsValidStorageName(fileName)) { await ShowMessageAsync("Укажи допустимое имя заметки."); return; }
            if (!fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                !fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                !fileName.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase)) fileName += ".md";
            string createNoteError = null;
            try
            {
                StorageFile file = await parent.CreateFileAsync(fileName, CreationCollisionOption.FailIfExists);
                await OpenEditorAsync(file);
            }
            catch (Exception ex) { createNoteError = "Не удалось создать заметку: " + ex.Message; }
            if (createNoteError != null)
                await ShowMessageAsync(createNoteError);
            await RefreshProjectNotesPageAsync();
        }

        private async Task RenameProjectFileAsync(StorageFile file)
        {
            if (file == null) return;
            string oldPath = file.Path;
            int oldGoal = GetFileGoal(file);
            string oldType = GetFileType(file);
            string extension = file.FileType;
            string initial = System.IO.Path.GetFileNameWithoutExtension(file.Name);
            string input = await ShowTextInputAsync("Переименовать файл", "Название файла", "Сохранить", initial);
            if (input == null) return;
            string name = input.Trim();
            if (String.IsNullOrWhiteSpace(name) || !IsValidStorageName(name))
            {
                await ShowMessageAsync("Укажи допустимое имя файла.");
                return;
            }
            if (!String.IsNullOrEmpty(extension) && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - extension.Length);
            name += extension;
            string errorMessage = null;
            try
            {
                await file.RenameAsync(name, NameCollisionOption.FailIfExists);
                StorageFolder parent = await file.GetParentAsync();
                StorageFile renamed = await parent.GetFileAsync(name);
                SaveFileGoal(renamed, oldGoal);
                SaveFileType(renamed, oldType);
                YumantCache.Remove(oldPath);
                foreach (List<StorageFile> cachedFiles in projectFilesByFolder.Values)
                    cachedFiles.RemoveAll(existing => existing != null && String.Equals(existing.Path, oldPath, StringComparison.OrdinalIgnoreCase));
                await RegisterProjectFileInCacheAsync(parent, renamed);
                if (currentProjectFolder != null) await ShowProjectChaptersAsync(currentProjectFolder);
                else await RefreshProjectsFromCacheAsync(null);
            }
            catch (Exception ex) { errorMessage = "Не удалось переименовать файл: " + ex.Message; }
            if (!String.IsNullOrEmpty(errorMessage)) await ShowMessageAsync(errorMessage);
        }

        private async Task RenameProjectFolderAsync(StorageFolder folder)
        {
            if (folder == null || projectsFolder == null || String.Equals(folder.Path, projectsFolder.Path, StringComparison.OrdinalIgnoreCase)) return;
            string oldPath = folder.Path.TrimEnd('\\', '/');
            string oldKey = GetProjectSettingsKey(folder);
            string input = await ShowTextInputAsync("Переименовать папку", "Название папки", "Сохранить", folder.Name);
            if (input == null) return;
            string name = input.Trim();
            if (String.IsNullOrWhiteSpace(name) || !IsValidStorageName(name))
            {
                await ShowMessageAsync("Укажи допустимое имя папки.");
                return;
            }
            string errorMessage = null;
            try
            {
                StorageFolder parent = await folder.GetParentAsync();
                bool isSelectedProject = currentProjectFolder != null &&
                    String.Equals(currentProjectFolder.Path.TrimEnd('\\', '/'), oldPath, StringComparison.OrdinalIgnoreCase);
                bool browseWasInside = currentProjectBrowseFolder != null &&
                    (String.Equals(currentProjectBrowseFolder.Path.TrimEnd('\\', '/'), oldPath, StringComparison.OrdinalIgnoreCase) ||
                     currentProjectBrowseFolder.Path.TrimEnd('\\', '/').StartsWith(oldPath + "\\", StringComparison.OrdinalIgnoreCase));
                await folder.RenameAsync(name, NameCollisionOption.FailIfExists);
                StorageFolder renamed = await parent.GetFolderAsync(name);
                await UpdateProjectRootNoteLinkAsync(oldPath, renamed);
                string newKey = GetProjectSettingsKey(renamed);
                string[] prefixes = new string[] { "Yumant_ProjectType_", "Yumant_ProjectDescription_", "Yumant_ProjectIcon_", "Yumant_ProjectGoal_", "Yumant_ProjectGoalNotified_" };
                foreach (string prefix in prefixes)
                {
                    object value = ReadSetting(prefix + oldKey);
                    if (value != null) SaveSetting(prefix + newKey, value);
                }

                projectFolderCacheLoaded = false;
                projectFolderTreeLoaded = false;
                projectFilesByFolder.Clear();
                if (isSelectedProject)
                {
                    currentProjectFolder = renamed;
                    currentProjectBrowseFolder = renamed;
                    projectBrowseFolderStack.Clear();
                    projectBrowseFolderStack.Push(renamed);
                    await RefreshProjectsFromCacheAsync(null);
                }
                else if (currentProjectFolder != null)
                {
                    if (browseWasInside)
                        await NavigateToProjectBrowseFolderAsync(parent);
                    else
                        await ShowProjectChaptersAsync(currentProjectFolder);
                }
                else
                {
                    await RefreshProjectsFromCacheAsync(null);
                }
            }
            catch (Exception ex) { errorMessage = "Не удалось переименовать папку: " + ex.Message; }
            if (!String.IsNullOrEmpty(errorMessage)) await ShowMessageAsync(errorMessage);
        }

        private async Task RenameProjectNotesFolderAsync(StorageFolder folder)
        {
            if (folder == null || projectNotesRootFolder == null || IsProtectedDiaryReferenceFolder(folder) || IsInsideDiaryFilesFolder(folder)) return;
            string oldKey = GetProjectSettingsKey(folder);
            string name = await ShowTextInputAsync("Переименовать папку", "Название папки", "Сохранить", folder.Name);
            if (name == null) return;
            name = name.Trim();
            if (String.IsNullOrWhiteSpace(name) || !IsValidStorageName(name))
            {
                await ShowMessageAsync("Укажи допустимое имя папки.");
                return;
            }
            string errorMessage = null;
            try
            {
                StorageFolder parent = await folder.GetParentAsync();
                await folder.RenameAsync(name, NameCollisionOption.FailIfExists);
                StorageFolder renamed = await parent.GetFolderAsync(name);
                string newKey = GetProjectSettingsKey(renamed);
                string[] prefixes = new string[] { "Yumant_ProjectDescription_", "Yumant_ProjectIcon_", "Yumant_ProjectNotesItemOrder_" };
                foreach (string prefix in prefixes)
                {
                    object value = ReadSetting(prefix + oldKey);
                    if (value != null) SaveSetting(prefix + newKey, value);
                }
                await OpenProjectNotesFolderAsync(parent);
            }
            catch (Exception ex) { errorMessage = "Не удалось переименовать папку: " + ex.Message; }
            if (!String.IsNullOrEmpty(errorMessage)) await ShowMessageAsync(errorMessage);
        }

        private async Task RenameProjectNotesFileAsync(StorageFile file)
        {
            if (file == null) return;
            string oldFileName = file.Name;
            string name = await ShowTextInputAsync("Переименовать заметку", "Название заметки", "Сохранить", System.IO.Path.GetFileNameWithoutExtension(oldFileName));
            if (name == null) return;
            name = name.Trim();
            if (String.IsNullOrWhiteSpace(name) || !IsValidStorageName(name))
            {
                await ShowMessageAsync("Укажи допустимое имя заметки.");
                return;
            }
            string extension = file.FileType;
            if (!String.IsNullOrEmpty(extension) && !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name += extension;
            string errorMessage = null;
            try
            {
                StorageFolder parent = await file.GetParentAsync();
                StorageFile link = null;
                try { link = await parent.GetFileAsync(oldFileName + ".link"); } catch { }
                await file.RenameAsync(name, NameCollisionOption.FailIfExists);
                if (link != null) await link.RenameAsync(name + ".link", NameCollisionOption.FailIfExists);
                await RefreshProjectNotesPageAsync();
            }
            catch (Exception ex) { errorMessage = "Не удалось переименовать заметку: " + ex.Message; }
            if (!String.IsNullOrEmpty(errorMessage)) await ShowMessageAsync(errorMessage);
        }



        private async Task OpenProjectNotesFolderAsync(StorageFolder folder)
        {
            if (folder == null) return;

            // Восстанавливаем всю цепочку родителей, чтобы «Назад» возвращала
            // на правильный уровень и корнем оставалась папка Заметки.
            List<StorageFolder> ancestry = new List<StorageFolder>();
            StorageFolder current = folder;
            string rootPath = projectNotesRootFolder == null ? String.Empty : projectNotesRootFolder.Path.TrimEnd('\\', '/');
            while (current != null)
            {
                ancestry.Insert(0, current);
                if (!String.IsNullOrEmpty(rootPath) &&
                    String.Equals(current.Path.TrimEnd('\\', '/'), rootPath, StringComparison.OrdinalIgnoreCase))
                    break;
                try { current = await current.GetParentAsync(); }
                catch { current = null; }
            }

            currentProjectNotesFolder = folder;
            projectNotesFolderStack.Clear();
            foreach (StorageFolder parent in ancestry)
                projectNotesFolderStack.Push(parent);
            await RefreshProjectNotesPageAsync();
        }

        private void ProjectNotesFolder_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            FrameworkElement target = sender as FrameworkElement;
            StorageFolder folder = target == null ? null : target.Tag as StorageFolder;
            if (folder == null || projectNotesRootFolder == null) return;
            string folderPath = folder.Path.TrimEnd('\\', '/');
            string rootPath = projectNotesRootFolder.Path.TrimEnd('\\', '/');
            string projectNotesPath = System.IO.Path.Combine(rootPath, ProjectNotesFolderName).TrimEnd('\\', '/');
            if (String.Equals(folderPath, rootPath, StringComparison.OrdinalIgnoreCase)) return;
            e.Handled = true;
            MenuFlyout menu = new MenuFlyout();
            if (String.Equals(folderPath, projectNotesPath, StringComparison.OrdinalIgnoreCase))
            {
                MenuFlyoutItem collectionProperties = new MenuFlyoutItem { Text = YumantLocalization.T("Описание и значок") };

                MetroInteractionEffects.SetIsEnabled(collectionProperties, true);
                collectionProperties.Click += async (s, args) =>
                {
                    await EditFolderMetadataAsync(folder, false);
                    await RefreshProjectNotesPageAsync();
                };
                menu.Items.Add(collectionProperties);
                ApplyHomeThemeToMenuFlyout(menu);
                menu.ShowAt(target);
                return;
            }
            if (!IsDiaryFilesRootFolder(folder) && !IsInsideProjectNotesFolder(folder) && !IsInsideDiaryFilesFolder(folder))
            {
                MenuFlyoutItem createNote = new MenuFlyoutItem { Text = YumantLocalization.T("Создать заметку") };

                MetroInteractionEffects.SetIsEnabled(createNote, true);
                createNote.Click += async (s, args) => await CreateProjectNotesFileAsync(folder);
                menu.Items.Add(createNote);
                MenuFlyoutItem createFolder = new MenuFlyoutItem { Text = YumantLocalization.T("Создать папку внутри") };

                MetroInteractionEffects.SetIsEnabled(createFolder, true);
                createFolder.Click += async (s, args) => await CreateProjectNotesFolderAsync(folder);
                menu.Items.Add(createFolder);
            }
            if (!IsProtectedDiaryReferenceFolder(folder) && !IsInsideDiaryFilesFolder(folder))
            {
                MenuFlyoutItem rename = new MenuFlyoutItem { Text = YumantLocalization.T("Переименовать") };

                MetroInteractionEffects.SetIsEnabled(rename, true);
                rename.Click += async (s, args) => await RenameProjectNotesFolderAsync(folder);
                menu.Items.Add(rename);
                MenuFlyoutItem properties = new MenuFlyoutItem { Text = YumantLocalization.T("Описание и значок") };

                MetroInteractionEffects.SetIsEnabled(properties, true);
                properties.Click += async (s, args) =>
                {
                    await EditFolderMetadataAsync(folder, false);
                    await RefreshProjectNotesPageAsync();
                };
                menu.Items.Add(properties);
            }
            if (IsProtectedDiaryReferenceFolder(folder) || IsInsideDiaryFilesFolder(folder))
            {
                ApplyHomeThemeToMenuFlyout(menu);
                menu.ShowAt(target);
                return;
            }
            MenuFlyoutItem delete = new MenuFlyoutItem { Text = YumantLocalization.T("Удалить папку") };

            MetroInteractionEffects.SetIsEnabled(delete, true);
            delete.Click += async (s, args) =>
            {
                MessageDialog confirm = new MessageDialog(YumantLocalization.T("Удалить папку «") + folder.Name + YumantLocalization.T("» вместе со всем содержимым?"));
                confirm.Commands.Add(new UICommand(YumantLocalization.T("Удалить"))); confirm.Commands.Add(new UICommand(YumantLocalization.T("Отмена")));
                confirm.DefaultCommandIndex = 1; confirm.CancelCommandIndex = 1;
                IUICommand choice = await confirm.ShowAsync(); if (choice == null || choice.Label != YumantLocalization.T("Удалить")) return;
                string errorMessage = null;
                try
                {
                    await folder.DeleteAsync(StorageDeleteOption.PermanentDelete);
                    await RefreshProjectNotesPageAsync();
                }
                catch (Exception ex)
                {
                    errorMessage = "Не удалось удалить папку: " + ex.Message;
                }

                if (!String.IsNullOrEmpty(errorMessage))
                    await ShowMessageAsync(errorMessage);
            };
            menu.Items.Add(delete);
            ApplyHomeThemeToMenuFlyout(menu);
            menu.ShowAt(target);
        }



        private async void ProjectNotesUp_Click(object sender, RoutedEventArgs e)
        {
            if (projectNotesFolderStack.Count <= 1)
            {
                ShowPageSelector();
                return;
            }
            projectNotesFolderStack.Pop();
            currentProjectNotesFolder = projectNotesFolderStack.Peek();
            await RefreshProjectNotesPageAsync();
        }

        // Обновление данных активной страницы из уже подключённого хранилища.
        // Обработчик оставлен для старых вариантов HomePage.xaml, где команда
        // находится в нижней AppBar-панели.
        private async void RefreshHome_Click(object sender, RoutedEventArgs e)
        {
            string errorMessage = null;
            try
            {
                await RefreshHomeFromCacheAsync();

                if (IsHomePageSelected("Projects"))
                {
                    if (currentProjectFolder != null)
                        await ShowProjectChaptersAsync(currentProjectFolder);
                    else
                        await RefreshProjectsFromCacheAsync(null);
                }
                else if (IsHomePageSelected("Notes"))
                {
                    await RefreshProjectNotesPageAsync();
                }
                else if (IsHomePageSelected("Graph"))
                {
                    await RefreshNotesGraphAsync();
                }
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось обновить данные: " + ex.Message;
            }

            // C# 5 не разрешает await внутри catch: показываем сообщение после catch.
            if (errorMessage != null)
                await ShowMessageAsync(errorMessage);
        }

        // Создаёт или открывает запись дневника для выбранной на плитке даты.
        // Используется также старой нижней AppBar-командой «Новая заметка».
        private void NewNote_Click(object sender, RoutedEventArgs e)
        {
            TodayOpenButton_Click(sender, e);
        }

        // Совместимость с ComboBox порядка трёх основных страниц в старых
        // вариантах HomePage.xaml. Дополнительные разделы сохраняют свой порядок.
        private void HomePageOrderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoadingHomeSettings)
                return;

            ComboBox combo = sender as ComboBox;
            if (combo == null || combo.SelectedIndex < 0 || combo.SelectedIndex > 5)
                return;

            string[][] permutations = new string[][]
            {
                new string[] { "Diary", "Projects", "Notes" },
                new string[] { "Diary", "Notes", "Projects" },
                new string[] { "Projects", "Diary", "Notes" },
                new string[] { "Projects", "Notes", "Diary" },
                new string[] { "Notes", "Diary", "Projects" },
                new string[] { "Notes", "Projects", "Diary" }
            };

            string[] primaryOrder = permutations[combo.SelectedIndex];
            List<string> newOrder = new List<string>(primaryOrder);
            List<string> currentOrder = GetHomeSectionOrder();

            foreach (string key in currentOrder)
            {
                if (key != "Diary" && key != "Projects" && key != "Notes" &&
                    !newOrder.Contains(key))
                    newOrder.Add(key);
            }

            SaveSetting("HomeSectionOrder", String.Join("|", newOrder.ToArray()));
            PopulateHomeSectionOrderPanel();
            ApplyHomePageOrder();
        }

        // Создать папку в текущем расположении раздела «Заметки».
        private async void ProjectNotesNewFolder_Click(object sender, RoutedEventArgs e)
        {
            string errorMessage = null;
            try
            {
                if (currentProjectNotesFolder == null)
                    await EnsureProjectNotesRootAsync();

                if (currentProjectNotesFolder != null)
                    await CreateProjectNotesFolderAsync(currentProjectNotesFolder);
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось создать папку: " + ex.Message;
            }

            // Асинхронный диалог вызывается уже после завершения catch.
            if (errorMessage != null)
                await ShowMessageAsync(errorMessage);
        }

        // Выбрать новую корневую папку раздела «Заметки» и сохранить разрешение
        // FutureAccessList, чтобы папка оставалась доступной после перезапуска.
        private async void ProjectNotesChooseRoot_Click(object sender, RoutedEventArgs e)
        {
            FolderPicker picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add("*");

            StorageFolder selectedFolder = await picker.PickSingleFolderAsync();
            if (selectedFolder == null)
                return;

            string errorMessage = null;
            try
            {
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(
                    ProjectNotesRootToken, selectedFolder);
                SaveSetting(ProjectNotesRootTokenKey, ProjectNotesRootToken);

                projectNotesRootFolder = selectedFolder;
                currentProjectNotesFolder = selectedFolder;
                projectNotesFolderStack.Clear();
                projectNotesFolderStack.Push(selectedFolder);

                notesFolderTreeLoaded = false;
                notesFolderTreeRootPath = null;
                notesKnownFolders.Clear();
                notesFolderModifiedTicks.Clear();

                await selectedFolder.CreateFolderAsync(
                    ProjectNotesFolderName, CreationCollisionOption.OpenIfExists);
                await EnsureDiaryFilesFolderAsync();
                await RefreshProjectNotesPageAsync();
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось подключить папку заметок: " + ex.Message;
            }

            // C# 5: await размещён после catch, а не внутри его тела.
            if (errorMessage != null)
                await ShowMessageAsync(errorMessage);
        }

        private async void OpenNote_Click(object sender, RoutedEventArgs e)
        {
            FileOpenPicker picker = new FileOpenPicker();
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.ViewMode = PickerViewMode.List;
            picker.FileTypeFilter.Add(".md");
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add(".markdown");

            StorageFile file = await picker.PickSingleFileAsync();
            if (file == null) return;
            await OpenEditorAsync(file);
        }

        private async Task OpenEditorAsync(StorageFile file)
        {
            if (file == null) return;

            string errorMessage = null;

            try
            {
                StorageApplicationPermissions.FutureAccessList.AddOrReplace(LastFileToken, file);
                SaveSetting(LastFileTokenKey, LastFileToken);
                Frame.Navigate(typeof(MainPage), LastFileToken);
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось открыть редактор:\n" + ex.Message;
            }

            if (errorMessage != null)
            {
                Windows.UI.Popups.MessageDialog dialog = new Windows.UI.Popups.MessageDialog(YumantLocalization.T(errorMessage));
                await dialog.ShowAsync();
            }
        }

        private sealed class ProjectInfo
        {
            public string Name;
            public StorageFolder Folder;
            public int WordCount;
            public int FileCount;
            public DateTime LastModified;
            public int GoalWords;
            public int NotifiedGoal;
            public bool IsRoot;
        }
        // Совместимость с версиями HomePage.xaml, в которых основной раздел
        // размещён во FlipView. При выборе страницы графа обновляем граф дневника.
        private async void GraphAwareHomeFlipView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            FlipView flipView = sender as FlipView;
            if (flipView == null)
                return;

            object selectedItem = flipView.SelectedItem;
            FrameworkElement selectedElement = selectedItem as FrameworkElement;
            FlipViewItem selectedFlipViewItem = selectedItem as FlipViewItem;

            bool graphSelected = false;

            if (selectedElement != null)
            {
                string selectedTag = selectedElement.Tag as string;
                graphSelected = String.Equals(selectedTag, "Graph", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(selectedElement.Name, "GraphPageItem", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(selectedElement.Name, "GraphPageRoot", StringComparison.OrdinalIgnoreCase);
            }

            // В некоторых XAML-версиях SelectedItem — это FlipViewItem,
            // а Tag="Graph" назначен его содержимому.
            if (!graphSelected && selectedFlipViewItem != null)
            {
                FrameworkElement pageContent = selectedFlipViewItem.Content as FrameworkElement;
                if (pageContent != null)
                {
                    string contentTag = pageContent.Tag as string;
                    graphSelected = String.Equals(contentTag, "Graph", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(pageContent.Name, "GraphPageItem", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(pageContent.Name, "GraphPageRoot", StringComparison.OrdinalIgnoreCase);
                }
            }

            if (!graphSelected)
                return;

            string errorMessage = null;
            try
            {
                await RefreshNotesGraphAsync();
            }
            catch (Exception ex)
            {
                errorMessage = "Не удалось обновить граф: " + ex.Message;
            }

            // В C# 5 await нельзя размещать внутри catch.
            if (!String.IsNullOrEmpty(errorMessage))
                await ShowMessageAsync(errorMessage);
        }

        // Compatibility for older XAML copies. The manual color picker was removed;
        // the current UI exposes only the predefined accent palette.
        private void HomeCustomAccentButton_Click(object sender, RoutedEventArgs e)
        {
        }

    }

}