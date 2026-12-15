using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.UI;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace Yumant
{
    public sealed partial class HomePage
    {
        private const string StatisticsFileName = "Yumant_WordStatistics.log";

        // Дневная цель задаётся в настройках домашней страницы.

        // Круговые графики целей по проектам: день, неделя, месяц, год.
        private const int GoalChartCount = 4;

        private DispatcherTimer _goalAnimationTimer;
        private readonly double[] _currentGoalProgress = new double[GoalChartCount];
        private readonly double[] _targetGoalProgress = new double[GoalChartCount];

        private sealed class WordStatisticsEntry
        {
            public DateTime Date;
            public string Source;
            public int Words;
            public string FilePath;
            public string ProjectName;
        }

        private async Task RefreshHomeSectionAsync()
        {
            // Обновление выбранного раздела без повторного полного сканирования.
            if (IsHomePageSelected("Diary"))
                await RefreshHomeFromCacheAsync();
            else if (IsHomePageSelected("Projects"))
            {
                if (currentProjectFolder != null)
                    await ShowProjectChaptersAsync(currentProjectFolder);
                else
                    await RefreshProjectsFromCacheAsync(null);
            }
            else if (IsHomePageSelected("Notes"))
                await RefreshProjectNotesPageAsync();
            else if (IsHomePageSelected("Statistics"))
                await RefreshStatisticsAsync();
            else if (IsHomePageSelected("Graph"))
                await RefreshNotesGraphAsync();
        }

        private async Task RefreshStatisticsAsync()
        {
            DateTime now = DateTime.Now;
            DateTime today = now.Date;
            DateTime startOfWeek = today.AddDays(-((int)now.DayOfWeek + 6) % 7);
            DateTime startOfMonth = new DateTime(now.Year, now.Month, 1);
            DateTime startOfYear = new DateTime(now.Year, 1, 1);

            Dictionary<DateTime, int> diaryStats = new Dictionary<DateTime, int>();
            if (diaryFiles != null)
            {
                foreach (var pair in diaryFiles)
                {
                    DateTime date;
                    if (DateTime.TryParseExact(pair.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    {
                        if (YumantCache.Files.ContainsKey(pair.Value.Path))
                        {
                            diaryStats[date.Date] = YumantCache.Files[pair.Value.Path].WordCount;
                        }
                    }
                }
            }

            List<WordStatisticsEntry> entries = await ReadStatisticsAsync();
            Dictionary<DateTime, int> projectStats = new Dictionary<DateTime, int>();

            foreach (var entry in entries)
            {
                if (String.Equals(entry.Source, "Projects", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime day = entry.Date.Date;
                    if (projectStats.ContainsKey(day)) projectStats[day] += entry.Words;
                    else projectStats[day] = entry.Words;
                }
            }

            int diaryToday = 0, diaryWeek = 0, diaryMonth = 0, diaryYear = 0;
            foreach (var kvp in diaryStats)
            {
                DateTime d = kvp.Key;
                int w = kvp.Value;
                if (d == today) diaryToday += w;
                if (d >= startOfWeek) diaryWeek += w;
                if (d >= startOfMonth) diaryMonth += w;
                if (d >= startOfYear) diaryYear += w;
            }

            int projToday = 0, projWeek = 0, projMonth = 0, projYear = 0;
            foreach (var kvp in projectStats)
            {
                DateTime d = kvp.Key;
                int w = kvp.Value;
                if (d == today) projToday += w;
                if (d >= startOfWeek) projWeek += w;
                if (d >= startOfMonth) projMonth += w;
                if (d >= startOfYear) projYear += w;
            }

            DiaryTodayText.Text = diaryToday.ToString("N0") + YumantLocalization.T(" слов");
            DiaryWeekText.Text = diaryWeek.ToString("N0") + YumantLocalization.T(" слов");
            DiaryMonthText.Text = diaryMonth.ToString("N0") + YumantLocalization.T(" слов");
            DiaryYearText.Text = diaryYear.ToString("N0") + YumantLocalization.T(" слов");

            if (DiaryNotesCountText != null)
            {
                DiaryNotesCountText.Text = diaryFiles.Count.ToString("N0");
            }

            ProjectsTodayText.Text = projToday.ToString("N0") + YumantLocalization.T(" слов");
            ProjectsWeekText.Text = projWeek.ToString("N0") + YumantLocalization.T(" слов");
            ProjectsMonthText.Text = projMonth.ToString("N0") + YumantLocalization.T(" слов");
            ProjectsYearText.Text = projYear.ToString("N0") + YumantLocalization.T(" слов");

            InitGoalAnimation();

            int dailyGoal = ReadDailyGoal();
            int weekGoal = dailyGoal * 7;
            int monthGoal = dailyGoal * DateTime.DaysInMonth(now.Year, now.Month);
            int yearGoal = GetOrCreateProjectYearGoal(now.Year, dailyGoal);

            int[] goalDone = new int[] { projToday, projWeek, projMonth, projYear };
            int[] goalTotal = new int[] { dailyGoal, weekGoal, monthGoal, yearGoal };
            TextBlock[] wordsTexts = GetGoalWordsTexts();

            bool needAnimation = false;
            for (int i = 0; i < GoalChartCount; i++)
            {
                if (wordsTexts[i] != null)
                    wordsTexts[i].Text = goalDone[i].ToString("N0") + " / " + goalTotal[i].ToString("N0");

                double target = Math.Min(1.0, (double)goalDone[i] / goalTotal[i]);
                if (Math.Abs(_targetGoalProgress[i] - target) > 0.001)
                {
                    _targetGoalProgress[i] = target;
                    needAnimation = true;
                }
            }

            if (needAnimation && !_goalAnimationTimer.IsEnabled)
            {
                _goalAnimationTimer.Start();
            }

            if (projToday >= dailyGoal)
            {
                string key = "Yumant_ProjectDailyGoalNotified_" + now.ToString("yyyy-MM-dd");
                object notified = ApplicationData.Current.LocalSettings.Values[key];

                if (notified == null || !Convert.ToBoolean(notified))
                {
                    ApplicationData.Current.LocalSettings.Values[key] = true;

                    MessageDialog dialog = new MessageDialog(
                        YumantLocalization.T("Поздравляем! Вы достигли ежедневной цели по проектам: ") + dailyGoal + " " + YumantLocalization.T("слов!") + "\n\n" +
                        YumantLocalization.T("Сегодня написано: ") + projToday + " " + YumantLocalization.T("слов."),
                        YumantLocalization.T("Цель дня выполнена"));

                    await dialog.ShowAsync();
                }
            }

            UpdateRecords(diaryStats, projectStats, entries);
            await UpdateNotesLargestRecordAsync();
            BuildYearlyDiaryStats();
            ApplyLightThemeTileStyle();
        }

        private int GetOrCreateProjectYearGoal(int year, int dailyGoal)
        {
            string key = "Yumant_ProjectYearGoal_" + year.ToString();
            object saved = ApplicationData.Current.LocalSettings.Values[key];
            int goal;
            if (saved != null && Int32.TryParse(saved.ToString(), out goal) && goal > 0)
                return goal;
            goal = dailyGoal * (DateTime.IsLeapYear(year) ? 366 : 365);
            ApplicationData.Current.LocalSettings.Values[key] = goal;
            return goal;
        }

        private Color ReadStatisticsAccent()
        {
            try
            {
                string value = ReadStringSetting("AccentColor", "#BE6923");
                if (String.Equals(value, "SYSTEM", StringComparison.OrdinalIgnoreCase))
                    return App.GetSystemAccentColor();
                if (value.StartsWith("#") && value.Length == 7)
                    return Color.FromArgb(255, Convert.ToByte(value.Substring(1, 2), 16), Convert.ToByte(value.Substring(3, 2), 16), Convert.ToByte(value.Substring(5, 2), 16));
            }
            catch { }
            return Color.FromArgb(255, 190, 105, 35);
        }

        private void ApplyStatisticsAccentColor(Color accent)
        {
            // Reuse the page-wide accent brush so the statistics page cannot
            // fall back to a separately-created terracotta brush.
            SolidColorBrush brush = GetAccentBrush();
            brush.Color = accent;

            if (DiaryStatisticsTitle != null)
                DiaryStatisticsTitle.Foreground = brush;
            if (ProjectsStatisticsTitle != null)
                ProjectsStatisticsTitle.Foreground = brush;
            if (RecordsStatisticsTitle != null)
                RecordsStatisticsTitle.Foreground = brush;

            // Цвет активной дуги четырёх индикаторов целей проектов.
            Path[] arcs = GetGoalArcs();
            for (int i = 0; i < arcs.Length; i++)
            {
                if (arcs[i] != null)
                    arcs[i].Stroke = brush;
            }
        }

        private async Task UpdateNotesLargestRecordAsync()
        {
            if (NotesLargestFileText == null || NotesLargestFileWordsText == null) return;
            StorageFolder root = null;
            try
            {
                object token = ReadSetting(ProjectNotesRootTokenKey);
                if (token != null) root = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token.ToString());
            } catch { }
            if (root == null) { NotesLargestFileText.Text = YumantLocalization.T("Нет данных"); NotesLargestFileWordsText.Text = ""; return; }
            StorageFile largest = null; int largestWords = 0; Stack<StorageFolder> pending = new Stack<StorageFolder>(); pending.Push(root);
            while (pending.Count > 0)
            {
                StorageFolder folder = pending.Pop();
                IReadOnlyList<StorageFile> files; try { files = await folder.GetFilesAsync(); } catch { continue; }
                foreach (StorageFile file in files)
                {
                    if (file.FileType != ".md" && file.FileType != ".txt") continue;
                    try { string text = await FileIO.ReadTextAsync(file); int words = CountWords(text); if (words > largestWords) { largestWords = words; largest = file; } } catch { }
                }
                IReadOnlyList<StorageFolder> children; try { children = await folder.GetFoldersAsync(); } catch { continue; }
                foreach (StorageFolder child in children) pending.Push(child);
            }
            if (largest != null) { NotesLargestFileText.Text = largest.DisplayName; NotesLargestFileWordsText.Text = largestWords.ToString("N0") + YumantLocalization.T(" слов"); }
            else { NotesLargestFileText.Text = YumantLocalization.T("Нет данных"); NotesLargestFileWordsText.Text = ""; }
        }

        private void UpdateRecords(
            Dictionary<DateTime, int> diaryStats,
            Dictionary<DateTime, int> projectStats,
            List<WordStatisticsEntry> entries)
        {
            // Первая страница всегда содержит общие рекорды за всё время.
            if (diaryStats != null && diaryStats.Count > 0)
            {
                var maxDiary = diaryStats.OrderByDescending(x => x.Value).First();
                if (maxDiary.Value > 0)
                {
                    DiaryLargestFileText.Text = maxDiary.Key.ToString("d MMMM yyyy");
                    DiaryLargestFileWordsText.Text = maxDiary.Value.ToString("N0") + YumantLocalization.T(" слов");
                }
                else
                {
                    DiaryLargestFileText.Text = YumantLocalization.T("Нет данных");
                    DiaryLargestFileWordsText.Text = "";
                }
            }
            else
            {
                DiaryLargestFileText.Text = YumantLocalization.T("Нет данных");
                DiaryLargestFileWordsText.Text = "";
            }

            int maxProjWords = 0;
            string maxProjFileName = "";
            string maxProjProjectName = "";

            foreach (var kvp in YumantCache.Files)
            {
                if (!string.IsNullOrEmpty(kvp.Value.ProjectName) &&
                    !String.Equals(kvp.Value.ProjectName, "__YUMANT_NOTES__", StringComparison.OrdinalIgnoreCase) &&
                    kvp.Value.WordCount > maxProjWords)
                {
                    maxProjWords = kvp.Value.WordCount;
                    maxProjFileName = System.IO.Path.GetFileNameWithoutExtension(kvp.Key);
                    maxProjProjectName = kvp.Value.ProjectName;
                }
            }

            if (maxProjWords > 0)
            {
                ProjectsLargestFileText.Text = YumantLocalization.IsEnglish
                    ? "“" + maxProjFileName + "” from “" + maxProjProjectName + "”"
                    : "«" + maxProjFileName + "» из «" + maxProjProjectName + "»";
                ProjectsLargestFileWordsText.Text = maxProjWords.ToString("N0") + YumantLocalization.T(" слов");
            }
            else
            {
                ProjectsLargestFileText.Text = YumantLocalization.T("Нет данных");
                ProjectsLargestFileWordsText.Text = "";
            }

            BuildYearlyRecordPages(diaryStats, projectStats, entries);
        }

        private void BuildYearlyRecordPages(
            Dictionary<DateTime, int> diaryStats,
            Dictionary<DateTime, int> projectStats,
            List<WordStatisticsEntry> entries)
        {
            if (RecordsFlipView == null)
                return;

            int selectedIndex = RecordsFlipView.SelectedIndex;
            if (selectedIndex < 0)
                selectedIndex = 0;

            // Удаляем только предыдущие годовые страницы, не трогая общую.
            while (RecordsFlipView.Items.Count > 1)
                RecordsFlipView.Items.RemoveAt(1);

            List<int> years = new List<int>();
            if (diaryStats != null)
            {
                years = diaryStats.Keys
                    .Select(date => date.Year)
                    .Distinct()
                    .OrderBy(year => year)
                    .ToList();
            }

            foreach (int year in years)
            {
                KeyValuePair<DateTime, int>? diaryRecord = null;
                if (diaryStats != null)
                {
                    var matches = diaryStats
                        .Where(item => item.Key.Year == year)
                        .OrderByDescending(item => item.Value)
                        .ToList();
                    if (matches.Count > 0)
                        diaryRecord = matches[0];
                }

                KeyValuePair<DateTime, int>? projectsRecord = null;
                if (projectStats != null)
                {
                    var matches = projectStats
                        .Where(item => item.Key.Year == year)
                        .OrderByDescending(item => item.Value)
                        .ToList();
                    if (matches.Count > 0)
                        projectsRecord = matches[0];
                }

                RecordsFlipView.Items.Add(CreateYearRecordPage(year, diaryRecord, projectsRecord, entries));
            }

            if (selectedIndex >= RecordsFlipView.Items.Count)
                selectedIndex = RecordsFlipView.Items.Count - 1;
            if (selectedIndex < 0)
                selectedIndex = 0;

            RecordsFlipView.SelectedIndex = selectedIndex;
        }

        private FlipViewItem CreateYearRecordPage(
            int year,
            KeyValuePair<DateTime, int>? diaryRecord,
            KeyValuePair<DateTime, int>? projectsRecord,
            List<WordStatisticsEntry> entries)
        {
            Grid content = new Grid();
            content.Margin = new Thickness(8, 0, 8, 0);
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel diaryPanel = new StackPanel();
            diaryPanel.Margin = new Thickness(0, 0, 10, 0);
            diaryPanel.VerticalAlignment = VerticalAlignment.Center;
            diaryPanel.Children.Add(CreateRecordLabel(YumantLocalization.T("Дневник · " + year.ToString())));

            if (diaryRecord.HasValue && diaryRecord.Value.Value > 0)
            {
                diaryPanel.Children.Add(CreateRecordValue(diaryRecord.Value.Key.ToString("d MMMM")));
                diaryPanel.Children.Add(CreateRecordDetail(diaryRecord.Value.Value.ToString("N0") + YumantLocalization.T(" слов · самая большая запись")));
            }
            else
            {
                diaryPanel.Children.Add(CreateRecordValue(YumantLocalization.T("Нет данных")));
                diaryPanel.Children.Add(CreateRecordDetail(YumantLocalization.T("Нет записи с подсчитанными словами")));
            }

            StackPanel projectsPanel = new StackPanel();
            projectsPanel.Margin = new Thickness(10, 0, 0, 0);
            projectsPanel.VerticalAlignment = VerticalAlignment.Center;
            projectsPanel.Children.Add(CreateRecordLabel(YumantLocalization.T("Проекты · " + year.ToString())));

            if (projectsRecord.HasValue && projectsRecord.Value.Value > 0)
            {
                projectsPanel.Children.Add(CreateRecordValue(projectsRecord.Value.Key.ToString("d MMMM")));
                string projectSource = GetProjectRecordSourceText(projectsRecord.Value.Key, entries);
                projectsPanel.Children.Add(CreateRecordDetail(YumantLocalization.T(projectsRecord.Value.Value.ToString("N0") + " слов · " + projectSource)));
            }
            else
            {
                projectsPanel.Children.Add(CreateRecordValue(YumantLocalization.T("Нет данных")));
                projectsPanel.Children.Add(CreateRecordDetail(YumantLocalization.T("Нет записей о написанных словах за год")));
            }

            Grid.SetColumn(diaryPanel, 0);
            Grid.SetColumn(projectsPanel, 1);
            content.Children.Add(diaryPanel);
            content.Children.Add(projectsPanel);

            return new FlipViewItem
            {
                Content = content,
                Tag = year,
                Background = new SolidColorBrush(Colors.Transparent)
            };
        }

        private string GetProjectRecordSourceText(DateTime recordDate, List<WordStatisticsEntry> entries)
        {
            if (entries == null) return YumantLocalization.T("файл и проект не записаны");
            var source = entries
                .Where(entry => String.Equals(entry.Source, "Projects", StringComparison.OrdinalIgnoreCase) &&
                    entry.Date.Date == recordDate.Date && !String.IsNullOrEmpty(entry.FilePath))
                .GroupBy(entry => entry.FilePath, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    FilePath = group.Key,
                    ProjectName = group.Select(entry => entry.ProjectName).FirstOrDefault(name => !String.IsNullOrEmpty(name)),
                    Words = group.Sum(entry => entry.Words)
                })
                .OrderByDescending(item => item.Words)
                .FirstOrDefault();

            if (source == null)
                return YumantLocalization.T("файл и проект не записаны в старых данных");

            string fileName = System.IO.Path.GetFileNameWithoutExtension(source.FilePath);
            string projectName = String.IsNullOrEmpty(source.ProjectName) ? YumantLocalization.T("Корень проектов") : source.ProjectName;
            return YumantLocalization.IsEnglish
                ? "“" + fileName + "” · “" + projectName + "”"
                : "«" + fileName + "» · «" + projectName + "»";
        }

        private TextBlock CreateRecordLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 170, 170, 170)),
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
        }

        private TextBlock CreateRecordValue(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Segoe UI Light"),
                FontSize = 22,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 236, 236, 236)),
                Margin = new Thickness(0, 5, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
        }

        private TextBlock CreateRecordDetail(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 170, 170, 170)),
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
        }

        private void InitGoalAnimation()
        {
            if (_goalAnimationTimer == null)
            {
                _goalAnimationTimer = new DispatcherTimer();
                _goalAnimationTimer.Interval = TimeSpan.FromMilliseconds(15);
                _goalAnimationTimer.Tick += GoalAnimationTimer_Tick;
            }
        }

        private void GoalAnimationTimer_Tick(object sender, object e)
        {
            bool anyMoving = false;

            for (int i = 0; i < GoalChartCount; i++)
            {
                double diff = _targetGoalProgress[i] - _currentGoalProgress[i];

                if (Math.Abs(diff) < 0.01)
                {
                    _currentGoalProgress[i] = _targetGoalProgress[i];
                }
                else
                {
                    _currentGoalProgress[i] += diff * 0.2;
                    anyMoving = true;
                }

                UpdateGoalVisuals(i, _currentGoalProgress[i]);
            }

            if (!anyMoving)
            {
                _goalAnimationTimer.Stop();
            }
        }

        private Path[] GetGoalArcs()
        {
            return new Path[] { ProjectsGoalArc, ProjectsWeekGoalArc, ProjectsMonthGoalArc, ProjectsYearGoalArc };
        }

        private TextBlock[] GetGoalPercentTexts()
        {
            return new TextBlock[] { ProjectsGoalPercentText, ProjectsWeekGoalPercentText, ProjectsMonthGoalPercentText, ProjectsYearGoalPercentText };
        }

        private TextBlock[] GetGoalWordsTexts()
        {
            return new TextBlock[] { ProjectsGoalWordsText, ProjectsWeekGoalWordsText, ProjectsMonthGoalWordsText, ProjectsYearGoalWordsText };
        }

        private void UpdateGoalVisuals(int index, double progress)
        {
            TextBlock percentText = GetGoalPercentTexts()[index];
            if (percentText != null)
            {
                percentText.Text = Math.Round(progress * 100).ToString() + "%";
            }

            Path arc = GetGoalArcs()[index];
            if (arc != null)
            {
                arc.Data = BuildGoalArcGeometry(progress);
            }
        }

        private Geometry BuildGoalArcGeometry(double progress)
        {
            if (progress <= 0)
            {
                return null;
            }

            if (progress >= 0.999)
            {
                return new EllipseGeometry
                {
                    Center = new Windows.Foundation.Point(100, 100),
                    RadiusX = 93,
                    RadiusY = 93
                };
            }

            double angle = progress * 359.9;
            double radius = 93;
            double center = 100;

            double startX = center;
            double startY = center - radius;
            double radians = (angle - 90) * Math.PI / 180.0;
            double endX = center + radius * Math.Cos(radians);
            double endY = center + radius * Math.Sin(radians);

            PathFigure figure = new PathFigure();
            figure.StartPoint = new Windows.Foundation.Point(startX, startY);

            ArcSegment arcSegment = new ArcSegment();
            arcSegment.Point = new Windows.Foundation.Point(endX, endY);
            arcSegment.Size = new Windows.Foundation.Size(radius, radius);
            arcSegment.IsLargeArc = angle > 180;
            arcSegment.SweepDirection = SweepDirection.Clockwise;

            figure.Segments.Add(arcSegment);

            PathGeometry geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            return geometry;
        }

        private static string DecodeBase64Utf8(string value)
        {
            if (String.IsNullOrEmpty(value))
                return String.Empty;

            byte[] bytes = Convert.FromBase64String(value);
            return Encoding.UTF8.GetString(bytes, 0, bytes.Length);
        }

        private async Task<List<WordStatisticsEntry>> ReadStatisticsAsync()
        {
            List<WordStatisticsEntry> result = new List<WordStatisticsEntry>();
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(StatisticsFileName);
                string content = await FileIO.ReadTextAsync(file);
                string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                foreach (string line in lines)
                {
                    string[] parts = line.Split('|');
                    if (parts.Length < 3) continue;

                    long ticks;
                    int words;

                    if (!Int64.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                    if (!Int32.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out words)) continue;
                    if (words <= 0) continue;

                    try
                    {
                        string filePath = null;
                        string projectName = null;
                        if (parts.Length >= 4)
                        {
                            try { filePath = DecodeBase64Utf8(parts[3]); }
                            catch { }
                        }
                        if (parts.Length >= 5)
                        {
                            try { projectName = DecodeBase64Utf8(parts[4]); }
                            catch { }
                        }
                        result.Add(new WordStatisticsEntry
                        {
                            Date = new DateTime(ticks),
                            Source = parts[1],
                            Words = words,
                            FilePath = filePath,
                            ProjectName = projectName
                        });
                    }
                    catch { }
                }
            }
            catch { }
            return result;
        }
    }
}