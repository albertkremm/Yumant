using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Foundation;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Text;
using Windows.UI.Core;
using Windows.System;
using Windows.Devices.Input;
using Windows.UI.Input;
using Windows.UI.ApplicationSettings;

namespace Yumant
{
    public sealed partial class MainPage : Page
    {
        private const string EmbeddedFontName = "iA Writer Mono S";
        private const string EmbeddedFontUri =
            "ms-appx:///Assets/Fonts/iAWriterMonoS-Regular.ttf#iA Writer Mono S";
        private const string LastFileTokenKey = "Yumant_LastOpenedFile";
        private const string LastFileToken = "Yumant_LastDocument";
        private const string DiaryFolderTokenKey = "Yumant_DiaryFolder";
        private const string DiaryFolderToken = "Yumant_DiaryFolderToken";
        private const string BackupFolderName = "Backups";
        private const string AutoSaveDraftName = "Yumant_Autosave_Draft.md";
        private const int MaxBackupsPerFile = 10;

        private StorageFile currentFile;
        private string requestedFileToken;
        private bool isProjectReadingMode;
        private bool suppressCaretAutoScroll;

        private DispatcherTimer sentenceFocusTimer;
        private DispatcherTimer markdownTimer;
        private DispatcherTimer autoSaveTimer;
        private DispatcherTimer wordCountTimer;
        private int cachedWordCount;
        private int cachedWordCountVersion = -1;
        private bool wordCountRefreshRunning;
        private bool wordCountBaselinePending;
        private bool wordCountBaselineInvalid;
        private int wordCountBaselineVersion;
        private int wordCountBaselineDelta;
        private int wordCountDeltaRecordedVersion = -1;

        // Порционное форматирование Markdown и debounce прокрутки.
        private DispatcherTimer incrementalMarkdownTimer;
        private int incrementalMarkdownPos = 0;
        private long incrementalMarkdownStartTicks = 0;
        private int incrementalMarkdownLength;
        private int incrementalMarkdownVersion;
        private bool incrementalMarkdownNeedsRestart;
        private bool incrementalMarkdownInLongLine;
        private long lastEditTicks = 0;
        private int lastCaretPos = 0;
        private DispatcherTimer scrollDebounceTimer;

        private StorageFile goalCachedFor;
        private int currentFileGoal;

        private bool sentenceFocusEnabled;
        private bool markdownFormattingEnabled = true;
        private bool isUpdatingFocus;
        private bool settingsLoaded;
        private bool pageInitialized;
        private bool isShareHandlerAttached;
        private bool isApplyingMarkdown;
        private bool isSettingsCharmRegistered;
        private bool isRestoringDocument;
        private DispatcherTimer editorClockTimer;
        private bool projectNotesLoading;
        private bool projectNotesDirty;
        private string projectNotesCachePath;
        private bool projectNotesVisible;
        private bool projectNotesAvailable;
        private bool projectNotesSaving;
        private StorageFolder projectNotesStorageFolder;
        private DispatcherTimer projectNotesSaveTimer;

        private readonly SemaphoreSlim saveSemaphore = new SemaphoreSlim(1, 1);

        private bool hasUnsavedChanges;
        private bool isAutoSaveRunning;
        private bool autoSavePending;
        private bool isUsingDraft;
        private int editVersion;

        // In paged modes RichEditBox contains the active page. In continuous mode
        // it contains the complete document; the piece table still tracks local edits
        // so normal typing does not copy/rebuild the entire document.
        // Page size is a target in words. Sentence integrity takes priority, so a
        // long sentence may overflow the target rather than being split.
        private const int DefaultEditorPageWords = 1000;
        private const int MinimumEditorPageWords = 500;
        private const int MaximumEditorPageWords = 2000;
        private const int EditorPageWordsStep = 100;
        // The temporary window is used only while a paged document's index is
        // being built. Continuous mode loads the complete document into RichEditBox.
        private const int PageBootstrapWindowCharacters = 16384;
        private const int BookPageWords = 300;
        private const int EditorPaginationModeWords = 0;
        private const int EditorPaginationModeScreen = 1;
        private const int EditorPaginationModeBook = 2;
        private const int EditorPaginationModeNone = 3;
        private int editorPaginationMode = EditorPaginationModeWords;
        private bool editorPaginationEnabled = true;
        private int wordsPerEditorPage = DefaultEditorPageWords;
        private bool swipePointerActive;
        private uint swipePointerId;
        private Point swipeStartPoint;
        private bool swipePointerIsTouch;
        private double lastEditorScrollOffset = Double.NaN;
        private bool pendingPageNavigationAlignToEdge;
        private readonly VirtualTextDocument documentModel = new VirtualTextDocument();
        private int editorWindowStart;
        private int editorWindowLength;
        private bool isLoadingEditorWindow;
        private bool isSyncingEditorChange;
        private bool isRebasingEditorWindow;
        private bool editorCaretDetached;
        private int logicalCaretPosition;
        private int logicalSelectionAnchor;
        private int pendingOldSelectionStart;
        private int pendingOldSelectionEnd;
        private int pendingOldCaret;
        private VirtualKey pendingEditKey;
        private bool hasPendingEdit;
        private ScrollViewer editorScrollViewerForVirtualization;
        private double typewriterProgrammaticOffset = Double.NaN;

        // Word-sized page index. The complete text stays in VirtualTextDocument;
        // RichEditBox loads one page of up to 1000 words. The page index is built
        // from the immutable piece-table snapshot on a worker task.
        private List<int> editorPageStarts = new List<int> { 0 };
        private int currentEditorPageIndex;
        private bool editorPageIndexReady;
        private bool pageIndexBuildRunning;
        private bool pageIndexRebuildPending;
        private int pageIndexGeneration;
        private DispatcherTimer pageLayoutTimer;
        private DispatcherTimer pageNavigationTimer;
        private Storyboard pageTurnStoryboard;
        private TranslateTransform pageTurnTransform;
        private int pageTurnGeneration;
        private int pendingPageNavigationDelta;
        private const int MaximumVisiblePageDots = 11;

        // Ctrl+A может охватывать весь документ, хотя RichEditBox отображает
        // только активное окно. Реальные границы выделения хранятся в модели.
        private bool hasVirtualSelection;
        private int virtualSelectionStart;
        private int virtualSelectionEnd;
        private readonly List<EditorEditOperation> undoHistory = new List<EditorEditOperation>();
        private readonly List<EditorEditOperation> redoHistory = new List<EditorEditOperation>();
        private const int MaxUndoHistory = 500;
        private DispatcherTimer outlineUpdateTimer;
        private bool isUpdatingOutline;
        private readonly List<int> outlinePositions = new List<int>();

        private bool isApplyingSmartPunctuation;

        private int previousSentenceStart = -1;
        private int previousSentenceLength = 0;
        private int previousSentenceVersion = -1;

        private string currentTheme = "Standard";
        private string currentAccentHex = "#BE6923";
        private Color currentAccentColor = Color.FromArgb(255, 190, 105, 35);

        // Keep the original XAML brushes so switching back to a dark theme
        // restores the exact previous appearance instead of accumulating changes.
        private readonly Dictionary<TextBlock, Brush> pageThemeTextForegrounds =
            new Dictionary<TextBlock, Brush>();
        private readonly Dictionary<Control, Brush> pageThemeControlForegrounds =
            new Dictionary<Control, Brush>();
        private readonly Dictionary<Control, Brush> pageThemeControlBackgrounds =
            new Dictionary<Control, Brush>();
        private readonly Dictionary<Control, Brush> pageThemeControlBorders =
            new Dictionary<Control, Brush>();
        private readonly Dictionary<Border, Brush> pageThemeBorderBackgrounds =
            new Dictionary<Border, Brush>();
        private readonly Dictionary<Border, Brush> pageThemeBorderBrushes =
            new Dictionary<Border, Brush>();
        private readonly Dictionary<Panel, Brush> pageThemePanelBackgrounds =
            new Dictionary<Panel, Brush>();

        private bool typewriterModeEnabled;
        private bool isTypewriterScrolling;
        // In Typewriter mode, manual scrolling temporarily enters a reading state:
        // the outer ScrollViewer scrolls freely and the caret is hidden by moving
        // keyboard focus away from RichEditBox. A tap on a text line resumes it.
        private bool typewriterReadingScrollActive;

        private readonly List<string> availableFonts = new List<string>
        {
            EmbeddedFontName, "Segoe UI", "Arial", "Calibri", "Cambria", "Consolas",
            "Courier New", "Georgia", "Tahoma", "Times New Roman", "Verdana"
        };

        private sealed class EditorEditOperation
        {
            public int Start;
            public string RemovedText;
            public string InsertedText;
            public long TimestampTicks;
        }

        protected override void OnNavigatedTo(Windows.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            YumantLocalization.TranslateVisualTree(this);
            requestedFileToken = e.Parameter as string;
        }

        public MainPage()
        {
            InitializeComponent();
            YumantLocalization.TranslateVisualTree(this);
            this.Loaded += MainPage_LoadedLocalization;
            InitializeFonts();
            InitializeTimers();
            InitializeEditorClockTimer();
            projectNotesSaveTimer = new DispatcherTimer();
            projectNotesSaveTimer.Interval = TimeSpan.FromSeconds(1);
            projectNotesSaveTimer.Tick += ProjectNotesSaveTimer_Tick;
            EditorTextBox.Document.SetText(TextSetOptions.None, "");
            EditorTextBox.Loaded += EditorTextBox_Loaded;
            EditorTextBox.PointerPressed += EditorTextBox_PointerPressed;
            InitializeOutlineTimer();
            UpdateWordCount();
            Window.Current.CoreWindow.KeyDown += CoreWindow_KeyDown;
        }

        private void InitializeOutlineTimer()
        {
            outlineUpdateTimer = new DispatcherTimer();
            outlineUpdateTimer.Interval = TimeSpan.FromMilliseconds(900);
            outlineUpdateTimer.Tick += OutlineUpdateTimer_Tick;
        }

        private void MainPage_LoadedLocalization(object sender, RoutedEventArgs e)
        {
            YumantLocalization.TranslateVisualTree(this);
        }

        private void EditorTextBox_Loaded(object sender, RoutedEventArgs e)
        {
            AttachEditorScrollViewerForVirtualization();
        }

        // The outer EditorScrollViewer is shared by all modes. In paged modes it
        // scrolls only the active page; in continuous mode it scrolls the complete
        // RichEditBox document. Vertical scrolling never turns or reloads a page.
        private void AttachEditorScrollViewerForVirtualization()
        {
            if (EditorScrollViewer == null) return;
            if (editorScrollViewerForVirtualization == EditorScrollViewer)
            {
                editorScrollViewerForVirtualization.ViewChanged -= EditorScrollViewer_ViewChanged;
                editorScrollViewerForVirtualization.ViewChanged += EditorScrollViewer_ViewChanged;
                return;
            }

            if (editorScrollViewerForVirtualization != null)
                editorScrollViewerForVirtualization.ViewChanged -= EditorScrollViewer_ViewChanged;

            editorScrollViewerForVirtualization = EditorScrollViewer;
            editorScrollViewerForVirtualization.ViewChanged += EditorScrollViewer_ViewChanged;
            editorScrollViewerForVirtualization.VerticalScrollMode = ScrollMode.Enabled;
            editorScrollViewerForVirtualization.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        }

        private void EditorScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (isLoadingEditorWindow || isRebasingEditorWindow || isTypewriterScrolling ||
                editorScrollViewerForVirtualization == null) return;

            double currentOffset = editorScrollViewerForVirtualization.VerticalOffset;
            double previousOffset = lastEditorScrollOffset;
            if (!Double.IsNaN(typewriterProgrammaticOffset))
            {
                if (Math.Abs(currentOffset - typewriterProgrammaticOffset) < 2.5)
                {
                    lastEditorScrollOffset = currentOffset;
                    if (!e.IsIntermediate)
                        typewriterProgrammaticOffset = Double.NaN;
                    return;
                }
                typewriterProgrammaticOffset = Double.NaN;
            }

            lastEditorScrollOffset = currentOffset;

            // Vertical scrolling is always ordinary reading inside the current page.
            // It never changes the logical page, reloads RichEditBox or rebases text.
            // In Typewriter mode a manual vertical gesture temporarily enters reading mode.
            if (typewriterModeEnabled && !typewriterReadingScrollActive &&
                !Double.IsNaN(previousOffset) && Math.Abs(currentOffset - previousOffset) > 0.5)
                EnterTypewriterReadingScroll();
        }

        private void InitializePageLayoutTimer()
        {
            if (pageLayoutTimer == null)
            {
                pageLayoutTimer = new DispatcherTimer();
                pageLayoutTimer.Interval = TimeSpan.FromMilliseconds(1100);
                pageLayoutTimer.Tick += PageLayoutTimer_Tick;
            }

            if (pageNavigationTimer == null)
            {
                pageNavigationTimer = new DispatcherTimer();
                pageNavigationTimer.Interval = TimeSpan.FromMilliseconds(110);
                pageNavigationTimer.Tick += PageNavigationTimer_Tick;
            }
        }

        private void SchedulePageLayoutRebuild()
        {
            if (!editorPaginationEnabled || documentModel == null || documentModel.Length <= 0) return;
            InitializePageLayoutTimer();
            // Page boundaries are adjusted immediately for edits. Recalculate the
            // expensive full index only after a quiet period, not every 1.1 seconds
            // during continuous typing on the ARM CPU.
            pageLayoutTimer.Stop();
            pageLayoutTimer.Start();
        }

        private async void PageLayoutTimer_Tick(object sender, object e)
        {
            if (pageLayoutTimer != null) pageLayoutTimer.Stop();
            await RebuildEditorPageIndexAsync(false);
        }

        private async void StartInitialPageLayoutBuild()
        {
            if (!editorPaginationEnabled)
            {
                editorPageIndexReady = false;
                editorPageStarts = new List<int> { 0 };
                currentEditorPageIndex = 0;
                UpdatePageDots();
                return;
            }
            await RebuildEditorPageIndexAsync(true);
        }

        private async Task RebuildEditorPageIndexAsync(bool forceReload)
        {
            if (!editorPaginationEnabled) return;
            if (documentModel == null || documentModel.Length <= 0)
            {
                editorPageStarts = new List<int> { 0 };
                editorPageIndexReady = true;
                currentEditorPageIndex = 0;
                UpdatePageDots();
                return;
            }

            if (pageIndexBuildRunning)
            {
                pageIndexRebuildPending = true;
                return;
            }

            pageIndexBuildRunning = true;
            pageIndexRebuildPending = false;
            int generation = ++pageIndexGeneration;
            int version = editVersion;
            VirtualTextDocument.VirtualTextDocumentSnapshot snapshot = null;

            try
            {
                snapshot = documentModel.CreateSnapshot();
                int requestedMode = editorPaginationMode;
                int requestedPageWords = wordsPerEditorPage;
                int requestedScreenLines = 0;
                int requestedScreenColumns = 0;
                if (requestedMode == EditorPaginationModeScreen)
                    GetScreenPageMetrics(out requestedScreenLines, out requestedScreenColumns);

                List<int> rebuiltStarts = await Task.Run(delegate
                {
                    if (requestedMode == EditorPaginationModeBook)
                        return snapshot.GetPageStartsByWordCount(BookPageWords);
                    if (requestedMode == EditorPaginationModeScreen)
                        return snapshot.GetPageStartsByLineCount(requestedScreenLines, requestedScreenColumns);
                    return snapshot.GetPageStartsByWordCount(requestedPageWords);
                });
                if (!editorPaginationEnabled || generation != pageIndexGeneration || requestedMode != editorPaginationMode) return;
                if (version != editVersion || requestedPageWords != wordsPerEditorPage)
                {
                    pageIndexRebuildPending = true;
                    return;
                }
                if (requestedMode == EditorPaginationModeScreen)
                {
                    int currentLines;
                    int currentColumns;
                    GetScreenPageMetrics(out currentLines, out currentColumns);
                    if (currentLines != requestedScreenLines || currentColumns != requestedScreenColumns)
                    {
                        pageIndexRebuildPending = true;
                        return;
                    }
                }

                if (rebuiltStarts == null || rebuiltStarts.Count == 0)
                    rebuiltStarts = new List<int> { 0 };

                editorPageStarts = rebuiltStarts;
                editorPageIndexReady = true;
                int target = logicalCaretPosition;
                if (target < 0) target = 0;
                if (target > documentModel.Length) target = documentModel.Length;
                int page = FindEditorPageIndex(target);
                int newStart = editorPageStarts[page];
                int newEnd = GetEditorPageEnd(page);
                int newLength = Math.Max(0, newEnd - newStart);
                bool needsReload = forceReload || editorWindowStart != newStart || editorWindowLength != newLength;
                currentEditorPageIndex = page;
                UpdatePageDots();

                if (needsReload)
                {
                    if (target < newStart || target > newEnd) target = newStart;
                    logicalCaretPosition = target;
                    logicalSelectionAnchor = target;
                    LoadEditorWindowAtStart(newStart, target, target, 0, true);
                }

                if (pendingPageNavigationDelta != 0)
                    SchedulePendingPageNavigation();
            }
            catch
            {
                pageIndexRebuildPending = false;
                // Never let an indexing failure take down the editor. Keep an
                // already working page table; on the first build fall back to one
                // continuous page rather than introducing unsafe mid-sentence cuts.
                if (generation == pageIndexGeneration && !editorPageIndexReady)
                {
                    editorPageStarts = new List<int> { 0 };
                    editorPageIndexReady = true;
                    currentEditorPageIndex = FindEditorPageIndex(logicalCaretPosition);
                    UpdatePageDots();
                    if (pendingPageNavigationDelta != 0)
                        SchedulePendingPageNavigation();
                }
            }
            finally
            {
                if (generation == pageIndexGeneration) pageIndexBuildRunning = false;
                if (pageIndexRebuildPending)
                {
                    pageIndexRebuildPending = false;
                    SchedulePageLayoutRebuild();
                }
            }
        }


        private void GetScreenPageMetrics(out int linesPerPage, out int charactersPerLine)
        {
            double viewportHeight = EditorScrollViewer != null ? EditorScrollViewer.ViewportHeight : 0.0;
            double editorWidth = EditorTextBox != null ? EditorTextBox.ActualWidth : 0.0;
            double fontSize = EditorTextBox != null ? EditorTextBox.FontSize : 16.0;

            if (Double.IsNaN(viewportHeight) || Double.IsInfinity(viewportHeight) || viewportHeight <= 0.0)
                viewportHeight = EditorScrollViewer != null ? EditorScrollViewer.ActualHeight : 600.0;
            if (Double.IsNaN(editorWidth) || Double.IsInfinity(editorWidth) || editorWidth <= 0.0)
                editorWidth = EditorContainer != null ? EditorContainer.ActualWidth : 760.0;
            if (Double.IsNaN(fontSize) || Double.IsInfinity(fontSize) || fontSize < 8.0)
                fontSize = 16.0;

            string selectedFont = FontFamilyComboBox != null && FontFamilyComboBox.SelectedItem != null
                ? FontFamilyComboBox.SelectedItem.ToString() : EmbeddedFontName;
            bool monospaced = selectedFont == EmbeddedFontName || selectedFont == "Consolas" || selectedFont == "Courier New";
            double characterWidth = fontSize * (monospaced ? 0.62 : 0.54);
            double lineHeight = fontSize * 1.45;

            charactersPerLine = (int)Math.Floor(Math.Max(1.0, editorWidth - 16.0) / Math.Max(1.0, characterWidth));
            linesPerPage = (int)Math.Floor(Math.Max(1.0, viewportHeight - 24.0) / Math.Max(1.0, lineHeight));
            if (charactersPerLine < 24) charactersPerLine = 24;
            if (linesPerPage < 6) linesPerPage = 6;
        }

        private int FindEditorPageIndex(int absolutePosition)
        {
            if (editorPageStarts == null || editorPageStarts.Count <= 1) return 0;
            if (absolutePosition < 0) absolutePosition = 0;
            int low = 0;
            int high = editorPageStarts.Count - 1;
            while (low <= high)
            {
                int middle = low + ((high - low) / 2);
                if (editorPageStarts[middle] <= absolutePosition) low = middle + 1;
                else high = middle - 1;
            }
            if (high < 0) return 0;
            if (high >= editorPageStarts.Count) return editorPageStarts.Count - 1;
            return high;
        }

        private int GetEditorPageEnd(int pageIndex)
        {
            if (editorPageStarts == null || editorPageStarts.Count == 0) return documentModel.Length;
            if (pageIndex < 0) pageIndex = 0;
            if (pageIndex >= editorPageStarts.Count) pageIndex = editorPageStarts.Count - 1;
            return pageIndex + 1 < editorPageStarts.Count ? editorPageStarts[pageIndex + 1] : documentModel.Length;
        }

        private void AdjustEditorPageIndexForEdit(int start, string removedText, string insertedText)
        {
            removedText = removedText ?? String.Empty;
            insertedText = insertedText ?? String.Empty;
            if (!editorPaginationEnabled) return;

            // Удаление знака конца предложения может объединить два предложения.
            // Старые границы страниц после этого способны оказаться посреди нового
            // предложения. Временно отключаем старый индекс до безопасной перестройки.
            bool removedSentenceTerminator = false;
            for (int i = 0; i < removedText.Length; i++)
            {
                char c = removedText[i];
                if (c == '.' || c == '!' || c == '?' || c == '…' ||
                    c == '。' || c == '！' || c == '？')
                {
                    removedSentenceTerminator = true;
                    break;
                }
            }
            if (removedSentenceTerminator)
            {
                editorPageIndexReady = false;
                editorPageStarts = new List<int> { 0 };
                currentEditorPageIndex = 0;
                UpdatePageDots();
                SchedulePageLayoutRebuild();
                return;
            }

            if (!editorPageIndexReady || editorPageStarts == null || editorPageStarts.Count <= 1)
            {
                SchedulePageLayoutRebuild();
                return;
            }

            if (start < 0) start = 0;
            int removedLength = removedText.Length;
            int insertedLength = insertedText.Length;
            int oldEnd = start + removedLength;
            int delta = insertedLength - removedLength;
            int oldPageCount = editorPageStarts.Count;
            int page = FindEditorPageIndex(start);

            for (int i = page + 1; i < editorPageStarts.Count;)
            {
                if (editorPageStarts[i] <= oldEnd)
                {
                    editorPageStarts.RemoveAt(i);
                    continue;
                }
                editorPageStarts[i] += delta;
                i++;
            }

            if (editorPageStarts.Count == 0) editorPageStarts.Add(0);
            currentEditorPageIndex = FindEditorPageIndex(logicalCaretPosition);
            if (editorPageStarts.Count != oldPageCount) UpdatePageDots();
            SchedulePageLayoutRebuild();
        }

        private void FocusAfterPageNavigation()
        {
            if (typewriterModeEnabled && typewriterReadingScrollActive)
            {
                if (EditorScrollViewer != null)
                {
                    EditorScrollViewer.IsTabStop = true;
                    EditorScrollViewer.Focus(FocusState.Programmatic);
                }
                return;
            }
            if (EditorTextBox != null) EditorTextBox.Focus(FocusState.Programmatic);
        }

        private void NavigateEditorToPage(int pageIndex, double relativePosition)
        {
            if (isLoadingEditorWindow || EditorTextBox == null) return;
            if (!editorPageIndexReady || editorPageStarts == null || editorPageStarts.Count == 0) return;
            if (pageIndex < 0) pageIndex = 0;
            if (pageIndex >= editorPageStarts.Count) pageIndex = editorPageStarts.Count - 1;

            int pageStart = editorPageStarts[pageIndex];
            int pageEnd = GetEditorPageEnd(pageIndex);
            int pageLength = Math.Max(0, pageEnd - pageStart);
            if (relativePosition < 0) relativePosition = 0;
            if (relativePosition > 1) relativePosition = 1;

            int target = pageStart + (int)(pageLength * relativePosition);
            // The end of a page is also the start of the next page. Keep the
            // caret inside the requested page so PageDown cannot skip a page.
            int lastPositionOnPage = pageIndex + 1 < editorPageStarts.Count
                ? Math.Max(pageStart, pageEnd - 1) : pageEnd;
            if (target > lastPositionOnPage) target = lastPositionOnPage;
            if (target < pageStart) target = pageStart;

            bool pageAlreadyLoaded = editorWindowStart == pageStart &&
                                     editorWindowLength == pageLength &&
                                     target >= editorWindowStart &&
                                     target <= editorWindowStart + editorWindowLength;

            if (pageAlreadyLoaded)
            {
                int previousPageIndex = currentEditorPageIndex;
                int previousCaretPosition = logicalCaretPosition;
                hasVirtualSelection = false;
                editorCaretDetached = false;
                logicalCaretPosition = target;
                logicalSelectionAnchor = target;
                currentEditorPageIndex = pageIndex;

                if (target != previousCaretPosition)
                {
                    int localTarget = target - editorWindowStart;
                    try
                    {
                        EditorTextBox.Document.Selection.SetRange(localTarget, localTarget);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // Reading mode still permits navigation; only text mutation is locked.
                        // If selection itself is rejected, leave the logical position unchanged.
                        logicalCaretPosition = previousCaretPosition;
                        logicalSelectionAnchor = previousCaretPosition;
                        return;
                    }
                    lastCaretPos = localTarget;
                    if (typewriterModeEnabled) ScheduleTypewriterScroll();
                    else ScheduleSlowScroll();
                }

                if (previousPageIndex != pageIndex)
                    AnimatePageTurn(pageIndex > previousPageIndex ? 1 : -1);
                FocusAfterPageNavigation();
                UpdatePageDots();
                return;
            }

            // Do not move logical state or the active dot until the page has been
            // loaded successfully. This keeps the old page coherent if RichEditBox
            // refuses a SetText during a read-only transition.
            int oldWindowStart = editorWindowStart;
            int oldWindowLength = editorWindowLength;
            int previousPageIndexBeforeLoad = currentEditorPageIndex;
            LoadEditorWindowAtStart(pageStart, target, target, relativePosition, true);

            if (editorWindowStart != pageStart || editorWindowLength != pageLength ||
                logicalCaretPosition != target)
            {
                // The load failed; retain the old active page and its indicator.
                editorWindowStart = oldWindowStart;
                editorWindowLength = oldWindowLength;
                UpdatePageDots();
                return;
            }

            hasVirtualSelection = false;
            editorCaretDetached = false;
            currentEditorPageIndex = pageIndex;
            if (previousPageIndexBeforeLoad != pageIndex)
                AnimatePageTurn(pageIndex > previousPageIndexBeforeLoad ? 1 : -1);
            FocusAfterPageNavigation();
            UpdatePageDots();
        }

        // A small compositor-only slide and fade. The text window and ScrollViewer
        // are already replaced before this starts, so the transition does not move
        // the caret, alter Focus/Typewriter state or create additional text copies.
        // Positive direction means the next page enters from the right; negative
        // direction means the previous page enters from the left.
        private async void AnimatePageTurn(int direction)
        {
            if (EditorContainer == null) return;

            try
            {
                if (pageTurnStoryboard != null)
                {
                    pageTurnStoryboard.Stop();
                    pageTurnStoryboard = null;
                }

                int generation = ++pageTurnGeneration;
                if (pageTurnTransform == null)
                {
                    pageTurnTransform = new TranslateTransform();
                    EditorContainer.RenderTransform = pageTurnTransform;
                }

                // LoadEditorWindowAtStart queues the exact top/bottom viewport
                // restoration first. Start the visual transition on the next UI
                // dispatch so it animates the already-positioned new page.
                await Window.Current.Dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate
                {
                    if (generation != pageTurnGeneration || EditorContainer == null || pageTurnTransform == null)
                        return;

                    try
                    {
                        if (pageTurnStoryboard != null)
                        {
                            pageTurnStoryboard.Stop();
                            pageTurnStoryboard = null;
                        }

                        // A short, clearly perceptible but lightweight transition.
                        // Only compositor properties are animated; document text is
                        // never duplicated or rewritten to create a page effect.
                        double subtleOffset = direction >= 0 ? 16.0 : -16.0;
                        pageTurnTransform.X = subtleOffset;
                        EditorContainer.Opacity = 0.90;

                        Storyboard storyboard = new Storyboard();
                        TimeSpan duration = TimeSpan.FromMilliseconds(185);

                        DoubleAnimation slide = new DoubleAnimation();
                        slide.From = subtleOffset;
                        slide.To = 0.0;
                        slide.Duration = duration;
                        slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                        Storyboard.SetTarget(slide, pageTurnTransform);
                        Storyboard.SetTargetProperty(slide, "X");
                        storyboard.Children.Add(slide);

                        DoubleAnimation fade = new DoubleAnimation();
                        fade.From = 0.90;
                        fade.To = 1.0;
                        fade.Duration = duration;
                        fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                        Storyboard.SetTarget(fade, EditorContainer);
                        Storyboard.SetTargetProperty(fade, "Opacity");
                        storyboard.Children.Add(fade);

                        storyboard.Completed += delegate
                        {
                            if (generation != pageTurnGeneration) return;
                            if (pageTurnTransform != null) pageTurnTransform.X = 0.0;
                            if (EditorContainer != null) EditorContainer.Opacity = 1.0;
                            pageTurnStoryboard = null;
                        };

                        pageTurnStoryboard = storyboard;
                        storyboard.Begin();
                    }
                    catch
                    {
                        if (pageTurnTransform != null) pageTurnTransform.X = 0.0;
                        if (EditorContainer != null) EditorContainer.Opacity = 1.0;
                        pageTurnStoryboard = null;
                    }
                });
            }
            catch
            {
                if (pageTurnTransform != null) pageTurnTransform.X = 0.0;
                if (EditorContainer != null) EditorContainer.Opacity = 1.0;
                pageTurnStoryboard = null;
            }
        }

        private void QueueEditorPageNavigation(int direction, int count)
        {
            QueueEditorPageNavigation(direction, count, false);
        }

        private void QueueEditorPageNavigation(int direction, int count, bool alignToPageEdge)
        {
            if (!editorPaginationEnabled || direction == 0 || count <= 0) return;
            if (pendingPageNavigationDelta == 0) pendingPageNavigationAlignToEdge = alignToPageEdge;
            else pendingPageNavigationAlignToEdge = pendingPageNavigationAlignToEdge && alignToPageEdge;
            pendingPageNavigationDelta += direction * count;
            if (pendingPageNavigationDelta > 10000) pendingPageNavigationDelta = 10000;
            if (pendingPageNavigationDelta < -10000) pendingPageNavigationDelta = -10000;
            if (!editorPageIndexReady)
                return; // Keep the request until the first background page index is ready.
            SchedulePendingPageNavigation();
        }

        private void SchedulePendingPageNavigation()
        {
            InitializePageLayoutTimer();
            if (pageNavigationTimer == null || pendingPageNavigationDelta == 0) return;
            pageNavigationTimer.Stop();
            pageNavigationTimer.Start();
        }

        private void PageNavigationTimer_Tick(object sender, object e)
        {
            if (pageNavigationTimer != null) pageNavigationTimer.Stop();
            if (!editorPaginationEnabled || !editorPageIndexReady || editorPageStarts == null)
                return;
            if (editorPageStarts.Count <= 1)
            {
                pendingPageNavigationDelta = 0;
                pendingPageNavigationAlignToEdge = false;
                return;
            }

            int delta = pendingPageNavigationDelta;
            bool alignToPageEdge = pendingPageNavigationAlignToEdge;
            pendingPageNavigationDelta = 0;
            pendingPageNavigationAlignToEdge = false;
            if (delta == 0) return;

            if (currentEditorPageIndex < 0) currentEditorPageIndex = 0;
            if (currentEditorPageIndex >= editorPageStarts.Count)
                currentEditorPageIndex = editorPageStarts.Count - 1;

            int targetPage = currentEditorPageIndex + delta;
            if (targetPage < 0) targetPage = 0;
            if (targetPage >= editorPageStarts.Count) targetPage = editorPageStarts.Count - 1;

            int pageStart = editorPageStarts[currentEditorPageIndex];
            int pageEnd = GetEditorPageEnd(currentEditorPageIndex);
            int pageLength = Math.Max(1, pageEnd - pageStart);
            int caretOffset = logicalCaretPosition - pageStart;
            if (caretOffset < 0) caretOffset = 0;
            if (caretOffset > pageLength) caretOffset = pageLength;
            double relative = alignToPageEdge ? (delta > 0 ? 0.0 : 1.0) : (double)caretOffset / pageLength;

            NavigateEditorToPage(targetPage, relative);
        }

        private void NavigateEditorPage(int direction)
        {
            // PageUp/PageDown are explicit page commands. PageDown opens the
            // beginning of the next page; PageUp opens the end of the previous page.
            QueueEditorPageNavigation(direction, 1, true);
        }

        private void UpdatePageDots()
        {
            if (PageIndicatorPanel == null || PageDotsPanel == null || PageCountText == null) return;
            int count = editorPageStarts == null ? 0 : editorPageStarts.Count;
            if (!editorPaginationEnabled || !editorPageIndexReady || count <= 1)
            {
                PageIndicatorPanel.Visibility = Visibility.Collapsed;
                PageDotsPanel.Children.Clear();
                return;
            }

            if (currentEditorPageIndex < 0) currentEditorPageIndex = 0;
            if (currentEditorPageIndex >= count) currentEditorPageIndex = count - 1;
            PageIndicatorPanel.Visibility = Visibility.Visible;
            PageCountText.Visibility = Visibility.Collapsed;
            PageDotsPanel.Children.Clear();

            int visible = Math.Min(MaximumVisiblePageDots, count);
            int first = currentEditorPageIndex - (visible / 2);
            if (first < 0) first = 0;
            if (first + visible > count) first = count - visible;
            for (int i = first; i < first + visible; i++)
            {
                bool active = i == currentEditorPageIndex;

                // Keep the visible point tiny and low-contrast, but preserve a
                // larger transparent hit target so it remains easy to tap.
                Border hitTarget = new Border();
                hitTarget.Width = 15;
                hitTarget.Height = 15;
                hitTarget.CornerRadius = new CornerRadius(8);
                hitTarget.Margin = new Thickness(1, 1, 1, 1);
                hitTarget.Background = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255));
                hitTarget.HorizontalAlignment = HorizontalAlignment.Center;
                hitTarget.Tag = i;

                Border point = new Border();
                point.Width = active ? 6 : 4;
                point.Height = active ? 6 : 4;
                point.CornerRadius = new CornerRadius(4);
                point.HorizontalAlignment = HorizontalAlignment.Center;
                point.VerticalAlignment = VerticalAlignment.Center;
                point.IsHitTestVisible = false;
                Color pageDotAccent = IsLightEditorTheme(currentTheme)
                    ? GetMarkdownAccentColor()
                    : currentAccentColor;
                point.Background = new SolidColorBrush(active
                    ? Color.FromArgb(125, pageDotAccent.R, pageDotAccent.G, pageDotAccent.B)
                    : Color.FromArgb(58, 205, 205, 205));
                hitTarget.Child = point;
                hitTarget.Tapped += PageDot_Tapped;
                PageDotsPanel.Children.Add(hitTarget);
            }
        }

        private void PageDot_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (isLoadingEditorWindow || EditorTextBox == null) return;
            Border dot = sender as Border;
            if (dot == null || !(dot.Tag is int)) return;
            int targetPage = (int)dot.Tag;
            double relative = editorWindowLength > 0
                ? (double)Math.Max(0, Math.Min(editorWindowLength, logicalCaretPosition - editorWindowStart)) / editorWindowLength
                : 0.0;
            NavigateEditorToPage(targetPage, relative);
            e.Handled = true;
        }

        private void EditorContainer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            // Wheel and vertical touchpad movement scroll within the current page.
            // Page navigation is intentionally limited to PageUp/PageDown, page dots
            // and (in screen/book modes only) a horizontal touch swipe.
            if (typewriterModeEnabled && !typewriterReadingScrollActive)
                EnterTypewriterReadingScroll();
        }

        private bool IsHorizontalSwipeEnabled()
        {
            return editorPaginationEnabled &&
                   (editorPaginationMode == EditorPaginationModeScreen ||
                    editorPaginationMode == EditorPaginationModeBook);
        }

        private void EditorContainer_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            swipePointerActive = false;
            swipePointerIsTouch = false;
            if (!IsHorizontalSwipeEnabled() || EditorContainer == null) return;
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Touch) return;

            PointerPoint point = e.GetCurrentPoint(EditorContainer);
            swipePointerId = e.Pointer.PointerId;
            swipeStartPoint = point.Position;
            swipePointerIsTouch = true;
            swipePointerActive = true;
        }

        private void EditorContainer_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!swipePointerActive || !swipePointerIsTouch || e.Pointer.PointerId != swipePointerId)
                return;

            Point endPoint = e.GetCurrentPoint(EditorContainer).Position;
            double deltaX = endPoint.X - swipeStartPoint.X;
            double deltaY = endPoint.Y - swipeStartPoint.Y;
            swipePointerActive = false;
            swipePointerIsTouch = false;

            // Ignore vertical gestures and short movement used to place the caret.
            if (Math.Abs(deltaX) < 90.0 || Math.Abs(deltaY) > 65.0) return;
            if (!IsHorizontalSwipeEnabled()) return;

            NavigateEditorPage(deltaX < 0.0 ? 1 : -1);
            e.Handled = true;
        }

        private void EditorContainer_PointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            if (swipePointerActive && e.Pointer.PointerId == swipePointerId)
            {
                swipePointerActive = false;
                swipePointerIsTouch = false;
            }
        }

        private void InitializeEditorClockTimer()
        {
            editorClockTimer = new DispatcherTimer();
            editorClockTimer.Interval = TimeSpan.FromSeconds(30);
            editorClockTimer.Tick += delegate { UpdateEditorClock(); };
            editorClockTimer.Start();
        }

        private void UpdateEditorClock()
        {
            if (EditorClockText == null) return;
            EditorClockText.Text = DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture);
            EditorClockText.Visibility = (ShowClockToggle != null && ShowClockToggle.IsOn)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateEditorStatsVisibility(bool idle)
        {
            if (WordCountText != null)
                WordCountText.Visibility = (ShowWordCountToggle == null || ShowWordCountToggle.IsOn)
                    ? Visibility.Visible : Visibility.Collapsed;
            if (FileGoalProgressBar != null)
                FileGoalProgressBar.Visibility = (ShowFileGoalProgressToggle == null || ShowFileGoalProgressToggle.IsOn)
                    ? Visibility.Visible : Visibility.Collapsed;
            UpdateEditorClock();
        }

        private void EditorDisplayToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!settingsLoaded) return;
            SaveAllSettings();
            UpdateEditorStatsVisibility(true);
        }

        private void ToggleBlackWhiteTheme()
        {
            currentTheme = currentTheme == "Light" || currentTheme == "SolarizedLight" ? "Black" : "Light";
            ApplyTheme(currentTheme); SaveAllSettings();
            if (ThemeComboBox != null) ThemeComboBox.SelectedIndex = currentTheme == "Black" ? 1 : 2;
        }

        private void ProjectNotesPanelButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleProjectNotesPanel();
        }

        private void ToggleProjectNotesPanel()
        {
            if (!IsCurrentFileInProjects()) return;
            projectNotesVisible = !projectNotesVisible;
            if (projectNotesVisible && DocumentOutlinePanel != null) DocumentOutlinePanel.Visibility = Visibility.Collapsed;
            ProjectNotesPanel.Visibility = projectNotesVisible ? Visibility.Visible : Visibility.Collapsed;
            if (projectNotesVisible) LoadProjectNotesAsync(); else { var saveNotes = SaveProjectNotesAsync(); }
        }

        private bool IsCurrentFileInProjects()
        {
            if (currentFile == null) return false;
            try
            {
                object savedRoot = ApplicationData.Current.LocalSettings.Values["Yumant_ProjectScanRoot"];
                if (savedRoot == null) return false;
                string root = savedRoot.ToString().TrimEnd('\\', '/');
                return currentFile.Path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) || currentFile.Path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private void UpdateProjectReadingModeButton()
        {
            bool isProjectFile = IsCurrentFileInProjects();
            if (!isProjectFile) isProjectReadingMode = false;
            if (EditorTextBox != null) EditorTextBox.IsReadOnly = isProjectFile && isProjectReadingMode;
            if (ProjectReadingModeButton != null)
            {
                ProjectReadingModeButton.Visibility = isProjectFile ? Visibility.Visible : Visibility.Collapsed;
                ProjectReadingModeButton.Icon = new SymbolIcon(isProjectReadingMode ? Symbol.Edit : Symbol.View);
                string readingModeName = YumantLocalization.T(isProjectReadingMode ? "Вернуться к редактированию" : "Режим чтения");
                ProjectReadingModeButton.Label = YumantLocalization.T(isProjectReadingMode ? "Редактировать" : "Чтение");
                ToolTipService.SetToolTip(ProjectReadingModeButton, readingModeName);
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(ProjectReadingModeButton, readingModeName);
            }
            if (ProjectNotesPanelButton != null)
                ProjectNotesPanelButton.Visibility = isProjectFile ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ProjectReadingModeButton_Click(object sender, RoutedEventArgs e)
        {
            if (!IsCurrentFileInProjects() || EditorTextBox == null) return;
            isProjectReadingMode = !isProjectReadingMode;
            UpdateProjectReadingModeButton();
            if (!isProjectReadingMode) EditorTextBox.Focus(FocusState.Programmatic);
            if (StatusText != null) StatusText.Text = YumantLocalization.T(isProjectReadingMode ? "Режим чтения" : "Режим редактирования");
        }

        private async Task<StorageFolder> GetProjectNotesStorageFolderAsync()
        {
            const string rootTokenKey = "Yumant_NotesRootToken";
            const string legacyTokenKey = "Yumant_ProjectNotesRootToken";
            StorageFolder root = null;
            try
            {
                string token = ReadStringSetting(rootTokenKey, String.Empty);
                if (!String.IsNullOrEmpty(token))
                    root = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token);
            }
            catch { root = null; }

            if (root == null)
            {
                try
                {
                    string legacyToken = ReadStringSetting(legacyTokenKey, String.Empty);
                    if (!String.IsNullOrEmpty(legacyToken))
                    {
                        StorageFolder legacyFolder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(legacyToken);
                        root = await legacyFolder.GetParentAsync();
                        if (root != null)
                        {
                            StorageApplicationPermissions.FutureAccessList.AddOrReplace("Yumant_NotesRoot", root);
                            SaveSetting(rootTokenKey, "Yumant_NotesRoot");
                        }
                    }
                }
                catch { root = null; }
            }

            if (root == null) return null;
            return await root.CreateFolderAsync("Заметки из проектов", CreationCollisionOption.OpenIfExists);
        }

        private string GetProjectNotesFileName(string sourcePath)
        {
            var buffer = Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary(sourcePath, Windows.Security.Cryptography.BinaryStringEncoding.Utf8);
            var provider = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm(Windows.Security.Cryptography.Core.HashAlgorithmNames.Sha256);
            string hash = Windows.Security.Cryptography.CryptographicBuffer.EncodeToHexString(provider.HashData(buffer));
            string baseName = System.IO.Path.GetFileNameWithoutExtension(currentFile == null ? "Заметка" : currentFile.Name);
            baseName = Regex.Replace(baseName, @"[^\p{L}\p{N}_ -]", "_").Trim();
            if (baseName.Length > 36) baseName = baseName.Substring(0, 36);
            if (String.IsNullOrWhiteSpace(baseName)) baseName = "Проект";
            return baseName + "__" + hash.Substring(0, 12) + ".md";
        }

        private async void LoadProjectNotesAsync()
        {
            if (currentFile == null || ProjectNotesTextBox == null) return;
            projectNotesLoading = true;
            projectNotesAvailable = false;
            try
            {
                projectNotesStorageFolder = await GetProjectNotesStorageFolderAsync();
                if (projectNotesStorageFolder == null)
                {
                    projectNotesCachePath = null;
                    ProjectNotesTextBox.Text = YumantLocalization.T("Сначала выберите основную папку в разделе «Заметки». Проектные заметки будут храниться в подпапке «Заметки из проектов».");
                    ProjectNotesTextBox.IsReadOnly = true;
                    return;
                }

                ProjectNotesTextBox.IsReadOnly = false;
                projectNotesCachePath = GetProjectNotesFileName(currentFile.Path);
                StorageFile noteFile = null;
                try
                {
                    noteFile = await projectNotesStorageFolder.GetFileAsync(projectNotesCachePath);
                }
                catch { }

                if (noteFile == null)
                {
                    noteFile = await projectNotesStorageFolder.CreateFileAsync(
                        projectNotesCachePath, CreationCollisionOption.OpenIfExists);
                }

                string text = String.Empty;
                try { text = await FileIO.ReadTextAsync(noteFile); }
                catch { }

                if (String.IsNullOrEmpty(text))
                {
                    try
                    {
                        var sourceBuffer = Windows.Security.Cryptography.CryptographicBuffer.ConvertStringToBinary(currentFile.Path, Windows.Security.Cryptography.BinaryStringEncoding.Utf8);
                        var provider = Windows.Security.Cryptography.Core.HashAlgorithmProvider.OpenAlgorithm(Windows.Security.Cryptography.Core.HashAlgorithmNames.Sha256);
                        string oldHash = Windows.Security.Cryptography.CryptographicBuffer.EncodeToHexString(provider.HashData(sourceBuffer));
                        StorageFile oldFile = await ApplicationData.Current.LocalFolder.GetFileAsync("ProjectNote_" + oldHash + ".txt");
                        string oldText = await FileIO.ReadTextAsync(oldFile);
                        if (!String.IsNullOrEmpty(oldText))
                        {
                            text = oldText;
                            await FileIO.WriteTextAsync(noteFile, text);
                        }
                    }
                    catch { }
                }

                ProjectNotesTextBox.Text = text;
                StorageFile linkFile = await projectNotesStorageFolder.CreateFileAsync(projectNotesCachePath + ".link", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(linkFile, currentFile.Path);
                projectNotesAvailable = true;
            }
            catch (Exception ex)
            {
                ProjectNotesTextBox.Text = YumantLocalization.T("Не удалось открыть заметку проекта: ") + ex.Message;
                ProjectNotesTextBox.IsReadOnly = true;
                projectNotesAvailable = false;
            }
            finally
            {
                projectNotesLoading = false;
                projectNotesDirty = false;
            }
        }

        private async void ProjectNotesSaveTimer_Tick(object sender, object e)
        {
            if (projectNotesSaveTimer != null) projectNotesSaveTimer.Stop();
            await SaveProjectNotesAsync();
        }

        private async Task SaveProjectNotesAsync()
        {
            if (!projectNotesDirty || !projectNotesAvailable || projectNotesSaving ||
                String.IsNullOrEmpty(projectNotesCachePath) || projectNotesStorageFolder == null || ProjectNotesTextBox == null) return;
            projectNotesSaving = true;
            try
            {
                StorageFile file = await projectNotesStorageFolder.CreateFileAsync(projectNotesCachePath, CreationCollisionOption.OpenIfExists);
                await FileIO.WriteTextAsync(file, ProjectNotesTextBox.Text ?? String.Empty);
                if (currentFile != null)
                {
                    StorageFile link = await projectNotesStorageFolder.CreateFileAsync(projectNotesCachePath + ".link", CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteTextAsync(link, currentFile.Path);
                }
                projectNotesDirty = false;
            }
            catch { }
            finally
            {
                projectNotesSaving = false;
                if (projectNotesDirty && projectNotesSaveTimer != null) projectNotesSaveTimer.Start();
            }
        }

        private void ProjectNotesTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (projectNotesLoading || !projectNotesAvailable) return;
            projectNotesDirty = true;
            if (projectNotesSaveTimer != null) { projectNotesSaveTimer.Stop(); projectNotesSaveTimer.Start(); }
        }

        private void SetActivityStatus(string message)
        {
            if (ActivityStatusPanel == null || ActivityStatusText == null) return;
            if (String.IsNullOrEmpty(message)) { ActivityStatusText.Text = ""; ActivityStatusPanel.Visibility = Visibility.Collapsed; }
            else { ActivityStatusText.Text = YumantLocalization.T(message); ActivityStatusPanel.Visibility = Visibility.Visible; }
        }

        private void ScheduleAutoSave()
        {
            if (isRestoringDocument || isApplyingMarkdown || isApplyingSmartPunctuation) return;
            hasUnsavedChanges = true;
            int previousVersion = editVersion;
            if (wordCountBaselinePending && wordCountBaselineVersion <= previousVersion &&
                wordCountDeltaRecordedVersion != previousVersion)
                wordCountBaselineInvalid = true;
            editVersion++;

            // RecordEditorEdit predicts this version after an incremental count
            // delta. If another edit path changed text directly, refresh once in
            // the background instead of rescanning on every keystroke.
            if (cachedWordCountVersion == editVersion)
            {
                if (wordCountTimer != null) wordCountTimer.Stop();
            }
            else if (wordCountTimer != null)
            {
                wordCountTimer.Interval = TimeSpan.FromMilliseconds(250);
                wordCountTimer.Stop();
                wordCountTimer.Start();
            }

            if (autoSaveTimer == null) return;
            autoSaveTimer.Stop(); autoSaveTimer.Start();
        }

        private void AutoSaveTimer_Tick(object sender, object e) { autoSaveTimer.Stop(); AutoSaveAsync(); }

        private VirtualTextDocument.VirtualTextDocumentSnapshot CreateEditorTextSnapshot(int expectedVersion)
        {
            VirtualTextDocument.VirtualTextDocumentSnapshot snapshot = documentModel.CreateSnapshot();
            return expectedVersion == editVersion ? snapshot : null;
        }

        private string NormalizeEditorLineEndings(string text)
        {
            if (String.IsNullOrEmpty(text)) return String.Empty;
            StringBuilder normalized = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r')
                {
                    normalized.Append('\r');
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                }
                else if (c == '\n')
                {
                    normalized.Append('\r');
                }
                else
                {
                    normalized.Append(c);
                }
            }
            return normalized.ToString();
        }

        private void SaveCurrentCaretPosition()
        {
            if (currentFile == null || String.IsNullOrEmpty(currentFile.Path)) return;
            try
            {
                string key = GetCaretSettingKey(currentFile.Path);
                ApplicationData.Current.LocalSettings.Values[key] = Math.Max(0, Math.Min(documentModel.Length, logicalCaretPosition));
            }
            catch { }
        }

        private string GetCaretSettingKey(string path)
        {
            unchecked
            {
                uint hash = 2166136261;
                for (int i = 0; i < path.Length; i++) hash = (hash ^ path[i]) * 16777619;
                return "Yumant_Caret_" + hash.ToString("X8", CultureInfo.InvariantCulture);
            }
        }

        private int GetSavedCaretPosition(StorageFile file, int defaultPosition)
        {
            if (file == null || String.IsNullOrEmpty(file.Path)) return defaultPosition;
            try
            {
                object value = ApplicationData.Current.LocalSettings.Values[GetCaretSettingKey(file.Path)];
                if (value != null) return Math.Max(0, Convert.ToInt32(value));
            }
            catch { }
            return defaultPosition;
        }

        private async void AutoSaveAsync()
        {
            if (!hasUnsavedChanges || isRestoringDocument) return;
            if (isAutoSaveRunning) { autoSavePending = true; return; }
            isAutoSaveRunning = true;
            bool semaphoreTaken = false;
            try
            {
                await saveSemaphore.WaitAsync();
                semaphoreTaken = true;
                if (!hasUnsavedChanges || isRestoringDocument) return;

                int version = editVersion;
                VirtualTextDocument.VirtualTextDocumentSnapshot snapshot = CreateEditorTextSnapshot(version);
                if (snapshot == null)
                {
                    autoSavePending = true;
                    return;
                }
                int wordCount = await Task.Run(() => snapshot.CountWords());

                if (currentFile != null)
                {
                    await snapshot.WriteToFileAsync(currentFile);
                    await RecordStatisticsAfterSaveAsync(currentFile, wordCount);
                }
                else
                {
                    StorageFile draft = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                        AutoSaveDraftName, CreationCollisionOption.OpenIfExists);
                    await snapshot.WriteToFileAsync(draft);
                    isUsingDraft = true;
                }
                if (version == editVersion)
                {
                    hasUnsavedChanges = false;
                    autoSavePending = false;
                    if (currentFile != null) StatusText.Text = YumantLocalization.T("Автосохранено: ") + currentFile.Name;
                    else StatusText.Text = YumantLocalization.T("Черновик автоматически сохранён");
                    SaveCurrentCaretPosition();
                }
                else
                {
                    hasUnsavedChanges = true;
                    autoSavePending = true;
                }
            }
            catch
            {
                hasUnsavedChanges = true;
            }
            finally
            {
                if (semaphoreTaken) saveSemaphore.Release();
                isAutoSaveRunning = false;
                if ((hasUnsavedChanges || autoSavePending) && autoSaveTimer != null)
                {
                    autoSavePending = false;
                    autoSaveTimer.Stop();
                    autoSaveTimer.Start();
                }
            }
        }

        private async Task FlushAutoSaveAsync()
        {
            if (autoSaveTimer != null) autoSaveTimer.Stop();
            if (!hasUnsavedChanges) return;
            await saveSemaphore.WaitAsync();
            try
            {
                // Если текст меняется во время порционного снимка или записи,
                // повторяем снимок до сохранения актуальной версии.
                while (hasUnsavedChanges)
                {
                    int version = editVersion;
                    VirtualTextDocument.VirtualTextDocumentSnapshot snapshot = CreateEditorTextSnapshot(version);
                    if (snapshot == null) continue;
                    int wordCount = await Task.Run(() => snapshot.CountWords());
                    if (currentFile != null)
                    {
                        await snapshot.WriteToFileAsync(currentFile);
                        await RecordStatisticsAfterSaveAsync(currentFile, wordCount);
                    }
                    else
                    {
                        StorageFile draft = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                            AutoSaveDraftName, CreationCollisionOption.OpenIfExists);
                        await snapshot.WriteToFileAsync(draft);
                        isUsingDraft = true;
                    }
                    if (version == editVersion) hasUnsavedChanges = false;
                }
            }
            catch { }
            finally
            {
                saveSemaphore.Release();
                if (hasUnsavedChanges && autoSaveTimer != null)
                {
                    autoSaveTimer.Stop();
                    autoSaveTimer.Start();
                }
            }
        }

        private async Task DeleteAutoSaveDraftAsync()
        {
            try { StorageFile draft = await ApplicationData.Current.LocalFolder.GetFileAsync(AutoSaveDraftName); await draft.DeleteAsync(); }
            catch { }
            isUsingDraft = false;
        }

        private async Task RestoreAutoSaveDraftAsync()
        {
            StorageFile draft = null;
            try { draft = await ApplicationData.Current.LocalFolder.GetFileAsync(AutoSaveDraftName); }
            catch { return; }
            if (draft == null) return;
            string text;
            try
            {
                string fileText = await FileIO.ReadTextAsync(draft);
                text = await Task.Run(() => NormalizeEditorLineEndings(fileText));
            }
            catch { return; }
            if (String.IsNullOrEmpty(text)) { await DeleteAutoSaveDraftAsync(); return; }
            if (currentFile != null)
            {
                MessageDialog dialog = new MessageDialog(YumantLocalization.T("Обнаружен несохранённый черновик.\n\nПоследний открытый документ: ") + currentFile.Name + "\n\n" + YumantLocalization.T("Восстановить черновик вместо него?"));
                dialog.Commands.Add(new UICommand(YumantLocalization.T("Восстановить черновик"))); dialog.Commands.Add(new UICommand(YumantLocalization.T("Оставить последний документ")));
                dialog.DefaultCommandIndex = 0; dialog.CancelCommandIndex = 1;
                IUICommand result = await dialog.ShowAsync();
                if (result == null || result.Label != YumantLocalization.T("Восстановить черновик")) { await DeleteAutoSaveDraftAsync(); return; }
            }
            currentFile = null;
            LoadDocumentText(text);
            isUsingDraft = true; hasUnsavedChanges = false; UpdateWordCount();
            StatusText.Text = YumantLocalization.T("Восстановлен несохранённый черновик");
        }

        private async void CoreWindow_KeyDown(CoreWindow sender, KeyEventArgs args)
        {
            bool controlPressed = (sender.GetKeyState(VirtualKey.Control) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
            if (!controlPressed) return;
            bool shiftPressed = (sender.GetKeyState(VirtualKey.Shift) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
            bool altPressed = (sender.GetKeyState(VirtualKey.Menu) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

            if (!shiftPressed && !altPressed && args.VirtualKey == VirtualKey.Right && IsCurrentFileInProjects())
            { args.Handled = true; ToggleProjectNotesPanel(); return; }

            if (!shiftPressed && !altPressed && args.VirtualKey == VirtualKey.S) { args.Handled = true; await SaveCurrentDocumentAsync(); return; }
            if (isProjectReadingMode && !shiftPressed && !altPressed &&
                (args.VirtualKey == VirtualKey.K || args.VirtualKey == VirtualKey.I || args.VirtualKey == VirtualKey.B ||
                 ((int)args.VirtualKey >= (int)VirtualKey.Number1 && (int)args.VirtualKey <= (int)VirtualKey.Number6)))
            { args.Handled = true; return; }

            if (!shiftPressed && !altPressed && args.VirtualKey == VirtualKey.K) { args.Handled = true; CreateWikiLinkFromSelection(); return; }
            if (!shiftPressed && !altPressed && (args.VirtualKey == VirtualKey.L || args.VirtualKey == VirtualKey.D)) { args.Handled = true; ToggleBlackWhiteTheme(); return; }
            if (!shiftPressed && !altPressed && args.VirtualKey == VirtualKey.T)
            {
                args.Handled = true;
                if (TypewriterModeToggle != null) TypewriterModeToggle.IsOn = !TypewriterModeToggle.IsOn;
                return;
            }

            if (!shiftPressed && !altPressed && args.VirtualKey == VirtualKey.I) { args.Handled = true; ToggleMarkdownWrapper("*"); return; }
            if (!shiftPressed && !altPressed && args.VirtualKey == VirtualKey.B) { args.Handled = true; ToggleMarkdownWrapper("**"); return; }
            if (!shiftPressed && !altPressed)
            {
                int headingLevel = args.VirtualKey == VirtualKey.Number1 ? 1 : args.VirtualKey == VirtualKey.Number2 ? 2 : args.VirtualKey == VirtualKey.Number3 ? 3 : args.VirtualKey == VirtualKey.Number4 ? 4 : args.VirtualKey == VirtualKey.Number5 ? 5 : args.VirtualKey == VirtualKey.Number6 ? 6 : 0;
                if (headingLevel > 0) { args.Handled = true; SetMarkdownHeading(headingLevel); return; }
            }

            if (shiftPressed && altPressed)
            {
                if (args.VirtualKey == VirtualKey.F) { args.Handled = true; SentenceFocusButton_Click(null, null); return; }
                if (args.VirtualKey == VirtualKey.C && ShowClockToggle != null) { args.Handled = true; ShowClockToggle.IsOn = !ShowClockToggle.IsOn; return; }
                if (args.VirtualKey == VirtualKey.P && ShowFileGoalProgressToggle != null) { args.Handled = true; ShowFileGoalProgressToggle.IsOn = !ShowFileGoalProgressToggle.IsOn; return; }
                if (args.VirtualKey == VirtualKey.W && ShowWordCountToggle != null) { args.Handled = true; ShowWordCountToggle.IsOn = !ShowWordCountToggle.IsOn; return; }
            }
        }

        private void CreateWikiLinkFromSelection()
        {
            ITextRange selection = EditorTextBox.Document.Selection;
            int start = selection.StartPosition; int end = selection.EndPosition;
            if (start == end) return;
            if (start > end) { int t = start; start = end; end = t; }
            string selectedText; EditorTextBox.Document.GetRange(start, end).GetText(TextGetOptions.None, out selectedText);
            if (String.IsNullOrEmpty(selectedText)) return;
            string replacement = "[[" + selectedText + "]]";
            EditorTextBox.Document.GetRange(start, end).SetText(TextSetOptions.None, replacement);
            int caret = start + replacement.Length; EditorTextBox.Document.Selection.SetRange(caret, caret);
            markdownTimer.Stop(); markdownTimer.Start();
        }

        private void InitializeFonts()
        {
            FontFamilyComboBox.Items.Clear();
            foreach (string fontName in availableFonts) FontFamilyComboBox.Items.Add(fontName);
            FontFamilyComboBox.SelectedItem = EmbeddedFontName;
        }

        private void InitializeTimers()
        {
            // Surface RT 1: Tegra 3, 2 ГБ RAM. Каждый проход GetText/GetRange
            // через мост RichEditBox стоит 20–50 мс. Таймеры увеличены, чтобы
            // hot path набора текста не пересекался с фоновыми операциями.
            sentenceFocusTimer = new DispatcherTimer();
            sentenceFocusTimer.Interval = TimeSpan.FromMilliseconds(250);
            sentenceFocusTimer.Tick += SentenceFocusTimer_Tick;

            // 2500 мс — переформат только при явной паузе.
            markdownTimer = new DispatcherTimer();
            markdownTimer.Interval = TimeSpan.FromMilliseconds(2500);
            markdownTimer.Tick += MarkdownTimer_Tick;

            // 5 сек — автосохранение на SD-карту медленное, не хотим фризов
            // во время активного набора.
            autoSaveTimer = new DispatcherTimer();
            autoSaveTimer.Interval = TimeSpan.FromSeconds(5);
            autoSaveTimer.Tick += AutoSaveTimer_Tick;

            // 3 сек — задержка перед порционным подсчётом слов.
            wordCountTimer = new DispatcherTimer();
            wordCountTimer.Interval = TimeSpan.FromMilliseconds(3000);
            wordCountTimer.Tick += WordCountTimer_Tick;

            InitializePageLayoutTimer();

        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            // Loaded may fire again after returning from HomePage. Reattach the
            // Windows Share contract even when the editor itself is already initialized.
            if (!isShareHandlerAttached)
            {
                try
                {
                    DataTransferManager.GetForCurrentView().DataRequested += MainPage_DataRequested;
                    isShareHandlerAttached = true;
                }
                catch { }
            }

            if (pageInitialized) return;
            EditorCommandBar.IsOpen = false;
            pageInitialized = true;

            RegisterSettingsCharm();
            RestoreSettings();
            settingsLoaded = true;

            UpdateSpacers();
            AttachEditorScrollViewerForVirtualization();

            SetActivityStatus("Открытие выбранного документа...");
            bool hasRequestedFile = !String.IsNullOrEmpty(requestedFileToken);
            bool openedRequestedFile = await OpenRequestedFileAsync();
            if (!hasRequestedFile && !openedRequestedFile) await RestoreAutoSaveDraftAsync();
            SaveAllSettings();

            if (currentFile == null && !hasRequestedFile) StatusText.Text = YumantLocalization.T("Готово");

            ScheduleTypewriterScroll();
        }

        private async void MainPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (projectNotesSaveTimer != null) projectNotesSaveTimer.Stop();
            if (outlineUpdateTimer != null) outlineUpdateTimer.Stop();
            SaveCurrentCaretPosition();
            if (editorScrollViewerForVirtualization != null)
            {
                editorScrollViewerForVirtualization.ViewChanged -= EditorScrollViewer_ViewChanged;
                editorScrollViewerForVirtualization = null;
            }
            await SaveProjectNotesAsync();
            if (editorClockTimer != null) editorClockTimer.Stop();
            if (isSettingsCharmRegistered) { SettingsPane.GetForCurrentView().CommandsRequested -= Settings_CommandsRequested; isSettingsCharmRegistered = false; }
            if (isShareHandlerAttached)
            {
                try { DataTransferManager.GetForCurrentView().DataRequested -= MainPage_DataRequested; }
                catch { }
                isShareHandlerAttached = false;
            }
            if (SettingsPanel != null) SettingsPanel.Visibility = Visibility.Collapsed;
            Window.Current.CoreWindow.KeyDown -= CoreWindow_KeyDown;
            if (EditorTextBox != null) EditorTextBox.PointerPressed -= EditorTextBox_PointerPressed;
            if (sentenceFocusTimer != null) sentenceFocusTimer.Stop();
            if (markdownTimer != null) markdownTimer.Stop();
            if (autoSaveTimer != null) autoSaveTimer.Stop();
            if (wordCountTimer != null) wordCountTimer.Stop();
            if (pageLayoutTimer != null) pageLayoutTimer.Stop();
            if (pageNavigationTimer != null) pageNavigationTimer.Stop();
            pageTurnGeneration++;
            if (pageTurnStoryboard != null) { pageTurnStoryboard.Stop(); pageTurnStoryboard = null; }
            if (pageTurnTransform != null) pageTurnTransform.X = 0.0;
            if (EditorContainer != null) EditorContainer.Opacity = 1.0;
            StopIncrementalMarkdownFormatting();
            if (scrollDebounceTimer != null) scrollDebounceTimer.Stop();
            await FlushAutoSaveAsync();
        }

        private void RegisterSettingsCharm()
        {
            if (isSettingsCharmRegistered) return;
            SettingsPane.GetForCurrentView().CommandsRequested += Settings_CommandsRequested;
            isSettingsCharmRegistered = true;
        }

        // Категории настроек реализованы на базовых Grid/Button/ScrollViewer,
        // совместимых с Windows 8.1 Store Apps.
        private void EditorSettingsCategoryButton_Click(object sender, RoutedEventArgs e)
        {
            Button selected = sender as Button;
            int index;
            if (selected == null || !Int32.TryParse(Convert.ToString(selected.Tag), out index)) return;
            SetEditorSettingsCategory(index);
        }

        private void SetEditorSettingsCategory(int index)
        {
            EditorSettingsGeneralPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            EditorSettingsEditorPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            EditorSettingsResetPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;

            Brush accent = new SolidColorBrush(currentAccentColor);
            Brush normal = new SolidColorBrush(Color.FromArgb(255, 189, 189, 189));
            Brush transparent = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            foreach (UIElement element in EditorSettingsCategoryBar.Children)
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

        private void ShowSettingsPanel()
        {
            if (EditorCommandBar != null) EditorCommandBar.IsOpen = false;
            EditorTextBox.IsEnabled = false;
            SetEditorSettingsCategory(0);
            SettingsPanel.Visibility = Visibility.Visible;
        }

        private void HideSettingsPanel()
        {
            SettingsPanel.Visibility = Visibility.Collapsed;
            EditorTextBox.IsEnabled = true;
            EditorTextBox.Focus(FocusState.Programmatic);
            ScheduleTypewriterScroll();
        }

        private void Settings_CommandsRequested(SettingsPane sender, SettingsPaneCommandsRequestedEventArgs args)
        {
            SettingsCommand settingsCommand = new SettingsCommand("YumantSettings", YumantLocalization.T("Параметры"), delegate { ShowSettingsPanel(); });
            args.Request.ApplicationCommands.Add(settingsCommand);
            SettingsCommand helpCommand = new SettingsCommand("Help", YumantLocalization.T("Справка"), delegate { ShowTextFlyout(AppInfo.HelpTitle, AppInfo.HelpText); });
            args.Request.ApplicationCommands.Add(helpCommand);
            SettingsCommand aboutCommand = new SettingsCommand("About", YumantLocalization.T("О программе"), delegate { ShowTextFlyout(AppInfo.AboutTitle, AppInfo.AboutText); });
            args.Request.ApplicationCommands.Add(aboutCommand);
        }

        private void ShowTextFlyout(string title, string text)
        {
            SettingsFlyout flyout = new SettingsFlyout();
            flyout.Title = YumantLocalization.T(title);
            bool lightFlyout = IsLightEditorTheme(currentTheme);
            Color flyoutForeground = lightFlyout ? GetEditorForegroundColor() : Color.FromArgb(255, 236, 236, 236);
            flyout.Background = new SolidColorBrush(lightFlyout ? GetEditorSurfaceColor() : Color.FromArgb(255, 29, 29, 29));
            ScrollViewer scrollViewer = new ScrollViewer(); scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            TextBlock textBlock = new TextBlock(); textBlock.Text = YumantLocalization.T(text); textBlock.TextWrapping = TextWrapping.Wrap;
            textBlock.Foreground = new SolidColorBrush(flyoutForeground);
            textBlock.FontFamily = new FontFamily("Segoe UI"); textBlock.FontSize = 14; textBlock.Margin = new Thickness(20);
            if (String.Equals(title, AppInfo.AboutTitle, StringComparison.Ordinal))
            {
                StackPanel aboutPanel = new StackPanel(); aboutPanel.Children.Add(textBlock);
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
                aboutPanel.Children.Add(github); scrollViewer.Content = aboutPanel;
            }
            else scrollViewer.Content = textBlock;
            flyout.Content = scrollViewer; flyout.Show();
        }

        private void BackEdgeHotspot_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            if (BackEdgeButton != null) BackEdgeButton.Visibility = Visibility.Visible;
        }

        private void BackEdgeHotspot_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (BackEdgeButton != null) BackEdgeButton.Visibility = Visibility.Collapsed;
        }

        private void BackEdgeButton_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            if (BackEdgeButton != null) BackEdgeButton.Visibility = Visibility.Visible;
        }

        private void BackEdgeButton_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (BackEdgeButton != null) BackEdgeButton.Visibility = Visibility.Collapsed;
        }

        private async void BackEdgeButton_Click(object sender, RoutedEventArgs e)
        {
            await SaveProjectNotesAsync();
            await FlushAutoSaveAsync();
            Frame frame = Window.Current.Content as Frame;
            if (frame != null) frame.Navigate(typeof(HomePage));
        }

        private void HideCommandBarButton_Click(object sender, RoutedEventArgs e) { if (EditorCommandBar != null) EditorCommandBar.IsOpen = false; }
        private void CloseSettingsButton_Click(object sender, RoutedEventArgs e) { HideSettingsPanel(); }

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
                // Preserve pending writing before closing the app for reset.
                await FlushAutoSaveAsync();
                await SaveProjectNotesAsync();
                try { ApplicationData.Current.LocalSettings.Values.Clear(); }
                catch { }
                try { StorageApplicationPermissions.FutureAccessList.Clear(); }
                catch { }
                await YumantCache.ResetProgramDataAsync();
                Windows.UI.Xaml.Application.Current.Exit();
            }
            catch (Exception ex)
            {
                resetError = YumantLocalization.T("Не удалось полностью сбросить программу: ") + ex.Message;
            }

            // C# 5 does not allow await inside catch blocks.
            if (!String.IsNullOrEmpty(resetError))
            {
                MessageDialog error = new MessageDialog(resetError);
                await error.ShowAsync();
            }
        }

        private void SaveSetting(string key, object value) { try { ApplicationData.Current.LocalSettings.Values[key] = value; } catch { } }
        private object ReadSetting(string key) { try { return ApplicationData.Current.LocalSettings.Values[key]; } catch { return null; } }
        private string ReadStringSetting(string key, string defaultValue) { object value = ReadSetting(key); return value == null ? defaultValue : value.ToString(); }
        private double ReadDoubleSetting(string key, double defaultValue) { object value = ReadSetting(key); if (value == null) return defaultValue; try { return Convert.ToDouble(value); } catch { return defaultValue; } }
        private bool ReadBooleanSetting(string key, bool defaultValue) { object value = ReadSetting(key); if (value == null) return defaultValue; try { return Convert.ToBoolean(value); } catch { return defaultValue; } }

        private void UpdateEditorPageSettingsControls()
        {
            if (EditorPageSizeValueText != null)
            {
                if (editorPaginationMode == EditorPaginationModeScreen)
                {
                    int lines;
                    int columns;
                    GetScreenPageMetrics(out lines, out columns);
                    EditorPageSizeValueText.Text = lines.ToString() + YumantLocalization.T(" строк");
                }
                else if (editorPaginationMode == EditorPaginationModeBook)
                    EditorPageSizeValueText.Text = BookPageWords.ToString() + YumantLocalization.T(" слов");
                else if (editorPaginationMode == EditorPaginationModeNone)
                    EditorPageSizeValueText.Text = "—";
                else
                    EditorPageSizeValueText.Text = wordsPerEditorPage.ToString() + YumantLocalization.T(" слов");
            }
            if (EditorPageSizeSlider != null)
                EditorPageSizeSlider.IsEnabled = editorPaginationMode == EditorPaginationModeWords;
        }

        private void EditorPaginationModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!settingsLoaded || EditorPaginationModeComboBox == null) return;
            int selectedMode = EditorPaginationModeComboBox.SelectedIndex;
            if (selectedMode < EditorPaginationModeWords || selectedMode > EditorPaginationModeNone)
                selectedMode = EditorPaginationModeWords;

            if (selectedMode == editorPaginationMode)
            {
                UpdateEditorPageSettingsControls();
                return;
            }

            editorPaginationMode = selectedMode;
            editorPaginationEnabled = editorPaginationMode != EditorPaginationModeNone;
            pendingPageNavigationDelta = 0;
            pendingPageNavigationAlignToEdge = false;
            swipePointerActive = false;
            if (pageNavigationTimer != null) pageNavigationTimer.Stop();
            if (pageLayoutTimer != null) pageLayoutTimer.Stop();

            pageIndexGeneration++;
            pageIndexBuildRunning = false;
            pageIndexRebuildPending = false;
            editorPageIndexReady = false;
            editorPageStarts = new List<int> { 0 };
            currentEditorPageIndex = 0;
            UpdatePageDots();

            if (editorPaginationEnabled)
            {
                // Until the new mode's background index is ready, use a small
                // bootstrap window. The completed index replaces it with one page.
                StartInitialPageLayoutBuild();
            }
            else
            {
                // No-pages mode is genuinely continuous: one RichEditBox document,
                // no page index, no 16K rolling window and no automatic rebasing.
                LoadEditorWindowAtStart(0, logicalCaretPosition, logicalSelectionAnchor, 0, true);
            }

            UpdateEditorPageSettingsControls();
            SaveAllSettings();
        }

        private void EditorPageSizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            int newSize = (int)Math.Round(e.NewValue / (double)EditorPageWordsStep) * EditorPageWordsStep;
            if (newSize < MinimumEditorPageWords) newSize = MinimumEditorPageWords;
            if (newSize > MaximumEditorPageWords) newSize = MaximumEditorPageWords;
            wordsPerEditorPage = newSize;
            if (EditorPageSizeSlider != null && Math.Abs(EditorPageSizeSlider.Value - wordsPerEditorPage) > 0.1)
                EditorPageSizeSlider.Value = wordsPerEditorPage;
            if (EditorPageSizeValueText != null)
                EditorPageSizeValueText.Text = wordsPerEditorPage.ToString() + YumantLocalization.T(" слов");
            if (!settingsLoaded) return;
            SaveAllSettings();
            if (editorPaginationEnabled) SchedulePageLayoutRebuild();
        }

        private void SaveAllSettings()
        {
            if (!settingsLoaded) return;
            if (FontFamilyComboBox.SelectedItem != null) SaveSetting("SelectedFont", FontFamilyComboBox.SelectedItem.ToString());
            SaveSetting("FontSize", FontSizeSlider.Value);
            SaveSetting("EditorWidth", EditorWidthSlider.Value);
            SaveSetting("Theme", currentTheme);
            SaveSetting("AccentColor", currentAccentHex);
            SaveSetting("SentenceFocusEnabled", sentenceFocusEnabled);
            SaveSetting("MarkdownFormattingEnabled", markdownFormattingEnabled);
            if (ShowWordCountToggle != null) SaveSetting("ShowWordCount", ShowWordCountToggle.IsOn);
            if (ShowFileGoalProgressToggle != null) SaveSetting("ShowFileGoalProgress", ShowFileGoalProgressToggle.IsOn);
            if (ShowClockToggle != null) SaveSetting("ShowClock", ShowClockToggle.IsOn);
            if (TypewriterModeToggle != null) SaveSetting("TypewriterMode", TypewriterModeToggle.IsOn);
            SaveSetting("EditorPaginationEnabled", editorPaginationEnabled);
            SaveSetting("EditorPaginationMode", editorPaginationMode);
            SaveSetting("EditorPageWords", wordsPerEditorPage);
        }

        private void RestoreSettings()
        {
            settingsLoaded = false;
            if (LanguageComboBox != null)
                LanguageComboBox.SelectedIndex = YumantLocalization.IsEnglish ? 1 : 0;

            string fontName = ReadStringSetting("SelectedFont", EmbeddedFontName);
            if (!FontFamilyComboBox.Items.Contains(fontName)) fontName = EmbeddedFontName;
            FontFamilyComboBox.SelectedItem = fontName; ApplySelectedFont(fontName);

            double fontSize = ReadDoubleSetting("FontSize", 16);
            fontSize = Math.Max(FontSizeSlider.Minimum, Math.Min(FontSizeSlider.Maximum, fontSize));
            FontSizeSlider.Value = fontSize; EditorTextBox.FontSize = fontSize; FontSizeValueText.Text = ((int)fontSize).ToString();

            double editorWidth = ReadDoubleSetting("EditorWidth", 760);
            editorWidth = Math.Max(EditorWidthSlider.Minimum, Math.Min(EditorWidthSlider.Maximum, editorWidth));
            EditorWidthSlider.Value = editorWidth; EditorContainer.Width = editorWidth; EditorWidthValueText.Text = ((int)editorWidth).ToString() + " px";

            currentTheme = ReadStringSetting("Theme", "Standard");
            if (currentTheme != "Standard" && currentTheme != "Black" && currentTheme != "Light" && currentTheme != "Sepia" &&
                currentTheme != "SolarizedLight" && currentTheme != "SolarizedBlack" && currentTheme != "SolarizedRed" && currentTheme != "SolarizedGray")
                currentTheme = "Standard";
            ThemeComboBox.SelectedIndex = currentTheme == "Standard" ? 0 : currentTheme == "Black" ? 1 : currentTheme == "Light" ? 2 : currentTheme == "Sepia" ? 3 :
                currentTheme == "SolarizedLight" ? 4 : currentTheme == "SolarizedBlack" ? 5 : currentTheme == "SolarizedRed" ? 6 : 7;

            currentAccentHex = NormalizeAccentHex(ReadStringSetting("AccentColor", "#BE6923"));
            SelectAccentComboItem(AccentColorComboBox, currentAccentHex);
            ComboBoxItem selectedAccentItem = AccentColorComboBox.SelectedItem as ComboBoxItem;
            if (selectedAccentItem != null && selectedAccentItem.Tag != null)
                currentAccentHex = NormalizeAccentHex(selectedAccentItem.Tag.ToString());
            currentAccentColor = ParseAccentColor(currentAccentHex);
            SaveSetting("AccentColor", currentAccentHex);
            ApplySelectedAccentColor();

            ApplyTheme(currentTheme);

            sentenceFocusEnabled = ReadBooleanSetting("SentenceFocusEnabled", false);
            markdownFormattingEnabled = ReadBooleanSetting("MarkdownFormattingEnabled", true);
            MarkdownFormattingToggle.IsOn = markdownFormattingEnabled;
            ShowWordCountToggle.IsOn = ReadBooleanSetting("ShowWordCount", true);
            ShowFileGoalProgressToggle.IsOn = ReadBooleanSetting("ShowFileGoalProgress", true);
            ShowClockToggle.IsOn = ReadBooleanSetting("ShowClock", false);

            typewriterModeEnabled = ReadBooleanSetting("TypewriterMode", false);
            if (TypewriterModeToggle != null) TypewriterModeToggle.IsOn = typewriterModeEnabled;

            object savedModeValue = ReadSetting("EditorPaginationMode");
            if (savedModeValue != null)
            {
                try { editorPaginationMode = Convert.ToInt32(savedModeValue); }
                catch { editorPaginationMode = EditorPaginationModeWords; }
            }
            else
                editorPaginationMode = ReadBooleanSetting("EditorPaginationEnabled", true)
                    ? EditorPaginationModeWords : EditorPaginationModeNone;
            if (editorPaginationMode < EditorPaginationModeWords || editorPaginationMode > EditorPaginationModeNone)
                editorPaginationMode = EditorPaginationModeWords;
            editorPaginationEnabled = editorPaginationMode != EditorPaginationModeNone;

            double savedPageWords = ReadDoubleSetting("EditorPageWords", DefaultEditorPageWords);
            wordsPerEditorPage = (int)Math.Round(savedPageWords / (double)EditorPageWordsStep) * EditorPageWordsStep;
            if (wordsPerEditorPage < MinimumEditorPageWords) wordsPerEditorPage = MinimumEditorPageWords;
            if (wordsPerEditorPage > MaximumEditorPageWords) wordsPerEditorPage = MaximumEditorPageWords;
            if (EditorPaginationModeComboBox != null) EditorPaginationModeComboBox.SelectedIndex = editorPaginationMode;
            if (EditorPageSizeSlider != null) EditorPageSizeSlider.Value = wordsPerEditorPage;
            UpdateEditorPageSettingsControls();

            UpdateEditorClock(); UpdateEditorStatsVisibility(true);
            if (sentenceFocusEnabled) sentenceFocusTimer.Start(); else sentenceFocusTimer.Stop();
            previousSentenceStart = -1; previousSentenceLength = 0; UpdateWordCount();
        }

        private void ShowWordCountToggle_Toggled(object sender, RoutedEventArgs e) { if (!settingsLoaded || ShowWordCountToggle == null) return; SaveAllSettings(); UpdateWordCount(); }
        private void ShowFileGoalProgressToggle_Toggled(object sender, RoutedEventArgs e) { if (!settingsLoaded || ShowFileGoalProgressToggle == null) return; SaveAllSettings(); UpdateWordCount(); }
        private void MarkdownFormattingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (MarkdownFormattingToggle == null) return;
            markdownFormattingEnabled = MarkdownFormattingToggle.IsOn;
            SaveAllSettings();
            markdownTimer.Stop();
            ReformatMarkdownDocument();
            if (sentenceFocusEnabled) UpdateSentenceFocus();
        }

        private async Task<bool> OpenRequestedFileAsync()
        {
            string openErrorMessage = null;
            if (String.IsNullOrEmpty(requestedFileToken)) { StatusText.Text = YumantLocalization.T("Документ не выбран"); SetActivityStatus(""); return false; }
            try
            {
                StorageFile file = await StorageApplicationPermissions.FutureAccessList.GetFileAsync(requestedFileToken);
                string fileText = await FileIO.ReadTextAsync(file);
                string text = await Task.Run(() => NormalizeEditorLineEndings(fileText));
                await FlushAutoSaveAsync(); currentFile = file; LoadDocumentText(text);
                isUsingDraft = false; RememberCurrentFile(file); UpdateWordCount();
                await InitializeStatisticsBaselineAsync(file, text);
                if (sentenceFocusEnabled) UpdateSentenceFocus();
                StatusText.Text = YumantLocalization.T("Открыт: ") + file.Name; SetActivityStatus(""); return true;
            }
            catch (Exception ex) { StatusText.Text = YumantLocalization.T("Не удалось открыть выбранный документ"); SetActivityStatus(""); openErrorMessage = "Не удалось открыть выбранный документ:\n" + ex.Message; }
            if (!String.IsNullOrEmpty(openErrorMessage)) { MessageDialog dialog = new MessageDialog(YumantLocalization.T(openErrorMessage)); await dialog.ShowAsync(); return false; }
            return false;
        }

        private void LoadDocumentText(string text)
        {
            isProjectReadingMode = false;
            isRestoringDocument = true;
            editVersion++;
            cachedWordCountVersion = -1;
            wordCountBaselinePending = false;
            wordCountBaselineInvalid = false;
            wordCountBaselineDelta = 0;
            wordCountDeltaRecordedVersion = -1;
            try
            {
                if (autoSaveTimer != null) autoSaveTimer.Stop();
                markdownTimer.Stop();
                StopIncrementalMarkdownFormatting();

                documentModel.Reset(text ?? String.Empty);
                pageIndexGeneration++; // invalidate an outstanding page-build from the previous file
                pageIndexBuildRunning = false;
                pageIndexRebuildPending = false;
                editorPageIndexReady = false;
                editorPageStarts = new List<int> { 0 };
                currentEditorPageIndex = 0;
                pendingPageNavigationDelta = 0;
                pendingPageNavigationAlignToEdge = false;
                lastEditorScrollOffset = Double.NaN;
                if (pageLayoutTimer != null) pageLayoutTimer.Stop();
                if (pageNavigationTimer != null) pageNavigationTimer.Stop();
                UpdatePageDots();
                undoHistory.Clear();
                redoHistory.Clear();
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                focusProtectedSuffixStart = -1;
                hasUnsavedChanges = false;
                hasVirtualSelection = false;
                virtualSelectionStart = virtualSelectionEnd = 0;
                lastCaretPos = 0;
                lastEditTicks = 0;
                pendingEditKey = VirtualKey.None;
                hasPendingEdit = false;

                int initialPosition = currentFile == null ? 0 : GetSavedCaretPosition(currentFile, documentModel.Length);
                if (initialPosition > documentModel.Length) initialPosition = documentModel.Length;
                logicalCaretPosition = initialPosition;
                logicalSelectionAnchor = initialPosition;
                LoadEditorWindowAround(initialPosition, initialPosition, 0);
                UpdateProjectReadingModeButton();
                StartInitialPageLayoutBuild();

                UpdateWordCount();
                ScheduleOutlineUpdate();
            }
            finally
            {
                isRestoringDocument = false;
                ScheduleTypewriterScroll();
            }
        }

        private void ToggleDocumentOutlinePanel()
        {
            if (DocumentOutlinePanel == null) return;
            bool show = DocumentOutlinePanel.Visibility != Visibility.Visible;
            if (show && ProjectNotesPanel != null)
            {
                ProjectNotesPanel.Visibility = Visibility.Collapsed;
                projectNotesVisible = false;
#pragma warning disable 4014 // Save is intentionally queued; do not change panel-switch timing.
                SaveProjectNotesAsync();
#pragma warning restore 4014
            }
            DocumentOutlinePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) ScheduleOutlineUpdate();
        }

        private void OutlineButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleDocumentOutlinePanel();
        }

        private void CloseOutlineButton_Click(object sender, RoutedEventArgs e)
        {
            if (DocumentOutlinePanel != null) DocumentOutlinePanel.Visibility = Visibility.Collapsed;
        }

        private void GoToDocumentEndButton_Click(object sender, RoutedEventArgs e)
        {
            int end = documentModel.Length;
            logicalCaretPosition = end;
            logicalSelectionAnchor = end;
            editorCaretDetached = false;
            LoadEditorWindowAround(end, end, 0);
            EditorTextBox.Focus(FocusState.Programmatic);
            ScheduleTypewriterScroll();
        }

        private void ScheduleOutlineUpdate()
        {
            if (outlineUpdateTimer == null) return;
            if (DocumentOutlinePanel == null || DocumentOutlinePanel.Visibility != Visibility.Visible)
            {
                outlineUpdateTimer.Stop();
                return;
            }
            outlineUpdateTimer.Stop();
            outlineUpdateTimer.Start();
        }

        private async void OutlineUpdateTimer_Tick(object sender, object e)
        {
            outlineUpdateTimer.Stop();
            if (DocumentOutlinePanel == null || DocumentOutlinePanel.Visibility != Visibility.Visible) return;
            VirtualTextDocument.VirtualTextDocumentSnapshot snapshot = documentModel.CreateSnapshot();
            int version = editVersion;
            List<OutlineEntry> entries = await Task.Run(() => BuildOutlineEntries(snapshot));
            if (version != editVersion || DocumentOutlineList == null) return;
            isUpdatingOutline = true;
            try
            {
                DocumentOutlineList.Items.Clear();
                outlinePositions.Clear();
                foreach (OutlineEntry entry in entries)
                {
                    outlinePositions.Add(entry.Position);
                    DocumentOutlineList.Items.Add(new string(' ', Math.Max(0, entry.Level - 1) * 2) + entry.Title);
                }
            }
            finally { isUpdatingOutline = false; }
        }

        private List<OutlineEntry> BuildOutlineEntries(VirtualTextDocument.VirtualTextDocumentSnapshot snapshot)
        {
            List<OutlineEntry> result = new List<OutlineEntry>();
            List<VirtualTextDocument.VirtualTextDocumentSnapshot.MarkdownHeading> headings = snapshot.GetMarkdownHeadings();
            for (int i = 0; i < headings.Count; i++)
            {
                VirtualTextDocument.VirtualTextDocumentSnapshot.MarkdownHeading item = headings[i];
                if (item != null && !String.IsNullOrWhiteSpace(item.Title))
                    result.Add(new OutlineEntry(item.Position, item.Level, item.Title));
            }
            return result;
        }

        private void DocumentOutlineList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isUpdatingOutline || DocumentOutlineList == null) return;
            int index = DocumentOutlineList.SelectedIndex;
            if (index < 0 || index >= outlinePositions.Count) return;
            int position = outlinePositions[index];
            logicalCaretPosition = position;
            logicalSelectionAnchor = position;
            editorCaretDetached = false;
            LoadEditorWindowAround(position, position, 0);
            EditorTextBox.Focus(FocusState.Programmatic);
        }

        private sealed class OutlineEntry
        {
            public int Position;
            public int Level;
            public string Title;
            public OutlineEntry(int position, int level, string title)
            { Position = position; Level = level; Title = title; }
        }

        private void RememberCurrentFile(StorageFile file) { if (file == null) return; try { StorageApplicationPermissions.FutureAccessList.AddOrReplace(LastFileToken, file); SaveSetting(LastFileTokenKey, LastFileToken); } catch { } }

        private async Task<string> CreateBackupAsync()
        {
            if (currentFile == null) return null;
            var properties = await currentFile.GetBasicPropertiesAsync(); if (properties.Size == 0) return null;
            StorageFolder backupFolder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(BackupFolderName, CreationCollisionOption.OpenIfExists);
            string backupName = currentFile.Name + "." + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".bak";
            StorageFile backupFile = await currentFile.CopyAsync(backupFolder, backupName, NameCollisionOption.GenerateUniqueName);
            try
            {
                IReadOnlyList<StorageFile> files = await backupFolder.GetFilesAsync(); List<StorageFile> backups = new List<StorageFile>(); string prefix = currentFile.Name + ".";
                foreach (StorageFile file in files) if (file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) backups.Add(file);
                backups.Sort(delegate(StorageFile a, StorageFile b) { return b.DateCreated.CompareTo(a.DateCreated); });
                for (int i = MaxBackupsPerFile; i < backups.Count; i++) { try { await backups[i].DeleteAsync(); } catch { } }
            }
            catch { }
            return backupFile.Name;
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e) { await SaveCurrentDocumentAsync(); }
        private async void SaveAsButton_Click(object sender, RoutedEventArgs e) { await SaveAsAsync(); }
        private async Task SaveCurrentDocumentAsync() { if (currentFile == null) { await SaveAsAsync(); return; } await SaveToCurrentFileAsync(); }

        private async Task SaveAsAsync()
        {
            FileSavePicker picker = new FileSavePicker(); picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeChoices.Add("Markdown", new List<string> { ".md" }); picker.FileTypeChoices.Add("Текстовый файл", new List<string> { ".txt" });
            picker.SuggestedFileName = "Новая заметка";
            StorageFile file = await picker.PickSaveFileAsync(); if (file == null) return;
            currentFile = file; UpdateProjectReadingModeButton(); string existingText = ""; try { existingText = await FileIO.ReadTextAsync(file); }
            catch { }
            await InitializeStatisticsBaselineAsync(file, existingText); await SaveToCurrentFileAsync(); UpdateWordCount();
        }

        private async Task SaveToCurrentFileAsync()
        {
            if (currentFile == null) return;
            string errorMessage = null;
            string backupName = null;
            if (autoSaveTimer != null) autoSaveTimer.Stop();
            await saveSemaphore.WaitAsync();
            try
            {
                int version = editVersion;
                VirtualTextDocument.VirtualTextDocumentSnapshot snapshot = CreateEditorTextSnapshot(version);
                if (snapshot == null)
                {
                    hasUnsavedChanges = true;
                    errorMessage = "Документ изменился во время подготовки сохранения. Повторите сохранение.";
                }
                else
                {
                    SetActivityStatus("Сохранение...");
                    backupName = await CreateBackupAsync();
                    int wordCount = await Task.Run(() => snapshot.CountWords());
                    await snapshot.WriteToFileAsync(currentFile);
                    await RecordStatisticsAfterSaveAsync(currentFile, wordCount);
                    RememberCurrentFile(currentFile);
                    if (version == editVersion) hasUnsavedChanges = false;
                    else hasUnsavedChanges = true;
                    if (isUsingDraft) { await DeleteAutoSaveDraftAsync(); isUsingDraft = false; }
                    StatusText.Text = backupName == null ? YumantLocalization.T("Сохранено: ") + currentFile.Name : YumantLocalization.T("Сохранено. Копия: ") + backupName;
                    SaveCurrentCaretPosition();
                }
            }
            catch (Exception ex) { errorMessage = "Не удалось сохранить файл:\n" + ex.Message; }
            finally { saveSemaphore.Release(); SetActivityStatus(""); }
            if (hasUnsavedChanges)
            {
                if (autoSaveTimer != null) { autoSaveTimer.Stop(); autoSaveTimer.Start(); }
            }
            if (errorMessage != null)
            {
                MessageDialog dialog = new MessageDialog(YumantLocalization.T(errorMessage));
                await dialog.ShowAsync();
            }
        }

        private async void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            FileOpenPicker picker = new FileOpenPicker(); picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeFilter.Add(".md"); picker.FileTypeFilter.Add(".txt"); picker.FileTypeFilter.Add(".markdown");
            StorageFile file = await picker.PickSingleFileAsync(); if (file == null) return;
            string errorMessage = null;
            try
            {
                SetActivityStatus("Открытие файла...");
                string fileText = await FileIO.ReadTextAsync(file);
                string text = await Task.Run(() => NormalizeEditorLineEndings(fileText));
                await FlushAutoSaveAsync(); currentFile = file; LoadDocumentText(text);
                isUsingDraft = false; RememberCurrentFile(file); UpdateWordCount();
                await InitializeStatisticsBaselineAsync(file, text);
                if (sentenceFocusEnabled) UpdateSentenceFocus();
                StatusText.Text = YumantLocalization.T("Открыт: ") + file.Name;
            }
            catch (Exception ex) { errorMessage = "Не удалось открыть файл:\n" + ex.Message; }
            finally { SetActivityStatus(""); }
            if (errorMessage != null) { MessageDialog dialog = new MessageDialog(YumantLocalization.T(errorMessage)); await dialog.ShowAsync(); }
        }

        private async void NewButton_Click(object sender, RoutedEventArgs e)
        {
            await FlushAutoSaveAsync();
            currentFile = null;
            LoadDocumentText("");
            isUsingDraft = true; hasUnsavedChanges = false;
            await DeleteAutoSaveDraftAsync(); isUsingDraft = true;
            previousSentenceStart = -1; previousSentenceLength = 0;
            UpdateWordCount(); StatusText.Text = YumantLocalization.T("Новый документ");
        }

        private async void HomeButton_Click(object sender, RoutedEventArgs e) { await FlushAutoSaveAsync(); Frame frame = Window.Current.Content as Frame; if (frame != null) frame.Navigate(typeof(HomePage)); }
        private void HelpButton_Click(object sender, RoutedEventArgs e) { ShowTextFlyout(AppInfo.HelpTitle, AppInfo.HelpText); }
        private void CloseHelpButton_Click(object sender, RoutedEventArgs e) { if (this.BottomAppBar != null) this.BottomAppBar.IsOpen = false; }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!settingsLoaded || LanguageComboBox == null) return;
            ComboBoxItem selected = LanguageComboBox.SelectedItem as ComboBoxItem;
            if (selected == null || selected.Tag == null) return;
            if (!YumantLocalization.SetLanguage(selected.Tag.ToString())) return;

            YumantLocalization.TranslateVisualTree(this);
            UpdateEditorPageSettingsControls();
            UpdateProjectReadingModeButton();
            if (StatusText != null && currentFile != null)
                StatusText.Text = YumantLocalization.T("Открыт: ") + currentFile.Name;
        }

        // Тема применяется только к области редактора.
        private bool IsLightEditorTheme(string theme)
        {
            return theme == "Light" || theme == "Sepia" || theme == "SolarizedLight";
        }

        private Color GetEditorControlBackgroundColor()
        {
            if (currentTheme == "Sepia") return Color.FromArgb(255, 255, 249, 232);
            if (currentTheme == "SolarizedLight") return Color.FromArgb(255, 255, 252, 242);
            if (IsLightEditorTheme(currentTheme)) return Color.FromArgb(255, 255, 255, 255);
            return Color.FromArgb(255, 41, 41, 41);
        }

        private Color GetEditorSurfaceColor()
        {
            if (currentTheme == "Sepia") return Color.FromArgb(255, 248, 239, 211);
            if (currentTheme == "SolarizedLight") return Color.FromArgb(255, 250, 243, 220);
            if (IsLightEditorTheme(currentTheme)) return Color.FromArgb(255, 241, 241, 241);
            return Color.FromArgb(255, 29, 29, 29);
        }

        private Color GetEditorBorderColor()
        {
            if (currentTheme == "Sepia") return Color.FromArgb(255, 205, 190, 151);
            if (currentTheme == "SolarizedLight") return Color.FromArgb(255, 190, 183, 160);
            if (IsLightEditorTheme(currentTheme)) return Color.FromArgb(255, 205, 205, 205);
            return Color.FromArgb(255, 104, 104, 104);
        }

        private Color GetThemeAwareAccentSurfaceColor()
        {
            if (!IsLightEditorTheme(currentTheme)) return currentAccentColor;
            Color baseColor = GetEditorSurfaceColor();
            return Color.FromArgb(255,
                (byte)(currentAccentColor.R * 0.24 + baseColor.R * 0.76),
                (byte)(currentAccentColor.G * 0.24 + baseColor.G * 0.76),
                (byte)(currentAccentColor.B * 0.24 + baseColor.B * 0.76));
        }

        private bool IsLightThemeNeutralForeground(Brush brush)
        {
            SolidColorBrush solid = brush as SolidColorBrush;
            if (solid == null || solid.Color.A == 0) return false;
            Color color = solid.Color;
            if (color.R == currentAccentColor.R && color.G == currentAccentColor.G &&
                color.B == currentAccentColor.B) return false;
            int maximum = Math.Max(color.R, Math.Max(color.G, color.B));
            int minimum = Math.Min(color.R, Math.Min(color.G, color.B));
            return maximum >= 120 && maximum - minimum <= 32;
        }

        private bool IsDarkThemeNeutralSurface(Brush brush)
        {
            SolidColorBrush solid = brush as SolidColorBrush;
            if (solid == null || solid.Color.A < 220) return false;
            Color color = solid.Color;
            int maximum = Math.Max(color.R, Math.Max(color.G, color.B));
            int minimum = Math.Min(color.R, Math.Min(color.G, color.B));
            if (maximum - minimum > 34 || maximum >= 145) return false;
            if (Math.Abs(color.R - currentAccentColor.R) < 3 &&
                Math.Abs(color.G - currentAccentColor.G) < 3 &&
                Math.Abs(color.B - currentAccentColor.B) < 3) return false;
            return true;
        }

        private bool IsLightThemeNeutralBorder(Brush brush)
        {
            SolidColorBrush solid = brush as SolidColorBrush;
            if (solid == null || solid.Color.A == 0) return false;
            Color color = solid.Color;
            if (color.R == currentAccentColor.R && color.G == currentAccentColor.G &&
                color.B == currentAccentColor.B) return false;
            int maximum = Math.Max(color.R, Math.Max(color.G, color.B));
            int minimum = Math.Min(color.R, Math.Min(color.G, color.B));
            return maximum >= 120 && maximum - minimum <= 32;
        }

        private Brush GetThemedForegroundBrush(Brush original, Color target)
        {
            SolidColorBrush solid = original as SolidColorBrush;
            if (solid == null) return new SolidColorBrush(target);
            return new SolidColorBrush(Color.FromArgb(solid.Color.A, target.R, target.G, target.B));
        }

        private void ApplyMainPageThemeVisual(
            DependencyObject element,
            bool lightTheme,
            Color foreground,
            Brush surface,
            Brush controlBackground,
            Brush borderBrush,
            HashSet<FrameworkElement> visited)
        {
            if (element == null) return;
            FrameworkElement frameworkElement = element as FrameworkElement;
            if (frameworkElement != null) visited.Add(frameworkElement);

            Border border = element as Border;
            if (border != null)
            {
                Brush originalBackground;
                if (!pageThemeBorderBackgrounds.TryGetValue(border, out originalBackground))
                {
                    originalBackground = border.Background;
                    pageThemeBorderBackgrounds[border] = originalBackground;
                }
                border.Background = lightTheme && IsDarkThemeNeutralSurface(originalBackground)
                    ? surface : originalBackground;

                Brush originalBorder;
                if (!pageThemeBorderBrushes.TryGetValue(border, out originalBorder))
                {
                    originalBorder = border.BorderBrush;
                    pageThemeBorderBrushes[border] = originalBorder;
                }
                border.BorderBrush = lightTheme &&
                    (IsDarkThemeNeutralSurface(originalBorder) || IsLightThemeNeutralBorder(originalBorder))
                    ? borderBrush : originalBorder;
            }

            Panel panel = element as Panel;
            if (panel != null)
            {
                Brush originalBackground;
                if (!pageThemePanelBackgrounds.TryGetValue(panel, out originalBackground))
                {
                    originalBackground = panel.Background;
                    pageThemePanelBackgrounds[panel] = originalBackground;
                }
                panel.Background = lightTheme && IsDarkThemeNeutralSurface(originalBackground)
                    ? surface : originalBackground;
            }

            Control control = element as Control;
            if (control != null)
            {
                Brush originalForeground;
                if (!pageThemeControlForegrounds.TryGetValue(control, out originalForeground))
                {
                    originalForeground = control.Foreground;
                    pageThemeControlForegrounds[control] = originalForeground;
                }
                // AppBarButton glyphs in Windows 8.1 can inherit their color
                // from theme resources instead of exposing it as a local value.
                // Force the light-theme foreground for button controls, while
                // keeping the exact original brush for all dark themes.
                bool isButton = control is ButtonBase;
                bool isInput = control is TextBox || control is PasswordBox || control is ComboBox;
                if (lightTheme && (isButton || (isInput && originalForeground == null)))
                    control.Foreground = new SolidColorBrush(foreground);
                else if (lightTheme && IsLightThemeNeutralForeground(originalForeground))
                    control.Foreground = GetThemedForegroundBrush(originalForeground, foreground);
                else
                    control.Foreground = originalForeground;

                Brush originalBackground;
                if (!pageThemeControlBackgrounds.TryGetValue(control, out originalBackground))
                {
                    originalBackground = control.Background;
                    pageThemeControlBackgrounds[control] = originalBackground;
                }
                control.Background = lightTheme && (IsDarkThemeNeutralSurface(originalBackground) || (isInput && originalBackground == null))
                    ? controlBackground : originalBackground;

                Brush originalBorder;
                if (!pageThemeControlBorders.TryGetValue(control, out originalBorder))
                {
                    originalBorder = control.BorderBrush;
                    pageThemeControlBorders[control] = originalBorder;
                }
                control.BorderBrush = lightTheme && (IsDarkThemeNeutralSurface(originalBorder) ||
                    IsLightThemeNeutralBorder(originalBorder) || (isInput && originalBorder == null))
                    ? borderBrush : originalBorder;
            }

            TextBlock textBlock = element as TextBlock;
            if (textBlock != null)
            {
                Brush originalForeground;
                if (!pageThemeTextForegrounds.TryGetValue(textBlock, out originalForeground))
                {
                    originalForeground = textBlock.Foreground;
                    pageThemeTextForegrounds[textBlock] = originalForeground;
                }
                textBlock.Foreground = lightTheme && IsLightThemeNeutralForeground(originalForeground)
                    ? GetThemedForegroundBrush(originalForeground, foreground)
                    : originalForeground;
            }

            int count = VisualTreeHelper.GetChildrenCount(element);
            for (int i = 0; i < count; i++)
                ApplyMainPageThemeVisual(VisualTreeHelper.GetChild(element, i), lightTheme,
                    foreground, surface, controlBackground, borderBrush, visited);
        }

        private void ApplyMainPageThemeVisuals(bool lightTheme, Color foregroundColor)
        {
            Brush surface = new SolidColorBrush(GetEditorSurfaceColor());
            Brush controlBackground = new SolidColorBrush(GetEditorControlBackgroundColor());
            Brush borderBrush = new SolidColorBrush(GetEditorBorderColor());
            HashSet<FrameworkElement> visited = new HashSet<FrameworkElement>();
            ApplyMainPageThemeVisual(this.Content as DependencyObject, lightTheme,
                foregroundColor, surface, controlBackground, borderBrush, visited);

            foreach (TextBlock item in pageThemeTextForegrounds.Keys.ToList())
                if (!visited.Contains(item)) pageThemeTextForegrounds.Remove(item);
            foreach (Control item in pageThemeControlForegrounds.Keys.ToList())
                if (!visited.Contains(item)) pageThemeControlForegrounds.Remove(item);
            foreach (Control item in pageThemeControlBackgrounds.Keys.ToList())
                if (!visited.Contains(item)) pageThemeControlBackgrounds.Remove(item);
            foreach (Control item in pageThemeControlBorders.Keys.ToList())
                if (!visited.Contains(item)) pageThemeControlBorders.Remove(item);
            foreach (Border item in pageThemeBorderBackgrounds.Keys.ToList())
                if (!visited.Contains(item)) pageThemeBorderBackgrounds.Remove(item);
            foreach (Border item in pageThemeBorderBrushes.Keys.ToList())
                if (!visited.Contains(item)) pageThemeBorderBrushes.Remove(item);
            foreach (Panel item in pageThemePanelBackgrounds.Keys.ToList())
                if (!visited.Contains(item)) pageThemePanelBackgrounds.Remove(item);
        }

        private void ApplySharedUiPalette(bool lightTheme, Color foregroundColor)
        {
            Color controlBackground = GetEditorControlBackgroundColor();
            Color border = GetEditorBorderColor();
            Color subtle = lightTheme ? Color.FromArgb(255, 105, 105, 105) : Color.FromArgb(255, 170, 170, 170);
            App.ApplyUiPalette(lightTheme, foregroundColor, controlBackground, border, subtle, currentAccentColor);
        }

        private void ApplyTheme(string theme)
        {
            currentTheme = theme;
            Color background, primary;
            if (theme == "Black") { background = Color.FromArgb(255, 0, 0, 0); primary = Color.FromArgb(255, 236, 236, 236); }
            else if (theme == "Light") { background = Color.FromArgb(255, 255, 255, 255); primary = Color.FromArgb(255, 20, 20, 20); }
            else if (theme == "Sepia") { background = Color.FromArgb(255, 242, 228, 185); primary = Color.FromArgb(255, 35, 29, 18); }
            else if (theme == "SolarizedLight") { background = Color.FromArgb(255, 253, 246, 227); primary = Color.FromArgb(255, 54, 76, 82); }
            else if (theme == "SolarizedBlack") { background = Color.FromArgb(255, 0, 43, 54); primary = Color.FromArgb(255, 131, 148, 150); }
            else if (theme == "SolarizedRed") { background = Color.FromArgb(255, 45, 10, 14); primary = Color.FromArgb(255, 245, 220, 220); }
            else if (theme == "SolarizedGray") { background = Color.FromArgb(255, 38, 42, 46); primary = Color.FromArgb(255, 220, 224, 228); }
            else { background = Color.FromArgb(255, 29, 29, 29); primary = Color.FromArgb(255, 236, 236, 236); }

            bool lightTheme = IsLightEditorTheme(theme);
            this.RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark;
            if (SettingsPanel != null)
                SettingsPanel.RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark;

            ApplySharedUiPalette(lightTheme, primary);
            ApplyMainPageThemeVisuals(lightTheme, primary);
            if (CloseSettingsButton != null)
            {
                CloseSettingsButton.Background = new SolidColorBrush(GetThemeAwareAccentSurfaceColor());
                CloseSettingsButton.Foreground = new SolidColorBrush(primary);
            }

            // Keep the editor canvas transparent and use the selected theme only
            // for real page/control surfaces. No background is added to text.
            this.Background = new SolidColorBrush(background);
            if (RootGrid != null) RootGrid.Background = new SolidColorBrush(background);
            if (MainContentGrid != null) MainContentGrid.Background = new SolidColorBrush(background);
            if (EditorCommandBar != null)
            {
                EditorCommandBar.Background = new SolidColorBrush(background);
                EditorCommandBar.Foreground = new SolidColorBrush(primary);
            }
            if (EditorTextBox != null)
            {
                EditorTextBox.Background = new SolidColorBrush(Colors.Transparent);
                EditorTextBox.Foreground = new SolidColorBrush(primary);
            }

            SolidColorBrush overlayBrush = new SolidColorBrush(Color.FromArgb(200, primary.R, primary.G, primary.B));
            SolidColorBrush solidBrush = new SolidColorBrush(primary);
            if (WordCountText != null) WordCountText.Foreground = overlayBrush;
            if (EditorClockText != null) EditorClockText.Foreground = overlayBrush;
            if (StatusText != null) StatusText.Foreground = overlayBrush;
            if (ActivityStatusText != null) ActivityStatusText.Foreground = solidBrush;

            AppBar bottomBar = this.BottomAppBar as AppBar;
            if (bottomBar != null)
            {
                bottomBar.Background = new SolidColorBrush(background);
                bottomBar.Foreground = new SolidColorBrush(primary);
            }

            previousSentenceStart = -1;
            previousSentenceLength = 0;
            ReformatMarkdownDocument();
            if (sentenceFocusEnabled) UpdateSentenceFocus();
            ScheduleTypewriterScroll();
        }

        private void EditorScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateSpacers();
            UpdateEditorPageSettingsControls();
            SchedulePageLayoutRebuild();
        }

        private void UpdateSpacers()
        {
            if (EditorScrollViewer == null || TopSpacer == null || BottomSpacer == null) return;

            double viewportHeight = EditorScrollViewer.ViewportHeight;
            if (Double.IsNaN(viewportHeight) || Double.IsInfinity(viewportHeight) || viewportHeight <= 0)
                viewportHeight = EditorContainer != null ? EditorContainer.ActualHeight : 0;

            // Original Typewriter spacing: half a viewport before and after the
            // active text window, allowing the first/last line to reach the center.
            double half = typewriterModeEnabled ? viewportHeight / 2.0 : 0;
            if (Double.IsNaN(half) || Double.IsInfinity(half) || half < 0) half = 0;
            bool spacersChanged = Math.Abs(TopSpacer.Height - half) > 0.5 ||
                                  Math.Abs(BottomSpacer.Height - half) > 0.5;
            TopSpacer.Height = half;
            BottomSpacer.Height = half;

            // Changing either spacer can clamp the outer ScrollViewer offset.
            // Treat that as a layout change in both directions (Typewriter on
            // and off), not as a user scroll that might accidentally turn a page.
            if (spacersChanged)
            {
                bool wasRebasing = isRebasingEditorWindow;
                isRebasingEditorWindow = true;
                try
                {
                    EditorScrollViewer.UpdateLayout();
                    typewriterProgrammaticOffset = EditorScrollViewer.VerticalOffset;
                    lastEditorScrollOffset = EditorScrollViewer.VerticalOffset;
                }
                finally
                {
                    isRebasingEditorWindow = wasRebasing;
                }
            }

            AttachEditorScrollViewerForVirtualization();
            ScheduleTypewriterScroll();
        }
    }
}